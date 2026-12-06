using System;
using Godot;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Weapons;
using SimpleFps.Game.Player;

namespace SimpleFps.Game.Ui;

/// <summary>
/// A plain HUD: health and armour at the bottom left, the gun and its ammo at the bottom right, a
/// crosshair, and when you die a red wash with word of how to come back (Matthew, 2026-12-07: the
/// view drops, the screen goes red, and after a second a click or a jump brings you back). While a
/// gun comes up, its name and ammo are greyed.
/// </summary>
public partial class Hud : CanvasLayer
{
    private const int Margin = 24;
    private const float RedFadeSeconds = 0.5f;
    private const float RedMost = 0.4f;
    private const int LowHealth = 25;

    /// <summary>How long word of a gun out of ammo stays up, fading over its last half.</summary>
    private const float NoteSeconds = 1.5f;

    private static readonly Color Plain = Colors.White;
    private static readonly Color Low = new(1f, 0.35f, 0.3f);
    private static readonly Color Greyed = new(0.75f, 0.75f, 0.75f, 0.55f);

    private readonly Label _health = new();
    private readonly Label _armour = new();
    private readonly Label _gun = new();
    private readonly Label _ammo = new();
    private readonly Label _note = new();
    private readonly Crosshair _crosshair = new();
    private readonly ColorRect _red = new() { Color = new Color(0.6f, 0f, 0f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _comeBack = new() { Text = "Click or jump to come back", HorizontalAlignment = HorizontalAlignment.Center };

    private Func<PlayerState?> _player = () => null;
    private Arsenal? _arsenal;
    private MoveSettings? _settings;
    private float _deadFor;
    private float _noteFor;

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

        // Mirroring health and armour: the ammo large, the gun's name under it.
        Style(_ammo, 34);
        _ammo.HorizontalAlignment = HorizontalAlignment.Right;
        _ammo.AnchorLeft = _ammo.AnchorRight = 1f;
        _ammo.AnchorTop = _ammo.AnchorBottom = 1f;
        _ammo.OffsetLeft = -400;
        _ammo.OffsetRight = -Margin;
        _ammo.OffsetTop = -Margin - 80;
        AddChild(_ammo);

        Style(_gun, 22);
        _gun.HorizontalAlignment = HorizontalAlignment.Right;
        _gun.AnchorLeft = _gun.AnchorRight = 1f;
        _gun.AnchorTop = _gun.AnchorBottom = 1f;
        _gun.OffsetLeft = -400;
        _gun.OffsetRight = -Margin;
        _gun.OffsetTop = -Margin - 34;
        AddChild(_gun);

        // Above the ammo, word of a gun that can't fire: "Machine gun: no bullets".
        Style(_note, 22);
        _note.HorizontalAlignment = HorizontalAlignment.Right;
        _note.AnchorLeft = _note.AnchorRight = 1f;
        _note.AnchorTop = _note.AnchorBottom = 1f;
        _note.OffsetLeft = -500;
        _note.OffsetRight = -Margin;
        _note.OffsetTop = -Margin - 118;
        _note.AddThemeColorOverride("font_color", Low);
        AddChild(_note);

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
    /// <param name="arsenal">The guns the player's gun and ammo are counted in.</param>
    /// <param name="settings">For whether ammo is endless.</param>
    public void Follow(Func<PlayerState?>? player, Arsenal? arsenal = null, MoveSettings? settings = null)
    {
        _player = player ?? (() => null);
        _arsenal = arsenal;
        _settings = settings;
        Visible = player is not null;
        _deadFor = 0f;
        _noteFor = 0f;
    }

    /// <summary>
    /// The player's gun clicked, out of ammo, from the trigger or its number key: the HUD says
    /// which gun and what it's out of, since the wheel and keys pass over it (Matthew, 2026-12-07).
    /// </summary>
    public void Handle(GameEvent e)
    {
        if (e.Kind != GameEventKind.Empty || e.Player != LocalPlayer.PlayerIndex || _arsenal is null || e.Gun < 0)
        {
            return;
        }

        Gun gun = _arsenal.Guns[e.Gun];
        _note.Text = gun.Ammo >= 0 ? $"{gun.Name}: no {_arsenal.Ammo[gun.Ammo].Name}" : gun.Name;
        _noteFor = NoteSeconds;
    }

    public override void _Process(double delta)
    {
        if (_player() is not { } s)
        {
            return;
        }

        int health = Math.Max(s.Health, 0);
        _health.Text = $"Health {health}";
        _health.AddThemeColorOverride("font_color", health <= LowHealth ? Low : Plain);
        _armour.Text = $"Armour {s.Armour}";
        ShowGun(s);
        _noteFor = Math.Max(_noteFor - (float)delta, 0f);
        _note.Visible = _noteFor > 0f && !s.Dead;
        _note.Modulate = Colors.White with { A = Math.Clamp(_noteFor / (NoteSeconds / 2f), 0f, 1f) };

        _deadFor = s.Dead ? _deadFor + (float)delta : 0f;
        _red.Color = _red.Color with { A = RedMost * Mathf.Clamp(_deadFor / RedFadeSeconds, 0f, 1f) };
        _comeBack.Visible = s.Dead && s.DeadTicks >= Vitals.RespawnWaitTicks;
        _crosshair.Visible = !s.Dead;
    }

    /// <summary>The gun in hand, or the one coming up, greyed until it can fire. Its ammo turns red when there's not enough for a shot.</summary>
    private void ShowGun(in PlayerState s)
    {
        int shown = s.NextGun >= 0 ? s.NextGun : s.Gun;
        if (_arsenal is null || s.Dead || shown < 0)
        {
            _gun.Text = _ammo.Text = "";
            return;
        }

        Gun gun = _arsenal.Guns[shown];
        _gun.Text = gun.Name;
        if (gun.Ammo < 0)
        {
            _ammo.Text = "";
        }
        else
        {
            string kind = _arsenal.Ammo[gun.Ammo].Name;
            int count = s.Ammo[gun.Ammo];
            _ammo.Text = _settings?.EndlessAmmo == true ? $"endless {kind}" : $"{count} {kind}";
            bool empty = _settings?.EndlessAmmo != true && count < gun.AmmoPerShot;
            _ammo.AddThemeColorOverride("font_color", s.Switching ? Greyed : empty ? Low : Plain);
        }

        _gun.AddThemeColorOverride("font_color", s.Switching ? Greyed : Plain);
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
