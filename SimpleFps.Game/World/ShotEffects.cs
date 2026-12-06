using System;
using System.Collections.Generic;
using Godot;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Combat;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Weapons;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.World;

/// <summary>
/// What shots look like, drawn after each tick from the simulation's shot lines and events: a fast
/// streak for each bullet, the slug's straight beam fading, a puff where every pellet or bullet lands
/// (red on a body) with a mark left on the wall, and a brief light at the muzzle, casting no shadow.
/// Shotgun pellets draw nothing in the air (Matthew, 2026-12-07). There's no gun on screen yet, so
/// trails start where a gun held at the hip would be, a little ahead, right and down of the eye.
/// Display only: nothing here touches the simulation.
/// </summary>
public partial class ShotEffects : Node3D
{
    // Sizes are map units, as the simulation's, turned into Godot's as they're placed.
    private const float TracerSpeed = 7000f;
    private const float TracerLength = 90f;
    private const float TracerRadius = 0.45f;
    private const float BeamSeconds = 0.9f;
    private const float BeamRadius = 1.1f;
    private const float PuffSeconds = 0.3f;
    private const float PuffSize = 9f;
    private const float BodyPuffSize = 14f;
    private const float MarkSize = 5f;
    private const float MarkDepth = 6f;
    private const float MarkSeconds = 12f;
    private const float MarkFadeSeconds = 3f;
    private const int MostMarks = 160;
    private const float FlashSeconds = 0.07f;
    private const float FlashRange = 260f;
    private const float FlashEnergy = 2.5f;

    /// <summary>Where a gun would sit from the eye: ahead, to the right and down.</summary>
    private const float MuzzleAhead = 14f;

    private const float MuzzleRight = 5f;
    private const float MuzzleDown = 6f;

    /// <summary>Puffs and marks sit this far off the wall, so they don't flicker into it.</summary>
    private const float OffWall = 1.5f;

    private static readonly Color TracerColour = new(1f, 0.85f, 0.5f);
    private static readonly Color BeamColour = new(0.8f, 0.9f, 1f);
    private static readonly Color DustColour = new(0.75f, 0.7f, 0.62f, 0.8f);
    private static readonly Color BodyColour = new(0.75f, 0.05f, 0.05f, 0.85f);
    private static readonly Color FlashColour = new(1f, 0.8f, 0.5f);
    private static readonly Color MarkColour = new(0.06f, 0.05f, 0.045f, 0.9f);

    private readonly List<Tracer> _tracers = new();
    private readonly List<Fading> _beams = new();
    private readonly List<Fading> _puffs = new();
    private readonly Queue<Mark> _marks = new();
    private readonly Dictionary<int, Flash> _flashes = new();
    private Simulation _sim = null!;
    private CylinderMesh _cylinder = null!;
    private QuadMesh _quad = null!;
    private StandardMaterial3D _tracerLook = null!;
    private StandardMaterial3D _beamLook = null!;
    private StandardMaterial3D _dustLook = null!;
    private StandardMaterial3D _bodyLook = null!;
    private Texture2D _markTexture = null!;

    /// <summary>Marks on the walls now, for the smoke test and the log.</summary>
    public int MarkCount => _marks.Count;

    public static ShotEffects Build(Simulation sim)
    {
        var effects = new ShotEffects { Name = "ShotEffects", _sim = sim };
        Texture2D soft = SoftDisc(32, Colors.White);
        effects._cylinder = new CylinderMesh { TopRadius = 1f, BottomRadius = 1f, Height = 1f, RadialSegments = 6, Rings = 1, CapTop = false, CapBottom = false };
        effects._quad = new QuadMesh { Size = Vector2.One };
        effects._tracerLook = Glowing(TracerColour);
        effects._beamLook = Glowing(BeamColour);
        effects._dustLook = Puff(DustColour, soft);
        effects._bodyLook = Puff(BodyColour, soft);
        effects._markTexture = SoftDisc(16, MarkColour);
        return effects;
    }

    /// <summary>Draws what the tick just done fired.</summary>
    public void Ticked()
    {
        foreach (GameEvent e in _sim.Events)
        {
            if (e.Kind == GameEventKind.Fired && e.Player < _sim.Players.Count)
            {
                LightMuzzle(e.Player, Muzzle(_sim.Players[e.Player], e.Point));
            }
            else if (e.Kind == GameEventKind.Hurt && e.Cause == DamageCause.Gun && e.Gun >= 0 && _sim.Arsenal.Guns[e.Gun].PassThrough)
            {
                // A slug's line ends at the wall, so the bodies it went through puff from their hurt.
                AddPuff(e.Point, _bodyLook, BodyPuffSize);
            }
        }

        foreach (ShotLine line in _sim.Shots)
        {
            if (line.Shooter >= _sim.Players.Count)
            {
                continue;
            }

            Gun gun = _sim.Arsenal.Guns[line.Gun];
            SysVector3 muzzle = Muzzle(_sim.Players[line.Shooter], line.From);
            switch (gun.Trail)
            {
                case ShotTrail.Tracer:
                    AddTracer(muzzle, line.To);
                    break;

                case ShotTrail.Beam:
                    AddBeam(muzzle, line.To);
                    break;
            }

            if (line.Target >= 0)
            {
                AddPuff(line.To, _bodyLook, BodyPuffSize);
            }
            else if (line.HitWall && (line.Surface & SurfaceFlags.Sky) == 0)
            {
                SysVector3 at = line.To + (line.Normal * OffWall);
                AddPuff(at, _dustLook, PuffSize);

                // Moving things carry no marks, which would hang in the air once they'd moved.
                if (line.Model == 0)
                {
                    AddMark(line.To, line.Normal);
                }
            }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        for (int i = _tracers.Count - 1; i >= 0; i--)
        {
            Tracer t = _tracers[i] with { Age = _tracers[i].Age + dt };
            float travelled = t.Age * TracerSpeed;
            float tail = travelled - TracerLength;
            if (tail >= t.Distance)
            {
                t.Mesh.QueueFree();
                _tracers.RemoveAt(i);
                continue;
            }

            SysVector3 way = (t.To - t.From) / MathF.Max(t.Distance, 1e-3f);
            SysVector3 back = t.From + (way * Math.Clamp(tail, 0f, t.Distance));
            SysVector3 front = t.From + (way * Math.Clamp(travelled, 0f, t.Distance));
            t.Mesh.Transform = Along(back, front, TracerRadius);
            _tracers[i] = t;
        }

        for (int i = _beams.Count - 1; i >= 0; i--)
        {
            Fading b = _beams[i] with { Age = _beams[i].Age + dt };
            float t = b.Age / BeamSeconds;
            if (t >= 1f)
            {
                b.Node.QueueFree();
                _beams.RemoveAt(i);
                continue;
            }

            b.Node.Transparency = t * t;
            b.Node.Transform = Along(b.From, b.To, BeamRadius * (1f + t));
            _beams[i] = b;
        }

        for (int i = _puffs.Count - 1; i >= 0; i--)
        {
            Fading p = _puffs[i] with { Age = _puffs[i].Age + dt };
            float t = p.Age / PuffSeconds;
            if (t >= 1f)
            {
                p.Node.QueueFree();
                _puffs.RemoveAt(i);
                continue;
            }

            p.Node.Transparency = 0.2f + (0.8f * t);
            p.Node.Scale = Vector3.One * (p.Size * (0.4f + (0.6f * MathF.Sqrt(t))) / MapView.MapUnitsPerGodotUnit);
            _puffs[i] = p;
        }

        foreach (Mark m in _marks)
        {
            m.Age += dt;
            m.Decal.Modulate = Colors.White with { A = Math.Clamp((MarkSeconds - m.Age) / MarkFadeSeconds, 0f, 1f) };
        }

        while (_marks.Count > 0 && _marks.Peek().Age >= MarkSeconds)
        {
            _marks.Dequeue().Decal.QueueFree();
        }

        foreach ((int player, Flash flash) in _flashes)
        {
            flash.Age += dt;
            float left = 1f - (flash.Age / FlashSeconds);
            flash.Light.Visible = left > 0f;
            flash.Light.LightEnergy = FlashEnergy * MathF.Max(left, 0f);
        }
    }

    /// <summary>Where a shooter's gun would be, from their eye and the way they face.</summary>
    private static SysVector3 Muzzle(in PlayerState s, SysVector3 eye)
    {
        var aim = new MoveCommand(s.Yaw, s.Pitch, 0, 0);
        SysVector3 forward = aim.Look;
        SysVector3 right = aim.FlatRight;
        SysVector3 up = SysVector3.Cross(right, forward);
        return eye + (forward * MuzzleAhead) + (right * MuzzleRight) - (up * MuzzleDown);
    }

    private void AddTracer(SysVector3 from, SysVector3 to)
    {
        float distance = SysVector3.Distance(from, to);
        if (distance < 1f)
        {
            return;
        }

        var mesh = new MeshInstance3D { Mesh = _cylinder, MaterialOverride = _tracerLook, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        mesh.Transform = Along(from, from, TracerRadius);
        AddChild(mesh);
        _tracers.Add(new Tracer(mesh, from, to, distance, 0f));
    }

    private void AddBeam(SysVector3 from, SysVector3 to)
    {
        var mesh = new MeshInstance3D { Mesh = _cylinder, MaterialOverride = _beamLook, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        mesh.Transform = Along(from, to, BeamRadius);
        AddChild(mesh);
        _beams.Add(new Fading(mesh, from, to, 0f, 0f));
    }

    private void AddPuff(SysVector3 at, StandardMaterial3D look, float size)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = _quad,
            MaterialOverride = look,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = MapView.ToGodot(at),
            Scale = Vector3.One * (size * 0.4f / MapView.MapUnitsPerGodotUnit),
        };
        AddChild(mesh);
        _puffs.Add(new Fading(mesh, at, at, size, 0f));
    }

    /// <summary>A dark smudge pressed onto the wall, facing out along its normal. The oldest go first.</summary>
    private void AddMark(SysVector3 at, SysVector3 normal)
    {
        if (_marks.Count >= MostMarks)
        {
            _marks.Dequeue().Decal.QueueFree();
        }

        Vector3 y = MapView.ToGodotDirection(normal).Normalized();
        Vector3 side = Mathf.Abs(y.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 x = y.Cross(side).Normalized();
        Vector3 z = x.Cross(y);
        float size = MarkSize / MapView.MapUnitsPerGodotUnit;
        var decal = new Decal
        {
            TextureAlbedo = _markTexture,
            Size = new Vector3(size, MarkDepth / MapView.MapUnitsPerGodotUnit, size),
            Modulate = Colors.White,
            AlbedoMix = 1f,
            NormalFade = 0.5f,
            Transform = new Transform3D(new Basis(x, y, z), MapView.ToGodot(at)),
        };
        AddChild(decal);
        _marks.Enqueue(new Mark(decal));
    }

    private void LightMuzzle(int player, SysVector3 at)
    {
        if (!_flashes.TryGetValue(player, out Flash? flash))
        {
            var light = new OmniLight3D
            {
                LightColor = FlashColour,
                OmniRange = FlashRange / MapView.MapUnitsPerGodotUnit,
                ShadowEnabled = false,
                Visible = false,
            };
            AddChild(light);
            flash = new Flash(light);
            _flashes[player] = flash;
        }

        flash.Age = 0f;
        flash.Light.Position = MapView.ToGodot(at);
        flash.Light.LightEnergy = FlashEnergy;
        flash.Light.Visible = true;
    }

    /// <summary>A unit cylinder stretched from one point to another, so wide.</summary>
    private static Transform3D Along(SysVector3 from, SysVector3 to, float radius)
    {
        Vector3 a = MapView.ToGodot(from);
        Vector3 b = MapView.ToGodot(to);
        Vector3 axis = b - a;
        float length = axis.Length();
        Vector3 y = length > 1e-6f ? axis / length : Vector3.Up;
        Vector3 side = Mathf.Abs(y.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 x = y.Cross(side).Normalized();
        Vector3 z = x.Cross(y);
        float r = radius / MapView.MapUnitsPerGodotUnit;
        return new Transform3D(new Basis(x * r, y * MathF.Max(length, 1e-4f), z * r), (a + b) / 2f);
    }

    private static StandardMaterial3D Glowing(Color colour) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        AlbedoColor = colour,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    private static StandardMaterial3D Puff(Color colour, Texture2D soft) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
        BillboardKeepScale = true,
        AlbedoColor = colour,
        AlbedoTexture = soft,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>A round blot of one colour, solid in the middle and soft at the edge.</summary>
    private static Texture2D SoftDisc(int size, Color colour)
    {
        Image image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        float middle = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt(((x - middle) * (x - middle)) + ((y - middle) * (y - middle))) / middle;
                float alpha = Math.Clamp((1f - d) * 2.5f, 0f, 1f);
                image.SetPixel(x, y, colour with { A = colour.A * alpha * alpha });
            }
        }

        return ImageTexture.CreateFromImage(image);
    }

    private readonly record struct Tracer(MeshInstance3D Mesh, SysVector3 From, SysVector3 To, float Distance, float Age);

    private readonly record struct Fading(MeshInstance3D Node, SysVector3 From, SysVector3 To, float Size, float Age);

    private sealed class Mark(Decal decal)
    {
        public Decal Decal { get; } = decal;

        public float Age { get; set; }
    }

    private sealed class Flash(OmniLight3D light)
    {
        public OmniLight3D Light { get; } = light;

        public float Age { get; set; }
    }
}
