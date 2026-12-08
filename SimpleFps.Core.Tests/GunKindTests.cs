using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>
/// What sets each built gun apart: the double shotgun's spread and two shells, the machine gun's
/// steady kick, the chaingun's spin, the slug gun going through people. And shots against doors,
/// lifts and trains wherever they are now.
/// </summary>
public class GunKindTests
{
    private const float OnFloor = 24f;

    private static readonly MoveCommand Still = new(0, 0, 0, 0);

    private static Vector3 Floor(float x, float y = 0) => new(x, y, OnFloor);

    private static MoveCommand Fire(float yaw = 0, float pitch = 0) => new(yaw, pitch, 0, 0, Attack: true);

    private static void Run(Simulation sim, int ticks, MoveCommand? cmd = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd ?? Still]);
        }
    }

    private static int CountShots(Simulation sim, int ticks, MoveCommand cmd)
    {
        int shots = 0;
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd]);
            shots += sim.Events.Count(e => e.Kind == GameEventKind.Fired && e.Player == 0);
        }

        return shots;
    }

    /// <summary>A simulation with player 0 holding the named gun, up and ready to fire.</summary>
    private static (Simulation Sim, Gun Gun) Holding(string id, Vector3 at, MoveSettings? settings = null, TestWorld? world = null, MapObjects? map = null)
    {
        var sim = new Simulation(world ?? new TestWorld().Floor(), settings ?? new MoveSettings(), map, pickups: TestRules.EveryGun());
        Gun gun = sim.Arsenal.Find(id)!;
        sim.AddPlayer(at);
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = gun.Slot });
        Assert.Equal(gun.Index, sim.Players[0].Gun);
        Assert.False(sim.Players[0].Switching);
        return (sim, gun);
    }

    /// <summary>Brush models as single boxes, numbered from *1 in the order given, over a big floor.</summary>
    private static (Simulation Sim, MapObjects Map) Movers(string entities, params Box[] models)
    {
        var world = new TestWorld().Floor();
        var boxes = new List<Box> { default };
        boxes.AddRange(models);
        MapObjects map = MapObjects.Spawn(BspEntity.Parse(entities), new BoxModels(boxes), world);
        return (new Simulation(world, new MoveSettings(), map, pickups: TestRules.EveryGun()), map);
    }

    private static Box B(float x0, float y0, float z0, float x1, float y1, float z1) => new(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));

    // The five 5a guns.

    [Fact]
    public void AllFiveInstantHitGunsAreReadyAndYouSpawnWithThemAllAndTheSidearmInHand()
    {
        var sim = new Simulation(new TestWorld().Floor(), new MoveSettings(), pickups: TestRules.EveryGun());
        sim.AddPlayer(Floor(0));

        foreach (string id in new[] { "shotgun", "doubleshotgun", "machinegun", "chaingun", "sluggun" })
        {
            Gun gun = sim.Arsenal.Find(id)!;
            Assert.True(gun.Ready, id);
            Assert.Equal(GunBehaviour.Instant, gun.Behaviour);
            Assert.True(sim.Players[0].Holds(gun.Index), id);
        }

        // The sidearm, being slot 1, is the gun in your hand at spawn since 5b.
        Assert.Equal("sidearm", sim.Arsenal.Guns[sim.Players[0].Gun].Id);
    }

    [Fact]
    public void TheDoubleShotgunFiresAWideSpreadForTwoShellsWithOneHardKick()
    {
        (Simulation sim, Gun gun) = Holding("doubleshotgun", new Vector3(0, 0, 3000));
        Gun shotgun = sim.Arsenal.Find("shotgun")!;
        Assert.True(gun.SpreadWide > shotgun.SpreadWide && gun.Pellets > shotgun.Pellets && gun.Kick > shotgun.Kick);

        // Facing -X in the air: one shot, one kick, two shells.
        Assert.Equal(1, CountShots(sim, 1, Fire(yaw: 180)));
        Assert.Equal(gun.Pellets, sim.Shots.Count);
        Assert.Equal(gun.Kick, sim.Players[0].Velocity.X, 0.01f);
        Assert.Equal(sim.Arsenal.Ammo[gun.Ammo].Start - 2, sim.Players[0].Ammo[gun.Ammo]);

        // Wider than the shotgun can reach.
        float widest = sim.Shots.Max(l => MathF.Abs(Vector3.Normalize(l.To - l.From).Y));
        Assert.True(widest > MathF.Sin(float.DegreesToRadians(shotgun.SpreadWide)), $"widest {widest}");
    }

    [Fact]
    public void TheDoubleShotgunWillNotFireOnOneShell()
    {
        Arsenal arsenal = Arsenal.Parse("""
            {
              "ammo": [ { "id": "shells", "name": "shells", "spot": "ammo_shells", "max": 100, "start": 3, "pickup": 10 } ],
              "guns": [
                { "id": "shotgun", "name": "Shotgun", "slot": 2, "ammo": "shells", "behaviour": "instant", "ready": true, "damage": 4, "kick": 90 },
                { "id": "doubleshotgun", "name": "Double shotgun", "slot": 3, "ammo": "shells", "ammoPerShot": 2, "behaviour": "instant", "ready": true, "damage": 6, "kick": 220 }
              ]
            }
            """);
        var sim = new Simulation(new TestWorld().Floor(), new MoveSettings(), arsenal: arsenal, pickups: TestRules.EveryGun());
        sim.AddPlayer(Floor(0));
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = 3 });
        Assert.Equal(1, CountShots(sim, 1, Fire()));
        Assert.Equal(1, sim.Players[0].Ammo[0]);
        Run(sim, GameInfo.TickRate + 10);

        // One shell left: it clicks, and the shotgun, which can fire on one, comes up.
        sim.Tick([Fire()]);

        Assert.Contains(sim.Events, e => e.Kind == GameEventKind.Empty);
        Assert.DoesNotContain(sim.Events, e => e.Kind == GameEventKind.Fired);
        Assert.Equal(1, sim.Players[0].Ammo[0]);
        Assert.Equal("shotgun", sim.Arsenal.Guns[sim.Players[0].NextGun].Id);
    }

    [Fact]
    public void TheMachineGunFiresTenASecondAndKicksSteadily()
    {
        (Simulation sim, Gun gun) = Holding("machinegun", new Vector3(0, 0, 3000));

        Assert.Equal(10, CountShots(sim, GameInfo.TickRate, Fire(yaw: 180)));
        Assert.Equal(10 * gun.Kick, sim.Players[0].Velocity.X, 0.05f);
    }

    [Fact]
    public void TheChaingunFiresAtOnceAndSpinsUpToAVeryFastRate()
    {
        (Simulation sim, Gun gun) = Holding("chaingun", Floor(0), new MoveSettings { EndlessAmmo = true });
        Assert.True(gun.Spins);

        // The first shot comes at once; then the rate climbs over the first second.
        Assert.Equal(1, CountShots(sim, 1, Fire()));
        int firstSecond = 1 + CountShots(sim, GameInfo.TickRate - 1, Fire());
        Assert.Equal(1f, sim.Players[0].Spin, 0.001f);
        int secondSecond = CountShots(sim, GameInfo.TickRate, Fire());

        float average = (gun.SpinFrom + gun.ShotsPerSecond) / 2f;
        Assert.InRange(firstSecond, average - 3, average + 3);
        Assert.InRange(secondSecond, gun.ShotsPerSecond - 1, gun.ShotsPerSecond + 1);
    }

    [Fact]
    public void TheChaingunSpinsDownWhenLetGoSoAShortGapKeepsMostOfItsSpeed()
    {
        (Simulation sim, Gun gun) = Holding("chaingun", Floor(0), new MoveSettings { EndlessAmmo = true });
        Run(sim, 2 * GameInfo.TickRate, Fire());
        Assert.Equal(1f, sim.Players[0].Spin, 0.001f);

        int gap = GameInfo.TickRate / 5;
        Run(sim, gap);
        float left = 1f - (gap / (gun.SpinDownSeconds * GameInfo.TickRate));
        Assert.Equal(left, sim.Players[0].Spin, 0.01f);

        Run(sim, GameInfo.TickRate);
        Assert.Equal(0f, sim.Players[0].Spin);

        // Changing guns starts it from rest too.
        Run(sim, GameInfo.TickRate, Fire());
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = 2 });
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = 5 });
        Assert.Equal(0f, sim.Players[0].Spin, 0.05f);
    }

    [Fact]
    public void TheChaingunEatsABulletAShot()
    {
        (Simulation sim, Gun gun) = Holding("chaingun", Floor(0));

        int shots = CountShots(sim, 3 * GameInfo.TickRate, Fire());

        Assert.True(shots > 70, $"{shots} shots");
        Assert.Equal(sim.Arsenal.Ammo[gun.Ammo].Start - shots, sim.Players[0].Ammo[gun.Ammo]);
    }

    [Fact]
    public void TheSlugGunIsSlowAndKicksHard()
    {
        (Simulation sim, Gun gun) = Holding("sluggun", new Vector3(0, 0, 3000));

        Assert.Equal(2, CountShots(sim, (int)(GameInfo.TickRate / gun.ShotsPerSecond) + 1, Fire(yaw: 180)));
        Assert.Equal(2 * gun.Kick, sim.Players[0].Velocity.X, 0.05f);
        Assert.True(gun.Kick > sim.Arsenal.Find("doubleshotgun")!.Kick);
    }

    [Fact]
    public void TheSlugGunGoesThroughEveryoneInLineAndHurtsEachJustAsHard()
    {
        var world = new TestWorld().Floor().Box(new Vector3(500, -200, 0), new Vector3(516, 200, 200));
        (Simulation sim, Gun gun) = Holding("sluggun", Floor(0), world: world);
        gun.Damage = 40;
        sim.AddPlayer(Floor(150));
        sim.AddPlayer(Floor(300));
        sim.AddPlayer(Floor(700));
        Run(sim, 30);

        sim.Tick([Fire()]);

        Assert.Equal([1, 2], sim.Events.Where(e => e.Kind == GameEventKind.Hurt).Select(e => e.Player));
        Assert.All(sim.Events.Where(e => e.Kind == GameEventKind.Hurt), e => Assert.Equal(40, e.Amount));
        Assert.Equal(60, sim.Players[1].Health);
        Assert.Equal(60, sim.Players[2].Health);
        Assert.Equal(Vitals.StartHealth, sim.Players[3].Health);
        Assert.True(sim.Players[1].Velocity.X > gun.Push * 0.85f && sim.Players[2].Velocity.X > gun.Push * 0.85f);

        // One line, from the eye to the wall.
        ShotLine line = Assert.Single(sim.Shots);
        Assert.True(line.HitWall);
        Assert.Equal(-1, line.Target);
        Assert.Equal(500f, line.To.X, 0.1f);
    }

    // Shots against moving things.

    [Fact]
    public void ShotsStopAtAClosedDoorAndFlyThroughAnOpenOne()
    {
        (Simulation sim, MapObjects map) = Movers("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" }""", B(200, -64, 0, 216, 64, 128));
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(400));
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = sim.Arsenal.Find("shotgun")!.Slot });
        Run(sim, 30);

        sim.Tick([Fire()]);
        Assert.All(sim.Shots, l => Assert.True(l.HitWall && l.Model == 1 && l.To.X < 200.1f, $"{l.To} model {l.Model}"));
        Assert.Equal(Vitals.StartHealth, sim.Players[1].Health);

        map.FirstNamed("d")!.Use(map, -1);
        for (int i = 0; i < 600 && Assert.Single(map.Brushes.OfType<Door>()).State != DoorState.Open; i++)
        {
            sim.Tick([Still]);
        }

        Run(sim, GameInfo.TickRate);

        sim.Tick([Fire()]);
        Assert.All(sim.Shots, l => Assert.True(l.Model != 1 && l.To.X > 216f, $"{l.To} model {l.Model}"));
        Assert.Contains(sim.Shots, l => l.Target == 1);
        Assert.True(sim.Players[1].Health < Vitals.StartHealth);
    }

    [Fact]
    public void ShotsHitALiftWhereItIsNow()
    {
        // A named lift waits at the top, a block from 0 to 128 high, until it's used and goes down.
        (Simulation sim, MapObjects map) = Movers("""{ "classname" "func_plat" "model" "*1" "targetname" "l" }""", B(236, -64, 0, 364, 64, 128));
        Plat lift = Assert.Single(map.Brushes.OfType<Plat>());
        sim.AddPlayer(Floor(0));
        Run(sim, 30);

        sim.Tick([Fire()]);
        Assert.All(sim.Shots, l => Assert.True(l.HitWall && l.Model == lift.Model && l.To.X < 236.1f, $"{l.To}"));

        lift.Use(map, -1);
        for (int i = 0; i < 600 && lift.State != LiftState.Low; i++)
        {
            sim.Tick([Still]);
        }

        // Down, its top is below the eye, so level shots fly over it, to the floor far beyond or into the sky.
        sim.Tick([Fire()]);
        Assert.All(sim.Shots, l => Assert.True(l.Model != lift.Model && l.To.X > 364f, $"{l.To}"));
    }

    [Fact]
    public void ShotsHitATrainAsItGoesBy()
    {
        // A train 128 square and 32 high, running +X from x = 0 at 100 a second; the slug gun has no spread.
        (Simulation sim, MapObjects map) = Movers("""
            { "classname" "func_train" "model" "*1" "target" "a" "speed" "100" }
            { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
            { "classname" "path_corner" "targetname" "b" "target" "a" "origin" "4000 0 0" }
            """, B(-64, -64, 0, 64, 64, 32));
        Train train = Assert.Single(map.Brushes.OfType<Train>());
        Gun slug = sim.Arsenal.Find("sluggun")!;
        sim.AddPlayer(Floor(64, -400));
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = slug.Slot });

        // Looking across its path, down at its middle height: it's there at first, and gone after.
        float pitch = float.RadiansToDegrees(MathF.Atan2(OnFloor + PlayerHull.StandingEye - 16f, 400f));
        sim.Tick([Fire(yaw: 90, pitch: pitch)]);
        ShotLine hit = Assert.Single(sim.Shots);
        Assert.Equal(train.Model, hit.Model);
        Assert.Equal(0f, hit.To.Y, 0.1f);

        Run(sim, 4 * GameInfo.TickRate);
        sim.Tick([Fire(yaw: 90, pitch: pitch)]);
        ShotLine miss = Assert.Single(sim.Shots);
        Assert.Equal(0, miss.Model);
        Assert.True(miss.To.Y > 100f, $"{miss.To}");
    }
}
