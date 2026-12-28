using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Core;
using DesktopPet.World;
using DesktopPet.Character;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Platform;

public sealed class PassthroughController
{
    readonly List<(int Id, Vector3[] Samples, int Part)> groups = [];
    // Separate hulls for the four effectors and their parent segments.
    // On Windows the region clips drawing too, including a raised near knee.
    readonly List<Point>[] contacts = [[], [], [], [], [], [], [], [], [], [], [], []];
    VisibleRegion? visible;
    internal DeskFurniture? Desk { get; set; }
    internal bool DeskMoving { get; set; }
    readonly List<Point> part = [];
    readonly List<Point[]> pieces = [];
    public bool Contains(Point p) => visible?.Contains(p) ?? Geometry2D.IsPointInPolygon(new(p.X, p.Y), Polygon);
    readonly List<Point> projected = [];
    readonly Skeleton3D skeleton;
    readonly Camera3D camera;
    readonly float margin;
    readonly CollisionShape3D pickShape = new();
    double budget = 1.0 / 30;
    public Vector2[] Polygon { get; private set; } = [];
    Vector2 projectionCenter;
    internal float BorderClearance => projected.Min(p => MathF.Min(projectionCenter.X - MathF.Abs(p.X - projectionCenter.X),
        projectionCenter.Y - MathF.Abs(p.Y - projectionCenter.Y)));
    public PassthroughController(Dictionary<string, System.Numerics.Vector3[]> samples, Skeleton3D skeleton, Camera3D camera, float dpi, RigProfile profile)
    {
        this.skeleton = skeleton;
        this.camera = camera;
        margin = 6 * dpi;
        var area = new Area3D { CollisionLayer = 1, CollisionMask = 0, Monitoring = false, InputRayPickable = true };
        camera.GetParent().AddChild(area);
        area.AddChild(pickShape);
        string[] roles = ["handL", "handR", "footL", "footR"];
        var segments = new[] { 2, 1, 0 }.SelectMany(index => roles.Select(role =>
            profile.Chains.TryGetValue(role, out var limb) && limb.Length >= 3 ? skeleton.FindBone(limb[index]) : -1)).ToArray();
        foreach (var (name, vertices) in samples)
        {
            int id = skeleton.FindBone(name);
            if (id < 0) continue;
            var inverse = skeleton.GetBoneGlobalRest(id).AffineInverse();
            int side = -1;
            for (int bone = id; bone >= 0 && side == -1; bone = skeleton.GetBoneParent(bone)) side = Array.IndexOf(segments, bone);
            groups.Add((id, vertices.Select(v => inverse * new Vector3(v.X, v.Y, v.Z)).ToArray(), side));
        }
        if (groups.Count == 0) throw new InvalidOperationException("Cannot project skin: check GLB joint names and binary attributes.");
    }
    public void Update(double delta, IDesktopPlatformBridge? native, float angularSweep, PhantomWindow[] masks, float planeZ,
        int climbFacing = 0, bool gripping = false)
    {
        budget += delta;
        if (budget + 1e-7 < 1.0 / 30 && masks.Length == 0 && (Desk != null ? !DeskMoving : visible == null)) return;
        budget = Math.Max(0, budget - 1.0 / 30) % (1.0 / 30);
        projected.Clear();
        foreach (var contact in contacts) contact.Clear();
        // Orthographic projection is affine: unproject the basis once, not every skinned vertex.
        var origin = camera.UnprojectPosition(Vector3.Zero);
        var dx = camera.UnprojectPosition(Vector3.Right) - origin;
        var dy = camera.UnprojectPosition(Vector3.Up) - origin;
        var dz = camera.UnprojectPosition(Vector3.Back) - origin;
        projectionCenter = Desk == null ? origin : camera.GetViewport().GetVisibleRect().Size * .5f;
        // During desk use the angled view separates the tail, boots and chair legs.
        // One region per joint and furniture component leaves the empty space open.
        pieces.Clear();
        bool office = Desk != null && masks.Length == 0;
        foreach (var (id, samples, side) in groups)
        {
            int start = projected.Count;
            var pose = skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(id);
            foreach (var local in samples)
            {
                var p = pose * local;
                var screen = origin + dx * p.X + dy * p.Y + dz * p.Z;
                projected.Add(new(screen.X, screen.Y));
                if (masks.Length == 0 || side < 0 || p.Z <= planeZ) continue;
                if (climbFacing != 0 ? (side % 2 == 0 ? 1 : -1) == climbFacing : side >= 2 || !gripping) continue;
                contacts[side].Add(new(screen.X, screen.Y));
            }
            if (office)
            {
                part.Clear();
                for (int i = start; i < projected.Count; i++) part.Add(projected[i]);
                if (part.Count > 0) pieces.Add(SkinHull.Outline(part, margin));
            }
        }
        if (office)
        {
            foreach (var (node, center, size) in Desk!.Bounds)
            {
                if (!node.IsVisibleInTree()) continue;
                var transform = node.GlobalTransform;
                part.Clear();
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) - .5f, ((i >> 1) & 1) - .5f, ((i >> 2) & 1) - .5f);
                    var p = transform * (center + size * corner);
                    var screen = origin + dx * p.X + dy * p.Y + dz * p.Z;
                    part.Add(new(screen.X, screen.Y));
                }
                pieces.Add(SkinHull.Outline(part, margin * .36f));
            }
            // Bubble placement reads Polygon. Hit testing uses the disjoint pieces below.
            Polygon = Array.ConvertAll(SkinHull.Outline(projected, margin), p => new Vector2(p.X, p.Y));
            visible = new(pieces.ToArray());
            pickShape.Disabled = true;
            native?.Clip(visible);
            return;
        }
        // Win32 clips rendering as well as input. Cover the intervening frame during a fast roll.
        var hull = SkinHull.Outline(projected, margin + angularSweep);
        if (hull.Length < 3) return;
        Polygon = Array.ConvertAll(hull, p => new Vector2(p.X, p.Y));
        if (masks.Length > 0)
        {
            visible = VisibleRegion.Clip(hull, contacts.Where(h => h.Count > 2).Select(h => SkinHull.Outline(h, margin * .4f)), masks);
            // A single convex 3D proxy would fill the holes. Masked mouse
            // events use the disjoint projected regions exclusively.
            pickShape.Disabled = true;
            native?.Clip(visible);
            return;
        }
        visible = null;
        pickShape.Disabled = false;
        // Extrude the very same outline for Layer 1 queries. Native HWND
        // routing remains polygon-based, independent of Godot physics ticks.
        Vector3[] points = new Vector3[Polygon.Length * 2];
        for (int i = 0; i < Polygon.Length; i++)
        {
            var relative = Polygon[i] - origin;
            var point = new Vector3(relative.X / dx.X, relative.Y / dy.Y, 0);
            points[2 * i] = point + Vector3.Forward;
            points[2 * i + 1] = point + Vector3.Back;
        }
        if (pickShape.Shape is ConvexPolygonShape3D picking) picking.Points = points;
        else pickShape.Shape = new ConvexPolygonShape3D { Points = points };
        if (native != null) DisplayServer.WindowSetMousePassthrough(Polygon);
    }
}
