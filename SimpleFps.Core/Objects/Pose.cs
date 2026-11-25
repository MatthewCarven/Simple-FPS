using System.Numerics;

namespace SimpleFps.Core.Objects;

/// <summary>
/// Where a brush model sits and which way it's turned. <see cref="Angles"/> are pitch, yaw and roll
/// in degrees, the order the maps write them. A model's own space has its origin at
/// <see cref="Origin"/>; turning goes yaw about Z, then pitch about Y (positive tips +X down), then
/// roll about X, as the maps' models were turned.
/// </summary>
public readonly record struct Pose(Vector3 Origin, Vector3 Angles)
{
    public static readonly Pose Zero = new(Vector3.Zero, Vector3.Zero);

    public bool Turned => Angles != Vector3.Zero;

    /// <summary>The turn as a matrix for <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>, which takes row vectors.</summary>
    public Matrix4x4 Rotation =>
        Matrix4x4.CreateRotationX(float.DegreesToRadians(Angles.Z))
        * Matrix4x4.CreateRotationY(float.DegreesToRadians(Angles.X))
        * Matrix4x4.CreateRotationZ(float.DegreesToRadians(Angles.Y));

    /// <summary>Part way from one pose to another, angles and all, the long way round if that's the way.</summary>
    public static Pose Lerp(Pose from, Pose to, float t) =>
        new(Vector3.Lerp(from.Origin, to.Origin, t), Vector3.Lerp(from.Angles, to.Angles, t));

    /// <summary>
    /// Part way between two poses a tick apart, for drawing. Angles take the short way round each
    /// axis, so a spinning thing whose angle wraps from 359 to 1 doesn't spin back.
    /// </summary>
    public static Pose Between(Pose from, Pose to, float t)
    {
        Vector3 turn = to.Angles - from.Angles;
        turn = new Vector3(Wrap(turn.X), Wrap(turn.Y), Wrap(turn.Z));
        return new Pose(Vector3.Lerp(from.Origin, to.Origin, t), from.Angles + (turn * t));
    }

    /// <summary>An angle brought into -180 to 180.</summary>
    public static float Wrap(float degrees)
    {
        float wrapped = degrees % 360f;
        return wrapped > 180f ? wrapped - 360f : wrapped < -180f ? wrapped + 360f : wrapped;
    }

    /// <summary>Angles kept within one turn either way, so a thing that spins for hours doesn't lose precision.</summary>
    public static Vector3 WrapTurns(Vector3 angles) => new(angles.X % 360f, angles.Y % 360f, angles.Z % 360f);
}

/// <summary>A pose with its turn worked out once, for moving points in and out of a model's space.</summary>
public readonly struct Placement
{
    private readonly Matrix4x4 _rotation;
    private readonly Matrix4x4 _inverse;

    public Placement(Pose pose)
    {
        Pose = pose;
        Turned = pose.Turned;
        _rotation = Turned ? pose.Rotation : Matrix4x4.Identity;
        _inverse = Matrix4x4.Transpose(_rotation);
    }

    public Pose Pose { get; }

    public bool Turned { get; }

    public Vector3 ToWorld(Vector3 local) => Turned ? Pose.Origin + Vector3.Transform(local, _rotation) : Pose.Origin + local;

    public Vector3 ToLocal(Vector3 world) => Turned ? Vector3.Transform(world - Pose.Origin, _inverse) : world - Pose.Origin;

    public Vector3 DirectionToWorld(Vector3 local) => Turned ? Vector3.TransformNormal(local, _rotation) : local;

    public Vector3 DirectionToLocal(Vector3 world) => Turned ? Vector3.TransformNormal(world, _inverse) : world;
}
