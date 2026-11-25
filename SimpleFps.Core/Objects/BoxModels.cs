using System.Numerics;
using SimpleFps.Core.Collision;

namespace SimpleFps.Core.Objects;

/// <summary>
/// Brush models that are each one box, for maps built by hand. Entry 0 stands for the world and
/// is never traced. Every box is solid unless its contents say otherwise.
/// </summary>
public sealed class BoxModels : IBrushModels
{
    private readonly IReadOnlyList<Box> _boxes;
    private readonly IReadOnlyList<Contents>? _contents;

    public BoxModels(IReadOnlyList<Box> boxes, IReadOnlyList<Contents>? contents = null)
    {
        _boxes = boxes;
        _contents = contents;
    }

    public int Count => _boxes.Count;

    public (Vector3 Mins, Vector3 Maxs) Bounds(int model) => (_boxes[model].Min, _boxes[model].Max);

    public Contents ContentsOf(int model) => _contents is { } c && model < c.Count ? c[model] : Contents.Solid;

    public TraceResult Trace(int model, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        var result = new TraceResult { Fraction = 1f };
        Contents contents = ContentsOf(model);
        if ((contents & mask) != 0)
        {
            Box b = _boxes[model];
            ReadOnlySpan<ClipPlane> planes =
            [
                new(Vector3.UnitX, b.Max.X),
                new(-Vector3.UnitX, -b.Min.X),
                new(Vector3.UnitY, b.Max.Y),
                new(-Vector3.UnitY, -b.Min.Y),
                new(Vector3.UnitZ, b.Max.Z),
                new(-Vector3.UnitZ, -b.Min.Z),
            ];
            BrushClipper.Clip(planes, contents, start, end, mins, maxs, ref result);
        }

        BrushClipper.Finish(ref result, start, end);
        result.Model = model;
        return result;
    }

    public Contents PointContents(int model, Vector3 point)
    {
        Box b = _boxes[model];
        return b.Contains(point) ? ContentsOf(model) : Contents.None;
    }
}
