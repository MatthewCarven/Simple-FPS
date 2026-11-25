using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Tests;

/// <summary>
/// Doors, lifts, buttons, trains, spinning things, walls and pools, over a big floor whose top is
/// at z = 0. Brush models are single boxes, numbered from *1 in the order given, and in map space
/// unless the entity has an origin.
/// </summary>
public class MoverTests
{
    private const float FeetOnFloor = 24f + ICollisionWorld.SurfaceGap;
    private const float Dt = 1f / GameInfo.TickRate;

    private static readonly MoveCommand Idle = new(0, 0, 0, 0);

    private static (Simulation Sim, MapObjects Map) World(string entities, Box[] models, TestWorld? world = null, Contents[]? contents = null, MapAreas? areas = null)
    {
        world ??= new TestWorld().Floor();
        var boxes = new List<Box> { default };
        boxes.AddRange(models);
        Contents[]? all = contents is null ? null : [Contents.Solid, .. contents];
        MapObjects map = MapObjects.Spawn(BspEntity.Parse(entities), new BoxModels(boxes, all), world, areas);
        return (new Simulation(world, new MoveSettings(), map), map);
    }

    private static (Simulation Sim, MapObjects Map) World(string entities, params Box[] models) => World(entities, models, null);

    private static Box B(float x0, float y0, float z0, float x1, float y1, float z1) => new(new Vector3(x0, y0, z0), new Vector3(x1, y1, z1));

    /// <summary>Adds a player standing with their feet at <paramref name="z"/>.</summary>
    private static int Stand(Simulation sim, float x, float y, float z = 0) =>
        sim.AddPlayer(new Vector3(x, y, z + FeetOnFloor - PlayerHull.SpawnLift));

    private static void Run(Simulation sim, int ticks, MoveCommand? cmd = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            sim.Tick([cmd ?? Idle]);
        }
    }

    /// <summary>Runs until the condition holds, returning the ticks it took, or fails after the limit.</summary>
    private static int RunUntil(Simulation sim, Func<bool> done, int limit = 2000, MoveCommand? cmd = null)
    {
        for (int i = 1; i <= limit; i++)
        {
            sim.Tick([cmd ?? Idle]);
            if (done())
            {
                return i;
            }
        }

        Assert.Fail($"not done after {limit} ticks");
        return limit;
    }

    private static T Only<T>(MapObjects map) => Assert.Single(map.Brushes.OfType<T>());

    private static List<SoundEvent> Heard(MapObjects map)
    {
        var heard = new List<SoundEvent>();
        map.Sounds.TakeWaiting(heard);
        return heard;
    }

    // How poses turn.

    [Fact]
    public void PosesTurnTheWayTheMapsDo()
    {
        var yaw = new Placement(new Pose(Vector3.Zero, new Vector3(0, 90, 0)));
        var pitch = new Placement(new Pose(Vector3.Zero, new Vector3(90, 0, 0)));
        var roll = new Placement(new Pose(Vector3.Zero, new Vector3(0, 0, 90)));
        var within = new Vector3Within(1e-5f);

        Assert.Equal(Vector3.UnitY, yaw.ToWorld(Vector3.UnitX), within);
        Assert.Equal(-Vector3.UnitZ, pitch.ToWorld(Vector3.UnitX), within);
        Assert.Equal(Vector3.UnitZ, roll.ToWorld(Vector3.UnitY), within);

        // The forward direction matches how push zones and doors read their angles.
        var turned = new Placement(new Pose(Vector3.Zero, new Vector3(30, 60, 0)));
        Assert.Equal(EntityKeys.Direction(new Vector3(30, 60, 0)), turned.ToWorld(Vector3.UnitX), within);

        var anywhere = new Placement(new Pose(new Vector3(10, -20, 30), new Vector3(15, 200, -40)));
        Vector3 point = new(3, 7, -11);
        Assert.Equal(point, anywhere.ToLocal(anywhere.ToWorld(point)), within);
    }

    [Fact]
    public void DrawingBetweenTicksTakesTheShortWayRound()
    {
        Pose between = Pose.Between(new Pose(Vector3.Zero, new Vector3(0, 359, 0)), new Pose(Vector3.Zero, new Vector3(0, 1, 0)), 0.5f);
        Assert.Equal(0f, Pose.Wrap(between.Angles.Y), 1e-4f);
    }

    // Collision.

    [Fact]
    public void SweepsHitAMovedModelWhereItIsNow()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" }""", B(200, -64, 0, 216, 64, 128));
        ICollisionWorld collision = map.Collision!;
        var mins = new Vector3(-16, -16, -24);
        var maxs = new Vector3(16, 16, 32);

        TraceResult shut = collision.Trace(new Vector3(100, 0, 40), new Vector3(300, 0, 40), mins, maxs, Contents.PlayerSolid);
        Assert.Equal(184f - ICollisionWorld.SurfaceGap, shut.End.X, 0.01f);
        Assert.Equal(1, shut.Model);

        map.FirstNamed("d")!.Use(map, -1);
        RunUntil(sim, () => Only<Door>(map).State == DoorState.Open);
        Assert.Equal(new Vector3(0, 120, 0), Only<Door>(map).Pose.Origin);
        Assert.True(collision.Trace(new Vector3(100, 0, 40), new Vector3(300, 0, 40), mins, maxs, Contents.PlayerSolid).Clear);
        Assert.Equal(1, collision.Trace(new Vector3(100, 120, 40), new Vector3(300, 120, 40), mins, maxs, Contents.PlayerSolid).Model);
    }

    [Fact]
    public void ATurnedModelIsHitTurned()
    {
        // A plank hinged at the origin, lying along +X, swung a quarter turn to lie along +Y.
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door_rotating" "model" "*1" "origin" "0 0 0" "distance" "90" "targetname" "d" }""", B(0, -4, 0, 64, 4, 96));
        ICollisionWorld collision = map.Collision!;

        Assert.Equal(-4f - ICollisionWorld.SurfaceGap, collision.Trace(new Vector3(32, -100, 40), new Vector3(32, 100, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).End.Y, 0.01f);

        map.FirstNamed("d")!.Use(map, -1);
        RunUntil(sim, () => Only<Door>(map).State == DoorState.Open);
        Assert.Equal(new Vector3(0, 90, 0), Only<Door>(map).Pose.Angles);
        Assert.True(collision.Trace(new Vector3(32, -100, 40), new Vector3(32, 100, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).Clear);
        TraceResult across = collision.Trace(new Vector3(-100, 32, 40), new Vector3(100, 32, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid);
        Assert.Equal(-4f - ICollisionWorld.SurfaceGap, across.End.X, 0.01f);
        Assert.Equal(-1f, across.Normal.X, 1e-4f);
    }

    [Fact]
    public void APoolIsWaterWhereItIsAndMovesWhenUsed()
    {
        (Simulation sim, MapObjects map) = World(
            """{ "classname" "func_water" "model" "*1" "angle" "-2" "speed" "100" "targetname" "pool" "sounds" "1" }""",
            [B(-64, -64, 0, 64, 64, 64)],
            contents: [Contents.Water]);

        Assert.Equal(Contents.Water, map.Collision!.PointContents(new Vector3(0, 0, 32)) & Contents.Liquid);
        Assert.True(map.Collision.Trace(new Vector3(0, 0, 100), new Vector3(0, 0, 10), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).Clear);

        map.FirstNamed("pool")!.Use(map, -1);
        RunUntil(sim, () => !Only<Door>(map).Moving);
        Assert.Equal(new Vector3(0, 0, -64), Only<Door>(map).Pose.Origin);
        Assert.Equal(Contents.None, map.Collision.PointContents(new Vector3(0, 0, 32)) & Contents.Liquid);
        Assert.Equal(Contents.Water, map.Collision.PointContents(new Vector3(0, 0, -32)) & Contents.Liquid);
    }

    [Fact]
    public void YouSwimInAPool()
    {
        (Simulation sim, _) = World("""{ "classname" "func_water" "model" "*1" }""", [B(-256, -256, 0, 256, 256, 200)], contents: [Contents.Water]);
        Stand(sim, 0, 0, 100);
        Run(sim, 2);
        Assert.Equal(3, sim.Players[0].WaterLevel);
    }

    // Doors.

    private const string WalkUpDoor = """{ "classname" "func_door" "model" "*1" "angle" "90" "wait" "1" }""";

    [Fact]
    public void ADoorWithNoNameOpensWhenYouWalkUpAndClosesOnceYouLeave()
    {
        (Simulation sim, MapObjects map) = World(WalkUpDoor, B(200, -64, 0, 216, 64, 128));
        Door door = Only<Door>(map);
        Stand(sim, 100, 0);
        Run(sim, 5);
        Assert.Equal(DoorState.Shut, door.State);

        // 60 units out from the door, its opening space reaches the player's front.
        sim.Teleport(0, new Vector3(150, 0, FeetOnFloor));
        Run(sim, 1);
        Assert.Equal(DoorState.Opening, door.State);
        Assert.Equal(200f / GameInfo.TickRate, door.Pose.Origin.Y, 1e-3f);

        // Twice its speed of 100, as in deathmatch: 120 units in 36 ticks.
        int ticks = RunUntil(sim, () => door.State == DoorState.Open);
        Assert.Equal(35, ticks);
        Assert.Equal(new Vector3(0, 120, 0), door.Pose.Origin);

        // Standing by it keeps it open.
        Run(sim, 180);
        Assert.Equal(DoorState.Open, door.State);

        sim.Teleport(0, new Vector3(-400, 0, FeetOnFloor));
        int closing = RunUntil(sim, () => door.State == DoorState.Closing);
        Assert.InRange(closing, 1, 60);
        RunUntil(sim, () => door.State == DoorState.Shut);
        Assert.Equal(door.Built, door.Pose);
    }

    [Fact]
    public void ANamedDoorOpensOnlyWhenUsedAndFiresItsTargetsAsItOpens()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "target" "lamp" "wait" "-1" }
            { "classname" "func_explosive" "targetname" "lamp" }
            """, B(200, -64, 0, 216, 64, 128));
        Door door = Only<Door>(map);
        Stand(sim, 150, 0);
        Run(sim, 30);
        Assert.Equal(DoorState.Shut, door.State);

        map.FirstNamed("d")!.Use(map, 0);
        Assert.Contains(map.Events, e => e.Kind == MapEventKind.Used && e.Player == 0);
        RunUntil(sim, () => door.State == DoorState.Open);

        // A wait of -1 never closes.
        Run(sim, 600);
        Assert.Equal(DoorState.Open, door.State);
    }

    [Fact]
    public void AToggleDoorClosesWhenUsedAgain()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "0" "targetname" "d" "spawnflags" "32" }""", B(200, -64, 0, 216, 64, 128));
        Door door = Only<Door>(map);
        door.Use(map, -1);
        RunUntil(sim, () => door.State == DoorState.Open);
        Run(sim, 600);
        Assert.Equal(DoorState.Open, door.State);

        door.Use(map, -1);
        Assert.Equal(DoorState.Closing, door.State);
        RunUntil(sim, () => door.State == DoorState.Shut);
    }

    [Fact]
    public void ADoorThatStartsOpenRestsAwayAndUsingItShutsIt()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "spawnflags" "1" "wait" "-1" }""", B(200, -64, 0, 216, 64, 128));
        Door door = Only<Door>(map);
        Assert.Equal(new Vector3(0, 120, 0), door.Pose.Origin);

        door.Use(map, -1);
        RunUntil(sim, () => door.State == DoorState.Open);
        Assert.Equal(door.Built, door.Pose);
    }

    [Fact]
    public void DoorsInATeamOpenTogetherAndArriveTogether()
    {
        // Two halves of a double door, one twice as wide, so it's sped up to match.
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_door" "model" "*1" "angle" "90" "team" "pair" "targetname" "d" "sounds" "1" }
            { "classname" "func_door" "model" "*2" "angle" "270" "team" "pair" }
            """, B(200, 0, 0, 216, 64, 128), B(200, -128, 0, 216, 0, 128));
        Door left = map.Brushes.OfType<Door>().First();
        Door right = map.Brushes.OfType<Door>().Last();

        right.Use(map, -1);
        Assert.Equal(DoorState.Opening, left.State);
        Assert.Equal(DoorState.Opening, right.State);
        Assert.Equal(right.Speed, left.Speed * 120f / 56f, 0.01f);
        RunUntil(sim, () => left.State == DoorState.Open);
        Assert.Equal(DoorState.Open, right.State);
        Assert.Equal(new Vector3(0, -120, 0), right.Pose.Origin);
    }

    [Fact]
    public void ANamedDoorWithAMessageSaysItWhenTouchedUntilItsUsed()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "message" "Opened elsewhere" }""", B(200, -64, 0, 216, 64, 128));
        Stand(sim, 200 - 16 - 0.5f, 0);
        sim.Tick([Idle]);
        Assert.Equal("Opened elsewhere", Assert.Single(map.Events, e => e.Kind == MapEventKind.Message).Text);
        Assert.Contains(Heard(map), s => s.Sound == MapObjects.MessageSound && s.Player == 0);

        // Not again for five seconds, and never once it's been used.
        Run(sim, 120);
        Assert.DoesNotContain(map.Events, e => e.Kind == MapEventKind.Message);
        map.FirstNamed("d")!.Use(map, -1);
        sim.Teleport(0, new Vector3(200 - 16 - 0.5f, 0, FeetOnFloor));
        for (int i = 0; i < 400; i++)
        {
            sim.Tick([Idle]);
            Assert.DoesNotContain(map.Events, e => e.Kind == MapEventKind.Message);
        }
    }

    [Fact]
    public void ADoorThatNeedsShootingStaysShutForNow()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "health" "10" }""", B(200, -64, 0, 216, 64, 128));
        Stand(sim, 150, 0);
        Run(sim, 60);
        Assert.Equal(DoorState.Shut, Only<Door>(map).State);
        Assert.Contains(map.Problems, p => p.Contains("opens to a shot", StringComparison.Ordinal));
    }

    [Fact]
    public void ASwingingDoorTurnsItsDistanceAboutItsAxis()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_door_rotating" "model" "*1" "origin" "0 0 0" "distance" "90" "speed" "90" "targetname" "z" }
            { "classname" "func_door_rotating" "model" "*2" "origin" "500 0 0" "distance" "45" "targetname" "x" "spawnflags" "66" }
            { "classname" "func_door_rotating" "model" "*3" "origin" "-500 0 0" "targetname" "y" "spawnflags" "128" }
            """, B(0, -4, 0, 64, 4, 96), B(0, -4, 0, 64, 4, 96), B(0, -4, 0, 64, 4, 96));
        Door[] doors = map.Brushes.OfType<Door>().ToArray();
        foreach (Door door in doors)
        {
            door.Use(map, -1);
        }

        Assert.Equal(60, RunUntil(sim, () => doors[0].State == DoorState.Open));
        RunUntil(sim, () => doors.All(d => d.State == DoorState.Open));
        Assert.Equal(new Vector3(0, 90, 0), doors[0].Pose.Angles);
        Assert.Equal(new Vector3(0, 0, -45), doors[1].Pose.Angles);
        Assert.Equal(new Vector3(90, 0, 0), doors[2].Pose.Angles);
    }

    [Fact]
    public void ASecretDoorStepsBackPausesThenSlidesAsideAndComesBack()
    {
        // 64 long along its angle (+X), 16 thick: it steps 16 to the right (-Y), then 64 along +X.
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door_secret" "model" "*1" "angle" "0" "targetname" "s" "wait" "2" }""", B(0, 0, 0, 64, 16, 96));
        SecretDoor door = Only<SecretDoor>(map);
        Assert.False(door.NeedsShooting);
        door.Use(map, -1);

        // 16 units at 50 a second.
        RunUntil(sim, () => !door.Moving);
        Assert.Equal(new Vector3(0, -16, 0), door.Pose.Origin);
        int pause = RunUntil(sim, () => door.Moving);
        Assert.InRange(pause, 59, 61);
        RunUntil(sim, () => !door.Moving);
        Assert.Equal(new Vector3(64, -16, 0), door.Pose.Origin);
        RunUntil(sim, () => door.IsShut);
        Assert.Equal(door.Built, door.Pose);
    }

    [Fact]
    public void ASecretDoorWithNoNameWaitsForAShot()
    {
        (Simulation _, MapObjects map) = World("""{ "classname" "func_door_secret" "model" "*1" "angle" "0" }""", B(0, 0, 0, 64, 16, 96));
        Assert.True(Only<SecretDoor>(map).NeedsShooting);
        Assert.Contains(map.Problems, p => p.Contains("func_door_secret", StringComparison.Ordinal) && p.Contains("shot", StringComparison.Ordinal));
    }

    // Pushing and backing off.

    [Fact]
    public void AClosingDoorShovesYouAlongAndBacksOffWhenYouCantGo()
    {
        // The door slides down -Y to shut. A wall stands at y < -100, so a player in its path is shoved into it.
        var world = new TestWorld().Floor().Box(new Vector3(100, -400, 0), new Vector3(300, -100, 200));
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "wait" "0.5" "spawnflags" "1" }""", [B(150, -100, 0, 166, 28, 128)], world);
        Door door = Only<Door>(map);
        Assert.Equal(new Vector3(0, 120, 0), door.Pose.Origin);

        Stand(sim, 158, 0);
        Run(sim, 2);
        door.Use(map, -1);
        Assert.Equal(DoorState.Opening, door.State);
        int ticks = RunUntil(sim, () => door.State == DoorState.Closing);
        Assert.True(sim.Players[0].Position.Y < -100 + 16 + 1, $"shoved to {sim.Players[0].Position}");
        Assert.True(ticks < 120, $"backed off after {ticks} ticks");
        Assert.True(door.Pose.Origin.Y > 0);
    }

    [Fact]
    public void ACrusherDoorWaitsForYouInstead()
    {
        var world = new TestWorld().Floor().Box(new Vector3(100, -400, 0), new Vector3(300, -100, 200));
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "spawnflags" "5" "wait" "-1" }""", [B(150, -100, 0, 166, 28, 128)], world);
        Door door = Only<Door>(map);
        Stand(sim, 158, -60);
        Run(sim, 2);
        door.Use(map, -1);
        Run(sim, 120);
        Assert.Equal(DoorState.Opening, door.State);
        float stuckAt = door.Pose.Origin.Y;
        Run(sim, 60);
        Assert.Equal(stuckAt, door.Pose.Origin.Y);

        // Once out of the way, it carries on.
        sim.Teleport(0, new Vector3(400, 0, FeetOnFloor));
        RunUntil(sim, () => door.State == DoorState.Open);
    }

    // Lifts.

    /// <summary>A lift 128 square whose top is at 128 when up and 8 when down.</summary>
    private const string Lift = """{ "classname" "func_plat" "model" "*1" }""";

    private static readonly Box LiftModel = B(-64, -64, 0, 64, 64, 128);

    [Fact]
    public void ALiftStartsDownRisesWhenYouStepOnAndCarriesYouUp()
    {
        (Simulation sim, MapObjects map) = World(Lift, LiftModel);
        Plat lift = Only<Plat>(map);
        Assert.Equal(LiftState.Low, lift.State);
        Assert.Equal(new Vector3(0, 0, -120), lift.Pose.Origin);

        Stand(sim, 0, 0, 8);
        Run(sim, 1);
        Assert.Equal(lift.Model, sim.Players[0].GroundMover);
        Assert.Equal(LiftState.Rising, lift.State);

        RunUntil(sim, () => lift.State == LiftState.High);
        PlayerState s = sim.Players[0];
        Assert.True(s.OnGround);
        Assert.Equal(lift.Model, s.GroundMover);
        Assert.Equal(128 + FeetOnFloor, s.Position.Z, 0.01f);
    }

    [Fact]
    public void ALiftGoesBackDownASecondAfterYouStepOff()
    {
        (Simulation sim, MapObjects map) = World(Lift, LiftModel);
        Plat lift = Only<Plat>(map);
        Stand(sim, 0, 0, 8);
        RunUntil(sim, () => lift.State == LiftState.High);

        // Standing on it keeps it up.
        Run(sim, 300);
        Assert.Equal(LiftState.High, lift.State);

        sim.Teleport(0, new Vector3(300, 0, FeetOnFloor));
        int ticks = RunUntil(sim, () => lift.State == LiftState.Lowering);
        Assert.InRange(ticks, 55, 62);
        RunUntil(sim, () => lift.State == LiftState.Low);
    }

    [Fact]
    public void ALiftThatSaysAccel500GetsGoingAtOnceAndOneThatSaysNothingTakesLonger()
    {
        (Simulation quickSim, MapObjects quick) = World("""{ "classname" "func_plat" "model" "*1" "accel" "500" "decel" "500" "targetname" "l" }""", LiftModel);
        (Simulation slowSim, MapObjects slow) = World("""{ "classname" "func_plat" "model" "*1" "targetname" "l" }""", LiftModel);
        quick.FirstNamed("l")!.Use(quick, -1);
        slow.FirstNamed("l")!.Use(slow, -1);
        quickSim.Tick([]);
        slowSim.Tick([]);

        // 5,000 units a second squared gets to 200 in under three ticks; 500 takes 0.4 seconds.
        Assert.Equal(-5000f * Dt * Dt, Only<Plat>(quick).Pose.Origin.Z, 1e-3f);
        Assert.Equal(-500f * Dt * Dt, Only<Plat>(slow).Pose.Origin.Z, 1e-3f);
    }

    [Fact]
    public void ANamedLiftWaitsAtTheTopUntilUsed()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_plat" "model" "*1" "targetname" "l" }""", LiftModel);
        Plat lift = Only<Plat>(map);
        Assert.Equal(LiftState.Held, lift.State);
        Assert.Equal(lift.Built, lift.Pose);

        Stand(sim, 0, 0, 128);
        Run(sim, 120);
        Assert.Equal(LiftState.Held, lift.State);

        lift.Use(map, -1);
        RunUntil(sim, () => lift.State == LiftState.Low);
        Assert.Equal(8 + FeetOnFloor, sim.Players[0].Position.Z, 0.01f);
    }

    [Fact]
    public void ALiftStoppedOnTheWayUpGoesBackDown()
    {
        // A ceiling 42 above the lift's top: there's no room for a standing player when it's up.
        var world = new TestWorld().Floor().Box(new Vector3(-200, -200, 170), new Vector3(200, 200, 220));
        (Simulation sim, MapObjects map) = World(Lift, [LiftModel], world);
        Plat lift = Only<Plat>(map);
        Stand(sim, 0, 0, 8);
        RunUntil(sim, () => lift.State == LiftState.Rising);
        RunUntil(sim, () => lift.State == LiftState.Lowering);
        Assert.True(sim.Players[0].Position.Z + 32 < 170);
        RunUntil(sim, () => lift.State == LiftState.Low);
    }

    [Fact]
    public void ALiftComingDownOnSomeoneGoesBackUp()
    {
        // A named lift held high over a player, then sent down onto them.
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_plat" "model" "*1" "targetname" "l" "height" "190" }""", B(-64, -64, 200, 64, 64, 216));
        Plat lift = Only<Plat>(map);
        Stand(sim, 0, 0);
        Run(sim, 2);
        lift.Use(map, -1);
        RunUntil(sim, () => lift.State == LiftState.Rising);
        Assert.True(lift.Pose.Origin.Z > -190);
        Assert.Equal(FeetOnFloor, sim.Players[0].Position.Z, 0.01f);
    }

    // Riding, and keeping a mover's speed.

    [Fact]
    public void JumpingOffARisingLiftAddsItsSpeedAndOffAFallingOneTakesItAway()
    {
        (Simulation up, MapObjects upMap) = World("""{ "classname" "func_plat" "model" "*1" "accel" "500" "decel" "500" }""", LiftModel);
        Plat lift = Only<Plat>(upMap);
        Stand(up, 0, 0, 8);
        RunUntil(up, () => lift.State == LiftState.Rising && lift.VelocityAt(Vector3.Zero).Z >= 199f);
        up.Tick([Idle with { Jump = true }]);
        Assert.Equal(270f + 200f - (800f * Dt), up.Players[0].Velocity.Z, 1f);

        (Simulation down, MapObjects downMap) = World("""{ "classname" "func_plat" "model" "*1" "accel" "500" "decel" "500" "targetname" "l" }""", LiftModel);
        Plat held = Only<Plat>(downMap);
        Stand(down, 0, 0, 128);
        Run(down, 2);
        held.Use(downMap, -1);
        RunUntil(down, () => held.VelocityAt(Vector3.Zero).Z <= -199f);
        Assert.Equal(held.Model, down.Players[0].GroundMover);
        down.Tick([Idle with { Jump = true }]);
        Assert.Equal(270f - 200f - (800f * Dt), down.Players[0].Velocity.Z, 1f);
    }

    /// <summary>A train 128 square and 16 high, running +X along the floor from 0 to 2000 at 100 a second.</summary>
    private const string TrainLine = """
        { "classname" "func_train" "model" "*1" "target" "a" "speed" "100" }
        { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
        { "classname" "path_corner" "targetname" "b" "target" "a" "origin" "2000 0 0" }
        """;

    private static readonly Box TrainModel = B(-64, -64, 0, 64, 64, 16);

    [Fact]
    public void ATrainCarriesYouAndYouKeepItsSpeedWhenYouJumpOff()
    {
        (Simulation sim, MapObjects map) = World(TrainLine, TrainModel);
        Train train = Only<Train>(map);
        Assert.Equal(new Vector3(64, 64, 0), train.Pose.Origin);
        Stand(sim, 64, 64, 16);
        Run(sim, 61);
        PlayerState s = sim.Players[0];
        Assert.Equal(train.Model, s.GroundMover);
        Assert.Equal(64 + (61 * 100f / GameInfo.TickRate), s.Position.X, 0.01f);
        Assert.Equal(0f, s.Velocity.X, 0.01f);

        sim.Tick([Idle with { Jump = true }]);
        s = sim.Players[0];
        Assert.False(s.OnGround);
        Assert.Equal(100f, s.Velocity.X, 0.5f);
    }

    [Fact]
    public void JumpingInPlaceOnATrainLandsYouBackOnIt()
    {
        (Simulation sim, MapObjects map) = World(TrainLine, TrainModel);
        Train train = Only<Train>(map);
        Stand(sim, 64, 64, 16);
        Run(sim, 30);
        float offset = sim.Players[0].Position.X - train.Pose.Origin.X;

        sim.Tick([Idle with { Jump = true }]);
        RunUntil(sim, () => sim.Players[0].OnGround);
        Run(sim, 5);
        PlayerState s = sim.Players[0];
        Assert.Equal(train.Model, s.GroundMover);
        Assert.Equal(offset, s.Position.X - train.Pose.Origin.X, 1f);
        Assert.Equal(0f, s.Velocity.X, 1f);
    }

    [Fact]
    public void WalkingOffAMovingTrainKeepsItsSpeed()
    {
        (Simulation sim, MapObjects map) = World(TrainLine, TrainModel);
        Train train = Only<Train>(map);
        Stand(sim, 64, 64, 16);
        Run(sim, 30);

        // Walk off its side (+Y) and onto the floor: the train's 100 along X comes too, then the floor's friction takes it.
        RunUntil(sim, () => sim.Players[0].GroundMover != train.Model, cmd: new MoveCommand(90, 0, 1, 0));
        Assert.Equal(100f, sim.Players[0].Velocity.X, 5f);
    }

    [Fact]
    public void ATrainRunsItsCornersFiresTheirPathTargetsAndWaitsAtThem()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_train" "model" "*1" "target" "a" "speed" "200" }
            { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
            { "classname" "path_corner" "targetname" "b" "target" "c" "origin" "200 0 0" "wait" "1" "pathtarget" "bell" }
            { "classname" "path_corner" "targetname" "c" "target" "a" "origin" "200 200 0" "speed" "400" }
            { "classname" "func_explosive" "targetname" "bell" }
            """, TrainModel);
        Train train = Only<Train>(map);

        int toB = RunUntil(sim, () => train.At?.TargetName == "b");
        Assert.Equal(60, toB);
        Assert.Contains(map.Events, e => e.Kind == MapEventKind.Used);
        Assert.Equal(new Vector3(264, 64, 0), train.Pose.Origin);
        int waited = RunUntil(sim, () => train.Moving);
        Assert.InRange(waited, 59, 61);

        // c has a speed, which the train takes on the way there.
        int toC = RunUntil(sim, () => train.At?.TargetName == "c");
        Assert.Equal(29, toC);
        Assert.Equal(400f, train.Speed);
    }

    [Fact]
    public void ANamedTrainWaitsToBeUsedAndACornerThatWaitsForeverStopsIt()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_train" "model" "*1" "target" "a" "speed" "200" "targetname" "t" }
            { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
            { "classname" "path_corner" "targetname" "b" "target" "a" "origin" "200 0 0" "wait" "-1" }
            """, TrainModel);
        Train train = Only<Train>(map);
        Run(sim, 60);
        Assert.False(train.Running);
        Assert.Equal(new Vector3(64, 64, 0), train.Pose.Origin);

        train.Use(map, -1);
        RunUntil(sim, () => train.At?.TargetName == "b");
        Run(sim, 120);
        Assert.False(train.Running);

        train.Use(map, -1);
        RunUntil(sim, () => train.At?.TargetName == "a");
    }

    [Fact]
    public void AToggleTrainStopsWhereItIsWhenUsedAndCarriesOnWhenUsedAgain()
    {
        (Simulation sim, MapObjects map) = World(TrainLine.Replace("\"speed\" \"100\"", "\"speed\" \"100\" \"spawnflags\" \"3\" \"targetname\" \"t\""), TrainModel);
        Train train = Only<Train>(map);
        Run(sim, 30);
        train.Use(map, -1);
        float stopped = train.Pose.Origin.X;
        Run(sim, 60);
        Assert.Equal(stopped, train.Pose.Origin.X);
        train.Use(map, -1);
        Run(sim, 30);
        Assert.Equal(stopped + 50f, train.Pose.Origin.X, 0.5f);
    }

    [Fact]
    public void ATeleportingCornerIsJumpedTo()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_train" "model" "*1" "target" "a" "speed" "100" }
            { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "0 0 0" }
            { "classname" "path_corner" "targetname" "b" "target" "c" "origin" "1000 0 0" "spawnflags" "1" }
            { "classname" "path_corner" "targetname" "c" "target" "a" "origin" "1100 0 0" }
            """, TrainModel);
        Train train = Only<Train>(map);
        Assert.Equal(new Vector3(1064, 64, 0), train.Pose.Origin);
        RunUntil(sim, () => train.At?.TargetName == "c");
    }

    [Fact]
    public void ATrainShovesSomeoneInItsWayAndWaitsForThemWhenTheyCantGo()
    {
        // A tall train running +X at a player, with a wall behind them at x = 400.
        var world = new TestWorld().Floor().Box(new Vector3(400, -400, 0), new Vector3(500, 400, 200));
        (Simulation sim, MapObjects map) = World(TrainLine.Replace("\"2000 0 0\"", "\"1000 0 0\""), [B(-64, -64, 0, 64, 64, 128)], world);
        Train train = Only<Train>(map);
        Stand(sim, 250, 64);
        int ticks = RunUntil(sim, () => train.Pose.Origin.X >= 250 - 16 - 64 - 1);
        Assert.True(sim.Players[0].Position.X > 250, "the player was shoved along");

        Run(sim, 200);
        float held = train.Pose.Origin.X;
        Assert.True(sim.Players[0].Position.X >= 400 - 16 - 1);
        Run(sim, 30);
        Assert.Equal(held, train.Pose.Origin.X);

        sim.Teleport(0, new Vector3(-500, 500, FeetOnFloor));
        Run(sim, 10);
        Assert.True(train.Pose.Origin.X > held);
        Assert.True(ticks > 0);
    }

    // Spinning things.

    [Fact]
    public void ASpinnerTurnsAtItsSpeedAndStopsAndStartsWhenUsed()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_rotating" "model" "*1" "origin" "0 0 0" "speed" "90" "spawnflags" "1" "targetname" "s" }""", B(-64, -64, 0, 64, 64, 8));
        Spinner spinner = Only<Spinner>(map);
        Run(sim, 60);
        Assert.Equal(90f, spinner.Pose.Angles.Y, 0.01f);
        spinner.Use(map, -1);
        Run(sim, 60);
        Assert.Equal(90f, spinner.Pose.Angles.Y, 0.01f);
    }

    [Fact]
    public void StandingOnASpinnerCarriesYouRound()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_rotating" "model" "*1" "origin" "0 0 0" "speed" "90" "spawnflags" "1" }""", B(-128, -128, 0, 128, 128, 8));
        Stand(sim, 64, 0, 8);
        Run(sim, 60);
        PlayerState s = sim.Players[0];
        Assert.Equal(Only<Spinner>(map).Model, s.GroundMover);
        Assert.Equal(0f, s.Position.X, 1f);
        Assert.Equal(64f, s.Position.Y, 1f);
        Assert.Equal(0, s.Teleports);
    }

    // Buttons and walls.

    [Fact]
    public void TouchingAButtonPressesItFiresItsTargetsThenItComesBack()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_button" "model" "*1" "angle" "0" "target" "lamp" "wait" "1" }
            { "classname" "func_explosive" "targetname" "lamp" }
            """, B(200, -16, 32, 208, 16, 64));
        Button button = Only<Button>(map);
        Stand(sim, 200 - 16 - 0.5f, 0);
        sim.Tick([Idle]);
        Assert.True(button.Moving);
        Assert.Contains(Heard(map), s => s.Sound == "switches/butn2.wav");

        // 8 deep less a 4 lip, at 40 a second.
        int pressed = RunUntil(sim, () => button.Pressed);
        Assert.InRange(pressed, 5, 7);
        Assert.Contains(map.Events, e => e.Kind == MapEventKind.Used && e.Player == 0);
        Assert.Equal(new Vector3(4, 0, 0), button.Pose.Origin);

        sim.Teleport(0, new Vector3(-300, 0, FeetOnFloor));
        RunUntil(sim, () => !button.Pressed && !button.Moving);
        Assert.Equal(button.Built, button.Pose);
    }

    [Fact]
    public void ANamedButtonOrOneMeantToBeShotIgnoresTouches()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_button" "model" "*1" "angle" "0" "targetname" "b" }
            { "classname" "func_button" "model" "*2" "angle" "0" "health" "5" }
            """, B(200, -16, 32, 208, 16, 64), B(200, 100, 32, 208, 132, 64));
        Stand(sim, 200 - 16 - 0.5f, 0);
        sim.Tick([Idle]);
        sim.Teleport(0, new Vector3(200 - 16 - 0.5f, 116, FeetOnFloor));
        sim.Tick([Idle]);
        Assert.All(map.Brushes.OfType<Button>(), b => Assert.False(b.Moving));

        map.FirstNamed("b")!.Use(map, -1);
        Assert.True(map.Brushes.OfType<Button>().First().Moving);
    }

    [Fact]
    public void AWallStandsAndOneThatComesAndGoesDoesWhenUsed()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_wall" "model" "*1" }
            { "classname" "func_wall" "model" "*2" "targetname" "w" "spawnflags" "1" }
            { "classname" "func_wall" "model" "*3" "targetname" "t" "spawnflags" "6" }
            """, B(100, -64, 0, 116, 64, 128), B(300, -64, 0, 316, 64, 128), B(500, -64, 0, 516, 64, 128));
        Wall[] walls = map.Brushes.OfType<Wall>().ToArray();
        Assert.Equal(new[] { true, false, true }, walls.Select(w => w.Present));
        Assert.True(map.Collision!.Trace(new Vector3(0, 0, 40), new Vector3(1000, 0, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).End.X < 101);
        Assert.True(map.Collision.Trace(new Vector3(200, 0, 40), new Vector3(400, 0, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).Clear);

        // Without flag 2 it appears once and stays; with it (implied by 4) it comes and goes.
        walls[1].Use(map, -1);
        walls[1].Use(map, -1);
        walls[2].Use(map, -1);
        Assert.True(walls[1].Present);
        Assert.False(walls[2].Present);
        walls[2].Use(map, -1);
        Assert.True(walls[2].Present);
        Assert.Equal(1, map.Collision.Trace(new Vector3(0, 0, 40), new Vector3(1000, 0, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).Model);
        Run(sim, 1);
    }

    [Fact]
    public void AKilltargetTakesABrushObjectAway()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_wall" "model" "*1" "targetname" "w" }
            { "classname" "trigger_relay" "targetname" "go" "killtarget" "w" }
            """, B(100, -64, 0, 116, 64, 128));
        map.FirstNamed("go")!.Use(map, -1);
        Assert.False(Only<Wall>(map).Present);
        Assert.True(map.Collision!.Trace(new Vector3(0, 0, 40), new Vector3(1000, 0, 40), Vector3.Zero, Vector3.Zero, Contents.PlayerSolid).Clear);
        Run(sim, 1);
    }

    // Area portals.

    private static readonly MapAreas TwoAreas = new(
        [new BspArea(0, 0), new BspArea(1, 1), new BspArea(1, 2)],
        [new BspAreaPortal(0, 0), new BspAreaPortal(1, 2), new BspAreaPortal(1, 1)]);

    [Fact]
    public void ADoorOpensItsPortalAsItOpensAndClosesItOnceShut()
    {
        (Simulation sim, MapObjects map) = World(
            """
            { "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "target" "gap" "wait" "1" }
            { "classname" "func_areaportal" "targetname" "gap" "style" "1" }
            """,
            [B(200, -64, 0, 216, 64, 128)],
            areas: TwoAreas);
        Door door = Only<Door>(map);
        Assert.False(map.Links.Joined(1, 2));

        door.Use(map, -1);
        Assert.True(map.Links.Joined(1, 2));
        RunUntil(sim, () => door.State == DoorState.Closing);
        Assert.True(map.Links.Joined(1, 2));
        RunUntil(sim, () => door.State == DoorState.Shut);
        Assert.False(map.Links.Joined(1, 2));
    }

    [Fact]
    public void ADoorThatStartsOpenLeavesItsPortalOpenUntilItShuts()
    {
        (Simulation sim, MapObjects map) = World(
            """
            { "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" "target" "gap" "spawnflags" "1" "wait" "-1" }
            { "classname" "func_areaportal" "targetname" "gap" "style" "1" }
            """,
            [B(200, -64, 0, 216, 64, 128)],
            areas: TwoAreas);
        Assert.True(map.Links.Joined(1, 2));
        Only<Door>(map).Use(map, -1);
        RunUntil(sim, () => Only<Door>(map).State == DoorState.Open);
        Assert.False(map.Links.Joined(1, 2));
    }

    [Fact]
    public void AMoverTakenOutStopsItsMovingSound()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" }
            { "classname" "trigger_relay" "targetname" "go" "killtarget" "d" }
            """, B(200, -64, 0, 216, 64, 128));
        Only<Door>(map).Use(map, -1);
        Run(sim, 5);
        map.FirstNamed("go")!.Use(map, -1);
        Assert.False(Assert.Single(map.Sounds.Loops).On);
        Assert.False(Only<Door>(map).Present);
    }

    [Fact]
    public void APortalNoDoorNamesOpensAndClosesWhenUsed()
    {
        (Simulation _, MapObjects map) = World("""{ "classname" "func_areaportal" "targetname" "gap" "style" "1" }""", [], areas: TwoAreas);
        map.FirstNamed("gap")!.Use(map, -1);
        Assert.True(map.Links.Joined(1, 2));
        map.FirstNamed("gap")!.Use(map, -1);
        Assert.False(map.Links.Joined(1, 2));
    }

    // Sounds.

    [Fact]
    public void ADoorPlaysItsStartMovingAndStopSoundsFromItsMiddle()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "func_door" "model" "*1" "angle" "90" "targetname" "d" }
            { "classname" "func_door" "model" "*2" "angle" "90" "targetname" "quiet" "sounds" "1" }
            """, B(200, -64, 0, 216, 64, 128), B(400, -64, 0, 416, 64, 128));
        Door door = map.Brushes.OfType<Door>().First();
        door.Use(map, -1);
        SoundEvent start = Assert.Single(Heard(map));
        Assert.Equal("doors/dr1_strt.wav", start.Sound);
        Assert.Equal(new Vector3(208, 0, 64), start.Origin);
        Assert.Equal(SoundFalloff.Static, start.Attenuation);
        Assert.Equal(door.Entity + 1, start.Emitter);
        Assert.True(start.ThroughWalls);
        LoopingSound moving = Assert.Single(map.Sounds.Loops, l => l.Sound == "doors/dr1_mid.wav");
        Assert.True(moving.On);

        sim.Tick([]);
        Assert.Equal(200f / GameInfo.TickRate, Assert.Single(map.Sounds.Loops, l => l.Sound == "doors/dr1_mid.wav").Origin.Y, 1e-3f);
        RunUntil(sim, () => door.State == DoorState.Open);
        Assert.Equal("doors/dr1_end.wav", Assert.Single(Heard(map)).Sound);
        Assert.False(Assert.Single(map.Sounds.Loops, l => l.Sound == "doors/dr1_mid.wav").On);

        map.FirstNamed("quiet")!.Use(map, -1);
        RunUntil(sim, () => map.Brushes.OfType<Door>().Last().State == DoorState.Open);
        Assert.Empty(Heard(map));
    }

    [Fact]
    public void LiftsTrainsAndPoolsMakeTheirOwnSounds()
    {
        (Simulation sim, MapObjects map) = World(
            """
            { "classname" "func_plat" "model" "*1" "targetname" "l" }
            { "classname" "func_train" "model" "*2" "target" "a" "noise" "world/train2" }
            { "classname" "path_corner" "targetname" "a" "target" "b" "origin" "1000 0 0" }
            { "classname" "path_corner" "targetname" "b" "target" "a" "origin" "1500 0 0" }
            { "classname" "func_water" "model" "*3" "targetname" "p" "sounds" "2" "angle" "-2" }
            """,
            [LiftModel, TrainModel, B(-2000, -64, 0, -1900, 64, 64)],
            contents: [Contents.Solid, Contents.Solid, Contents.Lava]);
        Assert.Contains(map.Sounds.Loops, l => l.Sound == "world/train2.wav" && l.On);
        map.FirstNamed("l")!.Use(map, -1);
        map.FirstNamed("p")!.Use(map, -1);
        List<string> started = Heard(map).Select(s => s.Sound).ToList();
        Assert.Contains("plats/pt1_strt.wav", started);
        Assert.Contains("world/mov_watr.wav", started);
        Assert.Contains(map.Sounds.Loops, l => l.Sound == "plats/pt1_mid.wav" && l.On);
        Assert.Contains("world/train2.wav", map.SoundFiles);
        Assert.Contains("world/stp_watr.wav", map.SoundFiles);
        Run(sim, 1);
    }

    [Fact]
    public void TeleportingPlaysItsSoundAtBothEndsAndPadsHum()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "misc_teleporter" "origin" "0 0 24" "target" "out" }
            { "classname" "misc_teleporter_dest" "origin" "1000 0 24" "targetname" "out" }
            """);
        Assert.Contains(map.Sounds.Loops, l => l.Sound == MapObjects.PadHum && l.On && l.Origin == new Vector3(0, 0, 24));
        Stand(sim, 0, 0);
        sim.Tick([Idle]);
        List<SoundEvent> heard = Heard(map);
        Assert.Equal(2, heard.Count(s => s.Sound == MapObjects.TeleportSound));
        Assert.Contains(heard, s => s.Origin.X < 100);
        Assert.Contains(heard, s => s.Origin.X > 900);
    }

    [Fact]
    public void APushZoneBlowsAWindThatFollowsThePlayer()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "trigger_push" "model" "*1" "angle" "-1" }""", B(-64, -64, 0, 64, 64, 64));
        Stand(sim, 0, 0);
        sim.Tick([Idle]);
        SoundEvent wind = Assert.Single(Heard(map), s => s.Sound == MapObjects.WindSound);
        Assert.Equal(0, wind.Player);
    }

    [Fact]
    public void AMessageComesWithTheTalkSoundOrTheTriggersOwn()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "trigger_once" "model" "*1" "message" "A secret!" "sounds" "1" }
            { "classname" "trigger_once" "model" "*2" "message" "Hello" }
            { "classname" "trigger_once" "model" "*3" "sounds" "3" "target" "nothing" }
            """, B(-64, -64, 0, 64, 64, 64), B(436, -64, 0, 564, 64, 64), B(936, -64, 0, 1064, 64, 64));
        Stand(sim, 0, 0);
        sim.Tick([Idle]);
        Assert.Equal("misc/secret.wav", Assert.Single(Heard(map)).Sound);
        sim.Teleport(0, new Vector3(500, 0, FeetOnFloor));
        sim.Tick([Idle]);
        Assert.Equal(MapObjects.MessageSound, Assert.Single(Heard(map)).Sound);

        // A trigger's sound only comes with its message, as in the original.
        sim.Teleport(0, new Vector3(1000, 0, FeetOnFloor));
        sim.Tick([Idle]);
        Assert.Empty(Heard(map));
    }

    [Fact]
    public void ATriggeredSpeakerPlaysOnceOrSwitchesItsLoop()
    {
        (Simulation sim, MapObjects map) = World("""
            { "classname" "target_speaker" "noise" "world/klaxon2" "targetname" "alarm" "origin" "10 20 30" }
            { "classname" "target_speaker" "noise" "world/amb4" "targetname" "hum" "spawnflags" "2" "origin" "0 0 0" }
            { "classname" "trigger_relay" "targetname" "go" "target" "alarm" }
            { "classname" "trigger_relay" "targetname" "go" "target" "hum" }
            """);
        Assert.False(Assert.Single(map.Sounds.Loops, l => l.Sound == "world/amb4.wav").On);
        foreach (MapObject relay in map.Named("go"))
        {
            relay.Use(map, -1);
        }

        SoundEvent alarm = Assert.Single(Heard(map));
        Assert.Equal("world/klaxon2.wav", alarm.Sound);
        Assert.Equal(new Vector3(10, 20, 30), alarm.Origin);
        Assert.True(Assert.Single(map.Sounds.Loops, l => l.Sound == "world/amb4.wav").On);
        Assert.Equal(2, map.Speakers.Count);
        Run(sim, 1);
    }

    [Fact]
    public void UnknownKeysOnBrushObjectsAreListedNotFatal()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_plat" "model" "*1" "wobble" "3" "_minlight" "0.2" "sounds" "1" }""", LiftModel);
        Assert.Contains("func_plat has key \"wobble\", which nothing reads, so it's left out", map.Problems);
        Assert.DoesNotContain(map.Problems, p => p.Contains("_minlight", StringComparison.Ordinal) || p.Contains("\"sounds\"", StringComparison.Ordinal));
        Run(sim, 10);
    }

    [Fact]
    public void ABrushEntityWithoutAModelIsListedAndDoesNothing()
    {
        (Simulation sim, MapObjects map) = World("""{ "classname" "func_train" "target" "a" }""");
        Assert.Empty(map.Brushes);
        Assert.Contains(map.Problems, p => p.Contains("no usable model", StringComparison.Ordinal));
        Run(sim, 1);
    }

    /// <summary>Compares vectors to within a tolerance on each axis.</summary>
    private sealed class Vector3Within(float tolerance) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) =>
            MathF.Abs(a.X - b.X) <= tolerance && MathF.Abs(a.Y - b.Y) <= tolerance && MathF.Abs(a.Z - b.Z) <= tolerance;

        public int GetHashCode(Vector3 v) => 0;
    }
}
