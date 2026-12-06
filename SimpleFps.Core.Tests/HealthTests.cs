using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Tests;

/// <summary>Health, hurting, dying, coming back, stand-ins and bodies, on a flat floor.</summary>
public class HealthTests
{
    private static readonly MoveCommand Still = new(0, 0, 0, 0);

    /// <summary>A spot this high marks the floor at z = 0, as the maps' spawn spots do.</summary>
    private const float OnFloor = 24f;

    private static Vector3 Floor(float x) => new(x, 0, OnFloor);

    /// <summary>A real player on spot 0 and room for stand-ins at the spots along +X.</summary>
    private static readonly SpawnSpot[] Spots =
    [
        new(Floor(0), 0),
        new(Floor(300), 90),
        new(Floor(600), 180),
        new(Floor(2000), 270),
    ];

    private static Simulation Sim(MoveSettings? settings = null) =>
        new(new TestWorld().Floor(), settings ?? new MoveSettings()) { SpawnSpots = Spots };

    private static void Run(Simulation sim, int ticks, MoveCommand? cmd = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd ?? Still]);
        }
    }

    private static Damage Shot(float amount, Vector3? direction = null, float push = 0) =>
        new(amount, direction ?? Vector3.UnitX, push, DamageCause.Gun, Attacker: 1);

    private static List<SoundEvent> Heard(Simulation sim)
    {
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        return heard;
    }

    [Fact]
    public void PlayersStartWhole()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));

        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);
        Assert.Equal(0, sim.Players[0].Armour);
        Assert.False(sim.Players[0].Dead);
    }

    [Fact]
    public void AHurtTakesHealthAndShoves()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);

        sim.Hurt(0, Shot(30, Vector3.UnitX, push: 200));

        Assert.Equal(70, sim.Players[0].Health);
        Assert.Equal(200f, sim.Players[0].Velocity.X, 0.01f);
        GameEvent hurt = Assert.Single(sim.Events);
        Assert.Equal(new GameEvent(GameEventKind.Hurt, 0, 1, 30), hurt);
    }

    [Fact]
    public void LessThanHalfAPointOnlyShoves()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);

        sim.Hurt(0, Shot(0.4f, Vector3.UnitY, push: 50));

        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);
        Assert.Equal(50f, sim.Players[0].Velocity.Y, 0.01f);
        Assert.Empty(sim.Events);
    }

    [Fact]
    public void PainIsHeardOnceForAHailOfHits()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);
        Heard(sim);

        for (int i = 0; i < 12; i++)
        {
            sim.Hurt(0, Shot(4));
        }

        Assert.Equal(52, sim.Players[0].Health);
        SoundEvent pain = Assert.Single(Heard(sim));
        Assert.StartsWith("player/male/pain100_", pain.Sound, StringComparison.Ordinal);
        Assert.Equal(0, pain.Player);

        Run(sim, Vitals.PainGapTicks);
        sim.Hurt(0, Shot(4));
        Assert.StartsWith("player/male/pain50_", Assert.Single(Heard(sim)).Sound, StringComparison.Ordinal);
    }

    [Fact]
    public void ReachingZeroKills()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);
        Heard(sim);

        sim.Hurt(0, Shot(60));
        sim.Hurt(0, Shot(60));

        Assert.True(sim.Players[0].Dead);
        Assert.Equal(-20, sim.Players[0].Health);
        Assert.Contains(new GameEvent(GameEventKind.Died, 0, 1), sim.Events);
        Assert.Contains(Heard(sim), s => s.Sound.StartsWith("player/male/death", StringComparison.Ordinal));

        // The dead can be shoved but not hurt again.
        sim.Hurt(0, Shot(10, Vector3.UnitX, push: 100));
        Assert.Equal(-20, sim.Players[0].Health);
        Assert.Equal(100f, sim.Players[0].Velocity.X, 0.01f);
    }

    [Fact]
    public void TheDeadIgnoreTheirCommandsButSlideAsThrown()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);
        sim.Hurt(0, Shot(200, Vector3.UnitX, push: 400));
        float x = sim.Players[0].Position.X;

        Run(sim, 120, new MoveCommand(180, 0, 1, 0, Jump: false));

        PlayerState s = sim.Players[0];
        Assert.True(s.Dead);
        Assert.True(s.Position.X > x + 20f, "the body slides on along the shove");
        Assert.Equal(0f, s.FlatSpeed, 0.01f);
        Assert.True(s.Crouched);
    }

    [Fact]
    public void AClickBringsYouBackOnlyAfterTheWait()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(2000));
        Run(sim, 30);
        sim.Hurt(0, Shot(200));

        // Too soon: a click does nothing.
        Run(sim, 10);
        sim.Tick([new MoveCommand(0, 0, 0, 0, Attack: true)]);
        Run(sim, 5);
        Assert.True(sim.Players[0].Dead);

        Run(sim, Vitals.RespawnWaitTicks);
        sim.Tick([new MoveCommand(0, 0, 0, 0, Attack: true)]);

        PlayerState s = sim.Players[0];
        Assert.False(s.Dead);
        Assert.Equal(Vitals.StartHealth, s.Health);
        Assert.Equal(1, s.Spawns);
        Assert.Contains(new GameEvent(GameEventKind.Spawned, 0), sim.Events);
    }

    [Fact]
    public void HoldingAButtonThroughTheWaitIsNotAPress()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        Run(sim, 30);
        var holding = new MoveCommand(0, 0, 0, 0, Jump: true);
        sim.Tick([holding]);
        sim.Hurt(0, Shot(200));

        Run(sim, Vitals.RespawnWaitTicks * 2, holding);
        Assert.True(sim.Players[0].Dead);

        Run(sim, 1);
        sim.Tick([holding]);
        Assert.False(sim.Players[0].Dead);
    }

    [Fact]
    public void YouComeBackAtTheSpotFurthestFromEveryone()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(1900));
        Run(sim, 30);
        sim.Hurt(0, Shot(200));
        Run(sim, Vitals.RespawnWaitTicks);

        sim.Tick([new MoveCommand(0, 0, 0, 0, Jump: true)]);

        // Spot 0 is furthest from the other player at 1900.
        Assert.Equal(0f, sim.Players[0].Position.X, 1f);
        Assert.Equal(0f, sim.Players[0].SpawnYaw);
    }

    [Fact]
    public void StandInsTakeTheFreeSpotsNearestYou()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));

        sim.SetStandIns(2);

        Assert.Equal(3, sim.Players.Count);
        Assert.True(sim.IsStandIn(1));
        Assert.Equal(300f, sim.Players[1].Position.X, 0.01f);
        Assert.Equal(600f, sim.Players[2].Position.X, 0.01f);
        Assert.Equal(90f, sim.Players[1].Yaw);
    }

    [Fact]
    public void StandInsAreLimitedByFreeSpotsAndCanBeTakenAway()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));

        sim.SetStandIns(8);
        Assert.Equal(3, sim.StandInCount);

        sim.SetStandIns(1);
        Assert.Equal(1, sim.StandInCount);
        Assert.Equal(2, sim.Players.Count);
        Assert.False(sim.IsStandIn(0));
    }

    [Fact]
    public void StandInsStandStillAndComeBackByThemselvesElsewhere()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.SetStandIns(1);
        Run(sim, 60);
        Vector3 standing = sim.Players[1].Position;
        Assert.Equal(300f, standing.X, 0.01f);

        sim.Hurt(1, Shot(200));
        Run(sim, Vitals.StandInRespawnTicks - 1);
        Assert.True(sim.Players[1].Dead);

        Run(sim, 1);
        PlayerState back = sim.Players[1];
        Assert.False(back.Dead);
        Assert.NotEqual(300f, back.Position.X);
        Assert.Contains(back.Position.X, new[] { 600f, 2000f });
    }

    [Fact]
    public void BodiesAreSolidToEachOther()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.SetStandIns(1);

        Run(sim, 120, new MoveCommand(0, 0, 1, 0));

        // Two half widths apart, less whatever a squeeze against the other body took off.
        float gap = sim.Players[1].Position.X - sim.Players[0].Position.X;
        Assert.InRange(gap, 27.5f, 33f);
    }

    /// <summary>
    /// Pressing into someone squeezes you narrower. Ease off and you spring back wide, a little inside
    /// them, and a body you're inside never blocks you, so pushing again takes you through. Found by
    /// accident, and kept: Matthew likes it (2026-12-07). Walking into someone off-centre slides you
    /// round them instead, by the corner slide.
    /// </summary>
    [Fact]
    public void PressingIntoSomeoneThenPushingAgainTakesYouThrough()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.SetStandIns(1);
        float them = sim.Players[1].Position.X;

        Run(sim, 90, new MoveCommand(0, 0, 1, 0));
        Assert.True(sim.Players[0].Position.X < them, "the first push stops you");
        Assert.True(sim.Players[0].HalfWidth < PlayerHull.FullHalfWidth, "pressing squeezes you");

        Run(sim, 90);
        Assert.Equal(PlayerHull.FullHalfWidth, sim.Players[0].HalfWidth);

        Run(sim, 90, new MoveCommand(0, 0, 1, 0));
        Assert.True(sim.Players[0].Position.X > them + 100f, "pushing again takes you through");
        Assert.Equal(them, sim.Players[1].Position.X, 0.01f);
    }

    [Fact]
    public void YouCanStandOnSomeone()
    {
        var stack = new Simulation(new TestWorld().Floor(), new MoveSettings());
        stack.AddPlayer(Floor(0));
        stack.AddPlayer(new Vector3(0, 0, OnFloor + 100));
        Run(stack, 120);

        Assert.True(stack.Players[1].OnGround);
        Assert.Equal(stack.Players[0].Position.Z + 56f, stack.Players[1].Position.Z, 0.1f);
    }

    [Fact]
    public void BodiesThatOverlapCanWalkApart()
    {
        var sim = new Simulation(new TestWorld().Floor(), new MoveSettings());
        sim.AddPlayer(Floor(0));
        sim.AddPlayer(Floor(10));

        Run(sim, 60, new MoveCommand(0, 0, 1, 0));

        Assert.True(sim.Players[0].Position.X > 100f);
    }

    [Fact]
    public void TheDeadAreSolidToNobody()
    {
        Simulation sim = Sim();
        sim.AddPlayer(Floor(0));
        sim.SetStandIns(1);
        Run(sim, 30);
        sim.Hurt(1, Shot(200));

        Run(sim, 120, new MoveCommand(0, 0, 1, 0));

        Assert.True(sim.Players[0].Position.X > 400f);
    }

    [Fact]
    public void BodiesOutOfTheWayChangeNothing()
    {
        var alone = new Simulation(new TestWorld().Floor(), new MoveSettings());
        var company = new Simulation(new TestWorld().Floor(), new MoveSettings());
        alone.AddPlayer(Floor(0));
        company.AddPlayer(Floor(0));
        company.AddPlayer(new Vector3(0, 3000, OnFloor));

        for (int i = 0; i < 600; i++)
        {
            var cmd = new MoveCommand(i * 0.7f, 0, 1, (i / 50) % 2 == 0 ? 1 : -1, Jump: true);
            alone.Tick([cmd]);
            company.Tick([cmd]);
            Assert.Equal(alone.Players[0].Position, company.Players[0].Position);
            Assert.Equal(alone.Players[0].Velocity, company.Players[0].Velocity);
        }
    }

    [Fact]
    public void FallsDoNotHurtUnlessFallDamageIsOn()
    {
        Simulation off = Sim();
        off.AddPlayer(new Vector3(0, 0, 1000));
        Run(off, 180);
        Assert.Equal(Vitals.StartHealth, off.Players[0].Health);

        Simulation on = Sim(new MoveSettings { FallDamage = true });
        on.AddPlayer(new Vector3(0, 0, 1000));
        var hurts = new List<GameEvent>();
        for (int i = 0; i < 180; i++)
        {
            on.Tick([Still]);
            hurts.AddRange(on.Events.Where(e => e.Kind == GameEventKind.Hurt));
        }

        // About 1,260 units a second on landing, so about 33.
        GameEvent fall = Assert.Single(hurts);
        Assert.Equal(DamageCause.Fall, fall.Cause);
        Assert.InRange(fall.Amount, 28, 38);
        Assert.Equal(Vitals.StartHealth - fall.Amount, on.Players[0].Health);
    }

    [Fact]
    public void HopsAndShortDropsNeverHurt()
    {
        Simulation sim = Sim(new MoveSettings { FallDamage = true });
        sim.AddPlayer(new Vector3(0, 0, 200));

        Run(sim, 600, new MoveCommand(0, 0, 1, 0, Jump: true));

        Assert.Equal(Vitals.StartHealth, sim.Players[0].Health);
    }

    [Fact]
    public void SpawnSpotsAreTheDeathmatchOnesOrElseTheStarts()
    {
        List<BspEntity> both = BspEntity.Parse("""
            { "classname" "info_player_start" "origin" "1 2 3" }
            { "classname" "info_player_deathmatch" "origin" "10 20 30" "angle" "90" }
            { "classname" "info_player_deathmatch" "origin" "40 50 60" }
            """);
        List<BspEntity> startOnly = BspEntity.Parse("""{ "classname" "info_player_start" "origin" "1 2 3" "angle" "45" }""");

        Assert.Equal([new SpawnSpot(new Vector3(10, 20, 30), 90), new SpawnSpot(new Vector3(40, 50, 60), 0)], SpawnSpot.Read(both));
        Assert.Equal([new SpawnSpot(new Vector3(1, 2, 3), 45)], SpawnSpot.Read(startOnly));
        Assert.Empty(SpawnSpot.Read(BspEntity.Parse("""{ "classname" "worldspawn" }""")));
    }
}
