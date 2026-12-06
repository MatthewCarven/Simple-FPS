using System.Numerics;
using SimpleFps.Core.Collision;

namespace SimpleFps.Core.Objects;

/// <summary>
/// The map as players bump into it: the world's brushes, plus every wall, pool, door, lift and
/// train wherever it is right now. Each brush model is swept in its own space and the hit turned
/// back, so movement code never needs to know what moves.
/// </summary>
/// <remarks>
/// A turned model is swept with the body's box as it is, not turned with it, as the original did.
/// That's exact at right angles and a little generous to the body in between.
/// </remarks>
internal sealed class MoverCollision(ICollisionWorld world, IBrushModels models, IReadOnlyList<BrushObject> brushes) : ICollisionWorld
{
    public ICollisionWorld World => world;

    public TraceResult Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        TraceResult best = world.Trace(start, end, mins, maxs, mask);
        Vector3 low = Vector3.Min(start, end) + mins;
        Vector3 high = Vector3.Max(start, end) + maxs;
        bool changed = false;
        foreach (BrushObject b in brushes)
        {
            if (!b.Present || (b.Contents & mask) == 0 || !b.WorldBounds.Touches(low, high))
            {
                continue;
            }

            Merge(ref best, b.Trace(models, start, end, mins, maxs, mask));
            changed = true;
        }

        if (changed)
        {
            best.End = best.Fraction >= 1f ? end : Vector3.Lerp(start, end, best.Fraction);
        }

        return best;
    }

    /// <summary>
    /// A line, such as a shot: the world's walk along it, then each brush object the line passes
    /// through, wherever it is now, so a shot stops at a closed door but flies through an open one.
    /// </summary>
    public TraceResult TraceLine(Vector3 start, Vector3 end, Contents mask)
    {
        TraceResult best = world.TraceLine(start, end, mask);
        var reach = new Vector3(Box.Reach);
        bool changed = false;
        foreach (BrushObject b in brushes)
        {
            if (!b.Present || (b.Contents & mask) == 0 || !LineBox.Crosses(start, end, b.WorldBounds.Min - reach, b.WorldBounds.Max + reach))
            {
                continue;
            }

            Merge(ref best, b.Trace(models, start, end, Vector3.Zero, Vector3.Zero, mask));
            changed = true;
        }

        if (changed)
        {
            best.End = best.Fraction >= 1f ? end : Vector3.Lerp(start, end, best.Fraction);
        }

        return best;
    }

    /// <summary>Sweeps against just one brush model, wherever it is now.</summary>
    public TraceResult TraceOne(BrushObject b, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        if (!b.Present || (b.Contents & mask) == 0)
        {
            return new TraceResult { Fraction = 1f, End = end };
        }

        TraceResult t = b.Trace(models, start, end, mins, maxs, mask);
        t.End = t.Fraction >= 1f ? end : Vector3.Lerp(start, end, t.Fraction);
        return t;
    }

    public Contents PointContents(Vector3 point)
    {
        Contents found = world.PointContents(point);
        foreach (BrushObject b in brushes)
        {
            if (b.Present)
            {
                found |= b.PointContents(models, point);
            }
        }

        return found;
    }

    /// <summary>Keeps the nearer hit, and remembers starting inside anything at all.</summary>
    private static void Merge(ref TraceResult best, in TraceResult t)
    {
        bool startSolid = best.StartSolid || t.StartSolid;
        bool allSolid = best.AllSolid || t.AllSolid;
        if (t.Fraction < best.Fraction)
        {
            best = t;
        }

        best.StartSolid = startSolid;
        best.AllSolid = allSolid;
        if (allSolid)
        {
            best.Fraction = 0f;
        }
    }
}

/// <summary>A world with nothing in it, for maps spawned without one.</summary>
internal sealed class EmptyWorld : ICollisionWorld
{
    public static readonly EmptyWorld Instance = new();

    public TraceResult Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask) =>
        new() { Fraction = 1f, End = end };

    public Contents PointContents(Vector3 point) => Contents.None;
}
