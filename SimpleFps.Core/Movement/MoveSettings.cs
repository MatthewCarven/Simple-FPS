using System.Text.Json;

namespace SimpleFps.Core.Movement;

/// <summary>
/// Everything about how movement feels, plus the few rules of play that belong to the server
/// along with it, such as fall damage and how many stand-ins a map gets. Speeds are in map units
/// a second.
/// </summary>
public sealed class MoveSettings
{
    public float Gravity { get; set; } = 800f;
    public float RunSpeed { get; set; } = 300f;
    public float CrouchSpeed { get; set; } = 100f;
    public float Accelerate { get; set; } = 10f;
    public float Friction { get; set; } = 6f;
    public float StopSpeed { get; set; } = 100f;
    public float JumpSpeed { get; set; } = 270f;
    public float StepHeight { get; set; } = 18f;

    /// <summary>How far your heading can drift in the air, in degrees a second. Never adds speed.</summary>
    public float AirSteer { get; set; } = 30f;

    /// <summary>The most speed your feet can give you in mid-air, enough to nudge onto a ledge.</summary>
    public float AirNudgeSpeed { get; set; } = 30f;

    /// <summary>Ticks on the ground between landing and rebounding while jump is held.</summary>
    public float HopTouchTicks { get; set; } = 3f;

    /// <summary>Most you can turn on each tick of that touch, in degrees.</summary>
    public float HopTurnPerTick { get; set; } = 15f;

    /// <summary>Share of your speed lost by turning a full 180 degrees. Smaller turns cost less.</summary>
    public float HopTurnCost { get; set; } = 0.6f;

    /// <summary>How far sideways you can be eased round a corner you've clipped.</summary>
    public float CornerSlideReach { get; set; } = 8f;

    /// <summary>How fast that easing happens, in units a second.</summary>
    public float CornerSlideSpeed { get; set; } = 300f;

    /// <summary>How many units narrower each side of your body can get.</summary>
    public float SqueezeAmount { get; set; } = 4f;

    /// <summary>How fast your body narrows and springs back, in units a second.</summary>
    public float SqueezeSpeed { get; set; } = 60f;

    /// <summary>Lets you crouch in mid-air to fit low openings. Off, as agreed in the plan.</summary>
    public bool AllowCrouchJump { get; set; }

    /// <summary>
    /// Push zones act as in the original game: on anyone touching them, so they catch you as you fall
    /// into them and push you from a ledge at their edge, and they set your speed outright. Off since
    /// Matthew tried it (2026-11-25): a push zone takes hold of you on its own floor, or while you're
    /// moving up through it, and a jump pad keeps your speed while you hold a movement key.
    /// </summary>
    public bool OriginalPushZones { get; set; }

    /// <summary>Recoil can't push you past this speed in the direction it's pushing.</summary>
    public float RecoilTopSpeed { get; set; } = 700f;

    /// <summary>Share of a blast's damage your own blasts do to you (Matthew, 2026-12-07: half).</summary>
    public float SelfBlastHurt { get; set; } = 0.5f;

    /// <summary>Share of a blast's shove your own blasts give you (Matthew, 2026-12-07: all of it), so blast jumps work.</summary>
    public float SelfBlastShove { get; set; } = 1f;

    /// <summary>Guns never use up ammo, for testing. Off: ammo counts (5a).</summary>
    public bool EndlessAmmo { get; set; }

    /// <summary>Landing hard hurts. Off to start (my call at milestone 5's planning, not asked).</summary>
    public bool FallDamage { get; set; }

    /// <summary>
    /// Idle players standing at other spawn spots to shoot at, until bots arrive (Matthew, 2026-12-07:
    /// 4, with a slider to 8). A whole number, kept as a float for the panel's slider.
    /// </summary>
    public float StandIns { get; set; } = 4f;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Reads saved settings, falling back to the defaults if they're unreadable.</summary>
    public static MoveSettings FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<MoveSettings>(json) ?? new MoveSettings();
        }
        catch (JsonException)
        {
            return new MoveSettings();
        }
    }

    /// <summary>The settings shown on the tuning panel.</summary>
    public static IReadOnlyList<Tunable> Tunables { get; } =
    [
        new("Hopping", "Air steering", s => s.AirSteer, (s, v) => s.AirSteer = v, 0, 180, 1),
        new("Hopping", "Touch length (ticks)", s => s.HopTouchTicks, (s, v) => s.HopTouchTicks = v, 0, 12, 1),
        new("Hopping", "Turn per tick", s => s.HopTurnPerTick, (s, v) => s.HopTurnPerTick = v, 0, 60, 1),
        new("Hopping", "Turn speed cost", s => s.HopTurnCost, (s, v) => s.HopTurnCost = v, 0, 1, 0.05f),
        new("Wall grace", "Corner slide reach", s => s.CornerSlideReach, (s, v) => s.CornerSlideReach = v, 0, 24, 1),
        new("Wall grace", "Corner slide speed", s => s.CornerSlideSpeed, (s, v) => s.CornerSlideSpeed = v, 50, 900, 10),
        new("Wall grace", "Squeeze amount", s => s.SqueezeAmount, (s, v) => s.SqueezeAmount = v, 0, 10, 0.5f),
        new("Wall grace", "Squeeze speed", s => s.SqueezeSpeed, (s, v) => s.SqueezeSpeed = v, 10, 300, 5),
        new("Guns", "Recoil top speed", s => s.RecoilTopSpeed, (s, v) => s.RecoilTopSpeed = v, 100, 2000, 25),
        new("Guns", "Own blasts: share of hurt", s => s.SelfBlastHurt, (s, v) => s.SelfBlastHurt = v, 0, 1, 0.05f),
        new("Guns", "Own blasts: share of shove", s => s.SelfBlastShove, (s, v) => s.SelfBlastShove = v, 0, 3, 0.05f),
        new("Play", "Stand-ins", s => s.StandIns, (s, v) => s.StandIns = v, 0, Combat.Vitals.MaxStandIns, 1),
        new("Running", "Run speed", s => s.RunSpeed, (s, v) => s.RunSpeed = v, 100, 600, 10),
        new("Running", "Acceleration", s => s.Accelerate, (s, v) => s.Accelerate = v, 1, 30, 0.5f),
        new("Running", "Friction", s => s.Friction, (s, v) => s.Friction = v, 0, 12, 0.25f),
        new("Running", "Jump speed", s => s.JumpSpeed, (s, v) => s.JumpSpeed = v, 100, 500, 5),
        new("Running", "Gravity", s => s.Gravity, (s, v) => s.Gravity = v, 200, 1600, 10),
    ];
}

/// <summary>One slider on the tuning panel.</summary>
public sealed record Tunable(
    string Group,
    string Label,
    Func<MoveSettings, float> Get,
    Action<MoveSettings, float> Set,
    float Min,
    float Max,
    float Step);
