using System;
using DesktopPet.Core;
using DesktopPet.Behavior;
using Godot;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    void CompanionPose(PetMotion body)
    {
        if (rousing > 0 && body.Dragging)
        {
            float wake = MathF.Sin(MathF.PI * rousing / .78f);
            pose.Add("neck", -.15f * wake);
            foreach (var side in sides)
                if (!body.LimbHeld || body.Grip.Left != (side.Sign > 0))
                    pose.Add(side.Arm, -.4f * wake, 0, .68f * side.Sign * wake);
        }
        if (!body.Busy && body.Habit == Habit.None) return;
        float tilt = body.Tilt, look = body.Glance, nod = body.Nod, curl = body.Curl;
        float effort = body.Effort, t = body.PlayTime;
        float push = body.Play == PlayPhase.Push ? MotionDynamics.Smooth(t / .16f) : 0;
        float tug = body.Play == PlayPhase.Pull ? MotionDynamics.Smooth(t / .16f) : 0;
        float pant = body.Play == PlayPhase.Pant ? MotionDynamics.Smooth(t / .22f) * MotionDynamics.Smooth((2 - t) / .32f) : 0;
        float hang = body.Play == PlayPhase.Hang ? 1 : 0;
        float stretch = body.Stretch;
        float effortLean = (.35f + .09f * effort) * push - (.30f + .16f * effort) * tug;
        float slump = pant * (.68f + .095f * MathF.Sin(13 * t));
        if (body.Play == PlayPhase.Recoil)
        {
            float jolt = MathF.Sin(t * 12) * MathF.Exp(-3 * t);
            pose.Add("spine", -.5f * jolt);
            pose.Add("head", .32f * jolt);
        }
        // The authored Sleep clip is seated. Roll the pelvis onto the side,
        // fold knees toward the chest and leave room for the grounded cheek.
        if (curl > 0)
        {
            pose.Add("hips", 0, 0, 1.62f * curl);
        }
        pose.Add("spine", .17f * look + .11f * nod + .25f * curl + .58f * (effortLean + slump) - .12f * stretch);
        pose.Add("chest", .10f * look + .12f * nod + .21f * curl + .42f * (effortLean + slump));
        pose.Add("neck", .19f * look + .18f * nod + .05f * pant - .13f * hang - .24f * curl, -.26f * curl, -.06f * tilt);
        pose.Add("head", .33f * look + .35f * nod + .12f * push - .20f * hang - .14f * stretch - .22f * curl, -.33f * curl, -.1756f * tilt);
        foreach (var s in sides)
        {
            float beat = s.Sign * MathF.Sin(t * MathF.Tau / (body.Play == PlayPhase.Pull ? .45f : .71f));
            string suffix = s.Sign > 0 ? "L" : "R";
            pose.Add("clavicle" + suffix, 0, 0, s.Sign * (.34f * hang - .22f * pant + .12f * stretch));
            pose.Add(s.Wing, .18f * pant, s.Sign * (1.34f * curl + .16f * pant), -s.Sign * (.52f * pant + .47f * curl));
            pose.Add("wing" + suffix + "1", .12f * pant, s.Sign * .34f * curl, -s.Sign * .25f * pant);
            pose.Add(s.Thigh, -.4f * pant + (.51f * beat + .12f) * (push + tug));
            pose.Add(s.Knee, .56f * pant + (.33f - .29f * beat) * (push + tug));
            pose.Add(s.Foot, -.17f * pant);
            pose.Add(s.Arm, -.83f * stretch, 0, s.Sign * (1.65f * stretch - .22f * curl));
            pose.Add(s.Elbow, -.24f * stretch);
        }
    }
}

internal sealed partial class LimbIkController
{
    void BalanceOnCursor(PetMotion body)
    {
        // The rotating shoulders are not at the centre of the pendulum.
        // Move the hanging mass toward the pin by just the missing reach.
        Vector3 offset = default;
        foreach (var l in limbs)
        {
            if (l.Leg || !contactFrames.TryGetValue(l.End, out var bind)) continue;
            var shoulder = World(l.A) + offset;
            var d = Goal(body.ContactPoint, shoulder.Z) - shoulder;
            float reach = Reach(l) + bind.Offset.Length() * pixels;
            if (body.Play == PlayPhase.Push)
            {
                var palmAxis = Vector3.Up;
                d += Vector3.Down * (.045f * size * l.Sign) - palmAxis * (bind.Offset.Length() * pixels);
                reach = Reach(l);
            }
            offset += d - d.LimitLength(.955f * reach);
        }
        pose.ShiftWorld(offset.LimitLength(.08f * size));
    }
    // Ladylike seat on the lip: knees together, the right leg crossed over the
    // left with its shin hanging diagonally in front and the toe pointed.
    // Positive world Z points toward the viewer; +X is her left while seated.
    public float SeatSwing { get; set; }
    void SitOnEdge(float w, PetMotion body)
    {
        if (body.Habit == Habit.DuckSit) { DuckLegs(w); return; }
        foreach (var leg in limbs)
        {
            if (!leg.Leg) continue;
            float s = leg.Sign;
            bool top = !leg.Left;
            var thigh = top ? new Vector3(-.26f * s, .20f, 1) : new Vector3(-.06f * s, -.036f, 1);
            var shin = top ? new Vector3(.10f * s, -1, .30f) : new Vector3(-.022f * s, -1, .084f);
            var toe = top ? new Vector3(.04f * s, -.75f, .65f) : new Vector3(0, -.84f, .55f);
            if (top && SeatSwing > 0)
            {
                float beat = MathF.Tau * 2.4f * SeatSwing;
                float arc = DailyMotion.Pulse(SeatSwing, 0, .21f, .64f, 1);
                // Keep the upper boot in front of the supporting shin.
                shin.X += arc * .16f * MathF.Sin(beat - .22f);
                shin.Z += arc * (.18f + .26f * MathF.Sin(beat));
                toe.Z += arc * (.08f + .22f * MathF.Sin(beat - .55f));
            }
            pose.PointAt(leg.A, leg.B, LocalAxis(thigh), w);
            pose.PointAt(leg.B, leg.End, LocalAxis(shin), w);
            if (leg.Tip >= 0) pose.PointAt(leg.End, leg.Tip, LocalAxis(toe), w);
        }
    }
    void CurlUp(PetMotion body)
    {
        float w = body.Curl;
        var hips = PelvisAxes();
        if (!ids.TryGetValue("head", out var headId)) return;
        var head = World(headId);
        if (ids.TryGetValue("HairNapeR", out var hair))
        {
            var basePose = rig.GetBoneGlobalPose(hair).Basis;
            pose.Orient(hair, new Basis(LocalAxis(Vector3.Back), .39f * w) * basePose);
        }
        foreach (var side in new[] { "L", "R" })
        {
            if (!ids.TryGetValue("wing" + side + "0", out int wing)) continue;
            var trim = new Basis(Vector3.Up, side == "L" ? .67f : -2.69f);
            var tuck = new Basis(Vector3.Back, side == "L" ? 1.05f : .86f) * trim;
            pose.Orient(wing, rig.GlobalBasis.Orthonormalized().Transposed() * tuck * rig.GetBoneGlobalRest(wing).Basis, w);
        }
        // The leg nearer the sky is the upper one of the stack.
        bool leftOnTop = true;
        foreach (var l in limbs)
            if (l.Leg && l.Left) leftOnTop = World(l.A).Y >= World(limbs.Find(x => x.Leg && !x.Left).A).Y;
        foreach (var l in limbs)
        {
            if (l.Leg)
            {
                // Curled on her side: knees drawn up toward the chest, both legs
                // stacked, the upper one a little further forward. Bend only in
                // the pelvis' own sagittal plane: its sideways axis points at the
                // sky once she lies down, which used to lift the legs into the air.
                var down = -hips.Y;
                var forwardAxis = hips.Z.Normalized();
                bool upper = l.Left == leftOnTop;
                float hip = Mathf.DegToRad(upper ? 118 : 108);
                float knee = Mathf.DegToRad(upper ? 125 : 118);
                Vector3 At(float angle) => down * MathF.Cos(angle) + forwardAxis * MathF.Sin(angle);
                pose.PointAt(l.A, l.B, At(hip), w);
                pose.PointAt(l.B, l.End, At(hip - knee), w);
                if (l.Tip >= 0) pose.PointAt(l.End, l.Tip, At(hip - knee - .35f), w);
                continue;
            }
            // Stack both hands against the lower cheek. Bend the elbows back
            // toward the rib cage and keep the fingers turned toward the face.
            var cheek = head + size * new Vector3(.01f + l.Sign * .009f, -.045f + l.Sign * .008f, .079f + .014f * l.Sign);
            var palm = Frame(Vector3.Left + Vector3.Up * .16f, Vector3.Back * l.Sign);
            Contact(l, cheek, palm, Vector3.Right + Vector3.Back * .76f - Vector3.Up * .12f, w, false);
            DrapeSleeve(l, Vector3.Right + Vector3.Back * .43f + Vector3.Up * .28f, w);
            pose.Grip(l.Left, w * .26f);
        }
    }
    void PlayContact(Limb l, PetMotion body)
    {
        var root = World(l.A);
        float w = body.ContactWeight;
        var target = body.ContactPoint;
        var push = body.Game == Intent.Push;
        var hang = body.Game == Intent.Latch;
        var toward = Vector3.Right * body.Facing;
        if (push) target.Y += .045f * size * l.Sign;
        // Both middle knuckles project onto the same global cursor point.
        // Stagger them in depth. Keep the hanging elbows outside the face.
        var point = Goal(target, root.Z);
        float depth = hang ? size * (.098f + .017f * l.Sign) : size * .035f;
        float reach = Reach(l) + (contactFrames.TryGetValue(l.End, out var bind) ? bind.Offset.Length() * pixels : 0);
        float room = MathF.Sqrt(MathF.Max(0, reach * reach * .994f - root.DistanceSquaredTo(point)));
        point.Z += MathF.Min(depth, room);
        var grip = Frame((point - root).Normalized(), hang ? Vector3.Right : Vector3.Up);
        var pole = hang ? new Vector3(l.Sign, -.23f, .48f) : Vector3.Down - toward * .24f + Vector3.Back * .16f;
        if (push && palmLocal.TryGetValue(l.End, out var local))
        {
            // Y points along the fingers, Z through the palm into the wall.
            // Map this frame back through each hand's own rest-space axes.
            var worldWrist = Frame(Vector3.Up, Vector3.Up.Cross(toward)) * local.Transposed();
            Solve(l, point - Vector3.Up * (bind.Offset.Length() * pixels), LocalAxis(pole), w);
            pose.Orient(l.End, rig.GlobalBasis.Orthonormalized().Transposed() * worldWrist, w);
            SpreadAgainstWall(l, toward, w);
        }
        else
        {
            Contact(l, point, grip, pole, w, pinToEdge: false);
            pose.Grip(l.Left, .90f * w);
        }
        DrapeSleeve(l, Vector3.Down + Vector3.Right * (.45f * l.Sign), w);
    }

    void SpreadAgainstWall(Limb l, Vector3 toward, float weight)
    {
        string side = l.Left ? "L" : "R";
        var across = Vector3.Up.Cross(toward) * l.Sign;
        foreach (var (role, spread) in new[] { ("thumb", -.48f), ("index", -.14f), ("middle", 0f), ("ring", .08f), ("little", .18f) })
        {
            string key = role + side;
            if (!ids.TryGetValue(key + 0, out int first) || !ids.TryGetValue(key + 1, out int middle) ||
                !ids.TryGetValue(key + 2, out int last)) continue;
            var extend = Vector3.Up + across * spread;
            pose.PointAt(first, middle, LocalAxis(extend), weight);
            pose.PointAt(middle, last, LocalAxis(extend + toward * .035f), weight);
        }
    }
    void RestOnKnees(Limb l, PetMotion body)
    {
        if (!ids.TryGetValue(l.Left ? "footL1" : "footR1", out int knee)) return;
        float w = MotionDynamics.Smooth(body.PlayTime / .18f) * MotionDynamics.Smooth((2 - body.PlayTime) / .24f);
        var point = World(knee) + Vector3.Up * size * .045f;
        Contact(l, point, Frame(Vector3.Down, Vector3.Right), Vector3.Back - Vector3.Right * body.Facing, w, false);
        pose.Grip(l.Left, .36f * w);
    }
}
