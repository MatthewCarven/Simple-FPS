using System.Numerics;
using SimpleFps.Core.Bsp;

namespace SimpleFps.Core.Weapons;

/// <summary>
/// A round in flight: a bolt, rocket, grenade or the big blast's ball (5b). The simulation keeps
/// them and moves them a tick at a time, the same on a server as on its clients, so they belong to
/// the simulation's state as players do.
/// </summary>
public struct Round
{
    /// <summary>Counts up from 1 over a simulation's life, so the game can follow one round from tick to tick.</summary>
    public int Id;

    /// <summary>Its gun's place in the arsenal.</summary>
    public int Gun;

    /// <summary>Who fired it. Their own rounds pass through them.</summary>
    public int Shooter;

    public Vector3 Position;

    /// <summary>In units a second.</summary>
    public Vector3 Velocity;

    /// <summary>Ticks it has flown.</summary>
    public int Ticks;

    /// <summary>Where it was fired from: the shooter's eye.</summary>
    public Vector3 From;

    /// <summary>The sound loop it carries while it flies, or -1.</summary>
    internal int Loop;
}

/// <summary>Where a round stopped this tick, and what it stopped against, for the game's flashes and marks, and for map things that break (5d).</summary>
/// <param name="Round">The round's <see cref="Round.Id"/>.</param>
/// <param name="Target">The player it struck, or -1.</param>
/// <param name="HitWall">It stopped at the world or a moving thing, such as a door.</param>
/// <param name="Normal">Which way the surface it stopped at faces: a wall's, or the side of the body it struck.</param>
/// <param name="Model">The brush model it stopped at: 0 for the world, otherwise a door, lift or other moving thing.</param>
/// <param name="Blast">It went off, hurting and shoving everyone in reach.</param>
public readonly record struct Impact(
    int Round,
    int Shooter,
    int Gun,
    Vector3 Point,
    Vector3 Normal,
    int Target,
    bool HitWall,
    SurfaceFlags Surface,
    int Model,
    bool Blast);

/// <summary>
/// A reach of the big blast's this tick, for the game to draw as a crackling line: from its ball,
/// as it flies, to someone it's draining, or from where it burst to someone its flash struck.
/// </summary>
/// <param name="Round">The round's <see cref="Round.Id"/>.</param>
/// <param name="Target">The player it reaches.</param>
/// <param name="From">The ball, or where it burst.</param>
/// <param name="To">The part of the body it sees: its middle, or a corner showing past something in the way.</param>
/// <param name="Flash">It's the flash as the ball bursts, not the drain as it flies.</param>
public readonly record struct Tendril(int Round, int Gun, int Target, Vector3 From, Vector3 To, bool Flash);

/// <summary>How blasts weaken with distance, and the big blast's flash too.</summary>
public static class BlastFalloff
{
    /// <summary>
    /// The share of a blast's damage and shove that reaches a body whose middle is
    /// <paramref name="distance"/> from where it went off: all of it at the centre, falling in a
    /// straight line to none at <paramref name="radius"/>.
    /// </summary>
    public static float Share(float radius, float distance) =>
        radius > 0f ? Math.Clamp(1f - (distance / radius), 0f, 1f) : 0f;
}
