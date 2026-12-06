using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>What the player asked for on one tick.</summary>
/// <param name="Yaw">Degrees. 0 faces +X and 90 faces +Y.</param>
/// <param name="Pitch">Degrees. Positive looks down.</param>
/// <param name="Forward">-1 to 1.</param>
/// <param name="Side">-1 to 1, with positive to the right.</param>
/// <param name="Pick">A number key pressed this tick, to change to the gun in that slot: 1 to 10, with 10 on the 0 key, or 0 for none.</param>
/// <param name="Cycle">The mouse wheel this tick: 1 for the next gun up, -1 for the next down, 0 for neither.</param>
public readonly record struct MoveCommand(
    float Yaw,
    float Pitch,
    float Forward,
    float Side,
    bool Jump = false,
    bool Crouch = false,
    bool Attack = false,
    int Pick = 0,
    int Cycle = 0)
{
    public Vector3 FlatForward
    {
        get
        {
            float yaw = float.DegreesToRadians(Yaw);
            return new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0);
        }
    }

    public Vector3 FlatRight
    {
        get
        {
            float yaw = float.DegreesToRadians(Yaw);
            return new Vector3(MathF.Sin(yaw), -MathF.Cos(yaw), 0);
        }
    }

    public Vector3 Look
    {
        get
        {
            float pitch = float.DegreesToRadians(Pitch);
            return (FlatForward * MathF.Cos(pitch)) - (Vector3.UnitZ * MathF.Sin(pitch));
        }
    }
}

/// <summary>Everything about a player that carries from one tick to the next.</summary>
public struct PlayerState
{
    public Vector3 Position;
    public Vector3 Velocity;
    public bool OnGround;
    public bool Crouched;
    public bool OnLadder;
    public Vector3 GroundNormal;
    public SurfaceFlags GroundSurface;

    /// <summary>
    /// The brush model underfoot, such as a lift or a train, or 0 for the world or the air. While
    /// it's set, the player's own <see cref="Velocity"/> is relative to it.
    /// </summary>
    public int GroundMover;

    /// <summary>How far moving things carried or shoved the player on the last tick, so the camera can tell that from a step.</summary>
    public Vector3 Carried;

    /// <summary>Half the body's width right now. Narrower than usual while squeezing.</summary>
    public float HalfWidth;

    /// <summary>Ticks left in a hop's touch of the ground.</summary>
    public int TouchTicks;

    /// <summary>0 is dry, 1 feet, 2 waist, 3 fully under.</summary>
    public int WaterLevel;

    public Contents WaterType;

    /// <summary>Ticks left of a climb out of water, during which steering is off.</summary>
    public int WaterJumpTicks;

    /// <summary>
    /// Counts trips through teleporters. Whoever shows this player watches it change, to jump the
    /// view instead of sliding it there, and to turn it to <see cref="TeleportYaw"/>.
    /// </summary>
    public int Teleports;

    /// <summary>Which way the last teleporter's exit faced, in degrees.</summary>
    public float TeleportYaw;

    /// <summary>Health left. At 0 or below the player is dead.</summary>
    public int Health;

    /// <summary>Armour left. It soaks part of each hit until it's used up (5c).</summary>
    public int Armour;

    /// <summary>Ticks since health over 100 last drained a point.</summary>
    public int DrainTicks;

    /// <summary>Ticks since dying, while dead.</summary>
    public int DeadTicks;

    /// <summary>Ticks until a pain sound can play again.</summary>
    public int PainTicks;

    /// <summary>Which way the player last looked, in degrees, as their last command had it.</summary>
    public float Yaw;

    public float Pitch;

    /// <summary>
    /// Counts arrivals at spawn spots. Whoever shows this player watches it change, to jump the
    /// view instead of sliding it there, and to turn it to <see cref="SpawnYaw"/>.
    /// </summary>
    public int Spawns;

    /// <summary>Which way the last spawn spot faced, in degrees.</summary>
    public float SpawnYaw;

    /// <summary>Attack and jump as the last command had them, so a press can be told from a hold.</summary>
    public bool LastAttack;

    public bool LastJump;

    /// <summary>The gun in hand, as its place in the arsenal, or -1 for none.</summary>
    public int Gun;

    /// <summary>A gun asked for, waiting for the last shot to recover before it comes up, or -1.</summary>
    public int NextGun;

    /// <summary>
    /// Ticks until the gun in hand can fire again. Fractions carry from shot to shot, so any rate
    /// averages out exactly; it never goes below 0, so a rested gun banks nothing.
    /// </summary>
    public float GunReady;

    /// <summary>Ticks left of bringing up a gun just changed to, during which it can't fire.</summary>
    public int RaiseTicks;

    /// <summary>How far a spinning gun in hand has spun up, from 0 at rest to 1 at full speed.</summary>
    public float Spin;

    /// <summary>Whether a spinning gun in hand was spinning up last tick, so its sounds play as it starts and stops.</summary>
    public bool Spinning;

    /// <summary>Guns carried, one bit for each place in the arsenal.</summary>
    public int GunsHeld;

    /// <summary>Ammo carried, one count for each kind in the arsenal.</summary>
    public AmmoCounts Ammo;

    /// <summary>Set when the attack button may still be held from before, such as the click that brought you back. It must be let go before the gun fires.</summary>
    public bool HoldFire;

    public static PlayerState At(Vector3 position) => new()
    {
        Position = position,
        HalfWidth = PlayerHull.FullHalfWidth,
        Health = Vitals.StartHealth,
        Gun = -1,
        NextGun = -1,
    };

    public readonly bool Holds(int gun) => gun >= 0 && (GunsHeld & (1 << gun)) != 0;

    /// <summary>Changing guns: one asked for and waiting, or one still coming up.</summary>
    public readonly bool Switching => NextGun >= 0 || RaiseTicks > 0;

    public readonly bool Dead => Health <= 0;

    public readonly Vector3 Mins => new(-HalfWidth, -HalfWidth, PlayerHull.Bottom);

    public readonly Vector3 Maxs => new(HalfWidth, HalfWidth, Crouched ? PlayerHull.CrouchedTop : PlayerHull.StandingTop);

    public readonly float EyeHeight => Crouched ? PlayerHull.CrouchedEye : PlayerHull.StandingEye;

    public readonly float FlatSpeed => new Vector2(Velocity.X, Velocity.Y).Length();
}

/// <summary>Body size in map units, relative to the player's position.</summary>
public static class PlayerHull
{
    public const float FullHalfWidth = 16f;
    public const float Bottom = -24f;
    public const float StandingTop = 32f;
    public const float CrouchedTop = 4f;
    public const float StandingEye = 22f;
    public const float CrouchedEye = -2f;

    /// <summary>A map's spawn point marks the floor area, so bodies start this far above it.</summary>
    public const float SpawnLift = 9f;
}
