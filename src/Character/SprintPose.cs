using System;
using Godot;

namespace DesktopPet.Character;

internal sealed partial class BonePoseLayer
{
    // Separate envelope: never amplify a retargeted reference or alter the jog clock.
    public void Sprint(float phase, float weight, float turn, int facing)
    {
        float twist = .14f * RunStride.Swing(phase);
        Shift(0, SprintStride.Bounce(phase) * weight);
        Add("hips", 0, -twist * weight);
        Add("spine", .17f * weight, 1.15f * twist * weight);
        Add("chest", .15f * weight, twist * weight);
        if (ids.TryGetValue("chest", out int chest))
        {
            var current = rig.GetBoneGlobalPose(chest).Basis.Orthonormalized();
            var forward = current * rig.GetBoneGlobalRest(chest).Basis.Orthonormalized().Transposed() * character.Z;
            var axis = Vector3.Up.Cross(forward).Normalized();
            float pitch = Mathf.Asin(Math.Clamp(-forward.Y, -1, 1));
            if (!axis.IsZeroApprox()) SetOrientation(chest, new Basis(axis, Mathf.DegToRad(19) - pitch) * current, weight);
        }
        Add("neck", -.19f * weight);
        Side("L", 1, phase);
        Side("R", -1, (phase + .5f) % 1);

        void Side(string side, int sign, float t)
        {
            float drive = -MathF.Cos((t + .095f) * Mathf.Tau);
            if (ids.TryGetValue("hand" + side + "0", out int arm) &&
                ids.TryGetValue("hand" + side + "1", out int elbow) &&
                ids.TryGetValue("hand" + side + "2", out int hand))
            {
                // Anime "airplane run": both arms swept back and out like her
                // wings, elbows almost straight, open palms facing down, with
                // a small flap in time with the stride.
                var upper = new Vector3(.55f * sign, -.45f + .08f * drive, -.70f).Normalized();
                var up = new Vector3(0, 1, .25f).Slide(upper).Normalized();
                float bend = Mathf.DegToRad(15 + 4 * drive);
                var lower = upper * MathF.Cos(bend) + up * MathF.Sin(bend);
                Aim(arm, elbow, character * upper, weight);
                Aim(elbow, hand, character * lower, weight);
                if (ids.TryGetValue("middle" + side + "0", out int knuckle))
                    Aim(hand, knuckle, character * (lower + up * .12f), weight);
                Grip(sign > 0, .05f * weight);
            }
            string key = "foot" + side;
            if (Leg(key + "0", key + "1", key + "2") is not { } leg) return;
            var (thigh, knee, toe) = SprintStride.Recovery(t);
            Vector3 Shaft(float angle, float lateral) => character * new Vector3(sign * lateral,
                -MathF.Cos(Mathf.DegToRad(angle)), MathF.Sin(Mathf.DegToRad(angle)));
            var a = Shaft(thigh, .13f);
            var b = Shaft(thigh - knee, .05f);
            if (t < .424f || t > .87f)
            {
                var support = Plant(leg, t > .87f ? t - 1 : t, turn, facing, true);
                float w = MotionDynamics.Smooth(t > .87f ? (.995f - t) / .125f : (t - SprintStride.Stance) / .114f);
                a = support.Upper.Lerp(a, w);
                b = support.Lower.Lerp(b, w);
                toe *= w;
            }
            Aim(leg.Thigh, leg.Shin, a, weight);
            Aim(leg.Shin, leg.Foot, b, weight);
            Align(leg.Foot, -Mathf.DegToRad(toe), weight);
        }
    }
}
