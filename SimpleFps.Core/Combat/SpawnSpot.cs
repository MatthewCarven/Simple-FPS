using System.Numerics;
using SimpleFps.Core.Bsp;

namespace SimpleFps.Core.Combat;

/// <summary>A place a player can appear, as the map marks it: on the floor, facing <paramref name="Yaw"/> degrees.</summary>
public readonly record struct SpawnSpot(Vector3 Origin, float Yaw)
{
    /// <summary>
    /// The map's deathmatch spawn spots, or its single-player starts if it has none, in the map's
    /// order. Empty if it has neither.
    /// </summary>
    public static IReadOnlyList<SpawnSpot> Read(IReadOnlyList<BspEntity> entities)
    {
        List<BspEntity> spots = entities.Where(e => e.ClassName == "info_player_deathmatch").ToList();
        if (spots.Count == 0)
        {
            spots = entities.Where(e => e.ClassName == "info_player_start").ToList();
        }

        return spots.Select(e => new SpawnSpot(e.GetVector("origin") ?? Vector3.Zero, e.GetFloat("angle") ?? 0f)).ToList();
    }
}
