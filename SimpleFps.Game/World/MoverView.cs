using System.Collections.Generic;
using Godot;
using SimpleFps.Core.Objects;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.World;

/// <summary>
/// Puts each wall, door, lift, train and spinning thing where the simulation has it, part way
/// between its last two ticks as the camera is, and hides walls that aren't there. Display only.
/// </summary>
public partial class MoverView : Node
{
    private readonly List<(BrushObject Brush, Node3D Holder)> _shown = new();

    public int Count => _shown.Count;

    public static MoverView Build(MapView view, MapObjects objects)
    {
        var movers = new MoverView { Name = "Movers" };
        foreach (BrushObject brush in objects.Brushes)
        {
            if (view.ModelNode(brush.Model) is { } holder)
            {
                movers._shown.Add((brush, holder));
            }
        }

        movers.Update(1f);
        return movers;
    }

    public override void _Process(double delta) => Update((float)Engine.GetPhysicsInterpolationFraction());

    /// <summary>A pose in map units as a Godot transform. The model's own space turns with it.</summary>
    public static Transform3D ToGodot(Pose pose)
    {
        var placement = new Placement(pose);
        var basis = new Basis(
            MapView.ToGodotDirection(placement.DirectionToWorld(SysVector3.UnitX)),
            MapView.ToGodotDirection(placement.DirectionToWorld(SysVector3.UnitZ)),
            MapView.ToGodotDirection(placement.DirectionToWorld(-SysVector3.UnitY)));
        return new Transform3D(basis, MapView.ToGodot(pose.Origin));
    }

    private void Update(float blend)
    {
        foreach ((BrushObject brush, Node3D holder) in _shown)
        {
            holder.Visible = brush.Present;
            if (brush.Present)
            {
                holder.Transform = ToGodot(Pose.Between(brush.Previous, brush.Pose, blend));
            }
        }
    }
}
