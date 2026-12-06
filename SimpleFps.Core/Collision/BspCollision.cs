using System.Numerics;
using SimpleFps.Core.Bsp;

namespace SimpleFps.Core.Collision;

/// <summary>
/// Collision against a map's world brushes. The map's tree finds the few brushes near a sweep.
/// Not safe to share between threads, because of the stamps that stop a brush being tested twice.
/// </summary>
public sealed class BspCollision : ICollisionWorld, IBrushModels
{
    private const int MaxTreeDepth = 1024;

    /// <summary>Widens the tree search a touch, so a box that only just reaches a plane still counts.</summary>
    private const float SearchMargin = 1f;

    /// <summary>
    /// A line this close to a plane, either side, counts as on both sides of it, so one grazing a
    /// plane still finds the brushes just beyond, whatever the rounding.
    /// </summary>
    private const float LineMargin = 1f;

    private readonly BspPlane[] _planes;
    private readonly BspNode[] _nodes;
    private readonly BspLeaf[] _leaves;
    private readonly ushort[] _leafBrushes;
    private readonly BspBrush[] _brushes;
    private readonly Contents[] _brushContents;
    private readonly ClipPlane[] _sides;
    private readonly int[] _stamps;
    private readonly BspModel[] _models;
    private readonly Contents?[] _modelContents;
    private readonly int _root;
    private int _stamp;

    /// <summary>Straight from a map file. The game uses the baked <see cref="CollisionData"/> instead.</summary>
    public BspCollision(Q2Bsp bsp)
        : this(CollisionData.From(bsp))
    {
    }

    public BspCollision(CollisionData data)
    {
        _planes = data.Planes;
        _nodes = data.Nodes;
        _leaves = data.Leaves;
        _leafBrushes = data.LeafBrushes;
        _brushes = data.Brushes;
        _brushContents = data.BrushContents;
        _sides = data.Sides;
        _stamps = new int[data.Brushes.Length];
        _models = data.Models;
        _modelContents = new Contents?[data.Models.Length];
        _root = data.Models[0].HeadNode;
    }

    /// <summary>
    /// True for a brush squashed flat, with two opposite sides in the same place. A few maps have
    /// these as compiler leftovers, some of them map-wide, and they'd act as invisible floors.
    /// </summary>
    internal static bool HasNoVolume(ReadOnlySpan<ClipPlane> sides)
    {
        const float Opposite = -0.9999f;

        for (int a = 0; a < sides.Length; a++)
        {
            for (int b = a + 1; b < sides.Length; b++)
            {
                if (Vector3.Dot(sides[a].Normal, sides[b].Normal) < Opposite
                    && sides[a].Distance + sides[b].Distance <= 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public int Count => _models.Length;

    public TraceResult Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask) =>
        TraceFrom(_root, start, end, mins, maxs, mask);

    public TraceResult Trace(int model, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        TraceResult result = TraceFrom(_models[model].HeadNode, start, end, mins, maxs, mask);
        result.Model = model;
        return result;
    }

    /// <summary>
    /// Walks the world's tree along the line, visiting only the leaves it passes through, nearest
    /// first, and stops going further once something nearer has been hit. A long shot across a big
    /// map touches a few dozen leaves this way, where a sweep's search takes in every brush in the
    /// box around the whole line.
    /// </summary>
    public TraceResult TraceLine(Vector3 start, Vector3 end, Contents mask)
    {
        var result = new TraceResult { Fraction = 1f };
        _stamp++;
        WalkLine(_root, 0f, 1f, start, end, new LineQuery(start, end, mask), ref result);
        BrushClipper.Finish(ref result, start, end);
        return result;
    }

    public Contents PointContents(Vector3 point) => PointContentsFrom(_root, point);

    public Contents PointContents(int model, Vector3 point) => PointContentsFrom(_models[model].HeadNode, point);

    public (Vector3 Mins, Vector3 Maxs) Bounds(int model) => (_models[model].Mins, _models[model].Maxs);

    /// <summary>Gathered from the brushes in the model's leaves the first time it's asked for.</summary>
    public Contents ContentsOf(int model)
    {
        if (_modelContents[model] is { } known)
        {
            return known;
        }

        Contents found = Contents.None;
        var pending = new Stack<int>();
        pending.Push(_models[model].HeadNode);
        while (pending.Count > 0)
        {
            int node = pending.Pop();
            if (node >= 0)
            {
                pending.Push(_nodes[node].FrontChild);
                pending.Push(_nodes[node].BackChild);
                continue;
            }

            ref readonly BspLeaf leaf = ref _leaves[-1 - node];
            for (int i = 0; i < leaf.LeafBrushCount; i++)
            {
                found |= _brushContents[_leafBrushes[leaf.FirstLeafBrush + i]];
            }
        }

        _modelContents[model] = found;
        return found;
    }

    private TraceResult TraceFrom(int headNode, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        var result = new TraceResult { Fraction = 1f };
        _stamp++;

        Vector3 low = Vector3.Min(start, end) + mins - new Vector3(SearchMargin);
        Vector3 high = Vector3.Max(start, end) + maxs + new Vector3(SearchMargin);
        Vector3 centre = (low + high) / 2f;
        Vector3 half = (high - low) / 2f;

        Span<int> stack = stackalloc int[MaxTreeDepth];
        int depth = 0;
        stack[depth++] = headNode;

        while (depth > 0)
        {
            int node = stack[--depth];
            if (node < 0)
            {
                ClipLeaf(-1 - node, start, end, mins, maxs, mask, ref result);
                continue;
            }

            ref readonly BspNode current = ref _nodes[node];
            ref readonly BspPlane plane = ref _planes[current.PlaneIndex];
            float distance = Vector3.Dot(plane.Normal, centre) - plane.Distance;
            float reach = Vector3.Dot(Vector3.Abs(plane.Normal), half);

            if (distance >= -reach)
            {
                stack[depth++] = current.FrontChild;
            }

            if (distance <= reach)
            {
                stack[depth++] = current.BackChild;
            }
        }

        BrushClipper.Finish(ref result, start, end);
        return result;
    }

    /// <summary>
    /// Visits the part of the line from <paramref name="a"/> to <paramref name="b"/>, which is the
    /// stretch from <paramref name="from"/> to <paramref name="to"/> of the whole line, below
    /// <paramref name="node"/>. Each brush met is clipped against the whole line, so the answer is
    /// exactly a sweep's; the walk only decides which brushes are worth clipping.
    /// </summary>
    private void WalkLine(int node, float from, float to, Vector3 a, Vector3 b, in LineQuery line, ref TraceResult result)
    {
        while (true)
        {
            // Something was hit before this stretch begins, so nothing in it can be nearer.
            if (result.Fraction < from)
            {
                return;
            }

            if (node < 0)
            {
                ClipLeaf(-1 - node, line.Start, line.End, Vector3.Zero, Vector3.Zero, line.Mask, ref result);
                return;
            }

            ref readonly BspNode current = ref _nodes[node];
            ref readonly BspPlane plane = ref _planes[current.PlaneIndex];
            float atA = Vector3.Dot(plane.Normal, a) - plane.Distance;
            float atB = Vector3.Dot(plane.Normal, b) - plane.Distance;
            float margin = LineMargin * (MathF.Abs(plane.Normal.X) + MathF.Abs(plane.Normal.Y) + MathF.Abs(plane.Normal.Z));
            if (atA >= margin && atB >= margin)
            {
                node = current.FrontChild;
                continue;
            }

            if (atA <= -margin && atB <= -margin)
            {
                node = current.BackChild;
                continue;
            }

            // The stretch reaches both sides. Each side gets the part of it within the margin of
            // that side, and the side it starts on goes first, so a hit there can spare the other.
            (float frontFrom, float frontTo) = Within(atA, atB - atA, -margin, above: true);
            (float backFrom, float backTo) = Within(atA, atB - atA, margin, above: false);
            bool startsFront = atA >= 0f;
            Visit(startsFront ? current.FrontChild : current.BackChild, startsFront ? frontFrom : backFrom, startsFront ? frontTo : backTo, from, to, a, b, line, ref result);
            Visit(startsFront ? current.BackChild : current.FrontChild, startsFront ? backFrom : frontFrom, startsFront ? backTo : frontTo, from, to, a, b, line, ref result);
            return;
        }
    }

    /// <summary>Walks the piece from <paramref name="lo"/> to <paramref name="hi"/> of the stretch, if there is one.</summary>
    private void Visit(int node, float lo, float hi, float from, float to, Vector3 a, Vector3 b, in LineQuery line, ref TraceResult result)
    {
        if (lo <= hi)
        {
            WalkLine(node, from + ((to - from) * lo), from + ((to - from) * hi), Vector3.Lerp(a, b, lo), Vector3.Lerp(a, b, hi), line, ref result);
        }
    }

    /// <summary>
    /// The piece of a stretch, from 0 to 1 along it, where the distance from a plane, which goes
    /// from <paramref name="start"/> and changes by <paramref name="change"/> along the stretch,
    /// stays above <paramref name="bound"/> (or below it). Empty when the first is after the second.
    /// </summary>
    private static (float From, float To) Within(float start, float change, float bound, bool above)
    {
        if (MathF.Abs(change) < 1e-9f)
        {
            return (above ? start >= bound : start <= bound) ? (0f, 1f) : (1f, 0f);
        }

        float crossing = (bound - start) / change;
        bool rising = change > 0f;
        return above == rising
            ? (MathF.Max(crossing, 0f), 1f)
            : (0f, MathF.Min(crossing, 1f));
    }

    private Contents PointContentsFrom(int headNode, Vector3 point)
    {
        int node = headNode;
        while (node >= 0)
        {
            ref readonly BspNode current = ref _nodes[node];
            ref readonly BspPlane plane = ref _planes[current.PlaneIndex];
            node = Vector3.Dot(plane.Normal, point) - plane.Distance < 0 ? current.BackChild : current.FrontChild;
        }

        return (Contents)_leaves[-1 - node].Contents;
    }

    /// <summary>The whole line being traced, carried down the walk.</summary>
    private readonly record struct LineQuery(Vector3 Start, Vector3 End, Contents Mask);

    private void ClipLeaf(int leaf, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask, ref TraceResult result)
    {
        ref readonly BspLeaf current = ref _leaves[leaf];
        for (int i = 0; i < current.LeafBrushCount; i++)
        {
            int index = _leafBrushes[current.FirstLeafBrush + i];
            if (_stamps[index] == _stamp)
            {
                continue;
            }

            _stamps[index] = _stamp;
            Contents contents = _brushContents[index];
            if ((contents & mask) != 0)
            {
                ref readonly BspBrush brush = ref _brushes[index];
                BrushClipper.Clip(_sides.AsSpan(brush.FirstSide, brush.SideCount), contents, start, end, mins, maxs, ref result);
            }
        }
    }
}
