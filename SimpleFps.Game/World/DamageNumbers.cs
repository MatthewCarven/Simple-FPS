using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using SimpleFps.Core.Combat;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.World;

/// <summary>
/// Hits on other players float up from where they struck as numbers, one for each shot however
/// many pellets landed (Matthew, 2026-12-07), and fade. They stay the same size on screen at any
/// distance and show through walls, so a hit far off still reads. A switch hides them. Display only.
/// </summary>
public partial class DamageNumbers : Node3D
{
    private const float RiseUnits = 36f;
    private const float LifeSeconds = 0.9f;
    private const int FontSize = 48;
    private const float PixelSize = 0.0011f;

    /// <summary>Starts this far above where the hit struck, so a number on a body's front isn't half inside it.</summary>
    private const float StartLift = 6f;

    private static readonly Color Ink = new(1f, 0.88f, 0.35f);
    private static readonly Color Killing = new(1f, 0.4f, 0.3f);

    private readonly List<Floating> _floating = new();
    private int _local;
    private Func<bool> _shown = () => true;

    public static DamageNumbers Build(int local, Func<bool> shown) =>
        new() { Name = "DamageNumbers", _local = local, _shown = shown };

    public void Handle(GameEvent e)
    {
        if (e.Kind == GameEventKind.Died && e.Player != _local && _floating.Count > 0 && _floating[^1].Player == e.Player)
        {
            // The killing shot's number, made just before, turns red.
            _floating[^1].Label.Modulate = Killing;
            return;
        }

        if (e.Kind != GameEventKind.Hurt || e.Player == _local || !_shown())
        {
            return;
        }

        SysVector3 start = e.Point + (SysVector3.UnitZ * StartLift);
        var label = new Label3D
        {
            Text = e.Amount.ToString(CultureInfo.InvariantCulture),
            FontSize = FontSize,
            PixelSize = PixelSize,
            FixedSize = true,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Modulate = Ink,
            OutlineSize = 12,
            OutlineModulate = new Color(0f, 0f, 0f, 0.85f),
            Position = MapView.ToGodot(start),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(label);
        _floating.Add(new Floating(label, start, e.Player, 0f));
    }

    public override void _Process(double delta)
    {
        bool shown = _shown();
        for (int i = _floating.Count - 1; i >= 0; i--)
        {
            Floating f = _floating[i];
            float age = f.Age + (float)delta;
            if (age >= LifeSeconds || !shown)
            {
                f.Label.QueueFree();
                _floating.RemoveAt(i);
                continue;
            }

            // Quick to rise at first, slowing, and fading over the second half.
            float t = age / LifeSeconds;
            float rise = RiseUnits * (1f - ((1f - t) * (1f - t)));
            f.Label.Position = MapView.ToGodot(f.Start + (SysVector3.UnitZ * rise));
            f.Label.Transparency = Mathf.Clamp((t - 0.5f) * 2f, 0f, 1f);
            _floating[i] = f with { Age = age };
        }
    }

    private readonly record struct Floating(Label3D Label, SysVector3 Start, int Player, float Age);
}
