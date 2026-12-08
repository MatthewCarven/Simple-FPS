using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using SimpleFps.Core;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Game.Ui;

/// <summary>Live sliders for everything about how movement feels, pickups, and every built gun's numbers.</summary>
public partial class TuningPanel : CanvasLayer
{
    private const int PanelWidth = 430;
    private const int Margin = 12;
    private const int LabelWidth = 170;
    private const int ValueWidth = 56;

    private readonly PanelContainer _panel = new();
    private readonly List<Action> _resets = new();
    private readonly MoveSettings _defaults = new();
    private readonly Arsenal _defaultGuns = Arsenal.Load();
    private MoveSettings _settings = null!;

    public bool IsOpen => _panel.Visible;

    /// <param name="options">For the damage numbers switch, which is the player's own, not the server's.</param>
    /// <param name="pickups">What you spawn with and what pickups give, with <paramref name="arsenal"/>'s ammo amounts.</param>
    public void Build(MoveSettings settings, Arsenal arsenal, PlayerOptions options, PickupRules pickups)
    {
        _settings = settings;

        _panel.Visible = false;
        _panel.AnchorLeft = 1f;
        _panel.AnchorRight = 1f;
        _panel.AnchorBottom = 1f;
        _panel.OffsetLeft = -(PanelWidth + Margin);
        _panel.OffsetRight = -Margin;
        _panel.OffsetTop = Margin;
        _panel.OffsetBottom = -Margin;
        AddChild(_panel);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _panel.AddChild(scroll);

        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(rows);

        string group = "";
        foreach (Tunable tunable in MoveSettings.Tunables)
        {
            if (tunable.Group != group)
            {
                group = tunable.Group;
                rows.AddChild(Header(group));
            }

            rows.AddChild(MakeRow(tunable.Label, () => tunable.Get(_settings), v => tunable.Set(_settings, v), tunable.Get(_defaults), tunable.Min, tunable.Max, tunable.Step));
        }

        rows.AddChild(MakeCheck("Allow crouching in mid-air", () => _settings.AllowCrouchJump, on => _settings.AllowCrouchJump = on, _defaults.AllowCrouchJump));
        rows.AddChild(MakeCheck("Push zones as in the original: catch you anywhere", () => _settings.OriginalPushZones, on => _settings.OriginalPushZones = on, _defaults.OriginalPushZones));
        rows.AddChild(MakeCheck("Fall damage", () => _settings.FallDamage, on => _settings.FallDamage = on, _defaults.FallDamage));
        rows.AddChild(MakeCheck("Endless ammo", () => _settings.EndlessAmmo, on => _settings.EndlessAmmo = on, _defaults.EndlessAmmo));
        rows.AddChild(MakeCheck("Show damage numbers", () => options.DamageNumbers, on => options.DamageNumbers = on, new PlayerOptions().DamageNumbers));
        rows.AddChild(MakeCheck("Tick when your shot hits", () => options.HitSound, on => options.HitSound = on, new PlayerOptions().HitSound));

        // Pickups (5c): coming back, health and armour, and how much each gives.
        rows.AddChild(Header("Pickups"));
        rows.AddChild(MakeCheck("Spawn with every gun (testing, from your next spawn)", () => pickups.SpawnWithEveryGun, on => pickups.SpawnWithEveryGun = on, false));
        var pickupDefaults = new Dictionary<string, float>();
        foreach (PickupTunable original in PickupRules.Load().Tunables(_defaultGuns))
        {
            pickupDefaults[original.Key] = original.Get();
        }

        foreach (PickupTunable tunable in pickups.Tunables(arsenal))
        {
            if (tunable.Group != group)
            {
                group = tunable.Group;
                rows.AddChild(Header(group));
            }

            rows.AddChild(MakeRow(tunable.Label, tunable.Get, tunable.Set, pickupDefaults.GetValueOrDefault(tunable.Key, tunable.Get()), tunable.Min, tunable.Max, tunable.Step));
        }

        // Each built gun's own numbers, with slider ranges judged on its defaults.
        foreach (Gun gun in arsenal.Guns)
        {
            if (!gun.Ready || _defaultGuns.Find(gun.Id) is not { } defaults)
            {
                continue;
            }

            rows.AddChild(Header(gun.Name));
            foreach (GunTunable tunable in GunTunable.All)
            {
                if (tunable.ShownFor(defaults))
                {
                    (float min, float max, float step) = tunable.Range(defaults);
                    rows.AddChild(MakeRow(tunable.Label, () => tunable.Get(gun), v => tunable.Set(gun, v), tunable.Get(defaults), min, max, step));
                }
            }
        }

        var reset = new Button { Text = "Reset all to defaults" };
        reset.Pressed += () => _resets.ForEach(r => r());
        rows.AddChild(reset);
    }

    public void Toggle() => _panel.Visible = !_panel.Visible;

    private static string Show(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static Label Header(string text) => new() { Text = text, ThemeTypeVariation = "HeaderSmall" };

    private HBoxContainer MakeRow(string text, Func<float> get, Action<float> set, float original, float min, float max, float step)
    {
        float current = get();
        var label = new Label { Text = text, CustomMinimumSize = new Vector2(LabelWidth, 0) };
        var value = new Label { Text = Show(current), CustomMinimumSize = new Vector2(ValueWidth, 0) };
        var slider = new HSlider
        {
            // The wheel scrolls the panel; it mustn't nudge whichever slider is under the pointer.
            Scrollable = false,
            MinValue = min,
            MaxValue = Math.Max(max, current),
            Step = step,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        slider.SetValueNoSignal(current);
        slider.ValueChanged += v =>
        {
            set((float)v);
            value.Text = Show(get());
        };

        _resets.Add(() =>
        {
            set(original);
            slider.SetValueNoSignal(original);
            value.Text = Show(original);
        });

        var row = new HBoxContainer();
        row.AddChild(label);
        row.AddChild(slider);
        row.AddChild(value);
        return row;
    }

    private CheckBox MakeCheck(string text, Func<bool> get, Action<bool> set, bool original)
    {
        var check = new CheckBox { Text = text, ButtonPressed = get() };
        check.Toggled += on => set(on);
        _resets.Add(() =>
        {
            set(original);
            check.SetPressedNoSignal(original);
        });
        return check;
    }
}
