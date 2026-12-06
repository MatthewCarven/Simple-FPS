using System;
using System.Collections.Generic;
using Godot;
using SimpleFps.Core.Objects;
using SimpleFps.Core.Pickups;
using SimpleFps.Core.Weapons;

namespace SimpleFps.Game.World;

/// <summary>
/// Our own look for the map's pickups (Matthew, 2026-12-07), one shape per kind, coloured by what
/// it feeds: guns are tall spinning diamonds in their ammo's colour (the double shotgun and the big
/// blast bigger), ammo small boxes in the same colour, health green crosses sized by how much they
/// give, and armour silver hexagon plates, likewise. All glow softly and bob. While a pickup is
/// away, a faint outline of its shape stays at the spot. Pickups we don't build aren't drawn.
/// Display only: it reads each pickup's state every frame.
/// </summary>
public partial class PickupView : Node3D
{
    /// <summary>Where a shape's middle sits above the floor, in map units, before it bobs.</summary>
    private const float MiddleHeight = 18f;

    private const float BobMapUnits = 2.5f;
    private const float BobPerSecond = 2.2f;
    private const float SpinPerSecond = 1.6f;
    private const float HaloStrength = 0.3f;
    private const float OutlineStrength = 0.3f;

    private static readonly Color Shells = new(1f, 0.55f, 0.15f);
    private static readonly Color Bullets = new(1f, 0.88f, 0.2f);
    private static readonly Color Grenades = new(1f, 0.3f, 0.85f);
    private static readonly Color Rockets = new(1f, 0.22f, 0.18f);
    private static readonly Color Cells = new(0.3f, 0.9f, 1f);
    private static readonly Color Slugs = new(0.62f, 0.42f, 1f);
    private static readonly Color HealthGreen = new(0.3f, 1f, 0.4f);
    private static readonly Color ArmourSilver = new(0.86f, 0.89f, 0.96f);
    private static readonly Color Unknown = new(0.9f, 0.9f, 0.9f);

    // Unlit, so a pickup reads the same in a dark corner as in the open, with a fixed light from
    // above to tell its faces apart, brighter at its edges and breathing gently.
    private const string SolidShader = """
        shader_type spatial;
        render_mode unshaded, shadows_disabled;

        uniform vec3 colour : source_color;

        void fragment() {
            vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
            float shade = 0.62 + 0.38 * max(dot(n, normalize(vec3(0.3, 1.0, 0.2))), 0.0);
            float rim = pow(1.0 - clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0), 2.0);
            float breathe = 0.92 + 0.08 * sin(TIME * 2.5);
            ALBEDO = colour * (shade + rim * 0.5) * breathe;
        }
        """;

    // A soft round glow behind the shape, always facing you, added onto whatever is behind it.
    private const string HaloShader = """
        shader_type spatial;
        render_mode unshaded, blend_add, cull_disabled, depth_draw_never, shadows_disabled;

        uniform vec3 colour : source_color;
        uniform float strength = 0.3;

        void vertex() {
            MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
        }

        void fragment() {
            float r = length(UV - vec2(0.5)) * 2.0;
            float glow = pow(max(1.0 - r, 0.0), 2.0);
            float breathe = 0.8 + 0.2 * sin(TIME * 2.5);
            ALBEDO = colour * glow * strength * breathe;
        }
        """;

    // The faint outline left while a pickup is away: its edges, added on as light.
    private const string OutlineShader = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, shadows_disabled;

        uniform vec3 colour : source_color;
        uniform float strength = 0.3;

        void fragment() {
            ALBEDO = colour * strength;
        }
        """;

    private static Shader? _solidShader;
    private static Shader? _haloShader;
    private static Shader? _outlineShader;

    private readonly List<Shown> _shown = new();
    private readonly Dictionary<int, Color> _colours = new();
    private readonly Dictionary<Color, (ShaderMaterial Solid, ShaderMaterial Halo, ShaderMaterial Outline)> _materials = new();
    private float _time;

    /// <summary>How many pickups are drawn.</summary>
    public int Count => _shown.Count;

    public static PickupView Build(MapObjects objects, Arsenal arsenal, PickupRules rules)
    {
        var view = new PickupView { Name = "Pickups" };
        foreach (Pickup pickup in objects.Pickups)
        {
            if (pickup.Item is not { Ready: true } item)
            {
                continue;
            }

            (Color colour, Shape shape, Motion motion) = Look(item, arsenal, rules);
            view._colours[pickup.Entity] = colour;
            view._shown.Add(view.Make(pickup, colour, shape, motion));
        }

        return view;
    }

    /// <summary>The colour a pickup is drawn in, for the HUD's flash when it's taken.</summary>
    public Color? ColourOf(int entity) => _colours.TryGetValue(entity, out Color colour) ? colour : null;

    public override void _Process(double delta)
    {
        _time += (float)delta;
        Vector3? eye = GetViewport()?.GetCamera3D()?.GlobalPosition;
        foreach (Shown shown in _shown)
        {
            PickupState state = shown.Pickup.State;
            shown.Holder.Visible = state != PickupState.Hidden;
            if (state == PickupState.Hidden)
            {
                continue;
            }

            bool present = state == PickupState.Present;
            shown.Solid.Visible = shown.Halo.Visible = present;
            shown.Outline.Visible = !present;

            // Away, the outline holds still, so an empty spot reads as empty.
            float bob = present ? MathF.Sin((_time * BobPerSecond) + shown.Phase) * BobMapUnits : 0f;
            shown.Body.Position = new Vector3(0, (MiddleHeight + bob) / MapView.MapUnitsPerGodotUnit, 0);
            float yaw = shown.Motion switch
            {
                Motion.Spin => present ? (_time * SpinPerSecond) + shown.Phase : shown.Phase,
                Motion.FaceYou when eye is { } at => FacingYaw(shown.Holder.GlobalPosition, at),
                _ => shown.Phase,
            };
            shown.Body.Rotation = new Vector3(0, yaw, 0);
        }
    }

    private static float FacingYaw(Vector3 from, Vector3 eye)
    {
        Vector3 way = eye - from;
        return MathF.Atan2(way.X, way.Z);
    }

    /// <summary>What each kind looks like, in map units.</summary>
    private static (Color Colour, Shape Shape, Motion Motion) Look(PickupItem item, Arsenal arsenal, PickupRules rules)
    {
        switch (item.Kind)
        {
            case PickupKind.Gun:
            {
                Gun gun = arsenal.Guns[item.Index];
                Color colour = gun.Ammo >= 0 ? AmmoColour(arsenal.Ammo[gun.Ammo].Id) : Unknown;
                float size = gun.Id is "doubleshotgun" or "bigblast" ? 1.3f : 1f;
                return (colour, Diamond(6f * size, 14f * size), Motion.Spin);
            }

            case PickupKind.Ammo:
                return (AmmoColour(arsenal.Ammo[item.Index].Id), Prism(Square(6f, 4.5f), 6f), Motion.Still);

            case PickupKind.Health:
            {
                float size = SizeFor(rules.Items[item.Index].Amount);
                return (HealthGreen, Prism(Cross(9f * size, 3f * size), 2.5f * size), Motion.FaceYou);
            }

            default:
            {
                float size = SizeFor(rules.Items[item.Index].Amount);
                return (ArmourSilver, Prism(Hexagon(11f * size), 1.5f * size), Motion.FaceYou);
            }
        }
    }

    /// <summary>Bigger for more: a shard or small health is about half the size of the heavy armour or the big health.</summary>
    private static float SizeFor(int amount) =>
        0.55f + (0.8f * Math.Clamp(MathF.Log(Math.Max(amount, 1)) / MathF.Log(100f), 0f, 1f));

    private static Color AmmoColour(string id) => id switch
    {
        "shells" => Shells,
        "bullets" => Bullets,
        "grenades" => Grenades,
        "rockets" => Rockets,
        "cells" => Cells,
        "slugs" => Slugs,
        _ => Unknown,
    };

    private Shown Make(Pickup pickup, Color colour, Shape shape, Motion motion)
    {
        (ShaderMaterial solid, ShaderMaterial halo, ShaderMaterial outline) = Materials(colour);
        var holder = new Node3D { Position = MapView.ToGodot(pickup.Floor) };
        var body = new Node3D();
        var solidMesh = new MeshInstance3D { Mesh = shape.Solid, MaterialOverride = solid, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var outlineMesh = new MeshInstance3D { Mesh = shape.Edges, MaterialOverride = outline, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        float haloSize = shape.Reach * 3.2f / MapView.MapUnitsPerGodotUnit;
        var haloMesh = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(haloSize, haloSize) },
            MaterialOverride = halo,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        body.AddChild(solidMesh);
        body.AddChild(outlineMesh);
        body.AddChild(haloMesh);
        holder.AddChild(body);
        AddChild(holder);

        // Spread out, so neighbours don't bob and turn in step.
        float phase = (pickup.Entity * 2.399963f) % MathF.Tau;
        return new Shown(pickup, holder, body, solidMesh, outlineMesh, haloMesh, motion, phase);
    }

    private (ShaderMaterial Solid, ShaderMaterial Halo, ShaderMaterial Outline) Materials(Color colour)
    {
        if (_materials.TryGetValue(colour, out var made))
        {
            return made;
        }

        _solidShader ??= new Shader { Code = SolidShader };
        _haloShader ??= new Shader { Code = HaloShader };
        _outlineShader ??= new Shader { Code = OutlineShader };
        var solid = new ShaderMaterial { Shader = _solidShader };
        solid.SetShaderParameter("colour", colour);
        var halo = new ShaderMaterial { Shader = _haloShader };
        halo.SetShaderParameter("colour", colour);
        halo.SetShaderParameter("strength", HaloStrength);
        var outline = new ShaderMaterial { Shader = _outlineShader };
        outline.SetShaderParameter("colour", colour);
        outline.SetShaderParameter("strength", OutlineStrength);
        made = (solid, halo, outline);
        _materials[colour] = made;
        return made;
    }

    // Shapes, built in map units and scaled down to Godot's: X across, Y up, Z towards you.

    /// <summary>A diamond standing on its point: four sides around, a point above and below.</summary>
    private static Shape Diamond(float halfWidth, float halfHeight)
    {
        Vector3 top = new(0, halfHeight, 0), bottom = new(0, -halfHeight, 0);
        Vector3[] ring = [new(halfWidth, 0, 0), new(0, 0, halfWidth), new(-halfWidth, 0, 0), new(0, 0, -halfWidth)];
        var triangles = new List<Vector3>();
        var edges = new List<Vector3>();
        for (int i = 0; i < ring.Length; i++)
        {
            Vector3 a = ring[i], b = ring[(i + 1) % ring.Length];
            triangles.AddRange([top, a, b, bottom, b, a]);
            edges.AddRange([top, a, bottom, a, a, b]);
        }

        return new Shape(BuildMesh(triangles, Godot.Mesh.PrimitiveType.Triangles), BuildMesh(edges, Godot.Mesh.PrimitiveType.Lines), halfHeight);
    }

    /// <summary>An outline (anticlockwise, seen from in front) given depth, centred on the middle.</summary>
    private static Shape Prism(Vector2[] outline, float halfDepth)
    {
        int[] fill = Geometry2D.TriangulatePolygon(outline);
        var triangles = new List<Vector3>();
        var edges = new List<Vector3>();
        Vector3 Front(Vector2 p) => new(p.X, p.Y, halfDepth);
        Vector3 Back(Vector2 p) => new(p.X, p.Y, -halfDepth);

        for (int i = 0; i < fill.Length; i += 3)
        {
            Vector2 a = outline[fill[i]], b = outline[fill[i + 1]], c = outline[fill[i + 2]];
            bool anticlockwise = ((b - a).Cross(c - a)) > 0f;
            if (!anticlockwise)
            {
                (b, c) = (c, b);
            }

            // Godot's front faces wind clockwise as seen.
            triangles.AddRange([Front(a), Front(c), Front(b), Back(a), Back(b), Back(c)]);
        }

        // Each side faces out, whichever way round the outline goes.
        float reach = 0f;
        bool outlineAnticlockwise = Area(outline) > 0f;
        for (int i = 0; i < outline.Length; i++)
        {
            Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
            (Vector2 p, Vector2 q) = outlineAnticlockwise ? (a, b) : (b, a);
            triangles.AddRange([Front(p), Back(q), Back(p), Front(p), Front(q), Back(q)]);
            edges.AddRange([Front(a), Front(b), Back(a), Back(b), Front(a), Back(a)]);
            reach = MathF.Max(reach, a.Length());
        }

        return new Shape(BuildMesh(triangles, Godot.Mesh.PrimitiveType.Triangles), BuildMesh(edges, Godot.Mesh.PrimitiveType.Lines), MathF.Max(reach, halfDepth));
    }

    private static float Area(Vector2[] outline)
    {
        float sum = 0f;
        for (int i = 0; i < outline.Length; i++)
        {
            sum += outline[i].Cross(outline[(i + 1) % outline.Length]);
        }

        return sum / 2f;
    }

    private static Vector2[] Square(float halfWidth, float halfHeight) =>
        [new(-halfWidth, -halfHeight), new(halfWidth, -halfHeight), new(halfWidth, halfHeight), new(-halfWidth, halfHeight)];

    /// <summary>A plus sign, each arm <paramref name="halfArm"/> wide either side of the middle.</summary>
    private static Vector2[] Cross(float reach, float halfArm) =>
    [
        new(-halfArm, -reach), new(halfArm, -reach), new(halfArm, -halfArm), new(reach, -halfArm),
        new(reach, halfArm), new(halfArm, halfArm), new(halfArm, reach), new(-halfArm, reach),
        new(-halfArm, halfArm), new(-reach, halfArm), new(-reach, -halfArm), new(-halfArm, -halfArm),
    ];

    /// <summary>A hexagon with points up and down.</summary>
    private static Vector2[] Hexagon(float radius)
    {
        var points = new Vector2[6];
        for (int i = 0; i < 6; i++)
        {
            float angle = (MathF.PI / 2f) + (i * MathF.Tau / 6f);
            points[i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
        }

        return points;
    }

    /// <summary>A mesh of loose triangles (each with its own flat normal) or lines, scaled from map units.</summary>
    private static ArrayMesh BuildMesh(List<Vector3> points, Godot.Mesh.PrimitiveType primitive)
    {
        var vertices = new Vector3[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            vertices[i] = points[i] / MapView.MapUnitsPerGodotUnit;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        if (primitive == Godot.Mesh.PrimitiveType.Triangles)
        {
            var normals = new Vector3[vertices.Length];
            for (int i = 0; i + 2 < vertices.Length; i += 3)
            {
                // Clockwise as seen from in front, so the normal faces out.
                Vector3 n = (vertices[i + 2] - vertices[i]).Cross(vertices[i + 1] - vertices[i]).Normalized();
                normals[i] = normals[i + 1] = normals[i + 2] = n;
            }

            arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
        }

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(primitive, arrays);
        return mesh;
    }

    private enum Motion
    {
        Still,
        Spin,
        FaceYou,
    }

    /// <param name="Reach">How far the shape reaches from its middle, in map units, for the size of its glow.</param>
    private readonly record struct Shape(ArrayMesh Solid, ArrayMesh Edges, float Reach);

    private readonly record struct Shown(Pickup Pickup, Node3D Holder, Node3D Body, MeshInstance3D Solid, MeshInstance3D Outline, MeshInstance3D Halo, Motion Motion, float Phase);
}
