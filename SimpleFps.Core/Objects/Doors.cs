using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;

namespace SimpleFps.Core.Objects;

public enum DoorState
{
    /// <summary>Resting where it starts.</summary>
    Shut,
    Opening,

    /// <summary>Resting at the far end of its move.</summary>
    Open,
    Closing,
}

/// <summary>
/// <c>func_door</c> (slides along its angle), <c>func_door_rotating</c> (swings about an axis) and
/// <c>func_water</c> (a pool that moves like a door, and doesn't block anyone). Each rests shut or
/// open. Using it opens it, or closes a toggle door that's open; once open it closes again after
/// <c>wait</c> seconds, unless the wait is -1. A door with no name opens when someone walks up to
/// it. Doors with the same <c>team</c> move as one, arriving together.
/// </summary>
/// <remarks>
/// Written from how these entities are documented and seen to behave. Sliding doors go twice their
/// <c>speed</c>, as the original's did in deathmatch. A door that needs shooting (<c>health</c>)
/// waits for milestone 5, though a trigger can still open it. Something in the way makes a door
/// back off, as agreed; a crusher, or a door that never closes again, waits for it to move
/// instead (Matthew, 2026-11-25), since the original's would have hurt it.
/// </remarks>
public sealed class Door : Mover
{
    public enum Kind
    {
        Sliding,
        Turning,
        Water,
    }

    private const int StartOpen = 1;
    private const int Reverse = 2;
    private const int Crusher = 4;
    private const int Toggle = 32;
    private const int XAxis = 64;
    private const int YAxis = 128;

    private const float MessageWait = 5f;

    private readonly Pose _shut;
    private readonly Pose _open;
    private readonly bool _toggle;
    private readonly bool _crusher;
    private readonly float _wait;
    private string? _message;
    private long _messageAt;
    private int _activator = -1;
    private int _closings;

    private Door(int entity, BspEntity fields, int model, IBrushModels models, Kind kind)
        : base(entity, fields, model, models)
    {
        Type = kind;
        int flags = EntityKeys.Flags(fields);
        int sounds = IntKey(fields, "sounds");
        float wait = fields.GetFloat("wait") ?? 0f;
        Pose far;
        switch (kind)
        {
            case Kind.Turning:
            {
                Speed = PositiveOr(fields.GetFloat("speed"), 100f);
                _wait = wait == 0 ? 3f : wait;
                float distance = fields.GetFloat("distance") is { } d and not 0 ? d : 90f;
                Vector3 axis = (flags & XAxis) != 0 ? Vector3.UnitZ : (flags & YAxis) != 0 ? Vector3.UnitX : Vector3.UnitY;
                far = Built with { Angles = axis * distance * ((flags & Reverse) != 0 ? -1f : 1f) };
                Sounds = sounds == 1 ? MoverSounds.None : MoverSounds.Door;
                _toggle = (flags & Toggle) != 0;
                break;
            }

            case Kind.Water:
            {
                Speed = PositiveOr(fields.GetFloat("speed"), 25f);
                _wait = wait == 0 ? -1f : wait;
                Vector3 direction = MoveDirection(fields);
                float lip = fields.GetFloat("lip") ?? 0f;
                far = Built with { Origin = Built.Origin + (direction * (Reach(direction) - lip)) };
                Sounds = sounds is 1 or 2 ? MoverSounds.Water : MoverSounds.None;
                _toggle = _wait < 0;
                break;
            }

            default:
            {
                // Twice the map's speed, as the original moved its sliding doors in deathmatch.
                Speed = PositiveOr(fields.GetFloat("speed"), 100f) * 2f;
                _wait = wait == 0 ? 3f : wait;
                Vector3 direction = MoveDirection(fields);
                float lip = fields.GetFloat("lip") is { } l and not 0 ? l : 8f;
                far = Built with { Origin = Built.Origin + (direction * (Reach(direction) - lip)) };
                Sounds = sounds == 1 ? MoverSounds.None : MoverSounds.Door;
                _toggle = (flags & Toggle) != 0;
                break;
            }
        }

        _crusher = kind != Kind.Water && (flags & Crusher) != 0;

        // A door that starts open rests away from where it was built, and opening brings it back.
        bool startOpen = (flags & StartOpen) != 0;
        _shut = startOpen ? far : Built;
        _open = startOpen ? Built : far;
        Place(_shut);
        Distance = new Travel(_shut, _open, 1f).Seconds;
        NeedsShooting = kind != Kind.Water && (fields.GetFloat("health") ?? 0f) > 0;
        if (TargetName is not null && fields["message"] is { } message)
        {
            _message = MapCredits.Clean(message);
        }
    }

    public Kind Type { get; }

    public DoorState State { get; private set; }

    /// <summary>Units a second, or degrees for a swinging door. Teams share out their speeds so all arrive together.</summary>
    public float Speed { get; internal set; }

    /// <summary>How far it travels, in units, or degrees for a swinging door.</summary>
    public float Distance { get; }

    /// <summary>Seconds it waits open before closing, or -1 for never.</summary>
    public float Wait => _wait;

    /// <summary>It only opens to a shot, which waits for milestone 5, unless something names it.</summary>
    public bool NeedsShooting { get; }

    /// <summary>The doors that move with it, itself first if it leads them.</summary>
    public IReadOnlyList<Door> Team { get; internal set; } = [];

    internal Door Leader => Team.Count > 0 ? Team[0] : this;

    /// <summary>The area portals it opens and closes, which cut sound off while it's shut.</summary>
    internal List<AreaPortal> Portals { get; } = [];

    /// <summary>Its message is shown on touching it, not on using it, so firing never shows it.</summary>
    public override string? Message => null;

    internal override bool WantsTouches => _message is not null;

    internal static Door Make(int entity, BspEntity fields, int model, IBrushModels models) =>
        new(entity, fields, model, models, fields.ClassName switch
        {
            "func_door_rotating" => Kind.Turning,
            "func_water" => Kind.Water,
            _ => Kind.Sliding,
        });

    internal override void Use(MapObjects map, int activator)
    {
        Door leader = Leader;
        if (leader != this)
        {
            leader.Use(map, activator);
            return;
        }

        foreach (Door door in TeamOrSelf)
        {
            door._message = null;
        }

        bool close = _toggle && State is DoorState.Opening or DoorState.Open;
        foreach (Door door in TeamOrSelf)
        {
            if (close)
            {
                door.Close(map);
            }
            else
            {
                door.Open(map, activator);
            }
        }
    }

    internal override void Touched(MapObjects map, int player)
    {
        if (_message is not null && map.Ticks >= _messageAt)
        {
            _messageAt = map.Ticks + EntityKeys.Ticks(MessageWait);
            map.Say(player, _message);
        }
    }

    private IReadOnlyList<Door> TeamOrSelf => Team.Count > 0 ? Team : [this];

    private protected override void Arrived(MapObjects map)
    {
        if (State == DoorState.Opening)
        {
            State = DoorState.Open;
            if (!_toggle && _wait >= 0)
            {
                CloseLater(map);
            }
        }
        else if (State == DoorState.Closing)
        {
            State = DoorState.Shut;
        }

        UpdatePortals(map);
    }

    private protected override void WhenBlocked(MapObjects map, int player)
    {
        if (_crusher || _wait < 0)
        {
            return;
        }

        bool reopen = State == DoorState.Closing;
        foreach (Door door in Leader.TeamOrSelf)
        {
            if (reopen)
            {
                door.Open(map, _activator);
            }
            else
            {
                door.Close(map);
            }
        }
    }

    private void Open(MapObjects map, int activator)
    {
        if (State == DoorState.Opening)
        {
            return;
        }

        if (State == DoorState.Open)
        {
            if (_wait >= 0 && !_toggle)
            {
                CloseLater(map);
            }

            return;
        }

        _activator = activator;
        _closings++;
        State = DoorState.Opening;
        Go(map, _open, Speed);
        map.UseTargets(this, activator);
        UpdatePortals(map);
    }

    private void Close(MapObjects map)
    {
        if (State is DoorState.Closing or DoorState.Shut)
        {
            return;
        }

        _closings++;
        State = DoorState.Closing;
        Go(map, _shut, Speed);
    }

    private void CloseLater(MapObjects map)
    {
        int closing = ++_closings;
        map.Schedule(EntityKeys.Ticks(_wait), () =>
        {
            if (closing == _closings && State == DoorState.Open && !Removed)
            {
                Close(map);
            }
        });
    }

    /// <summary>Sets its portals for where it starts: open if it starts open.</summary>
    internal void Start(MapObjects map) => UpdatePortals(map);

    /// <summary>Its portals are open unless it rests where it was built, which is where they are.</summary>
    private void UpdatePortals(MapObjects map)
    {
        bool open = Moving || Pose != Built;
        foreach (AreaPortal portal in Portals)
        {
            map.SetPortal(portal.Number, open);
        }
    }

    private static float PositiveOr(float? value, float fallback) => value is { } v and > 0 ? v : fallback;
}

/// <summary>
/// The space round a door with no name: walking into it opens the door's team, at most once a
/// second. It covers the whole team and reaches 60 units out on either side, but no higher or lower.
/// </summary>
internal sealed class DoorField : TouchObject
{
    public const float Reach = 60f;
    private const float Gap = 1f;

    private readonly Door _door;
    private long _readyAt;

    public DoorField(Door door, Box volume)
        : base(door.Entity, door.Fields, volume)
    {
        _door = door;
    }

    internal override void Touch(MapObjects map, int player, ref PlayerState s, in PlayerState before, in MoveCommand cmd, MoveSettings settings)
    {
        if (map.Ticks < _readyAt || _door.Removed)
        {
            return;
        }

        _readyAt = map.Ticks + EntityKeys.Ticks(Gap);
        _door.Use(map, player);
    }
}

/// <summary>
/// <c>func_door_secret</c>: a wall that steps back, pauses a second, slides aside, then after
/// <c>wait</c> seconds (5 if unset, -1 to stay open) comes back the same way. Its angle is the way
/// it slides aside; first it steps back to the right of that, or left with flag 2, or down with
/// flag 4, by its own size that way. One with no name opens to a shot, which waits for milestone 5.
/// Something in the way makes it wait, since the original's never backed off.
/// </summary>
public sealed class SecretDoor : Mover
{
    private const int AlwaysShoot = 1;
    private const int FirstLeft = 2;
    private const int FirstDown = 4;
    private const float Pause = 1f;

    private readonly Pose _back;
    private readonly Pose _aside;
    private readonly float _speed;
    private readonly float _wait;
    private int _step;
    private int _activator = -1;

    internal SecretDoor(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        int flags = EntityKeys.Flags(fields);
        float yaw = float.DegreesToRadians(EntityKeys.Angles(fields).Y);
        var forward = new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0);
        var right = new Vector3(MathF.Sin(yaw), -MathF.Cos(yaw), 0);
        Vector3 first = (flags & FirstDown) != 0 ? -Vector3.UnitZ : (flags & FirstLeft) != 0 ? -right : right;
        _back = Built with { Origin = Built.Origin + (first * Reach(first)) };
        _aside = _back with { Origin = _back.Origin + (forward * Reach(forward)) };
        _speed = fields.GetFloat("speed") is { } s and > 0 ? s : 50f;
        float wait = fields.GetFloat("wait") ?? 0f;
        _wait = wait == 0 ? 5f : wait;
        Sounds = MoverSounds.Door;
        NeedsShooting = TargetName is null || (flags & AlwaysShoot) != 0;
    }

    /// <summary>It opens to a shot, which waits for milestone 5. Only one with a name can be opened now.</summary>
    public bool NeedsShooting { get; }

    public bool IsShut => _step == 0;

    internal List<AreaPortal> Portals { get; } = [];

    internal override void Use(MapObjects map, int activator)
    {
        if (_step != 0)
        {
            return;
        }

        _activator = activator;
        _step = 1;
        Go(map, _back, _speed);
        map.UseTargets(this, activator);
        SetPortals(map, true);
    }

    private protected override void Arrived(MapObjects map)
    {
        switch (_step)
        {
            case 1:
                _step = 2;
                Later(map, Pause, 2, () => Go(map, _aside, _speed));
                break;
            case 2:
                _step = 3;
                if (_wait >= 0)
                {
                    Later(map, _wait, 3, () => Go(map, _back, _speed));
                }

                break;
            case 3:
                _step = 4;
                Later(map, Pause, 4, () => Go(map, Built, _speed));
                break;
            default:
                _step = 0;
                SetPortals(map, false);
                break;
        }
    }

    private void Later(MapObjects map, float seconds, int step, Action then) =>
        map.Schedule(EntityKeys.Ticks(seconds), () =>
        {
            if (_step == step && !Removed)
            {
                then();
            }
        });

    private void SetPortals(MapObjects map, bool open)
    {
        foreach (AreaPortal portal in Portals)
        {
            map.SetPortal(portal.Number, open);
        }
    }
}

/// <summary>
/// <c>func_button</c>: pressed in along its angle by touching it, or by name, it fires its targets
/// once it's in, then comes back out after <c>wait</c> seconds (3 if unset, as the original did,
/// though its notes said 1; -1 stays in). Only one with neither a name nor <c>health</c> answers a
/// touch; one with health is meant to be shot, which waits for milestone 5.
/// </summary>
public sealed class Button : Mover
{
    private readonly Pose _in;
    private readonly float _speed;
    private readonly float _wait;
    private int _activator = -1;
    private int _returns;

    internal Button(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        Vector3 direction = MoveDirection(fields);
        float lip = fields.GetFloat("lip") is { } l and not 0 ? l : 4f;
        _in = Built with { Origin = Built.Origin + (direction * (Reach(direction) - lip)) };
        _speed = fields.GetFloat("speed") is { } s and > 0 ? s : 40f;
        float wait = fields.GetFloat("wait") ?? 0f;
        _wait = wait == 0 ? 3f : wait;
        Sounds = IntKey(fields, "sounds") == 1 ? MoverSounds.None : MoverSounds.Button;
        NeedsShooting = (fields.GetFloat("health") ?? 0f) > 0;
        Touchable = !NeedsShooting && TargetName is null;
    }

    public bool NeedsShooting { get; }

    /// <summary>Pressed by touching. A named one is pressed only by whatever names it.</summary>
    public bool Touchable { get; }

    public bool Pressed { get; private set; }

    private bool _goingIn;

    internal override bool WantsTouches => Touchable;

    internal override void Use(MapObjects map, int activator) => Press(map, activator);

    internal override void Touched(MapObjects map, int player) => Press(map, player);

    private protected override void Arrived(MapObjects map)
    {
        if (!_goingIn)
        {
            return;
        }

        _goingIn = false;
        Pressed = true;
        map.UseTargets(this, _activator);
        if (_wait >= 0)
        {
            int returning = ++_returns;
            map.Schedule(EntityKeys.Ticks(_wait), () =>
            {
                if (returning == _returns && Pressed && !Removed)
                {
                    Pressed = false;
                    Go(map, Built, _speed, sound: false);
                }
            });
        }
    }

    private void Press(MapObjects map, int activator)
    {
        if (_goingIn || Pressed)
        {
            return;
        }

        _activator = activator;
        _goingIn = true;
        _returns++;
        Go(map, _in, _speed);
    }
}
