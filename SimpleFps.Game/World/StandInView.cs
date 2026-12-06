using System;
using System.Collections.Generic;
using Godot;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.World;

/// <summary>
/// Every player but the one at the keyboard, drawn as a plain block the size of their body until
/// models arrive at milestone 6, with a dark band across the front of the head to show which way
/// they face. Hurt, a block flashes; dead, it lies flat and dark until it comes back. Moved part
/// way between ticks, as the camera is. Display only.
/// </summary>
public partial class StandInView : Node3D
{
    private const float FlashSeconds = 0.12f;

    /// <summary>A body lying dead is this tall, as long as a standing one is tall.</summary>
    private const float LyingHeight = 14f;

    private static readonly Color Alive = new(0.95f, 0.55f, 0.2f);
    private static readonly Color DeadColour = new(0.35f, 0.25f, 0.2f);
    private static readonly Color Band = new(0.12f, 0.1f, 0.1f);

    // Unlit, so a block reads the same in a dark corner as in the open, with a fixed light from
    // above to tell its faces apart, and a flash that washes it white.
    private const string BlockShader = """
        shader_type spatial;
        render_mode unshaded, shadows_disabled;

        uniform vec3 colour : source_color;
        uniform float flash = 0.0;

        void fragment() {
            vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
            float shade = 0.55 + 0.45 * max(dot(n, normalize(vec3(0.3, 1.0, 0.2))), 0.0);
            ALBEDO = mix(colour * shade, vec3(1.0), flash);
        }
        """;

    private static Shader? _shader;

    private readonly List<Shown> _shown = new();
    private Simulation _sim = null!;
    private int _local;
    private PlayerState[] _before = Array.Empty<PlayerState>();
    private PlayerState[] _after = Array.Empty<PlayerState>();

    public int Count => _shown.Count;

    public static StandInView Build(Simulation sim, int local)
    {
        var view = new StandInView { Name = "StandIns", _sim = sim, _local = local };
        view.Ticked();
        return view;
    }

    /// <summary>Takes the players as a tick left them. Called after every tick.</summary>
    public void Ticked()
    {
        IReadOnlyList<PlayerState> players = _sim.Players;
        if (_after.Length != players.Count)
        {
            Array.Resize(ref _before, players.Count);
            Array.Resize(ref _after, players.Count);
            for (int i = 0; i < players.Count; i++)
            {
                _after[i] = players[i];
            }
        }

        for (int i = 0; i < players.Count; i++)
        {
            PlayerState now = players[i];

            // Coming back or going through a teleporter is a jump, not a slide.
            bool jumped = now.Spawns != _after[i].Spawns || now.Teleports != _after[i].Teleports;
            _before[i] = jumped ? now : _after[i];
            _after[i] = now;
        }

        while (_shown.Count < players.Count)
        {
            _shown.Add(MakeBlock());
        }

        while (_shown.Count > players.Count)
        {
            _shown[^1].Holder.QueueFree();
            _shown.RemoveAt(_shown.Count - 1);
        }
    }

    public void Handle(GameEvent e)
    {
        if (e.Kind == GameEventKind.Hurt && e.Player < _shown.Count)
        {
            _shown[e.Player] = _shown[e.Player] with { FlashLeft = FlashSeconds };
        }
    }

    public override void _Process(double delta)
    {
        float blend = (float)Engine.GetPhysicsInterpolationFraction();
        for (int i = 0; i < _shown.Count; i++)
        {
            Shown shown = _shown[i];
            shown.Holder.Visible = i != _local;
            if (i == _local)
            {
                continue;
            }

            PlayerState s = _after[i];
            SysVector3 position = SysVector3.Lerp(_before[i].Position, s.Position, blend);
            shown.Holder.Position = MapView.ToGodot(position);
            shown.Holder.RotationDegrees = new Vector3(0, s.Yaw - 90f, 0);

            float flash = Mathf.Max(shown.FlashLeft - (float)delta, 0f);
            _shown[i] = shown with { FlashLeft = flash };
            shown.Body.SetShaderParameter("flash", flash / FlashSeconds);
            shown.Body.SetShaderParameter("colour", s.Dead ? DeadColour : Alive);
            shown.BandMesh.Visible = !s.Dead;

            if (s.Dead)
            {
                // Lying along the way it faced: as long as a standing body is tall, on the floor.
                float length = PlayerHull.StandingTop - PlayerHull.Bottom;
                float width = s.HalfWidth * 2f;
                Place(shown.BodyMesh, new SysVector3(length, width, LyingHeight), PlayerHull.Bottom + (LyingHeight / 2f));
            }
            else
            {
                float height = s.Maxs.Z - s.Mins.Z;
                float width = s.HalfWidth * 2f;
                Place(shown.BodyMesh, new SysVector3(width, width, height), (s.Maxs.Z + s.Mins.Z) / 2f);
                // The holder faces along its own -Z, with +X to its right and +Y up.
                shown.BandMesh.Position = new Vector3(0, s.EyeHeight, -((width / 2f) + 0.5f)) / MapView.MapUnitsPerGodotUnit;
                shown.BandMesh.Scale = new Vector3(width * 0.8f, 6f, 1f) / MapView.MapUnitsPerGodotUnit;
            }
        }
    }

    /// <summary>
    /// Sizes a unit block in map units, along the way it faces (X), across (Y) and up (Z), centred
    /// that high. The holder faces along its own -Z, with +X to its right and +Y up.
    /// </summary>
    private static void Place(MeshInstance3D block, SysVector3 size, float centreHeight)
    {
        block.Position = new Vector3(0, centreHeight, 0) / MapView.MapUnitsPerGodotUnit;
        block.Scale = new Vector3(size.Y, size.Z, size.X) / MapView.MapUnitsPerGodotUnit;
    }

    private Shown MakeBlock()
    {
        _shader ??= new Shader { Code = BlockShader };
        var body = new ShaderMaterial { Shader = _shader };
        body.SetShaderParameter("colour", Alive);
        var band = new ShaderMaterial { Shader = _shader };
        band.SetShaderParameter("colour", Band);

        var holder = new Node3D();
        var bodyMesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One },
            MaterialOverride = body,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var bandMesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = Vector3.One },
            MaterialOverride = band,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        holder.AddChild(bodyMesh);
        holder.AddChild(bandMesh);
        AddChild(holder);
        return new Shown(holder, bodyMesh, body, bandMesh, band, 0f);
    }

    private readonly record struct Shown(Node3D Holder, MeshInstance3D BodyMesh, ShaderMaterial Body, MeshInstance3D BandMesh, ShaderMaterial Band, float FlashLeft);
}
