using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;

namespace SimpleFps.Core.Objects;

/// <summary>
/// An entity with a brush model of its own: a wall, a pool, a door, a lift, a train. It has a
/// pose, which only it changes, and it collides wherever that pose puts it. Each tick a moving one
/// proposes its next pose; the map moves it there, shoving or carrying players, or tells it it's
/// blocked and leaves it where it was.
/// </summary>
public abstract class BrushObject : MapObject
{
    private Placement _placement;
    private Pose _previous;

    private protected BrushObject(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields)
    {
        Model = model;
        (LocalMin, LocalMax) = models.Bounds(model);
        Contents = models.ContentsOf(model);
        Built = new Pose(EntityKeys.Origin(fields), Vector3.Zero);
        Place(Built);
        _previous = Built;
    }

    /// <summary>Its brush model, numbered as the map numbers them.</summary>
    public int Model { get; }

    /// <summary>Its model's corners in the model's own space.</summary>
    public Vector3 LocalMin { get; }

    public Vector3 LocalMax { get; }

    public Contents Contents { get; }

    /// <summary>Where the map's author put it.</summary>
    public Pose Built { get; }

    public Pose Pose => _placement.Pose;

    /// <summary>Where it was a tick ago, for drawing it between ticks and for how fast it carries riders.</summary>
    public Pose Previous => _previous;

    public Placement Placement => _placement;

    /// <summary>False for a wall that hasn't appeared yet, or anything taken out of the map.</summary>
    public bool Present => !Removed && IsThere;

    /// <summary>Something players bump into and stand on, rather than a liquid.</summary>
    public bool Solid => Present && (Contents & Contents.PlayerSolid) != 0;

    /// <summary>
    /// A box round wherever it is now. A turned model gets a box round the ball it can turn in, as
    /// the original did, since that holds it at any angle.
    /// </summary>
    public Box WorldBounds { get; private set; }

    /// <summary>The middle of its model, where its sounds come from.</summary>
    public Vector3 Centre => _placement.ToWorld((LocalMin + LocalMax) / 2f);

    /// <summary>Half its size, for finding where its sounds can be heard from.</summary>
    public Vector3 HalfSize => (LocalMax - LocalMin) / 2f;

    private protected virtual bool IsThere => true;

    /// <summary>How fast the part of it now at <paramref name="point"/> moved over the last tick, in units a second.</summary>
    public Vector3 VelocityAt(Vector3 point)
    {
        if (_previous == Pose)
        {
            return Vector3.Zero;
        }

        var before = new Placement(_previous);
        return (point - before.ToWorld(_placement.ToLocal(point))) * GameInfo.TickRate;
    }

    /// <summary>Where a point carried by it from its last pose to its current one ends up.</summary>
    public Vector3 Carry(in Placement from, Vector3 point) => _placement.ToWorld(from.ToLocal(point));

    /// <summary>Sweeps a box against it where it is now, in map space.</summary>
    public TraceResult Trace(IBrushModels models, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, Contents mask)
    {
        TraceResult t = models.Trace(Model, _placement.ToLocal(start), _placement.ToLocal(end), mins, maxs, mask);
        t.Normal = _placement.DirectionToWorld(t.Normal);
        t.Model = Model;
        return t;
    }

    public Contents PointContents(IBrushModels models, Vector3 point) =>
        WorldBounds.Contains(point) ? models.PointContents(Model, _placement.ToLocal(point)) : Contents.None;

    internal void Place(Pose pose)
    {
        _placement = new Placement(pose);
        if (pose.Turned)
        {
            float radius = MathF.Max(LocalMin.Length(), LocalMax.Length());
            radius = MathF.Max(radius, new Vector3(LocalMin.X, LocalMax.Y, LocalMax.Z).Length());
            radius = MathF.Max(radius, new Vector3(LocalMax.X, LocalMin.Y, LocalMin.Z).Length());
            radius = MathF.Max(radius, new Vector3(LocalMin.X, LocalMin.Y, LocalMax.Z).Length());
            radius = MathF.Max(radius, new Vector3(LocalMax.X, LocalMax.Y, LocalMin.Z).Length());
            radius = MathF.Max(radius, new Vector3(LocalMin.X, LocalMax.Y, LocalMin.Z).Length());
            radius = MathF.Max(radius, new Vector3(LocalMax.X, LocalMin.Y, LocalMax.Z).Length());
            WorldBounds = new Box(pose.Origin - new Vector3(radius), pose.Origin + new Vector3(radius));
        }
        else
        {
            WorldBounds = new Box(pose.Origin + LocalMin, pose.Origin + LocalMax);
        }
    }

    /// <summary>Called as the movement part of each tick begins, before anything moves.</summary>
    internal void StartTick() => _previous = Pose;

    /// <summary>Where it wants to be at the end of this tick, or null to stay put.</summary>
    internal virtual Pose? Propose(MapObjects map) => null;

    /// <summary>The proposed move was made.</summary>
    internal virtual void Moved(MapObjects map)
    {
    }

    /// <summary>A player was in the way, so it stayed where it was.</summary>
    internal virtual void Blocked(MapObjects map, int player)
    {
    }

    /// <summary>A player is touching it, checked once a tick after they've moved.</summary>
    internal virtual void Touched(MapObjects map, int player)
    {
    }

    /// <summary>Whether it wants to hear about players touching it at all.</summary>
    internal virtual bool WantsTouches => false;
}

/// <summary>
/// One move from a pose to another, at a speed in units a second (or degrees, for a turn),
/// speeding up and slowing down at the given rates. A rate of zero means at once.
/// </summary>
internal sealed class Travel
{
    private const float Dt = 1f / GameInfo.TickRate;
    private const float Sliver = 1e-3f;

    private readonly float _length;
    private readonly float _accel;
    private readonly float _decel;
    private float _done;
    private float _speedNow;
    private float _nextDone;
    private float _nextSpeed;

    public Travel(Pose from, Pose to, float speed, float accel = 0f, float decel = 0f)
    {
        From = from;
        To = to;
        Speed = MathF.Max(speed, 1e-3f);
        _accel = accel;
        _decel = decel;
        _length = Vector3.Distance(from.Origin, to.Origin) + Vector3.Distance(from.Angles, to.Angles);
    }

    public Pose From { get; }

    public Pose To { get; }

    public float Speed { get; }

    /// <summary>Seconds the whole move takes at full speed, ignoring speeding up and slowing down.</summary>
    public float Seconds => _length / Speed;

    public bool Arrived => _done >= _length;

    /// <summary>Where this tick's step would take it. Nothing changes until <see cref="Commit"/>.</summary>
    public Pose Next()
    {
        float left = _length - _done;
        float speed = _accel > 0 ? MathF.Min(Speed, _speedNow + (_accel * Dt)) : Speed;
        if (_decel > 0)
        {
            // Slow enough to stop by the end, but never so slow it never gets there.
            speed = MathF.Min(speed, MathF.Max(MathF.Sqrt(2f * _decel * left), _decel * Dt));
        }

        // The last sliver goes with this step, so a move never ends a tick late over rounding.
        float step = speed * Dt >= left - Sliver ? left : speed * Dt;
        _nextDone = _done + step;
        _nextSpeed = speed;
        return At(_nextDone);
    }

    public void Commit()
    {
        _done = _nextDone;
        _speedNow = _nextSpeed;
    }

    /// <summary>The move went nowhere this tick, so it starts again from still.</summary>
    public void Stall() => _speedNow = 0f;

    private Pose At(float done) => done >= _length || _length <= 0 ? To : Pose.Lerp(From, To, done / _length);
}
