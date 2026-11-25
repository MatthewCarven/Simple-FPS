using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Objects;

/// <summary>
/// <c>func_wall</c>: a wall that's simply there, or, with any of flags 1, 2 or 4, one that comes
/// and goes when used. Flag 4 starts it there; flag 2 lets it come and go more than once (flag 4
/// implies it). The original crushed anything a wall appeared on, which waits for milestone 5;
/// for now movement pushes them out.
/// </summary>
public sealed class Wall : BrushObject
{
    private const int TriggerSpawn = 1;
    private const int Toggle = 2;
    private const int StartOn = 4;

    private readonly bool _switches;
    private readonly bool _toggles;
    private bool _there = true;
    private bool _usable = true;

    internal Wall(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        int flags = EntityKeys.Flags(fields);
        _switches = (flags & (TriggerSpawn | Toggle | StartOn)) != 0;
        if (_switches)
        {
            _toggles = (flags & (Toggle | StartOn)) != 0;
            _there = (flags & StartOn) != 0;
        }
    }

    /// <summary>Comes and goes when used, rather than simply being there.</summary>
    public bool Switches => _switches;

    private protected override bool IsThere => _there;

    internal override void Use(MapObjects map, int activator)
    {
        if (!_switches || !_usable)
        {
            return;
        }

        _there = !_there;
        _usable = _toggles;
    }
}

/// <summary>
/// <c>func_areaportal</c>: the gap between two of the map's areas, numbered by its <c>style</c>.
/// Sound only passes while it's open. A door that names it opens it while the door is away from
/// where it was built; otherwise using it opens or closes it. Every portal starts closed, as in
/// the original.
/// </summary>
public sealed class AreaPortal : MapObject
{
    internal AreaPortal(int entity, BspEntity fields)
        : base(entity, fields)
    {
        Number = (int)(fields.GetFloat("style") ?? 0f);
    }

    public int Number { get; }

    /// <summary>A door opens and closes it, so uses from elsewhere are left to the door.</summary>
    public bool DoorControlled { get; internal set; }

    internal override void Use(MapObjects map, int activator)
    {
        if (!DoorControlled)
        {
            map.SetPortal(Number, !map.Links.IsOpen(Number));
        }
    }
}

/// <summary>
/// <c>target_speaker</c>, made live: using a looping one turns it on or off, and using any other
/// plays its sound once (<see cref="TargetSpeakers.Use"/>).
/// </summary>
public sealed class Speaker : MapObject
{
    internal Speaker(int entity, BspEntity fields, TargetSpeaker speaker)
        : base(entity, fields)
    {
        Sound = speaker;
    }

    public TargetSpeaker Sound { get; }

    internal override void Use(MapObjects map, int activator) => TargetSpeakers.Use(Sound, map.Sounds);
}
