using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Pickups;

/// <summary>The four kinds of thing a map's pickup spots hand out.</summary>
public enum PickupKind
{
    Gun,
    Ammo,
    Health,
    Armour,
}

/// <summary>What one map spot hands out.</summary>
/// <param name="Index">Its place in <see cref="Arsenal.Guns"/>, <see cref="Arsenal.Ammo"/> or <see cref="PickupRules.Items"/>, by kind.</param>
/// <param name="Ready">False for a gun spot whose gun isn't built yet: the spot stays empty until it is.</param>
public readonly record struct PickupItem(PickupKind Kind, int Index, bool Ready = true);

/// <summary>A health or armour spot, as the pickups file declares it.</summary>
public sealed class ItemKind
{
    public string Id { get; init; } = "";

    /// <summary>What the panel calls it, such as "Big health".</summary>
    public string Name { get; init; } = "";

    /// <summary>The map entity it's made from, such as <c>item_health_mega</c>.</summary>
    public string Spot { get; init; } = "";

    /// <summary><see cref="PickupKind.Health"/> or <see cref="PickupKind.Armour"/>.</summary>
    public PickupKind Kind { get; init; }

    /// <summary>Health or armour it gives, tuned on the panel.</summary>
    public int Amount { get; set; }

    /// <summary>Health that can take you past 100, up to <see cref="PickupRules.MostHealth"/>.</summary>
    public bool OverMax { get; init; }

    /// <summary>Waits until the extra health it gave has drained away before counting down to coming back.</summary>
    public bool WearsOff { get; init; }

    /// <summary>Played as it's picked up, a file under the sound folder.</summary>
    public string Sound { get; init; } = "";
}

/// <summary>
/// The rules of what you spawn with and what pickups give, read from the pickups file built into
/// Core (<c>Pickups/pickups.json</c>); guns' and ammo's own pickup amounts are in the arsenal file.
/// Each simulation reads these as it is at each pickup, so the panel's changes take effect at once.
/// </summary>
/// <remarks>Written from how pickups play in shooters of that era, not from any game's code. Names and numbers are ours.</remarks>
public sealed class PickupRules
{
    private const string ResourceName = "SimpleFps.Core.Pickups.pickups.json";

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

    /// <summary>The guns everyone spawns with, by id. While none is built, the lowest-numbered built gun stands in.</summary>
    public IReadOnlyList<string> SpawnWith { get; init; } = [];

    /// <summary>
    /// For testing: everyone spawns holding every built gun, with each kind of ammo at its
    /// <see cref="AmmoKind.Start"/>, as everyone did before pickups. Off. Not in the file; the panel saves it.
    /// </summary>
    [JsonIgnore]
    public bool SpawnWithEveryGun { get; set; }

    public float GunSeconds { get; set; } = 30f;

    public float AmmoSeconds { get; set; } = 30f;

    public float HealthSeconds { get; set; } = 30f;

    public float ArmourSeconds { get; set; } = 20f;

    /// <summary>For health that <see cref="ItemKind.WearsOff"/>: seconds from its extra having drained away to its coming back.</summary>
    public float BigHealthSeconds { get; set; } = 20f;

    /// <summary>The most health anything can give you. Only health marked <see cref="ItemKind.OverMax"/> goes past 100.</summary>
    public int MostHealth { get; set; } = 200;

    /// <summary>Health over 100 drains back this many points a second.</summary>
    public float DrainPerSecond { get; set; } = 1f;

    /// <summary>The most armour anyone can carry.</summary>
    public int MostArmour { get; set; } = 200;

    /// <summary>The share of each hit armour takes instead of health, from 0 to 1, while there's armour left. Falls get past it.</summary>
    public float ArmourSoak { get; set; } = 2f / 3f;

    public string GunSound { get; init; } = "";

    public string AmmoSound { get; init; } = "";

    /// <summary>Played where a pickup comes back.</summary>
    public string RespawnSound { get; init; } = "";

    /// <summary>The health and armour spots.</summary>
    public IReadOnlyList<ItemKind> Items { get; init; } = [];

    /// <summary>Every sound a pickup can make, for loading ahead.</summary>
    public IEnumerable<string> SoundFiles =>
        Items.Select(i => i.Sound).Concat([GunSound, AmmoSound, RespawnSound]).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal);

    /// <summary>A fresh copy of the rules built into Core, with their default numbers.</summary>
    public static PickupRules Load()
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

    /// <summary>Reads a pickups file, and checks it hangs together.</summary>
    /// <exception cref="InvalidDataException">The file can't be read, or names things that don't fit.</exception>
    public static PickupRules Parse(string json)
    {
        PickupRules rules;
        try
        {
            rules = JsonSerializer.Deserialize<PickupRules>(json, ReadOptions) ?? throw new InvalidDataException("The pickups file is empty.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The pickups file can't be read: {e.Message}", e);
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var spots = new HashSet<string>(StringComparer.Ordinal);
        foreach (ItemKind item in rules.Items)
        {
            if (!ids.Add(item.Id) || !spots.Add(item.Spot))
            {
                throw new InvalidDataException($"Two items share the id {item.Id} or the spot {item.Spot}.");
            }

            if (item.Kind is not (PickupKind.Health or PickupKind.Armour))
            {
                throw new InvalidDataException($"{item.Id} is a {item.Kind}, but items are health or armour; guns and ammo are in the arsenal file.");
            }
        }

        return rules;
    }

    /// <summary>Seconds to whole ticks, at least one.</summary>
    public static int Ticks(float seconds) => Math.Max(1, (int)MathF.Round(seconds * GameInfo.TickRate));

    /// <summary>What a map entity of this class hands out, or null if it isn't a pickup we know.</summary>
    public PickupItem? Identify(string className, Arsenal arsenal)
    {
        if (arsenal.ForSpot(className) is { } gun)
        {
            return new PickupItem(PickupKind.Gun, gun.Index, gun.Ready);
        }

        for (int k = 0; k < arsenal.Ammo.Count; k++)
        {
            if (arsenal.Ammo[k].Spot == className)
            {
                return new PickupItem(PickupKind.Ammo, k);
            }
        }

        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Spot == className)
            {
                return new PickupItem(Items[i].Kind, i);
            }
        }

        return null;
    }

    /// <summary>Every map class we make pickups from: the guns' spots, the ammo's and the items'.</summary>
    public IEnumerable<string> Spots(Arsenal arsenal) =>
        arsenal.Guns.Select(g => g.Spot).OfType<string>().Concat(arsenal.Ammo.Select(a => a.Spot)).Concat(Items.Select(i => i.Spot));

    /// <summary>
    /// The numbers on the panel's pickups rows, read and set on these rules and
    /// <paramref name="arsenal"/>'s pickup amounts. Ranges are judged on the values as they are.
    /// </summary>
    public IReadOnlyList<PickupTunable> Tunables(Arsenal arsenal)
    {
        const string Back = "Pickups: seconds to come back";
        const string Limits = "Pickups: health and armour";
        const string Amounts = "Pickups: how much each gives";
        var all = new List<PickupTunable>
        {
            new("gunSeconds", Back, "Guns", () => GunSeconds, v => GunSeconds = MathF.Max(v, 0), 1, 120, 1),
            new("ammoSeconds", Back, "Ammo", () => AmmoSeconds, v => AmmoSeconds = MathF.Max(v, 0), 1, 120, 1),
            new("healthSeconds", Back, "Health", () => HealthSeconds, v => HealthSeconds = MathF.Max(v, 0), 1, 120, 1),
            new("armourSeconds", Back, "Armour", () => ArmourSeconds, v => ArmourSeconds = MathF.Max(v, 0), 1, 120, 1),
            new("bigHealthSeconds", Back, "Big health, once worn off", () => BigHealthSeconds, v => BigHealthSeconds = MathF.Max(v, 0), 1, 120, 1),
            new("mostHealth", Limits, "Most health", () => MostHealth, v => MostHealth = Math.Max((int)MathF.Round(v), Vitals.StartHealth), Vitals.StartHealth, 400, 10),
            new("drainPerSecond", Limits, "Over 100 drains a second", () => DrainPerSecond, v => DrainPerSecond = MathF.Max(v, 0), 0, 10, 0.5f),
            new("mostArmour", Limits, "Most armour", () => MostArmour, v => MostArmour = Math.Max((int)MathF.Round(v), 0), 0, 400, 10),
            new("armourSoak", Limits, "Armour soaks (share)", () => ArmourSoak, v => ArmourSoak = Math.Clamp(v, 0, 1), 0, 1, 0.05f),
        };

        foreach (ItemKind item in Items)
        {
            all.Add(new("item:" + item.Id, Amounts, item.Name, () => item.Amount, v => item.Amount = Math.Max((int)MathF.Round(v), 0), 0, Roomy(item.Amount, 10), 1));
        }

        foreach (AmmoKind kind in arsenal.Ammo)
        {
            all.Add(new("ammo:" + kind.Id, Amounts, Capital(kind.Name), () => kind.Pickup, v => kind.Pickup = Math.Max((int)MathF.Round(v), 0), 0, Math.Max(kind.Max, 1), 1));
        }

        foreach (Gun gun in arsenal.Guns.Where(g => g.Spot is not null && g.Ammo >= 0))
        {
            AmmoKind kind = arsenal.Ammo[gun.Ammo];
            all.Add(new("gun:" + gun.Id, Amounts, $"{gun.Name} brings ({kind.Name})", () => gun.PickupAmmo, v => gun.PickupAmmo = Math.Max((int)MathF.Round(v), 0), 0, Math.Max(kind.Max, 1), 1));
        }

        return all;
    }

    /// <summary>The panel's numbers, by key, for saving apart from the defaults, with the testing switch.</summary>
    public string TuningToJson(Arsenal arsenal)
    {
        Dictionary<string, float> all = Tunables(arsenal).ToDictionary(t => t.Key, t => t.Get());
        all["spawnWithEveryGun"] = SpawnWithEveryGun ? 1 : 0;
        return JsonSerializer.Serialize(all, WriteOptions);
    }

    /// <summary>Puts back numbers saved by <see cref="TuningToJson"/>. Keys it doesn't know are skipped, and so is a file it can't read.</summary>
    public void ApplyTuning(string json, Arsenal arsenal)
    {
        Dictionary<string, float>? saved;
        try
        {
            saved = JsonSerializer.Deserialize<Dictionary<string, float>>(json);
        }
        catch (JsonException)
        {
            return;
        }

        if (saved is null)
        {
            return;
        }

        foreach (PickupTunable tunable in Tunables(arsenal))
        {
            if (saved.TryGetValue(tunable.Key, out float value) && float.IsFinite(value))
            {
                tunable.Set(value);
            }
        }

        if (saved.TryGetValue("spawnWithEveryGun", out float every))
        {
            SpawnWithEveryGun = every != 0;
        }
    }

    private static float Roomy(float value, float least) => MathF.Max(MathF.Ceiling(value * 3f), least);

    private static string Capital(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}

/// <summary>One of the pickups' numbers on the tuning panel, bound to the rules and arsenal it was made from.</summary>
/// <param name="Key">Its name in the saved tuning file.</param>
public sealed record PickupTunable(string Key, string Group, string Label, Func<float> Get, Action<float> Set, float Min, float Max, float Step);
