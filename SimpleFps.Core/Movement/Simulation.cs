using System.Numerics;
using System.Runtime.InteropServices;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Movement;

/// <summary>
/// The game itself, advanced a fixed tick at a time and driven only by player commands. A human, a
/// bot and later a network client are all just sources of commands, which is what will let this
/// run as a server without a rewrite.
/// </summary>
/// <param name="objects">
/// The map's triggers, teleporters, doors, lifts and so on. None if left out. When it has brush
/// objects, players move in its <see cref="MapObjects.Collision"/>, which holds them where they are now.
/// </param>
public sealed class Simulation(ICollisionWorld world, MoveSettings settings, MapObjects? objects = null)
{
    private readonly PlayerMove _move = new(objects?.Collision ?? world, settings);
    private readonly List<PlayerState> _players = [];

    public MoveSettings Settings { get; } = settings;

    public MapObjects Objects { get; } = objects ?? MapObjects.Empty();

    /// <summary>What the simulation wants heard: one-off sounds for the game to take, and loops.</summary>
    public SoundEvents Sounds => Objects.Sounds;

    public IReadOnlyList<PlayerState> Players => _players;

    public int AddPlayer(Vector3 spawn)
    {
        _players.Add(PlayerState.At(spawn + (Vector3.UnitZ * PlayerHull.SpawnLift)));
        return _players.Count - 1;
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
    /// Advances one tick, with one command for each player. Players move first, taking the speed
    /// of anything they step off and touching what they end up in; then the map's objects move,
    /// carrying and shoving them.
    /// </summary>
    public void Tick(ReadOnlySpan<MoveCommand> commands)
    {
        Objects.ClearEvents();
        for (int i = 0; i < _players.Count; i++)
        {
            PlayerState state = _players[i];
            PlayerState before = state;
            state.Carried = Vector3.Zero;
            FireTestGun(ref state, commands[i]);
            _move.Step(ref state, commands[i]);
            Objects.Ride(ref state, before);
            Objects.Touch(i, ref state, commands[i], Settings);
            _players[i] = state;
        }

        Objects.Advance(CollectionsMarshal.AsSpan(_players));
    }

    /// <summary>A stand-in gun for feeling recoil, until real weapons arrive in milestone 5.</summary>
    private void FireTestGun(ref PlayerState s, in MoveCommand cmd)
    {
        if (s.AttackCooldown > 0)
        {
            s.AttackCooldown--;
        }

        if (cmd.Attack && s.AttackCooldown == 0)
        {
            PlayerMove.AddKick(ref s, -cmd.Look, Settings.TestRecoilKick, Settings.RecoilTopSpeed);
            s.AttackCooldown = (int)Settings.TestFireTicks;
        }
    }
}
