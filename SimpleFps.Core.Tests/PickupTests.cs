using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>
/// Pickups (5c): what you spawn with, taking each kind, the most you can carry, coming back,
/// health that wears off, the drain over 100, armour soaking hits, and the keys pickups carry.
/// </summary>
public class PickupTests
{
    private const float FeetOnFloor = 24.1f;

    private static readonly MoveCommand Still = new(0, 0, 0, 0);

    private static readonly Vector3 FarAway = new(-1000, 0, FeetOnFloor);

    /// <summary>
    /// A small arsenal: a sidearm (built or not, as asked) that never runs out, a shotgun and a
    /// machine gun with their spots, and a rocket launcher whose gun isn't built yet.
    /// </summary>
    private static Arsenal Kit(bool sidearm = true) => Arsenal.Parse($$"""
        {
          "ammo": [
            { "id": "shells", "name": "shells", "spot": "ammo_shells", "max": 100, "start": 100, "pickup": 10 },
            { "id": "bullets", "name": "bullets", "spot": "ammo_bullets", "max": 200, "start": 200, "pickup": 50 },
            { "id": "rockets", "name": "rockets", "spot": "ammo_rockets", "max": 50, "start": 50, "pickup": 5 }
          ],
          "guns": [
            { "id": "sidearm", "name": "Sidearm", "slot": 1, "behaviour": "instant", "ready": {{(sidearm ? "true" : "false")}}, "damage": 15 },
            { "id": "shotgun", "name": "Shotgun", "slot": 2, "spot": "weapon_shotgun", "ammo": "shells", "pickupAmmo": 10,
              "behaviour": "instant", "ready": true, "damage": 4 },
            { "id": "machinegun", "name": "Machine gun", "slot": 4, "spot": "weapon_machinegun", "ammo": "bullets", "pickupAmmo": 50,
              "behaviour": "instant", "ready": true, "damage": 8 },
            { "id": "rocketlauncher", "name": "Rocket launcher", "slot": 7, "spot": "weapon_rocketlauncher", "ammo": "rockets", "pickupAmmo": 10,
              "behaviour": "rocket", "ready": false, "damage": 100 }
          ]
        }
        """);

    /// <summary>A floor with the given entities on it and player 0 standing far from them, holding what they spawned with.</summary>
    private static (Simulation Sim, MapObjects Map) Map(string entities, PickupRules? rules = null, Arsenal? arsenal = null, MoveSettings? settings = null)
    {
        var world = new TestWorld().Floor();
        MapObjects map = MapObjects.Spawn(BspEntity.Parse("{ \"classname\" \"worldspawn\" }\n" + entities), [default], world);
        var sim = new Simulation(world, settings ?? new MoveSettings(), map, arsenal ?? Kit(), rules);
        sim.AddPlayer(FarAway - new Vector3(0, 0, PlayerHull.SpawnLift));
        sim.Tick([Still]);
        return (sim, map);
    }

    private static string At(string className, float x, float y = 0, string more = "") =>
        $"{{ \"classname\" \"{className}\" \"origin\" \"{x} {y} 16\" {more} }}\n";

    /// <summary>Puts player 0 on a spot for one tick, and back far away, so nothing is taken twice.</summary>
    private static void Visit(Simulation sim, float x, float y = 0)
    {
        sim.Teleport(0, new Vector3(x, y, FeetOnFloor));
        sim.Tick([Still]);
        sim.Teleport(0, FarAway);
    }

    private static void Run(Simulation sim, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([Still]);
        }
    }

    private static void Hurt(Simulation sim, int amount, DamageCause cause = DamageCause.Gun) =>
        sim.Hurt(0, new Damage(amount, Vector3.Zero, 0, cause));

    private static List<SoundEvent> Heard(Simulation sim)
    {
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        return heard;
    }

    private static int Index(Simulation sim, string gun) => sim.Arsenal.Find(gun)!.Index;

    // What you spawn with.

    [Fact]
    public void YouSpawnWithOnlyTheGunsTheRulesName()
    {
        (Simulation sim, _) = Map("");

        PlayerState s = sim.Players[0];
        Assert.Equal(Index(sim, "sidearm"), s.Gun);
        Assert.Equal(1 << Index(sim, "sidearm"), s.GunsHeld);
        Assert.Equal([0, 0, 0], [s.Ammo[0], s.Ammo[1], s.Ammo[2]]);
        Assert.Equal(0, s.Armour);
        Assert.Equal(Vitals.StartHealth, s.Health);
    }

    [Fact]
    public void WhileTheSidearmIsNotBuiltTheLowestNumberedBuiltGunStandsInWithTheAmmoItBrings()
    {
        (Simulation sim, _) = Map("", arsenal: Kit(sidearm: false));

        PlayerState s = sim.Players[0];
        Assert.Equal(Index(sim, "shotgun"), s.Gun);
        Assert.Equal(1 << Index(sim, "shotgun"), s.GunsHeld);
        Assert.Equal(10, s.Ammo[0]);
        Assert.Equal(["shotgun"], sim.SpawnGuns.Select(g => g.Id));
    }

    [Fact]
    public void TheTestingSwitchStillHandsOutEveryBuiltGunWithItsStartingAmmo()
    {
        PickupRules rules = PickupRules.Load();
        rules.SpawnWithEveryGun = true;
        (Simulation sim, _) = Map("", rules);

        PlayerState s = sim.Players[0];
        Assert.True(s.Holds(Index(sim, "sidearm")) && s.Holds(Index(sim, "shotgun")) && s.Holds(Index(sim, "machinegun")));
        Assert.False(s.Holds(Index(sim, "rocketlauncher")));
        Assert.Equal([100, 200, 50], [s.Ammo[0], s.Ammo[1], s.Ammo[2]]);
    }

    [Fact]
    public void ComingBackLosesWhatYouPickedUp()
    {
        (Simulation sim, _) = Map(At("weapon_shotgun", 0) + At("item_armor_body", 100));
        Visit(sim, 0);
        Visit(sim, 100);
        Assert.True(sim.Players[0].Holds(Index(sim, "shotgun")));
        Assert.Equal(100, sim.Players[0].Armour);

        Hurt(sim, 500);
        sim.Respawn(0);

        PlayerState s = sim.Players[0];
        Assert.Equal(1 << Index(sim, "sidearm"), s.GunsHeld);
        Assert.Equal(0, s.Armour);
        Assert.Equal(0, s.Ammo[0]);
    }

    // Guns.

    [Fact]
    public void AGunYouDidNotCarryIsYoursWithItsAmmoAndComesUpFromTheSidearm()
    {
        (Simulation sim, MapObjects map) = Map(At("weapon_shotgun", 0));

        Visit(sim, 0);

        PlayerState s = sim.Players[0];
        Assert.True(s.Holds(Index(sim, "shotgun")));
        Assert.Equal(10, s.Ammo[0]);
        MapEvent picked = Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp);
        Assert.Equal(("Shotgun", 0), (picked.Text, picked.Player));
        Assert.Equal(PickupState.Away, map.Pickups[0].State);

        Run(sim, 1);
        Assert.Equal(Index(sim, "shotgun"), sim.Players[0].Gun);
        Assert.True(sim.Players[0].Switching);
    }

    [Fact]
    public void ANewGunWaitsOnItsKeyIfYouHoldAnyOtherGun()
    {
        (Simulation sim, _) = Map(At("weapon_shotgun", 0));
        sim.Give(0, sim.Arsenal.Find("machinegun")!);
        sim.Tick([Still with { Pick = 4 }]);
        Run(sim, Simulation.RaiseTicks + 1);

        Visit(sim, 0);
        Run(sim, Simulation.RaiseTicks + 1);

        Assert.True(sim.Players[0].Holds(Index(sim, "shotgun")));
        Assert.Equal(Index(sim, "machinegun"), sim.Players[0].Gun);
    }

    [Fact]
    public void AGunYouCarryGivesItsAmmoAndStaysPutWhenYouAreFull()
    {
        (Simulation sim, MapObjects map) = Map(At("weapon_shotgun", 0) + At("weapon_shotgun", 100) + At("weapon_shotgun", 200));
        Gun shotgun = sim.Arsenal.Find("shotgun")!;
        for (int i = 0; i < 9; i++)
        {
            sim.Give(0, shotgun);
        }

        Assert.Equal(90, sim.Players[0].Ammo[0]);
        Visit(sim, 0);
        Assert.Equal(100, sim.Players[0].Ammo[0]);
        Assert.Equal("+10 shells", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);

        // Full of shells now, so the next one stays for someone else.
        Visit(sim, 100);
        Assert.DoesNotContain(map.Events, e => e.Kind == MapEventKind.PickedUp);
        Assert.Equal(PickupState.Present, map.Pickups[1].State);
    }

    [Fact]
    public void ASpotWhoseGunIsNotBuiltStaysEmptyAndIsListedWithKindsWeDoNotBuild()
    {
        (Simulation sim, MapObjects map) = Map(At("weapon_rocketlauncher", 0) + At("item_quad", 100) + At("weapon_nailgun", 200));

        Visit(sim, 0);

        Assert.All(map.Pickups, p => Assert.Equal(PickupState.Hidden, p.State));
        Assert.False(sim.Players[0].Holds(Index(sim, "rocketlauncher")));
        Assert.Equal([("item_quad", 1), ("weapon_nailgun", 1), ("weapon_rocketlauncher", 1)], map.Unhandled);
    }

    [Fact]
    public void WithoutASimulationNoPickupAppearsAndAllAreListed()
    {
        var world = new TestWorld().Floor();
        MapObjects map = MapObjects.Spawn(BspEntity.Parse(At("weapon_shotgun", 0) + At("item_health", 50)), [default], world);

        Assert.All(map.Pickups, p => Assert.Equal(PickupState.Hidden, p.State));
        Assert.Equal([("item_health", 1), ("weapon_shotgun", 1)], map.Unhandled);
    }

    // Ammo.

    [Fact]
    public void AmmoFeedsGunsYouDoNotCarryAndStopsAtTheMost()
    {
        (Simulation sim, MapObjects map) = Map(At("ammo_bullets", 0) + At("ammo_bullets", 100));
        Visit(sim, 0);
        Assert.Equal(50, sim.Players[0].Ammo[1]);
        Assert.Equal("+50 bullets", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);
        Assert.False(sim.Players[0].Holds(Index(sim, "machinegun")));

        Gun machineGun = sim.Arsenal.Find("machinegun")!;
        sim.Give(0, machineGun);
        sim.Give(0, machineGun);
        Visit(sim, 100);
        Assert.Equal(200, sim.Players[0].Ammo[1]);
        Assert.Equal("+50 bullets", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);
    }

    [Fact]
    public void FullOfAmmoItStaysAndPartFullYouTakeWhatFits()
    {
        (Simulation sim, MapObjects map) = Map(At("ammo_shells", 0) + At("ammo_shells", 100));
        Gun shotgun = sim.Arsenal.Find("shotgun")!;
        for (int i = 0; i < 10; i++)
        {
            sim.Give(0, shotgun);
        }

        Visit(sim, 0);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);

        sim.Tick([Still with { Pick = 2 }]);
        Run(sim, Simulation.RaiseTicks + 1);
        sim.Tick([Still with { Attack = true }]);
        Assert.Equal(99, sim.Players[0].Ammo[0]);
        Visit(sim, 100);
        Assert.Equal(100, sim.Players[0].Ammo[0]);
        Assert.Equal("+1 shells", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);
    }

    [Fact]
    public void CountSetsHowMuchAnAmmoSpotGives()
    {
        (Simulation sim, _) = Map(At("ammo_shells", 0, more: "\"count\" \"37\""));
        Visit(sim, 0);
        Assert.Equal(37, sim.Players[0].Ammo[0]);
    }

    // Health.

    [Fact]
    public void HealthStopsAt100AndAt100ItStays()
    {
        (Simulation sim, MapObjects map) = Map(At("item_health", 0) + At("item_health_large", 100) + At("item_health_large", 200));
        Hurt(sim, 4);
        Visit(sim, 0);
        Assert.Equal(100, sim.Players[0].Health);
        Assert.Equal("+4 health", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);

        Visit(sim, 100);
        Assert.Equal(100, sim.Players[0].Health);
        Assert.Equal(PickupState.Present, map.Pickups[1].State);

        Hurt(sim, 30);
        Visit(sim, 200);
        Assert.Equal(95, sim.Players[0].Health);
    }

    [Fact]
    public void SmallAndBigHealthGoOver100UpToTheMost()
    {
        (Simulation sim, MapObjects map) = Map(At("item_health_small", 0) + At("item_health_mega", 100) + At("item_health_mega", 200));
        Visit(sim, 0);
        Assert.Equal(102, sim.Players[0].Health);

        Visit(sim, 100);
        Assert.Equal(200, sim.Players[0].Health);

        // At the most already, the second big health stays.
        Visit(sim, 200);
        Assert.Equal(PickupState.Present, map.Pickups[2].State);
    }

    [Fact]
    public void HealthOver100DrainsBackAPointASecond()
    {
        (Simulation sim, _) = Map(At("item_health_small", 0));
        Visit(sim, 0);
        Assert.Equal(102, sim.Players[0].Health);

        Run(sim, GameInfo.TickRate - 2);
        Assert.Equal(102, sim.Players[0].Health);
        Run(sim, 2);
        Assert.Equal(101, sim.Players[0].Health);
        Run(sim, GameInfo.TickRate);
        Assert.Equal(100, sim.Players[0].Health);
        Run(sim, GameInfo.TickRate * 3);
        Assert.Equal(100, sim.Players[0].Health);
    }

    [Fact]
    public void BigHealthComesBackOnlyOnceItsExtraHasDrainedAway()
    {
        PickupRules rules = PickupRules.Load();
        rules.DrainPerSecond = GameInfo.TickRate;
        rules.BigHealthSeconds = 1f;
        (Simulation sim, MapObjects map) = Map(At("item_health_mega", 0), rules);
        Visit(sim, 0);

        // Draining a point a tick, it's lost one already by the end of the tick it was taken in.
        Assert.Equal(199, sim.Players[0].Health);

        // 99 ticks more to drain, then a second to come back.
        Run(sim, 100 + GameInfo.TickRate - 5);
        Assert.Equal(100, sim.Players[0].Health);
        Assert.Equal(PickupState.Away, map.Pickups[0].State);
        Run(sim, 10);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);
    }

    [Fact]
    public void BigHealthCountsDownAtOnceWhenItsTakerDies()
    {
        PickupRules rules = PickupRules.Load();
        rules.BigHealthSeconds = 1f;
        (Simulation sim, MapObjects map) = Map(At("item_health_mega", 0), rules);
        Visit(sim, 0);
        Run(sim, GameInfo.TickRate * 2);
        Assert.Equal(PickupState.Away, map.Pickups[0].State);

        Hurt(sim, 500);
        Run(sim, GameInfo.TickRate + 2);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);
    }

    // Armour.

    [Fact]
    public void ArmourAddsUpFromEverySpotToTheMost()
    {
        (Simulation sim, MapObjects map) = Map(
            At("item_armor_shard", 0) + At("item_armor_jacket", 100) + At("item_armor_combat", 200) + At("item_armor_body", 300) + At("item_armor_body", 400));
        Visit(sim, 0);
        Visit(sim, 100);
        Visit(sim, 200);
        Assert.Equal(77, sim.Players[0].Armour);
        Visit(sim, 300);
        Assert.Equal(177, sim.Players[0].Armour);
        Assert.Equal("+100 armour", Assert.Single(map.Events, e => e.Kind == MapEventKind.PickedUp).Text);
        Visit(sim, 400);
        Assert.Equal(200, sim.Players[0].Armour);
    }

    [Fact]
    public void ArmourSoaksTwoThirdsOfEachHitUntilItIsUsedUp()
    {
        (Simulation sim, _) = Map(At("item_armor_jacket", 0));
        Visit(sim, 0);
        Assert.Equal(25, sim.Players[0].Armour);

        Hurt(sim, 30);
        Assert.Equal((90, 5), (sim.Players[0].Health, sim.Players[0].Armour));

        // Only 5 left to soak a hit of 30: the rest is health's.
        Hurt(sim, 30);
        Assert.Equal((65, 0), (sim.Players[0].Health, sim.Players[0].Armour));

        Hurt(sim, 30);
        Assert.Equal(35, sim.Players[0].Health);
    }

    [Fact]
    public void AHitShowsWhatItTookInAllAndAFullySoakedOneStillCounts()
    {
        (Simulation sim, _) = Map(At("item_armor_body", 0));
        Visit(sim, 0);

        Hurt(sim, 1);
        Assert.Equal((100, 99), (sim.Players[0].Health, sim.Players[0].Armour));
        Assert.Equal(1, Assert.Single(sim.Events, e => e.Kind == GameEventKind.Hurt).Amount);

        Hurt(sim, 60);
        GameEvent last = sim.Events.Last(e => e.Kind == GameEventKind.Hurt);
        Assert.Equal(60, last.Amount);
        Assert.Equal((80, 59), (sim.Players[0].Health, sim.Players[0].Armour));
    }

    [Fact]
    public void FallsGetPastArmour()
    {
        (Simulation sim, _) = Map(At("item_armor_body", 0));
        Visit(sim, 0);

        Hurt(sim, 20, DamageCause.Fall);

        Assert.Equal((80, 100), (sim.Players[0].Health, sim.Players[0].Armour));
    }

    [Fact]
    public void TheSoakIsLiveOnThePanel()
    {
        (Simulation sim, _) = Map(At("item_armor_body", 0));
        Visit(sim, 0);
        sim.Pickups.ArmourSoak = 1f;

        Hurt(sim, 40);

        Assert.Equal((100, 60), (sim.Players[0].Health, sim.Players[0].Armour));
    }

    // Coming back.

    [Fact]
    public void PickupsComeBackAfterTheirKindsTimeWithASound()
    {
        (Simulation sim, MapObjects map) = Map(At("item_armor_shard", 0) + At("ammo_shells", 100));
        Visit(sim, 0);
        Visit(sim, 100);
        Assert.Contains(Heard(sim), h => h.Sound == "misc/ar2_pkup.wav");

        Run(sim, (20 * GameInfo.TickRate) - 4);
        Assert.Equal(PickupState.Away, map.Pickups[0].State);
        Run(sim, 4);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);
        Assert.Equal(PickupState.Away, map.Pickups[1].State);
        Assert.Contains(Heard(sim), h => h.Sound == "items/respawn1.wav" && h.Origin == map.Pickups[0].Volume.Centre);

        Run(sim, 10 * GameInfo.TickRate);
        Assert.Equal(PickupState.Present, map.Pickups[1].State);
    }

    [Fact]
    public void TheTimeAwayIsReadAtEachPickup()
    {
        (Simulation sim, MapObjects map) = Map(At("weapon_shotgun", 0));
        sim.Pickups.GunSeconds = 2f;

        Visit(sim, 0);
        Run(sim, (2 * GameInfo.TickRate) + 1);

        Assert.Equal(PickupState.Present, map.Pickups[0].State);
    }

    [Fact]
    public void TheDeadPickUpNothing()
    {
        (Simulation sim, MapObjects map) = Map(At("item_health", 0));
        Hurt(sim, 500);

        Visit(sim, 0);

        Assert.Equal(PickupState.Present, map.Pickups[0].State);
    }

    // The keys pickups carry.

    [Fact]
    public void ATeamPutsOutOneMemberAtATimeAndTheyTakeTurns()
    {
        PickupRules rules = PickupRules.Load();
        rules.ArmourSeconds = 0.1f;
        (Simulation sim, MapObjects map) = Map(
            At("item_armor_shard", 0, more: "\"team\" \"t\"") + At("item_armor_shard", 100, more: "\"team\" \"t\"") + At("item_armor_shard", 200, more: "\"team\" \"t\""),
            rules);
        var seen = new HashSet<float>();
        for (int round = 0; round < 30; round++)
        {
            Pickup out_ = Assert.Single(map.Pickups, p => p.State == PickupState.Present);
            seen.Add(out_.Floor.X);
            Visit(sim, out_.Floor.X);
            Assert.DoesNotContain(map.Pickups, p => p.State == PickupState.Present);
            Run(sim, 10);
        }

        Assert.Equal([0f, 100f, 200f], seen.Order());
        Assert.All(map.Pickups, p => Assert.Equal(3, p.Team.Count));
    }

    [Fact]
    public void ATeamWithAKindWeDoNotBuildTakesTurnsAmongTheRest()
    {
        PickupRules rules = PickupRules.Load();
        rules.BigHealthSeconds = 0.1f;
        rules.DrainPerSecond = GameInfo.TickRate;
        (Simulation sim, MapObjects map) = Map(At("item_health_mega", 0, more: "\"team\" \"q\"") + At("item_quad", 0, more: "\"team\" \"q\""), rules);

        for (int round = 0; round < 5; round++)
        {
            Assert.Equal(PickupState.Present, map.Pickups[0].State);
            Visit(sim, 0);
            Run(sim, 120);
        }

        Assert.Equal(PickupState.Hidden, map.Pickups[1].State);
        Assert.Contains(("item_quad", 1), map.Unhandled);
    }

    [Fact]
    public void APickupThatAppearsWhenTriggeredWaitsForItsNameThenStays()
    {
        PickupRules rules = PickupRules.Load();
        rules.ArmourSeconds = 1f;
        (Simulation sim, MapObjects map) = Map(
            At("item_armor_jacket", 0, more: "\"spawnflags\" \"1\" \"targetname\" \"prize\"") +
            "{ \"classname\" \"trigger_always\" \"target\" \"prize\" \"delay\" \"2\" }\n",
            rules);
        Visit(sim, 0);
        Assert.Equal(PickupState.Hidden, map.Pickups[0].State);
        Assert.Equal(0, sim.Players[0].Armour);

        Run(sim, 2 * GameInfo.TickRate);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);
        Assert.Contains(Heard(sim), h => h.Sound == "items/respawn1.wav");

        Visit(sim, 0);
        Assert.Equal(25, sim.Players[0].Armour);
        Run(sim, GameInfo.TickRate + 1);
        Assert.Equal(PickupState.Present, map.Pickups[0].State);
    }

    [Fact]
    public void FlagOneWithNoNameNeverAppearsAndIsReported()
    {
        (Simulation sim, MapObjects map) = Map(At("item_health", 0, more: "\"spawnflags\" \"1793\""));
        Hurt(sim, 50);
        Visit(sim, 0);

        Assert.Equal(PickupState.Hidden, map.Pickups[0].State);
        Assert.Equal(50, sim.Players[0].Health);
        Assert.Contains(map.Problems, p => p.Contains("item_health") && p.Contains("never appears"));
    }

    [Fact]
    public void FlagTwoShowsAPickupThatCannotBeTaken()
    {
        (Simulation sim, MapObjects map) = Map(At("item_health", 0, more: "\"spawnflags\" \"2\""));
        Hurt(sim, 50);
        Visit(sim, 0);

        Assert.Equal(PickupState.Present, map.Pickups[0].State);
        Assert.True(map.Pickups[0].CantBeTaken);
        Assert.Equal(50, sim.Players[0].Health);
    }

    [Fact]
    public void SkillFlagsMeanNothingInDeathmatch()
    {
        (Simulation sim, MapObjects map) = Map(At("item_armor_shard", 0, more: "\"spawnflags\" \"1792\""));
        Visit(sim, 0);
        Assert.Equal(2, sim.Players[0].Armour);
        Assert.Equal(PickupState.Away, map.Pickups[0].State);
    }

    [Fact]
    public void PickingOneUpFiresItsTarget()
    {
        (Simulation sim, MapObjects map) = Map(
            At("weapon_shotgun", 0, more: "\"target\" \"t1\"") + "{ \"classname\" \"trigger_relay\" \"targetname\" \"t1\" \"message\" \"Something moved\" }\n");

        Visit(sim, 0);

        MapEvent said = Assert.Single(map.Events, e => e.Kind == MapEventKind.Message);
        Assert.Equal(("Something moved", 0), (said.Text, said.Player));
    }

    [Fact]
    public void AKilltargetTakesAPickupOutForGood()
    {
        (Simulation sim, MapObjects map) = Map(
            At("item_armor_body", 0, more: "\"targetname\" \"gone\"") + "{ \"classname\" \"trigger_always\" \"killtarget\" \"gone\" }\n");
        Run(sim, GameInfo.TickRate);

        Visit(sim, 0);

        Assert.Equal(PickupState.Hidden, map.Pickups[0].State);
        Assert.Equal(0, sim.Players[0].Armour);
    }

    [Fact]
    public void PickupsSitOnTheFloorBelowWhereTheMapPutThem()
    {
        (_, MapObjects map) = Map(
            "{ \"classname\" \"item_health\" \"origin\" \"0 0 40\" }\n" +
            "{ \"classname\" \"item_health\" \"origin\" \"100 0 1000\" }\n");

        // On the floor, give or take the hair's gap traces keep from surfaces.
        Vector3 floor = map.Pickups[0].Floor;
        Assert.Equal((0f, 0f), (floor.X, floor.Y));
        Assert.InRange(floor.Z, 0f, 0.1f);
        Assert.Equal(new Box(floor + new Vector3(-15, -15, 0), floor + new Vector3(15, 15, 30)), map.Pickups[0].Volume);

        // Nothing within reach below: it stays where the bottom of its box was.
        Assert.Equal(new Vector3(100, 0, 1000 - Pickup.HalfWidth), map.Pickups[1].Floor);
    }

    [Fact]
    public void KeysNothingReadsAreReportedOnce()
    {
        (_, MapObjects map) = Map(At("ammo_shells", 0, more: "\"wait\" \"0\"") + At("ammo_shells", 100, more: "\"wait\" \"0\""));

        Assert.Single(map.Problems, p => p.Contains("\"wait\""));
    }

    [Fact]
    public void PickingThingsUpDoesNotChangeHowYouMove()
    {
        static PlayerState Hop(bool pickups)
        {
            var world = new TestWorld().Floor();
            string entities = pickups ? string.Concat(Enumerable.Range(0, 20).Select(i => At(i % 2 == 0 ? "item_armor_shard" : "ammo_bullets", i * 40))) : "";
            MapObjects map = MapObjects.Spawn(BspEntity.Parse("{ \"classname\" \"worldspawn\" }\n" + entities), [default], world);
            var sim = new Simulation(world, new MoveSettings(), map);
            sim.AddPlayer(new Vector3(-100, 0, 24));
            for (int i = 0; i < 240; i++)
            {
                sim.Tick([new MoveCommand(i * 0.1f, 0, 1, 0, Jump: true)]);
            }

            Assert.Equal(pickups, sim.Players[0].Armour > 0);
            return sim.Players[0];
        }

        PlayerState with = Hop(pickups: true);
        PlayerState without = Hop(pickups: false);
        Assert.Equal(without.Position, with.Position);
        Assert.Equal(without.Velocity, with.Velocity);
    }

    // The rules file.

    [Fact]
    public void TheRulesFileKnowsEveryCommonSpot()
    {
        PickupRules rules = PickupRules.Load();
        Arsenal arsenal = Arsenal.Load();

        Assert.Equal(["sidearm"], rules.SpawnWith);
        Assert.Equal(8, rules.Items.Count);
        string[] common =
        [
            .. Arsenal.WeaponSpots,
            "ammo_shells", "ammo_bullets", "ammo_grenades", "ammo_rockets", "ammo_cells", "ammo_slugs",
            "item_health_small", "item_health", "item_health_large", "item_health_mega",
            "item_armor_shard", "item_armor_jacket", "item_armor_combat", "item_armor_body",
        ];
        Assert.Equal(common.Order(), rules.Spots(arsenal).Order());
        foreach (string spot in common)
        {
            Assert.NotNull(rules.Identify(spot, arsenal));
        }

        Assert.Null(rules.Identify("item_quad", arsenal));
        Assert.Equal(PickupKind.Gun, rules.Identify("weapon_railgun", arsenal)!.Value.Kind);
        Assert.Equal(PickupKind.Armour, rules.Identify("item_armor_jacket", arsenal)!.Value.Kind);
    }

    [Fact]
    public void TheDefaultsAreMatthewsAnswers()
    {
        PickupRules rules = PickupRules.Load();

        Assert.Equal((30f, 30f, 30f, 20f, 20f), (rules.GunSeconds, rules.AmmoSeconds, rules.HealthSeconds, rules.ArmourSeconds, rules.BigHealthSeconds));
        Assert.Equal((200, 200, 1f), (rules.MostHealth, rules.MostArmour, rules.DrainPerSecond));
        Assert.Equal(2f / 3f, rules.ArmourSoak, 0.001f);
        Assert.Equal([2, 10, 25, 100, 2, 25, 50, 100], rules.Items.Select(i => i.Amount));
        Assert.Equal(["smallhealth", "bighealth"], rules.Items.Where(i => i.OverMax).Select(i => i.Id));
        Assert.Equal(["bighealth"], rules.Items.Where(i => i.WearsOff).Select(i => i.Id));
    }

    [Fact]
    public void EveryPickupSoundIsInTheContentFolder()
    {
        if (WholeCollectionTests.FindMaps() is not { } maps)
        {
            return;
        }

        string sounds = Path.Combine(Path.GetDirectoryName(maps)!, "sound");
        foreach (string sound in PickupRules.Load().SoundFiles)
        {
            Assert.True(File.Exists(Path.Combine(sounds, sound)), $"{sound} is missing");
        }
    }

    [Theory]
    [InlineData("""{ "items": [ { "id": "a", "spot": "x", "kind": "health" }, { "id": "a", "spot": "y", "kind": "health" } ] }""")]
    [InlineData("""{ "items": [ { "id": "a", "spot": "x", "kind": "gun" } ] }""")]
    [InlineData("""{ "gunSecs": 3 }""")]
    [InlineData("not json")]
    public void BadPickupsFilesAreRefused(string json) =>
        Assert.Throws<InvalidDataException>(() => PickupRules.Parse(json));

    [Fact]
    public void ThePanelsPickupNumbersSaveAndComeBack()
    {
        PickupRules rules = PickupRules.Load();
        Arsenal arsenal = Arsenal.Load();
        rules.GunSeconds = 12;
        rules.ArmourSoak = 0.5f;
        rules.Items[0].Amount = 7;
        rules.SpawnWithEveryGun = true;
        arsenal.Ammo[0].Pickup = 33;
        arsenal.Find("sluggun")!.PickupAmmo = 4;

        PickupRules fresh = PickupRules.Load();
        Arsenal freshArsenal = Arsenal.Load();
        fresh.ApplyTuning(rules.TuningToJson(arsenal), freshArsenal);

        Assert.Equal((12f, 0.5f, 7, true), (fresh.GunSeconds, fresh.ArmourSoak, fresh.Items[0].Amount, fresh.SpawnWithEveryGun));
        Assert.Equal((33, 4), (freshArsenal.Ammo[0].Pickup, freshArsenal.Find("sluggun")!.PickupAmmo));

        fresh.ApplyTuning("""{ "nothing": 3, "gunSeconds": 9 }""", freshArsenal);
        Assert.Equal(9f, fresh.GunSeconds);
        fresh.ApplyTuning("{ not json", freshArsenal);
        Assert.Equal(9f, fresh.GunSeconds);
    }

    [Fact]
    public void ThePanelShowsEachKindsTimeAndAmount()
    {
        PickupRules rules = PickupRules.Load();
        Arsenal arsenal = Arsenal.Load();
        IReadOnlyList<PickupTunable> rows = rules.Tunables(arsenal);

        Assert.Equal(rows.Count, rows.Select(r => r.Key).Distinct().Count());
        Assert.Contains(rows, r => r.Key == "item:bighealth" && r.Get() == 100);
        Assert.Contains(rows, r => r.Key == "ammo:cells" && r.Get() == 50);
        Assert.Contains(rows, r => r.Key == "gun:rocketlauncher");
        Assert.DoesNotContain(rows, r => r.Key == "gun:sidearm");
        Assert.All(rows, r => Assert.InRange(r.Get(), r.Min, r.Max));
    }
}
