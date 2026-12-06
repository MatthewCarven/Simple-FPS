using System;
using Godot;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Game.World;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.Player;

/// <summary>
/// The person at the keyboard. Turns input into a command each tick, hands it to the simulation,
/// and shows the result. Nothing here decides how the player moves.
/// </summary>
public partial class LocalPlayer : Node
{
    /// <summary>The player at the keyboard is always the simulation's first; stand-ins come after.</summary>
    public const int PlayerIndex = 0;

    private const float DegreesPerPixel = 0.1f;
    private const float PitchLimit = 89f;

    private const float StepSettleRate = 14f;
    private const float CrouchSettleRate = 14f;

    /// <summary>Dead, the eye sinks to just above the floor, a little slower than a crouch.</summary>
    private const float DeadEye = PlayerHull.Bottom + 8f;
    private const float DeadSettleRate = 6f;

    private const float FlySpeed = 12f;
    private const float FlyFastMultiplier = 4f;

    private readonly Camera3D _camera = new() { Near = 0.05f, Far = 400f, Fov = 90f, Current = true };

    private Simulation _sim = null!;
    private SpawnSpot _start;
    private float _yaw;
    private float _pitch;
    private PlayerState _before;
    private PlayerState _after;
    private float _stepOffset;
    private float _eye = PlayerHull.StandingEye;
    private bool _flying;

    // The click that grabs the mouse shouldn't also fire, so firing waits for that button to come up.
    private bool _grabClickHeld;

    // A number key or a turn of the wheel since the last tick, handed to the next command.
    private int _pick;
    private int _cycle;

    /// <summary>
    /// Set while the tuning panel or the Esc menu is open, so typing or clicking there doesn't move
    /// the player. Esc itself belongs to <see cref="Main"/>.
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>Raised after each tick for each thing the map's objects did, for pads, messages and later sounds.</summary>
    public event Action<MapEvent>? MapEventHappened;

    /// <summary>Raised after each tick for each thing that happened to a player: hurts, deaths, arrivals.</summary>
    public event Action<GameEvent>? GameEventHappened;

    /// <summary>Raised after each tick, once the events have gone out, for whatever draws other players.</summary>
    public event Action? Ticked;

    /// <summary>This player as the last tick left them.</summary>
    public PlayerState Current => _after;

    public string Status
    {
        get
        {
            if (_flying)
            {
                return "flying (V to drop back in)";
            }

            PlayerState s = Current;
            if (s.Dead)
            {
                return "dead";
            }

            string place = s.OnLadder ? "ladder" : s.WaterLevel >= 2 ? "swimming" : s.OnGround ? "ground" : "air";
            string squeeze = s.HalfWidth < PlayerHull.FullHalfWidth ? $", squeezed {PlayerHull.FullHalfWidth - s.HalfWidth:F1}" : "";
            return $"speed {s.FlatSpeed:F0}, {place}{squeeze}";
        }
    }

    /// <summary>Adds this player to the simulation, which must have no players yet, so it's the first.</summary>
    /// <param name="pitch">Degrees to start looking down, or up if negative, as in the original game.</param>
    public void Begin(Simulation sim, SpawnSpot start, float pitch = 0f)
    {
        _sim = sim;
        _start = start;
        _yaw = start.Yaw;
        _pitch = Mathf.Clamp(pitch, -PitchLimit, PitchLimit);
        sim.AddPlayer(start.Origin, start.Yaw);
        _before = _after = sim.Players[PlayerIndex];
        AddChild(_camera);
        UpdateCamera(0f);
    }

    /// <summary>Back to the spot the map started you on, whole again.</summary>
    public void BackToStart()
    {
        _sim.Respawn(PlayerIndex, _start);
        _before = _after = _sim.Players[PlayerIndex];
        _yaw = _start.Yaw;
        _pitch = 0f;
        _flying = false;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseMotion motion when Input.MouseMode == Input.MouseModeEnum.Captured:
                _yaw -= motion.Relative.X * DegreesPerPixel;
                _pitch = Mathf.Clamp(_pitch + (motion.Relative.Y * DegreesPerPixel), -PitchLimit, PitchLimit);
                break;

            case InputEventMouseButton { Pressed: true } when !Paused && Input.MouseMode != Input.MouseModeEnum.Captured:
                Input.MouseMode = Input.MouseModeEnum.Captured;
                _grabClickHeld = true;
                break;

            // The wheel up goes to the next gun up the number keys, down to the next one down.
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp } when !Paused:
                _cycle = 1;
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelDown } when !Paused:
                _cycle = -1;
                break;

            case InputEventKey { Pressed: true, Echo: false } key when !Paused && SlotFor(key.PhysicalKeycode) is > 0 and var slot:
                _pick = slot;
                break;

            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.R }:
                BackToStart();
                break;

            case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.V }:
                ToggleFlying();
                break;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_flying)
        {
            return;
        }

        _before = _after;
        _sim.Tick([ReadCommand()]);
        _after = _sim.Players[PlayerIndex];

        if (_after.Spawns != _before.Spawns)
        {
            // Coming back is a jump to the spot, facing its way, levelled.
            _before = _after;
            _yaw = _after.SpawnYaw;
            _pitch = 0f;
            _stepOffset = 0f;
        }
        else if (_after.Teleports != _before.Teleports)
        {
            GD.Print($"teleported: speed {_before.FlatSpeed:F0} going in, {_after.FlatSpeed:F0} coming out, facing {_after.TeleportYaw:F0}, at {_after.Position}");

            // The view jumps rather than sliding there, and turns to face the exit, levelled.
            _before = _after;
            _yaw = _after.TeleportYaw;
            _pitch = 0f;
            _stepOffset = 0f;
        }
        else
        {
            // Stairs lift the body in jumps. The camera catches up smoothly instead. A lift's
            // carrying isn't a step, so it's left out.
            float rise = _after.Position.Z - _before.Position.Z - _after.Carried.Z;
            if (_before.OnGround && _after.OnGround && MathF.Abs(rise) <= _sim.Settings.StepHeight)
            {
                _stepOffset -= rise;
            }
        }

        foreach (MapEvent e in _sim.Objects.Events)
        {
            if (e.Kind == MapEventKind.Pushed && e.Player == PlayerIndex)
            {
                GD.Print($"pushed: velocity {_after.Velocity} from {_after.Position}, {(_after.Crouched ? "crouched" : "standing")}, {(_after.OnGround ? "on the ground" : "in the air")}");
            }

            MapEventHappened?.Invoke(e);
        }

        foreach (GameEvent e in _sim.Events)
        {
            if (e.Player == PlayerIndex && e.Kind is GameEventKind.Died or GameEventKind.Spawned)
            {
                GD.Print($"{(e.Kind == GameEventKind.Died ? "died" : "came back")}: at {_after.Position}{(e.Other >= 0 ? $", by player {e.Other}" : "")}, cause {e.Cause}");
            }

            GameEventHappened?.Invoke(e);
        }

        Ticked?.Invoke();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_flying)
        {
            Fly(dt);
            ApplyLook();
            return;
        }

        _stepOffset *= MathF.Exp(-StepSettleRate * dt);
        if (_after.Dead)
        {
            _eye += (DeadEye - _eye) * (1f - MathF.Exp(-DeadSettleRate * dt));
        }
        else
        {
            _eye += (_after.EyeHeight - _eye) * (1f - MathF.Exp(-CrouchSettleRate * dt));
        }

        UpdateCamera((float)Engine.GetPhysicsInterpolationFraction());
    }

    private static float Axis(Key positive, Key negative) =>
        (Input.IsPhysicalKeyPressed(positive) ? 1f : 0f) - (Input.IsPhysicalKeyPressed(negative) ? 1f : 0f);

    /// <summary>The gun slot a number key picks: 1 to 9, and 0 as 10. Anything else is 0.</summary>
    private static int SlotFor(Key key) => key switch
    {
        >= Key.Key1 and <= Key.Key9 => (int)(key - Key.Key1) + 1,
        Key.Key0 => 10,
        _ => 0,
    };

    private MoveCommand ReadCommand()
    {
        int pick = _pick;
        int cycle = _cycle;
        _pick = 0;
        _cycle = 0;
        if (Paused)
        {
            return new MoveCommand(_yaw, _pitch, 0, 0);
        }

        bool leftHeld = Input.IsMouseButtonPressed(MouseButton.Left);
        if (!leftHeld)
        {
            _grabClickHeld = false;
        }

        return new MoveCommand(
            _yaw,
            _pitch,
            Axis(Key.W, Key.S),
            Axis(Key.D, Key.A),
            Jump: Input.IsPhysicalKeyPressed(Key.Space),
            Crouch: Input.IsPhysicalKeyPressed(Key.Ctrl) || Input.IsPhysicalKeyPressed(Key.C),
            Attack: Input.MouseMode == Input.MouseModeEnum.Captured && leftHeld && !_grabClickHeld,
            Pick: pick,
            Cycle: cycle);
    }

    private void UpdateCamera(float blend)
    {
        SysVector3 position = SysVector3.Lerp(_before.Position, _after.Position, blend);
        position.Z += _eye + _stepOffset;
        _camera.Position = MapView.ToGodot(position);
        ApplyLook();
    }

    /// <summary>A map's yaw 0 faces +X, while a Godot camera with no rotation faces -Z.</summary>
    private void ApplyLook() =>
        _camera.RotationDegrees = new Vector3(-_pitch, _yaw - 90f, 0f);

    private void ToggleFlying()
    {
        _flying = !_flying;
        if (!_flying)
        {
            SysVector3 position = MapView.ToMap(_camera.Position);
            position.Z -= PlayerHull.StandingEye;
            _sim.Teleport(PlayerIndex, position);
            _before = _after = _sim.Players[PlayerIndex];
        }
    }

    private void Fly(float dt)
    {
        if (Paused)
        {
            return;
        }

        var wish = new Vector3(Axis(Key.D, Key.A), Axis(Key.E, Key.Q), Axis(Key.S, Key.W));
        if (wish != Vector3.Zero)
        {
            float speed = Input.IsPhysicalKeyPressed(Key.Shift) ? FlySpeed * FlyFastMultiplier : FlySpeed;
            _camera.Position += _camera.Basis * wish.Normalized() * speed * dt;
        }
    }
}
