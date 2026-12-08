using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SimpleFps.Core.Weapons;

/// <summary>
/// Which code fires a gun. Each new kind of behaviour is code; each new gun of a kind already built
/// is only data (PLAN.md, Weapons). The simulation fires them in <c>Simulation.Guns.cs</c>.
/// </summary>
public enum GunBehaviour
{
    /// <summary>Hits at once along a line, one line a pellet or bullet. Built at 5a.</summary>
    Instant,

    /// <summary>A glowing bolt that flies (5b).</summary>
    Bolt,

    /// <summary>A lobbed grenade that bounces and goes off (5b).</summary>
    Grenade,

    /// <summary>A rocket that flies straight and blasts (5b).</summary>
    Rocket,

    /// <summary>
    /// A slow, huge glowing ball that drains everyone it can see as it flies, then bursts with a wide
    /// blast and a flash (5b).
    /// </summary>
    Ball,
}

/// <summary>What a shot leaves in the air, for the game to draw. Every gun leaves hit marks where it lands.</summary>
public enum ShotTrail
{
    /// <summary>Nothing in the air: a shotgun's pellets show only where they land (Matthew, 2026-12-07).</summary>
    None,

    /// <summary>A short, fast streak for each bullet.</summary>
    Tracer,

    /// <summary>A straight beam from the muzzle to where the shot stopped, fading.</summary>
    Beam,
}

/// <summary>One kind of ammo, as the arsenal file declares it.</summary>
public sealed class AmmoKind
{
    public string Id { get; init; } = "";

    /// <summary>What the HUD calls it, such as "shells".</summary>
    public string Name { get; init; } = "";

    /// <summary>The map entity that hands it out, such as <c>ammo_shells</c> (5c).</summary>
    public string Spot { get; init; } = "";

    /// <summary>The most anyone can carry.</summary>
    public int Max { get; init; }

    /// <summary>
    /// How much you spawn with while the panel's "Spawn with every gun" is on, for testing, as
    /// everyone spawned before pickups (5c). Otherwise you spawn with only what your guns bring.
    /// </summary>
    public int Start { get; init; }

    /// <summary>How much one of its map spots hands out, unless the spot's <c>count</c> says otherwise. Tuned on the panel (5c).</summary>
    public int Pickup { get; set; }
}

/// <summary>
/// One gun, as the arsenal file declares it. The numbers with setters are tuned on the panel and
/// read by the simulation as they are at each shot; the rest are fixed by the file.
/// </summary>
public sealed class Gun
{
    /// <summary>Guns slower than this are treated as this slow, so a slider at 0 can't stop time.</summary>
    public const float SlowestShotsPerSecond = 0.05f;

    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    /// <summary>Its number key, 1 to 10, with 10 on the 0 key.</summary>
    public int Slot { get; init; }

    /// <summary>The map's weapon entity that hands it out, such as <c>weapon_shotgun</c>, or null for none.</summary>
    public string? Spot { get; init; }

    /// <summary>The ammo kind it uses, by id, or null for a gun that never runs out.</summary>
    [JsonPropertyName("ammo")]
    public string? AmmoId { get; init; }

    public int AmmoPerShot { get; init; } = 1;

    /// <summary>Ammo that comes with picking the gun up from its map spot, or spawning with it. Tuned on the panel (5c).</summary>
    public int PickupAmmo { get; set; }

    public GunBehaviour Behaviour { get; init; }

    /// <summary>Built and playable. A gun not ready yet is declared only: nobody holds it.</summary>
    public bool Ready { get; init; }

    /// <summary>How far an instant hit reaches, in map units.</summary>
    public float Range { get; init; } = 8192f;

    /// <summary>An instant hit that goes on through people, hitting each just as hard (Matthew, 2026-12-07), and stops only at the world.</summary>
    public bool PassThrough { get; init; }

    /// <summary>What each shot leaves in the air, drawn by the game.</summary>
    public ShotTrail Trail { get; init; }

    /// <summary>Sounds a shot makes, as files under the sound folder. With more than one, each shot picks one by the simulation's dice.</summary>
    public IReadOnlyList<string> Sounds { get; init; } = [];

    /// <summary>
    /// Sounds of a shot striking the world: an instant hit's, one a shot, wherever its first pellet
    /// or bullet struck; a round's that doesn't blast, where it stops; a grenade's, each time it
    /// bounces hard enough to hear.
    /// </summary>
    public IReadOnlyList<string> WallSounds { get; init; } = [];

    /// <summary>For a spinning gun, or one that whirs: the sound as the trigger goes down.</summary>
    public string? SpinUpSound { get; init; }

    /// <summary>For a spinning gun, or one that whirs: the sound as it's let go.</summary>
    public string? SpinDownSound { get; init; }

    /// <summary>Health each pellet, bullet or round takes away.</summary>
    public float Damage { get; set; }

    /// <summary>Lines an instant hit fires at once: 1 for a bullet, more for a shotgun.</summary>
    public int Pellets { get; set; } = 1;

    /// <summary>The most a pellet strays sideways from where you aim, in degrees. Most land nearer the middle.</summary>
    public float SpreadWide { get; set; }

    /// <summary>The most a pellet strays up or down from where you aim, in degrees.</summary>
    public float SpreadHigh { get; set; }

    /// <summary>How fast it fires with the trigger held; for a spinning gun, once it's spun up.</summary>
    public float ShotsPerSecond { get; set; } = 1f;

    /// <summary>
    /// For a gun that spins up: how fast it fires from rest, or 0 for a gun that doesn't spin. It
    /// fires at once at this rate and speeds up to <see cref="ShotsPerSecond"/> (Matthew, 2026-12-07).
    /// </summary>
    public float SpinFrom { get; set; }

    /// <summary>Seconds of holding the trigger to spin up from rest to full speed.</summary>
    public float SpinUpSeconds { get; set; }

    /// <summary>Seconds to spin all the way down once the trigger is let go, so a short gap keeps most of the speed.</summary>
    public float SpinDownSeconds { get; set; }

    public bool Spins => SpinFrom > 0f;

    /// <summary>Whether it makes a sound as the trigger goes down and another as it's let go: every spinning gun, and any with those sounds.</summary>
    public bool Whirs => Spins || SpinUpSound is not null || SpinDownSound is not null;

    /// <summary>Speed each shot pushes the shooter back along their aim, up to the recoil top speed.</summary>
    public float Kick { get; set; }

    /// <summary>Speed each pellet, bullet or round that hits adds to whoever it hits, along its line.</summary>
    public float Push { get; set; }

    /// <summary>
    /// How fast a flying round leaves the eye, in units a second, along the aim. Rounds never take on
    /// the shooter's own speed (Matthew, 2026-12-07), so aim stays predictable and hopping backwards
    /// while firing still sends them away at full speed.
    /// </summary>
    public float Speed { get; set; }

    /// <summary>
    /// Health a round's blast takes from someone at its centre. It falls off in a straight line to
    /// nothing at <see cref="BlastRadius"/>, as the shove does. Whoever the round struck takes
    /// <see cref="Damage"/> and <see cref="Push"/> instead.
    /// </summary>
    public float BlastDamage { get; set; }

    /// <summary>How far a blast reaches, from where the round went off to the middle of a body. 0 for a round that doesn't blast.</summary>
    public float BlastRadius { get; set; }

    /// <summary>Speed a blast adds to someone at its centre, away from it. Blasts aren't held to the recoil top speed.</summary>
    public float BlastPush { get; set; }

    /// <summary>Whether its rounds go off where they stop, hurting and shoving everyone in reach.</summary>
    public bool Blasts => BlastRadius > 0f;

    /// <summary>Whether it fires rounds that fly, rather than hitting at once.</summary>
    public bool Flies => Behaviour != GunBehaviour.Instant;

    /// <summary>Whether its rounds fall and bounce, as grenades do, rather than flying straight.</summary>
    public bool Falls => Behaviour == GunBehaviour.Grenade;

    /// <summary>For a grenade: speed added straight up as it leaves, on top of <see cref="Speed"/> along the aim, so a level shot lobs.</summary>
    public float Lob { get; set; }

    /// <summary>For a grenade: seconds from firing until it goes off, unless it touches someone first (Matthew, 2026-12-07).</summary>
    public float Fuse { get; set; }

    /// <summary>For a grenade: the share of its speed into a wall or floor it keeps coming back off it, 0 to 1.</summary>
    public float Bounce { get; set; }

    /// <summary>
    /// Seconds from the trigger until the shot goes, for a gun that winds up, or 0 for one that fires
    /// at once. A shot winding up can't be called off (Matthew, 2026-12-07): it goes along wherever
    /// its shooter aims as it's wound up, unless they die first. Its <see cref="Sounds"/> play as it
    /// starts winding up, and its kick comes as it goes.
    /// </summary>
    public float WindUp { get; set; }

    /// <summary>
    /// For the big blast's ball: health a second it drains while it flies from everyone living but
    /// its shooter that it can see within <see cref="DrainReach"/>, however near (Matthew,
    /// 2026-12-07: 25, so four seconds in a room with one kills). It takes a fifth of it at a time,
    /// five times a second.
    /// </summary>
    public float Drain { get; set; }

    /// <summary>How far the ball's drain reaches, from the ball to the middle of a body: about a room (Matthew, 2026-12-07: 500).</summary>
    public float DrainReach { get; set; }

    /// <summary>
    /// For the big blast: health its flash takes, as its ball bursts, from someone it can see right
    /// at the burst, falling off in a straight line to nothing at <see cref="FlashReach"/>. Everyone
    /// living is flashed but the shooter and whoever the ball struck, who takes
    /// <see cref="Damage"/> alone (Matthew, 2026-12-07). It comes on top of the blast and doesn't shove.
    /// </summary>
    public float FlashDamage { get; set; }

    /// <summary>How far the big blast's flash reaches, from the burst to the middle of a body.</summary>
    public float FlashReach { get; set; }

    public bool WindsUp => WindUp > 0f;

    /// <summary>Whether its rounds drain those they can see as they fly.</summary>
    public bool Drains => Drain > 0f && DrainReach > 0f;

    /// <summary>Whether its rounds flash everyone they can see as they burst.</summary>
    public bool Flashes => FlashDamage > 0f && FlashReach > 0f;

    /// <summary>A sound that loops from each round while it flies.</summary>
    public string? FlySound { get; init; }

    /// <summary>Sounds where a round goes off, one picked a blast by the simulation's dice.</summary>
    public IReadOnlyList<string> BlastSounds { get; init; } = [];

    /// <summary>The small light each round carries while it flies, if any.</summary>
    public GunLight? RoundLight { get; init; }

    /// <summary>The brief flash where a round goes off, if any.</summary>
    public GunLight? BlastLight { get; init; }

    /// <summary>Its place in <see cref="Arsenal.Guns"/>, which is how players and events name it.</summary>
    [JsonIgnore]
    public int Index { get; internal set; } = -1;

    /// <summary>Its ammo's place in <see cref="Arsenal.Ammo"/> and in a player's counts, or -1 if it never runs out.</summary>
    [JsonIgnore]
    public int Ammo { get; internal set; } = -1;

    /// <summary>Ticks between shots with the trigger held, which needn't be whole.</summary>
    public float TicksBetweenShots => TicksBetweenShotsAt(1f);

    /// <summary>Ticks between shots for a spinning gun spun up this far, from 0 to 1. The same at any spin for a gun that doesn't spin.</summary>
    public float TicksBetweenShotsAt(float spin)
    {
        float rate = Spins ? SpinFrom + ((ShotsPerSecond - SpinFrom) * Math.Clamp(spin, 0f, 1f)) : ShotsPerSecond;
        return GameInfo.TickRate / MathF.Max(rate, SlowestShotsPerSecond);
    }
}

/// <summary>
/// A small moving light for the game to draw, casting no shadow (PLAN.md, Lighting): one carried by
/// a flying round, or a blast's brief flash.
/// </summary>
public sealed class GunLight
{
    /// <summary>The most a light may reach and still count as small, in map units.</summary>
    public const float MostReach = 600f;

    /// <summary>Red, green and blue, each from 0 to 1.</summary>
    public IReadOnlyList<float> Colour { get; init; } = [1f, 1f, 1f];

    /// <summary>How far it reaches, in map units.</summary>
    public float Reach { get; init; }

    /// <summary>How long a blast's flash lasts. A round's light lasts as long as the round.</summary>
    public float Seconds { get; init; }
}

/// <summary>
/// Every gun and kind of ammo there is, read from the arsenal data file built into Core
/// (<c>Weapons/arsenal.json</c>). Each simulation reads its guns' numbers from one of these, so
/// the tuning panel's changes take effect at the next shot.
/// </summary>
public sealed class Arsenal
{
    /// <summary>A player's guns are kept as bits of one int.</summary>
    public const int MaxGuns = 32;

    /// <summary>Number keys 1 to 9, then 0 as slot 10.</summary>
    public const int Slots = 10;

    /// <summary>The nine weapon spots the maps were built around (TODO.md, milestone 5). Each hands out exactly one gun.</summary>
    public static readonly IReadOnlyList<string> WeaponSpots =
    [
        "weapon_shotgun",
        "weapon_supershotgun",
        "weapon_machinegun",
        "weapon_chaingun",
        "weapon_grenadelauncher",
        "weapon_rocketlauncher",
        "weapon_hyperblaster",
        "weapon_railgun",
        "weapon_bfg",
    ];

    /// <summary>The click of a gun with too little ammo for a shot.</summary>
    public const string EmptySound = "weapons/noammo.wav";

    private const string ResourceName = "SimpleFps.Core.Weapons.arsenal.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static string? _builtIn;

    private readonly Gun?[] _bySlot = new Gun?[Slots + 1];

    /// <summary>The file this was read from, which holds its defaults.</summary>
    private readonly string _source;

    private Arsenal(List<AmmoKind> ammo, List<Gun> guns, string source)
    {
        Ammo = ammo;
        Guns = guns;
        _source = source;
        foreach (Gun gun in guns)
        {
            _bySlot[gun.Slot] = gun;
        }
    }

    public IReadOnlyList<AmmoKind> Ammo { get; }

    public IReadOnlyList<Gun> Guns { get; }

    /// <summary>Every sound any gun can make, and the empty click, for loading ahead.</summary>
    public IEnumerable<string> SoundFiles => Guns
        .SelectMany(g => g.Sounds.Concat(g.WallSounds).Concat(g.BlastSounds).Concat(new[] { g.SpinUpSound, g.SpinDownSound, g.FlySound }.OfType<string>()))
        .Append(EmptySound)
        .Distinct(StringComparer.Ordinal);

    /// <summary>A fresh copy of the arsenal built into Core, with its default numbers.</summary>
    public static Arsenal Load()
    {
        if (_builtIn is null)
        {
            using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                ?? throw new InvalidDataException($"{ResourceName} isn't built into Core.");
            using var reader = new StreamReader(stream);
            _builtIn = reader.ReadToEnd();
        }

        return Parse(_builtIn);
    }

    /// <summary>Reads an arsenal file, and checks it hangs together.</summary>
    /// <exception cref="InvalidDataException">The file can't be read, or names things that don't fit.</exception>
    public static Arsenal Parse(string json)
    {
        ArsenalFile file;
        try
        {
            file = JsonSerializer.Deserialize<ArsenalFile>(json, ReadOptions) ?? throw new InvalidDataException("The arsenal file is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The arsenal file can't be read: {e.Message}", e);
        }

        if (file.Ammo.Count > AmmoCounts.Length)
        {
            throw new InvalidDataException($"{file.Ammo.Count} kinds of ammo, but a player can carry only {AmmoCounts.Length}.");
        }

        if (file.Guns.Count > MaxGuns)
        {
            throw new InvalidDataException($"{file.Guns.Count} guns, but a player can carry only {MaxGuns}.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (AmmoKind kind in file.Ammo)
        {
            if (!ids.Add("ammo:" + kind.Id))
            {
                throw new InvalidDataException($"Two kinds of ammo are called {kind.Id}.");
            }
        }

        var slots = new HashSet<int>();
        for (int i = 0; i < file.Guns.Count; i++)
        {
            Gun gun = file.Guns[i];
            gun.Index = i;
            if (!ids.Add(gun.Id))
            {
                throw new InvalidDataException($"Two guns are called {gun.Id}.");
            }

            if (gun.Slot is < 1 or > Slots || !slots.Add(gun.Slot))
            {
                throw new InvalidDataException($"{gun.Id} has slot {gun.Slot}, which is out of 1 to {Slots} or taken.");
            }

            if (gun.AmmoId is { } ammoId)
            {
                gun.Ammo = file.Ammo.FindIndex(k => k.Id == ammoId);
                if (gun.Ammo < 0)
                {
                    throw new InvalidDataException($"{gun.Id} uses {ammoId}, which isn't a kind of ammo.");
                }
            }

            if (gun.AmmoPerShot < 1 || gun.Pellets < 1)
            {
                throw new InvalidDataException($"{gun.Id} needs at least one round a shot and one pellet.");
            }

            if (gun.Ready && gun.Flies && gun.Speed <= 0f)
            {
                throw new InvalidDataException($"{gun.Id} fires rounds that fly, so it needs a speed.");
            }

            if (gun.Ready && gun.Falls && (gun.Fuse <= 0f || gun.Bounce is < 0f or > 1f))
            {
                throw new InvalidDataException($"{gun.Id} fires grenades, so it needs a fuse and a bounce from 0 to 1.");
            }

            if (gun.WindUp < 0f || gun.Drain < 0f || gun.DrainReach < 0f || gun.FlashDamage < 0f || gun.FlashReach < 0f)
            {
                throw new InvalidDataException($"{gun.Id} has a wind-up, drain or flash below nothing.");
            }

            foreach (GunLight light in new[] { gun.RoundLight, gun.BlastLight }.OfType<GunLight>())
            {
                if (light.Colour.Count != 3 || light.Colour.Any(c => c is < 0f or > 1f) || light.Reach is <= 0f or > GunLight.MostReach || light.Seconds < 0f)
                {
                    throw new InvalidDataException($"{gun.Id} has a light that isn't three colours from 0 to 1 with a reach up to {GunLight.MostReach}.");
                }
            }
        }

        return new Arsenal(file.Ammo, file.Guns, json);
    }

    /// <summary>The gun on a number key, 1 to 10, or null.</summary>
    public Gun? InSlot(int slot) => slot is >= 1 and <= Slots ? _bySlot[slot] : null;

    /// <summary>The gun a map's weapon spot hands out, or null.</summary>
    public Gun? ForSpot(string className) => Guns.FirstOrDefault(g => g.Spot == className);

    public Gun? Find(string id) => Guns.FirstOrDefault(g => g.Id == id);

    /// <summary>
    /// The panel's numbers that differ from the defaults, by gun id and then by setting, for saving
    /// apart from them. A number left at its default isn't saved, so a later change to the defaults
    /// still shows (5b: every number used to be saved, which hid new defaults behind old ones).
    /// </summary>
    public string TuningToJson()
    {
        Arsenal defaults = Parse(_source);
        var all = new Dictionary<string, Dictionary<string, float>>();
        foreach (Gun gun in Guns)
        {
            Gun original = defaults.Guns[gun.Index];
            Dictionary<string, float> changed = GunTunable.All
                .Where(t => t.Get(gun) != t.Get(original))
                .ToDictionary(t => t.Key, t => t.Get(gun));
            if (changed.Count > 0)
            {
                all[gun.Id] = changed;
            }
        }

        return JsonSerializer.Serialize(all, WriteOptions);
    }

    /// <summary>Puts back numbers saved by <see cref="TuningToJson"/>. Guns and settings it doesn't know are skipped, and so is a file it can't read.</summary>
    public void ApplyTuning(string json)
    {
        Dictionary<string, Dictionary<string, float>>? all;
        try
        {
            all = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, float>>>(json);
        }
        catch (JsonException)
        {
            return;
        }

        foreach ((string id, Dictionary<string, float> numbers) in all ?? [])
        {
            if (Find(id) is not { } gun)
            {
                continue;
            }

            foreach (GunTunable tunable in GunTunable.All)
            {
                if (numbers.TryGetValue(tunable.Key, out float value) && float.IsFinite(value))
                {
                    tunable.Set(gun, value);
                }
            }
        }
    }

    private sealed class ArsenalFile
    {
        public List<AmmoKind> Ammo { get; init; } = [];

        public List<Gun> Guns { get; init; } = [];
    }
}

/// <summary>One of a gun's numbers on the tuning panel.</summary>
/// <param name="Key">Its name in the saved tuning file.</param>
/// <param name="ShownFor">Whether the panel shows it for a gun, judged on the gun's defaults.</param>
/// <param name="Range">The slider's least, most and step, judged on the gun's defaults.</param>
public sealed record GunTunable(
    string Key,
    string Label,
    Func<Gun, float> Get,
    Action<Gun, float> Set,
    Func<Gun, bool> ShownFor,
    Func<Gun, (float Min, float Max, float Step)> Range)
{
    public static IReadOnlyList<GunTunable> All { get; } =
    [
        new("damage", "Damage a hit", g => g.Damage, (g, v) => g.Damage = MathF.Max(v, 0), _ => true,
            g => (0, Roomy(g.Damage, 10), 1)),
        new("pellets", "Pellets", g => g.Pellets, (g, v) => g.Pellets = Math.Max((int)MathF.Round(v), 1), g => g.Pellets > 1,
            g => (1, Roomy(g.Pellets, 4), 1)),
        new("spreadWide", "Spread sideways", g => g.SpreadWide, (g, v) => g.SpreadWide = MathF.Max(v, 0), g => g.Behaviour == GunBehaviour.Instant,
            g => (0, Roomy(g.SpreadWide, 5), 0.25f)),
        new("spreadHigh", "Spread up and down", g => g.SpreadHigh, (g, v) => g.SpreadHigh = MathF.Max(v, 0), g => g.Behaviour == GunBehaviour.Instant,
            g => (0, Roomy(g.SpreadHigh, 5), 0.25f)),
        new("shotsPerSecond", "Shots a second", g => g.ShotsPerSecond, (g, v) => g.ShotsPerSecond = MathF.Max(v, Gun.SlowestShotsPerSecond), _ => true,
            g => (0.1f, Roomy(g.ShotsPerSecond, 2), g.ShotsPerSecond > 4 ? 0.5f : 0.05f)),
        new("spinFrom", "Shots a second from rest", g => g.SpinFrom, (g, v) => g.SpinFrom = MathF.Max(v, 0), g => g.Spins,
            g => (0.5f, Roomy(g.SpinFrom, 10), 0.5f)),
        new("spinUpSeconds", "Seconds to spin up", g => g.SpinUpSeconds, (g, v) => g.SpinUpSeconds = MathF.Max(v, 0), g => g.Spins,
            g => (0, Roomy(g.SpinUpSeconds, 3), 0.05f)),
        new("spinDownSeconds", "Seconds to spin down", g => g.SpinDownSeconds, (g, v) => g.SpinDownSeconds = MathF.Max(v, 0), g => g.Spins,
            g => (0, Roomy(g.SpinDownSeconds, 3), 0.05f)),
        new("kick", "Kick (recoil)", g => g.Kick, (g, v) => g.Kick = MathF.Max(v, 0), _ => true,
            g => (0, Roomy(g.Kick, 100), 5)),
        new("push", "Push a hit", g => g.Push, (g, v) => g.Push = MathF.Max(v, 0), _ => true,
            g => (0, Roomy(g.Push, 50), g.Push > 100 ? 10 : 1)),
        new("speed", "Round speed", g => g.Speed, (g, v) => g.Speed = MathF.Max(v, MinRoundSpeed), g => g.Flies,
            g => (MinRoundSpeed, Roomy(g.Speed, 500), 10)),
        new("blastDamage", "Blast damage at the centre", g => g.BlastDamage, (g, v) => g.BlastDamage = MathF.Max(v, 0), g => g.Blasts,
            g => (0, Roomy(g.BlastDamage, 50), 1)),
        new("blastRadius", "Blast reach", g => g.BlastRadius, (g, v) => g.BlastRadius = MathF.Max(v, MinBlastRadius), g => g.Blasts,
            g => (MinBlastRadius, Roomy(g.BlastRadius, 100), 5)),
        new("blastPush", "Blast push at the centre", g => g.BlastPush, (g, v) => g.BlastPush = MathF.Max(v, 0), g => g.Blasts,
            g => (0, Roomy(g.BlastPush, 100), 10)),
        new("lob", "Lob (speed added upward)", g => g.Lob, (g, v) => g.Lob = MathF.Max(v, 0), g => g.Falls,
            g => (0, Roomy(g.Lob, 100), 10)),
        new("fuse", "Seconds until it goes off", g => g.Fuse, (g, v) => g.Fuse = MathF.Max(v, MinFuse), g => g.Falls,
            g => (MinFuse, Roomy(g.Fuse, 3), 0.1f)),
        new("bounce", "Bounce (share of speed kept)", g => g.Bounce, (g, v) => g.Bounce = Math.Clamp(v, 0, 1), g => g.Falls,
            g => (0, 1, 0.05f)),
        new("windUp", "Seconds winding up", g => g.WindUp, (g, v) => g.WindUp = MathF.Max(v, 0), g => g.WindsUp,
            g => (0, Roomy(g.WindUp, 2), 0.05f)),
        new("drain", "Drain (health a second)", g => g.Drain, (g, v) => g.Drain = MathF.Max(v, 0), g => g.Drains,
            g => (0, Roomy(g.Drain, 50), 5)),
        new("drainReach", "Drain reach", g => g.DrainReach, (g, v) => g.DrainReach = MathF.Max(v, 0), g => g.Drains,
            g => (0, Roomy(g.DrainReach, 500), 10)),
        new("flashDamage", "Flash damage at the burst", g => g.FlashDamage, (g, v) => g.FlashDamage = MathF.Max(v, 0), g => g.Flashes,
            g => (0, Roomy(g.FlashDamage, 50), 5)),
        new("flashReach", "Flash reach", g => g.FlashReach, (g, v) => g.FlashReach = MathF.Max(v, 0), g => g.Flashes,
            g => (0, Roomy(g.FlashReach, 500), 10)),
    ];

    /// <summary>A round can't be slowed to a stop from the panel.</summary>
    private const float MinRoundSpeed = 50f;

    /// <summary>A blast's reach can't be taken to nothing from the panel, which would turn it into a round that doesn't blast.</summary>
    private const float MinBlastRadius = 10f;

    /// <summary>A grenade's fuse can't be taken to nothing from the panel.</summary>
    private const float MinFuse = 0.1f;

    /// <summary>Three times the default, or at least <paramref name="least"/>, so there's room either way.</summary>
    private static float Roomy(float value, float least) => MathF.Max(MathF.Ceiling(value * 3f), least);
}
