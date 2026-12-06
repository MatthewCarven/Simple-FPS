using System.Numerics;
using SimpleFps.Core.Bsp;

namespace SimpleFps.Core.Collision;

/// <summary>One flat side of a convex brush. Space on the normal's side is outside the brush.</summary>
public readonly record struct ClipPlane(Vector3 Normal, float Distance, SurfaceFlags Surface = SurfaceFlags.None);

/// <summary>The result of sweeping a box through the world.</summary>
public struct TraceResult
{
    /// <summary>How far the box got, from 0 to 1. 1 means it reached the end.</summary>
    public float Fraction;

    public Vector3 End;
    public Vector3 Normal;
    public Contents Contents;
    public SurfaceFlags Surface;

    /// <summary>The box began inside something.</summary>
    public bool StartSolid;

    /// <summary>The box was inside something for the whole sweep.</summary>
    public bool AllSolid;

    /// <summary>
    /// The brush model that was hit: 0 for the world or nothing, otherwise a door, lift or other
    /// moving thing, numbered as the map numbers its models.
    /// </summary>
    public int Model;

    public readonly bool Hit => Fraction < 1f;

    /// <summary>The box travelled the whole way and never touched anything solid.</summary>
    public readonly bool Clear => Fraction >= 1f && !StartSolid;
}

public interface ICollisionWorld
{
    /// <summary>How far short of a surface sweeps stop. Anything else moving a body should leave this much too.</summary>
    const float SurfaceGap = BrushClipper.Gap;

    /// <summary>
    /// Sweeps a box from start to end. <paramref name="mins"/> and <paramref name="maxs"/> are its
    /// corners relative to the position. Use zero for both to trace a point.
    /// </summary>
    TraceResult Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask);

    /// <summary>
    /// Traces a line: a point swept from start to end, as a shot is. The same answer as
    /// <see cref="Trace"/> with no box, but a world with a tree walks it along the line, which is
    /// far quicker for a long line than searching a box around the whole of it.
    /// </summary>
    TraceResult TraceLine(Vector3 start, Vector3 end, Contents mask) => Trace(start, end, Vector3.Zero, Vector3.Zero, mask);

    Contents PointContents(Vector3 point);
}

/// <summary>
/// A map's brush models: doors, lifts, trains and the like, each with its own brushes, traced in
/// its own space. Model 0 is the world. Whoever moves a model turns traces into its space first.
/// </summary>
public interface IBrushModels
{
    int Count { get; }

    /// <summary>The model's corners in its own space.</summary>
    (Vector3 Mins, Vector3 Maxs) Bounds(int model);

    /// <summary>Everything the model's brushes are made of, together.</summary>
    Contents ContentsOf(int model);

    /// <summary>Sweeps a box against one model, in the model's own space.</summary>
    TraceResult Trace(int model, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask);

    /// <summary>What one model is made of at a point in its own space.</summary>
    Contents PointContents(int model, Vector3 point);
}
