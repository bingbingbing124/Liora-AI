using System;
using System.Collections.Generic;
using DesktopPet.Core;
using Godot;
using static DesktopPet.Core.DailyMotion;
using Vec = System.Numerics.Vector3;

namespace DesktopPet.Character;

internal sealed partial class LimbIkController
{
    readonly record struct Digit(int A, int B, int C, float TipLength, Vector3 EndAxis);
    readonly Digit[,] digits = new Digit[2, 5];
    readonly bool[] completeHand = new bool[2];
    public bool HandsMapped => completeHand[0] && completeHand[1];

    void MapDigits(RigProfile profile, Dictionary<string, Vec[]> samples)
    {
        if (profile.TipAxis is not [var x, var y, var z]) return;
        var axis = new Vector3(x, y, z).Normalized();
        if (axis.IsZeroApprox()) return;
        string[] names = ["index", "middle", "ring", "little", "thumb"];
        foreach (var l in limbs)
        {
            if (l.Leg || !palmLocal.ContainsKey(l.End)) continue;
            int side = l.Left ? 0 : 1;
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i] + (l.Left ? "L" : "R");
                if (!ids.TryGetValue(name + "0", out int a) || !ids.TryGetValue(name + "1", out int b) ||
                    !ids.TryGetValue(name + "2", out int c) || rig.GetBoneParent(a) != l.End || rig.GetBoneParent(b) != a ||
                    rig.GetBoneParent(c) != b || Length(b) <= 0 || Length(c) <= 0) break;
                var rest = rig.GetBoneGlobalRest(c);
                float extent = 0;
                if (samples.TryGetValue(rig.GetBoneName(c).ToString(), out var vertices))
                    foreach (var vertex in vertices)
                        extent = Math.Max(extent, (God(vertex) - rest.Origin).Dot(rest.Basis * axis));
                float tip = profile.TipLengths?.GetValueOrDefault(name, extent) ?? extent;
                if (!(tip > 0 && tip < Length(c) * 2)) break;
                digits[side, i] = new(a, b, c, tip, axis);
                if (i == 4) completeHand[side] = true;
            }
        }
    }

    void Distal(Digit d, Vector3 direction, float weight)
    {
        var current = rig.GetBoneGlobalPose(d.C).Basis.Orthonormalized();
        var q = new Quaternion(current * d.EndAxis, LocalAxis(direction.Normalized()));
        pose.Orient(d.C, new Basis(q) * current, weight);
    }

    public float Hold(bool left, in Transform3D part, in PropGrip grip, float t, float weight,
        float effort, out float thumbError)
    {
        thumbError = 0;
        int side = left ? 0 : 1;
        float scale = part.Basis.Scale.X;
        var orientation = part.Basis.Orthonormalized();
        var axis = grip.Axis.Normalized();
        var palm = Frame(axis, axis.Cross(grip.Normal));
        foreach (var l in limbs)
        {
            if (l.Leg || l.Left != left) continue;
            var hand = orientation * palm * palmLocal[l.End].Transposed();
            var delta = hand * rig.GetBoneGlobalRest(l.End).Basis.Orthonormalized().Transposed();
            var target = part * grip.Knuckle;
            var wrist = target - delta * contactFrames[l.End].Offset * pixels;
            Solve(l, wrist, LocalAxis(new(l.Sign * .48f, -1, .08f)), weight);
            DrapeSleeve(l, Vector3.Down + Vector3.Right * l.Sign * .36f, weight);
            pose.Orient(l.End, rig.GlobalBasis.Orthonormalized().Transposed() * hand, weight);

            BendFingers(l, side, grip, t, weight, effort, scale, orientation, palm, delta);
            thumbError = PoseThumb(l, digits[side, 4], part, grip, t, weight, scale, orientation, palm, delta, hand, wrist);
            return World(l.Tip).DistanceTo(target) / scale;
        }
        return float.PositiveInfinity;
    }

    void BendFingers(Limb l, int side, in PropGrip grip, float t, float weight, float effort, float scale,
        Basis orientation, Basis palm, Basis delta)
    {
        // Bend each finger in its own plane. MCP, PIP and DIP close in
        // sequence. The surface stops one segment without freezing the next.
        var inverse = orientation.Transposed();
        for (int i = 0; i < 4; i++)
        {
            var d = digits[side, i];
            float delay = .012f * i;
            float close = Pulse(t, .065f + delay, .18f + delay, .78f + delay, .94f + delay);
            float flex = grip.Flex[i] * close * (.94f + .14f * effort);
            float relax = 1 - close;
            float splay = (i - 1.35f) * l.Sign * (grip.Spread + .105f * relax);
            splay += l.Sign * .032f * MathF.Sin(Mathf.Tau * t * 2 - i * .66f);
            float roll = MathF.Sin(t * Mathf.Tau * 2 - i * .75f) * .045f;
            float baseFlex = .87f * flex - .17f * relax + roll - (i == 0 ? grip.IndexLift : 0);
            float middle = baseFlex + .94f * flex + .12f * close;
            float end = middle + .51f * flex + .06f * close;
            var straight = (palm.Y + palm.X * splay).Normalized();
            var lengths = new Vec(Length(d.B), Length(d.C), d.TipLength) * (pixels / scale);
            // A cupped hand follows the cylindrical wall with a shallow
            // proximal bend. Avoid a tight hook at the knuckle.
            if (grip.Cup)
            {
                baseFlex = .44f * flex + .16f * close - .11f * relax + roll - (i == 0 ? grip.IndexLift * .58f : 0);
                middle = baseFlex + .53f * flex;
                end = middle + .41f * flex;
            }
            var offset = rig.GetBoneGlobalRest(d.A).Origin - rig.GetBoneGlobalRest(l.End).Origin;
            var start = grip.Knuckle + inverse * (delta * (offset - contactFrames[l.End].Offset)) * (pixels / scale);
            var authored = new Vec(baseFlex, middle, end);
            var bends = FingerContact.Limit(grip.Body, Num(start), Num(straight), Num(palm.Z),
                lengths, authored, i == 3 ? 1.06f : 1.25f);
            // Once the hand leaves a cover or rind, release its constraints too.
            if (grip.Release > 0 && grip.ReleaseSurface)
                bends = Vec.Lerp(bends, authored, grip.Release);
            for (int k = 0; k < 3; k++)
            {
                var dir = orientation * (straight * MathF.Cos(bends[k]) + palm.Z * MathF.Sin(bends[k]));
                if (k == 2) Distal(d, dir, weight);
                else pose.PointAt(k == 0 ? d.A : d.B, k == 0 ? d.B : d.C, LocalAxis(dir), weight);
            }
        }
    }

    float PoseThumb(Limb l, Digit thumb, in Transform3D part, in PropGrip grip, float t, float weight,
        float scale, Basis orientation, Basis palm, Basis delta, Basis hand, Vector3 wrist)
    {
        float opposition = Pulse(t, .06f, .15f, .84f, .94f);
        var pad = grip.Thumb + grip.ThumbPole * (1 - opposition) * 3;
        // Solve in the intended hand frame even during pickup. A moving
        // wrist can briefly coincide with the target and flip the pole.
        var thumbOffset = rig.GetBoneGlobalRest(thumb.A).Origin - rig.GetBoneGlobalRest(l.End).Origin;
        var basePoint = wrist + delta * thumbOffset * pixels;
        var goal = part * pad;
        float release = grip.Release;
        float a = Length(thumb.B) * pixels, b = Length(thumb.C) * pixels, c = thumb.TipLength * pixels * .82f;
        Vector3 first = default, second = default, distal = default;
        if (release < 1)
        {
            var approach = (goal - basePoint).Normalized();
            distal = (approach - orientation * grip.ThumbPole * .62f).Normalized();
            var reach = goal - distal * c - basePoint;
            // Keep the MCP from folding back when the pad is close to its base.
            float minReach = MathF.Sqrt(a * a + b * b + 2 * a * b * MathF.Cos(1.42f));
            var joint = reach.Normalized() * Math.Max(minReach, reach.Length());
            var solution = TwoBone.Solve(Vec.Zero, Num(joint), Num(orientation * grip.ThumbPole), a, b);
            first = God(solution.Joint).Normalized();
            second = God(solution.End - solution.Joint).Normalized();
        }
        if (release > 0)
        {
            // Free thumb follows the metacarpal frame, no object target.
            float spread = grip.FreeThumb.X;
            float curl = grip.FreeThumb.Y;
            var baseAxes = orientation * palm;
            var freeA = baseAxes * new Vector3(-l.Sign * spread, 1, .08f + curl * .15f).Normalized();
            var freeB = baseAxes * new Vector3(-l.Sign * spread * .52f, 1, curl).Normalized();
            var freeC = baseAxes * new Vector3(l.Sign * .12f, 1, curl * 1.55f).Normalized();
            first = first.Lerp(freeA, release).Normalized();
            second = second.Lerp(freeB, release).Normalized();
            distal = distal.Lerp(freeC, release).Normalized();
        }
        var follow = rig.GlobalBasis.Orthonormalized() * rig.GetBoneGlobalPose(l.End).Basis.Orthonormalized() * hand.Transposed();
        pose.PointAt(thumb.A, thumb.B, LocalAxis(follow * first), weight);
        pose.PointAt(thumb.B, thumb.C, LocalAxis(follow * second), weight);
        Distal(thumb, follow * distal, weight);
        var measured = rig.ToGlobal(rig.GetBoneGlobalPose(thumb.C) * (thumb.EndAxis * thumb.TipLength * .82f));
        return release > 0 ? 0 : measured.DistanceTo(goal) / scale;
    }
}
