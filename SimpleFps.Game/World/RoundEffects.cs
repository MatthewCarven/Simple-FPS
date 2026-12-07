using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SimpleFps.Core.Bsp;
using SimpleFps.Core.Movement;
using SimpleFps.Core.Weapons;
using SysVector3 = System.Numerics.Vector3;

namespace SimpleFps.Game.World;

/// <summary>
/// What flying rounds and blasts look like (5b), drawn from the simulation's rounds and impacts
/// after each tick and moved part way between ticks, as the camera is. Each round carries the small
/// light its gun's data asks for, casting no shadow. A rocket trails smoke; a bolt is a glowing
/// streak in its light's colour that sparks where it stops; a grenade is a small dark ball trailing
/// faint smoke while it flies; the big blast's ball is a big throbbing glow in its light's colour,
/// with a crackling line to everyone it's draining, and a brief one to everyone its flash strikes
/// as it bursts. A blast is a quick fiery ball with a bright flash and leaves a
/// scorch on the wall or floor. There's no gun on screen yet, so
/// a round is drawn leaving from where a gun at the hip would be and closes onto its true line,
/// the eye's, within a tenth of a second. Display only: nothing here touches the simulation.
/// </summary>
public partial class RoundEffects : Node3D
{
    // Sizes are map units, as the simulation's, turned into Godot's as they're placed.
    private const float RoundLightEnergy = 1.6f;
    private const float BlastLightEnergy = 5f;
    private const float LeaveMuzzleSeconds = 0.1f;
    private const float RocketLength = 16f;
    private const float RocketRadius = 1.8f;
    private const int SmokeEveryTicks = 2;
    private const float SmokeSeconds = 0.8f;
    private const float SmokeSize = 7f;
    private const float SmokeGrowth = 3f;
    private const float BlastSeconds = 0.4f;
    private const float BoltLength = 12f;
    private const float BoltRadius = 2.2f;
    private const int GrenadeSmokeEveryTicks = 3;
    private const float GrenadeSmokeSize = 4f;

    /// <summary>A grenade slower than this, rolling or at rest, trails no smoke.</summary>
    private const float GrenadeSmokeSpeed = 100f;

    private const float BallRadius = 10f;
    private const float BallCoreShare = 0.45f;
    private const float BallGlowFade = 0.45f;

    /// <summary>The big blast's ball swells and shrinks by this share of its size, this many times a second.</summary>
    private const float BallThrob = 0.12f;

    private const float BallThrobsPerSecond = 1.5f;

    private const float TendrilRadius = 0.7f;
    private const float FlashTendrilRadius = 1.5f;
    private const float FlashTendrilSeconds = 0.35f;

    /// <summary>A tendril's middle wanders off its straight line by up to this share of its length, anew each frame, so it crackles.</summary>
    private const float TendrilWander = 0.08f;

    private const float SparkSeconds = 0.15f;
    private const float SparkSize = 10f;
    private const float SparkLightEnergy = 2f;

    /// <summary>A blast's ball grows to this share of its reach.</summary>
    private const float BlastBallShare = 0.45f;

    private const float ScorchSize = 44f;
    private const float ScorchDepth = 16f;
    private const float ScorchSeconds = 20f;
    private const float ScorchFadeSeconds = 4f;
    private const int MostScorches = 40;

    /// <summary>Where a gun would sit from the eye: ahead, to the right and down, as <see cref="ShotEffects"/> has it.</summary>
    private const float MuzzleAhead = 14f;

    private const float MuzzleRight = 5f;
    private const float MuzzleDown = 6f;

    private static readonly Color RocketColour = new(1f, 0.85f, 0.6f);
    private static readonly Color SmokeColour = new(0.55f, 0.53f, 0.5f, 0.45f);
    private static readonly Color BlastCore = new(1f, 0.9f, 0.65f);
    private static readonly Color GrenadeColour = new(0.16f, 0.18f, 0.14f);
    private static readonly Color ScorchColour = new(0.04f, 0.035f, 0.03f, 0.85f);

    private readonly Dictionary<int, Flying> _flying = new();
    private readonly List<Fading> _smoke = new();
    private readonly List<Fading> _blasts = new();
    private readonly Queue<Scorch> _scorches = new();
    private readonly List<Tendril> _drains = new();
    private readonly List<FlashTendril> _flashes = new();
    private readonly List<MeshInstance3D> _segments = new();
    private readonly Random _crackle = new();
    private Simulation _sim = null!;
    private readonly Dictionary<int, StandardMaterial3D> _glowLooks = new();
    private CylinderMesh _segment = null!;
    private CapsuleMesh _rocket = null!;
    private CapsuleMesh _bolt = null!;
    private StandardMaterial3D _grenadeLook = null!;
    private QuadMesh _quad = null!;
    private SphereMesh _ball = null!;
    private StandardMaterial3D _rocketLook = null!;
    private StandardMaterial3D _smokeLook = null!;
    private Texture2D _scorchTexture = null!;
    private int _tick;

    /// <summary>Rounds drawn now, for the smoke test and the log.</summary>
    public int FlyingCount => _flying.Count;

    /// <summary>Blasts drawn since this was built, for the smoke test and the log.</summary>
    public int BlastCount { get; private set; }

    /// <summary>Sparks drawn since this was built, where rounds that don't blast stopped.</summary>
    public int SparkCount { get; private set; }

    /// <summary>Scorches on the walls now.</summary>
    public int ScorchCount => _scorches.Count;

    /// <summary>The big blast's tendrils drawn since this was built, a tick each, for the log.</summary>
    public int TendrilCount { get; private set; }

    public static RoundEffects Build(Simulation sim)
    {
        var effects = new RoundEffects { Name = "RoundEffects", _sim = sim };
        effects._rocket = new CapsuleMesh { Radius = 1f, Height = RocketLength / RocketRadius, RadialSegments = 8, Rings = 2 };
        effects._bolt = new CapsuleMesh { Radius = 1f, Height = BoltLength / BoltRadius, RadialSegments = 8, Rings = 2 };
        effects._grenadeLook = new StandardMaterial3D { AlbedoColor = GrenadeColour, Roughness = 0.6f };
        effects._quad = new QuadMesh { Size = Vector2.One };
        effects._ball = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 16, Rings = 8 };
        effects._segment = new CylinderMesh { TopRadius = 1f, BottomRadius = 1f, Height = 1f, RadialSegments = 6, Rings = 1 };
        effects._rocketLook = Glowing(RocketColour);
        effects._smokeLook = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            BillboardKeepScale = true,
            AlbedoColor = SmokeColour,
            AlbedoTexture = SoftDisc(32, Colors.White),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        effects._scorchTexture = SoftDisc(32, ScorchColour);
        return effects;
    }

    /// <summary>Takes the rounds and impacts of the tick just done.</summary>
    public void Ticked()
    {
        _tick++;
        foreach (Round round in _sim.Rounds)
        {
            Gun gun = _sim.Arsenal.Guns[round.Gun];
            if (!_flying.TryGetValue(round.Id, out Flying? flying))
            {
                flying = Launch(round, gun);
                _flying[round.Id] = flying;
            }

            flying.Before = flying.After;
            flying.After = round.Position;
            flying.Way = round.Velocity;
            flying.Seen = _tick;
            if (gun.Behaviour == GunBehaviour.Rocket && round.Ticks % SmokeEveryTicks == 0)
            {
                AddSmoke(flying.Before, SmokeSize);
            }
            else if (gun.Falls && round.Ticks % GrenadeSmokeEveryTicks == 0 && round.Velocity.LengthSquared() > GrenadeSmokeSpeed * GrenadeSmokeSpeed)
            {
                AddSmoke(flying.Before, GrenadeSmokeSize);
            }
        }

        foreach (int gone in _flying.Where(f => f.Value.Seen != _tick).Select(f => f.Key).ToList())
        {
            _flying[gone].Node.QueueFree();
            _flying.Remove(gone);
        }

        foreach (Impact impact in _sim.Impacts)
        {
            Gun gun = _sim.Arsenal.Guns[impact.Gun];
            if (impact.Blast)
            {
                AddBlast(impact, gun);
            }
            else
            {
                AddSpark(impact, gun);
            }
        }

        _drains.Clear();
        foreach (Tendril tendril in _sim.Tendrils)
        {
            TendrilCount++;
            if (tendril.Flash)
            {
                _flashes.Add(new FlashTendril(tendril, 0f));
            }
            else
            {
                _drains.Add(tendril);
            }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        float blend = (float)Engine.GetPhysicsInterpolationFraction();
        foreach (Flying flying in _flying.Values)
        {
            flying.Age += dt;
            SysVector3 at = SysVector3.Lerp(flying.Before, flying.After, blend);
            float leaving = MathF.Max(0f, 1f - (flying.Age / LeaveMuzzleSeconds));
            flying.Node.Position = MapView.ToGodot(at + (flying.FromMuzzle * leaving));
            if (flying.Body is { } body && flying.Radius > 0f && flying.Way.LengthSquared() > 1e-6f)
            {
                body.Basis = Along(flying.Way, flying.Radius);
            }
            else if (flying.Body is { } ball && flying.Throb > 0f)
            {
                float swell = 1f + (BallThrob * MathF.Sin(flying.Age * BallThrobsPerSecond * MathF.Tau));
                ball.Scale = Vector3.One * (flying.Throb * swell);
            }
        }

        // The drain's tendrils leave the ball where it's drawn now; the flash's stay where it burst, thinning as they fade.
        int used = 0;
        foreach (Tendril tendril in _drains)
        {
            Vector3 from = _flying.TryGetValue(tendril.Round, out Flying? source) ? source.Node.Position : MapView.ToGodot(tendril.From);
            DrawTendril(ref used, tendril.Gun, from, MapView.ToGodot(tendril.To), TendrilRadius, 0f);
        }

        for (int i = _flashes.Count - 1; i >= 0; i--)
        {
            FlashTendril f = _flashes[i] with { Age = _flashes[i].Age + dt };
            float t = f.Age / FlashTendrilSeconds;
            if (t >= 1f)
            {
                _flashes.RemoveAt(i);
                continue;
            }

            _flashes[i] = f;
            DrawTendril(ref used, f.Tendril.Gun, MapView.ToGodot(f.Tendril.From), MapView.ToGodot(f.Tendril.To), FlashTendrilRadius * (1f - t), t);
        }

        for (int i = used; i < _segments.Count; i++)
        {
            _segments[i].Visible = false;
        }

        for (int i = _smoke.Count - 1; i >= 0; i--)
        {
            Fading s = _smoke[i] with { Age = _smoke[i].Age + dt };
            float t = s.Age / SmokeSeconds;
            if (t >= 1f)
            {
                s.Node.QueueFree();
                _smoke.RemoveAt(i);
                continue;
            }

            s.Node.Transparency = t;
            s.Node.Scale = Vector3.One * (s.Size * (1f + (SmokeGrowth * MathF.Sqrt(t))) / MapView.MapUnitsPerGodotUnit);
            _smoke[i] = s;
        }

        for (int i = _blasts.Count - 1; i >= 0; i--)
        {
            Fading b = _blasts[i] with { Age = _blasts[i].Age + dt };
            float t = b.Age / b.Seconds;
            float lit = b.Light is not null && b.LightSeconds > 0f ? 1f - (b.Age / b.LightSeconds) : 0f;
            if (t >= 1f && lit <= 0f)
            {
                b.Node.QueueFree();
                b.Light?.QueueFree();
                _blasts.RemoveAt(i);
                continue;
            }

            b.Node.Visible = t < 1f;
            b.Node.Transparency = t * t;
            b.Node.Scale = Vector3.One * (b.Size * (0.25f + (0.75f * MathF.Sqrt(MathF.Min(t, 1f)))) / MapView.MapUnitsPerGodotUnit);
            if (b.Light is { } flash)
            {
                flash.Visible = lit > 0f;
                flash.LightEnergy = b.Energy * MathF.Max(lit, 0f) * MathF.Max(lit, 0f);
            }

            _blasts[i] = b;
        }

        foreach (Scorch s in _scorches)
        {
            s.Age += dt;
            s.Decal.Modulate = Colors.White with { A = Math.Clamp((ScorchSeconds - s.Age) / ScorchFadeSeconds, 0f, 1f) };
        }

        while (_scorches.Count > 0 && _scorches.Peek().Age >= ScorchSeconds)
        {
            _scorches.Dequeue().Decal.QueueFree();
        }
    }

    /// <summary>A round's body and light, set off from where the shooter's gun would be.</summary>
    private Flying Launch(in Round round, Gun gun)
    {
        var node = new Node3D();
        AddChild(node);
        (Mesh? mesh, Material? look, float radius) = gun.Behaviour switch
        {
            GunBehaviour.Rocket => ((Mesh?)_rocket, (Material?)_rocketLook, RocketRadius),
            GunBehaviour.Bolt => (_bolt, GlowLook(gun), BoltRadius),
            GunBehaviour.Grenade => (_ball, _grenadeLook, 0f),
            GunBehaviour.Ball => (_ball, GlowLook(gun), 0f),
            _ => (null, null, 0f),
        };
        MeshInstance3D? body = null;
        float throb = 0f;
        if (mesh is not null)
        {
            body = new MeshInstance3D { Mesh = mesh, MaterialOverride = look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            if (gun.Falls)
            {
                body.Scale = Vector3.One * (Simulation.GrenadeRadius / MapView.MapUnitsPerGodotUnit);
            }
            else if (gun.Behaviour == GunBehaviour.Ball)
            {
                // A soft glow round a paler, brighter core, swelling and shrinking as it goes.
                throb = BallRadius / MapView.MapUnitsPerGodotUnit;
                body.Scale = Vector3.One * throb;
                body.Transparency = BallGlowFade;
                Color colour = gun.RoundLight is { } tint ? ToColour(tint.Colour) : Colors.White;
                body.AddChild(new MeshInstance3D
                {
                    Mesh = _ball,
                    MaterialOverride = Glowing(colour.Lerp(Colors.White, 0.7f)),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Scale = Vector3.One * BallCoreShare,
                });
            }

            node.AddChild(body);
        }

        if (gun.RoundLight is { } light)
        {
            node.AddChild(new OmniLight3D
            {
                LightColor = ToColour(light.Colour),
                OmniRange = light.Reach / MapView.MapUnitsPerGodotUnit,
                LightEnergy = RoundLightEnergy,
                ShadowEnabled = false,
            });
        }

        SysVector3 muzzle = round.From;
        if (round.Shooter < _sim.Players.Count)
        {
            PlayerState s = _sim.Players[round.Shooter];
            var aim = new MoveCommand(s.Yaw, s.Pitch, 0, 0);
            SysVector3 up = SysVector3.Cross(aim.FlatRight, aim.Look);
            muzzle = round.From + (aim.Look * MuzzleAhead) + (aim.FlatRight * MuzzleRight) - (up * MuzzleDown);
        }

        // The round's own line starts at the eye, a tick back from where it is now.
        return new Flying(node, body) { Before = round.From, After = round.From, FromMuzzle = muzzle - round.From, Way = round.Velocity, Radius = radius, Throb = throb };
    }

    private void AddSmoke(SysVector3 at, float size)
    {
        var mesh = new MeshInstance3D
        {
            Mesh = _quad,
            MaterialOverride = _smokeLook,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = MapView.ToGodot(at),
            Scale = Vector3.One * (size / MapView.MapUnitsPerGodotUnit),
        };
        AddChild(mesh);
        _smoke.Add(new Fading(mesh, null, size, 0f, SmokeSeconds, 0f, 0f));
    }

    /// <summary>A round's glowing look, for a bolt, the big blast's ball and its tendrils: its light's colour, a little paler.</summary>
    private StandardMaterial3D GlowLook(Gun gun)
    {
        if (!_glowLooks.TryGetValue(gun.Index, out StandardMaterial3D? look))
        {
            Color colour = gun.RoundLight is { } light ? ToColour(light.Colour) : Colors.White;
            look = Glowing(colour.Lerp(Colors.White, 0.35f));
            _glowLooks[gun.Index] = look;
        }

        return look;
    }

    /// <summary>A crackling line in two thin pieces, its middle knocked off the straight a little each frame, its width flickering.</summary>
    private void DrawTendril(ref int used, int gun, Vector3 from, Vector3 to, float radius, float fade)
    {
        float length = from.DistanceTo(to);
        if (length < 1e-3f)
        {
            return;
        }

        Vector3 way = (to - from) / length;
        Vector3 side = Mathf.Abs(way.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 across = way.Cross(side).Normalized();
        Vector3 up = across.Cross(way);
        float turn = _crackle.NextSingle() * Mathf.Tau;
        Vector3 middle = ((from + to) * 0.5f) + (((across * MathF.Cos(turn)) + (up * MathF.Sin(turn))) * (length * TendrilWander * _crackle.NextSingle()));
        float width = radius * (0.6f + (0.8f * _crackle.NextSingle()));
        Span(Segment(ref used, gun), from, middle, width, fade);
        Span(Segment(ref used, gun), middle, to, width, fade);
    }

    /// <summary>The next spare piece of tendril, adding one if they're all in use.</summary>
    private MeshInstance3D Segment(ref int used, int gun)
    {
        if (used == _segments.Count)
        {
            var piece = new MeshInstance3D { Mesh = _segment, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(piece);
            _segments.Add(piece);
        }

        MeshInstance3D segment = _segments[used++];
        segment.MaterialOverride = GlowLook(_sim.Arsenal.Guns[gun]);
        segment.Visible = true;
        return segment;
    }

    /// <summary>Stretches a piece of tendril, a unit-high cylinder, from one point to another in Godot's space, so wide in map units.</summary>
    private static void Span(MeshInstance3D segment, Vector3 a, Vector3 b, float radius, float fade)
    {
        Vector3 y = b - a;
        float length = y.Length();
        if (length < 1e-4f)
        {
            segment.Visible = false;
            return;
        }

        y /= length;
        Vector3 side = Mathf.Abs(y.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 x = y.Cross(side).Normalized();
        Vector3 z = x.Cross(y);
        float r = radius / MapView.MapUnitsPerGodotUnit;
        segment.Transform = new Transform3D(new Basis(x * r, y * length, z * r), (a + b) * 0.5f);
        segment.Transparency = fade;
    }

    /// <summary>A quick small glow where a round that doesn't blast stopped, in its light's colour, with a brief light of its own.</summary>
    private void AddSpark(in Impact impact, Gun gun)
    {
        SparkCount++;
        SysVector3 at = impact.Point + (impact.Normal * 1f);
        Color colour = gun.RoundLight is { } tint ? ToColour(tint.Colour) : Colors.White;
        var ball = new MeshInstance3D
        {
            Mesh = _ball,
            MaterialOverride = gun.Behaviour == GunBehaviour.Bolt ? GlowLook(gun) : Glowing(colour),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = MapView.ToGodot(at),
        };
        AddChild(ball);

        OmniLight3D? light = null;
        if (gun.RoundLight is { } glow)
        {
            light = new OmniLight3D
            {
                LightColor = colour,
                OmniRange = glow.Reach / MapView.MapUnitsPerGodotUnit,
                LightEnergy = SparkLightEnergy,
                ShadowEnabled = false,
                Position = MapView.ToGodot(at),
            };
            AddChild(light);
        }

        _blasts.Add(new Fading(ball, light, SparkSize, 0f, SparkSeconds, SparkSeconds, SparkLightEnergy));
    }

    /// <summary>A fiery ball growing and fading where a round went off, its flash, and a scorch on the wall.</summary>
    private void AddBlast(in Impact impact, Gun gun)
    {
        BlastCount++;
        SysVector3 at = impact.Point + (impact.Normal * 2f);
        Color colour = gun.BlastLight is { } tint ? ToColour(tint.Colour) : BlastCore;
        var ball = new MeshInstance3D
        {
            Mesh = _ball,
            MaterialOverride = Glowing(BlastCore.Lerp(colour, 0.5f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = MapView.ToGodot(at),
        };
        AddChild(ball);

        OmniLight3D? light = null;
        if (gun.BlastLight is { } flash)
        {
            light = new OmniLight3D
            {
                LightColor = colour,
                OmniRange = flash.Reach / MapView.MapUnitsPerGodotUnit,
                LightEnergy = BlastLightEnergy,
                ShadowEnabled = false,
                Position = MapView.ToGodot(at),
            };
            AddChild(light);
        }

        _blasts.Add(new Fading(ball, light, gun.BlastRadius * BlastBallShare, 0f, BlastSeconds, gun.BlastLight?.Seconds ?? 0f, BlastLightEnergy));

        // Moving things carry no scorches, which would hang in the air once they'd moved; nor does the sky.
        if (impact.HitWall && impact.Model == 0 && (impact.Surface & SurfaceFlags.Sky) == 0)
        {
            AddScorch(impact.Point, impact.Normal);
        }
    }

    private void AddScorch(SysVector3 at, SysVector3 normal)
    {
        if (_scorches.Count >= MostScorches)
        {
            _scorches.Dequeue().Decal.QueueFree();
        }

        Vector3 y = MapView.ToGodotDirection(normal).Normalized();
        Vector3 side = Mathf.Abs(y.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 x = y.Cross(side).Normalized();
        Vector3 z = x.Cross(y);
        float size = ScorchSize / MapView.MapUnitsPerGodotUnit;
        var decal = new Decal
        {
            TextureAlbedo = _scorchTexture,
            Size = new Vector3(size, ScorchDepth / MapView.MapUnitsPerGodotUnit, size),
            Modulate = Colors.White,
            AlbedoMix = 1f,
            NormalFade = 0.3f,
            Transform = new Transform3D(new Basis(x, y, z), MapView.ToGodot(at)),
        };
        AddChild(decal);
        _scorches.Enqueue(new Scorch(decal));
    }

    /// <summary>A basis that stands a capsule, upright along its own y, along a direction in map space, so wide.</summary>
    private static Basis Along(SysVector3 way, float radius)
    {
        Vector3 y = MapView.ToGodotDirection(way).Normalized();
        Vector3 side = Mathf.Abs(y.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        Vector3 x = y.Cross(side).Normalized();
        Vector3 z = x.Cross(y);
        float r = radius / MapView.MapUnitsPerGodotUnit;
        return new Basis(x * r, y * r, z * r);
    }

    private static Color ToColour(IReadOnlyList<float> rgb) => new(rgb[0], rgb[1], rgb[2]);

    private static StandardMaterial3D Glowing(Color colour) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        AlbedoColor = colour,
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
                float alpha = Math.Clamp((1f - d) * 2f, 0f, 1f);
                image.SetPixel(x, y, colour with { A = colour.A * alpha * alpha });
            }
        }

        return ImageTexture.CreateFromImage(image);
    }

    private sealed class Flying(Node3D node, MeshInstance3D? body)
    {
        public Node3D Node { get; } = node;

        public MeshInstance3D? Body { get; } = body;

        public SysVector3 Before { get; set; }

        public SysVector3 After { get; set; }

        /// <summary>Where the gun would be, from the eye: drawn at first, closing to nothing.</summary>
        public SysVector3 FromMuzzle { get; init; }

        public SysVector3 Way { get; set; }

        /// <summary>How wide its body is drawn along its way, or 0 for a body that doesn't turn to face its way, as a grenade's ball.</summary>
        public float Radius { get; init; }

        /// <summary>For a ball that swells and shrinks as it flies, the big blast's, its size in Godot units; otherwise 0.</summary>
        public float Throb { get; init; }

        public float Age { get; set; }

        public int Seen { get; set; }
    }

    private readonly record struct Fading(MeshInstance3D Node, OmniLight3D? Light, float Size, float Age, float Seconds, float LightSeconds, float Energy);

    private readonly record struct FlashTendril(Tendril Tendril, float Age);

    private sealed class Scorch(Decal decal)
    {
        public Decal Decal { get; } = decal;

        public float Age { get; set; }
    }
}
