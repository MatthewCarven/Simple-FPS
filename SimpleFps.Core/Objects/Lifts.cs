using System.Numerics;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Collision;
using SimpleFps.Core.Movement;

namespace SimpleFps.Core.Objects;

public enum LiftState
{
    Low,
    Rising,
    High,
    Lowering,

    /// <summary>A named lift waits at the top until it's first used, then works as any other.</summary>
    Held,
}

/// <summary>
/// <c>func_plat</c>: a lift. It rests at the bottom and calls itself up when someone steps on it,
/// then goes back down 3 seconds after reaching the top, or a second after the last person on it
/// steps off. It travels its model's height less <c>lip</c> (8 if unset), or <c>height</c> if
/// given, at <c>speed</c> (200 if unset), speeding up and slowing down at <c>accel</c> and
/// <c>decel</c>. A named lift starts at the top and only comes down when used. Something in the
/// way sends it back the way it came.
/// </summary>
/// <remarks>
/// Its <c>accel</c> and <c>decel</c> are read as the original read them: a tenth of a unit a tick
/// squared at its ten ticks a second, which is ten times the number in units a second squared.
/// So the many lifts that say 500 get going at once, and one that says nothing takes 0.4 seconds.
/// </remarks>
public sealed class Plat : Mover
{
    private const int LowTrigger = 1;
    private const float FieldInset = 25f;
    private const float FieldAbove = 8f;
    private const float TopWait = 3f;
    private const float StepOffWait = 1f;

    private readonly Pose _low;
    private readonly float _accel;
    private readonly float _decel;
    private int _descents;

    internal Plat(int entity, BspEntity fields, int model, IBrushModels models)
        : base(entity, fields, model, models)
    {
        float lip = fields.GetFloat("lip") is { } l and not 0 ? l : 8f;
        Height = fields.GetFloat("height") is { } h and not 0 ? h : Size.Z - lip;
        _low = Built with { Origin = Built.Origin - (Vector3.UnitZ * Height) };
        Speed = fields.GetFloat("speed") is { } s and > 0 ? s : 200f;
        _accel = fields.GetFloat("accel") is { } a and > 0 ? a * 10f : 500f;
        _decel = fields.GetFloat("decel") is { } d and > 0 ? d * 10f : 500f;
        Sounds = MoverSounds.Lift;

        // The space that calls it: over its top, inset from its edges, from its top at the bottom
        // of its travel to just above its top at the top.
        Vector3 min = Built.Origin + LocalMin + new Vector3(FieldInset, FieldInset, 0);
        Vector3 max = Built.Origin + LocalMax - new Vector3(FieldInset, FieldInset, 0);
        Vector3 centre = Built.Origin + ((LocalMin + LocalMax) / 2f);
        if (max.X <= min.X)
        {
            min.X = centre.X;
            max.X = centre.X + 1f;
        }

        if (max.Y <= min.Y)
        {
            min.Y = centre.Y;
            max.Y = centre.Y + 1f;
        }

        max.Z = Built.Origin.Z + LocalMax.Z + FieldAbove;
        min.Z = max.Z - (Height + lip);
        if ((EntityKeys.Flags(fields) & LowTrigger) != 0)
        {
            max.Z = min.Z + FieldAbove;
        }

        Field = new Box(min, max);

        if (TargetName is null)
        {
            State = LiftState.Low;
            Place(_low);
        }
        else
        {
            State = LiftState.Held;
        }
    }

    public LiftState State { get; private set; }

    public float Height { get; }

    public float Speed { get; }

    /// <summary>Where standing calls it. It stays put while the lift moves.</summary>
    public Box Field { get; }

    internal override void Use(MapObjects map, int activator)
    {
        if (State == LiftState.Held)
        {
            Lower(map);
        }
    }

    /// <summary>Someone is standing where it's called from.</summary>
    internal void StoodOn(MapObjects map)
    {
        if (State == LiftState.Low)
        {
            Raise(map);
        }
        else if (State == LiftState.High)
        {
            LowerLater(map, StepOffWait);
        }
    }

    private protected override void Arrived(MapObjects map)
    {
        if (State == LiftState.Rising)
        {
            State = LiftState.High;
            LowerLater(map, TopWait);
        }
        else if (State == LiftState.Lowering)
        {
            State = LiftState.Low;
        }
    }

    private protected override void WhenBlocked(MapObjects map, int player)
    {
        if (State == LiftState.Rising)
        {
            Lower(map);
        }
        else if (State == LiftState.Lowering)
        {
            Raise(map);
        }
    }

    private void Raise(MapObjects map)
    {
        _descents++;
        State = LiftState.Rising;
        Go(map, Built, Speed, _accel, _decel);
    }

    private void Lower(MapObjects map)
    {
        _descents++;
        State = LiftState.Lowering;
        Go(map, _low, Speed, _accel, _decel);
    }

    private void LowerLater(MapObjects map, float seconds)
    {
        int descent = ++_descents;
        map.Schedule(EntityKeys.Ticks(seconds), () =>
        {
            if (descent == _descents && State == LiftState.High && !Removed)
            {
                Lower(map);
            }
        });
    }
}

/// <summary>Where standing calls a lift: over its top, from the bottom of its travel to the top.</summary>
internal sealed class PlatField : TouchObject
{
    private readonly Plat _plat;

    public PlatField(Plat plat)
        : base(plat.Entity, plat.Fields, plat.Field)
    {
        _plat = plat;
    }

    internal override bool Touchable => !_plat.Removed;

    internal override void Touch(MapObjects map, int player, ref PlayerState s, in PlayerState before, in MoveCommand cmd, MoveSettings settings) =>
        _plat.StoodOn(map);
}
