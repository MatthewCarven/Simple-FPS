using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>
/// Bolts (the sidearm and the pulse gun) and grenades (5b, step 2): bolts flying straight with no
/// fall, the sidearm never running out, the pulse gun's steady rate and whir, and grenades lobbing,
/// bouncing, rolling to rest, going off on their fuse or on touching someone, passing through
/// their shooter and the dead, riding lifts and being crushed.
/// </summary>
public partial class RoundTests
{
    private static float Eye(in PlayerState s) => s.Position.Z + s.EyeHeight;

    /// <summary>Ticks with the command once, then still, until a round stops; returns how many ticks that took, the firing one included.</summary>
    private static int TicksUntilImpact(Simulation sim, MoveCommand fire, int most = 1200)
    {
        sim.Tick([fire]);
        int ticks = 1;
        while (sim.Impacts.Count == 0 && ticks < most)
        {
            sim.Tick([Still]);
            ticks++;
        }

        Assert.NotEmpty(sim.Impacts);
        return ticks;
    }

    // Bolts.

    [Fact]
    public void TheSidearmIsInYourHandAtSpawnFiresBoltsAndNeverRunsOut()
    {
        var sim = new Simulation(new TestWorld().Floor(), new MoveSettings());
        sim.AddPlayer(Floor(0));
        Gun sidearm = sim.Arsenal.Guns[sim.Players[0].Gun];

        Assert.Equal("sidearm", sidearm.Id);
        Assert.Equal(1, sidearm.Slot);
        Assert.Equal(GunBehaviour.Bolt, sidearm.Behaviour);
        Assert.True(sidearm.Flies && !sidearm.Blasts && !sidearm.Falls && sidearm.Speed > 0);
        Assert.Equal(-1, sidearm.Ammo);
        Assert.NotEmpty(sidearm.Sounds);
        Assert.NotEmpty(sidearm.WallSounds);

        // Ten seconds of holding the trigger: every shot fires, and it never clicks empty.
        int shots = 0;
        int clicks = 0;
        for (int i = 0; i < GameInfo.TickRate * 10; i++)
        {
            sim.Tick([Fire()]);
            shots += sim.Events.Count(e => e.Kind == GameEventKind.Fired);
            clicks += sim.Events.Count(e => e.Kind == GameEventKind.Empty);
        }

        Assert.Equal((int)(sidearm.ShotsPerSecond * 10), shots);
        Assert.Equal(0, clicks);
        Assert.Equal(sidearm.Index, sim.Players[0].Gun);
    }

    [Fact]
    public void ABoltFliesStraightAtItsOwnSpeedWithNoFallAndStopsAtAWallWithItsSound()
    {
        var world = new TestWorld().Floor().Box(new Vector3(610, -200, 0), new Vector3(626, 200, 300));
        (Simulation sim, Gun gun) = Holding("sidearm", Floor(0), world: world);
        Run(sim, Settle);
        sim.Sounds.TakeWaiting([]);
        float eye = Eye(sim.Players[0]);

        sim.Tick([Fire()]);
        Round bolt = Assert.Single(sim.Rounds);
        Assert.True(Vector3.Distance(new Vector3(gun.Speed, 0, 0), bolt.Velocity) < 1e-3f, $"{bolt.Velocity}");

        var heard = new List<SoundEvent>();
        int ticks = 1;
        while (sim.Impacts.Count == 0 && ticks < 300)
        {
            Assert.Equal(eye, Assert.Single(sim.Rounds).Position.Z, 0.01f);
            sim.Sounds.TakeWaiting(heard);
            sim.Tick([Still]);
            ticks++;
        }

        sim.Sounds.TakeWaiting(heard);
        Impact impact = Assert.Single(sim.Impacts);
        Assert.True(impact.HitWall && !impact.Blast && impact.Target < 0);
        Assert.Equal(610f, impact.Point.X, 0.1f);
        Assert.Equal(eye, impact.Point.Z, 0.01f);
        Assert.Equal(-Vector3.UnitX, impact.Normal);
        Assert.Equal((int)MathF.Ceiling(610f / (gun.Speed / GameInfo.TickRate)), ticks);
        Assert.Empty(sim.Rounds);
        Assert.Contains(heard, e => gun.WallSounds.Contains(e.Sound) && Vector3.Distance(e.Origin, impact.Point) < 1f);
    }

    [Fact]
    public void ABoltHitsSomeoneForItsDamageAndPushWithNoBlast()
    {
        (Simulation sim, Gun gun) = Holding("sidearm", Floor(0));
        sim.AddPlayer(Floor(200));
        sim.AddPlayer(Floor(200, 40));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));

        Assert.Equal(1, impact.Target);
        Assert.False(impact.Blast);
        Assert.Equal(Vitals.StartHealth - (int)gun.Damage, sim.Players[1].Health);
        Assert.True(sim.Players[1].Velocity.X > 0f);
        Assert.Equal(Vitals.StartHealth, sim.Players[2].Health);
    }

    [Fact]
    public void ThePulseGunFiresFasterBoltsAtASteadyRateFromTheFirstShotAndWhirs()
    {
        (Simulation sim, Gun gun) = Holding("pulsegun", Floor(0));
        Assert.Equal(GunBehaviour.Bolt, gun.Behaviour);
        Assert.True(gun.Speed > sim.Arsenal.Find("sidearm")!.Speed);
        Assert.False(gun.Spins);
        Assert.True(gun.Whirs && gun.SpinUpSound is not null && gun.SpinDownSound is not null);
        int cells = sim.Players[0].Ammo[gun.Ammo];
        sim.Sounds.TakeWaiting([]);

        var heard = new List<SoundEvent>();
        var fired = new List<int>();
        for (int i = 0; i < GameInfo.TickRate; i++)
        {
            sim.Tick([Fire()]);
            if (sim.Events.Any(e => e.Kind == GameEventKind.Fired))
            {
                fired.Add(i);
            }

            sim.Sounds.TakeWaiting(heard);
        }

        sim.Tick([Still]);
        sim.Sounds.TakeWaiting(heard);

        Assert.Equal((int)gun.ShotsPerSecond, fired.Count);
        Assert.All(fired.Zip(fired.Skip(1)), gap => Assert.Equal(GameInfo.TickRate / gun.ShotsPerSecond, gap.Second - gap.First, 0.01f));
        Assert.Equal(cells - (fired.Count * gun.AmmoPerShot), sim.Players[0].Ammo[gun.Ammo]);
        List<string> whirs = heard.Select(e => e.Sound).Where(s => s == gun.SpinUpSound || s == gun.SpinDownSound).ToList();
        Assert.Equal([gun.SpinUpSound!, gun.SpinDownSound!], whirs);
    }

    // Grenades.

    [Fact]
    public void AGrenadeFiredLevelLobsUpThenFallsAtItsOwnSpeedWhateverTheShooters()
    {
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(0));
        Assert.True(gun.Falls && gun.Blasts && gun.Lob > 0 && gun.Fuse > 0 && gun.Bounce is > 0 and < 1);
        Run(sim, 30, new MoveCommand(0, 0, 1, 0));
        Assert.True(sim.Players[0].Velocity.X > 100f);
        float eye = Eye(sim.Players[0]);

        sim.Tick([new MoveCommand(0, 0, 1, 0, Attack: true)]);
        Round grenade = Assert.Single(sim.Rounds);
        Assert.Equal(gun.Speed, grenade.Velocity.X, 0.01f);
        Assert.Equal(gun.Lob - (sim.Settings.Gravity / GameInfo.TickRate), grenade.Velocity.Z, 0.01f);

        float highest = grenade.Position.Z;
        for (int i = 0; i < 30; i++)
        {
            sim.Tick([Still]);
            highest = MathF.Max(highest, Assert.Single(sim.Rounds).Position.Z);
        }

        Assert.True(highest > eye + 10f, $"{highest} against an eye at {eye}");
        Assert.True(sim.Rounds[0].Velocity.Z < 0f);
        Assert.Equal(gun.Speed, sim.Rounds[0].Velocity.X, 0.01f);
    }

    [Fact]
    public void AGrenadeBouncesOffTheFloorWithASoundThenRollsToRest()
    {
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(0));
        Run(sim, Settle);
        sim.Sounds.TakeWaiting([]);
        var heard = new List<SoundEvent>();

        sim.Tick([Fire(pitch: 45)]);
        float before = Assert.Single(sim.Rounds).Velocity.Z;
        int bounces = 0;
        for (int i = 0; i < 120; i++)
        {
            sim.Tick([Still]);
            Round g = Assert.Single(sim.Rounds);
            if (before < -100f && g.Velocity.Z > 0f)
            {
                // Back off the floor at the bounce's share of the speed it came in at, a tick's fall included.
                bounces++;
                Assert.InRange(g.Velocity.Z, 0f, (-before + (sim.Settings.Gravity / GameInfo.TickRate)) * gun.Bounce + 0.01f);
            }

            before = g.Velocity.Z;
            Assert.True(g.Position.Z >= Simulation.GrenadeRadius, $"{g.Position}");
        }

        sim.Sounds.TakeWaiting(heard);
        Assert.True(bounces >= 2, $"{bounces} bounces");
        Assert.Contains(heard, e => gun.WallSounds.Contains(e.Sound));
        Round rest = Assert.Single(sim.Rounds);
        Assert.True(rest.Velocity.Length() < 0.01f, $"{rest.Velocity}");
        Assert.Equal(Simulation.GrenadeRadius, rest.Position.Z, 0.1f);
        Assert.Empty(sim.Impacts);
    }

    [Fact]
    public void AGrenadeGoesOffWhenItsFuseRunsOutScorchingTheFloorUnderIt()
    {
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(0));
        Run(sim, Settle);
        sim.Sounds.TakeWaiting([]);

        int ticks = TicksUntilImpact(sim, Fire(pitch: 45));

        Assert.Equal((int)MathF.Round(gun.Fuse * GameInfo.TickRate), ticks);
        Impact impact = Assert.Single(sim.Impacts);
        Assert.True(impact.Blast && impact.HitWall && impact.Target < 0);
        Assert.Equal(Vector3.UnitZ, impact.Normal);
        Assert.Equal(0, impact.Model);
        Assert.Empty(sim.Rounds);
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        Assert.Contains(heard, e => gun.BlastSounds.Contains(e.Sound));
    }

    [Fact]
    public void AGrenadeGoesOffAtOnceOnTouchingSomeoneElseWhoTakesItsHitAndNotItsBlast()
    {
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(0));
        gun.Damage = 30f;
        sim.AddPlayer(Floor(150));
        Run(sim, Settle);

        int ticks = TicksUntilImpact(sim, Fire(pitch: 15));

        Impact impact = Assert.Single(sim.Impacts);
        Assert.Equal(1, impact.Target);
        Assert.True(impact.Blast && !impact.HitWall);
        Assert.True(ticks < GameInfo.TickRate / 2, $"{ticks} ticks");
        Assert.Equal(Vitals.StartHealth - (int)gun.Damage, sim.Players[1].Health);
    }

    [Fact]
    public void YourOwnGrenadeDroppedAtYourFeetPassesThroughYouAndItsBlastThrowsYouUp()
    {
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(0));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: 90)));

        Assert.True(impact.Blast);
        Assert.Equal(-1, impact.Target);
        Assert.Equal(0f, impact.Point.X, 0.01f);
        Assert.Equal(0f, impact.Point.Y, 0.01f);
        PlayerState s = sim.Players[0];
        Assert.Equal(Vitals.StartHealth - BlastHurt(gun, impact.Point, s, sim.Settings.SelfBlastHurt), s.Health);
        Assert.True(s.Velocity.Z > 180f, $"{s.Velocity}");
    }

    [Fact]
    public void GrenadesPassThroughTheDead()
    {
        (Simulation sim, _) = Holding("grenadelauncher", Floor(0));
        sim.AddPlayer(Floor(150));
        Run(sim, Settle);
        sim.Hurt(1, new Damage(500, Vector3.UnitZ, 0, DamageCause.Fall));
        Run(sim, 30);
        Assert.True(sim.Players[1].Dead);

        // Low, it lands short and rolls on through the body lying there.
        Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: 30)));

        Assert.Equal(-1, impact.Target);
        Assert.True(impact.Point.X > 170f, $"{impact.Point}");
    }

    [Fact]
    public void AGrenadeIntoTheSkyIsSimplyGone()
    {
        var sky = new ClipPlane[]
        {
            new(Vector3.UnitX, 500, SurfaceFlags.Sky), new(-Vector3.UnitX, 500, SurfaceFlags.Sky),
            new(Vector3.UnitY, 500, SurfaceFlags.Sky), new(-Vector3.UnitY, 500, SurfaceFlags.Sky),
            new(Vector3.UnitZ, 400, SurfaceFlags.Sky), new(-Vector3.UnitZ, -300, SurfaceFlags.Sky),
        };
        (Simulation sim, _) = Holding("grenadelauncher", Floor(0), world: new TestWorld().Floor().Add(sky));

        sim.Tick([Fire(pitch: -90)]);
        for (int i = 0; i < 60 && sim.Rounds.Count > 0; i++)
        {
            Assert.Empty(sim.Impacts);
            sim.Tick([Still]);
        }

        Assert.Empty(sim.Rounds);
        Assert.Empty(sim.Impacts);
    }

    [Fact]
    public void AGrenadeRidesALiftDownAndBackUp()
    {
        // A named lift waits at the top, a block from 0 to 128 high, until it's used. Standing on it at the bottom brings it back up.
        var world = new TestWorld().Floor();
        MapObjects map = MapObjects.Spawn(
            BspEntity.Parse("""{ "classname" "func_plat" "model" "*1" "targetname" "l" }"""),
            new BoxModels([default, B(236, -64, 0, 364, 64, 128)]),
            world);
        Plat lift = Assert.Single(map.Brushes.OfType<Plat>());
        (Simulation sim, Gun gun) = Holding("grenadelauncher", new Vector3(300, 0, 128 + OnFloor), world: world, map: map);
        gun.Fuse = 30f;
        Run(sim, Settle);

        sim.Tick([Fire(pitch: 90)]);
        Run(sim, 2 * GameInfo.TickRate);
        Assert.Equal(128f + Simulation.GrenadeRadius, Assert.Single(sim.Rounds).Position.Z, 0.1f);

        lift.Use(map, -1);
        for (int i = 0; i < 1200 && lift.State != LiftState.Low; i++)
        {
            sim.Tick([Still]);
        }

        Assert.Equal(LiftState.Low, lift.State);
        Assert.True(Assert.Single(sim.Rounds).Position.Z < 64f, $"{sim.Rounds[0].Position}");

        for (int i = 0; i < 1200 && lift.State != LiftState.High; i++)
        {
            sim.Tick([Still]);
        }

        Assert.Equal(LiftState.High, lift.State);
        Round grenade = Assert.Single(sim.Rounds);
        Assert.Equal(128f + Simulation.GrenadeRadius, grenade.Position.Z, 0.5f);
        Assert.Equal(300f, grenade.Position.X, 0.01f);
        Assert.Empty(sim.Impacts);
    }

    [Fact]
    public void AGrenadeSomethingMovesIntoWithNoRoomAboveGoesOff()
    {
        // A train 128 square and 32 high, running +X from x = 0 at 100 a second.
        var world = new TestWorld().Floor();
        MapObjects map = MapObjects.Spawn(
            BspEntity.Parse("""
                { "classname" "func_train" "model" "*1" "target" "a" "speed" "100" }
                { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
                { "classname" "path_corner" "targetname" "b" "target" "a" "origin" "4000 0 0" }
                """),
            new BoxModels([default, B(-64, -64, 0, 64, 64, 32)]),
            world);
        (Simulation sim, Gun gun) = Holding("grenadelauncher", Floor(400), world: world, map: map);
        gun.Fuse = 20f;

        // Dropped at the feet, then the shooter steps out of the train's way.
        sim.Tick([Fire(pitch: 90)]);
        Run(sim, GameInfo.TickRate, new MoveCommand(-90, 0, 1, 0));
        Assert.Single(sim.Rounds);
        int ticks = GameInfo.TickRate + 1;
        while (sim.Impacts.Count == 0 && ticks < 10 * GameInfo.TickRate)
        {
            sim.Tick([Still]);
            ticks++;
        }

        Impact impact = Assert.Single(sim.Impacts);
        Assert.True(impact.Blast && impact.Target < 0);
        Assert.Equal(400f, impact.Point.X, 0.01f);
        Assert.True(ticks < gun.Fuse * GameInfo.TickRate);
    }

    // The panel.

    [Fact]
    public void TheGrenadesLobFuseAndBounceAreOnThePanelForGrenadesOnly()
    {
        Arsenal arsenal = Arsenal.Load();
        Gun grenades = arsenal.Find("grenadelauncher")!;
        foreach (string key in new[] { "lob", "fuse", "bounce" })
        {
            GunTunable row = GunTunable.All.Single(t => t.Key == key);
            Assert.True(row.ShownFor(grenades), key);
            Assert.False(row.ShownFor(arsenal.Find("rocketlauncher")!), key);
            Assert.False(row.ShownFor(arsenal.Find("pulsegun")!), key);
        }

        GunTunable.All.Single(t => t.Key == "fuse").Set(grenades, 0f);
        GunTunable.All.Single(t => t.Key == "bounce").Set(grenades, 3f);
        Assert.True(grenades.Fuse > 0f);
        Assert.Equal(1f, grenades.Bounce);
    }
}
