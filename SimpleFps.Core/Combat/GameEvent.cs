using System.Numerics;

namespace SimpleFps.Core.Combat;

public enum GameEventKind
{
    /// <summary>
    /// A player took <see cref="GameEvent.Amount"/> damage, health and the armour that soaked part of
    /// it together. <see cref="GameEvent.Other"/> did it, or -1.
    /// </summary>
    Hurt,

    /// <summary>A player died. <see cref="GameEvent.Other"/> killed them, or -1.</summary>
    Died,

    /// <summary>A player came back, or arrived for the first time.</summary>
    Spawned,

    /// <summary>A player fired <see cref="GameEvent.Gun"/>, from their eye at <see cref="GameEvent.Point"/>.</summary>
    Fired,

    /// <summary>A player pulled the trigger of <see cref="GameEvent.Gun"/> with no ammo for it: a click.</summary>
    Empty,
}

/// <summary>Something that happened to a player on one tick, for the game to show or play.</summary>
/// <param name="Player">Who it happened to.</param>
/// <param name="Other">The other player involved, such as the attacker, or -1.</param>
/// <param name="Point">Where, if it happened somewhere in particular, such as where a hurt struck.</param>
/// <param name="Gun">The gun involved, as its place in the arsenal, or -1.</param>
public readonly record struct GameEvent(
    GameEventKind Kind,
    int Player,
    int Other = -1,
    int Amount = 0,
    Vector3 Point = default,
    DamageCause Cause = DamageCause.Gun,
    int Gun = -1);
