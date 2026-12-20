using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using V = System.Numerics.Vector3;

namespace DesktopPet.Character;

// Long hair strands (rig_profile chains "hairL"/"hairR", e.g. nape -> flow ->
// tip) as Verlet chains with real inertia. Each segment is guided by its
// hairstyle shape in the head frame, bent toward gravity more strongly further
// down, so the hair drapes when she lies down or hangs upside down. Head,
// neck, torso and shoulders are capsules the strands are pushed out of.
internal sealed partial class SecondaryBones
{
    // Every bone is a segment; the last one is a leaf whose length comes from
    // rig_profile tipLengths (the hair runs on well past the tip joint).
    sealed record Strand(int[] Bones, V[] Shape, float[] Lengths, Vector3 LeafAxis, SpringChain Solver);
    readonly List<Strand> strands = [];
    int head = -1;
    readonly List<(int A, int B, float Radius)> hairColliders = [];

    void InitHair(RigProfile profile, Dictionary<string, int> ids, float pixels)
    {
        head = ids.GetValueOrDefault("head", -1);
        if (head < 0) return;
        int Id(string role) => ids.GetValueOrDefault(role, -1);
        // Radii are fractions of the standing height.
        hairColliders.AddRange([
            (head, head, .105f), (Id("neck"), Id("chest"), .07f), (Id("chest"), Id("spine"), .085f),
            (Id("spine"), Id("hips"), .08f), (Id("handL0"), Id("handL1"), .04f), (Id("handR0"), Id("handR1"), .04f)]);
        hairColliders.RemoveAll(c => c.A < 0 || c.B < 0);
        var headRest = rig.GetBoneGlobalRest(head).Basis.Orthonormalized();
        foreach (var role in new[] { "hairL", "hairR" })
        {
            if (!profile.Chains.TryGetValue(role, out var links) || links.Length < 2) continue;
            var bones = links.Select(rig.FindBone).ToArray();
            if (bones.Any(i => i < 0) || bones.Skip(1).Where((id, i) => rig.GetBoneParent(id) != bones[i]).Any())
                throw new InvalidOperationException($"Invalid parent chain in rig_profile.json: {role}");
            int n = bones.Length;
            var shape = new V[n];
            var lengths = new float[n];
            for (int i = 0; i < n - 1; i++)
            {
                var a = rig.GetBoneGlobalRest(bones[i]).Origin;
                var b = rig.GetBoneGlobalRest(bones[i + 1]).Origin;
                shape[i] = Num((headRest.Transposed() * (b - a)).Normalized());
                lengths[i] = (b - a).Length() * pixels;
            }
            // The leaf continues the previous segment's direction.
            shape[n - 1] = shape[n - 2];
            float leaf = profile.TipLengths?.GetValueOrDefault(role) ?? 0;
            lengths[n - 1] = (leaf > 0 ? leaf : .2f) * pixels;
            var flow = (rig.GetBoneGlobalRest(bones[n - 1]).Origin - rig.GetBoneGlobalRest(bones[n - 2]).Origin).Normalized();
            var leafAxis = rig.GetBoneGlobalRest(bones[n - 1]).Basis.Orthonormalized().Transposed() * flow;
            strands.Add(new(bones, shape, lengths, leafAxis, new SpringChain(lengths, true)));
        }
        GD.Print($"Hair strands: {string.Join(", ", strands.Select(s => s.Bones.Length))}");
    }

    void RescaleHair(float ratio)
    {
        foreach (var s in strands)
        {
            for (int i = 0; i < s.Lengths.Length; i++) s.Lengths[i] *= ratio;
            s.Solver.Reset();
        }
    }

    void SolveHair(float dt, bool reset, Basis basis, Transform3D world)
    {
        if (strands.Count == 0 || head < 0) return;
        V Point(int id) => center + Num(world * rig.GetBoneGlobalPose(id).Origin);
        var headNow = basis * rig.GetBoneGlobalPose(head).Basis.Orthonormalized();
        Span<Capsule> caps = stackalloc Capsule[hairColliders.Count];
        for (int k = 0; k < caps.Length; k++)
        {
            var (a, b, r) = hairColliders[k];
            caps[k] = new(Point(a), Point(b), r * size);
        }
        var behind = V.Normalize(Num(headNow * new Vector3(0, -.3f, -1)));
        float speed = MathF.Tanh(velocity.X / (size * 1.6f));
        float pad = size * .05f;

        Span<V> guide = stackalloc V[4];
        // Upright the authored hairstyle is kept exactly; gravity takes over
        // only as the head tilts (fully by 90°: lying down or hanging).
        float tilt = Math.Clamp(1 - Num(headNow.Y.Normalized()).Y, 0, 1);
        var acceleration = new V(-speed * 2, -1.5f - 5 * tilt, 0) * size;
        // The bones run through the middle of broad, curved locks: lying down,
        // keep the centreline half a lock above the platform so the lower edge
        // of the sheet rests on it instead of sinking through.
        float rest = size * (.02f + .104f * tilt);
        Func<float, float> floor = x => -float.Lerp(body.SurfaceBelow(x), body.Lip, body.Curl) + rest;
        foreach (var s in strands)
        {
            int n = s.Lengths.Length;
            var root = Point(s.Bones[0]);
            for (int i = 0; i < n; i++)
            {
                var shape = Num(headNow * God(s.Shape[i]));
                guide[i] = V.Normalize(shape - V.UnitY * ((i == 0 ? .35f : .9f) * tilt));
            }
            s.Solver.Step(dt, root, guide[..n], acceleration, size, 0, behind, [], floor, reset, center.X,
                body.ViewportHalf - pad, 0, center.Y - body.ViewportHalf + pad, center.Y + body.ViewportHalf - pad);
            var previous = root;
            for (int i = 0; i < n; i++)
            {
                var p = s.Solver.Points[i];
                foreach (var cap in caps)
                {
                    var c = cap.Closest(p);
                    var offset = p - c;
                    if (offset.LengthSquared() >= cap.Radius * cap.Radius) continue;
                    var normal = offset.LengthSquared() > 1e-8f ? V.Normalize(offset) : behind;
                    p = c + normal * (cap.Radius * 1.002f);
                }
                // Restore the link length and re-apply the floor: pushing a strand
                // out of a head lying on the platform must not sink it below.
                var along = p - previous;
                var direction = along.LengthSquared() > 1e-8f ? V.Normalize(along) : -V.UnitY;
                // Keep long locks behind the gripped side edge after secondary motion.
                if (body.Peeking && body.PeekSide != 0)
                {
                    var inward = new V(-body.PeekSide * (i == 0 ? .88f : .36f), i == 0 ? -.38f : -.9f, -.32f);
                    direction = V.Normalize(V.Lerp(direction, inward, body.PeekBlend));
                }
                p = SpringChain.OnSphere(previous, direction, s.Lengths[i], floor(previous.X + direction.X * s.Lengths[i]), behind);
                s.Solver.Correct(i, p);
                // Aim this bone at its child along the solved segment.
                int id = s.Bones[i];
                var current = rig.GetBoneGlobalPose(id).Basis.Orthonormalized();
                var from = (current * (i + 1 < s.Bones.Length ? rig.GetBoneRest(s.Bones[i + 1]).Origin : s.LeafAxis)).Normalized();
                var to = (basis.Transposed() * God(V.Normalize(p - previous))).Normalized();
                var goal = new Basis(new Quaternion(from, to)) * current;
                if (tilt > 0)
                {
                    // Lying or hanging: turn each sheet of hair so its width
                    // lies flat instead of standing on edge into the floor.
                    var axis = (basis * to).Normalized();
                    var across = (basis * goal.X).Slide(axis).Normalized();
                    var flat = Vector3.Up.Cross(axis).Normalized();
                    if (!across.IsZeroApprox() && !flat.IsZeroApprox())
                    {
                        float twist = across.SignedAngleTo(flat, axis);
                        if (MathF.Abs(twist) > MathF.PI / 2) twist -= MathF.CopySign(MathF.PI, twist);
                        goal = new Basis(to, twist * tilt) * goal;
                    }
                }
                int parent = rig.GetBoneParent(id);
                if (parent >= 0) goal = rig.GetBoneGlobalPose(parent).Basis.Orthonormalized().Transposed() * goal;
                rig.SetBonePoseRotation(id, goal.Orthonormalized().GetRotationQuaternion().Normalized());
                previous = p;
            }
        }
    }
}
