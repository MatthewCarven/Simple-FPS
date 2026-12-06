using System.Numerics;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;

namespace SimpleFps.Core.Combat;

/// <summary>
/// The map as one player bumps into it: the world and its moving things, plus every other living
/// player's body, so bodies are solid to each other (Matthew, 2026-12-07). The dead are solid to
/// nobody, and a body you already overlap never blocks you, so two players who end up inside each
/// other can always walk apart. With nobody else alive, traces are the world's, untouched.
/// <para>
/// That lets you through someone on a second push: pressing into them squeezes you, easing off
/// springs you back wide a little inside them (the spring-back's room check starts inside their body,
/// so it's passed over), and then nothing stops you. Found by accident, and kept: Matthew likes it
/// (2026-12-07). Walking into someone off-centre slides you round them, by the corner slide.
/// </para>
/// </summary>
internal sealed class BodyCollision(ICollisionWorld world, List<PlayerState> players) : ICollisionWorld
{
    /// <summary>The player moving, who is never in their own way, or -1 to leave bodies out altogether.</summary>
    public int Self { get; set; } = -1;

    public TraceResult Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        TraceResult best = world.Trace(start, end, mins, maxs, mask);
        if ((mask & Contents.Solid) == 0 || Self < 0 || Self >= players.Count || players[Self].Dead)
        {
            return best;
        }

        Vector3 low = Vector3.Min(start, end) + mins;
        Vector3 high = Vector3.Max(start, end) + maxs;
        bool changed = false;
        for (int i = 0; i < players.Count; i++)
        {
            if (i == Self)
            {
                continue;
            }

            PlayerState other = players[i];
            Vector3 min = other.Position + other.Mins;
            Vector3 max = other.Position + other.Maxs;
            if (other.Dead || !Touches(low, high, min, max))
            {
                continue;
            }

            var t = new TraceResult { Fraction = 1f };
            ReadOnlySpan<ClipPlane> planes =
            [
                new(Vector3.UnitX, max.X),
                new(-Vector3.UnitX, -min.X),
                new(Vector3.UnitY, max.Y),
                new(-Vector3.UnitY, -min.Y),
                new(Vector3.UnitZ, max.Z),
                new(-Vector3.UnitZ, -min.Z),
            ];
            BrushClipper.Clip(planes, Contents.Solid, start, end, mins, maxs, ref t);
            if (t.StartSolid || t.Fraction >= best.Fraction)
            {
                continue;
            }

            best.Fraction = t.Fraction;
            best.Normal = t.Normal;
            best.Contents = Contents.Solid;
            best.Surface = default;
            best.Model = 0;
            changed = true;
        }

        if (changed)
        {
            best.End = Vector3.Lerp(start, end, best.Fraction);
        }

        return best;
    }

    public Contents PointContents(Vector3 point) => world.PointContents(point);

    private static bool Touches(Vector3 lowA, Vector3 highA, Vector3 lowB, Vector3 highB) =>
        lowA.X <= highB.X && highA.X >= lowB.X
        && lowA.Y <= highB.Y && highA.Y >= lowB.Y
        && lowA.Z <= highB.Z && highA.Z >= lowB.Z;
}
