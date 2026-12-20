using System;
using System.Collections.Generic;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;
using Vec = System.Numerics.Vector3;

namespace DesktopPet.Character;

internal sealed partial class LimbIkController
{
    // The ankle is well behind the end of the high heel, and the wrist
    // is behind the knuckle. Measure both offsets in the imported rest pose.
    readonly Dictionary<int, (Basis Bind, Vector3 Offset)> contactFrames = new();
    readonly Dictionary<int, Basis> sleeveFrames = new();
    readonly Dictionary<int, Basis> palmLocal = new();
    static Basis Frame(Vector3 axis, Vector3 across)
    {
        var y = axis.Normalized();
        var x = across.Slide(y).Normalized();
        if (x.IsZeroApprox()) x = y.Cross(MathF.Abs(y.X) > .9f ? Vector3.Up : Vector3.Right).Normalized();
        return new Basis(x, y, x.Cross(y));
    }
    void CalibrateContact(Limb l, Dictionary<string, Vec[]> samples)
    {
        var bind = rig.GetBoneGlobalRest(l.End);
        var offset = l.Tip < 0 ? Vector3.Zero : rig.GetBoneGlobalRest(l.Tip).Origin - bind.Origin;
        if (l.Leg)
        {
            // Include the actual pointed toe, even when it is skinned to a
            // child joint. Both tarsal joints are held at rest while climbing.
            foreach (int id in new[] { l.End, l.Tip })
            {
                if (id < 0 || !samples.TryGetValue(rig.GetBoneName(id).ToString(), out var points)) continue;
                foreach (var p in points)
                {
                    var v = God(p) - bind.Origin;
                    if (v.Dot(forward) > offset.Dot(forward)) offset = v;
                }
            }
            contactFrames[l.End] = (new Basis(Vector3.Up, Mathf.Atan2(forward.X, forward.Z)), offset);
        }
        else
        {
            // Calibrate the direction of the loose, asymmetric cuff about
            // the forearm axis from skin extremes, independently per arm.
            foreach (var (bone, child) in new[] { (l.A, l.B), (l.B, l.End) })
            {
                if (!samples.TryGetValue(rig.GetBoneName(bone).ToString(), out var sleeve)) continue;
                var start = rig.GetBoneGlobalRest(bone).Origin;
                var shaft = (rig.GetBoneGlobalRest(child).Origin - start).Normalized();
                var radial = Vector3.Zero;
                foreach (var p in sleeve)
                {
                    var r = (God(p) - start).Slide(shaft);
                    radial += r * r.LengthSquared();
                }
                if (!radial.IsZeroApprox()) sleeveFrames[bone] = Frame(shaft, radial);
            }
            string side = l.Left ? "L0" : "R0";
            if (offset.IsZeroApprox() || !ids.TryGetValue("little" + side, out int little) ||
                !ids.TryGetValue("index" + side, out int index)) return;
            Vector3 curlAxis = (rig.GetBoneGlobalRest(little).Origin - rig.GetBoneGlobalRest(index).Origin) * l.Sign;
            contactFrames[l.End] = (Frame(offset, curlAxis), offset);
            // Resolve the mirror ambiguity separately for each bind hand.
            // The last phalanx bends to the palm side in the supplied rest pose.
            var axis = offset.Normalized();
            var normal = curlAxis.Cross(axis).Normalized();
            string finger = l.Left ? "middleL" : "middleR";
            if (ids.TryGetValue(finger + 1, out int mid) && ids.TryGetValue(finger + 2, out int distal))
            {
                var bend = rig.GetBoneGlobalRest(distal).Origin - rig.GetBoneGlobalRest(mid).Origin;
                if (normal.Dot(bend) < 0) normal = -normal;
            }
            if (!normal.IsZeroApprox())
                palmLocal[l.End] = bind.Basis.Orthonormalized().Transposed() * Frame(axis, axis.Cross(normal));
        }
    }
    Vector3 LocalAxis(Vector3 world) => rig.GlobalBasis.Orthonormalized().Transposed() * world;
    void DrapeSleeve(Limb l, Vector3 away, float weight)
    {
        if (!sleeveFrames.TryGetValue(l.A, out var upper) || !sleeveFrames.TryGetValue(l.B, out var lower)) return;
        var hand = rig.GetBoneGlobalPose(l.End).Basis;
        var a = Bone(l.B) - Bone(l.A);
        var b = Bone(l.End) - Bone(l.B);
        var elbow = rig.GetBoneGlobalPose(l.B).Basis;
        pose.Orient(l.A, Frame(a, LocalAxis(away)) * upper.Transposed() * rig.GetBoneGlobalRest(l.A).Basis, weight);
        pose.Orient(l.B, elbow);
        pose.Orient(l.B, Frame(b, LocalAxis(away)) * lower.Transposed() * rig.GetBoneGlobalRest(l.B).Basis, weight);
        pose.Orient(l.End, hand);
    }
    float Plane(PetMotion body) => pivot.GlobalPosition.Z - body.PlaneOffset * pixels;
    void Contact(Limb l, Vector3 target, Basis worldFrame, Vector3 pole, float weight, bool pinToEdge = true)
    {
        if (!contactFrames.TryGetValue(l.End, out var frame))
        {
            Solve(l, target, LocalAxis(pole), weight);
            return;
        }
        var delta = worldFrame * frame.Bind.Transposed();
        var goal = target - delta * frame.Offset * pixels;
        // At the ends of the stroke, limit vertical extension before the
        // two-bone solve. Keep the contact line and depth invariant.
        if (pinToEdge)
        {
            var root = World(l.A);
            var d = goal - root;
            float reach = Reach(l);
            float rise = MathF.Sqrt(MathF.Max(0, reach * reach * .9999f - d.X * d.X - d.Z * d.Z));
            goal.Y = root.Y + Math.Clamp(d.Y, -rise, rise);
        }
        Solve(l, goal, LocalAxis(pole), weight);
        pose.Orient(l.End, rig.GlobalBasis.Orthonormalized().Transposed() * delta * rig.GetBoneGlobalRest(l.End).Basis, weight);
        if (l.Leg && l.Tip >= 0)
            pose.Orient(l.Tip, rig.GlobalBasis.Orthonormalized().Transposed() * delta * rig.GetBoneGlobalRest(l.Tip).Basis, weight);
    }

    void Climb(Limb l, PetMotion body)
    {
        var contact = body.CatchPoint;
        var stroke = body.Climbing ? body.Stroke : ClimbStroke.At(0);
        float w = body.Climbing ? 1 - MotionDynamics.Smooth((body.Mantle - .32f) / .46f) : body.CatchBlend;
        int facing = body.Climbing ? body.Facing : body.CatchFacing;
        bool near = l.Sign == -facing;
        float cycle = near != l.Leg ? stroke.Left : stroke.Right;
        float depth = (body.Climbing ? Plane(body) : pivot.GlobalPosition.Z) + pixels * (near ? .08f : -.12f);
        float lip = body.CatchLip;
        Vector3 inward = Vector3.Right * facing;
        if (l.Leg)
        {
            float inset = (near ? 21 : 27) * size / 270;
            float y = contact.Y + size * (.46f - .226f * cycle);
            y = float.Lerp(MathF.Max(lip, y), lip, MotionDynamics.Smooth(body.Mantle * 2));
            var point = Goal(new(contact.X + facing * inset, y), depth);
            var shoe = new Basis(Vector3.Up, facing * Mathf.Pi * .5f);
            var pole = inward * (.28f + .08f * cycle) + Vector3.Back * (near ? 1 : -1);
            Contact(l, point, shoe, pole, w);
            return;
        }

        // During the power stroke the hand descends relative to the shoulder
        // by the distance the body rises. Keep the loaded grip on the frame.
        float low = contact.Y - .31f * size;
        float gripY = low - ClimbStroke.Rise * body.UserScale * cycle;
        gripY = float.Lerp(MathF.Max(lip, gripY), lip, MotionDynamics.Smooth(body.Mantle * 6));
        var normal = near ? Vector3.Back : Vector3.Forward;
        var hand = Frame(-normal + Vector3.Up * .34f, Vector3.Down * l.Sign);
        var elbow = normal - inward * .46f + Vector3.Down * .54f;
        Contact(l, Goal(new(contact.X, gripY), depth), hand, elbow, w);
        DrapeSleeve(l, Vector3.Down - inward * .69f + normal * .12f, w);
        pose.WallGrip(l.Left, LocalAxis(inward), LocalAxis(-normal), LocalAxis(Vector3.Up), w);
    }
    void LeanPeek(PetMotion body)
    {
        float lean = body.PeekLean;
        float huddle = body.PeekHuddle;
        float weight = body.PeekBlend;
        float vault = body.PeekVault, dip = body.PeekDip;
        pose.Add("spine", .025f * weight - .035f * huddle + .18f * vault, 0, lean * .72f);
        pose.Add("chest", .025f * weight - .035f * huddle, 0, lean * .22f);
        pose.Add("neck", -.065f * weight - .12f * vault, 0, lean * .06f);
        pose.Add("head", .24f * huddle + .21f * dip, body.PeekGlance);
        pose.Shift(0, -.026f * dip, -.065f * (dip + vault));
        if (body.PeekSide != 0 && ids.TryGetValue("head", out int head))
        {
            // Liora's spine-to-head span is just 51 px. Offset the hidden
            // waist in screen space, keeping the lower skeleton upright.
            float error = body.PeekContact.X - body.PeekSide * size * .016f - center.X - World(head).X;
            pose.ShiftWaist((Vector3.Right * error + Vector3.Forward * (.046f * size)) * weight * (1 - huddle));
        }
        for (int i = 0; i < 2; i++)
        {
            string side = i == 0 ? "L" : "R";
            int sign = i == 0 ? 1 : -1;
            if (sign == body.PeekSide) pose.Add("HairNape" + side, 0, 0, lean * .91f);
            pose.Add("clavicle" + side, 0, 0, -.25f * weight * sign);
            pose.Add("wing" + side + "0", 0, 1.32f * sign * weight, -.81f * sign * weight - lean);
            float tuck = .68f * vault + .42f * dip;
            pose.Add("foot" + side + "0", .36f * huddle - tuck);
            pose.Add("foot" + side + "1", .42f * huddle + 1.65f * tuck);
            pose.Add("foot" + side + "2", -.6f * tuck);
        }
    }
    // The approach uses the full reach including fingertip skin. During
    // contact the last knuckle aims at the cursor so the pad passes over it.
    void MeasureArm(Limb l, Dictionary<string, Vec[]> samples)
    {
        string role = l.Left ? "middleL" : "middleR";
        float reach = l.Tip < 0 ? 0 : Length(l.Tip);
        float pad = 0;
        if (l.Tip >= 0 && ids.TryGetValue(role + 1, out int middle) && ids.TryGetValue(role + 2, out int tip))
        {
            reach += Length(middle) + Length(tip);
            var last = rig.GetBoneGlobalRest(tip).Origin;
            var axis = (last - rig.GetBoneGlobalRest(middle).Origin).Normalized();
            if (samples.TryGetValue(rig.GetBoneName(tip).ToString(), out var points))
                foreach (var sample in points) pad = MathF.Max(pad, (God(sample) - last).Dot(axis));
        }
        handToDistal[l.Left ? 0 : 1] = reach;
        ArmLengths += (l.Left ? Point.UnitX : Point.UnitY) * (Length(l.B) + Length(l.End) + reach + pad);
    }

    void GroundGrab(Limb l, PetMotion body)
    {
        float w = body.ReachBlend;
        var shoulder = World(l.A);
        var forwardX = Vector3.Right * body.Facing;
        bool primary = l.Sign == body.Facing;
        var outside = primary ? Vector3.Forward : Vector3.Back;
        var pole = Vector3.Down - forwardX * .24f + outside * .16f;
        if (!primary)
        {
            var waist = ids.TryGetValue("hips", out int hips) ? World(hips) : shoulder + Vector3.Down * Reach(l);
            var rest = waist + size * (Vector3.Up * .057f + forwardX * .012f + outside * .078f);
            Solve(l, rest, LocalAxis(pole - forwardX * .36f), w);
            if (l.Tip >= 0) pose.PointAt(l.End, l.Tip, LocalAxis(Vector3.Down + forwardX * .67f), w);
            DrapeSleeve(l, Vector3.Down - forwardX * .78f, w);
            pose.Grip(l.Left, .38f * w);
            return;
        }

        // Choose the wrist reach from the elbow angle. Use the third
        // dimension for foreshortening instead of folding the elbow up.
        float tap = body.Tap;
        float a = Length(l.B) * pixels, b = Length(l.End) * pixels;
        float bend = Mathf.DegToRad(29 + 5 * tap);
        float span = MathF.Sqrt(a * a + b * b + 2 * a * b * MathF.Cos(bend));
        float hand = handToDistal[l.Left ? 0 : 1] * pixels;
        var delta = Goal(body.PointerTarget, shoulder.Z) - shoulder;
        delta -= (forwardX * .036f + Vector3.Up * .019f) * size * tap;
        var wrist = delta * (span / (span + hand));
        // Reserve the high part of a tap for the palm and fingers.
        wrist.Y = MathF.Min(wrist.Y, .065f * span);
        wrist = wrist.LimitLength(span * .997f);
        var aim = delta - wrist;
        aim = aim.LimitLength(hand * .96f);
        wrist.Z = MathF.Sqrt(MathF.Max(0, span * span - wrist.LengthSquared()));
        aim.Z = MathF.Sqrt(MathF.Max(0, hand * hand - aim.LengthSquared()));
        Solve(l, shoulder + wrist, LocalAxis(pole), w);
        if (!aim.IsZeroApprox() && contactFrames.TryGetValue(l.End, out var bind))
        {
            var palm = Frame(aim, aim.Cross(Vector3.Down));
            var rotation = palm * bind.Bind.Transposed() * rig.GetBoneGlobalRest(l.End).Basis;
            pose.Orient(l.End, rig.GlobalBasis.Orthonormalized().Transposed() * rotation, w);
        }
        DrapeSleeve(l, Vector3.Down - .32f * forwardX, w);
        pose.Grip(l.Left, (.095f + .48f * tap) * w);
    }

    void ReachPointer(Limb l, PetMotion body)
    {
        float w = body.ReachBlend;
        float spread = body.WingPounce ? .009f : .006f;
        var point = body.PointerTarget + new Point(l.Sign * spread * size, -.005f * size);
        var shoulder = World(l.A);
        var direction = Goal(point, shoulder.Z) - shoulder;
        direction = (direction + Vector3.Back * size * .032f).Normalized();
        var hand = Frame(direction, Vector3.Right);
        var target = Goal(point, shoulder.Z + .17f * pixels);
        target -= direction * (.052f * pixels);
        var pole = new Vector3(l.Sign, -.24f, -.25f);
        Contact(l, target, hand, pole, w, pinToEdge: false);
        pose.Grip(l.Left, w * .16f);
    }
    void Peek(Limb l, PetMotion body)
    {
        float w = body.PeekSide != 0 ? body.PeekBlend : body.PeekPhase == PeekStage.Exit
            ? body.PeekGrip : MotionDynamics.Smooth((body.PeekBlend - .20f) / .34f);
        var along = body.PeekSide == 0 ? Vector3.Down : Vector3.Left * body.PeekSide;
        var across = body.PeekSide == 0 ? Vector3.Right : Vector3.Down * body.PeekSide;
        // The wrist sits on the rim in projection but behind it in depth.
        var hand = Frame(Vector3.Back + .12f * along, across);
        var grip = body.PalmPoint(l.Left);
        var goal = Goal(grip, Plane(body) + pixels * .04f);
        // Align while hidden. Cross the depth plane only after reaching
        // the rim, then reverse those two motions when ducking away.
        float tucked = MotionDynamics.Smooth((body.PeekHuddle - .18f) / .82f);
        float gripDepth = body.PeekGrip;
        if (body.PeekSide == 0)
        {
            float drop = (body.Center.Y - grip.Y) / size;
            gripDepth *= 1 - MotionDynamics.Smooth((drop - .38f) / .055f);
            tucked = MotionDynamics.Smooth((drop - .41f) / .1f);
        }
        goal += along * (.26f * size * tucked) + Vector3.Forward * (.20f * pixels * (1 - gripDepth));
        if (contactFrames.TryGetValue(l.End, out var bind))
            goal += along * (bind.Offset.Length() * pixels * hand.Y.Dot(along));
        var pole = body.PeekSide == 0 ? along + Vector3.Forward * .85f + Vector3.Right * l.Sign * .68f
            : l.Sign == body.PeekSide ? along + Vector3.Down * .18f
            : along * .34f + Vector3.Down;
        Contact(l, goal, hand, pole, w);
        var drape = body.PeekSide != 0 && l.Sign != body.PeekSide
            ? Vector3.Down + Vector3.Forward + along * .13f
            : along + Vector3.Forward * 1.45f;
        DrapeSleeve(l, drape, w);
        pose.HookFingers(l.Left, LocalAxis(along), LocalAxis(Vector3.Back), w);
    }
}
