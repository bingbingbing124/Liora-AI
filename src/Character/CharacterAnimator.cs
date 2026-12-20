using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DesktopPet.Core;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    readonly Skeleton3D skeleton;
    readonly Node3D model;
    readonly float yaw;
    float turn, stride, sprint, flapWeight, rousing;
    bool asleep;
    float seatedWeight;
    readonly PetPoseModifier modifier = new() { Name = "PetPoseModifier" };
    readonly SecondaryBones secondary;
    PetMotion? frameBody;
    Vector3 desktopOrigin;
    readonly MotionDynamics motion = new();
    readonly BonePoseLayer pose;
    readonly SleepSupport support;
    readonly LimbIkController ik;
    public GripHit Pick(System.Numerics.Vector2 cursor) => ik.Pick(cursor);
    internal (System.Numerics.Vector2 Left, System.Numerics.Vector2 Right) Fingertips => ik.Fingertips;
    public (Vector3 Left, Vector3 Right) Palms => (ik.LeftPalm, ik.RightPalm);
    public System.Numerics.Vector2 ArmLengths => ik.ArmLengths;
    internal float GripError => ik.GripError;
    internal System.Numerics.Vector2 TailPoint => ik.TailPoint;
    public void Rescale(float ratio)
    {
        secondary.Rescale(ratio);
        SeatOffset *= ratio;
    }
    public float PelvisDrop => pose.PelvisDrop;
    public float SeatOffset { get; private set; }
    readonly MeshInstance3D? face;
    readonly Dictionary<string, int> joints = new();
    readonly Dictionary<string, int> morphs = new();
    readonly Dictionary<int, float> originalShapes = new();
    readonly AnimationGraph graph;
    readonly ThreeLayerHfsm states = new();
    readonly Random random = new();
    readonly int headId;
    float time, nextBlink = 1.8f, attention, cooldown, happy, surprise;
    Vector2 eyes, head, lastCursor;
    public BaseState State => states.Base;
    public OverrideState Physics => states.Physics;
    public bool Active => states.Base is BaseState.Wave or BaseState.Hello or BaseState.Listen || states.Life == LifeState.Happy;
    public string Playing => graph.Playing;
    public string WalkClip => graph.WalkClip;
    public string SeatClip => graph.SeatClip;
    public bool SmokeReactionActive => graph.Waving;
    public Vector3 Head { get; private set; }

    public CharacterAnimator(Node3D model, Skeleton3D rig, RigProfile profile, float height, float meshFloor,
        Dictionary<string, System.Numerics.Vector3[]> samples)
    {
        skeleton = rig;
        this.model = model;
        yaw = Mathf.DegToRad(profile.YawDegrees);
        foreach (var (chain, links) in profile.Chains)
            for (int i = 0; i < links.Length; i++)
            {
                int id = rig.FindBone(links[i]);
                if (id >= 0) joints[chain + i] = id;
            }
        foreach (var (role, name) in profile.Bones)
        {
            if (name == null) continue;
            int id = rig.FindBone(name);
            if (id >= 0) joints[role] = id;
            else GD.PushWarning($"Unmapped joint {role}: {name}");
        }
        headId = joints.GetValueOrDefault("head", -1);
        face = model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().FirstOrDefault(m => m.Name.ToString() == profile.FaceMesh);
        foreach (var (role, name) in profile.Morphs)
        {
            if (name == null) continue;
            int index = face?.FindBlendShapeByName(name) ?? -1;
            if (index >= 0) morphs[role] = index;
            else GD.PushWarning($"Unmapped morph {role}: {name}");
        }
        graph = new(model, profile, rig, joints, yaw);
        pose = new(rig, model.GetParent<Node3D>(), joints, height, yaw);
        ik = new(rig, pose, joints, profile, model.GetParent<Node3D>(), meshFloor, samples);
        support = new(rig, joints, profile.Cloth?.PelvisRadius ?? .06f);
        secondary = new(rig, profile, joints, height);
        rig.ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Manual;
        modifier.Apply = Modify;
        rig.AddChild(modifier);
        GD.Print($"Final pose: {modifier.GetPath()}");
    }
    public void React(Gesture gesture) => states.React(gesture);
    public void HappyTail() => secondary.HappyTail();
    void Shape(string role, float weight, bool additive = false)
    {
        if (face == null || !morphs.TryGetValue(role, out int id)) return;
        float value = face.GetBlendShapeValue(id);
        originalShapes.TryAdd(id, value);
        face.SetBlendShapeValue(id, additive ? Mathf.Clamp(value + weight, -1, 1) : MathF.Max(value, weight));
    }
    public void Advance(float dt, Vector2 cursorFromHead, Vector2 cursor, PetMotion body)
    {
        if (asleep && body.Dragging) rousing = .78f;
        asleep = body.Habit is Habit.Sleep or Habit.Stretch or Habit.Nod;
        rousing = MathF.Max(0, rousing - dt);
        time += dt;
        attention -= dt;
        cooldown -= dt;
        if (cursor.DistanceSquaredTo(lastCursor) > 4 && cooldown <= 0 && cursorFromHead.Length() < 700)
        {
            attention = 1.2f + random.NextSingle() * 2.4f;
            cooldown = attention + .8f + random.NextSingle() * 2;
        }
        lastCursor = cursor;
        states.Tick(dt, body, attention > 0);
        frameBody = body;
        if (states.Base == BaseState.LightJog) stride = RunStride.Advance(stride, body.TravelDistance, 2 * body.HalfHeight);
        if (states.Base == BaseState.FastRun) stride = SprintStride.Advance(stride, body.TravelDistance, 2 * body.HalfHeight);
        sprint = float.Lerp(sprint, states.Base == BaseState.FastRun ? 1 : 0, Ease(16));
        flapWeight = float.Lerp(flapWeight, body.Flapping ? 1 : 0, Ease(13));
        foreach (var (id, weight) in originalShapes) face!.SetBlendShapeValue(id, weight);
        originalShapes.Clear();
        bool flying = states.Physics is OverrideState.Airborne or OverrideState.FacePlant;
        bool striding = states.Base is BaseState.LightJog or BaseState.FastRun or BaseState.Walk;
        motion.Advance(dt, body.Dragging ? body.DragVelocity : body.Velocity, body.Swing,
            (body.Dragging && !body.Grounded) || body.Play == PlayPhase.Hang, flying, body.Climbing, striding ? body.TravelSpeed : 0);
        graph.Advance(dt, states.Base, body, motion.Trot, stride);
        float Ease(float rate) => 1 - MathF.Exp(-rate * dt);
        bool supported = Seated(body) && body.Grounded && !body.Dragging && body.Recovery <= 0;
        seatedWeight = supported ? MathF.Min(1, seatedWeight + dt / .24f) : 0;
        float seat = supported ? body.HalfHeight * float.Lerp(.68f, .62f, body.Curl) : 0;
        SeatOffset = body.ImpactSpeed > 0 ? 0 : Mathf.Lerp(SeatOffset, seat, Ease(12));
        float facing = body.Climbing ? 1.44f : body.GrabbingPointer ? 1.06f : striding ? 1.05f + .18f * motion.Trot : 0;
        float direction = flying || body.Flapping ? .54f * MathF.Tanh(body.Velocity.X / 520) : facing * body.Facing;
        if (body.Game == Behavior.Intent.Push) direction = 1.36f * body.Facing;
        if (body.Game == Behavior.Intent.Tug) direction = 1.23f * body.Facing;
        if (body.Game == Behavior.Intent.Latch) direction = 0;
        if (body.Habit == Habit.LookDown) direction = 1.03f * body.Facing;
        if (body.CatchBlend > 0) direction = float.Lerp(direction, 1.44f * body.CatchFacing, body.CatchBlend);
        if (body.Recovery <= 0 || body.LandingCompression < 0) turn = Mathf.Lerp(turn, direction, Ease(10));
        model.Rotation = new(0, yaw + turn, 0);
        // The supplied asset has signed gaze shapes rather than eyeball bones.
        var target = attention > 0 || body.Peeking ? (cursorFromHead / 230).LimitLength() * states.AimWeight : Vector2.Zero;
        if (body.Reaching)
        {
            var delta = (body.PointerTarget - body.Center) / body.HalfHeight;
            target = new(Math.Clamp(delta.X, -.6f, .6f), Math.Clamp((delta.Y + .64f) * 3, -1, 1));
        }
        if (body.Habit == Habit.Tilt) target = (cursorFromHead / 86).LimitLength();
        if (body.Habit is Habit.Sleep or Habit.Nod or Habit.Stretch || body.Busy || body.Glance > 0) target = default;
        head = head.Lerp(target, Ease(4));
        eyes = eyes.Lerp((target - head * .38f).LimitLength(), Ease(15));
        float blink = MathF.Max(0, 1 - MathF.Abs(time - nextBlink) / .095f);
        if (time > nextBlink + .10f) nextBlink = time + 2.1f + random.NextSingle() * 3.8f;
        if (body.Habit == Habit.Tilt) blink = MathF.Max(blink, 1 - MathF.Abs(body.HabitTime - 1.45f) / .11f);
        blink = MathF.Max(blink, MathF.Max(body.Nod, body.Curl));
        if (rousing > 0)
        {
            blink = MathF.Max(blink, MotionDynamics.Smooth((rousing - .20f) / .46f));
            Shape("jaw", .45f * MathF.Sin(MathF.PI * rousing / .78f));
        }
        if (body.Play == PlayPhase.Pant) Shape("jaw", .36f + .34f * MathF.Sin(13 * body.PlayTime));
        float dizzy = body.Dizziness;
        if (dizzy > 0)
        {
            // Swirling eyes, half shut.
            eyes = eyes.Lerp(new Vector2(MathF.Cos(time * 7), MathF.Sin(time * 7)) * .85f, dizzy);
            blink = MathF.Max(blink, .35f * dizzy);
            Shape("surprise", .35f * dizzy);
        }
        if (flail > 0) Shape("surprise", .55f * flail * (1 - headHold));
        if (headHold > 0) Shape("shy", .75f * headHold);
        Shape("BlinkL", blink); Shape("BlinkR", blink);
        Shape("GazeXL", eyes.X, true); Shape("GazeXR", eyes.X, true);
        Shape("GazeYL", -eyes.Y, true); Shape("GazeYR", -eyes.Y, true);
        happy = Mathf.Lerp(happy, states.Life == LifeState.Happy ? .86f : 0, Ease(7));
        surprise = Mathf.Lerp(surprise, states.Life == LifeState.Surprised ? .76f : 0, Ease(10));
        Shape("smile", happy); Shape("surprise", surprise);
        if (body.Shyness > 0) Shape("shy", body.Shyness);
        // Flustered while hung upside down and holding the skirt down.
        float modest = Modesty(body);
        if (modest > 0) { Shape("shy", .9f * modest); Shape("surprise", .45f * modest); }
    }
    bool Seated(PetMotion body) => states.Base == BaseState.SitRest && Playing == SeatClip ||
        states.Base is BaseState.Drowsy or BaseState.LieSleep || states.Base == BaseState.WakeStretch && body.HabitTime < .64f;
    public void Schedule(float dt, System.Numerics.Vector2 center)
    {
        // The OS window slides while Godot stays at (0,0); put that translation
        // back before simulating gravity, momentum or a moving support.
        desktopOrigin = new(center.X, -center.Y, 0);
        modifier.Schedule(dt);
    }
    void Modify(float dt)
    {
        if (frameBody is not { } body) return;
        pose.Begin(body, SeatOffset);
        float breath = float.Lerp(MathF.Sin(time * 1.68f), .52f * MathF.Sin(time * .87f), body.Curl) * states.BreathWeight;
        float sway = MathF.Sin(time * .92f) * states.BreathWeight;
        pose.Add("chest", -.018f * breath, 0, .008f * sway);
        pose.Add("spine", -.009f * breath, .016f * sway, .011f * sway);
        ApplyMotion(body, breath);
        Relax(body, breath, dt);
        Stroll(body, dt);
        LadySeat(body);
        HangModesty(body);
        Kitten(body, dt);
        Reel(body);
        ik.Clock = time;
        if (body.Curl > 0)
        {
            // Asleep: a slow, visible rise and fall of the ribs and shoulders.
            pose.Add("chest", .05f * breath * body.Curl);
            pose.Add("spine", .025f * breath * body.Curl);
            pose.Add("clavicleL", 0, 0, .04f * breath * body.Curl);
            pose.Add("clavicleR", 0, 0, -.04f * breath * body.Curl);
        }
        pose.Add("neck", head.Y * .095f, head.X * .14f);
        pose.Add("head", head.Y * .14f, head.X * .21f, -head.X * .035f);
        pose.Add("EyeL", eyes.Y * .25f, eyes.X * .4f);
        pose.Add("EyeR", eyes.Y * .25f, eyes.X * .4f);
        CompanionPose(body);
        pose.End(dt, body, SeatOffset);
        float seated = MotionDynamics.Smooth(seatedWeight);
        ik.Apply(body, desktopOrigin, SeatOffset, seated);
        support.Align(pose, -body.Lip - desktopOrigin.Y, 2 * body.HalfHeight, body.Curl, seated);
        secondary.Solve(dt, desktopOrigin, body, motion.Trot, Seated(body), SeatOffset, sprint, turn);
        ik.Capture(body);
        Head = headId < 0 ? skeleton.GlobalPosition : skeleton.ToGlobal(skeleton.GetBoneGlobalPose(headId).Origin);
    }
}
