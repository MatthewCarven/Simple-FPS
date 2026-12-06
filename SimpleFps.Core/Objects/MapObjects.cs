using System.Globalization;
using System.Numerics;
using SimpleFps.Core.Bake;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Objects;

/// <summary>
/// A map's live objects: triggers, relays, counters, timers, teleporters, push and hurt zones,
/// sound spots, and the brush entities that stand or move (walls, pools, doors, lifts, buttons,
/// trains and spinning things), spawned from its entities and run inside the simulation a tick at
/// a time. Objects find each other by name: firing sets off everything its <c>target</c> names,
/// after <c>delay</c> seconds, takes out everything its <c>killtarget</c> names, and shows its
/// <c>message</c> to the player who set it off.
/// </summary>
/// <remarks>
/// Written from how these entities are documented to behave, not from the original game's code.
/// Entities flagged as not in deathmatch are left out, since deathmatch is the only game there is.
/// Everything here depends only on the map and the players, and random choices come from a fixed
/// seed, so a server and its clients will agree.
/// </remarks>
public sealed class MapObjects
{
    /// <summary>A chain of uses this deep is a loop in the map, and is cut off.</summary>
    private const int ChainLimit = 64;

    /// <summary>The old pad's base sat this far below a teleporter's origin, used when no floor is found.</summary>
    private const float PadDrop = 24f;

    private const float FloorSearch = 128f;

    /// <summary>A teleporter's origin can sit a little inside a raised step. Its floor is looked for this far up.</summary>
    private const float StepSearch = 32f;

    /// <summary>
    /// Lifts tried, smallest first, when an exit leaves a body touching or inside something. Most
    /// leave the feet exactly on the floor, which the smallest clears.
    /// </summary>
    private static readonly float[] ArrivalLifts = [ICollisionWorld.SurfaceGap, 1, 2, 4, 8, 16, 24, 32];

    private static readonly MoveSettings DefaultSettings = new();

    private const int PushReportTicks = GameInfo.TickRate * 3 / 2;

    /// <summary>Ground at least this level counts as a floor, as it does for movement.</summary>
    private const float WalkableNormalZ = 0.7f;

    /// <summary>Played with every message a player is shown, unless what showed it has a sound of its own.</summary>
    public const string MessageSound = "misc/talk1.wav";

    public const string TeleportSound = "misc/tele1.wav";

    /// <summary>The hum of a teleporter pad, as the original's pads hummed.</summary>
    public const string PadHum = "world/amb10.wav";

    public const string WindSound = "misc/windfly.wav";

    /// <summary>Classes that need nothing from us, so they aren't listed as unhandled.</summary>
    private static readonly HashSet<string> NothingToDo = new(StringComparer.Ordinal)
    {
        "worldspawn", "light", "func_group", "info_null", "info_notnull", "path_corner",
        "info_player_deathmatch", "info_player_start", "info_player_coop", "info_player_intermission",
        "misc_teleporter_dest", "target_speaker",
    };

    /// <summary>Keys any brush entity may carry that need nothing from us. Keys starting with an underscore are the map tools' too.</summary>
    private static readonly HashSet<string> CommonKeys = new(StringComparer.Ordinal)
    {
        "classname", "model", "origin", "targetname", "target", "killtarget", "delay", "message",
        "spawnflags", "angle", "angles", "team", "light", "style",
    };

    /// <summary>The keys each brush class reads, beyond the common ones. <c>dmg</c> is kept for milestone 5.</summary>
    private static readonly Dictionary<string, string[]> KeysRead = new(StringComparer.Ordinal)
    {
        ["func_door"] = ["speed", "wait", "lip", "dmg", "sounds", "health", "accel", "decel"],
        ["func_door_rotating"] = ["speed", "wait", "distance", "dmg", "sounds", "health", "accel", "decel"],
        ["func_water"] = ["speed", "wait", "lip", "sounds", "dmg"],
        ["func_door_secret"] = ["speed", "wait", "dmg", "health"],
        ["func_plat"] = ["speed", "accel", "decel", "lip", "height", "sounds", "dmg"],
        ["func_train"] = ["speed", "dmg", "noise"],
        ["func_rotating"] = ["speed", "dmg"],
        ["func_button"] = ["speed", "wait", "lip", "health", "sounds"],
        ["func_wall"] = [],
        ["func_areaportal"] = [],
    };

    private readonly List<MapObject> _objects = [];
    private readonly Dictionary<string, List<MapObject>> _named = new(StringComparer.Ordinal);
    private readonly List<TouchObject> _touchables = [];
    private readonly List<TouchObject> _touching = [];
    private readonly List<BrushObject> _brushes = [];
    private readonly Dictionary<int, BrushObject> _byModel = [];
    private readonly PriorityQueue<Action, (long Due, long Order)> _scheduled = new();
    private readonly List<MapEvent> _events = [];
    private readonly List<string> _problems = [];
    private readonly HashSet<string> _problemSet = new(StringComparer.Ordinal);
    private readonly Dictionary<int, long> _pushReportAt = [];
    private readonly List<Pickup> _pickups = [];
    private readonly List<Pickup> _wearing = [];
    private readonly ICollisionWorld? _world;
    private readonly IBrushModels? _models;
    private MoverCollision? _collision;
    private long _order;
    private int _depth;
    private uint _random = 0x9E3779B9u;

    /// <summary>Pickups' own dice, so picking a team's turn never shifts the choices trains make.</summary>
    private uint _pickupRandom = 0x7F4A7C15u;

    private MapObjects(ICollisionWorld? world, IBrushModels? models, MapAreas areas)
    {
        _world = world;
        _models = models;
        Links = new AreaLinks(areas);
    }

    /// <summary>Ticks since the map started.</summary>
    public long Ticks { get; private set; }

    /// <summary>Every live entity, in the map's order.</summary>
    public IReadOnlyList<MapObject> All => _objects;

    public IReadOnlyList<Teleporter> Teleporters { get; private set; } = [];

    public IReadOnlyList<PushZone> PushZones { get; private set; } = [];

    public IReadOnlyList<HurtZone> HurtZones { get; private set; } = [];

    /// <summary>Every gun, ammo, health and armour spot, in the map's order, whether or not it's a kind we build (5c).</summary>
    public IReadOnlyList<Pickup> Pickups => _pickups;

    /// <summary>Whoever gives players what pickups hold: the simulation in charge of this map, or null, when pickups never appear.</summary>
    internal IPickupTaker? Taker { get; private set; }

    /// <summary>Walls, pools, doors, lifts, buttons, trains and spinning things, in the map's order.</summary>
    public IReadOnlyList<BrushObject> Brushes => _brushes;

    /// <summary>What the map's objects want heard: their one-off sounds, and loops such as the sound spots' and moving doors'.</summary>
    public SoundEvents Sounds { get; } = new();

    /// <summary>The sound spots, as 4a reads them. Their loops are already in <see cref="Sounds"/>.</summary>
    public IReadOnlyList<TargetSpeaker> Speakers { get; private set; } = [];

    /// <summary>Which of the map's areas are joined, through area portals that doors open and close.</summary>
    public AreaLinks Links { get; }

    /// <summary>
    /// The map as players bump into it: the world plus every brush object where it is now. Null
    /// for a map with no world, in which case whoever moves players uses their own.
    /// </summary>
    public ICollisionWorld? Collision => (ICollisionWorld?)_collision ?? _world;

    /// <summary>Classes with no map object yet, and how many of each, most first.</summary>
    public IReadOnlyList<(string ClassName, int Count)> Unhandled { get; private set; } = [];

    /// <summary>Entities flagged as not in deathmatch, which were left out.</summary>
    public int LeftOut { get; private set; }

    /// <summary>Things in the map that can't work as written, each listed once.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>What happened on the last tick. Cleared as the next one starts.</summary>
    public IReadOnlyList<MapEvent> Events => _events;

    /// <summary>Every sound file the map's objects might play, for loading ahead of time.</summary>
    public IEnumerable<string> SoundFiles =>
        Speakers.Select(s => s.Sound)
            .Concat(_brushes.OfType<Mover>().SelectMany(m => m.Sounds.All))
            .Concat(Sounds.Loops.Select(l => l.Sound))
            .Concat(Teleporters.Count > 0 ? [TeleportSound] : [])
            .Concat(PushZones.Count > 0 ? [WindSound] : [])
            .Concat([MessageSound, .. TouchTrigger.Noises])
            .Distinct(StringComparer.Ordinal);

    /// <summary>A map with no objects, for worlds built by hand.</summary>
    public static MapObjects Empty() => new(null, null, MapAreas.None);

    public static MapObjects Spawn(BakedMap map, BspCollision world) => Spawn(map.Entities, world, world, map.Areas);

    /// <summary>Spawns over brush models that are each one solid box, given in model space, for maps built by hand.</summary>
    public static MapObjects Spawn(IReadOnlyList<BspEntity> entities, IReadOnlyList<Box> models, ICollisionWorld? world) =>
        Spawn(entities, new BoxModels(models), world);

    /// <param name="entities">The map's entities, with any override applied.</param>
    /// <param name="models">The map's brush models, where model 0 is the world.</param>
    /// <param name="world">
    /// The world's own brushes. Finds the floor under teleporter pads and a clear spot at each
    /// exit, and is what brush objects shove players against. Without one, pads sit where the old
    /// pad's base did, exits are taken as they are, and only brush objects block.
    /// </param>
    /// <param name="areas">The map's areas and the portals between them, or none to count every area as joined.</param>
    public static MapObjects Spawn(IReadOnlyList<BspEntity> entities, IBrushModels models, ICollisionWorld? world, MapAreas? areas = null)
    {
        var map = new MapObjects(world, models, areas ?? MapAreas.None);
        Dictionary<int, TargetSpeaker> speakers = [];
        map.Speakers = TargetSpeakers.Start(entities, map.Sounds);
        foreach (TargetSpeaker speaker in map.Speakers)
        {
            speakers[speaker.Entity] = speaker;
        }

        for (int i = 0; i < entities.Count; i++)
        {
            BspEntity entity = entities[i];
            if ((EntityKeys.AllFlags(entity) & EntityKeys.NotInDeathmatch) != 0)
            {
                map.LeftOut++;
                continue;
            }

            MapObject made = map.Make(i, entity, models, speakers);
            map._objects.Add(made);
            if (made is TouchObject touchable)
            {
                map._touchables.Add(touchable);
            }

            if (made is Pickup pickup)
            {
                map._pickups.Add(pickup);
            }

            if (made is BrushObject brush)
            {
                map._brushes.Add(brush);
                map._byModel[brush.Model] = brush;
                map.CheckKeys(brush);
            }

            if (made.TargetName is { } name)
            {
                if (!map._named.TryGetValue(name, out List<MapObject>? list))
                {
                    map._named[name] = list = [];
                }

                list.Add(made);
            }
        }

        if (map._brushes.Count > 0)
        {
            map._collision = new MoverCollision(world ?? EmptyWorld.Instance, models, map._brushes);
        }

        map.Teleporters = map._objects.OfType<Teleporter>().ToList();
        map.PushZones = map._objects.OfType<PushZone>().ToList();
        map.HurtZones = map._objects.OfType<HurtZone>().ToList();
        map.CountUnhandled();

        foreach (Teleporter teleporter in map.Teleporters)
        {
            map.FindExit(teleporter);
            if (teleporter.Pad is not null)
            {
                map.Sounds.AddLoop(PadHum, EntityKeys.Origin(teleporter.Fields), on: true);
            }
        }

        foreach (PushZone push in map.PushZones)
        {
            push.Floor = map.ZoneFloor(push.Volume);
        }

        map.JoinTeams();
        map.WireBrushes();
        foreach (BrushObject b in map._brushes)
        {
            // Wherever setting up put it, it starts still.
            b.StartTick();
        }

        foreach (MapObject o in map._objects)
        {
            switch (o)
            {
                case AlwaysTrigger always:
                    always.Start(map);
                    break;
                case RepeatTimer timer:
                    timer.Start(map);
                    break;
            }
        }

        return map;
    }

    /// <summary>One line for the log: what spawned, what isn't handled yet, and what was left out.</summary>
    public string Summary()
    {
        string counts = string.Join(", ", _objects
            .Where(o => o is not Placeholder)
            .GroupBy(o => o.ClassName)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key} {g.Count()}"));
        string unhandled = Unhandled.Count == 0 ? "nothing" : string.Join(", ", Unhandled.Select(u => $"{u.ClassName} {u.Count}"));
        return $"map objects: {(counts.Length > 0 ? counts : "none")}; not handled yet: {unhandled}; {LeftOut} left out as not for deathmatch";
    }

    /// <summary>The brush object with this model, or null for the world or a model nothing uses.</summary>
    public BrushObject? BrushWithModel(int model) =>
        model > 0 && _byModel.TryGetValue(model, out BrushObject? brush) ? brush : null;

    /// <summary>Sets off whatever a player ends the tick inside or against. Called after they've moved.</summary>
    /// <param name="settings">The server's movement settings, or the defaults if left out.</param>
    public void Touch(int player, ref PlayerState s, in MoveCommand cmd, MoveSettings? settings = null)
    {
        Vector3 min = s.Position + s.Mins;
        Vector3 max = s.Position + s.Maxs;
        foreach (BrushObject b in _brushes)
        {
            if (b.WantsTouches && b.Present && b.WorldBounds.Touches(min, max))
            {
                b.Touched(this, player);
            }
        }

        if (_touchables.Count == 0)
        {
            return;
        }

        // Everything touched is found first, so whatever one of them switches on waits for the next tick.
        _touching.Clear();
        foreach (TouchObject o in _touchables)
        {
            if (!o.Removed && o.Touchable && o.Volume.Touches(min, max))
            {
                _touching.Add(o);
            }
        }

        int teleports = s.Teleports;
        PlayerState before = s;
        foreach (TouchObject o in _touching)
        {
            if (!o.Removed && o.Touchable)
            {
                o.Touch(this, player, ref s, before, cmd, settings ?? DefaultSettings);

                // The rest were found where the player was, not where they are now.
                if (s.Teleports != teleports)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Gives a player the speed of whatever they've just stepped off, and takes away the flat speed
    /// of whatever they've just landed on, so their own speed is always relative to what they stand
    /// on (Matthew, 2026-11-25: all of it carries, every way off). Called after they've moved.
    /// </summary>
    /// <param name="before">The player as the tick began.</param>
    public void Ride(ref PlayerState s, in PlayerState before)
    {
        if (s.GroundMover == before.GroundMover)
        {
            return;
        }

        if (BrushWithModel(before.GroundMover) is { } left)
        {
            s.Velocity += left.VelocityAt(before.Position);
        }

        if (BrushWithModel(s.GroundMover) is { } landed)
        {
            // Up and down are the ground's business: standing zeroes them anyway.
            Vector3 under = landed.VelocityAt(s.Position);
            s.Velocity -= new Vector3(under.X, under.Y, 0);
        }
    }

    /// <summary>Forgets the last tick's events. The simulation calls this as each tick starts.</summary>
    public void ClearEvents() => _events.Clear();

    /// <summary>Moves the clock on a tick and runs what was waiting for it, with no players to move.</summary>
    public void Advance() => Advance([]);

    /// <summary>
    /// Moves the clock on a tick, runs whatever was waiting for it (delays and timers), then moves
    /// every brush object that wants to move, carrying and shoving <paramref name="players"/>.
    /// </summary>
    public void Advance(Span<PlayerState> players)
    {
        Ticks++;
        while (_scheduled.TryPeek(out Action? action, out (long Due, long Order) when) && when.Due <= Ticks)
        {
            _scheduled.Dequeue();
            action();
        }

        WatchWearing(players);
        foreach (BrushObject b in _brushes)
        {
            b.StartTick();
        }

        foreach (BrushObject b in _brushes)
        {
            if (b.Removed || b.Propose(this) is not { } next)
            {
                continue;
            }

            int blocker = next == b.Pose ? -1 : Push(b, next, players);
            if (blocker < 0)
            {
                b.Moved(this);
            }
            else
            {
                b.Blocked(this, blocker);
            }
        }
    }

    /// <summary>The first live object with this name, as the original game looked things up.</summary>
    public MapObject? FirstNamed(string? name) => Named(name).FirstOrDefault(o => !o.Removed);

    /// <summary>Every object with this name, in the map's order, including removed ones.</summary>
    public IReadOnlyList<MapObject> Named(string? name) =>
        name is not null && _named.TryGetValue(name, out List<MapObject>? list) ? list : [];

    /// <summary>A live object with this name, picked from the map's fixed sequence when several share it, as trains pick forks in their path.</summary>
    internal MapObject? PickNamed(string? name)
    {
        IReadOnlyList<MapObject> all = Named(name);
        if (all.Count <= 1)
        {
            return all.Count == 1 && !all[0].Removed ? all[0] : null;
        }

        List<MapObject> live = all.Where(o => !o.Removed).ToList();
        if (live.Count == 0)
        {
            return null;
        }

        int pick = (int)((Spread() + 1f) / 2f * live.Count);
        return live[Math.Clamp(pick, 0, live.Count - 1)];
    }

    /// <summary>Fires an object: its targets, killtargets and message, now or after its delay.</summary>
    internal void UseTargets(MapObject source, int activator) =>
        UseTargets(source, source.Target, activator, source.KillTarget, source.Message);

    /// <summary>Fires the objects with one name on an object's behalf, after its delay, as a path corner fires its <c>pathtarget</c>.</summary>
    internal void UseTargets(MapObject source, string target, int activator) =>
        UseTargets(source, target, activator, null, null);

    internal void Schedule(int ticks, Action action) =>
        _scheduled.Enqueue(action, (Ticks + Math.Max(ticks, 1), _order++));

    internal void Remove(MapObject o)
    {
        if (!o.Removed)
        {
            o.Removed = true;
            if (o is Mover mover)
            {
                mover.Vanish(this);
            }

            Report(new MapEvent(MapEventKind.Removed, o.Entity, -1));
        }
    }

    internal void Report(MapEvent e) => _events.Add(e);

    /// <summary>
    /// Words for a player, with a sound that follows them: <paramref name="sound"/>, or the
    /// original's talk sound. Nothing happens when it was the world that set things off.
    /// </summary>
    internal void Say(int player, string text, string? sound = null)
    {
        if (player >= 0)
        {
            Report(new MapEvent(MapEventKind.Message, -1, player, text));
            Sounds.Play(new SoundEvent(sound ?? MessageSound, Vector3.Zero, Player: player));
        }
    }

    /// <summary>A brush object's one-off sound from its middle, fading as the original's did, and cutting off its last one.</summary>
    internal void PlayFrom(BrushObject b, string? sound)
    {
        if (sound is not null)
        {
            Sounds.Play(new SoundEvent(sound, b.Centre, 1f, SoundFalloff.Static, Emitter: b.Entity + 1, ThroughWalls: true));
        }
    }

    internal void Teleported(int entity, int player, Vector3 from, Vector3 to)
    {
        Sounds.Play(new SoundEvent(TeleportSound, from));
        Sounds.Play(new SoundEvent(TeleportSound, to));
        Report(new MapEvent(MapEventKind.Teleported, entity, player));
    }

    internal void PushedNow(int entity, int player)
    {
        if (!_pushReportAt.TryGetValue(player, out long at) || Ticks >= at)
        {
            _pushReportAt[player] = Ticks + PushReportTicks;
            Report(new MapEvent(MapEventKind.Pushed, entity, player));
            Sounds.Play(new SoundEvent(WindSound, Vector3.Zero, Player: player));
        }
    }

    internal void SetPortal(int portal, bool open) => Links.SetOpen(portal, open);

    /// <summary>A random number from -1 up to 1, the same sequence every time the map starts.</summary>
    internal float Spread()
    {
        // xorshift32: small, and the same on every machine.
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return ((_random >> 8) / (float)(1 << 23)) - 1f;
    }

    /// <summary>
    /// Lifts a body that would arrive touching or inside something to the lowest clear spot above.
    /// If none is near, it's left for movement to push clear, as it does anyone stuck.
    /// </summary>
    internal Vector3 Settle(Vector3 position, in PlayerState s)
    {
        ICollisionWorld? world = Collision;
        if (world is null || !world.Trace(position, position, s.Mins, s.Maxs, Contents.PlayerSolid).StartSolid)
        {
            return position;
        }

        foreach (float lift in ArrivalLifts)
        {
            Vector3 raised = position + (Vector3.UnitZ * lift);
            if (!world.Trace(raised, raised, s.Mins, s.Maxs, Contents.PlayerSolid).StartSolid)
            {
                return raised;
            }
        }

        return position;
    }

    internal void Problem(string text)
    {
        if (_problemSet.Add(text))
        {
            _problems.Add(text);
        }
    }

    /// <summary>
    /// Puts a simulation in charge of the map's pickups: each learns what it hands out, the kinds we
    /// build appear (or wait to be triggered), and each team puts out one of its members, picked at
    /// random among the kinds we build (Matthew, 2026-12-07). The rest stay listed as not handled yet.
    /// </summary>
    internal void Stock(IPickupTaker taker)
    {
        Taker = taker;
        _wearing.Clear();
        foreach (Pickup p in _pickups)
        {
            p.Team = [];
            p.Stock(taker.Identify(p.ClassName));
            if (!p.Handled)
            {
                continue;
            }

            if (p.AppearsWhenTriggered && p.TargetName is null)
            {
                Problem($"{p.ClassName} at {Where(p.Fields)} appears only when triggered, but has no name, so it never appears");
            }

            foreach (string key in p.Fields.Fields.Keys)
            {
                if (!key.StartsWith('_') && !CommonKeys.Contains(key) && key != "count")
                {
                    Problem($"{p.ClassName} has key \"{key}\", which nothing reads, so it has no effect");
                }
            }
        }

        foreach (IGrouping<string, Pickup> team in _pickups
            .Where(p => p.Handled && p.Fields["team"] is not null)
            .GroupBy(p => p.Fields["team"]!, StringComparer.Ordinal))
        {
            List<Pickup> members = team.ToList();
            if (members.Count < 2)
            {
                continue;
            }

            foreach (Pickup p in members)
            {
                p.Team = members;
            }

            List<Pickup> taking = members.Where(p => p.InPlay).ToList();
            if (taking.Count > 1)
            {
                Pickup first = taking[(int)(NextPickupRandom() % (uint)taking.Count)];
                foreach (Pickup p in taking.Where(p => p != first))
                {
                    p.Stand();
                }
            }
        }

        CountUnhandled();
    }

    /// <summary>A player picked something up: word for the game, its sound, its targets, and when it comes back.</summary>
    internal void PickedUp(Pickup p, int player, PickupTaken taken, int spawns)
    {
        Report(new MapEvent(MapEventKind.PickedUp, p.Entity, player, taken.Text));
        PlayAt(p, taken.Sound);
        UseTargets(p, player);
        if (taken.WearsOff)
        {
            p.StartWearing(player, spawns, taken.ComeBackTicks);
            _wearing.Add(p);
        }
        else
        {
            Schedule(taken.ComeBackTicks, () => p.ComeBack(this));
        }
    }

    /// <summary>Whose turn it is at a team's spot: any of the team still in play, picked at random, or just this one.</summary>
    internal Pickup PickTurn(Pickup p)
    {
        List<Pickup> taking = p.Team.Where(m => m.InPlay).ToList();
        return taking.Count > 1 ? taking[(int)(NextPickupRandom() % (uint)taking.Count)] : p;
    }

    /// <summary>A pickup's sound from its middle, cutting off its last one.</summary>
    internal void PlayAt(Pickup p, string? sound)
    {
        if (!string.IsNullOrEmpty(sound))
        {
            Sounds.Play(new SoundEvent(sound, p.Volume.Centre, Emitter: p.Entity + 1));
        }
    }

    /// <summary>
    /// Health that wears off starts counting down to coming back once the extra it gave is gone:
    /// its taker is back at 100 or below, dead, or gone.
    /// </summary>
    private void WatchWearing(Span<PlayerState> players)
    {
        for (int i = _wearing.Count - 1; i >= 0; i--)
        {
            Pickup p = _wearing[i];
            if (!p.Removed && p.Wearer < players.Length)
            {
                ref PlayerState w = ref players[p.Wearer];
                if (!w.Dead && w.Spawns == p.WearerSpawns && w.Health > Vitals.StartHealth)
                {
                    continue;
                }
            }

            _wearing.RemoveAt(i);
            if (!p.Removed)
            {
                Schedule(p.ComeBackTicks, () => p.ComeBack(this));
            }
        }
    }

    private uint NextPickupRandom()
    {
        _pickupRandom ^= _pickupRandom << 13;
        _pickupRandom ^= _pickupRandom >> 17;
        _pickupRandom ^= _pickupRandom << 5;
        return _pickupRandom;
    }

    private void CountUnhandled() =>
        Unhandled = _objects
            .Where(o => !o.Handled)
            .GroupBy(o => o.ClassName)
            .Select(g => (g.Key, g.Count()))
            .OrderByDescending(g => g.Item2)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

    private static string Where(BspEntity e) =>
        e["model"] is { } model ? model : EntityKeys.Origin(e).ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>A brush entity's model number, or null if it names none that exists.</summary>
    private static int? ModelOf(BspEntity e, IBrushModels models)
    {
        string? model = e["model"];
        if (model is not ['*', ..]
            || !int.TryParse(model.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            || index <= 0
            || index >= models.Count)
        {
            return null;
        }

        return index;
    }

    /// <summary>A brush entity's volume where it was built: its model's bounds, moved by its origin if it has one.</summary>
    private static Box VolumeOf(BspEntity e, int model, IBrushModels models)
    {
        (Vector3 mins, Vector3 maxs) = models.Bounds(model);
        return new Box(mins, maxs).Offset(EntityKeys.Origin(e));
    }

    /// <summary>Whether a player is inside anything solid, brush objects included.</summary>
    private bool Stuck(in PlayerState s) =>
        _collision!.Trace(s.Position, s.Position, s.Mins, s.Maxs, Contents.PlayerSolid).StartSolid;

    private bool InsideOf(BrushObject b, in PlayerState s) =>
        _collision!.TraceOne(b, s.Position, s.Position, s.Mins, s.Maxs, Contents.PlayerSolid).StartSolid;

    /// <summary>
    /// Moves a brush object to its next pose, carrying anyone standing on it and shoving anyone it
    /// would move into, by the same move. If that leaves anyone stuck, everything goes back and
    /// the player in the way is returned; otherwise -1. A rider that the move would leave stuck but
    /// who isn't in its way is simply left behind, as on a lift going down past a ledge.
    /// </summary>
    private int Push(BrushObject b, Pose next, Span<PlayerState> players)
    {
        Placement from = b.Placement;
        b.Place(next);
        if (!b.Solid || players.Length == 0 || _collision is null)
        {
            return -1;
        }

        Span<Vector3> was = stackalloc Vector3[Math.Min(players.Length, 64)];
        Span<bool> moved = stackalloc bool[was.Length];
        for (int i = 0; i < was.Length; i++)
        {
            ref PlayerState s = ref players[i];
            bool riding = s.OnGround && s.GroundMover == b.Model;
            if (!riding && !InsideOf(b, s))
            {
                continue;
            }

            was[i] = s.Position;
            moved[i] = true;
            s.Position = b.Carry(from, s.Position);
            if (!Stuck(s))
            {
                continue;
            }

            s.Position = was[i];
            moved[i] = false;
            if (!InsideOf(b, s))
            {
                continue;
            }

            for (int j = 0; j < i; j++)
            {
                if (moved[j])
                {
                    players[j].Position = was[j];
                }
            }

            b.Place(from.Pose);
            return i;
        }

        for (int i = 0; i < was.Length; i++)
        {
            if (moved[i])
            {
                players[i].Carried += players[i].Position - was[i];
            }
        }

        return -1;
    }

    private void UseTargets(MapObject source, string? target, int activator, string? killTarget, string? message)
    {
        if (source.Delay > 0)
        {
            Schedule(EntityKeys.Ticks(source.Delay), () => Fire(source, target, killTarget, message, activator));
        }
        else
        {
            Fire(source, target, killTarget, message, activator);
        }
    }

    /// <summary>The floor under a point, as the top of whatever is below it, or <paramref name="drop"/> below it without one.</summary>
    private Vector3 Floor(Vector3 origin, float drop = PadDrop)
    {
        Vector3 fallback = origin - (Vector3.UnitZ * drop);
        if (_world is null)
        {
            return fallback;
        }

        for (float up = 0; up <= StepSearch; up++)
        {
            Vector3 start = origin + (Vector3.UnitZ * up);
            TraceResult t = _world.Trace(start, start - (Vector3.UnitZ * (FloorSearch + up)), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid);
            if (!t.StartSolid)
            {
                return t.Hit ? t.End : fallback;
            }
        }

        return fallback;
    }

    /// <summary>
    /// The highest ground under a push zone, looked for on a 5 by 5 grid across it, from a little
    /// above its top, since some are buried in the floor they belong to, down to well below its
    /// bottom, since others float over theirs. Only ground inside its outline counts, so a ledge
    /// beside it isn't its floor, while a raised platform inside it is. Null if nothing is found.
    /// </summary>
    private float? ZoneFloor(Box volume)
    {
        if (_world is null)
        {
            return null;
        }

        const int Samples = 5;
        const float Below = 256f;
        const float ScanStep = 4f;
        const float Above = 32f;
        float? highest = null;
        Vector3 size = volume.Max - volume.Min;
        for (int i = 0; i < Samples; i++)
        {
            for (int j = 0; j < Samples; j++)
            {
                float x = volume.Min.X + (size.X * (i + 0.5f) / Samples);
                float y = volume.Min.Y + (size.Y * (j + 0.5f) / Samples);

                // Start from the first clear point down, since a zone can reach into walls.
                for (float z = volume.Max.Z + Above; z >= volume.Min.Z - Below; z -= ScanStep)
                {
                    var top = new Vector3(x, y, z);
                    TraceResult t = _world.Trace(top, new Vector3(x, y, volume.Min.Z - Below), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid);
                    if (t.StartSolid)
                    {
                        continue;
                    }

                    if (t.Hit && t.Normal.Z >= WalkableNormalZ)
                    {
                        highest = MathF.Max(highest ?? float.MinValue, t.End.Z);
                    }

                    break;
                }
            }
        }

        return highest;
    }

    private MapObject Make(int index, BspEntity e, IBrushModels models, Dictionary<int, TargetSpeaker> speakers)
    {
        string name = e.ClassName;
        switch (name)
        {
            case "trigger_relay":
                return new Relay(index, e);
            case "trigger_counter":
                return new Counter(index, e);
            case "trigger_always":
                return new AlwaysTrigger(index, e);
            case "func_timer":
                return new RepeatTimer(index, e);
            case "func_areaportal":
                return new AreaPortal(index, e);
            case "target_speaker":
                return speakers.TryGetValue(index, out TargetSpeaker? speaker) ? new Speaker(index, e, speaker) : new Placeholder(index, e, known: true);
            case "misc_teleporter":
            {
                Vector3 origin = EntityKeys.Origin(e);
                return new Teleporter(index, e, Teleporter.PadTouch.Offset(origin), Floor(origin));
            }
        }

        if (Pickup.IsPickupClass(name))
        {
            // Dropped to the floor below, as the original dropped them; with none near, it stays where its box's bottom was.
            return new Pickup(index, e, Floor(EntityKeys.Origin(e), Pickup.HalfWidth));
        }

        bool trigger = name is "trigger_multiple" or "trigger_once" or "trigger_push" or "trigger_hurt" or "trigger_teleport";
        bool brush = KeysRead.ContainsKey(name) && name != "func_areaportal";
        if (!trigger && !brush)
        {
            return new Placeholder(index, e, NothingToDo.Contains(name) || name.StartsWith("monster_", StringComparison.Ordinal));
        }

        if (ModelOf(e, models) is not { } model)
        {
            Problem($"{name} at {Where(e)} has no usable model, so it does nothing");
            return new Placeholder(index, e, known: true);
        }

        if (brush)
        {
            return name switch
            {
                "func_door" or "func_door_rotating" or "func_water" => Door.Make(index, e, model, models),
                "func_door_secret" => new SecretDoor(index, e, model, models),
                "func_plat" => new Plat(index, e, model, models),
                "func_train" => new Train(index, e, model, models),
                "func_rotating" => new Spinner(index, e, model, models),
                "func_button" => new Button(index, e, model, models),
                _ => new Wall(index, e, model, models),
            };
        }

        Box volume = VolumeOf(e, model, models);
        return name switch
        {
            "trigger_multiple" => new TouchTrigger(index, e, volume, once: false),
            "trigger_once" => new TouchTrigger(index, e, volume, once: true),
            "trigger_push" => new PushZone(index, e, volume),
            "trigger_hurt" => new HurtZone(index, e, volume),
            _ => new Teleporter(index, e, volume, pad: null),
        };
    }

    /// <summary>Lists the keys a brush entity carries that nothing reads, once per class and key in a map.</summary>
    private void CheckKeys(BrushObject brush)
    {
        if (!KeysRead.TryGetValue(brush.ClassName, out string[]? read))
        {
            return;
        }

        foreach (string key in brush.Fields.Fields.Keys)
        {
            if (!key.StartsWith('_') && !CommonKeys.Contains(key) && Array.IndexOf(read, key) < 0)
            {
                Problem($"{brush.ClassName} has key \"{key}\", which nothing reads, so it's left out");
            }
        }
    }

    /// <summary>
    /// Doors with the same <c>team</c> move as one, led by the first in the map. Speeds are shared
    /// out so they all take as long as the shortest move would at the leader's speed, so they
    /// arrive together. Only the leader makes any sound. Trains in a team each run their own path,
    /// and only the first is heard.
    /// </summary>
    private void JoinTeams()
    {
        foreach (IGrouping<string, Mover> team in _brushes.OfType<Mover>()
            .Where(m => m.Fields["team"] is not null)
            .GroupBy(m => m.Fields["team"]!, StringComparer.Ordinal))
        {
            bool first = true;
            foreach (Mover m in team)
            {
                m.Quiet = !first;
                first = false;
            }

            List<Door> doors = team.OfType<Door>().ToList();
            if (doors.Count < 2)
            {
                continue;
            }

            foreach (Door door in doors)
            {
                door.Team = doors;
            }

            float shortest = doors.Where(d => d.Distance > 0).Select(d => d.Distance).DefaultIfEmpty(0).Min();
            Door leader = doors[0];
            if (shortest <= 0)
            {
                continue;
            }

            float seconds = shortest / leader.Speed;
            foreach (Door door in doors.Where(d => d.Distance > 0))
            {
                door.Speed = door.Distance / seconds;
            }
        }
    }

    /// <summary>Gives doors their opening spaces and portals, lifts their calling spaces, and trains their paths.</summary>
    private void WireBrushes()
    {
        foreach (BrushObject b in _brushes)
        {
            switch (b)
            {
                case Door door:
                    WireDoor(door);
                    break;
                case SecretDoor secret:
                    secret.Portals.AddRange(PortalsNamed(secret.Target));
                    if (secret.NeedsShooting && secret.TargetName is null)
                    {
                        Problem($"func_door_secret at {Where(secret.Fields)} opens to a shot, which waits for milestone 5");
                    }

                    break;
                case Plat plat:
                    _touchables.Add(new PlatField(plat));
                    break;
                case Train train when !train.Start(this):
                    Problem($"func_train at {Where(train.Fields)} targets \"{train.Target}\", which names nothing, so it stays put");
                    break;
                case Button { NeedsShooting: true, TargetName: null } button:
                    Problem($"func_button at {Where(button.Fields)} is pressed by a shot, which waits for milestone 5");
                    break;
            }
        }
    }

    private void WireDoor(Door door)
    {
        door.Portals.AddRange(PortalsNamed(door.Target));
        door.Start(this);
        if (door.Leader != door || door.Type == Door.Kind.Water)
        {
            return;
        }

        if (door.NeedsShooting)
        {
            if (door.TargetName is null)
            {
                Problem($"{door.ClassName} at {Where(door.Fields)} opens to a shot, which waits for milestone 5");
            }

            return;
        }

        if (door.TargetName is not null)
        {
            return;
        }

        Box space = door.WorldBounds;
        foreach (Door mate in door.Team)
        {
            space = space.Union(mate.WorldBounds);
        }

        _touchables.Add(new DoorField(door, space.Grow(new Vector3(DoorField.Reach, DoorField.Reach, 0))));
    }

    private IEnumerable<AreaPortal> PortalsNamed(string? name)
    {
        foreach (AreaPortal portal in Named(name).OfType<AreaPortal>())
        {
            portal.DoorControlled = true;
            yield return portal;
        }
    }

    private void FindExit(Teleporter teleporter)
    {
        string where = Where(teleporter.Fields);
        if (teleporter.Target is not { } target)
        {
            Problem($"{teleporter.ClassName} at {where} has no target, so it goes nowhere");
            return;
        }

        if (FirstNamed(target) is not { } exit)
        {
            Problem($"{teleporter.ClassName} at {where} targets \"{target}\", which names nothing, so it goes nowhere");
            return;
        }

        teleporter.Exit = exit;
        if (exit is not Teleporter)
        {
            teleporter.ExitPad = Floor(EntityKeys.Origin(exit.Fields));
        }
    }

    private void Fire(MapObject source, string? target, string? killTarget, string? message, int activator)
    {
        if (message is not null)
        {
            Say(activator, MapCredits.Clean(message), source.Noise);
        }

        foreach (MapObject o in Named(killTarget))
        {
            Remove(o);
        }

        if (target is null)
        {
            return;
        }

        if (_depth >= ChainLimit)
        {
            Problem($"{source.ClassName} \"{source.TargetName}\" sets off a loop through \"{target}\", cut off {ChainLimit} deep");
            return;
        }

        _depth++;
        try
        {
            foreach (MapObject o in Named(target))
            {
                if (o == source)
                {
                    Problem($"{source.ClassName} at {Where(source.Fields)} targets itself, which is skipped");
                }
                else if (!o.Removed)
                {
                    o.Use(this, activator);
                }
            }
        }
        finally
        {
            _depth--;
        }
    }
}
