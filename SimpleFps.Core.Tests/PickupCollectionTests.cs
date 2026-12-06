using System.Text.RegularExpressions;
using SimpleFps.Core.Bake;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Weapons;
using Xunit.Abstractions;

namespace SimpleFps.Core.Tests;

/// <summary>
/// Stocks every deathmatch map's pickups (5c). Like <see cref="WholeCollectionTests"/>, it passes
/// without proving anything when there's no content folder. q2dm1 to q2dm8, and edits of them,
/// are left out, as Matthew keeps them out of testing.
/// </summary>
public partial class PickupCollectionTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryDeathmatchMapsCommonPickupsAreRecognised()
    {
        string? maps = WholeCollectionTests.FindMaps();
        if (maps is null)
        {
            output.WriteLine("No content folder, so nothing was checked.");
            return;
        }

        // Only used to list and find maps. Nothing is baked or written.
        var cache = new MapCache(maps, Path.Combine(Path.GetTempPath(), "simplefps-unused"));
        PickupRules rules = PickupRules.Load();
        Arsenal arsenal = Arsenal.Load();
        var common = rules.Spots(arsenal).ToHashSet(StringComparer.Ordinal);
        var spots = new Dictionary<string, int>(StringComparer.Ordinal);
        var rare = new Dictionary<string, int>(StringComparer.Ordinal);
        var unknownKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        var missed = new List<string>();
        var failures = new List<string>();
        int mapCount = 0, skipped = 0, teams = 0, appearLater = 0, neverAppear = 0, cantTake = 0, counted = 0, onFloor = 0, present = 0;

        foreach (string name in cache.Names())
        {
            try
            {
                MapCache.Source source = cache.Find(name);
                if (KeptOutOfTesting().IsMatch(source.BspName))
                {
                    skipped++;
                    continue;
                }

                Q2Bsp bsp = Q2Bsp.Read(File.ReadAllBytes(source.BspPath));
                IReadOnlyList<BspEntity> entities = source.Override is { } file && MapOverride.Read(file).Entities is { } text
                    ? BspEntity.Parse(text)
                    : bsp.Entities;
                if (!entities.Any(e => e.ClassName == "info_player_deathmatch"))
                {
                    continue;
                }

                mapCount++;
                var world = new BspCollision(bsp);
                MapObjects objects = MapObjects.Spawn(entities, world, world);
                var sim = new Simulation(world, new MoveSettings(), objects, arsenal, rules);
                Dictionary<int, Pickup> byEntity = objects.Pickups.ToDictionary(p => p.Entity);

                for (int i = 0; i < entities.Count; i++)
                {
                    BspEntity e = entities[i];
                    if (!Pickup.IsPickupClass(e.ClassName) || (EntityKeys.AllFlags(e) & EntityKeys.NotInDeathmatch) != 0)
                    {
                        continue;
                    }

                    if (!common.Contains(e.ClassName))
                    {
                        rare[e.ClassName] = rare.GetValueOrDefault(e.ClassName) + 1;
                        continue;
                    }

                    spots[e.ClassName] = spots.GetValueOrDefault(e.ClassName) + 1;
                    if (!byEntity.TryGetValue(i, out Pickup? pickup) || pickup.Item is null)
                    {
                        missed.Add($"{name}: {e.ClassName} at {e.Fields.GetValueOrDefault("origin")}");
                        continue;
                    }

                    teams += pickup.Team.Count > 1 ? 1 : 0;
                    appearLater += pickup.AppearsWhenTriggered && pickup.Fields["targetname"] is not null ? 1 : 0;
                    neverAppear += pickup.AppearsWhenTriggered && pickup.Fields["targetname"] is null ? 1 : 0;
                    cantTake += pickup.CantBeTaken ? 1 : 0;
                    counted += pickup.Count is not null ? 1 : 0;
                    present += pickup.State == PickupState.Present ? 1 : 0;
                    Vector3Check(name, e, pickup, ref onFloor);
                }

                foreach (string problem in objects.Problems)
                {
                    Match m = UnreadKey().Match(problem);
                    if (m.Success)
                    {
                        unknownKeys[m.Groups[1].Value] = unknownKeys.GetValueOrDefault(m.Groups[1].Value) + 1;
                    }
                }

                GC.KeepAlive(sim);
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                failures.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        output.WriteLine($"{mapCount} deathmatch maps ({skipped} left out as q2dm1 to q2dm8 or edits of them)");
        output.WriteLine($"common spots: {string.Join(", ", spots.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}"))}");
        output.WriteLine($"{present} out at the start, {teams} in teams, {appearLater} appear when triggered, {neverAppear} never appear (flag 1, no name), {cantTake} can't be taken, {counted} with a count, {onFloor} found their floor");
        output.WriteLine($"rare spots, not built: {string.Join(", ", rare.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}"))}");
        output.WriteLine($"keys on pickups nothing reads, by maps: {string.Join(", ", unknownKeys.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}"))}");
        foreach (string line in missed.Concat(failures))
        {
            output.WriteLine(line);
        }

        Assert.Empty(failures);
        Assert.Empty(missed);
        Assert.True(mapCount == 0 || spots.Count == common.Count, $"never seen: {string.Join(", ", common.Except(spots.Keys))}");
    }

    /// <summary>Counts pickups that found a floor below them, rather than staying where the map put them.</summary>
    private static void Vector3Check(string name, BspEntity e, Pickup pickup, ref int onFloor)
    {
        if (pickup.Fields.GetVector("origin") is not { } origin)
        {
            return;
        }

        float drop = origin.Z - pickup.Floor.Z;
        Assert.True(drop >= -33 && float.IsFinite(drop), $"{name}: {e.ClassName} at {origin} sits at {pickup.Floor}");
        if (MathF.Abs(drop - Pickup.HalfWidth) > 0.01f)
        {
            onFloor++;
        }
    }

    [GeneratedRegex("^q2dm[1-8]$")]
    private static partial Regex KeptOutOfTesting();

    [GeneratedRegex("""^(?:item|weapon|ammo)_\w+ has key "([^"]+)", which nothing reads""")]
    private static partial Regex UnreadKey();
}
