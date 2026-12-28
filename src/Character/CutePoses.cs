using System;
using DesktopPet.Core;
using Godot;

namespace DesktopPet.Character;

// Stylised arm placements layered over the clip, solved with the same
// two-bone IK as the contact poses. Weights are blended by CharacterAnimator.
internal sealed partial class LimbIkController
{
    // Walk: hands clasped at the small of the back, elbows out and back.
    public float BackClasp { get; set; }
    void ClaspBehind(Limb l, float w)
    {
        if (!ids.TryGetValue("hips", out int hips)) return;
        var axes = rig.GlobalBasis.Orthonormalized() * PelvisAxes();
        Vector3 left = axes.X.Normalized(), up = axes.Y.Normalized(), back = -axes.Z.Normalized();
        // Hands overlap slightly at the spine, just above the skirt waist.
        var target = World(hips) + size * (back * .10f + up * .05f - left * (l.Sign * .012f));
        var pole = left * l.Sign + back * .7f - up * .25f;
        Solve(l, target, LocalAxis(pole), w);
        pose.Grip(l.Left, .45f * w);
    }

    // Held upside down by one leg: both hands press the front skirt panels to
    // the top of the thighs so the hem cannot fall open, palms on the cloth and
    // fingers toward the feet. Everything else keeps hanging under gravity.
    void GuardSkirt(Limb l, PetMotion body)
    {
        float w = MotionDynamics.Smooth((body.Inversion - .35f) / .5f);
        if (w <= 0 || !ids.TryGetValue("hips", out int hips)) return;
        var pelvis = PelvisAxes();
        var world = rig.GlobalBasis.Orthonormalized() * pelvis;
        Vector3 left = world.X.Normalized(), toHead = world.Y.Normalized(), front = world.Z.Normalized();
        // Each hand pins the skirt to the outside of its own thigh root, fingers
        // running along the thigh. The front of the hip is taken by the raised
        // thigh itself, and a lower target is out of reach.
        var leg = limbs.Find(x => x.Leg && x.Left == l.Left);
        var knee = (World(leg.B) - World(leg.A)).Normalized();
        var target = World(leg.A) + size * (left * (l.Sign * .07f) + knee * .04f);
        var pole = left * l.Sign + toHead * .5f;
        Solve(l, target, LocalAxis(pole), w);
        if (l.Tip >= 0) pose.PointAt(l.End, l.Tip, LocalAxis(knee), w);
        pose.Grip(l.Left, .45f * w);
    }

    // Hung by the tail: both legs keep pointing up and kick in turn.
    public float Clock { get; set; }
    void KickUp(Limb l, PetMotion body)
    {
        float w = MotionDynamics.Smooth((body.Inversion - .35f) / .5f);
        if (w <= 0) { Dangle(l, body); return; }
        var hips = PelvisAxes();
        float kick = MathF.Sin(Clock * MathF.Tau * 1.8f + (l.Left ? 0 : MathF.PI)) * (.12f + .88f * body.Struggle);
        float trail = body.LegLag;
        var thigh = (-hips.Y + hips.Z * (.25f + .35f * kick)
            + hips.X * ((.09f + .13f * body.Struggle) * l.Sign + .64f * trail)).Normalized();
        var shin = (-hips.Y + hips.Z * (-.15f - .55f * MathF.Max(0, -kick)) + hips.X * trail).Normalized();
        pose.PointAt(l.A, l.B, thigh, w);
        pose.PointAt(l.B, l.End, shin, w);
    }

    // Held by the head: both hands reach up to grab the holding hand.
    public float HeadGrab { get; set; }
    void ReachHead(Limb l)
    {
        if (!ids.TryGetValue("head", out int head)) return;
        var target = World(head) + size * (Vector3.Up * .11f + Vector3.Right * (l.Sign * .03f));
        Solve(l, target, LocalAxis(Vector3.Right * l.Sign + Vector3.Down * .3f), HeadGrab);
        pose.Grip(l.Left, .6f * HeadGrab);
    }

    // Duck sit (ぺたん座り): seated on the surface, knees a little apart in
    // front, shins folded back and out so they lie beside the thighs. Folded
    // straight back the rigid shins ran through the thighs and the seat.
    void DuckLegs(float w)
    {
        foreach (var leg in limbs)
        {
            if (!leg.Leg) continue;
            float s = leg.Sign;
            pose.PointAt(leg.A, leg.B, LocalAxis(new Vector3(.21f * s, -.03f, 1)), w);
            pose.PointAt(leg.B, leg.End, LocalAxis(new Vector3(1.15f * s, -.05f, -1)), w);
            if (leg.Tip >= 0) pose.PointAt(leg.End, leg.Tip, LocalAxis(new Vector3(.9f * s, -.3f, -1)), w);
        }
    }

    // Seated companion pose (pairs with SitOnEdge): the left hand props the
    // chin with the elbow dropped toward the knees, the right hand rests on
    // the crossed right knee. World axes: +X her left, +Z toward the viewer.
    // Dozing: the chin spot is latched relative to the chest whenever the head
    // is up, so on each nod the hand stays (sagging a little) while the head
    // slips off it, until the nod snaps back onto the palm.
    Vector3 chinRest;
    void SeatHand(Limb l, PetMotion body, float w)
    {
        if (body.Habit == Habit.DuckSit)
        {
            // Duck sit: each palm rests on top of its own knee. Between the
            // knees there is no room for the hands without entering the legs.
            var ownKnee = World(limbs.Find(x => x.Leg && x.Left == l.Left).B);
            Solve(l, ownKnee + size * new Vector3(0, .09f, -.01f), LocalAxis(new Vector3(l.Sign, -.2f, -.4f)), w);
            pose.Grip(l.Left, .25f * w);
            return;
        }
        if (l.Left)
        {
            if (!ids.TryGetValue("head", out int head) || !ids.TryGetValue("chest", out int chest)) return;
            var chin = World(head) + size * new Vector3(-.012f, -.05f, .06f);
            var torso = rig.GlobalTransform * rig.GetBoneGlobalPose(chest);
            if (body.Nod < .02f) chinRest = torso.AffineInverse() * chin;
            else chin = torso * chinRest + Vector3.Down * (size * .03f * body.Nod);
            Solve(l, chin, LocalAxis(new Vector3(.25f, -1, .45f)), w);
            pose.Grip(true, .35f * w);
            return;
        }
        var crossed = limbs.Find(x => x.Leg && !x.Left);
        var knee = World(crossed.B) + size * new Vector3(0, .028f, .01f);
        Solve(l, knee, LocalAxis(new Vector3(-.6f, -.2f, -.5f)), w);
        pose.Grip(false, .2f * w);
    }
}
