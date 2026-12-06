using System;
using Godot;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;

namespace SimpleFps.Game.Ui;

/// <summary>
/// A plain HUD: health and armour at the bottom left, the gun and its ammo at the bottom right, a
/// crosshair, and when you die a red wash with word of how to come back (Matthew, 2026-12-07: the
/// view drops, the screen goes red, and after a second a click or a jump brings you back).
/// </summary>
public partial class Hud : CanvasLayer
{
    private const int Margin = 24;
    private const float RedFadeSeconds = 0.5f;
    private const float RedMost = 0.4f;
    private const int LowHealth = 25;

    private readonly Label _health = new();
    private readonly Label _armour = new();
    private readonly Label _gun = new();
    private readonly Crosshair _crosshair = new();
    private readonly ColorRect _red = new() { Color = new Color(0.6f, 0f, 0f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _comeBack = new() { Text = "Click or jump to come back", HorizontalAlignment = HorizontalAlignment.Center };

    private Func<PlayerState?> _player = () => null;
    private float _deadFor;

    /// <summary>Text for the bottom right, such as the gun in hand and its ammo. Empty hides it.</summary>
    public Func<string> GunText { get; set; } = () => "";

    public void Build()
    {
        // Under the map's messages, the tuning panel and the Esc menu.
        Layer = 0;
        Visible = false;

        _red.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_red);

        Style(_health, 34);
        _health.AnchorTop = _health.AnchorBottom = 1f;
        _health.OffsetLeft = Margin;
        _health.OffsetTop = -Margin - 80;
        AddChild(_health);

        Style(_armour, 22);
        _armour.AnchorTop = _armour.AnchorBottom = 1f;
        _armour.OffsetLeft = Margin;
        _armour.OffsetTop = -Margin - 34;
        AddChild(_armour);

        Style(_gun, 26);
        _gun.HorizontalAlignment = HorizontalAlignment.Right;
        _gun.AnchorLeft = _gun.AnchorRight = 1f;
        _gun.AnchorTop = _gun.AnchorBottom = 1f;
        _gun.OffsetLeft = -400;
        _gun.OffsetRight = -Margin;
        _gun.OffsetTop = -Margin - 70;
        AddChild(_gun);

        _crosshair.SetAnchorsPreset(Control.LayoutPreset.Center);
        _crosshair.MouseFilter = Control.MouseFilterEnum.Ignore;
        AddChild(_crosshair);

        Style(_comeBack, 24);
        _comeBack.AnchorLeft = 0f;
        _comeBack.AnchorRight = 1f;
        _comeBack.AnchorTop = _comeBack.AnchorBottom = 0.62f;
        _comeBack.Visible = false;
        AddChild(_comeBack);
    }

    /// <summary>Shows the HUD for the player at this keyboard, or hides it with null.</summary>
    public void Follow(Func<PlayerState?>? player)
    {
        _player = player ?? (() => null);
        Visible = player is not null;
        _deadFor = 0f;
    }

    public override void _Process(double delta)
    {
        if (_player() is not { } s)
        {
            return;
        }

        int health = Math.Max(s.Health, 0);
        _health.Text = $"Health {health}";
        _health.AddThemeColorOverride("font_color", health <= LowHealth ? new Color(1f, 0.35f, 0.3f) : Colors.White);
        _armour.Text = $"Armour {s.Armour}";
        _gun.Text = GunText();

        _deadFor = s.Dead ? _deadFor + (float)delta : 0f;
        _red.Color = _red.Color with { A = RedMost * Mathf.Clamp(_deadFor / RedFadeSeconds, 0f, 1f) };
        _comeBack.Visible = s.Dead && s.DeadTicks >= Vitals.RespawnWaitTicks;
        _crosshair.Visible = !s.Dead;
    }

    private static void Style(Label label, int size)
    {
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        label.AddThemeConstantOverride("outline_size", 6);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
    }

    /// <summary>A small plus with a gap in the middle, so it never hides what it's on.</summary>
    private partial class Crosshair : Control
    {
        private const float Gap = 3f;
        private const float Arm = 7f;
        private static readonly Color Ink = new(1f, 1f, 1f, 0.85f);
        private static readonly Color Edge = new(0f, 0f, 0f, 0.6f);

        public override void _Draw()
        {
            foreach (Vector2 way in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
            {
                DrawLine(way * Gap, way * (Gap + Arm), Edge, 4f);
            }

            foreach (Vector2 way in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
            {
                DrawLine(way * Gap, way * (Gap + Arm), Ink, 2f);
            }
        }
    }
}
