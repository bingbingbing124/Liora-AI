using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DesktopPet.World;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Character;

internal sealed class PhantomOccluderManager
{
    readonly Node3D parent;
    readonly Camera3D camera;
    readonly Shader shader;
    readonly List<(MeshInstance3D Node, ShaderMaterial Material)> pool = [];
    readonly List<(MeshInstance3D Node, int Surface, Material Original, Material Masked)> surfaces = [];
    bool masking;
    CoordinateMapper mapper;
    public PhantomWindow[] Planes { get; private set; } = [];
    public float FrontDepth => Planes.Length == 0 ? 0 : mapper.Depth(Planes[^1].Z);
    public PhantomOccluderManager(Node3D parent, Node3D model, Camera3D camera, LioraStyle? style)
    {
        this.parent = parent;
        this.camera = camera;
        shader = GD.Load<Shader>("res://shaders/phantom_occluder.gdshader") ?? throw new InvalidOperationException("Missing phantom shader");
        var look = style is { Enabled: true } ? new LioraMaterials(style) : null;
        // Opaque geometry has already been drawn by the time a transparent
        // quad runs. During a masked pose, move these same surfaces after the
        // depth writer. Preserve the GLB's textures, shading, culling and ink.
        foreach (var m in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
            for (int i = 0; i < m.Mesh.GetSurfaceCount(); i++)
            {
                if (m.GetActiveMaterial(i) is not BaseMaterial3D source) continue;
                if (look?.Apply(m, i, source) is ShaderMaterial styled)
                {
                    var masked = (ShaderMaterial)styled.Duplicate();
                    masked.Shader = look.Masked;
                    surfaces.Add((m, i, styled, masked));
                    continue;
                }
                source = (BaseMaterial3D)m.GetActiveMaterial(i);
                var copy = (BaseMaterial3D)source.Duplicate();
                copy.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                copy.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
                copy.RenderPriority = 0;
                surfaces.Add((m, i, m.GetSurfaceOverrideMaterial(i), copy));
            }
    }
    public float Place(DesktopSnapshot? snapshot, nint handle, Point origin, CoordinateMapper map, float offset)
    {
        mapper = map;
        Planes = snapshot == null || handle == 0 ? [] : PhantomWindow.Overlap(snapshot.Windows, handle, map, origin);
        bool active = Planes.Length > 0;
        if (masking != active)
        {
            masking = active;
            foreach (var (node, index, original, masked) in surfaces)
                node.SetSurfaceOverrideMaterial(index, active ? masked : original);
        }
        for (int i = 0; i < Planes.Length; i++)
        {
            if (i >= pool.Count)
            {
                var material = new ShaderMaterial { Shader = shader, RenderPriority = -10 };
                var mesh = new MeshInstance3D
                {
                    Name = "PhantomWindow" + i, Mesh = new QuadMesh(), MaterialOverride = material,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                parent.AddChild(mesh);
                pool.Add((mesh, material));
            }
            var (quad, mat) = pool[i];
            var plane = Planes[i];
            var b = plane.Bounds;
            var middle = (b.Max + b.Min) * .5f - new Point(map.PhysicalSize * .5f);
            quad.Position = new(middle.X / map.Dpi, -middle.Y / map.Dpi, map.Depth(plane.Z));
            // Sort depth writers front first so a nearer window also blocks AO.
            quad.SortingOffset = -2 * quad.Position.Z;
            quad.Scale = new(b.X.Length / map.Dpi, b.Y.Length / map.Dpi, 1);
            quad.Visible = true;
            mat.SetShaderParameter("size_px", new Vector2(b.X.Length, b.Y.Length));
            mat.SetShaderParameter("radius_px", plane.Radius);
            mat.SetShaderParameter("contact_px", 0f);
        }
        for (int i = Planes.Length; i < pool.Count; i++) pool[i].Node.Visible = false;
        float depth = active ? map.Depth(Planes[^1].Z + offset) : 0;
        camera.Far = MathF.Max(1800, camera.Position.Z - depth + map.Depth(3));
        return depth;
    }

    public void Contact((Vector3 Left, Vector3 Right) palms)
    {
        if (Planes.Length == 0) return;
        var material = pool[Planes.Length - 1].Material;
        var b = Planes[^1].Bounds;
        Vector2 Local(Vector3 wrist) => wrist.Z > FrontDepth
            ? camera.UnprojectPosition(wrist) - new Vector2(b.Left, b.Top) : new(-10000, -10000);
        material.SetShaderParameter("left_contact", Local(palms.Left));
        material.SetShaderParameter("right_contact", Local(palms.Right));
        material.SetShaderParameter("contact_px", .081f * mapper.PixelsPerMeter * mapper.Dpi);
    }
}
