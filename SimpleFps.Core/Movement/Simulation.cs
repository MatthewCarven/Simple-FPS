using System.Numerics;
using System.Runtime.InteropServices;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Sounds;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Core.Movement;

/// <summary>
/// The game itself, advanced a fixed tick at a time and driven only by player commands. A human, a
/// bot and later a network client are all just sources of commands, which is what will let this
/// run as a server without a rewrite. Stand-ins are ordinary players who get no commands. Guns are
/// in <c>Simulation.Guns.cs</c>.
/// </summary>
public sealed partial class Simulation
{
    /// <summary>A spawn spot with a living body this close to it, along each axis, is taken.</summary>
    private static readonly Vector3 TakenReach = new(48f, 48f, 64f);

    private readonly PlayerMove _move;
    private readonly BodyCollision _bodies;
    private readonly ICollisionWorld _shotWorld;
    private readonly List<PlayerState> _players = [];
    private readonly List<PlayerSlot> _slots = [];
    private readonly List<GameEvent> _events = [];
    private uint _random = 0x2545F491u;

    /// <param name="objects">
    /// The map's triggers, teleporters, doors, lifts and so on. None if left out. When it has brush
    /// objects, players move in its <see cref="MapObjects.Collision"/>, which holds them where they are now.
    /// </param>
    /// <param name="arsenal">The guns, with the numbers each shot reads. A fresh copy of the built-in one if left out.</param>
    /// <param name="pickups">What you spawn with and what pickups give. A fresh copy of the built-in rules if left out.</param>
    public Simulation(ICollisionWorld world, MoveSettings settings, MapObjects? objects = null, Arsenal? arsenal = null, PickupRules? pickups = null)
    {
        Settings = settings;
        Objects = objects ?? MapObjects.Empty();
        Arsenal = arsenal ?? Arsenal.Load();
        Pickups = pickups ?? PickupRules.Load();
        _shotWorld = objects?.Collision ?? world;
        _bodies = new BodyCollision(_shotWorld, _players);
        _move = new PlayerMove(_bodies, settings);
        Objects.Stock(this);
    }

    public MoveSettings Settings { get; }

    public MapObjects Objects { get; }

    /// <summary>What the simulation wants heard: one-off sounds for the game to take, and loops.</summary>
    public SoundEvents Sounds => Objects.Sounds;

    public IReadOnlyList<PlayerState> Players => _players;

    /// <summary>What happened to players since the last tick began: hurts, deaths and arrivals.</summary>
    public IReadOnlyList<GameEvent> Events => _events;

    /// <summary>Where players come back after dying. A player added somewhere else comes back there if this is empty.</summary>
    public IReadOnlyList<SpawnSpot> SpawnSpots { get; set; } = [];

    public int StandInCount => _slots.Count(s => s.StandIn);

    public bool IsStandIn(int player) => _slots[player].StandIn;

    /// <summary>Adds a player standing on the floor at <paramref name="spawn"/>, and returns their number.</summary>
    public int AddPlayer(Vector3 spawn, float yaw = 0f) => Add(new SpawnSpot(spawn, yaw), standIn: false);

    /// <summary>
    /// Adds a stand-in at the free spawn spot nearest the first real player, or the first free spot
    /// if there's no real player. Returns its number, or -1 if every spot is taken.
    /// </summary>
    public int AddStandIn()
    {
        int real = _slots.FindIndex(s => !s.StandIn);
        Vector3 from = real >= 0 ? _players[real].Position : Vector3.Zero;
        SpawnSpot? best = null;
        float bestDistance = float.MaxValue;
        foreach (SpawnSpot spot in SpawnSpots)
        {
            float distance = Vector3.DistanceSquared(spot.Origin, from);
            if (!Taken(spot, -1) && distance < bestDistance)
            {
                best = spot;
                bestDistance = distance;
            }
        }

        return best is { } found ? Add(found, standIn: true) : -1;
    }

    /// <summary>
    /// Adds or takes away stand-ins until there are <paramref name="count"/>, up to
    /// <see cref="Vitals.MaxStandIns"/> and as many free spawn spots as there are. Only stand-ins
    /// at the end of the list are taken away, so every other player keeps their number.
    /// </summary>
    public void SetStandIns(int count)
    {
        count = Math.Clamp(count, 0, Vitals.MaxStandIns);
        while (StandInCount < count && AddStandIn() >= 0)
        {
        }

        while (StandInCount > count && _slots[^1].StandIn)
        {
            _players.RemoveAt(_players.Count - 1);
            _slots.RemoveAt(_slots.Count - 1);
        }
    }

    public void Teleport(int player, Vector3 position)
    {
        PlayerState state = _players[player];
        state.Position = position;
        state.Velocity = Vector3.Zero;
        state.TouchTicks = 0;
        state.WaterJumpTicks = 0;
        state.GroundMover = 0;
        _players[player] = state;
    }

    /// <summary>
    /// Brings a player back whole at a spawn spot: <paramref name="at"/>, or else the one furthest
    /// from everyone else alive (Matthew, 2026-12-07), or for a stand-in any free one but where it
    /// fell. With no spawn spots, it's where the player was first added. They come back armed as
    /// at the start, and an attack held from before must be let go before the gun fires.
    /// </summary>
    public void Respawn(int player, SpawnSpot? at = null)
    {
        SpawnSpot spot = at ?? PickSpawn(player);
        ref PlayerState s = ref CollectionsMarshal.AsSpan(_players)[player];
        PlayerState was = s;
        s = PlayerState.At(spot.Origin + (Vector3.UnitZ * PlayerHull.SpawnLift));
        s.Yaw = spot.Yaw;
        s.Spawns = was.Spawns + 1;
        s.SpawnYaw = spot.Yaw;
        s.Teleports = was.Teleports;
        s.TeleportYaw = was.TeleportYaw;
        s.LastAttack = was.LastAttack;
        s.LastJump = was.LastJump;
        Arm(ref s);
        s.HoldFire = true;
        _events.Add(new GameEvent(GameEventKind.Spawned, player));
    }

    /// <summary>
    /// Hurts a player: the one way anything does damage, from a gun, a fall, and later blasts and
    /// the map's hurt zones. The push lands whatever the amount, and on the dead too, so bodies
    /// get knocked about. Safe to call during a tick, from anywhere that holds no copy of the
    /// player's state it means to write back. Events and sounds it makes are the current tick's.
    /// </summary>
    public void Hurt(int player, in Damage damage)
    {
        ref PlayerState s = ref CollectionsMarshal.AsSpan(_players)[player];

        // Your own blasts hurt you at half strength and shove you fully (Matthew, 2026-12-07), both panel settings.
        bool own = damage.Cause == DamageCause.Blast && damage.Attacker == player;
        s.Velocity += damage.Direction * (own ? damage.Push * Settings.SelfBlastShove : damage.Push);
        int amount = (int)MathF.Round(own ? damage.Amount * Settings.SelfBlastHurt : damage.Amount, MidpointRounding.AwayFromZero);
        if (s.Dead || amount <= 0)
        {
            return;
        }

        s.Health -= amount - Soak(ref s, amount, damage.Cause);
        _events.Add(new GameEvent(GameEventKind.Hurt, player, damage.Attacker, amount, damage.Point, damage.Cause, damage.Gun));
        if (s.Dead)
        {
            Die(player, ref s, damage);
        }
        else if (damage.Cause == DamageCause.Fall)
        {
            Say(player, s, Vitals.FallSound(amount));
        }
        else if (s.PainTicks == 0)
        {
            s.PainTicks = Vitals.PainGapTicks;
            Say(player, s, Vitals.PainSound(s.Health, (Next() & 1) != 0));
        }
    }

    /// <summary>
    /// Advances one tick, with a command for each player; players beyond the commands given stand
    /// idle. Players move first, taking the speed of anything they step off and touching what they
    /// end up in; then flying rounds move, a round fired this tick included; then the map's objects
    /// move, carrying and shoving them. The dead lie still,
    /// moving only as they're thrown, until it's time to come back.
    /// </summary>
    public void Tick(ReadOnlySpan<MoveCommand> commands)
    {
        Objects.ClearEvents();
        _events.Clear();
        _shots.Clear();
        _impacts.Clear();
        Span<PlayerState> players = CollectionsMarshal.AsSpan(_players);
        for (int i = 0; i < players.Length; i++)
        {
            ref PlayerState state = ref players[i];
            MoveCommand cmd = i < commands.Length ? commands[i] : new MoveCommand(state.Yaw, state.Pitch, 0, 0);
            if (state.PainTicks > 0)
            {
                state.PainTicks--;
            }

            if (state.Dead)
            {
                LieDead(i, ref state, cmd);
            }
            else
            {
                Live(i, ref state, cmd);
            }

            state.LastAttack = cmd.Attack;
            state.LastJump = cmd.Jump;
        }

        MoveRounds();
        Objects.Advance(players);
    }

    private void Live(int i, ref PlayerState state, in MoveCommand cmd)
    {
        PlayerState before = state;
        state.Carried = Vector3.Zero;
        state.Yaw = cmd.Yaw;
        state.Pitch = cmd.Pitch;
        UseGun(i, ref state, cmd);
        _bodies.Self = i;
        _move.Step(ref state, cmd);
        Objects.Ride(ref state, before);
        Objects.Touch(i, ref state, cmd, Settings);
        TakeFall(i, before, state);
        Drain(ref state);
    }

    /// <summary>
    /// A body falls and slides as it was thrown, crouched low, touching nothing. It comes back when
    /// its player clicks or jumps after <see cref="Vitals.RespawnWaitTicks"/>, or for a stand-in by
    /// itself after <see cref="Vitals.StandInRespawnTicks"/>.
    /// </summary>
    private void LieDead(int i, ref PlayerState state, in MoveCommand cmd)
    {
        state.DeadTicks++;
        PlayerState before = state;
        state.Carried = Vector3.Zero;
        _bodies.Self = i;
        _move.Step(ref state, new MoveCommand(state.Yaw, 0, 0, 0, Crouch: true));
        Objects.Ride(ref state, before);

        bool back = _slots[i].StandIn
            ? state.DeadTicks >= Vitals.StandInRespawnTicks
            : state.DeadTicks >= Vitals.RespawnWaitTicks && ((cmd.Attack && !state.LastAttack) || (cmd.Jump && !state.LastJump));
        if (back)
        {
            Respawn(i);
        }
    }

    /// <summary>Landing hurts, when fall damage is on, once the speed down is past what's safe.</summary>
    private void TakeFall(int i, in PlayerState before, in PlayerState after)
    {
        if (!Settings.FallDamage || before.OnGround || !after.OnGround || after.WaterLevel >= 2)
        {
            return;
        }

        float speed = -before.Velocity.Z;
        if (speed > Vitals.FallSafeSpeed)
        {
            Hurt(i, new Damage((speed - Vitals.FallSafeSpeed) * Vitals.FallDamagePerSpeed, Vector3.Zero, 0, DamageCause.Fall, Point: after.Position));
        }
    }

    private void Die(int player, ref PlayerState s, in Damage damage)
    {
        s.DeadTicks = 0;
        _events.Add(new GameEvent(GameEventKind.Died, player, damage.Attacker, 0, damage.Point, damage.Cause, damage.Gun));
        Say(player, s, Vitals.DeathSound((int)Next()));
    }

    /// <summary>A sound from a player's voice, following them, cutting off the last thing they said.</summary>
    private void Say(int player, in PlayerState s, string sound) =>
        Sounds.Play(new SoundEvent(sound, s.Position, Emitter: Vitals.Emitter(player, SoundChannel.Voice), Player: player));

    private int Add(SpawnSpot spot, bool standIn)
    {
        PlayerState s = PlayerState.At(spot.Origin + (Vector3.UnitZ * PlayerHull.SpawnLift));
        s.Yaw = spot.Yaw;
        s.SpawnYaw = spot.Yaw;
        Arm(ref s);
        _players.Add(s);
        _slots.Add(new PlayerSlot(standIn, spot));
        _events.Add(new GameEvent(GameEventKind.Spawned, _players.Count - 1));
        return _players.Count - 1;
    }

    private SpawnSpot PickSpawn(int player)
    {
        if (SpawnSpots.Count == 0)
        {
            return _slots[player].Home;
        }

        if (_slots[player].StandIn)
        {
            Vector3 fell = _players[player].Position;
            List<SpawnSpot> free = SpawnSpots.Where(spot => !Taken(spot, player)).ToList();
            if (free.Count > 1)
            {
                free.Remove(free.MinBy(spot => Vector3.DistanceSquared(spot.Origin, fell)));
            }

            if (free.Count > 0)
            {
                return free[(int)(Next() % (uint)free.Count)];
            }
        }

        // Furthest from everyone means the spot whose nearest living player is furthest away.
        SpawnSpot best = SpawnSpots[0];
        float bestNearest = -1f;
        foreach (SpawnSpot spot in SpawnSpots)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < _players.Count; i++)
            {
                if (i != player && !_players[i].Dead)
                {
                    nearest = MathF.Min(nearest, Vector3.DistanceSquared(spot.Origin, _players[i].Position));
                }
            }

            if (nearest > bestNearest)
            {
                best = spot;
                bestNearest = nearest;
            }
        }

        return best;
    }

    /// <summary>Whether a living body other than <paramref name="except"/> stands on or near a spawn spot.</summary>
    private bool Taken(SpawnSpot spot, int except)
    {
        Vector3 standing = spot.Origin + (Vector3.UnitZ * PlayerHull.SpawnLift);
        for (int i = 0; i < _players.Count; i++)
        {
            Vector3 gap = Vector3.Abs(_players[i].Position - standing);
            if (i != except && !_players[i].Dead && gap.X < TakenReach.X && gap.Y < TakenReach.Y && gap.Z < TakenReach.Z)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The simulation's own dice, from a fixed seed, so a server and its clients agree.</summary>
    private uint Next()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return _random;
    }

    /// <summary>What the simulation keeps about a player besides their state: whether they're a stand-in, and where they were added.</summary>
    private readonly record struct PlayerSlot(bool StandIn, SpawnSpot Home);
}
