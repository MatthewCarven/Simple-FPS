using System.Runtime.InteropServices;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>
/// Pickups (5c): what everyone spawns with, giving players what the map's pickups hold, armour
/// soaking hits, and health over 100 draining back. Where pickups sit and when they come back is
/// the map objects' business (<see cref="Pickup"/>); what anyone can carry is decided here, by
/// <see cref="Pickups"/> and the arsenal.
/// </summary>
public sealed partial class Simulation : IPickupTaker
{
    private Gun[]? _spawnGuns;

    /// <summary>What you spawn with and what pickups give, read as they are at each pickup.</summary>
    public PickupRules Pickups { get; }

    /// <summary>
    /// The guns everyone spawns with: the built ones the rules name, or while none of them is built,
    /// the lowest-numbered gun that is (the shotgun stood in this way before 5b built the sidearm;
    /// Matthew, 2026-12-07).
    /// </summary>
    public IReadOnlyList<Gun> SpawnGuns => _spawnGuns ??= FindSpawnGuns();

    string IPickupTaker.RespawnSound => Pickups.RespawnSound;

    PickupItem? IPickupTaker.Identify(string className) => Pickups.Identify(className, Arsenal);

    PickupTaken? IPickupTaker.Take(int player, ref PlayerState s, Pickup pickup)
    {
        if (pickup.Item is not { Ready: true } item)
        {
            return null;
        }

        return item.Kind switch
        {
            PickupKind.Gun => TakeGun(ref s, Arsenal.Guns[item.Index]),
            PickupKind.Ammo => TakeAmmo(ref s, item.Index, pickup.Count ?? Arsenal.Ammo[item.Index].Pickup),
            PickupKind.Health => TakeHealth(ref s, Pickups.Items[item.Index]),
            _ => TakeArmour(ref s, Pickups.Items[item.Index]),
        };
    }

    /// <summary>Gives a player a gun and the ammo it brings, as picking it up would, but leaves the gun in their hand alone.</summary>
    public void Give(int player, Gun gun)
    {
        ref PlayerState s = ref CollectionsMarshal.AsSpan(_players)[player];
        s.GunsHeld |= 1 << gun.Index;
        if (gun.Ammo >= 0)
        {
            AddAmmo(ref s, gun.Ammo, gun.PickupAmmo);
        }
    }

    /// <summary>Adds ammo up to the most that can be carried, and returns how much went in.</summary>
    private int AddAmmo(ref PlayerState s, int kind, int amount)
    {
        int room = Math.Max(Arsenal.Ammo[kind].Max - s.Ammo[kind], 0);
        int added = Math.Clamp(amount, 0, room);
        s.Ammo[kind] += added;
        return added;
    }

    /// <summary>
    /// A gun you don't carry is yours, with its ammo, and comes up at once if you're holding what
    /// you spawned with (Matthew, 2026-12-07). One you carry gives its ammo, unless you're full of
    /// it, when it stays for someone else (Matthew, 2026-12-07).
    /// </summary>
    private PickupTaken? TakeGun(ref PlayerState s, Gun gun)
    {
        bool had = s.Holds(gun.Index);
        if (had && (gun.Ammo < 0 || s.Ammo[gun.Ammo] >= Arsenal.Ammo[gun.Ammo].Max || gun.PickupAmmo <= 0))
        {
            return null;
        }

        int inHand = s.Gun;
        bool fromSpawnGun = s.NextGun < 0 && (inHand < 0 || SpawnGuns.Any(g => g.Index == inHand));
        int added = gun.Ammo >= 0 ? AddAmmo(ref s, gun.Ammo, gun.PickupAmmo) : 0;
        s.GunsHeld |= 1 << gun.Index;
        if (!had && fromSpawnGun && gun.Index != s.Gun)
        {
            s.NextGun = gun.Index;
        }

        string text = had ? $"+{added} {Arsenal.Ammo[gun.Ammo].Name}" : gun.Name;
        return new PickupTaken(PickupRules.Ticks(Pickups.GunSeconds), false, text, Pickups.GunSound);
    }

    /// <summary>Ammo, up to the most that can be carried. Full, it stays. You needn't carry a gun that uses it.</summary>
    private PickupTaken? TakeAmmo(ref PlayerState s, int kind, int amount)
    {
        int added = AddAmmo(ref s, kind, amount);
        return added <= 0
            ? null
            : new PickupTaken(PickupRules.Ticks(Pickups.AmmoSeconds), false, $"+{added} {Arsenal.Ammo[kind].Name}", Pickups.AmmoSound);
    }

    /// <summary>
    /// Health, up to 100, or for small and big health up to the most there is (Matthew, 2026-12-07).
    /// At that already, it stays. Big health waits for its extra to drain away before counting down.
    /// </summary>
    private PickupTaken? TakeHealth(ref PlayerState s, ItemKind item)
    {
        int most = item.OverMax ? Math.Max(Pickups.MostHealth, Vitals.StartHealth) : Vitals.StartHealth;
        int added = Math.Clamp(item.Amount, 0, Math.Max(most - s.Health, 0));
        if (added <= 0)
        {
            return null;
        }

        s.Health += added;
        int seconds = PickupRules.Ticks(item.WearsOff ? Pickups.BigHealthSeconds : Pickups.HealthSeconds);
        return new PickupTaken(seconds, item.WearsOff, $"+{added} health", item.Sound);
    }

    /// <summary>Armour is one kind: every armour pickup adds to it, up to the most there is (Matthew, 2026-12-07). Full, it stays.</summary>
    private PickupTaken? TakeArmour(ref PlayerState s, ItemKind item)
    {
        int added = Math.Clamp(item.Amount, 0, Math.Max(Pickups.MostArmour - s.Armour, 0));
        if (added <= 0)
        {
            return null;
        }

        s.Armour += added;
        return new PickupTaken(PickupRules.Ticks(Pickups.ArmourSeconds), false, $"+{added} armour", item.Sound);
    }

    /// <summary>
    /// Armour's share of a hit, taken off the armour, while there's any left: two-thirds by default
    /// (Matthew, 2026-12-07). Falls get past it, as they did in that era (my call). Returns how much it soaked.
    /// </summary>
    private int Soak(ref PlayerState s, int amount, DamageCause cause)
    {
        if (s.Armour <= 0 || cause == DamageCause.Fall)
        {
            return 0;
        }

        int share = (int)MathF.Round(amount * Math.Clamp(Pickups.ArmourSoak, 0f, 1f), MidpointRounding.AwayFromZero);
        int soaked = Math.Min(share, s.Armour);
        s.Armour -= soaked;
        return soaked;
    }

    /// <summary>Health over 100 drains back a point at a time, a point a second by default (Matthew, 2026-12-07).</summary>
    private void Drain(ref PlayerState s)
    {
        if (s.Health <= Vitals.StartHealth || Pickups.DrainPerSecond <= 0f)
        {
            s.DrainTicks = 0;
            return;
        }

        s.DrainTicks++;
        if (s.DrainTicks >= GameInfo.TickRate / Pickups.DrainPerSecond)
        {
            s.DrainTicks = 0;
            s.Health--;
        }
    }

    private Gun[] FindSpawnGuns()
    {
        Gun[] named = Pickups.SpawnWith.Select(Arsenal.Find).OfType<Gun>().Where(g => g.Ready).ToArray();
        if (named.Length > 0)
        {
            return named;
        }

        Gun? standIn = Arsenal.Guns.Where(g => g.Ready).MinBy(g => g.Slot);
        return standIn is null ? [] : [standIn];
    }
}
