using System;
using System.Collections.Generic;
using DesktopPet.Core;
using Godot;
using PlanePoint = System.Numerics.Vector2;

namespace DesktopPet.Character;

// Skeleton3D restores its own animation snapshot after the modifier pass. Never
// write a previous frame over a fresh AnimationTree sample. No scale writes.
internal sealed partial class BonePoseLayer
{
    readonly Skeleton3D rig;
    readonly Node3D pivot;
    readonly Dictionary<string, int> ids;
    readonly Basis[] restAxes;
    readonly Basis character;
    readonly int hips;
    readonly int[] suspendedJoints;
    readonly Quaternion[] suspendedRotations;
    Vector3 suspendedHips;
    bool suspendedPose;
    readonly List<(int Id, Vector3 Axis, float Arc)>[] fingers = [[], []];
    readonly float height;
    int held = -1;
    public int HeldBone => held;
    Vector3 gripPoint, gripTarget, compensation;
    public float PelvisDrop { get; private set; }
    public BonePoseLayer(Skeleton3D rig, Node3D pivot, Dictionary<string, int> ids, float height, float yaw)
    {
        this.rig = rig;
        this.pivot = pivot;
        this.ids = ids;
        this.height = height;
        hips = ids.GetValueOrDefault("hips", -1);
        var hanging = new List<int>();
        foreach (var (role, id) in ids)
            if (role is "hips" or "spine" or "chest" or "neck" or "head" or "clavicleL" or "clavicleR"
                || role.StartsWith("foot", StringComparison.Ordinal) || role.StartsWith("hand", StringComparison.Ordinal))
                hanging.Add(id);
        suspendedJoints = hanging.ToArray();
        suspendedRotations = new Quaternion[suspendedJoints.Length];
        character = new Basis(Vector3.Up, -yaw);
        restAxes = new Basis[rig.GetBoneCount()];
        foreach (int id in ids.Values)
            restAxes[id] = rig.GetBoneGlobalRest(id).Basis.Orthonormalized().Transposed() * character;
        // Optional finger chains curl around each palm's own knuckle line.
        foreach (var side in new[] { "L", "R" })
        {
            if (!ids.TryGetValue("index" + side + "0", out int index) || !ids.TryGetValue("little" + side + "0", out int little)) continue;
            var axis = (rig.GetBoneGlobalRest(little).Origin - rig.GetBoneGlobalRest(index).Origin).Normalized();
            if (axis.IsZeroApprox()) continue;
            if (side == "R") axis = -axis;
            foreach (string finger in new[] { "index", "middle", "ring", "little" })
                for (int i = 0; i < 3; i++)
                    if (ids.TryGetValue(finger + side + i, out int id))
                    {
                        Vector3 local = rig.GetBoneGlobalRest(id).Basis.Inverse() * axis;
                        fingers[side == "L" ? 0 : 1].Add((id, local.Normalized(), i == 1 ? 1.16f : .67f));
                    }
        }
    }
    public void Grip(bool left, float weight)
    {
        foreach (var (id, axis, arc) in fingers[left ? 0 : 1])
            SetRotation(id, rig.GetBonePoseRotation(id) * new Quaternion(axis, arc * weight));
    }
    public void WallGrip(bool left, Vector3 inward, Vector3 toWall, Vector3 up, float weight)
    {
        var joints = fingers[left ? 0 : 1];
        if (joints.Count == 12)
            for (int i = 0; i < joints.Count; i += 3)
            {
                var (tip, axis, _) = joints[i + 2];
                Aim(joints[i].Id, joints[i + 1].Id, inward + toWall * .18f, weight);
                Aim(joints[i + 1].Id, tip, inward + toWall * .78f, weight);
                SetRotation(tip, rig.GetBonePoseRotation(tip) * new Quaternion(axis, .43f * weight));
            }
        string thumb = left ? "thumbL" : "thumbR";
        if (ids.TryGetValue(thumb + 0, out int a) && ids.TryGetValue(thumb + 1, out int b) && ids.TryGetValue(thumb + 2, out int c))
        {
            Aim(a, b, up + inward * .36f, weight);
            Aim(b, c, up + inward * .86f + toWall * .6f, weight);
        }
    }
    public void HookFingers(bool left, Vector3 inward, Vector3 front, float weight)
    {
        var joints = fingers[left ? 0 : 1];
        if (joints.Count != 12) { Grip(left, .8f * weight); return; }
        string thumb = left ? "thumbL" : "thumbR";
        if (ids.TryGetValue(thumb + 0, out int a) && ids.TryGetValue(thumb + 1, out int b) && ids.TryGetValue(thumb + 2, out int c))
        {
            Aim(a, b, inward - front, weight);
            Aim(b, c, inward - front * .35f, weight);
        }
        // Retain the knuckle spacing, align the proximal phalanges and
        // curl the remaining two joints gently towards the glass.
        for (int i = 0; i < joints.Count; i += 3)
        {
            var (tip, axis, _) = joints[i + 2];
            Aim(joints[i].Id, joints[i + 1].Id, inward + front * .16f, weight);
            Aim(joints[i + 1].Id, tip, inward - front * .12f, weight);
            SetRotation(tip, rig.GetBonePoseRotation(tip) * new Quaternion(axis, .25f * weight));
        }
    }
    Transform3D LocalRig => pivot.GlobalTransform.AffineInverse() * rig.GlobalTransform;
    public void Begin(PetMotion body, float seatOffset)
    {
        if (body.Dragging && !body.LimbHeld && held < 0 && hips >= 0)
        {
            // Capture a joint-local point on the freshly sampled base pose.
            // The outer pendulum already handles screen roll.
            var local = LocalRig;
            var point = new Vector3(body.GrabOffset.X, -body.GrabOffset.Y, 0) * (height / (2 * body.HalfHeight));
            gripTarget = point;
            point.Y += seatOffset * height / (2 * body.HalfHeight);
            float best = float.PositiveInfinity;
            foreach (var (role, id) in ids)
            {
                if (role is not ("hips" or "spine" or "chest" or "neck" or "head") &&
                    !role.StartsWith("foot", StringComparison.Ordinal) && !role.StartsWith("hand", StringComparison.Ordinal)) continue;
                var bone = local * rig.GetBoneGlobalPose(id);
                point.Z = bone.Origin.Z;
                float distance = bone.Origin.DistanceSquaredTo(point);
                if (distance >= best) continue;
                best = distance;
                held = id;
                gripPoint = bone.AffineInverse() * point;
            }
        }
        if (!body.Dragging || body.LimbHeld) held = -1;
        PelvisDrop = 0;
    }
    public void End(float dt, PetMotion body, float seatOffset)
    {
        if (held >= 0)
        {
            var local = LocalRig;
            var offset = gripTarget - local * rig.GetBoneGlobalPose(held) * gripPoint;
            offset.Y += seatOffset * height / (2 * body.HalfHeight);
            offset.Z = 0;
            compensation = local.Basis.Inverse() * offset.LimitLength(.19f * height);
        }
        else if (body.Grounded || body.Climbing) compensation = default;
        else compensation *= MathF.Exp(-14 * dt);
        if (compensation.LengthSquared() > 1e-10f) TranslateHips(compensation);
    }
    // Fade out the held pose in local space before secondary motion. In particular
    // the free knee must not unfold fully on the very first airborne frame.
    public void BlendRelease(PetMotion body)
    {
        if (hips < 0) return;
        if (body.HangingInverted)
        {
            suspendedPose = true;
            suspendedHips = rig.GetBonePosePosition(hips);
            for (int i = 0; i < suspendedJoints.Length; i++)
                suspendedRotations[i] = rig.GetBonePoseRotation(suspendedJoints[i]);
            return;
        }
        if (!suspendedPose) return;
        float w = body.ReleasedPoseWeight;
        if (w <= 0) { suspendedPose = false; return; }
        rig.SetBonePosePosition(hips, rig.GetBonePosePosition(hips).Lerp(suspendedHips, w));
        for (int i = 0; i < suspendedJoints.Length; i++)
        {
            int id = suspendedJoints[i];
            SetRotation(id, rig.GetBonePoseRotation(id).Slerp(suspendedRotations[i], w));
        }
    }
    void SetRotation(int id, Quaternion rotation)
    {
        rig.SetBonePoseRotation(id, rotation.Normalized());
    }
    // Positive pitch bows a +Z-facing torso. Transform all three axes to each
    // configured joint's rest frame; left and right bones need not share axes.
    public void Add(string role, float pitch = 0, float yaw = 0, float roll = 0)
    {
        if (!ids.TryGetValue(role, out int id)) return;
        Basis axes = restAxes[id];
        var delta = axes * Basis.FromEuler(new(pitch, yaw, roll)) * axes.Transposed();
        SetRotation(id, rig.GetBonePoseRotation(id) * delta.GetRotationQuaternion());
    }
    void TranslateHips(Vector3 offset)
    {
        if (hips < 0) return;
        int parent = rig.GetBoneParent(hips);
        if (parent >= 0) offset = rig.GetBoneGlobalPose(parent).Basis.Inverse() * offset;
        rig.SetBonePosePosition(hips, rig.GetBonePosePosition(hips) + offset);
    }
    public void Shift(float side, float up, float forward = 0) => TranslateHips(character * new Vector3(side, up, forward) * height);
    public void ShiftWorld(Vector3 offset) => TranslateHips(rig.GlobalBasis.Inverse() * offset);
    public void ShiftWaist(Vector3 offset)
    {
        if (!ids.TryGetValue("spine", out int spine)) return;
        int parent = rig.GetBoneParent(spine);
        var local = rig.GlobalBasis.Inverse() * offset;
        if (parent >= 0) local = rig.GetBoneGlobalPose(parent).Basis.Inverse() * local;
        rig.SetBonePosePosition(spine, rig.GetBonePosePosition(spine) + local);
    }
    public void PointAt(int id, int child, Vector3 direction, float weight = 1) => Aim(id, child, direction, weight);
    public void Orient(int id, Basis target, float weight = 1) => SetOrientation(id, target, weight);

    public void Absorb(float compression)
    {
        if (hips < 0) return;
        float depth = Math.Clamp(compression / .20f, 0, 1);
        var left = Leg("footL0", "footL1", "footL2");
        var right = Leg("footR0", "footR1", "footR2");
        if (left == null || right == null) return;
        // Neutralize residual flight/walk tracks below the waist before
        // bending. The two rotations shorten the leg by the exact hip drop.
        var rest = rig.GetBoneRest(hips);
        SetRotation(hips, rest.Basis.GetRotationQuaternion());
        PelvisDrop = MathF.Min(left.Value.Length, right.Value.Length) * depth * .29f;
        rig.SetBonePosePosition(hips, rest.Origin);
        TranslateHips(Vector3.Down * PelvisDrop);
        Flex(left.Value);
        Flex(right.Value);
    }
    readonly record struct Stance(int Thigh, int Shin, int Foot, PlanePoint Upper, PlanePoint Lower)
    {
        public float Length => Upper.X + Lower.X;
    }
    Stance? Leg(string upper, string lower, string foot)
    {
        if (!ids.TryGetValue(upper, out int a) || !ids.TryGetValue(lower, out int b) || !ids.TryGetValue(foot, out int c)) return null;
        PlanePoint Segment(int start, int end)
        {
            var v = character.Transposed() * (rig.GetBoneGlobalRest(end).Origin - rig.GetBoneGlobalRest(start).Origin);
            return new(-v.Y, v.Z);
        }
        var leg = new Stance(a, b, c, Segment(a, b), Segment(b, c));
        return leg.Length > 0 ? leg : null;
    }
    void Flex(Stance leg)
    {
        var bend = KneeBend.At(leg.Upper, leg.Lower, PelvisDrop);
        Align(leg.Thigh, bend.Thigh);
        Align(leg.Shin, bend.Shin);
        Align(leg.Foot, 0);
    }
    void Align(int id, float angle, float weight = 1) =>
        SetOrientation(id, new Basis(character.X, -angle) * rig.GetBoneGlobalRest(id).Basis, weight);
    void SetOrientation(int id, Basis target, float weight)
    {
        int parent = rig.GetBoneParent(id);
        if (parent >= 0) target = rig.GetBoneGlobalPose(parent).Basis.Inverse() * target;
        var goal = target.Orthonormalized().GetRotationQuaternion();
        SetRotation(id, rig.GetBonePoseRotation(id).Slerp(goal, weight));
    }
}
