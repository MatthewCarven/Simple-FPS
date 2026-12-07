using System.Numerics;

namespace SimpleFps.Core.Combat;

/// <summary>What did the hurting. The map's hurt zones, lava, crushing and telefrags (5d) add theirs here.</summary>
public enum DamageCause
{
    /// <summary>A pellet, bullet or slug, or a flying round striking someone.</summary>
    Gun,

    Fall,

    /// <summary>A round going off nearby (5b). Your own hurt you and shove you by the shares set on the panel.</summary>
    Blast,

    /// <summary>The big blast's ball draining someone it can see as it flies (5b).</summary>
    Drain,

    /// <summary>The big blast's flash, hurting everyone it can see as its ball bursts (5b).</summary>
    Flash,
}

/// <summary>
/// One hurt to one player, handed to <see cref="Movement.Simulation.Hurt"/>. Everything that does
/// damage goes through there: guns, blasts and falls now, and the map's hurt zones later.
/// </summary>
/// <param name="Amount">Health to take away. Fractions round to the nearest whole point; nothing below a half hurts.</param>
/// <param name="Direction">Which way it shoves, as a unit vector, or zero for no shove.</param>
/// <param name="Push">Speed it adds along <paramref name="Direction"/>, in units a second. The dead get shoved too.</param>
/// <param name="Attacker">The player responsible, or -1 for nobody, such as a fall.</param>
/// <param name="Point">Where it struck, for hit marks and damage numbers.</param>
/// <param name="Gun">The gun that did it, as its place in the arsenal, or -1.</param>
public readonly record struct Damage(
    float Amount,
    Vector3 Direction,
    float Push,
    DamageCause Cause,
    int Attacker = -1,
    Vector3 Point = default,
    int Gun = -1);

/// <summary>The fixed rules of health, dying and coming back.</summary>
public static class Vitals
{
    public const int StartHealth = 100;

    /// <summary>The dead lie still this long before a click or a jump brings them back.</summary>
    public const int RespawnWaitTicks = GameInfo.TickRate;

    /// <summary>Stand-ins come back by themselves after this long (Matthew, 2026-12-07: 3 seconds).</summary>
    public const int StandInRespawnTicks = GameInfo.TickRate * 3;

    /// <summary>A player cries out at most this often, so a hail of pellets is one cry, not twelve.</summary>
    public const int PainGapTicks = GameInfo.TickRate * 7 / 10;

    /// <summary>Landing slower than this never hurts: a drop of about 225 units at the usual gravity.</summary>
    public const float FallSafeSpeed = 600f;

    /// <summary>Health lost for each unit a second of landing speed above <see cref="FallSafeSpeed"/>.</summary>
    public const float FallDamagePerSpeed = 1f / 20f;

    /// <summary>A fall that hurts at least this much plays the harder landing sound.</summary>
    public const int HardFall = 15;

    /// <summary>Stand-ins spawned for a map, at most (Matthew, 2026-12-07: up to 4, a slider to 8).</summary>
    public const int MaxStandIns = 8;

    /// <summary>
    /// Sounds a player makes come from emitters of their own, below zero so they never meet a map
    /// object's, one per channel: a new sound on a channel cuts off the last.
    /// </summary>
    public static int Emitter(int player, SoundChannel channel) => -1 - (player * SoundChannels) - (int)channel;

    private const int SoundChannels = (int)SoundChannel.Impact + 1;

    /// <summary>The pain sounds go from a grunt at full health to a howl near death, two of each.</summary>
    public static string PainSound(int health, bool second)
    {
        int band = health < 25 ? 25 : health < 50 ? 50 : health < 75 ? 75 : 100;
        return $"player/male/pain{band}_{(second ? 2 : 1)}.wav";
    }

    /// <param name="pick">0 to 3.</param>
    public static string DeathSound(int pick) => $"player/male/death{(pick & 3) + 1}.wav";

    public static string FallSound(int amount) => amount >= HardFall ? "player/male/fall1.wav" : "player/male/fall2.wav";

    /// <summary>Every sound health and dying can play, for loading ahead of time.</summary>
    public static IEnumerable<string> SoundFiles =>
        new[] { 25, 50, 75, 100 }.SelectMany(h => new[] { PainSound(h, false), PainSound(h, true) })
            .Concat(Enumerable.Range(0, 4).Select(DeathSound))
            .Concat([FallSound(0), FallSound(HardFall)]);
}

/// <summary>The separate voices a player has, each cutting off only its own last sound.</summary>
public enum SoundChannel
{
    Voice,
    Gun,
    GunSpin,
    Body,

    /// <summary>Where their shots strike, so a fast gun's ricochets cut each other off instead of piling up.</summary>
    Impact,
}
