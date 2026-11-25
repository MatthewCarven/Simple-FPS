using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;

namespace SimpleFps.Core.Sounds;

/// <summary>Where a sound can be heard from: the clusters and areas its spot touches, leaving out solid.</summary>
public readonly record struct SoundSpot(int[] Clusters, int[] Areas);

/// <summary>
/// Which sounds reach a listener, decided from the map's tree and visibility data the way the
/// original game's server decided which sounds to send each player (Matthew chose this over
/// distance alone, 2026-11-25). A looping sound needs its spot to be in sight from around the
/// listener's eye and within 400 units. A one-off sound needs the listener to be where its spot
/// can be heard, unless its attenuation is none, which is heard everywhere.
/// </summary>
/// <remarks>
/// Closed doors cut sounds off too, as in the original: a sound is heard only when its area and
/// the listener's are joined through open area portals (<see cref="AreaLinks"/>).
/// </remarks>
public sealed class Hearing
{
    /// <summary>The original never sent a looping sound with no model of its own from farther than this.</summary>
    public const float LoopRange = 400f;

    /// <summary>What can be seen from anywhere in a box this far round the eye counts, so a wall right at your nose doesn't cut sounds out.</summary>
    private const float EyeReach = 8f;

    /// <summary>A spot is linked into the tree with a box this far round it, as the original linked a point.</summary>
    private const float SpotReach = 1f;

    private readonly CollisionData _map;
    private readonly MapVisibility _visibility;
    private readonly int _headNode;
    private readonly byte[] _seen;
    private readonly AreaLinks? _links;
    private readonly List<int> _leaves = [];
    private readonly List<int> _listenerAreas = [];
    private readonly Stack<int> _pending = new();
    private bool _seesAnything;
    private int _listenerCluster = -1;

    /// <param name="links">Which areas doors leave joined, or null to count them all as joined.</param>
    public Hearing(CollisionData map, MapVisibility visibility, AreaLinks? links = null)
    {
        _map = map;
        _visibility = visibility;
        _links = links;
        _headNode = map.Models.Length > 0 ? map.Models[0].HeadNode : 0;
        _seen = new byte[visibility.RowBytes];
    }

    /// <summary>Where the listener's ear is, from the last <see cref="Listen"/>.</summary>
    public Vector3 Listener { get; private set; }

    /// <summary>Moves the listener, and works out what can be seen from around their eye.</summary>
    public void Listen(Vector3 eye)
    {
        Listener = eye;
        _listenerCluster = ClusterAt(eye);
        _seen.AsSpan().Clear();
        _seesAnything = false;
        _listenerAreas.Clear();

        var reach = new Vector3(EyeReach);
        LeavesIn(eye - reach, eye + reach, _leaves);
        foreach (int leaf in _leaves)
        {
            int cluster = _map.Leaves[leaf].Cluster;
            _seesAnything |= cluster >= 0;
            _visibility.AddVisibleFrom(cluster, _seen);
            int area = _map.Leaves[leaf].Area;
            if (cluster >= 0 && area > 0 && !_listenerAreas.Contains(area))
            {
                _listenerAreas.Add(area);
            }
        }
    }

    /// <summary>The clusters a sound's spot touches, leaving out solid. A spot buried in a wall touches none and is never heard, as in the original.</summary>
    public int[] SpotClusters(Vector3 origin) => Spot(origin).Clusters;

    /// <summary>
    /// The clusters and areas a sound's spot touches, leaving out solid, within <paramref name="reach"/>
    /// of it on each axis, or a unit for a spot with no size.
    /// </summary>
    public SoundSpot Spot(Vector3 origin, Vector3 reach = default)
    {
        Vector3 around = Vector3.Max(reach, new Vector3(SpotReach));
        LeavesIn(origin - around, origin + around, _leaves);
        var clusters = new List<int>();
        var areas = new List<int>();
        foreach (int leaf in _leaves)
        {
            int cluster = _map.Leaves[leaf].Cluster;
            if (cluster < 0)
            {
                continue;
            }

            if (!clusters.Contains(cluster))
            {
                clusters.Add(cluster);
            }

            int area = _map.Leaves[leaf].Area;
            if (area > 0 && !areas.Contains(area))
            {
                areas.Add(area);
            }
        }

        return new SoundSpot([.. clusters], [.. areas]);
    }

    /// <summary>True if a looping sound at <paramref name="origin"/>, touching <paramref name="clusters"/>, reaches the listener. Areas aren't checked.</summary>
    public bool CanHearLoop(Vector3 origin, int[] clusters) => CanHearLoop(origin, new SoundSpot(clusters, []));

    /// <summary>True if a looping sound at <paramref name="origin"/>, touching <paramref name="spot"/>, reaches the listener.</summary>
    public bool CanHearLoop(Vector3 origin, SoundSpot spot)
    {
        int[] clusters = spot.Clusters;
        if (!AreasJoined(spot.Areas))
        {
            return false;
        }

        if (Vector3.Distance(origin, Listener) > LoopRange || !_seesAnything)
        {
            return false;
        }

        if (_visibility.ClusterCount == 0)
        {
            return clusters.Length > 0;
        }

        foreach (int cluster in clusters)
        {
            if (cluster < _visibility.ClusterCount && (_seen[cluster >> 3] & (1 << (cluster & 7))) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True if a one-off sound at <paramref name="origin"/> reaches the listener.</summary>
    public bool CanHearOnce(Vector3 origin, float attenuation)
    {
        if (attenuation == SoundFalloff.None)
        {
            return true;
        }

        int leaf = LeafAt(origin);
        int area = leaf >= 0 ? _map.Leaves[leaf].Area : 0;
        return _visibility.CanHear(ClusterAt(origin), _listenerCluster) && (area <= 0 || AreasJoined([area]));
    }

    /// <summary>True if any of a sound's areas is joined to any of the listener's, or either has none to go on.</summary>
    private bool AreasJoined(int[] areas)
    {
        if (_links is null || areas.Length == 0 || _listenerAreas.Count == 0)
        {
            return true;
        }

        foreach (int mine in _listenerAreas)
        {
            foreach (int theirs in areas)
            {
                if (_links.Joined(mine, theirs))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The cluster of the leaf a point is in, or -1 for solid or outside the map.</summary>
    public int ClusterAt(Vector3 point)
    {
        int leaf = LeafAt(point);
        return leaf >= 0 ? _map.Leaves[leaf].Cluster : -1;
    }

    /// <summary>The leaf a point is in. A point on a plane goes to its front.</summary>
    public int LeafAt(Vector3 point)
    {
        if (_map.Nodes.Length == 0)
        {
            return _map.Leaves.Length > 0 ? 0 : -1;
        }

        int node = _headNode;
        while (node >= 0)
        {
            ref readonly BspNode n = ref _map.Nodes[node];
            ref readonly BspPlane plane = ref _map.Planes[n.PlaneIndex];
            node = Vector3.Dot(plane.Normal, point) - plane.Distance < 0 ? n.BackChild : n.FrontChild;
        }

        return -1 - node;
    }

    /// <summary>Every leaf a box touches, into <paramref name="leaves"/>, which is cleared first.</summary>
    public void LeavesIn(Vector3 mins, Vector3 maxs, List<int> leaves)
    {
        leaves.Clear();
        if (_map.Nodes.Length == 0)
        {
            if (_map.Leaves.Length > 0)
            {
                leaves.Add(0);
            }

            return;
        }

        _pending.Clear();
        _pending.Push(_headNode);
        while (_pending.Count > 0)
        {
            int node = _pending.Pop();
            if (node < 0)
            {
                leaves.Add(-1 - node);
                continue;
            }

            ref readonly BspNode n = ref _map.Nodes[node];
            ref readonly BspPlane plane = ref _map.Planes[n.PlaneIndex];
            (float far, float near) = Reach(plane.Normal, mins, maxs);
            if (far >= plane.Distance)
            {
                _pending.Push(n.FrontChild);
            }

            if (near < plane.Distance)
            {
                _pending.Push(n.BackChild);
            }
        }
    }

    /// <summary>How far along a plane's normal a box's farthest and nearest corners are.</summary>
    private static (float Far, float Near) Reach(Vector3 normal, Vector3 mins, Vector3 maxs)
    {
        Vector3 far = new(normal.X < 0 ? mins.X : maxs.X, normal.Y < 0 ? mins.Y : maxs.Y, normal.Z < 0 ? mins.Z : maxs.Z);
        Vector3 near = new(normal.X < 0 ? maxs.X : mins.X, normal.Y < 0 ? maxs.Y : mins.Y, normal.Z < 0 ? maxs.Z : mins.Z);
        return (Vector3.Dot(normal, far), Vector3.Dot(normal, near));
    }
}
