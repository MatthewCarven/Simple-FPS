using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;

namespace SimpleFps.Core.Objects;

/// <summary>
/// <c>func_train</c>: a brush that runs from one <c>path_corner</c> to the next at <c>speed</c>
/// (100 if unset), with its lowest corner on each path corner, as the original placed them. It
/// starts at the corner its <c>target</c> names. One with no name, or flag 1, sets off at once;
/// any other waits to be used.
/// </summary>
/// <remarks>
/// At each corner it fires the corner's <c>pathtarget</c>, then waits the corner's <c>wait</c>
/// seconds. A wait of -1 stops it there until it's used again. A corner with a <c>speed</c>
/// changes its speed on the way there, and one with flag 1 is jumped to rather than travelled to.
/// Where several corners share a name it picks one, from the map's fixed sequence. Using a moving
/// train stops it only if it has flag 2. Something in the way makes it wait (Matthew,
/// 2026-11-25), as it couldn't hurt them yet.
/// </remarks>
public sealed class Train : Mover
{
    private const int StartOn = 1;
    private const int Toggle = 2;
    private const int TeleportCorner = 1;

    private readonly bool _toggle;
    private int _waits;
    private int _activator = -1;

    internal Train(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        Speed = fields.GetFloat("speed") is { } s and > 0 ? s : 100f;
        int flags = EntityKeys.Flags(fields);
        _toggle = (flags & Toggle) != 0;
        StartsOn = TargetName is null || (flags & StartOn) != 0;
        Sounds = new MoverSounds(null, SoundKey(fields, "noise"), null);
    }

    public float Speed { get; private set; }

    public bool StartsOn { get; }

    /// <summary>True from being set off until it's stopped by flag 2 or a corner that waits for ever.</summary>
    public bool Running { get; private set; }

    /// <summary>The corner it's at, or last left.</summary>
    public MapObject? At { get; private set; }

    /// <summary>The corner it's heading for, or null when it's at one.</summary>
    public MapObject? Next { get; private set; }

    /// <summary>Puts it on its first corner and sets off one that starts on. False if its path is missing.</summary>
    internal bool Start(MapObjects map)
    {
        if (map.PickNamed(Target) is not { } first)
        {
            return false;
        }

        At = first;
        Jump(PoseAt(first));
        if (StartsOn)
        {
            Running = true;
            _activator = -1;
            GoOn(map);
        }

        return true;
    }

    internal override void Use(MapObjects map, int activator)
    {
        if (At is null)
        {
            return;
        }

        if (Running)
        {
            if (_toggle)
            {
                Running = false;
                _waits++;
                Halt(map);
            }

            return;
        }

        Running = true;
        _activator = activator;
        if (Next is { } next)
        {
            Go(map, PoseAt(next), Speed);
        }
        else
        {
            GoOn(map);
        }
    }

    private protected override void Arrived(MapObjects map)
    {
        if (Next is not { } corner)
        {
            return;
        }

        At = corner;
        Next = null;
        if (corner.Fields["pathtarget"] is { } pathTarget)
        {
            map.UseTargets(corner, pathTarget, _activator);
            if (Removed)
            {
                return;
            }
        }

        float wait = corner.Fields.GetFloat("wait") ?? 0f;
        if (wait > 0)
        {
            int waiting = ++_waits;
            map.Schedule(EntityKeys.Ticks(wait), () =>
            {
                if (waiting == _waits && Running && !Removed)
                {
                    GoOn(map);
                }
            });
        }
        else if (wait < 0)
        {
            Running = false;
        }
        else
        {
            GoOn(map);
        }
    }

    /// <summary>Heads for the corner after the one it's at, jumping over a teleporting one.</summary>
    private void GoOn(MapObjects map)
    {
        MapObject? next = map.PickNamed(At?.Target);
        if (next is not null && (EntityKeys.Flags(next.Fields) & TeleportCorner) != 0)
        {
            At = next;
            Jump(PoseAt(next));
            next = map.PickNamed(next.Target);
            if (next is not null && (EntityKeys.Flags(next.Fields) & TeleportCorner) != 0)
            {
                map.Problem($"func_train at {Fields["model"]} meets two teleporting path corners in a row, so it stops");
                next = null;
            }
        }

        if (next is null)
        {
            Running = false;
            return;
        }

        if (next.Fields.GetFloat("speed") is { } speed and > 0)
        {
            Speed = speed;
        }

        Next = next;
        Go(map, PoseAt(next), Speed);
    }

    /// <summary>Where it sits at a corner: its model's lowest corner on the path corner.</summary>
    private Pose PoseAt(MapObject corner) => new(EntityKeys.Origin(corner.Fields) - LocalMin, Vector3.Zero);
}

/// <summary>
/// <c>func_rotating</c>: spins about its origin at <c>speed</c> degrees a second (100 if unset),
/// about Z, or X with flag 4, or Y with flag 8, the other way with flag 2. Flag 1 starts it
/// spinning; using it starts or stops it. Something in the way stops it until it moves (Matthew,
/// 2026-11-25), as it couldn't hurt them yet.
/// </summary>
public sealed class Spinner : BrushObject
{
    private const int StartOn = 1;
    private const int Reverse = 2;
    private const int XAxis = 4;
    private const int YAxis = 8;

    private readonly Vector3 _turn;

    internal Spinner(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        int flags = EntityKeys.Flags(fields);
        float speed = fields.GetFloat("speed") is { } s and not 0 ? s : 100f;
        Vector3 axis = (flags & XAxis) != 0 ? Vector3.UnitZ : (flags & YAxis) != 0 ? Vector3.UnitX : Vector3.UnitY;
        _turn = axis * speed * ((flags & Reverse) != 0 ? -1f : 1f);
        Spinning = (flags & StartOn) != 0;
    }

    public bool Spinning { get; private set; }

    /// <summary>Pitch, yaw and roll it turns by each second.</summary>
    public Vector3 DegreesPerSecond => _turn;

    internal override void Use(MapObjects map, int activator) => Spinning = !Spinning;

    internal override Pose? Propose(MapObjects map) =>
        Spinning ? Pose with { Angles = Pose.WrapTurns(Pose.Angles + (_turn / GameInfo.TickRate)) } : null;
}
