using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;
using Vec = System.Numerics.Vector3;

namespace DesktopPet.Character;

// Called inside PetPoseModifier, after the animation sample and additive
// spine motion but before the cloth solver observes the final thigh pose.
internal sealed partial class LimbIkController
{
    readonly record struct Limb(int A, int B, int End, int Tip, bool Left, bool Leg, GrabPart Part)
    {
        public float Sign => Left ? 1 : -1;
    }
    readonly Skeleton3D rig;
    readonly Node3D pivot;
    readonly float meshFloor;
    readonly BonePoseLayer pose;
    readonly Dictionary<string, int> ids;
    readonly List<Limb> limbs = [];
    readonly float[] handToDistal = new float[2];
    readonly List<PickBone> picks = [];
    readonly int[] tail;
    readonly Vector3 tailEnd, forward;
    Point center;
    float size, pixels;
    public Point ArmLengths { get; private set; }
    public (Point Left, Point Right) Fingertips { get; private set; }
    public Vector3 LeftPalm { get; private set; }
    public Vector3 RightPalm { get; private set; }
    public float GripError { get; private set; }
    public Point TailPoint { get; private set; }
    public GripHit Pick(Point cursor) => PickBone.Nearest(picks, cursor - center);

    public LimbIkController(Skeleton3D rig, BonePoseLayer pose, Dictionary<string, int> ids, RigProfile profile, Node3D pivot, float meshFloor,
        Dictionary<string, Vec[]> samples)
    {
        this.rig = rig;
        this.pivot = pivot;
        this.meshFloor = meshFloor;
        this.pose = pose;
        this.ids = ids;
        forward = new Basis(Vector3.Up, -Mathf.DegToRad(profile.YawDegrees)).Z;
        int Id(string role) => ids.GetValueOrDefault(role, -1);
        foreach (bool left in new[] { true, false })
        {
            string side = left ? "L" : "R";
            foreach (bool leg in new[] { true, false })
            {
                string role = (leg ? "foot" : "hand") + side;
                var l = new Limb(Id(role + 0), Id(role + 1), Id(role + 2), Id(leg ? "toes" + side : "middle" + side + "0"),
                    left, leg, leg ? left ? GrabPart.LeftFoot : GrabPart.RightFoot : left ? GrabPart.LeftHand : GrabPart.RightHand);
                if (l.A >= 0 && l.B >= 0 && l.End >= 0 && rig.GetBoneParent(l.End) == l.B && rig.GetBoneParent(l.B) == l.A)
                {
                    limbs.Add(l);
                    CalibrateContact(l, samples);
                    if (!leg) MeasureArm(l, samples);
                }
            }
        }
        MapDigits(profile, samples);
        tail = profile.Chains.GetValueOrDefault("tail", []).Select(rig.FindBone).ToArray();
        var axis = profile.TipAxis is [var x, var y, var z] ? new Vector3(x, y, z).Normalized() : Vector3.Up;
        tailEnd = axis * (profile.TipLengths?.GetValueOrDefault("tail") ?? 0);
    }
    Vector3 Bone(int id) => rig.GetBoneGlobalPose(id).Origin;
    Vector3 World(int id) => rig.ToGlobal(Bone(id));
    static Point Screen(Vector3 v) => new(v.X, -v.Y);
    static Vec Num(Vector3 v) => new(v.X, v.Y, v.Z);
    static Vector3 God(Vec v) => new(v.X, v.Y, v.Z);
    float Length(int id) => rig.GetBoneRest(id).Origin.Length();
    float Reach(Limb l) => (Length(l.B) + Length(l.End)) * pixels;
    Vector3 Goal(Point p, float z) => new(p.X - center.X, center.Y - p.Y, z);
    void Solve(Limb l, Vector3 goal, Vector3 pole, float weight = 1)
    {
        var a = Bone(l.A);
        var solved = TwoBone.Solve(Num(a), Num(rig.ToLocal(goal)), Num(pole), Length(l.B), Length(l.End));
        pose.PointAt(l.A, l.B, God(solved.Joint) - a, weight);
        pose.PointAt(l.B, l.End, God(solved.End) - God(solved.Joint), weight);
    }
    public void Apply(PetMotion body, Vector3 origin, float seat, float seated)
    {
        center = Screen(origin);
        pixels = rig.GlobalBasis.Scale.Y;
        size = body.HalfHeight * 2;
        if (body.LimbHeld)
        {
            var pull = body.PullVector;
            float lean = Math.Clamp(pull.X * 2.5f, -.32f, .32f);
            float sign = body.Grip.Left ? 1 : -1;
            if (body.Grip.Part == GrabPart.Tail)
            {
                float local = MathF.Tanh((body.GripTarget.X - center.X) / (.18f * size));
                float look = float.Lerp(local, body.TailLook, body.Inversion);
                lean *= 1 - body.Inversion;
                pose.Shift(Math.Clamp(pull.X * .22f, -.051f, .051f) * (1 - body.Inversion), -.012f, -.027f);
                pose.Add("hips", -.07f, -.16f * look, -lean * .48f);
                pose.Add("chest", -.05f, .32f * look, lean * .23f);
                pose.Add("neck", .10f, .37f * look);
                pose.Add("head", .24f, .46f * look);
            }
            else if (!body.Grip.Leg)
            {
                pose.Add("spine", 0, lean * .32f, -lean * .54f);
                pose.Add("chest", -.06f, lean * .5f, -lean * .34f);
                pose.Add(body.Grip.Left ? "clavicleL" : "clavicleR", 0, -lean * .46f,
                    Math.Clamp(-pull.Y * 2, -.22f, .34f) * sign);
                pose.Add("head", Math.Clamp(pull.Y, -.2f, .2f), lean * .63f, -lean * .28f);
            }
            else
            {
                pose.Add("spine", .17f, 0, -sign * .11f);
                pose.Add("chest", .13f * body.Inversion);
                pose.Add("neck", .21f * body.Inversion);
            }
        }
        if (body.Peeking) LeanPeek(body);
        if (body.Engaged) BalanceOnCursor(body);
        if (seated > 0) SitOnEdge(seated, body);
        if (body.Curl > 0) CurlUp(body);
        // Both sides need the current loaded thigh before posing the free knee.
        if (body.Inversion > 0 && body.Grip.Leg)
        {
            foreach (var leg in limbs)
                if (leg.Part == body.Grip.Part)
                {
                    BalanceOnAnkle(leg, body);
                    HangLeg(leg, body, true);
                }
        }
        // Collect both rays before lowering the hips. Otherwise solving the
        // first leg could move the origin of the second ray onto another step.
        Span<Vector3> boots = stackalloc Vector3[2];
        // 0..1 per boot. Standing pins fully; while walking the weight fades
        // with the sole's height above the surface, so a step lifts off and
        // touches down smoothly instead of snapping on and off the floor.
        Span<float> plant = stackalloc float[2];
        plant.Clear();
        if (body.Grounded && !body.Peeking && !body.Preparing && body.Recovery <= 0 &&
            body.TravelSpeed < 90 && body.Mode != Travel.Sit && seat < .1f)
        {
            float lower = 0;
            foreach (var leg in limbs)
            {
                if (!leg.Leg || body.Grip.Part == leg.Part) continue;
                int i = leg.Left ? 0 : 1;
                if (BootTarget(leg, body) is not var (target, gap)) continue;
                float weight = body.TravelSpeed > 1 ? 1 - MotionDynamics.Smooth(gap / (size * .018f)) : 1;
                if (weight < .001f) continue;
                plant[i] = weight;
                boots[i] = target;
                var d = World(leg.A) - target;
                float length = Reach(leg);
                float available = MathF.Sqrt(MathF.Max(0, length * length - d.X * d.X - d.Z * d.Z));
                lower = MathF.Max(lower, (d.Y - available) * weight);
            }
            if (lower > .001f) pose.Shift(0, -MathF.Min(lower / size, .063f));
        }
        foreach (var limb in limbs)
        {
            if (body.Grip.Part == limb.Part && body.LimbHeld)
            {
                if (!limb.Leg || body.Inversion <= 0) Pull(limb, body);
            }
            else if (body.LimbHeld && !body.Grounded)
            {
                if (limb.Leg && body.Grip.Part == GrabPart.Tail) KickUp(limb, body);
                else Dangle(limb, body);
                if (!limb.Leg && body.HangingInverted) GuardSkirt(limb, body);
            }
            else if (!limb.Leg && body.ContactWeight > 0) PlayContact(limb, body);
            else if (!limb.Leg && body.Play == PlayPhase.Pant) RestOnKnees(limb, body);
            else if (!limb.Leg && body.GrabbingPointer) GroundGrab(limb, body);
            else if (!limb.Leg && body.ReachBlend > 0) ReachPointer(limb, body);
            else if (body.Peeking && !limb.Leg) Peek(limb, body);
            else if (body.Climbing || body.CatchBlend > 0) Climb(limb, body);
            else if (limb.Leg && plant[limb.Left ? 0 : 1] > 0) Plant(limb, boots[limb.Left ? 0 : 1], plant[limb.Left ? 0 : 1]);
            else if (!limb.Leg && HeadGrab > .001f && body.Dragging) ReachHead(limb);
            else if (!limb.Leg && BackClasp > .001f) ClaspBehind(limb, BackClasp);
            else if (!limb.Leg && seated * (1 - body.Curl) > .001f) SeatHand(limb, body, seated * (1 - body.Curl));
        }
    }
    void Pull(Limb l, PetMotion body)
    {
        var root = World(l.A);
        var goal = Goal(body.GripTarget, root.Z);
        float reach = Reach(l);
        float dz = MathF.Sqrt(MathF.Max(0, reach * reach - goal.DistanceSquaredTo(root)));
        goal.Z += MathF.Min(reach * .34f, dz * .65f);
        var pole = l.Leg ? PelvisAxes().Z : -forward + Vector3.Down * .5f + Vector3.Right * l.Sign * .35f;
        Solve(l, goal, pole);
        if (l.Leg) pose.Orient(l.End, rig.GetBoneGlobalRest(l.End).Basis, .78f);
        else if (l.Tip >= 0) pose.PointAt(l.End, l.Tip, Bone(l.End) - Bone(l.B) + Vector3.Up * .024f, .86f);
    }
    void Dangle(Limb l, PetMotion body)
    {
        if (l.Leg && body.Grip.Leg)
        {
            HangLeg(l, body, false);
            return;
        }
        float swing = Math.Clamp(body.Swing + body.DragVelocity.X * .00022f, -.65f, .65f);
        var axis = new Vector3((.16f - .44f * body.Inversion) * l.Sign - swing, -1, l.Leg ? -.13f : .14f).Normalized();
        var pole = rig.GlobalBasis.Orthonormalized().Transposed() * (l.Leg ? Vector3.Back : Vector3.Forward);
        Solve(l, World(l.A) + axis * (Reach(l) * .966f), pole, .81f + .17f * body.Inversion);
        if (l.Tip >= 0 && !l.Leg) pose.PointAt(l.End, l.Tip, Bone(l.End) - Bone(l.B), .79f);
    }
    // Gap: how far the clip's sole is above the surface, in pixels.
    (Vector3 Target, float Gap)? BootTarget(Limb l, PetMotion body)
    {
        var ankle = World(l.End);
        float sole = (rig.GetBoneGlobalRest(l.End).Origin.Y - meshFloor) * pixels;
        var point = center + Screen(ankle) + Point.UnitY * sole;
        if (body.FootContact(point, size * .063f) is not Point contact) return null;
        return (ankle + Vector3.Up * (point.Y - contact.Y) + Vector3.Right * (contact.X - point.X), contact.Y - point.Y);
    }
    void Plant(Limb l, Vector3 target, float weight = 1)
    {
        Solve(l, target, forward, weight);
        var yaw = rig.GlobalBasis.Orthonormalized().Z;
        var flat = new Basis(Vector3.Up, Mathf.Atan2(yaw.X, yaw.Z));
        pose.Orient(l.End, rig.GlobalBasis.Orthonormalized().Transposed() * flat * rig.GetBoneGlobalRest(l.End).Basis, weight);
    }

    // Read the solved tip. Move only the free wrist and leave the tail solver in control.
    public bool TailReached { get; private set; }
    public void ReachTail(PetMotion body, float seated)
    {
        TailReached = false;
        if (body.TailReach <= 0 || seated < .9f || body.Dragging || tail.Length == 0) return;
        var arm = limbs.Find(l => !l.Leg && !l.Left);
        if (arm.A == arm.B) return;
        var tip = rig.ToGlobal(rig.GetBoneGlobalPose(tail[^1]) * tailEnd);
        var shoulder = World(arm.A);
        var delta = tip - shoulder;
        float reach = Reach(arm);
        if (!delta.IsFinite() || reach <= 0 || delta.X > 0 || delta.Length() < .25f * reach) return;
        // Leave room for fingers. Unreachable tips get a shorter reaching gesture.
        var goal = shoulder + delta.Normalized() * Math.Clamp(delta.Length() - size * .055f, .32f * reach, .90f * reach);
        Solve(arm, goal, LocalAxis(new Vector3(-.7f, -.45f, -.2f)), body.TailReach * seated);
        TailReached = World(arm.End).IsFinite() && World(arm.End).DistanceTo(shoulder) <= reach * 1.01f;
    }
    public void Capture(PetMotion body)
    {
        picks.Clear();
        GripError = 0;
        void Add(GripHit hit, Vector3 a, Vector3 b, float radius)
            => picks.Add(new(hit, Screen(a), Screen(b), size * radius, (a.Z + b.Z) * .5f));
        void Trunk(string from, string to, float radius)
        {
            if (ids.TryGetValue(from, out int a) && ids.TryGetValue(to, out int b)) Add(default, World(a), World(b), radius);
        }
        Trunk("head", "neck", .115f);
        Trunk("neck", "chest", .084f);
        Trunk("chest", "hips", .091f);
        foreach (var l in limbs)
        {
            var a = World(l.A); var b = World(l.B); var end = World(l.End);
            var hit = new GripHit(l.Part, Screen(a), Screen(end), Reach(l));
            if (body.Grip.Part == l.Part) GripError = Point.Distance(center + Screen(end), body.GripTarget);
            Add(l.Leg ? hit : default, a, b, l.Leg ? .053f : .037f);
            Add(hit, b, end, l.Leg ? .055f : .044f);
            var tip = l.Tip >= 0 ? World(l.Tip) : end;
            Add(hit, end, tip + (tip - end) * .53f, l.Leg ? .055f : .044f);
            if (!l.Leg)
            {
                if (body.Reaching)
                {
                    int distal = ids.GetValueOrDefault(l.Left ? "middleL2" : "middleR2", l.Tip);
                    var p = center + Screen(distal < 0 ? end : World(distal));
                    Fingertips = l.Left ? (p, Fingertips.Right) : (Fingertips.Left, p);
                }
                var palm = body.Peeking || body.Climbing || body.ContactWeight > 0 ? tip : end;
                if (l.Left) LeftPalm = palm;
                else RightPalm = palm;
            }
        }
        if (tail.Length == 0) return;
        var basePoint = World(tail[0]);
        float length = 0;
        for (int i = 0; i < tail.Length; i++)
        {
            var a = World(tail[i]);
            var end = i < tail.Length - 1 ? World(tail[i + 1]) : rig.ToGlobal(rig.GetBoneGlobalPose(tail[i]) * tailEnd);
            length += a.DistanceTo(end);
            if (body.Grip.Part == GrabPart.Tail && i == body.Grip.Link) GripError = Point.Distance(center + Screen(end), body.GripTarget);
            if (i == tail.Length - 1) TailPoint = center + Screen(end);
            Add(new(GrabPart.Tail, Screen(basePoint), Screen(end), length, i), a, end, .041f - .016f * i / tail.Length);
        }
    }
}
