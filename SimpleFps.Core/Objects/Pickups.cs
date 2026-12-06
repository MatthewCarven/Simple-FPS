using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Pickups;

namespace SimpleFps.Core.Objects;

/// <summary>Where a pickup is in its round of being taken and coming back.</summary>
public enum PickupState
{
    /// <summary>
    /// Not in the map: not a kind we build yet, waiting to be triggered, a team member whose turn it
    /// isn't, or taken out by a killtarget. Nothing is drawn.
    /// </summary>
    Hidden,

    /// <summary>There to be picked up.</summary>
    Present,

    /// <summary>Picked up and coming back. The game shows a faint outline of it (Matthew, 2026-12-07).</summary>
    Away,
}

/// <summary>What picking something up did, as whoever runs the players worked it out.</summary>
/// <param name="ComeBackTicks">How long until it comes back; for health that wears off, counted from when it has.</param>
/// <param name="Text">The HUD's line for it, such as "+25 health" or "Rocket launcher".</param>
/// <param name="Sound">Played where it was picked up.</param>
internal readonly record struct PickupTaken(int ComeBackTicks, bool WearsOff, string Text, string Sound);

/// <summary>
/// Gives players what pickups hold. The simulation is one: map objects know where pickups are and
/// when they come back, but not the guns or the rules of what anyone can carry.
/// </summary>
internal interface IPickupTaker
{
    string RespawnSound { get; }

    /// <summary>What a map entity of this class hands out, or null if it isn't a pickup we know.</summary>
    PickupItem? Identify(string className);

    /// <summary>Gives a player what a pickup holds, if they can use any of it; null if they can't, and it stays.</summary>
    PickupTaken? Take(int player, ref PlayerState s, Pickup pickup);
}

/// <summary>
/// A gun, ammo, health or armour spot (<c>weapon_*</c>, <c>ammo_*</c>, <c>item_*</c>), sitting on
/// the floor under where the map put it. A player who walks into it takes it, if they can use it,
/// and it comes back after a while (5c). Pickups sharing a <c>team</c> take turns at being there,
/// picked at random, as the original did, but only among the kinds we build (Matthew, 2026-12-07).
/// Flag 1 keeps one hidden until something uses it by name; flag 2 shows one that can't be taken.
/// Picking one up fires its <c>target</c>. Every item entity gets one of these, so names find them,
/// but only the kinds the simulation knows ever appear; the rest are listed as not handled yet.
/// </summary>
/// <remarks>Written from how pickups play, not from any game's code.</remarks>
public sealed class Pickup : TouchObject
{
    /// <summary>A pickup is touched within this far of its middle, sideways.</summary>
    public const float HalfWidth = 15f;

    /// <summary>And from the floor up to this high.</summary>
    public const float Height = 30f;

    private const int AppearsWhenTriggeredFlag = 1;
    private const int CantBeTakenFlag = 2;

    private PickupState _state;
    private bool _triggered;

    internal Pickup(int entity, BspEntity fields, Vector3 floor)
        : base(entity, fields, new Box(floor + new Vector3(-HalfWidth, -HalfWidth, 0), floor + new Vector3(HalfWidth, HalfWidth, Height)))
    {
        Floor = floor;
        int flags = EntityKeys.Flags(fields);
        AppearsWhenTriggered = (flags & AppearsWhenTriggeredFlag) != 0;
        CantBeTaken = (flags & CantBeTakenFlag) != 0;
        int count = (int)(fields.GetFloat("count") ?? 0f);
        Count = count > 0 ? count : null;
    }

    /// <summary>The floor under where the map put it, which it sits on.</summary>
    public Vector3 Floor { get; }

    /// <summary>What it hands out, or null if it isn't a kind we know. Set when a simulation takes charge of the map.</summary>
    public PickupItem? Item { get; private set; }

    public PickupState State => Removed ? PickupState.Hidden : _state;

    /// <summary>Flag 1: hidden until something uses it by name, then there for good.</summary>
    public bool AppearsWhenTriggered { get; }

    /// <summary>Flag 2: shown, but never picked up.</summary>
    public bool CantBeTaken { get; }

    /// <summary>The map's <c>count</c>: how much an ammo spot gives instead of its kind's usual, or null.</summary>
    public int? Count { get; }

    /// <summary>The pickups sharing its <c>team</c> that we build, itself included, or empty for none.</summary>
    public IReadOnlyList<Pickup> Team { get; internal set; } = [];

    public override bool Handled => Item is { Ready: true };

    /// <summary>Can come back or be picked for its team's turn: built, still in the map, and not waiting to be triggered.</summary>
    internal bool InPlay => Handled && !Removed && (!AppearsWhenTriggered || _triggered);

    /// <summary>The player whose extra health this pickup is waiting to drain away, and which life of theirs it was.</summary>
    internal int Wearer { get; private set; } = -1;

    internal int WearerSpawns { get; private set; }

    internal int ComeBackTicks { get; private set; }

    internal override bool Touchable => State == PickupState.Present && !CantBeTaken;

    internal static bool IsPickupClass(string name) =>
        name.StartsWith("item_", StringComparison.Ordinal) || name.StartsWith("weapon_", StringComparison.Ordinal) || name.StartsWith("ammo_", StringComparison.Ordinal);

    /// <summary>Learns what it is, and starts there, or hidden if it isn't built or waits to be triggered.</summary>
    internal void Stock(PickupItem? item)
    {
        Item = item;
        _triggered = false;
        Wearer = -1;
        _state = Handled && !AppearsWhenTriggered ? PickupState.Present : PickupState.Hidden;
    }

    /// <summary>Not its team's turn.</summary>
    internal void Stand() => _state = PickupState.Hidden;

    internal void StartWearing(int player, int spawns, int comeBackTicks)
    {
        Wearer = player;
        WearerSpawns = spawns;
        ComeBackTicks = comeBackTicks;
    }

    internal override void Touch(MapObjects map, int player, ref PlayerState s, in PlayerState before, in MoveCommand cmd, MoveSettings settings)
    {
        if (map.Taker?.Take(player, ref s, this) is not { } taken)
        {
            return;
        }

        _state = PickupState.Away;
        map.PickedUp(this, player, taken, s.Spawns);
    }

    /// <summary>One that waits to be triggered appears, for good. Using any other does nothing.</summary>
    internal override void Use(MapObjects map, int activator)
    {
        if (AppearsWhenTriggered && !_triggered && Handled && !Removed && _state == PickupState.Hidden)
        {
            _triggered = true;
            Appear(map);
        }
    }

    /// <summary>Its time away is up: it comes back, or for a team, whichever of the team is picked.</summary>
    internal void ComeBack(MapObjects map)
    {
        if (Removed || _state != PickupState.Away)
        {
            return;
        }

        Pickup next = map.PickTurn(this);
        if (next != this)
        {
            _state = PickupState.Hidden;
        }

        next.Appear(map);
    }

    private void Appear(MapObjects map)
    {
        _state = PickupState.Present;
        map.PlayAt(this, map.Taker?.RespawnSound);
    }
}
