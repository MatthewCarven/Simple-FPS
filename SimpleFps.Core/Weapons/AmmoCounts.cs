using System.Runtime.CompilerServices;

namespace SimpleFps.Core.Weapons;

/// <summary>
/// A player's ammo, one count for each kind in the arsenal, in the arsenal's order. Kept inside
/// <see cref="Movement.PlayerState"/> itself, so a player's state stays a plain value to copy.
/// </summary>
[InlineArray(Length)]
public struct AmmoCounts
{
    /// <summary>Room for this many kinds. The arsenal declares six.</summary>
    public const int Length = 8;

    private int _first;
}
