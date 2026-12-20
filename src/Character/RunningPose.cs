using System;
using Godot;

namespace DesktopPet.Character;

internal sealed partial class BonePoseLayer
{
    public void Run(float phase, float weight, float turn, int facing, MotionReferenceRetargeter? reference)
    {
        float twist = .074f * (reference?.Signal(MotionReferenceRetargeter.Thigh, phase) ?? RunStride.Swing(phase));
        Shift(0, RunStride.Bounce(phase) * weight);
        Add("hips", 0, -twist * weight);
        Add("spine", .072f * weight, 1.1f * twist * weight);
        Add("chest", .05f * weight, twist * weight);
        if (ids.TryGetValue("chest", out int chest))
        {
            var current = rig.GetBoneGlobalPose(chest).Basis.Orthonormalized();
            var delta = current * rig.GetBoneGlobalRest(chest).Basis.Orthonormalized().Transposed();
            var forward = delta * character.Z;
            float pitch = Mathf.Asin(Mathf.Clamp(-forward.Y, -1, 1));
            var axis = Vector3.Up.Cross(forward).Normalized();
            if (!axis.IsZeroApprox()) SetOrientation(chest, new Basis(axis, Mathf.DegToRad(7) - pitch) * current, weight);
        }
        Add("neck", -.064f * weight);
        RunSide(true, phase, weight, turn, facing, reference);
        RunSide(false, (phase + .5f) % 1, weight, turn, facing, reference);
    }
    void RunSide(bool left, float phase, float weight, float turn, int facing, MotionReferenceRetargeter? reference)
    {
        int sign = left ? 1 : -1;
        float swing = RunStride.Swing(phase);
        if (ids.TryGetValue(left ? "handL0" : "handR0", out int arm) &&
            ids.TryGetValue(left ? "handL1" : "handR1", out int elbow) &&
            ids.TryGetValue(left ? "handL2" : "handR2", out int hand))
        {
            // Anime "girl run": elbows tucked against the ribs, forearms
            // flared outward at waist height, open hands palm-down. The
            // flare swings with the stride instead of pumping fists forward.
            // In each hop the arms float a little away from the body.
            float armCycle = reference?.Signal(MotionReferenceRetargeter.Arm, phase) ?? -swing;
            float air = RunStride.Air(phase);
            float angle = Mathf.DegToRad(-4 + 9 * armCycle);
            var upper = new Vector3((.06f + .1f * air) * sign, -MathF.Cos(angle), MathF.Sin(angle)).Normalized();
            var outward = new Vector3((1 + .3f * armCycle + .35f * air) * sign, -.05f, .55f).Slide(upper).Normalized();
            float flex = Mathf.DegToRad(62 + 8 * armCycle - 5 * air);
            var lower = upper * MathF.Cos(flex) + outward * MathF.Sin(flex);
            Aim(arm, elbow, character * upper, weight);
            Aim(elbow, hand, character * lower, weight);
            // Fingers flick outward and palm-down, like a small flap. Use only
            // components across the forearm so the wrist always keeps a ~20° break.
            var flap = new Vector3(sign, 0, 0).Slide(lower).Normalized() * .3f + Vector3.Down.Slide(lower).Normalized() * .22f;
            if (ids.TryGetValue(left ? "middleL0" : "middleR0", out int knuckle))
                Aim(hand, knuckle, character * (lower + flap), weight);
            Grip(left, .1f * weight);
        }
        var leg = left ? Leg("footL0", "footL1", "footL2") : Leg("footR0", "footR1", "footR2");
        if (leg is not { } l) return;
        var (a, b, toe) = RunStride.Recovery(phase);
        if (reference != null)
        {
            // Preserve measured timing within the shorter high-heel swing envelope.
            float u = .5f + .5f * reference.Signal(MotionReferenceRetargeter.Thigh, phase);
            float v = .5f + .5f * reference.Signal(MotionReferenceRetargeter.Knee, phase);
            a = float.Lerp(a, -8 + 30 * u, .70f);
            b = float.Lerp(b, 12 + 48 * v, .66f);
            toe = float.Lerp(toe, 21 * v, .65f);
        }
        var thigh = character * new Vector3(.09f * sign, -MathF.Cos(Mathf.DegToRad(a)), MathF.Sin(Mathf.DegToRad(a)));
        // A bent recovering knee flicks the heel outward (girl-run splay).
        float flick = Math.Clamp((b - 20) / 40, 0, 1);
        var shin = character * new Vector3((.04f + .3f * flick) * sign, -MathF.Cos(Mathf.DegToRad(a-b)), MathF.Sin(Mathf.DegToRad(a-b)));
        if (phase <= RunStride.Stance)
        {
            (thigh, shin) = Plant(l, phase, turn, facing);
            toe = 0;
        }
        else if (phase < .445f || phase > .89f)
        {
            // Continue the horizontal sweep just past toe-off and before
            // touchdown; freezing either boundary results in a visible skid.
            var support = Plant(l, phase < .445f ? phase : phase - 1, turn, facing);
            float blend = MotionDynamics.Smooth(phase < .445f ? (phase - RunStride.Stance - .014f) / .066f : (.986f - phase) / .096f);
            thigh = support.Upper.Lerp(thigh, blend);
            shin = support.Lower.Lerp(shin, blend);
            toe *= blend;
        }
        Aim(l.Thigh, l.Shin, thigh, weight);
        Aim(l.Shin, l.Foot, shin, weight);
        Align(l.Foot, -Mathf.DegToRad(toe), weight);
    }
    (Vector3 Upper, Vector3 Lower) Plant(Stance leg, float phase, float turn, int facing, bool sprint = false)
    {
        var start = rig.GetBoneGlobalPose(leg.Thigh).Origin;
        var ankle = rig.GetBoneGlobalRest(leg.Foot).Origin;
        // Project the support sweep into screen X. During a reversal the
        // character turns through zero yaw, so never divide by sin(0).
        var forward = character.Z;
        float projection = MathF.Max(.6f, facing * MathF.Sin(turn));
        float sweep = sprint ? SprintStride.Sweep(phase) : RunStride.Sweep(phase);
        var target = ankle + forward * (sweep * height / projection);
        var delta = target - start;
        float a = rig.GetBoneRest(leg.Shin).Origin.Length(), b = rig.GetBoneRest(leg.Foot).Origin.Length();
        float d = Math.Clamp(delta.Length(), MathF.Abs(a-b) + .0001f, a + b);
        var axis = delta.Normalized();
        float along = (a * a - b * b + d * d) / (2 * d);
        var knee = axis * along + forward.Slide(axis).Normalized() * MathF.Sqrt(MathF.Max(0, a * a - along * along));
        return (knee.Normalized(), (delta - knee).Normalized());
    }
    void Aim(int id, int child, Vector3 direction, float weight)
    {
        var basis = rig.GetBoneGlobalPose(id).Basis.Orthonormalized();
        var from = (basis * rig.GetBoneRest(child).Origin).Normalized();
        var goal = new Basis(new Quaternion(from, direction.Normalized())) * basis;
        SetOrientation(id, goal, weight);
    }
}
