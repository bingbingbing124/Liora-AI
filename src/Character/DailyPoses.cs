using System;
using DesktopPet.Core;
using static DesktopPet.Core.DailyMotion;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    // The same sample drives the face and final pose. No local timer survives
    // a grab, a change of posture, or the director releasing the performance.
    void DailyPose(PoseSample sample, DailyMotion motion)
    {
        float t = sample.Position / motion.Seconds;
        float w = sample.Weight;
        if (sample.Clip.Prop != null)
        {
            float busy = Pulse(t, 0, .16f, .8f, 1);
            float lean = sample.Clip.Id switch
            {
                "play_console" => .145f * MathF.Sin(t * 3 * MathF.Tau),
                "book_peek" => .32f * Pulse(t, .34f, .46f, .55f, .69f),
                "check_mirror" => .11f * MathF.Sin(16 * t),
                "taste_ice" => -.17f,
                _ => 0
            };
            pose.Add("chest", .04f * busy, 0, lean * busy);
            pose.Add("head", .08f * busy, 0, .45f * lean * busy);
            return;
        }
        switch (sample.Clip.Id)
        {
            case "loosen":
                foreach (var s in sides)
                {
                    float phase = t - (s.Sign > 0 ? 0 : .065f);
                    float lift = Pulse(phase, 0, .24f, .33f, .67f);
                    float fall = Pulse(phase, .36f, .65f, .68f, .93f);
                    pose.Add(s.Sign > 0 ? "clavicleL" : "clavicleR", 0, s.Sign * .13f * fall * w,
                        s.Sign * (.24f * lift - .085f * fall) * w);
                    pose.Add(s.Arm, -.09f * fall * w, 0, s.Sign * (.12f * lift + .09f * fall) * w);
                }
                break;
            case "stretch_up":
                float rise = Pulse(t, .03f, .42f, .62f, .98f) * w;
                float arch = Pulse(t, .2f, .49f, .57f, .88f) * w;
                pose.Add("chest", -.13f * arch, 0, .045f * arch);
                pose.Add("neck", -.12f * arch);
                foreach (var s in sides)
                {
                    float lead = Pulse(t, 0, .23f, .71f, 1) * w;
                    pose.Add(s.Sign > 0 ? "clavicleL" : "clavicleR", 0, 0, s.Sign * .23f * rise);
                    pose.Add(s.Arm, -.42f * lead, 0, s.Sign * (1.94f * rise + .19f * lead));
                    pose.Add(s.Elbow, .16f * rise, -s.Sign * .34f * rise);
                    pose.Add(s.Hand, -.16f * arch);
                }
                break;
            case "offer_hand":
                float reach = Pulse(t, .05f, .36f, .54f, .93f) * w;
                pose.Add("handL0", -.34f * reach, -.20f * reach);
                if (joints.TryGetValue("handL2", out int wrist) && joints.TryGetValue("middleL0", out int finger) &&
                    joints.TryGetValue("handL1", out int elbow) && skeleton.GetBoneParent(finger) == wrist)
                {
                    var along = skeleton.GetBoneGlobalPose(wrist).Origin - skeleton.GetBoneGlobalPose(elbow).Origin;
                    if (!along.IsZeroApprox()) pose.PointAt(wrist, finger, along.Normalized() + Godot.Vector3.Up * .22f, .88f * reach);
                }
                break;
            case "listen_in":
                float lean = Pulse(t, .02f, .32f, .66f, .98f) * w;
                pose.Add("spine", .136f * lean);
                pose.Add("neck", -.075f * lean, 0, -.09f * lean);
                pose.Add("head", .126f * w * Pulse(t, .46f, .57f, .58f, .74f));
                break;
            case "bashful":
                float tuck = Pulse(t, .08f, .4f, .6f, .96f) * w;
                pose.Add("neck", .105f * tuck);
                pose.Add("head", .23f * tuck, -.24f * w * Pulse(t, 0, .26f, .53f, .9f), -.09f * tuck);
                pose.Add("clavicleL", 0, -.14f * tuck, .18f * tuck);
                pose.Add("clavicleR", 0, .14f * tuck, -.18f * tuck);
                break;
            case "blink_tilt":
                float tilt = Pulse(t, .17f, .47f, .65f, .97f) * w;
                pose.Add("neck", 0, 0, .075f * tilt);
                pose.Add("head", -.054f * tilt, .078f * tilt, .17f * tilt);
                break;
            case "wing_flick":
                foreach (var s in sides)
                {
                    float u = t - (s.Sign > 0 ? 0 : .09f);
                    float Flick(float x) => w * (Pulse(x, 0, .18f, .2f, .4f) - .42f * Pulse(x, .22f, .4f, .41f, .58f)
                        + .27f * Pulse(x, .43f, .57f, .58f, .78f));
                    string side = s.Sign > 0 ? "L" : "R";
                    pose.Add("wing" + side + "1", 0, .21f * s.Sign * Flick(u), .34f * s.Sign * Flick(u));
                    for (int i = 0; i < 4; i++)
                        pose.Add("wingRays" + side + i, 0, 0, .18f * s.Sign * Flick(u - .025f * (i + 1)));
                }
                break;
            case "seat_ease":
                float settle = Pulse(t, 0, .44f, .63f, 1) * w;
                pose.Add("spine", -.092f * settle, .047f * settle, .055f * settle);
                pose.Add("head", .055f * settle, 0, .107f * settle);
                break;
        }
    }
}
