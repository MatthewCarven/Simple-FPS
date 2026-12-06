using SimpleFps.Core.Pickups;

namespace SimpleFps.Core.Tests;

internal static class TestRules
{
    /// <summary>
    /// The built-in pickup rules with "Spawn with every gun" on: everyone spawns holding every built
    /// gun and each kind of ammo at its starting amount, as before pickups, for tests about guns.
    /// </summary>
    public static PickupRules EveryGun()
    {
        PickupRules rules = PickupRules.Load();
        rules.SpawnWithEveryGun = true;
        return rules;
    }
}
