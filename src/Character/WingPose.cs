using System;
using DesktopPet.Core;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    void WingPose(PetMotion body)
    {
        if (flapWeight < .001f && sprint < .001f && body.Inversion < .001f) return;
        float phase = body.WingPhase;
        float w = flapWeight * (body.Gliding ? .72f : 1);
        foreach (var s in sides)
        {
            float sign = s.Sign;
            string suffix = sign > 0 ? "L" : "R";
            // The main arm leads the four rays. Mirror world-space rotations
            // before mapping each one into its own rest frame.
            float stroke = MathF.Cos(phase);
            float fold = MathF.Max(0, -MathF.Sin(phase));
            pose.Add("wing" + suffix + "0", -.08f * w, sign * (.43f * sprint + (.22f * fold - .23f) * w),
                sign * ((.21f + stroke * .76f) * w - .12f * sprint + .32f * body.Inversion));
            pose.Add("wing" + suffix + "1", -.12f * w, sign * (.17f * sprint + fold * .25f * w),
                sign * ((.22f * MathF.Cos(phase - .58f) - .18f) * w - .13f * sprint));
            for (int i = 0; i < 4; i++)
                pose.Add("wingRays" + suffix + i, .085f * w * MathF.Sin(phase - i * .18f),
                    sign * .12f * sprint, sign * w * (.17f * MathF.Cos(phase - .75f - .11f * i) + i * .055f));
            if (flapWeight < .001f) continue;
            float dangle = flapWeight * (1 - body.Touchdown);
            float kick = .07f * sign * MathF.Sin(phase * .5f);
            pose.Add(s.Thigh, (-.16f - kick) * dangle, 0, sign * .055f * dangle);
            pose.Add(s.Knee, (.55f + kick) * dangle);
            pose.Add(s.Foot, .17f * dangle);
            pose.Add(s.Arm, -.16f * dangle, 0, sign * (.19f + .09f * stroke) * dangle);
            pose.Add(s.Elbow, -.35f * dangle);
        }
        pose.Add("spine", flapWeight * (.11f + .05f * MathF.Sin(phase)));
    }
}
