using System.Runtime.InteropServices;

namespace SimpleFps.Core.Bsp;

/// <summary>One of a map's areas: where its run of portals starts in <see cref="MapAreas.Portals"/>, and how many.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct BspArea(int PortalCount, int FirstPortal);

/// <summary>A portal out of an area: the portal's number, which a <c>func_areaportal</c>'s <c>style</c> names, and the area beyond.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct BspAreaPortal(int Portal, int OtherArea);

/// <summary>
/// A map's areas: the parts the map compiler split it into at its area portals, which are where
/// doors stand. Each leaf of the map's tree says which area it's in. Area 0 is solid, outside them all.
/// </summary>
public sealed class MapAreas(BspArea[] areas, BspAreaPortal[] portals)
{
    public static readonly MapAreas None = new([], []);

    public BspArea[] Areas { get; } = areas;

    public BspAreaPortal[] Portals { get; } = portals;
}

/// <summary>
/// Which of a map's areas are joined right now. Every portal starts closed, as in the original,
/// and doors open and close them. Two areas are joined when a run of open portals links them. A
/// map with no area data counts every area as joined.
/// </summary>
public sealed class AreaLinks
{
    private readonly MapAreas _areas;
    private readonly bool[] _open;
    private readonly int[] _group;
    private bool _stale = true;

    public AreaLinks(MapAreas areas)
    {
        _areas = areas;
        int highest = areas.Portals.Length == 0 ? -1 : areas.Portals.Max(p => p.Portal);
        _open = new bool[highest + 1];
        _group = new int[areas.Areas.Length];
    }

    /// <summary>Goes up by one every time a portal opens or closes, for anyone keeping results.</summary>
    public int Changes { get; private set; }

    public int PortalCount => _open.Length;

    public bool IsOpen(int portal) => portal >= 0 && portal < _open.Length && _open[portal];

    public void SetOpen(int portal, bool open)
    {
        if (portal < 0 || portal >= _open.Length || _open[portal] == open)
        {
            return;
        }

        _open[portal] = open;
        _stale = true;
        Changes++;
    }

    /// <summary>True if sound can pass between two areas. Area 0, inside solid, joins only itself.</summary>
    public bool Joined(int a, int b)
    {
        if (a == b || _areas.Areas.Length <= 1)
        {
            return true;
        }

        if (a <= 0 || b <= 0 || a >= _group.Length || b >= _group.Length)
        {
            return false;
        }

        if (_stale)
        {
            Regroup();
        }

        return _group[a] == _group[b];
    }

    /// <summary>Floods out from each area through open portals, giving every area it reaches the same group.</summary>
    private void Regroup()
    {
        _stale = false;
        Array.Clear(_group);
        var pending = new Stack<int>();
        int group = 0;
        for (int start = 1; start < _group.Length; start++)
        {
            if (_group[start] != 0)
            {
                continue;
            }

            group++;
            _group[start] = group;
            pending.Push(start);
            while (pending.Count > 0)
            {
                BspArea area = _areas.Areas[pending.Pop()];
                for (int i = area.FirstPortal; i < area.FirstPortal + area.PortalCount && i < _areas.Portals.Length; i++)
                {
                    BspAreaPortal portal = _areas.Portals[i];
                    int other = portal.OtherArea;
                    if (IsOpen(portal.Portal) && other > 0 && other < _group.Length && _group[other] == 0)
                    {
                        _group[other] = group;
                        pending.Push(other);
                    }
                }
            }
        }
    }
}
