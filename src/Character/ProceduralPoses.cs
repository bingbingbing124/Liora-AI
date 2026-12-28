using System;
using System.Collections.Generic;
using DesktopPet.Core;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    // Roles, not GLB names. All joint IDs come from the active rig profile.
    readonly record struct Side(float Sign, string Arm, string Elbow, string Hand, string Thigh, string Knee, string Foot,
        string Ear, string Hair, string Wing);
    static readonly Side[] sides = [
        new(1, "handL0", "handL1", "handL2", "footL0", "footL1", "footL2", "EarL", "HairNapeL", "WingBaseL"),
        new(-1, "handR0", "handR1", "handR2", "footR0", "footR1", "footR2", "EarR", "HairNapeR", "WingBaseR")
    ];
    void ApplyMotion(PetMotion body, float breath)
    {
        bool absorbing = states.Physics == OverrideState.Landing;
        if (motion.Climb > .001f && !graph.NativeClimb && !absorbing) Climb(body, motion.Climb);
        if (body.GrabbingPointer)
        {
            float w = body.ReachBlend;
            float low = MotionDynamics.Smooth((body.PointerTarget.Y - body.Center.Y + body.HalfHeight * .4f) / (body.HalfHeight * .54f));
            pose.Absorb(w * low * .16f);
            float lean = (12.1f - .25f * body.Tap) * (MathF.PI / 180) * w;
            pose.Add("spine", lean * .62f);
            pose.Add("chest", lean * .38f);
            pose.Add("neck", -.49f * lean);
        }
        else if (motion.Trot > .001f && !absorbing && !body.Climbing && body.Grounded && !body.Dragging && !body.Peeking)
        {
            if (sprint < .999f) pose.Run(stride, motion.Trot * (1 - sprint), turn, body.Facing, graph.Reference);
            if (sprint > .001f) pose.Sprint(stride, motion.Trot * sprint, turn, body.Facing);
        }
        if (motion.Drag + motion.Air > .001f) Suspended(body, motion.Drag, motion.Air * (graph.NativeFlight ? .18f : 1));
        if (body.Pounce is PouncePhase.Jump or PouncePhase.Fly)
        {
            float bank = -.32f * MathF.Tanh(body.Velocity.X / 230) * (1 - MotionDynamics.Smooth(body.ReachBlend));
            pose.Add("spine", 0, 0, .62f * bank);
            pose.Add("chest", 0, 0, .38f * bank);
            pose.Add("neck", 0, 0, -.32f * bank);
        }
        float landing = absorbing ? body.LandingCompression / .20f : 0;
        if (absorbing && !graph.NativeLanding) Cushion(body, landing);
        if (body.Preparing) Cushion(body, body.Crouch * .47f);

        // Only hair and wings use the angular lag; cloth and dragon tail
        // follow their own desktop-space particles after the body pass.
        float wind = motion.Vertical * (motion.Air + motion.Drag);
        foreach (var side in sides)
        {
            pose.Add(side.Hair, .022f * breath + .24f * wind, 0, -.45f * motion.Hair);
            pose.Add(side.Ear, .22f * wind, 0, -.46f * motion.Wing);
            pose.Add(side.Wing, .02f * breath + .16f * wind, 0, side.Sign * (.17f * motion.Air + .09f * landing) - .2f * motion.Wing);
        }
        WingPose(body);
    }
    float mantlePhase;
    void Climb(PetMotion body, float weight)
    {
        if (body.Climbing) mantlePhase = body.Mantle;
        else if (body.Grounded) mantlePhase = 1;
        float mantle = MotionDynamics.Smooth(mantlePhase);
        float over = MathF.Sin(MathF.PI * mantle);
        float shift = -body.Facing * body.Stroke.WeightShift * (1 - mantle);
        pose.Shift(.014f * shift * weight, 0, (.038f * over - .008f * (1 - mantle)) * weight);
        pose.Add("hips", 0, .115f * shift * weight, .067f * shift * weight);
        pose.Add("spine", (.12f + .3f * over) * weight, -.18f * shift * weight, -.085f * shift * weight);
        pose.Add("chest", .14f * over * weight, -.08f * shift * weight);
        pose.Add("neck", (-.20f + .2f * mantle) * weight);
        pose.Add("head", (-.17f + .21f * mantle) * weight);
        foreach (var s in sides)
        {
            bool near = s.Sign == -body.Facing;
            float reach = near ? body.Stroke.Left : body.Stroke.Right;
            float high = float.Lerp(reach, 1 - mantle, MotionDynamics.Smooth(mantlePhase * 5));
            float step = near ? body.Stroke.Right : body.Stroke.Left;
            float support = weight * (1 - MotionDynamics.Smooth((mantle - .65f) / .35f));
            pose.Add(s.Arm, -(1.04f + 1.16f * high - .68f * mantle) * support, 0, -.47f * s.Sign * support);
            pose.Add(s.Elbow, -(1.05f - .84f * high) * support);
            pose.Add(s.Hand, (.36f - .49f * high) * support);
            float knee = (.94f + .82f * step + .49f * over * (near ? 1 : 0)) * support;
            pose.Add(s.Thigh, -knee, 0, .09f * s.Sign * support);
            pose.Add(s.Knee, knee * 1.27f);
            pose.Add(s.Foot, -.27f * knee);
        }
    }
    void Suspended(PetMotion body, float drag, float air)
    {
        float w = drag + air;
        float free = 1 - body.Touchdown;
        float vertical = motion.Vertical;
        float drift = motion.Bank * air;
        float pitch = motion.Pitch * air;
        float flutter = MathF.Sin(time * 10.2f);
        float falling = MathF.Max(0, vertical);
        float floatAtApex = 1 - MathF.Abs(vertical);
        // An inverted load travels up from the pelvis. The usual chest-first
        // cascade would double-drive the spine and oppose the hanging leg IK.
        float inverse = Modesty(body);
        float pelvis = float.Lerp(motion.Pelvis, .16f * body.TorsoLag, inverse);
        float spine = float.Lerp(motion.Pelvis * free - motion.Chest, -.55f * body.TorsoLag, inverse);
        pose.Add("hips", .07f * drag, 0, -pelvis * w * free);
        pose.Add("spine", .55f * pitch, 0, spine * w + drift * .55f);
        pose.Add("chest", .45f * pitch - .1f * drag, .08f * flutter * air, drift * .45f);
        pose.Add("neck", .16f * vertical * air, 0, -drift * .32f);
        pose.Add("head", (.19f * falling - .07f * floatAtApex) * air + .07f * drag, .28f * drift, .07f * flutter * drag);
        foreach (var s in sides)
        {
            float kick = s.Sign * MathF.Sin(time * 8.6f + .53f);
            float trail = (motion.Pelvis - motion.Thigh) * w;
            float flex = MathF.Max(0, kick) * .32f * drag + (.25f + .28f * floatAtApex + .13f * kick) * air;
            pose.Add(s.Thigh, (-.11f * drag - .18f * kick * w - .24f * air) * free, 0, (trail + s.Sign * (.07f * drag + .19f * air)) * free);
            pose.Add(s.Knee, (.15f * drag + flex + .34f * falling * air) * free, 0, (motion.Thigh - motion.Shin) * w * free);
            pose.Add(s.Foot, (.14f - .12f * kick) * w * free, 0, -.15f * motion.Shin * w * free);
            float spread = .24f + .44f * falling + .23f * floatAtApex + (body.Tumbling ? .18f : 0);
            pose.Add(s.Arm, -.17f * drag + (.21f * kick - .18f * falling) * air,
                0, s.Sign * (spread * air - .19f * drag) - .75f * motion.Thigh * w + .17f * flutter * air);
            pose.Add(s.Elbow, (-.28f + .13f * kick) * drag - (.42f + .18f * flutter * s.Sign) * air, 0, -.42f * motion.Shin * w);
        }
    }
    // The GLB's Idle/Breathe/Listen clips keep the bind A-pose: upper arms
    // ~24° out, straight elbows, palms forward. Relax them while standing, and
    // let them dangle towards world down while she is held by the body.
    float relaxWeight, hangWeight, hangSwing;
    void Relax(PetMotion body, float breath, float dt)
    {
        bool calm = body.Grounded && !body.Dragging && !body.Climbing && !body.Peeking && !body.Busy && !body.Reaching &&
            body.Habit == Habit.None && states.Physics == OverrideState.None &&
            states.Base is BaseState.Idle or BaseState.Breathe or BaseState.Listen;
        bool held = body.Dragging && !body.LimbHeld;
        relaxWeight = float.Lerp(relaxWeight, calm ? 1 : 0, 1 - MathF.Exp(-6 * dt));
        hangWeight = float.Lerp(hangWeight, held ? 1 : 0, 1 - MathF.Exp(-9 * dt));
        // Arms trail the pendulum slightly, then settle under gravity.
        hangSwing = float.Lerp(hangSwing, body.Angle, 1 - MathF.Exp(-5 * dt));
        float r = relaxWeight, h = hangWeight, w = r + h;
        if (w < .001f) return;
        foreach (var s in sides)
        {
            // Slow, slightly asymmetric drift so the stance never freezes.
            float drift = .035f * MathF.Sin(time * .71f + (s.Sign > 0 ? 0 : 2.1f)) + .02f * breath;
            // Positive roll × Sign abducts. Standing tucks the arms to the
            // skirt; held, Suspended() already adducts, so add less here and
            // counter-rotate by the lagged pendulum angle so they hang down.
            pose.Add(s.Arm, -.10f * r - .06f * h + drift * r, 0, s.Sign * (-.32f * r - .12f * h) + .8f * hangSwing * h);
            // Soft elbow, forearm turned so the palm faces the thigh.
            pose.Add(s.Elbow, -.30f * r - .15f * h - .5f * drift * r, s.Sign * .6f * w, s.Sign * -.2f * w);
            pose.Grip(s.Sign > 0, .32f * w);
        }
    }
    // Walk: an anime-style stroll with the hands clasped behind the back
    // (solved by LimbIkController.ClaspBehind), chest lifted, and the head
    // and shoulders swaying with each step.
    float strollWeight, strollClock;
    void Stroll(PetMotion body, float dt)
    {
        bool walking = states.Base == BaseState.Walk && body.Grounded && !body.Dragging && !body.Busy;
        strollWeight = float.Lerp(strollWeight, walking ? 1 : 0, 1 - MathF.Exp(-7 * dt));
        // The Walk clip restarts on entry; one step every 1.2 s (2.4 s loop).
        strollClock = walking ? strollClock + dt : 0;
        ik.BackClasp = strollWeight;
        float w = strollWeight;
        if (w < .001f) return;
        float step = MathF.Sin(MathF.Tau * strollClock / 1.2f);
        pose.Add("spine", -.03f * w, .04f * step * w, .025f * step * w);
        pose.Add("chest", -.07f * w, .05f * step * w);
        pose.Add("neck", .04f * w);
        pose.Add("head", .05f * w, -.05f * step * w, (.09f + .03f * step) * w);
    }
    // Seated: lean in a little toward the knees and tilt the head into the
    // propping hand (LimbIkController.SeatHand). Fades out as she curls up.
    void LadySeat(PetMotion body)
    {
        float w = MotionDynamics.Smooth(seatedWeight) * (1 - body.Curl);
        if (w < .001f) return;
        pose.Add("spine", .10f * w);
        pose.Add("chest", .06f * w);
        // While dozing the head rolls away from the hand and slips off it.
        pose.Add("head", 0, 0, (.12f - .30f * body.Nod) * w);
    }
    // Hung by a leg: curl up toward the thighs so the hands can keep the skirt
    // pinned (LimbIkController.GuardSkirt), chin tucked to look up at the hem.
    static float Modesty(PetMotion body) => body.HangingInverted
        ? MotionDynamics.Smooth((body.Inversion - .35f) / .5f) : 0;
    void HangModesty(PetMotion body)
    {
        float w = Modesty(body);
        if (w <= 0) return;
        pose.Add("spine", .35f * w);
        pose.Add("chest", .28f * w, 0, -.29f * body.TorsoLag * w);
        pose.Add("neck", -.10f * w, 0, -.6f * body.HeadLag * w);
        pose.Add("head", 0, 0, -.4f * body.HeadLag * w);
        // Hung by the tail: crane round to glare back up at whoever holds it.
        if (body.Grip.Part == GrabPart.Tail)
        {
            pose.Add("neck", -.22f * w, .25f * w);
            pose.Add("head", -.30f * w, .30f * w);
        }
    }

    // Held by the body: kick and paddle like a lifted kitten, frantic right
    // after the grab or while swung, calming to a gentle dangle. Held by the
    // head instead, she reaches up for the hand (LimbIkController.ReachHead)
    // with her knees drawn up together.
    float flail, headHold;
    bool wasHeld;
    void Kitten(PetMotion body, float dt)
    {
        bool held = body.Dragging && !body.LimbHeld && !body.Grounded;
        int id = pose.HeldBone;
        bool byHead = held && id >= 0 && (id == joints.GetValueOrDefault("head", -2) || id == joints.GetValueOrDefault("neck", -2));
        headHold = float.Lerp(headHold, byHead ? 1 : 0, 1 - MathF.Exp(-8 * dt));
        ik.HeadGrab = headHold;
        float shaken = MathF.Min(1, body.DragVelocity.Length() / (4 * body.HalfHeight));
        if (held && !wasHeld) flail = 1;
        wasHeld = held;
        flail = held ? MathF.Max(MathF.Max(.3f, shaken), flail - dt * .5f) : float.Lerp(flail, 0, 1 - MathF.Exp(-10 * dt));
        float k = MathF.Min(1, flail * MathF.Sqrt(body.GrabResistance)) * (1 - headHold), h = headHold;
        if (k + h < .001f) return;
        foreach (var s in sides)
        {
            float phase = time * MathF.Tau * 2.2f + (s.Sign > 0 ? 0 : MathF.PI);
            pose.Add(s.Thigh, (-.30f - .45f * MathF.Sin(phase)) * k - .70f * h, 0, -.08f * s.Sign * h);
            pose.Add(s.Knee, (.45f + .25f + .25f * MathF.Sin(phase + 1.2f)) * k + (1.3f + .1f * MathF.Sin(phase)) * h);
            pose.Add(s.Arm, (-.35f + .5f * MathF.Sin(phase * 1.1f + 1.6f)) * k, 0, s.Sign * .25f * k);
            pose.Add(s.Elbow, -.55f * k);
        }
        pose.Add("neck", -.10f * k);
        pose.Add("head", -.22f * k);
    }

    // Dizzy after a shaking: the body reels in slow circles over planted feet,
    // head lagging behind, arms out for balance (eyes swirl in Advance).
    void Reel(PetMotion body)
    {
        float w = body.Dizziness;
        if (w <= 0) return;
        float a = time * MathF.Tau * .9f;
        pose.Shift(.012f * MathF.Cos(a) * w, 0, .012f * MathF.Sin(a) * w);
        pose.Add("hips", 0, 0, .05f * MathF.Sin(a) * w);
        pose.Add("spine", .06f * MathF.Sin(a) * w, 0, -.08f * MathF.Cos(a) * w);
        pose.Add("chest", .04f * MathF.Sin(a + .6f) * w, 0, -.06f * MathF.Cos(a + .6f) * w);
        pose.Add("head", .10f * MathF.Sin(a + 1.2f) * w, 0, -.14f * MathF.Cos(a + 1.2f) * w);
        foreach (var s in sides)
        {
            pose.Add(s.Arm, -.10f * w, 0, s.Sign * .35f * w);
            pose.Add(s.Elbow, -.30f * w);
        }
    }
    void Cushion(PetMotion body, float landing)
    {
        pose.Absorb(body.Preparing ? .20f * landing : body.LandingCompression);
        pose.Add("spine", .36f * landing);
        pose.Add("chest", .22f * landing);
        pose.Add("neck", .14f * landing);
        pose.Add("head", .13f * landing);
        foreach (var s in sides)
        {
            pose.Add(s.Arm, -.53f * landing, 0, .38f * s.Sign * landing);
            pose.Add(s.Elbow, -.32f * landing);
        }
    }
}
