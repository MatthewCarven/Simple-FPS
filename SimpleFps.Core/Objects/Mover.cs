using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Sounds;

namespace SimpleFps.Core.Objects;

/// <summary>The sounds a mover makes: once as it sets off, over and over while it moves, and once as it stops.</summary>
public sealed record MoverSounds(string? Start, string? Middle, string? End)
{
    public static readonly MoverSounds None = new(null, null, null);

    public static readonly MoverSounds Door = new("doors/dr1_strt.wav", "doors/dr1_mid.wav", "doors/dr1_end.wav");

    public static readonly MoverSounds Lift = new("plats/pt1_strt.wav", "plats/pt1_mid.wav", "plats/pt1_end.wav");

    public static readonly MoverSounds Water = new("world/mov_watr.wav", null, "world/stp_watr.wav");

    public static readonly MoverSounds Button = new("switches/butn2.wav", null, null);

    public IEnumerable<string> All => new[] { Start, Middle, End }.OfType<string>();
}

/// <summary>
/// A brush object that travels between poses: doors, lifts, buttons and trains. Moves one
/// <see cref="Travel"/> at a time, playing its sounds, and hears when it arrives.
/// </summary>
public abstract class Mover : BrushObject
{
    private Travel? _travel;
    private int _loop = -1;

    private protected Mover(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
    }

    /// <summary>What it plays. Only the first of a team plays anything, so a double door sounds like one.</summary>
    public MoverSounds Sounds { get; private protected set; } = MoverSounds.None;

    /// <summary>Set on all but the first of a team, which keeps quiet.</summary>
    internal bool Quiet { get; set; }

    public bool Moving => _travel is not null;

    /// <summary>Where its current move ends, or null when it's still.</summary>
    public Pose? Heading => _travel?.To;

    internal override Pose? Propose(MapObjects map) => _travel?.Next();

    internal override void Moved(MapObjects map)
    {
        if (_travel is not { } travel)
        {
            return;
        }

        travel.Commit();
        if (_loop >= 0)
        {
            map.Sounds.MoveLoop(_loop, Centre);
        }

        if (travel.Arrived)
        {
            _travel = null;
            StopSound(map);
            Arrived(map);
        }
    }

    internal override void Blocked(MapObjects map, int player)
    {
        _travel?.Stall();
        WhenBlocked(map, player);
    }

    /// <summary>Sets off for a pose, from wherever it is now.</summary>
    private protected void Go(MapObjects map, Pose to, float speed, float accel = 0f, float decel = 0f, bool sound = true)
    {
        _travel = new Travel(Pose, to, speed, accel, decel);
        if (sound && !Quiet)
        {
            map.PlayFrom(this, Sounds.Start);
            if (Sounds.Middle is { } middle)
            {
                if (_loop < 0)
                {
                    _loop = map.Sounds.AddLoop(middle, Centre, on: true, HalfSize);
                }
                else
                {
                    map.Sounds.MoveLoop(_loop, Centre);
                    map.Sounds.SetLoop(_loop, true);
                }
            }
        }
    }

    /// <summary>Stops where it is, quietly, as a train told to stop does.</summary>
    private protected void Halt(MapObjects map)
    {
        _travel = null;
        if (_loop >= 0)
        {
            map.Sounds.SetLoop(_loop, false);
        }
    }

    /// <summary>Taken out of the map: it stops, and so does its moving sound.</summary>
    internal void Vanish(MapObjects map) => Halt(map);

    /// <summary>Puts it straight at a pose, as a train jumping to a teleporting corner does. Nobody riding it is carried, and it has no speed to give.</summary>
    private protected void Jump(Pose to)
    {
        _travel = null;
        Place(to);
        StartTick();
    }

    /// <summary>Its move ended. The stop sound has played.</summary>
    private protected abstract void Arrived(MapObjects map);

    /// <summary>A player stopped it this tick. By default it waits for them to move.</summary>
    private protected virtual void WhenBlocked(MapObjects map, int player)
    {
    }

    private void StopSound(MapObjects map)
    {
        if (_loop >= 0)
        {
            map.Sounds.SetLoop(_loop, false);
        }

        if (!Quiet)
        {
            map.PlayFrom(this, Sounds.End);
        }
    }

    /// <summary>A key that's a whole number in the maps, though some write "2.000000".</summary>
    private protected static int IntKey(BspEntity e, string key) => (int)(e.GetFloat(key) ?? 0f);

    /// <summary>How far a model reaches along a direction: its size seen from that way.</summary>
    private protected Vector3 Size => LocalMax - LocalMin;

    /// <summary>
    /// The way an angle points, with the dust of rounding swept away, so a door at 90 degrees moves
    /// along Y and nothing else.
    /// </summary>
    private protected static Vector3 MoveDirection(BspEntity e)
    {
        Vector3 d = EntityKeys.Direction(EntityKeys.Angles(e));
        static float Clean(float v) => MathF.Abs(v) < 1e-6f ? 0f : v;
        return new Vector3(Clean(d.X), Clean(d.Y), Clean(d.Z));
    }

    private protected float Reach(Vector3 direction) =>
        (MathF.Abs(direction.X) * Size.X) + (MathF.Abs(direction.Y) * Size.Y) + (MathF.Abs(direction.Z) * Size.Z);

    private protected static string? SoundKey(BspEntity e, string key) => e[key] is { Length: > 0 } name ? SoundNames.ToFile(name) : null;
}
