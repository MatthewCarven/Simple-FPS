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
/// Flying rounds and blasts (5b): the rocket's flight, direct hits, blasts falling off with
/// distance and stopped by walls, your own blasts at half strength, blast jumping, rounds into the
/// sky and against doors, and the lights rounds and blasts carry. Bolts and grenades are in
/// RoundTests.BoltsAndGrenades.cs.
/// </summary>
public partial class RoundTests
{
    /// <summary>A spot this high marks the floor at z = 0, as the maps' spawn spots do.</summary>
    private const float OnFloor = 24f;

    private static readonly MoveCommand Still = new(0, 0, 0, 0);

    /// <summary>Long enough for a player just added to drop from the spawn lift onto the floor.</summary>
    private const int Settle = 30;

    private static Vector3 Floor(float x, float y = 0) => new(x, y, OnFloor);

    private static MoveCommand Fire(float yaw = 0, float pitch = 0) => new(yaw, pitch, 0, 0, Attack: true);

    private static void Run(Simulation sim, int ticks, MoveCommand? cmd = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd ?? Still]);
        }
    }

    /// <summary>A simulation with player 0 spawned with every gun (5c's switch), the named one up and ready, settled on the floor.</summary>
    private static (Simulation Sim, Gun Gun) Holding(string id, Vector3 at, MoveSettings? settings = null, ICollisionWorld? world = null, MapObjects? map = null)
    {
        var sim = new Simulation(world ?? new TestWorld().Floor(), settings ?? new MoveSettings(), map, pickups: TestRules.EveryGun());
        Gun gun = sim.Arsenal.Find(id)!;
        sim.AddPlayer(at);
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = gun.Slot });
        Assert.Equal(gun.Index, sim.Players[0].Gun);
        Assert.False(sim.Players[0].Switching);
        return (sim, gun);
    }

    /// <summary>Ticks with the command once, then still, until a round stops; returns that tick's impacts.</summary>
    private static List<Impact> FireUntilImpact(Simulation sim, MoveCommand fire, int most = 600)
    {
        sim.Tick([fire]);
        for (int i = 0; i < most; i++)
        {
            if (sim.Impacts.Count > 0)
            {
                return sim.Impacts.ToList();
            }

            sim.Tick([Still]);
        }

        Assert.Fail("No round stopped.");
        return [];
    }

    private static Vector3 Middle(in PlayerState s) => s.Position + ((s.Mins + s.Maxs) * 0.5f);

    /// <summary>The health a blast at <paramref name="at"/> takes from a body, by its middle's distance.</summary>
    private static int BlastHurt(Gun gun, Vector3 at, in PlayerState body, float share = 1f) =>
        (int)MathF.Round(gun.BlastDamage * BlastFalloff.Share(gun.BlastRadius, Vector3.Distance(at, Middle(body))) * share, MidpointRounding.AwayFromZero);

    private static Box B(float x0, float y0, float z0, float x1, float y1, float z1) => new(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));

    // The rocket launcher.

    [Fact]
    public void TheRocketLauncherIsReadyWithASpeedABlastSoundsAndLights()
    {
        Gun rocket = Arsenal.Load().Find("rocketlauncher")!;

        Assert.True(rocket.Ready);
        Assert.Equal(GunBehaviour.Rocket, rocket.Behaviour);
        Assert.True(rocket.Flies && rocket.Blasts);
        Assert.True(rocket.Speed > 0 && rocket.BlastDamage > 0 && rocket.BlastPush > 0 && rocket.BlastRadius > 0);
        Assert.NotEmpty(rocket.Sounds);
        Assert.NotNull(rocket.FlySound);
        Assert.NotEmpty(rocket.BlastSounds);
        Assert.NotNull(rocket.RoundLight);
        Assert.NotNull(rocket.BlastLight);
    }

    [Fact]
    public void ARocketFliesStraightFromTheEyeAtItsOwnSpeedNotTheShooters()
    {
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0));

        // Run along +X to full speed, then fire to the side.
        Run(sim, 60, new MoveCommand(0, 0, 1, 0));
        Assert.True(sim.Players[0].FlatSpeed > 250f);
        sim.Tick([new MoveCommand(90, 0, 1, 0, Attack: true)]);

        Round round = Assert.Single(sim.Rounds);
        Assert.Equal(0f, round.Velocity.X, 0.01f);
        Assert.Equal(gun.Speed, round.Velocity.Y, 0.01f);
        Assert.Equal(0f, round.Velocity.Z, 0.01f);

        // It flew its first tick's way in the tick it was fired, from where the eye was.
        Assert.True(Vector3.Distance(round.From + (round.Velocity / GameInfo.TickRate), round.Position) < 1e-3f);
        Assert.Equal(0, round.Shooter);

        Vector3 was = round.Position;
        sim.Tick([Still]);
        Assert.True(Vector3.Distance(was + (round.Velocity / GameInfo.TickRate), Assert.Single(sim.Rounds).Position) < 1e-3f);
    }

    [Fact]
    public void ARocketGoesOffAtTheWallWithItsSoundAndItsFlyingLoopStops()
    {
        var world = new TestWorld().Floor().Box(new Vector3(400, -500, 0), new Vector3(416, 500, 300));
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0), world: world);
        sim.Sounds.TakeWaiting([]);

        sim.Tick([Fire()]);
        int loop = Assert.Single(sim.Sounds.Loops.Select((l, i) => (l, i)).Where(x => x.l.On && x.l.Sound == gun.FlySound)).i;

        Impact impact = Assert.Single(FireUntilImpact(sim, Still));
        Assert.True(impact.Blast && impact.HitWall);
        Assert.Equal(-1, impact.Target);
        Assert.Equal(0, impact.Model);
        Assert.Equal(400f, impact.Point.X, 0.1f);
        Assert.Equal(-Vector3.UnitX, impact.Normal);
        Assert.Empty(sim.Rounds);
        Assert.False(sim.Sounds.Loops[loop].On);

        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        Assert.Contains(heard, e => e.Sound == gun.BlastSounds[0] && Vector3.Distance(e.Origin, impact.Point) < 0.01f);

        // The next rocket carries the same loop again, rather than adding one.
        int loops = sim.Sounds.Loops.Count;
        Run(sim, 120);
        sim.Tick([Fire()]);
        Assert.Equal(loops, sim.Sounds.Loops.Count);
        Assert.True(sim.Sounds.Loops[loop].On);
    }

    [Fact]
    public void ADirectHitTakesTheHitAndEveryoneElseNearTakesTheBlast()
    {
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0));
        gun.Damage = 40;
        sim.AddPlayer(Floor(300));
        sim.AddPlayer(Floor(300, 60));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.Equal(1, impact.Target);
        Assert.False(impact.HitWall);
        Assert.Equal(284f, impact.Point.X, 0.1f);

        // The one struck takes the hit, not the blast as well, shoved along the rocket's line.
        GameEvent struck = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Hurt && e.Player == 1);
        Assert.Equal(DamageCause.Gun, struck.Cause);
        Assert.Equal(40, struck.Amount);
        Assert.Equal(0, struck.Other);
        Assert.Equal(gun.Push, sim.Players[1].Velocity.X, 1f);

        // The one beside them takes the blast, by distance.
        GameEvent beside = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Hurt && e.Player == 2);
        Assert.Equal(DamageCause.Blast, beside.Cause);
        Assert.Equal(gun.Index, beside.Gun);
        Assert.Equal(BlastHurt(gun, impact.Point, sim.Players[2]), beside.Amount);

        // The shooter, 284 away, is out of reach.
        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);
    }

    // Blasts.

    [Fact]
    public void ABlastsShareFallsInAStraightLineFromAllAtTheCentreToNoneAtTheEdge()
    {
        Assert.Equal(1f, BlastFalloff.Share(150, 0));
        Assert.Equal(0.5f, BlastFalloff.Share(150, 75));
        Assert.Equal(0.25f, BlastFalloff.Share(200, 150));
        Assert.Equal(0f, BlastFalloff.Share(150, 150));
        Assert.Equal(0f, BlastFalloff.Share(150, 400));
        Assert.Equal(0f, BlastFalloff.Share(0, 0));
    }

    [Fact]
    public void ABlastHurtsAndShovesLessWithDistanceAndNotAtAllOutOfReach()
    {
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0));
        sim.AddPlayer(Floor(60));
        sim.AddPlayer(Floor(0, 110));
        sim.AddPlayer(Floor(-200));
        Run(sim, Settle);
        PlayerState near = sim.Players[1];
        PlayerState far = sim.Players[2];

        // Straight down at your feet: the blast is beneath the shooter.
        Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: 90)));
        Assert.True(impact.HitWall);
        Assert.Equal(0f, impact.Point.X, 0.01f);
        Assert.Equal(0f, impact.Point.Z, 0.1f);

        int nearHurt = BlastHurt(gun, impact.Point, near);
        int farHurt = BlastHurt(gun, impact.Point, far);
        Assert.True(nearHurt > farHurt && farHurt > 0, $"{nearHurt} near, {farHurt} far");
        Assert.Equal(Vitals.StartHealth - nearHurt, sim.Players[1].Health);
        Assert.Equal(Vitals.StartHealth - farHurt, sim.Players[2].Health);
        Assert.Equal(Vitals.StartHealth, sim.Players[3].Health);
        Assert.Equal(Vector3.Zero, sim.Players[3].Velocity);

        // Each is shoved straight away from the blast, as hard as its share.
        foreach ((int who, PlayerState before) in new[] { (1, near), (2, far) })
        {
            Vector3 away = Vector3.Normalize(Middle(before) - impact.Point);
            float share = BlastFalloff.Share(gun.BlastRadius, Vector3.Distance(impact.Point, Middle(before)));
            Vector3 shove = sim.Players[who].Velocity - before.Velocity;
            Assert.Equal(gun.BlastPush * share, shove.Length(), 0.5f);
            Assert.True(Vector3.Dot(Vector3.Normalize(shove), away) > 0.999f, $"{shove} against {away}");
        }

        GameEvent hurt = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Hurt && e.Player == 1);
        Assert.Equal(DamageCause.Blast, hurt.Cause);
        Assert.Equal(0, hurt.Other);
    }

    [Fact]
    public void WallsShelterBodiesFromABlast()
    {
        var world = new TestWorld().Floor().Box(new Vector3(100, -500, 0), new Vector3(116, 500, 300));
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0), world: world);
        sim.AddPlayer(Floor(160));
        sim.AddPlayer(Floor(60, 60));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.Equal(100f, impact.Point.X, 0.1f);

        // Behind the wall, well within reach, but hidden.
        Assert.True(Vector3.Distance(impact.Point, Middle(sim.Players[1])) < gun.BlastRadius * 0.6f);
        Assert.Equal(Vitals.StartHealth, sim.Players[1].Health);
        Assert.Equal(Vector3.Zero, sim.Players[1].Velocity);

        // On the near side, in the open, hurt.
        Assert.True(sim.Players[2].Health < Vitals.StartHealth);
    }

    [Fact]
    public void ABlastReachesABodyThatOnlyPartlyShowsOverAWall()
    {
        // A blast on the floor in front of a low wall: the wall hides the body's middle, not its head.
        var world = new TestWorld().Floor().Box(new Vector3(100, -500, 0), new Vector3(116, 500, 20));
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0), world: world);
        sim.AddPlayer(Floor(140));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: 30)));
        Assert.Equal(46f / MathF.Tan(float.DegreesToRadians(30)), impact.Point.X, 0.5f);
        Assert.Equal(0f, impact.Point.Z, 0.1f);
        Assert.True(Vector3.Distance(impact.Point, Middle(sim.Players[1])) < gun.BlastRadius);
        Assert.True(sim.Players[1].Health < Vitals.StartHealth);

        // Taller, the same wall hides all of them.
        var tall = new TestWorld().Floor().Box(new Vector3(100, -500, 0), new Vector3(116, 500, 80));
        (Simulation hidden, _) = Holding("rocketlauncher", Floor(0), world: tall);
        hidden.AddPlayer(Floor(140));
        Run(hidden, Settle);
        FireUntilImpact(hidden, Fire(pitch: 30));
        Assert.Equal(Vitals.StartHealth, hidden.Players[1].Health);
    }

    [Fact]
    public void YourOwnBlastHurtsYouAtHalfStrengthAndShovesYouFully()
    {
        foreach ((float hurtShare, float shoveShare) in new[] { (0.5f, 1f), (1f, 1f), (0f, 2f) })
        {
            // Recoil's top speed doesn't hold blasts back.
            var settings = new MoveSettings { SelfBlastHurt = hurtShare, SelfBlastShove = shoveShare, RecoilTopSpeed = 100 };
            (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0), settings);
            PlayerState before = sim.Players[0];

            Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: 90)));
            float share = BlastFalloff.Share(gun.BlastRadius, Vector3.Distance(impact.Point, Middle(before)));

            Assert.Equal(Vitals.StartHealth - BlastHurt(gun, impact.Point, before, hurtShare), sim.Players[0].Health);
            Assert.Equal(gun.BlastPush * share * shoveShare, sim.Players[0].Velocity.Z, 0.5f);
        }

        // Someone else's blast hurts you fully, whatever the shares.
        (Simulation other, Gun rocket) = Holding("rocketlauncher", Floor(0), new MoveSettings { SelfBlastHurt = 0.5f });
        other.AddPlayer(Floor(60));
        Run(other, Settle);
        PlayerState them = other.Players[1];
        Impact blast = Assert.Single(FireUntilImpact(other, Fire(pitch: 90)));
        Assert.Equal(Vitals.StartHealth - BlastHurt(rocket, blast.Point, them), other.Players[1].Health);
    }

    [Fact]
    public void JumpingAndFiringAtYourFeetIsABlastJump()
    {
        float Peak(bool fire, out int health)
        {
            (Simulation sim, _) = Holding("rocketlauncher", Floor(0));
            float start = sim.Players[0].Position.Z;
            sim.Tick([new MoveCommand(0, 90, 0, 0, Jump: true, Attack: fire)]);
            float top = start;
            for (int i = 0; i < 300; i++)
            {
                sim.Tick([new MoveCommand(0, 90, 0, 0)]);
                top = MathF.Max(top, sim.Players[0].Position.Z);
            }

            health = sim.Players[0].Health;
            return top - start;
        }

        float jump = Peak(fire: false, out int unhurt);
        float blastJump = Peak(fire: true, out int health);

        Assert.Equal(Vitals.StartHealth, unhurt);
        Assert.InRange(jump, 40f, 50f);
        Assert.True(blastJump > jump * 4f, $"a blast jump rose {blastJump:F0} against a jump's {jump:F0}");

        // It costs, but it's no suicide: roughly a third of your health, as Matthew was told.
        Assert.InRange(Vitals.StartHealth - health, 20, 50);
    }

    // Rounds and what they meet.

    [Fact]
    public void YourOwnRoundsPassThroughYouButHitTheDead()
    {
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0));
        gun.BlastRadius = 10f;
        sim.AddPlayer(Floor(200));
        Run(sim, Settle);
        sim.Hurt(1, new Damage(500, Vector3.Zero, 0, DamageCause.Fall));
        Run(sim, 30);
        Assert.True(sim.Players[1].Dead);

        // Aimed down at the body's middle, lying low: it flies out of the shooter's own body and hits it.
        PlayerState body = sim.Players[1];
        Vector3 eye = sim.Players[0].Position + (Vector3.UnitZ * sim.Players[0].EyeHeight);
        Vector3 to = Middle(body) - eye;
        float pitch = float.RadiansToDegrees(MathF.Atan2(-to.Z, to.X));
        Impact impact = Assert.Single(FireUntilImpact(sim, Fire(pitch: pitch)));

        Assert.Equal(1, impact.Target);
        Assert.True(sim.Players[1].Velocity.X > 0f);
    }

    [Fact]
    public void ARoundIntoTheSkyIsSimplyGone()
    {
        var sky = new ClipPlane[]
        {
            new(Vector3.UnitX, 500, SurfaceFlags.Sky), new(-Vector3.UnitX, 500, SurfaceFlags.Sky),
            new(Vector3.UnitY, 500, SurfaceFlags.Sky), new(-Vector3.UnitY, 500, SurfaceFlags.Sky),
            new(Vector3.UnitZ, 400, SurfaceFlags.Sky), new(-Vector3.UnitZ, -300, SurfaceFlags.Sky),
        };
        var world = new TestWorld().Floor().Add(sky);
        (Simulation sim, Gun gun) = Holding("rocketlauncher", Floor(0), world: world);
        sim.Sounds.TakeWaiting([]);

        sim.Tick([Fire(pitch: -90)]);
        for (int i = 0; i < 60 && sim.Rounds.Count > 0; i++)
        {
            Assert.Empty(sim.Impacts);
            sim.Tick([Still]);
        }

        Assert.Empty(sim.Rounds);
        Assert.Empty(sim.Impacts);
        Assert.All(sim.Sounds.Loops, l => Assert.False(l.On));
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        Assert.DoesNotContain(heard, e => gun.BlastSounds.Contains(e.Sound));
    }

    [Fact]
    public void ARoundThatMeetsNothingGoesAwayInTime()
    {
        (Simulation sim, _) = Holding("rocketlauncher", Floor(0));
        sim.Tick([Fire()]);
        Run(sim, Simulation.RoundLifeTicks - 2);
        Assert.Single(sim.Rounds);

        Run(sim, 1);
        Assert.Empty(sim.Rounds);
        Assert.Empty(sim.Impacts);
    }

    [Fact]
    public void ARocketGoesOffAtAClosedDoorWhichSheltersWhoeverIsBehindIt()
    {
        var world = new TestWorld().Floor();
        MapObjects map = MapObjects.Spawn(
            BspEntity.Parse("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" }"""),
            new BoxModels([default, B(200, -64, 0, 216, 64, 128)]),
            world);
        (Simulation sim, _) = Holding("rocketlauncher", Floor(0), world: world, map: map);
        sim.AddPlayer(Floor(260));
        Run(sim, Settle);

        Impact impact = Assert.Single(FireUntilImpact(sim, Fire()));
        Assert.True(impact.HitWall && impact.Blast);
        Assert.Equal(1, impact.Model);
        Assert.Equal(200f, impact.Point.X, 0.1f);
        Assert.Equal(Vitals.StartHealth, sim.Players[1].Health);
    }

    [Theory]
    [InlineData("rocketlauncher")]
    [InlineData("pulsegun")]
    [InlineData("grenadelauncher")]
    [InlineData("bigblast")]
    public void TheSameRoundsComeOutOfTheSameCommands(string id)
    {
        List<string> Play()
        {
            (Simulation sim, _) = Holding(id, Floor(0));
            sim.AddPlayer(Floor(250, 40));
            var seen = new List<string>();
            for (int i = 0; i < 200; i++)
            {
                sim.Tick([new MoveCommand(i * 3f, (i % 40) - 10, 1, 0, Jump: i % 30 == 0, Attack: true)]);
                seen.AddRange(sim.Rounds.Select(r => $"{r.Id} {r.Position} {r.Velocity}"));
                seen.AddRange(sim.Impacts.Select(x => x.ToString()));
                seen.AddRange(sim.Tendrils.Select(x => x.ToString()));
                seen.AddRange(sim.Players.Select(p => $"{p.Position} {p.Health}"));
            }

            return seen;
        }

        Assert.Equal(Play(), Play());
    }

    // What the game draws.

    [Fact]
    public void EveryFlyingGunCarriesASmallLightAndEveryBlastFlashes()
    {
        foreach (Gun gun in Arsenal.Load().Guns.Where(g => g.Ready && g.Flies))
        {
            GunLight round = Assert.IsType<GunLight>(gun.RoundLight);
            Assert.Equal(3, round.Colour.Count);
            Assert.InRange(round.Reach, 1f, GunLight.MostReach);
            if (gun.Blasts)
            {
                GunLight flash = Assert.IsType<GunLight>(gun.BlastLight);
                Assert.InRange(flash.Reach, 1f, GunLight.MostReach);
                Assert.InRange(flash.Seconds, 0.05f, 2f);
            }
        }
    }

    [Theory]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "behaviour": "rocket", "ready": true } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "roundLight": { "colour": [1, 1], "reach": 100 } } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "roundLight": { "colour": [1, 1, 2], "reach": 100 } } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "blastLight": { "colour": [1, 1, 1], "reach": 0 } } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "blastLight": { "colour": [1, 1, 1], "reach": 900 } } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "behaviour": "grenade", "ready": true, "speed": 600, "bounce": 0.5 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "behaviour": "grenade", "ready": true, "speed": 600, "fuse": 2, "bounce": 1.5 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "behaviour": "ball", "ready": true, "speed": 400, "drain": -5 } ] }""")]
    [InlineData("""{ "ammo": [], "guns": [ { "id": "a", "name": "A", "slot": 1, "behaviour": "ball", "ready": true, "speed": 400, "windUp": -1 } ] }""")]
    public void AFlyingGunWithNoSpeedABadLightABadFuseOrANegativeDrainIsRefused(string json) =>
        Assert.Throws<InvalidDataException>(() => Arsenal.Parse(json));
}
