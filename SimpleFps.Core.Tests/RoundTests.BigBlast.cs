using System.Numerics;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>
/// The big blast (5b, step 3): its wind-up, which can't be called off; its slow ball, a little
/// faster than you run; the drain on everyone it can see nearby as it flies; and its burst, a wide
/// blast and a flash hurting everyone it can see, sparing its shooter and whoever it struck.
/// </summary>
public partial class RoundTests
{
    private static int WindUpTicks(Gun gun) => (int)MathF.Round(gun.WindUp * GameInfo.TickRate);

    /// <summary>Fires, then ticks still until the ball is out; returns it.</summary>
    private static Round FireBall(Simulation sim, Gun gun, MoveCommand? fire = null)
    {
        sim.Tick([fire ?? Fire()]);
        for (int i = 0; i < WindUpTicks(gun); i++)
        {
            sim.Tick([Still]);
        }

        return Assert.Single(sim.Rounds);
    }

    /// <summary>The health the flash takes from a body it can see, by its middle's distance from the burst.</summary>
    private static int FlashHurt(Gun gun, Vector3 at, in PlayerState body) =>
        (int)MathF.Round(gun.FlashDamage * BlastFalloff.Share(gun.FlashReach, Vector3.Distance(at, Middle(body))), MidpointRounding.AwayFromZero);

    private static IEnumerable<GameEvent> HurtsOf(Simulation sim, int player) =>
        sim.Events.Where(e => e.Kind == GameEventKind.Hurt && e.Player == player);

    [Fact]
    public void TheBigBlastWindsUpPaidAndHeardAtOnceThenItsBallGoesAlongWhereverYouAimByThen()
    {
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));
        Assert.True(gun.Ready && gun.WindsUp && gun.Drains && gun.Flashes && gun.Blasts);
        Assert.Equal(48, WindUpTicks(gun));
        int cells = sim.Players[0].Ammo[gun.Ammo];
        sim.Sounds.TakeWaiting([]);

        sim.Tick([Fire()]);

        // Paid and heard at once, but nothing has gone yet, and there's no kick.
        Assert.Equal(cells - gun.AmmoPerShot, sim.Players[0].Ammo[gun.Ammo]);
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        Assert.Contains(heard, e => e.Sound == gun.Sounds[0]);
        Assert.Empty(sim.Rounds);
        Assert.DoesNotContain(sim.Events, e => e.Kind == GameEventKind.Fired);
        Assert.Equal(Vector3.Zero, sim.Players[0].Velocity);
        Assert.Equal(WindUpTicks(gun), sim.WindUpTicksLeft(0));

        // Let go and turn to face +Y while it winds up: it goes anyway, along the new aim, kicking you back.
        var turned = new MoveCommand(90, 0, 0, 0);
        for (int i = 1; i < WindUpTicks(gun); i++)
        {
            sim.Tick([turned]);
            Assert.Empty(sim.Rounds);
            Assert.Equal(WindUpTicks(gun) - i, sim.WindUpTicksLeft(0));
        }

        sim.Tick([turned]);
        Round ball = Assert.Single(sim.Rounds);
        Assert.Equal(0f, ball.Velocity.X, 0.01f);
        Assert.Equal(gun.Speed, ball.Velocity.Y, 0.01f);
        Assert.Equal(0f, ball.Velocity.Z, 0.01f);
        Assert.Contains(sim.Events, e => e.Kind == GameEventKind.Fired && e.Gun == gun.Index);
        Assert.True(sim.Players[0].Velocity.Y < 0f, $"kicked {sim.Players[0].Velocity}");
        Assert.Equal(0, sim.WindUpTicksLeft(0));
        Assert.Equal(cells - gun.AmmoPerShot, sim.Players[0].Ammo[gun.Ammo]);
    }

    [Fact]
    public void AWindUpCantBeCalledOffByChangingGunAndTheTriggerWaitsForIt()
    {
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));

        // Even at a rate that would fire again during the wind-up, holding the trigger starts no second one.
        gun.ShotsPerSecond = 10;
        int cells = sim.Players[0].Ammo[gun.Ammo];
        sim.Tick([Fire()]);
        Gun shotgun = sim.Arsenal.Find("shotgun")!;
        for (int i = 1; i < WindUpTicks(gun); i++)
        {
            sim.Tick([Fire() with { Pick = shotgun.Slot }]);
            Assert.Equal(gun.Index, sim.Players[0].Gun);
            Assert.Empty(sim.Rounds);
            Assert.Equal(cells - gun.AmmoPerShot, sim.Players[0].Ammo[gun.Ammo]);
        }

        sim.Tick([Fire()]);
        Assert.Single(sim.Rounds);

        // Once it's gone, the change asked for goes through.
        Run(sim, Simulation.RaiseTicks + 2);
        Assert.Equal(shotgun.Index, sim.Players[0].Gun);
    }

    [Fact]
    public void AShooterWhoDiesWindingUpLosesTheShot()
    {
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));
        sim.Tick([Fire()]);
        Run(sim, 10);
        sim.Hurt(0, new Damage(500, Vector3.Zero, 0, DamageCause.Fall));
        Assert.True(sim.Players[0].Dead);
        Assert.Equal(0, sim.WindUpTicksLeft(0));

        Run(sim, Vitals.RespawnWaitTicks + 10);
        Assert.Empty(sim.Rounds);

        // Back again, it doesn't go off late either.
        sim.Tick([Fire()]);
        Assert.False(sim.Players[0].Dead);
        Run(sim, WindUpTicks(gun) * 2);
        Assert.Empty(sim.Rounds);
        Assert.Equal(0, sim.WindUpTicksLeft(0));
    }

    [Fact]
    public void TheBallFliesStraightAtItsOwnSpeedALittleFasterThanYouRun()
    {
        var settings = new MoveSettings();
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0), settings);

        // Close up you can't outrun it; from far off there's time to get something in the way (Matthew, 2026-12-07).
        Assert.InRange(gun.Speed, settings.RunSpeed * 1.1f, settings.RunSpeed * 1.5f);

        Round ball = FireBall(sim, gun);
        Assert.Equal(gun.Speed, ball.Velocity.X, 0.01f);
        Vector3 was = ball.Position;
        Run(sim, 30);
        Round later = Assert.Single(sim.Rounds);
        Assert.True(Vector3.Distance(was + (Vector3.UnitX * gun.Speed * 0.5f), later.Position) < 1e-2f, $"{later.Position}");
    }

    [Fact]
    public void TheBallDrainsEveryoneLivingItCanSeeWithinReachFiveBitesASecondButNotItsShooter()
    {
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));
        gun.Speed = 50;
        sim.AddPlayer(Floor(200, 300));
        sim.AddPlayer(Floor(-100, -600));
        Run(sim, Settle);

        FireBall(sim, gun);
        Run(sim, GameInfo.TickRate - 1);
        Assert.Equal(GameInfo.TickRate, Assert.Single(sim.Rounds).Ticks);

        // A second of it: five bites of a fifth of its drain each, from the one in reach only.
        int bite = (int)(gun.Drain / Simulation.DrainBitesPerSecond);
        Assert.Equal(5, bite);
        Assert.Equal(Vitals.StartHealth - (int)gun.Drain, sim.Players[1].Health);
        Assert.Equal(Vitals.StartHealth, sim.Players[2].Health);
        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);
        Assert.True(Vector3.Distance(sim.Rounds[0].Position, Middle(sim.Players[2])) > gun.DrainReach);

        // Each bite is one hurt, a damage number of its own, with no shove.
        GameEvent bitten = Assert.Single(HurtsOf(sim, 1));
        Assert.Equal(DamageCause.Drain, bitten.Cause);
        Assert.Equal(bite, bitten.Amount);
        Assert.Equal(0, bitten.Other);
        Assert.Equal(gun.Index, bitten.Gun);
        Assert.Equal(0f, sim.Players[1].Velocity.Length(), 0.01f);

        // A tendril from the ball to them, every tick, bite or not.
        Tendril tendril = Assert.Single(sim.Tendrils);
        Assert.Equal(1, tendril.Target);
        Assert.False(tendril.Flash);
        Assert.Equal(sim.Rounds[0].Position, tendril.From);
        Assert.Equal(Middle(sim.Players[1]), tendril.To);
        Run(sim, 1);
        Assert.Single(sim.Tendrils);
        Assert.Empty(HurtsOf(sim, 1));
    }

    [Fact]
    public void TheDrainDoesntReachThroughWallsOrTheDead()
    {
        var world = new TestWorld().Floor().Box(new Vector3(-500, 150, 0), new Vector3(500, 166, 300));
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0), world: world);
        gun.Speed = 50;
        sim.AddPlayer(Floor(0, 300));
        sim.AddPlayer(Floor(0, -300));
        Run(sim, Settle);
        sim.Hurt(2, new Damage(500, Vector3.Zero, 0, DamageCause.Fall));

        FireBall(sim, gun);
        Run(sim, GameInfo.TickRate * 2);

        Assert.Equal(Vitals.StartHealth, sim.Players[1].Health);
        Assert.Empty(sim.Tendrils);
        Assert.DoesNotContain(sim.Events, e => e.Cause == DamageCause.Drain);
    }

    [Fact]
    public void FourSecondsInTheBallsRoomKillsFromFullHealth()
    {
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));
        gun.Speed = 10;
        sim.AddPlayer(Floor(0, 300));
        Run(sim, Settle);

        FireBall(sim, gun);
        Run(sim, (GameInfo.TickRate * 4) - 2);
        Assert.False(sim.Players[1].Dead);
        Assert.Equal(5, sim.Players[1].Health);

        Run(sim, 1);
        Assert.True(sim.Players[1].Dead);
        GameEvent died = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Died);
        Assert.Equal(DamageCause.Drain, died.Cause);
        Assert.Equal(0, died.Other);
    }

    [Fact]
    public void TheFlashHurtsEveryoneItCanSeeLessWithDistanceButNotItsShooter()
    {
        // A wall ahead for the ball to burst on, and someone hiding just behind it.
        var world = new TestWorld().Floor().Box(new Vector3(400, -2000, 0), new Vector3(416, 2000, 300));
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0), world: world);
        gun.Drain = 0;
        sim.AddPlayer(Floor(-100, 400));
        sim.AddPlayer(Floor(-800, 0));
        sim.AddPlayer(Floor(600, 0));
        Run(sim, Settle);
        PlayerState near = sim.Players[1];

        Impact burst = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.True(burst.HitWall && burst.Blast);
        Assert.Equal(400f, burst.Point.X, 0.1f);

        // Out of the blast's reach, in sight of the flash: hurt by distance, and not shoved.
        float distance = Vector3.Distance(burst.Point, Middle(near));
        Assert.InRange(distance, gun.BlastRadius, gun.FlashReach);
        int flashed = FlashHurt(gun, burst.Point, near);
        Assert.InRange(flashed, 20, 60);
        GameEvent hurt = Assert.Single(HurtsOf(sim, 1));
        Assert.Equal(DamageCause.Flash, hurt.Cause);
        Assert.Equal(flashed, hurt.Amount);
        Assert.Equal(0, hurt.Other);
        Assert.Equal(Vitals.StartHealth - flashed, sim.Players[1].Health);
        Assert.Equal(Vector3.Zero, sim.Players[1].Velocity);

        // Beyond its reach, behind the wall, or its shooter: untouched.
        Assert.True(Vector3.Distance(burst.Point, Middle(sim.Players[2])) > gun.FlashReach);
        Assert.Equal(Vitals.StartHealth, sim.Players[2].Health);
        Assert.Equal(Vitals.StartHealth, sim.Players[3].Health);
        Assert.True(Vector3.Distance(burst.Point, Middle(sim.Players[0])) < gun.FlashReach * 0.5f);
        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);

        // A tendril from the burst to the one it struck, for the game to flash.
        Tendril tendril = Assert.Single(sim.Tendrils);
        Assert.True(tendril.Flash);
        Assert.Equal(1, tendril.Target);
        Assert.Equal(burst.Point + (burst.Normal * Simulation.BlastLift), tendril.From);
    }

    [Fact]
    public void ADirectHitTakesTheHitAloneAndEveryoneElseNearTakesTheBlastAndTheFlash()
    {
        // Even 199 health alone doesn't live through a direct hit (Matthew, 2026-12-07); only armour will.
        Assert.True(Arsenal.Load().Find("bigblast")!.Damage > 199f);

        // Turned down here, so the one struck lives to show they took nothing else, as they will in armour.
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0));
        gun.Drain = 0;
        gun.Damage = 40;
        sim.AddPlayer(Floor(300));
        sim.AddPlayer(Floor(300, 200));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.Equal(1, impact.Target);
        GameEvent struck = Assert.Single(HurtsOf(sim, 1));
        Assert.Equal(DamageCause.Gun, struck.Cause);
        Assert.Equal(40, struck.Amount);
        Assert.Equal(Vitals.StartHealth - 40, sim.Players[1].Health);

        // Near enough to take some of the blast and live, then the flash on top.
        List<GameEvent> beside = HurtsOf(sim, 2).ToList();
        Assert.Equal([DamageCause.Blast, DamageCause.Flash], beside.Select(e => e.Cause));
        Assert.Equal(BlastHurt(gun, impact.Point, sim.Players[2]), beside[0].Amount);
        Assert.Equal(FlashHurt(gun, impact.Point, sim.Players[2]), beside[1].Amount);
        Assert.Equal(2, Assert.Single(sim.Tendrils).Target);
    }

    [Fact]
    public void YourOwnBurstHurtsYouOnlyByItsBlastAtHalf()
    {
        var world = new TestWorld().Floor().Box(new Vector3(120, -500, 0), new Vector3(136, 500, 300));
        (Simulation sim, Gun gun) = Holding("bigblast", Floor(0), world: world);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.Equal(120f, impact.Point.X, 0.1f);

        GameEvent hurt = Assert.Single(HurtsOf(sim, 0));
        Assert.Equal(DamageCause.Blast, hurt.Cause);
        int expected = BlastHurt(gun, impact.Point, sim.Players[0], new MoveSettings().SelfBlastHurt);
        Assert.True(expected > 0);
        Assert.Equal(expected, hurt.Amount);
        Assert.Empty(sim.Tendrils);
    }

    [Fact]
    public void TheBigBlastsWindUpDrainAndFlashAreOnThePanelForItAlone()
    {
        Arsenal arsenal = Arsenal.Load();
        Gun big = arsenal.Find("bigblast")!;
        List<GunTunable> rows = new[] { "windUp", "drain", "drainReach", "flashDamage", "flashReach" }
            .Select(key => GunTunable.All.Single(t => t.Key == key)).ToList();
        foreach (GunTunable row in rows)
        {
            Assert.True(row.ShownFor(big), row.Key);
            foreach (string other in new[] { "rocketlauncher", "grenadelauncher", "pulsegun", "shotgun" })
            {
                Assert.False(row.ShownFor(arsenal.Find(other)!), $"{row.Key} for {other}");
            }
        }

        foreach (GunTunable row in rows)
        {
            row.Set(big, -10f);
            Assert.Equal(0f, row.Get(big));
        }
    }
}
