using System.Diagnostics;
using System.Numerics;
using SimpleFps.Core.Bake;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using Xunit.Abstractions;

namespace SimpleFps.Core.Tests;

/// <summary>
/// Loads every real map's doors, lifts, trains and the rest, sets everything off and runs the
/// clock with a player standing at a spawn. Like <see cref="WholeCollectionTests"/>, it passes
/// without proving anything when there's no content folder.
/// </summary>
public class MoverCollectionTests(ITestOutputHelper output)
{
    private const int Ticks = 900;

    [Fact]
    public void EveryMapsMoversLoadMoveAndListWhatTheyCantDo()
    {
        string? maps = WholeCollectionTests.FindMaps();
        if (maps is null)
        {
            output.WriteLine("No content folder, so nothing was checked.");
            return;
        }

        var cache = new MapCache(maps, Path.Combine(Path.GetTempPath(), "simplefps-unused"));
        var failures = new List<string>();
        var classes = new Dictionary<string, (int Count, int Moved)>(StringComparer.Ordinal);
        var unknownKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        var otherProblems = new Dictionary<string, int>(StringComparer.Ordinal);
        int mapCount = 0, mapsWithMovers = 0, portals = 0, portalsOpened = 0, carried = 0;
        var clock = Stopwatch.StartNew();

        foreach (string name in cache.Names())
        {
            try
            {
                MapCache.Source source = cache.Find(name);
                Q2Bsp bsp = Q2Bsp.Read(File.ReadAllBytes(source.BspPath));
                IReadOnlyList<BspEntity> entities = source.Override is { } file && MapOverride.Read(file).Entities is { } text
                    ? BspEntity.Parse(text)
                    : bsp.Entities;
                var world = new BspCollision(bsp);
                MapObjects objects = MapObjects.Spawn(entities, world, world, bsp.Areas);
                mapCount++;
                mapsWithMovers += objects.Brushes.Count > 0 ? 1 : 0;
                portals += objects.All.OfType<AreaPortal>().Count();
                foreach (string problem in objects.Problems)
                {
                    Dictionary<string, int> into = problem.Contains("nothing reads", StringComparison.Ordinal) ? unknownKeys : otherProblems;
                    string kind = problem.Contains(" at ", StringComparison.Ordinal) ? string.Concat(problem.AsSpan(0, problem.IndexOf(" at ", StringComparison.Ordinal)), " ...", Tail(problem)) : problem;
                    into[kind] = into.GetValueOrDefault(kind) + 1;
                }

                (int ticksCarried, bool opened, HashSet<BrushObject> moved) = Run(name, entities, objects, world, failures);
                carried += ticksCarried;
                portalsOpened += opened ? 1 : 0;
                foreach (BrushObject b in objects.Brushes)
                {
                    (int count, int movedCount) = classes.GetValueOrDefault(b.ClassName);
                    classes[b.ClassName] = (count + 1, movedCount + (moved.Contains(b) ? 1 : 0));
                }
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException)
            {
                failures.Add($"{name}: {e.GetType().Name}: {e.Message}");
            }
        }

        output.WriteLine($"{mapCount} maps, {mapsWithMovers} with brush objects, {portals} area portals, maps where one opened: {portalsOpened}, {clock.Elapsed.TotalSeconds:F0} s");
        output.WriteLine($"brush objects, and how many moved while everything was set off for {Ticks / GameInfo.TickRate} s: {string.Join(", ", classes.OrderByDescending(c => c.Value.Count).Select(c => $"{c.Key} {c.Value.Count} ({c.Value.Moved} moved)"))}");
        output.WriteLine($"{carried} ticks in all when the player standing at a spawn was carried or shoved");
        output.WriteLine($"keys nothing reads, by maps: {string.Join("; ", unknownKeys.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        output.WriteLine($"other problems, how many of each: {string.Join("; ", otherProblems.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        foreach (string failure in failures)
        {
            output.WriteLine("  " + failure);
        }

        Assert.True(mapCount == 0 || classes.ContainsKey("func_door"), "no doors found at all");
        Assert.Empty(failures);
    }

    private static string Tail(string problem)
    {
        int comma = problem.IndexOf(", ", StringComparison.Ordinal);
        return comma < 0 ? "" : problem[comma..];
    }

    /// <summary>
    /// Uses every named brush object, presses every button, stands a player on a spawn and runs the
    /// clock. Returns the ticks the player was carried or shoved, whether any portal opened, and
    /// what moved.
    /// </summary>
    private static (int Carried, bool PortalOpened, HashSet<BrushObject> Moved) Run(string name, IReadOnlyList<BspEntity> entities, MapObjects objects, BspCollision world, List<string> failures)
    {
        var sim = new Simulation(world, new MoveSettings(), objects);
        BspEntity? spawn = entities.FirstOrDefault(e => e.ClassName == "info_player_deathmatch") ?? entities.FirstOrDefault(e => e.ClassName == "info_player_start");
        if (spawn is not null)
        {
            sim.AddPlayer(EntityKeys.Origin(spawn));
        }

        foreach (BrushObject b in objects.Brushes)
        {
            if (b is not Spinner && b is not Wall)
            {
                b.Use(objects, -1);
            }

            if (b is Plat plat)
            {
                plat.StoodOn(objects);
            }
        }

        int carried = 0;
        bool opened = false;
        var moved = new HashSet<BrushObject>();
        var commands = new MoveCommand[sim.Players.Count];
        for (int i = 0; i < Ticks; i++)
        {
            sim.Tick(commands);
            foreach (BrushObject b in objects.Brushes)
            {
                if (b.Pose != b.Previous)
                {
                    moved.Add(b);
                }
            }

            for (int p = 0; p < objects.Links.PortalCount; p++)
            {
                opened |= objects.Links.IsOpen(p);
            }

            carried += sim.Players.Count > 0 && sim.Players[0].Carried != Vector3.Zero ? 1 : 0;
        }

        foreach (BrushObject b in objects.Brushes)
        {
            Pose pose = b.Pose;
            if (!float.IsFinite(pose.Origin.Length()) || !float.IsFinite(pose.Angles.Length()))
            {
                failures.Add($"{name}: {b.ClassName} {b.Fields["model"]} ended at {pose}");
            }
        }

        foreach (PlayerState s in sim.Players)
        {
            if (!float.IsFinite(s.Position.Length()) || !float.IsFinite(s.Velocity.Length()))
            {
                failures.Add($"{name}: the player ended at {s.Position} going {s.Velocity}");
            }
        }

        return (carried, opened, moved);
    }
}
