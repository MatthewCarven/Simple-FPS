using System.Numerics;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>The arsenal file, carrying and changing guns, ammo, and the shotgun's pellets, recoil and push.</summary>
public class GunTests
{
    /// <summary>A spot this high marks the floor at z = 0, as the maps' spawn spots do.</summary>
    private const float OnFloor = 24f;

    private static readonly MoveCommand Still = new(0, 0, 0, 0);

    private static Vector3 Floor(float x, float y = 0) => new(x, y, OnFloor);

    private static MoveCommand Fire(float yaw = 0, float pitch = 0) => new(yaw, pitch, 0, 0, Attack: true);

    private static Simulation Sim(Arsenal? arsenal = null, MoveSettings? settings = null, TestWorld? world = null) =>
        new(world ?? new TestWorld().Floor(), settings ?? new MoveSettings(), arsenal: arsenal, pickups: TestRules.EveryGun());

    private static void Run(Simulation sim, int ticks, MoveCommand? cmd = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd ?? Still]);
        }
    }

    /// <summary>Ticks with the given command, counting the shots player 0 fires.</summary>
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

    private static Gun Shotgun(Simulation sim) => sim.Arsenal.Find("shotgun")!;

    /// <summary>Puts the shotgun in player 0's hand, up and ready. You spawn with the sidearm since 5b.</summary>
    private static void TakeShotgun(Simulation sim)
    {
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = Shotgun(sim).Slot });
        Assert.Equal(Shotgun(sim).Index, sim.Players[0].Gun);
    }

    /// <summary>
    /// A small arsenal for carrying and changing guns: three ready guns in slots 2, 4 and 9, a gun
    /// not built yet in slot 6, and as much ammo to start with as asked.
    /// </summary>
    private static Arsenal Kit(int shells = 100, int bullets = 200, int slugs = 50) => Arsenal.Parse($$"""
        {
          "ammo": [
            { "id": "shells", "name": "shells", "spot": "ammo_shells", "max": 100, "start": {{shells}}, "pickup": 10 },
            { "id": "bullets", "name": "bullets", "spot": "ammo_bullets", "max": 200, "start": {{bullets}}, "pickup": 50 },
            { "id": "slugs", "name": "slugs", "spot": "ammo_slugs", "max": 50, "start": {{slugs}}, "pickup": 10 }
          ],
          "guns": [
            { "id": "shotgun", "name": "Shotgun", "slot": 2, "ammo": "shells", "behaviour": "instant", "ready": true,
              "pellets": 12, "damage": 4, "spreadWide": 4, "spreadHigh": 3, "shotsPerSecond": 1, "kick": 90, "push": 12 },
            { "id": "machinegun", "name": "Machine gun", "slot": 4, "ammo": "bullets", "behaviour": "instant", "ready": true,
              "damage": 8, "spreadWide": 2, "spreadHigh": 2, "shotsPerSecond": 10, "kick": 25, "push": 20 },
            { "id": "grenades", "name": "Grenade launcher", "slot": 6, "ammo": "shells", "behaviour": "grenade", "ready": false },
            { "id": "sluggun", "name": "Slug gun", "slot": 9, "ammo": "slugs", "behaviour": "instant", "ready": true,
              "damage": 100, "shotsPerSecond": 0.5, "kick": 250, "push": 400 }
          ]
        }
        """);

    // The arsenal file.

    [Fact]
    public void AllTenGunsAndSixKindsOfAmmoLoad()
    {
        Arsenal arsenal = Arsenal.Load();

        Assert.Equal(["shells", "bullets", "grenades", "rockets", "cells", "slugs"], arsenal.Ammo.Select(a => a.Id));
        Assert.All(arsenal.Ammo, a => Assert.Equal("ammo_" + a.Id, a.Spot));
        Assert.All(arsenal.Ammo, a => Assert.InRange(a.Start, 1, a.Max));
        Assert.Equal(
            ["sidearm", "shotgun", "doubleshotgun", "machinegun", "chaingun", "grenadelauncher", "rocketlauncher", "pulsegun", "sluggun", "bigblast"],
            arsenal.Guns.Select(g => g.Id));
        Assert.Equal(Enumerable.Range(1, Arsenal.Slots), arsenal.Guns.Select(g => g.Slot).Order());
        Assert.All(arsenal.Guns, g => Assert.False(string.IsNullOrWhiteSpace(g.Name)));
        Assert.All(arsenal.Guns, g => Assert.True(g.ShotsPerSecond > 0 && g.Damage > 0, g.Id));
    }

    [Fact]
    public void EachOfTheNineMapWeaponSpotsNamesExactlyOneGun()
    {
        Arsenal arsenal = Arsenal.Load();

        Assert.Equal(9, Arsenal.WeaponSpots.Count);
        foreach (string spot in Arsenal.WeaponSpots)
        {
            Assert.Single(arsenal.Guns, g => g.Spot == spot);
        }

        // The sidearm is the one gun with no spot: you spawn with it, and it never runs out.
        Gun sidearm = Assert.Single(arsenal.Guns, g => g.Spot is null);
        Assert.Equal("sidearm", sidearm.Id);
        Assert.Equal(-1, sidearm.Ammo);
        Assert.All(arsenal.Guns.Where(g => g != sidearm), g => Assert.True(g.Ammo >= 0, g.Id));
    }

    [Fact]
    public void AllTenGunsAreBuiltAndReady()
    {
        Arsenal arsenal = Arsenal.Load();

        Assert.Equal(10, arsenal.Guns.Count);
        Assert.All(arsenal.Guns, g => Assert.True(g.Ready, g.Id));
        Assert.Equal(2, arsenal.Find("doubleshotgun")!.AmmoPerShot);
    }

    [Fact]
    public void EveryReadyGunFires()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 10);

        foreach (Gun gun in sim.Arsenal.Guns.Where(g => g.Ready))
        {
            Run(sim, 120, new MoveCommand(0, 0, 0, 0, Pick: gun.Slot));
            Assert.Equal(gun.Index, sim.Players[0].Gun);

            // A gun that winds up fires as it's wound up.
            int windUp = (int)MathF.Round(gun.WindUp * GameInfo.TickRate);
            Assert.Equal(1, CountShots(sim, 1 + windUp, Fire()));
        }
    }

    [Theory]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 2 }, { "id": "b", "name": "B", "slot": 2 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 11 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "ammo": "nails" } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "damgae": 4 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1 }, { "id": "a", "name": "A2", "slot": 2 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "pellets": 0 } ] }""")]
    [InlineData("""{ "ammo": [""")]
    public void AnArsenalFileThatDoesNotHangTogetherIsRefused(string json) =>
        Assert.Throws<InvalidDataException>(() => Arsenal.Parse(json));

    [Fact]
    public void TheTuningPanelsNumbersSaveAndComeBack()
    {
        Arsenal tuned = Arsenal.Load();
        tuned.Find("shotgun")!.Damage = 7;
        tuned.Find("shotgun")!.Pellets = 9;
        tuned.Find("machinegun")!.Kick = 33;

        Arsenal fresh = Arsenal.Load();
        Assert.Equal(4, fresh.Find("shotgun")!.Damage);
        fresh.ApplyTuning(tuned.TuningToJson());

        Assert.Equal(7, fresh.Find("shotgun")!.Damage);
        Assert.Equal(9, fresh.Find("shotgun")!.Pellets);
        Assert.Equal(33, fresh.Find("machinegun")!.Kick);
        Assert.Equal(tuned.TuningToJson(), fresh.TuningToJson());

        // Guns and settings it doesn't know are skipped, and so is a file it can't read.
        fresh.ApplyTuning("""{ "nailgun": { "damage": 1 }, "shotgun": { "colour": 3, "kick": 10 } }""");
        Assert.Equal(10, fresh.Find("shotgun")!.Kick);
        fresh.ApplyTuning("{ not json");
        Assert.Equal(10, fresh.Find("shotgun")!.Kick);
    }

    [Fact]
    public void OnlyNumbersMovedFromTheirDefaultsAreSaved()
    {
        static string Squeezed(string json) => string.Concat(json.Where(c => !char.IsWhiteSpace(c)));

        // So a later change to a default isn't hidden behind the number saved before it (5b).
        Arsenal tuned = Arsenal.Load();
        Assert.Equal("{}", Squeezed(tuned.TuningToJson()));

        tuned.Find("shotgun")!.Kick = 95;
        Assert.Equal("""{"shotgun":{"kick":95}}""", Squeezed(tuned.TuningToJson()));

        // Put back to its default, it's no longer saved.
        tuned.Find("shotgun")!.Kick = Arsenal.Load().Find("shotgun")!.Kick;
        Assert.Equal("{}", Squeezed(tuned.TuningToJson()));

        // The defaults are the file's own, not always the built-in one's.
        Arsenal kit = Kit();
        kit.Find("sluggun")!.Push = 300;
        Assert.Equal("""{"sluggun":{"push":300}}""", Squeezed(kit.TuningToJson()));
    }

    // Carrying and changing guns.

    [Fact]
    public void PlayersSpawnHoldingEveryReadyGunWithAmmo()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));

        PlayerState s = sim.Players[0];
        Assert.Equal(sim.Arsenal.Find("shotgun")!.Index, s.Gun);
        Assert.True(s.Holds(sim.Arsenal.Find("machinegun")!.Index));
        Assert.True(s.Holds(sim.Arsenal.Find("sluggun")!.Index));
        Assert.False(s.Holds(sim.Arsenal.Find("grenades")!.Index));
        Assert.Equal([100, 200, 50], [s.Ammo[0], s.Ammo[1], s.Ammo[2]]);
        Assert.False(s.Switching);
    }

    [Fact]
    public void ANumberKeyChangesGunAfterAQuarterSecond()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));
        int machineGun = sim.Arsenal.Find("machinegun")!.Index;

        sim.Tick([new MoveCommand(0, 0, 0, 0, Attack: true, Pick: 4)]);
        Assert.Equal(machineGun, sim.Players[0].Gun);
        Assert.True(sim.Players[0].Switching);
        Assert.Empty(sim.Events.Where(e => e.Kind == GameEventKind.Fired));

        // The new gun comes up for a quarter second, then fires.
        Assert.Equal(0, CountShots(sim, Simulation.RaiseTicks - 1, Fire()));
        Assert.Equal(1, CountShots(sim, 1, Fire()));
        Assert.False(sim.Players[0].Switching);
    }

    [Fact]
    public void AChangeWaitsForTheLastShotToRecover()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));
        int shotgun = sim.Arsenal.Find("shotgun")!.Index;
        int machineGun = sim.Arsenal.Find("machinegun")!.Index;

        Assert.Equal(1, CountShots(sim, 1, Fire()));
        sim.Tick([new MoveCommand(0, 0, 0, 0, Pick: 4)]);
        Assert.Equal(shotgun, sim.Players[0].Gun);
        Assert.Equal(machineGun, sim.Players[0].NextGun);

        // The shotgun recovers a second after its shot; only then does the machine gun come up.
        Run(sim, GameInfo.TickRate - 2);
        Assert.Equal(shotgun, sim.Players[0].Gun);
        Run(sim, 1);
        Assert.Equal(machineGun, sim.Players[0].Gun);
        Assert.Equal(Simulation.RaiseTicks - 1, sim.Players[0].RaiseTicks);
    }

    [Fact]
    public void TheWheelGoesRoundTheGunsThatCanFire()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));
        int Gun() => sim.Players[0].NextGun >= 0 ? sim.Players[0].NextGun : sim.Players[0].Gun;
        string Slot() => sim.Arsenal.Guns[Gun()].Id;

        sim.Tick([Still with { Cycle = 1 }]);
        Assert.Equal("machinegun", Slot());

        // Slot 6 isn't built yet, so the wheel steps over it.
        sim.Tick([Still with { Cycle = 1 }]);
        Assert.Equal("sluggun", Slot());
        sim.Tick([Still with { Cycle = 1 }]);
        Assert.Equal("shotgun", Slot());
        sim.Tick([Still with { Cycle = -1 }]);
        Assert.Equal("sluggun", Slot());
        sim.Tick([Still with { Cycle = -1 }]);
        Assert.Equal("machinegun", Slot());
    }

    [Fact]
    public void GunsThatCannotFireCannotBePicked()
    {
        Simulation sim = Sim(Kit(slugs: 0));
        sim.AddPlayer(Floor(0));
        int shotgun = sim.Arsenal.Find("shotgun")!.Index;

        // Not built, out of ammo, nothing in the slot.
        foreach (int slot in new[] { 6, 9, 1 })
        {
            sim.Tick([Still with { Pick = slot }]);
            Assert.Equal(shotgun, sim.Players[0].Gun);
            Assert.Equal(-1, sim.Players[0].NextGun);
        }

        // The wheel steps over the slug gun too. The shotgun is rested, so the change starts at once.
        sim.Tick([Still with { Cycle = -1 }]);
        Assert.Equal("machinegun", sim.Arsenal.Guns[sim.Players[0].Gun].Id);
    }

    [Fact]
    public void AskingForTheGunInHandCallsOffAChange()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));
        CountShots(sim, 1, Fire());

        sim.Tick([Still with { Pick = 4 }]);
        sim.Tick([Still with { Pick = 2 }]);

        Assert.Equal(-1, sim.Players[0].NextGun);
        Run(sim, GameInfo.TickRate);
        Assert.Equal("shotgun", sim.Arsenal.Guns[sim.Players[0].Gun].Id);
        Assert.False(sim.Players[0].Switching);
    }

    // Firing and ammo.

    [Fact]
    public void HoldingTheTriggerFiresAtTheGunsRate()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        TakeShotgun(sim);

        Assert.Equal(3, CountShots(sim, (2 * GameInfo.TickRate) + 1, Fire()));
        Assert.Equal(0, CountShots(sim, GameInfo.TickRate - 2, Fire()));
    }

    [Fact]
    public void ARateThatIsNotAWholeNumberOfTicksAveragesOutExactly()
    {
        Simulation sim = Sim(settings: new MoveSettings { EndlessAmmo = true });
        sim.AddPlayer(Floor(0));
        TakeShotgun(sim);
        Shotgun(sim).ShotsPerSecond = 24;
        Shotgun(sim).Kick = 0;

        // 24 a second is a shot every 2.5 ticks.
        Assert.Equal(24, CountShots(sim, GameInfo.TickRate, Fire()));
        Assert.Equal(240, CountShots(sim, GameInfo.TickRate * 10, Fire()));
    }

    [Fact]
    public void ARestedGunBanksNoShots()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        TakeShotgun(sim);

        Run(sim, GameInfo.TickRate * 5);
        Assert.Equal(1, CountShots(sim, GameInfo.TickRate - 1, Fire()));
    }

    [Fact]
    public void AmmoCountsDownAndRunsOut()
    {
        Simulation sim = Sim(Kit(shells: 2, bullets: 0, slugs: 0));
        sim.AddPlayer(Floor(0));

        Assert.Equal(2, CountShots(sim, (2 * GameInfo.TickRate) + 30, Fire()));
        Assert.Equal(0, sim.Players[0].Ammo[0]);

        // Out, with no other gun to change to: the trigger only clicks, every half second while held.
        int clicks = 0;
        for (int i = 0; i < GameInfo.TickRate; i++)
        {
            sim.Tick([Fire()]);
            clicks += sim.Events.Count(e => e.Kind == GameEventKind.Empty);
            Assert.DoesNotContain(sim.Events, e => e.Kind == GameEventKind.Fired);
        }

        Assert.Equal(2, clicks);
        Assert.Equal(0, sim.Players[0].Ammo[0]);
    }

    [Fact]
    public void RunningDryChangesToTheNextGunWithAmmo()
    {
        Simulation sim = Sim(Kit(shells: 1, slugs: 0));
        sim.AddPlayer(Floor(0));

        Assert.Equal(1, CountShots(sim, GameInfo.TickRate, Fire()));
        sim.Tick([Fire()]);

        Assert.Contains(sim.Events, e => e.Kind == GameEventKind.Empty && e.Gun == sim.Arsenal.Find("shotgun")!.Index);
        Run(sim, Simulation.RaiseTicks + 1, Fire());
        Assert.Equal("machinegun", sim.Arsenal.Guns[sim.Players[0].Gun].Id);
        Assert.True(CountShots(sim, 30, Fire()) > 1);
    }

    [Fact]
    public void EndlessAmmoNeverCountsDown()
    {
        Simulation sim = Sim(Kit(shells: 2), new MoveSettings { EndlessAmmo = true });
        sim.AddPlayer(Floor(0));

        Assert.Equal(5, CountShots(sim, (4 * GameInfo.TickRate) + 1, Fire()));
        Assert.Equal(2, sim.Players[0].Ammo[0]);
    }

    [Fact]
    public void TheClickThatBringsYouBackDoesNotFire()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(2000));
        Run(sim, 10);
        sim.Hurt(0, new Damage(500, Vector3.UnitX, 0, DamageCause.Gun));
        Run(sim, Combat.Vitals.RespawnWaitTicks + 1);

        sim.Tick([Fire()]);
        Assert.False(sim.Players[0].Dead);

        // Still held: no shot until it's let go and pressed again.
        Assert.Equal(0, CountShots(sim, 30, Fire()));
        sim.Tick([Still]);
        Assert.Equal(1, CountShots(sim, 1, Fire()));
    }

    [Fact]
    public void ComingBackRefillsAmmoAndHandsBackTheFirstGun()
    {
        Simulation sim = Sim(Kit());
        sim.AddPlayer(Floor(0));
        CountShots(sim, 30, Fire());
        Run(sim, GameInfo.TickRate, Still with { Pick = 4 });
        Assert.Equal("machinegun", sim.Arsenal.Guns[sim.Players[0].Gun].Id);

        sim.Respawn(0);

        PlayerState s = sim.Players[0];
        Assert.Equal("shotgun", sim.Arsenal.Guns[s.Gun].Id);
        Assert.Equal(100, s.Ammo[0]);
        Assert.False(s.Switching);
    }

    // The shotgun's pellets.

    [Fact]
    public void AShotgunBlastHurtsOnceForAllItsPelletsAndShovesTheTarget()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(200));
        TakeShotgun(sim);
        Run(sim, 30);
        Gun shotgun = Shotgun(sim);

        sim.Tick([Fire()]);

        // At 200 units the whole cluster lands on a body.
        Assert.Equal(shotgun.Pellets, sim.Shots.Count(l => l.Target == 1));
        int damage = (int)(shotgun.Damage * shotgun.Pellets);
        GameEvent hurt = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Hurt);
        Assert.Equal((1, 0, damage, shotgun.Index), (hurt.Player, hurt.Other, hurt.Amount, hurt.Gun));
        Assert.Equal(Combat.Vitals.StartHealth - damage, sim.Players[1].Health);
        Assert.InRange(hurt.Point.X, 180f, 185f);

        // Pushed along the shot, less one tick of friction on the floor.
        float push = shotgun.Push * shotgun.Pellets;
        Assert.InRange(sim.Players[1].Velocity.X, push * 0.85f, push);
        Assert.InRange(MathF.Abs(sim.Players[1].Velocity.Y), 0f, push * 0.1f);
    }

    [Fact]
    public void PelletsStrayInsideTheOvalAndBunchTowardsTheMiddle()
    {
        var world = new TestWorld().Floor().Box(new Vector3(1000, -4000, 0), new Vector3(1100, 4000, 4000));
        Simulation sim = Sim(settings: new MoveSettings { EndlessAmmo = true }, world: world);
        sim.AddPlayer(Floor(0));
        TakeShotgun(sim);
        Run(sim, 10);
        Gun shotgun = Shotgun(sim);
        shotgun.ShotsPerSecond = GameInfo.TickRate;
        shotgun.Kick = 0;

        var reach = new List<float>();
        for (int i = 0; i < 40; i++)
        {
            sim.Tick([Fire(yaw: 30, pitch: -10)]);
            foreach (ShotLine line in sim.Shots)
            {
                Assert.True(line.HitWall);
                Vector3 way = Vector3.Normalize(line.To - line.From);
                var aim = new MoveCommand(30, -10, 0, 0);
                Vector3 right = aim.FlatRight;
                Vector3 up = Vector3.Cross(right, aim.Look);
                float ahead = Vector3.Dot(way, aim.Look);
                float side = Vector3.Dot(way, right) / ahead / MathF.Tan(float.DegreesToRadians(shotgun.SpreadWide));
                float rise = Vector3.Dot(way, up) / ahead / MathF.Tan(float.DegreesToRadians(shotgun.SpreadHigh));
                reach.Add(MathF.Sqrt((side * side) + (rise * rise)));
            }
        }

        Assert.Equal(40 * shotgun.Pellets, reach.Count);
        Assert.All(reach, r => Assert.InRange(r, 0f, 1.001f));
        Assert.True(reach.Max() > 0.9f, $"widest {reach.Max()}");

        // Spread evenly over the oval, the average would be two thirds of the way out.
        Assert.InRange(reach.Average(), 0.4f, 0.6f);
    }

    [Fact]
    public void TheSameShotsComeOutOfTheSameCommands()
    {
        Simulation a = Sim();
        Simulation b = Sim();
        foreach (Simulation sim in new[] { a, b })
        {
            sim.AddPlayer(Floor(0));
            sim.AddPlayer(Floor(400, 20));
            Run(sim, 120, Fire(yaw: 2));
        }

        Assert.Equal(a.Players[1].Health, b.Players[1].Health);
        Assert.Equal(a.Players[1].Position, b.Players[1].Position);
        Assert.True(a.Players[1].Health < Combat.Vitals.StartHealth);
    }

    [Fact]
    public void WallsStopShots()
    {
        var world = new TestWorld().Floor().Box(new Vector3(100, -200, 0), new Vector3(116, 200, 200));
        Simulation sim = Sim(world: world);
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(200));
        TakeShotgun(sim);
        Run(sim, 30);

        sim.Tick([Fire()]);

        Assert.Equal(Shotgun(sim).Pellets, sim.Shots.Count);
        Assert.All(sim.Shots, l => Assert.True(l.HitWall && l.Target < 0 && l.To.X < 100.1f, $"{l.To}"));
        Assert.All(sim.Shots, l => Assert.Equal(-Vector3.UnitX, l.Normal));
        Assert.Equal(Combat.Vitals.StartHealth, sim.Players[1].Health);
    }

    [Fact]
    public void ShotsMissingEverythingRunTheirFullReach()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);

        sim.Tick([Fire(pitch: -45)]);

        Assert.All(sim.Shots, l => Assert.False(l.HitWall));
        Assert.All(sim.Shots, l => Assert.Equal(Shotgun(sim).Range, Vector3.Distance(l.From, l.To), 0.5f));
    }

    [Fact]
    public void ABodyInFrontShieldsOneBehind()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(150));
        sim.AddPlayer(Floor(300));
        TakeShotgun(sim);
        Run(sim, 30);

        sim.Tick([Fire()]);

        Assert.True(sim.Players[1].Health < Combat.Vitals.StartHealth);
        Assert.Equal(Combat.Vitals.StartHealth, sim.Players[2].Health);
    }

    [Fact]
    public void HitsKnockTheDeadAbout()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(150));
        TakeShotgun(sim);
        Run(sim, 30);
        sim.Hurt(1, new Damage(500, Vector3.UnitZ, 0, DamageCause.Fall));
        Run(sim, 30);
        Assert.True(sim.Players[1].Dead);
        float before = sim.Players[1].Position.X;

        // Aimed down a little at the body lying crouched on the floor.
        sim.Tick([Fire(pitch: 12)]);

        Assert.DoesNotContain(sim.Events, e => e.Kind == GameEventKind.Hurt);
        Assert.True(sim.Shots.Count(l => l.Target == 1) > 0);
        Run(sim, 10);
        Assert.True(sim.Players[1].Position.X > before + 5f, $"{before} to {sim.Players[1].Position.X}");
    }

    // Recoil.

    [Fact]
    public void AShotKicksTheShooterStraightBackAlongTheAim()
    {
        Simulation sim = Sim();
        sim.AddPlayer(new Vector3(0, 0, 2000));
        TakeShotgun(sim);
        Gun shotgun = Shotgun(sim);

        // Facing -X in the air, where nothing eats the kick.
        sim.Tick([Fire(yaw: 180)]);

        Assert.Equal(shotgun.Kick, sim.Players[0].Velocity.X, 0.01f);
        Assert.Equal(0f, sim.Players[0].Velocity.Y, 0.01f);
    }

    [Fact]
    public void ShootingDownInTheAirLiftsYou()
    {
        Simulation firing = Sim();
        Simulation still = Sim();
        firing.AddPlayer(new Vector3(0, 0, 2000));
        still.AddPlayer(new Vector3(0, 0, 2000));
        TakeShotgun(firing);
        TakeShotgun(still);

        firing.Tick([Fire(pitch: 90)]);
        still.Tick([new MoveCommand(0, 90, 0, 0)]);

        float lift = firing.Players[0].Velocity.Z - still.Players[0].Velocity.Z;
        Assert.Equal(Shotgun(firing).Kick, lift, 0.01f);
    }

    [Fact]
    public void ShotgunRecoilRespectsItsTopSpeed()
    {
        var settings = new MoveSettings { RecoilTopSpeed = 150, EndlessAmmo = true };
        Simulation sim = Sim(settings: settings);
        sim.AddPlayer(new Vector3(0, 0, 3000));

        Run(sim, (2 * GameInfo.TickRate) + 1, Fire(yaw: 180));

        Assert.Equal(150f, sim.Players[0].Velocity.X, 0.01f);
    }
}
