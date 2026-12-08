using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Tests;

/// <summary>
/// What guns sound like to the simulation: a sound a shot from the shooter, the chaingun's whir up
/// and down, one strike sound a shot where it met a wall, and the click of a gun out of ammo, which a
/// number key gives too, leaving the gun in hand where it is.
/// </summary>
public class GunSoundTests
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

    private static List<SoundEvent> Heard(Simulation sim)
    {
        var heard = new List<SoundEvent>();
        sim.Sounds.TakeWaiting(heard);
        return heard;
    }

    /// <summary>Player 0 holding the named gun, up and ready, with nothing waiting to be heard.</summary>
    private static (Simulation Sim, Gun Gun) Holding(string id, TestWorld? world = null, Arsenal? arsenal = null)
    {
        var sim = new Simulation(world ?? new TestWorld().Floor(), new MoveSettings(), arsenal: arsenal, pickups: TestRules.EveryGun());
        Gun gun = sim.Arsenal.Find(id)!;
        sim.AddPlayer(Floor(0));
        Run(sim, Simulation.RaiseTicks + 2, Still with { Pick = gun.Slot });
        Assert.Equal(gun.Index, sim.Players[0].Gun);
        Heard(sim);
        return (sim, gun);
    }

    [Fact]
    public void EveryReadyGunHasASoundAndTheTrailAskedFor()
    {
        Arsenal arsenal = Arsenal.Load();
        Assert.All(arsenal.Guns.Where(g => g.Ready), g => Assert.NotEmpty(g.Sounds));

        // Bullets draw streaks, the slug a beam, and pellets nothing in the air (Matthew, 2026-12-07).
        Assert.Equal(ShotTrail.None, arsenal.Find("shotgun")!.Trail);
        Assert.Equal(ShotTrail.None, arsenal.Find("doubleshotgun")!.Trail);
        Assert.Equal(ShotTrail.Tracer, arsenal.Find("machinegun")!.Trail);
        Assert.Equal(ShotTrail.Tracer, arsenal.Find("chaingun")!.Trail);
        Assert.Equal(ShotTrail.Beam, arsenal.Find("sluggun")!.Trail);
        Assert.Contains(Arsenal.EmptySound, arsenal.SoundFiles);
    }

    [Fact]
    public void EveryGunSoundIsInTheContentFolder()
    {
        string? maps = WholeCollectionTests.FindMaps();
        if (maps is null)
        {
            return;
        }

        string folder = Path.Combine(Path.GetDirectoryName(maps)!, "sound");
        Assert.All(Arsenal.Load().SoundFiles, f => Assert.True(File.Exists(Path.Combine(folder, f)), $"sound/{f} is missing"));
    }

    [Fact]
    public void EachShotPlaysItsGunsSoundFromTheShooter()
    {
        (Simulation sim, Gun gun) = Holding("shotgun");

        sim.Tick([Fire()]);

        SoundEvent shot = Assert.Single(Heard(sim), e => e.Sound == "weapons/shotgf1b.wav");
        Assert.Equal(0, shot.Player);
        Assert.Equal(Vitals.Emitter(0, SoundChannel.Gun), shot.Emitter);
    }

    [Fact]
    public void TheMachineGunPicksAmongItsSounds()
    {
        (Simulation sim, Gun gun) = Holding("machinegun");
        var shots = new List<string>();
        for (int i = 0; i < GameInfo.TickRate * 2; i++)
        {
            sim.Tick([Fire()]);
            shots.AddRange(Heard(sim).Where(e => e.Emitter == Vitals.Emitter(0, SoundChannel.Gun)).Select(e => e.Sound));
        }

        Assert.Equal(20, shots.Count);
        Assert.All(shots, s => Assert.Contains(s, gun.Sounds));
        Assert.True(shots.Distinct().Count() >= 3, string.Join(", ", shots));
    }

    [Fact]
    public void TheChaingunWhirsUpWhenTheTriggerIsPulledAndDownWhenLetGo()
    {
        (Simulation sim, Gun gun) = Holding("chaingun");
        var heard = new List<SoundEvent>();
        for (int i = 0; i < 30; i++)
        {
            sim.Tick([Fire()]);
            heard.AddRange(Heard(sim));
        }

        SoundEvent up = Assert.Single(heard, e => e.Emitter == Vitals.Emitter(0, SoundChannel.GunSpin));
        Assert.Equal(gun.SpinUpSound, up.Sound);

        sim.Tick([Still]);
        sim.Tick([Still]);
        heard = Heard(sim);
        SoundEvent down = Assert.Single(heard, e => e.Emitter == Vitals.Emitter(0, SoundChannel.GunSpin));
        Assert.Equal(gun.SpinDownSound, down.Sound);
    }

    [Fact]
    public void ChangingGunMidSpinWindsTheChaingunDown()
    {
        (Simulation sim, Gun gun) = Holding("chaingun");
        Run(sim, 30, Fire());
        Heard(sim);

        Run(sim, 10, Fire() with { Pick = 2 });

        Assert.Equal("shotgun", sim.Arsenal.Guns[sim.Players[0].Gun].Id);
        Assert.Contains(Heard(sim), e => e.Sound == gun.SpinDownSound);
        Assert.False(sim.Players[0].Spinning);
    }

    [Fact]
    public void AShotIntoAWallMakesOneStrikeSoundWhereItStruck()
    {
        var world = new TestWorld().Floor().Box(new Vector3(500, -4000, 0), new Vector3(600, 4000, 4000));
        (Simulation sim, Gun gun) = Holding("shotgun", world);

        sim.Tick([Fire()]);

        SoundEvent strike = Assert.Single(Heard(sim), e => gun.WallSounds.Contains(e.Sound));
        Assert.Equal(500f, strike.Origin.X, 0.5f);
        Assert.Equal(-1, strike.Player);
        Assert.Equal(Simulation.WallSoundVolume, strike.Volume);
    }

    [Fact]
    public void ShotsIntoTheSkyOrAtNothingMakeNoStrikeSound()
    {
        ClipPlane[] sky =
        [
            new(Vector3.UnitX, 600, SurfaceFlags.Sky),
            new(-Vector3.UnitX, -500, SurfaceFlags.Sky),
            new(Vector3.UnitY, 4000, SurfaceFlags.Sky),
            new(-Vector3.UnitY, 4000, SurfaceFlags.Sky),
            new(Vector3.UnitZ, 4000, SurfaceFlags.Sky),
            new(-Vector3.UnitZ, 0, SurfaceFlags.Sky),
        ];
        (Simulation intoSky, Gun gun) = Holding("machinegun", new TestWorld().Floor().Add(sky));
        intoSky.Tick([Fire()]);
        Assert.True(intoSky.Shots.All(l => l.HitWall && (l.Surface & SurfaceFlags.Sky) != 0));
        Assert.DoesNotContain(Heard(intoSky), e => gun.WallSounds.Contains(e.Sound));

        // Up into open air: a level bullet that strays down meets the floor far off.
        (Simulation atNothing, _) = Holding("machinegun");
        atNothing.Tick([Fire(pitch: -30)]);
        Assert.False(Assert.Single(atNothing.Shots).HitWall);
        Assert.DoesNotContain(Heard(atNothing), e => gun.WallSounds.Contains(e.Sound));
    }

    [Fact]
    public void ANumberKeyForAGunOutOfAmmoClicksAndLeavesTheGunInHand()
    {
        Arsenal arsenal = Arsenal.Parse("""
            {
              "ammo": [
                { "id": "shells", "name": "shells", "spot": "ammo_shells", "max": 100, "start": 50, "pickup": 10 },
                { "id": "bullets", "name": "bullets", "spot": "ammo_bullets", "max": 200, "start": 0, "pickup": 50 }
              ],
              "guns": [
                { "id": "shotgun", "name": "Shotgun", "slot": 2, "ammo": "shells", "behaviour": "instant", "ready": true, "damage": 4 },
                { "id": "machinegun", "name": "Machine gun", "slot": 4, "ammo": "bullets", "behaviour": "instant", "ready": true, "damage": 8 }
              ]
            }
            """);
        (Simulation sim, _) = Holding("shotgun", arsenal: arsenal);

        sim.Tick([Still with { Pick = 4 }]);

        GameEvent click = Assert.Single(sim.Events, e => e.Kind == GameEventKind.Empty);
        Assert.Equal(arsenal.Find("machinegun")!.Index, click.Gun);
        Assert.Contains(Heard(sim), e => e.Sound == Arsenal.EmptySound);
        Assert.Equal("shotgun", arsenal.Guns[sim.Players[0].Gun].Id);
        Assert.Equal(-1, sim.Players[0].NextGun);

        // The wheel passes over it without a word.
        sim.Tick([Still with { Cycle = 1 }]);
        Assert.DoesNotContain(sim.Events, e => e.Kind == GameEventKind.Empty);
        Assert.Equal("shotgun", arsenal.Guns[sim.Players[0].Gun].Id);
    }

    [Fact]
    public void RunningDryClicks()
    {
        Arsenal arsenal = Arsenal.Parse("""
            {
              "ammo": [ { "id": "shells", "name": "shells", "spot": "ammo_shells", "max": 100, "start": 1, "pickup": 10 } ],
              "guns": [ { "id": "shotgun", "name": "Shotgun", "slot": 2, "ammo": "shells", "behaviour": "instant", "ready": true, "damage": 4 } ]
            }
            """);
        (Simulation sim, _) = Holding("shotgun", arsenal: arsenal);
        Run(sim, GameInfo.TickRate + 5, Fire());
        Assert.Contains(Heard(sim), e => e.Sound == Arsenal.EmptySound && e.Player == 0);
    }

    [Fact]
    public void NoTwoPlayersOrChannelsShareAnEmitter()
    {
        var seen = new HashSet<int>();
        for (int player = 0; player < 16; player++)
        {
            foreach (SoundChannel channel in Enum.GetValues<SoundChannel>())
            {
                int emitter = Vitals.Emitter(player, channel);
                Assert.True(emitter < 0);
                Assert.True(seen.Add(emitter), $"player {player} {channel} shares {emitter}");
            }
        }
    }
}
