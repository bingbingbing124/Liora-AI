using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DesktopPet.Core;
using DesktopPet.Behavior;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    readonly Skeleton3D skeleton;
    readonly Node3D model;
    readonly DailyProps dailyProps;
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
    internal bool TailReached => ik.TailReached;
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
    readonly Random random;
    readonly int headId;
    float time, nextBlink = 1.8f, attention, cooldown, happy, surprise;
    Vector2 eyes, head, lastCursor;
    public BaseState State => states.Base;
    public OverrideState Physics => states.Physics;
    PoseSample? performance;
    public PoseSample? PerformancePose
    {
        get => performance;
        set
        {
            if (value?.Run != performance?.Run) dailyProps.Clear();
            performance = value;
        }
    }
    internal DailyProps Props => dailyProps;
    public Behavior.Expression? Expression { get; set; }
    internal Vector2 HeadAim => head;
    internal LookChannels FreeLook => desk?.Beat switch
    {
        DeskBeat.Type or DeskBeat.Mouse or DeskBeat.Loosen => LookChannels.EyesAndHead,
        DeskBeat.Chin => LookChannels.Eyes,
        null => PerformancePose switch
        {
            null or { Clip.Daily.FreeLook: true } => LookChannels.EyesAndHead,
            { Clip.Id: "listen_in" or "seat_ease" } => LookChannels.Eyes,
            _ => LookChannels.None
        },
        _ => LookChannels.None
    };
    internal void ResetLook()
    {
        head = eyes = lastCursor = default;
        attention = cooldown = 0;
    }
    float delight, wary, expect, sleepy, alert;
    internal float ExpressionWeight => delight + wary + MathF.Abs(expect) + sleepy + alert;
    internal float NativeSmile { get; private set; }
    internal float FaceValue(string role) => face != null && morphs.TryGetValue(role, out int index)
        ? face.GetBlendShapeValue(index) : 0;
    public bool ReadyFor(Core.Performance item) => item.Pose switch
    {
        StartPose.Seated => seatedWeight >= 1,
        StartPose.StandOrSit => frameBody?.Mode != Travel.Sit || seatedWeight >= 1,
        _ => true
    };
    public float ClipLength(Core.Performance item) => item.Prop != null && !dailyProps.Available(item.Prop) ? 0 : graph.Performances.Length(item);
    public bool Active => PerformancePose != null || states.Base is BaseState.Wave or BaseState.Hello or BaseState.Listen || states.Life == LifeState.Happy;
    public string Playing => graph.Playing;
    public string WalkClip => graph.WalkClip;
    public string SeatClip => graph.SeatClip;
    public bool SmokeReactionActive => PerformancePose is { Clip.Id: "wave", Weight: > .9f };
    public Vector3 Head { get; private set; }

    public CharacterAnimator(Node3D model, Skeleton3D rig, RigProfile profile, float height, float meshFloor,
        Dictionary<string, System.Numerics.Vector3[]> samples, int? seed = null)
    {
        random = seed.HasValue ? new Random(seed.Value) : new Random();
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
        dailyProps = new(rig, headId, profile, height, ik);
        support = new(rig, joints, profile.Cloth?.PelvisRadius ?? .06f);
        secondary = new(rig, profile, joints, height, seed);
        rig.ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Manual;
        modifier.Apply = Modify;
        rig.AddChild(modifier);
        GD.Print($"Final pose: {modifier.GetPath()}");
    }
    public void React(Gesture gesture) => states.React(gesture);
    public void StopHappyTail() => secondary.StopHappyTail();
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
        if (Expression == null && dt > 0 && cursor.DistanceSquaredTo(lastCursor) > 4 && cooldown <= 0 && cursorFromHead.Length() < 700)
        {
            attention = 1.2f + random.NextSingle() * 2.4f;
            cooldown = attention + .8f + random.NextSingle() * 2;
        }
        if (Expression == null) lastCursor = cursor;
        states.Tick(dt, body, attention > 0 || Expression is { Attention: not AttentionKind.None });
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
        if (Expression != null) NativeSmile = FaceValue("smile");
        float Ease(float rate) => 1 - MathF.Exp(-rate * dt);
        bool supported = Seated(body) && body.Grounded && !body.Dragging && body.Recovery <= 0;
        seatedWeight = supported ? MathF.Min(1, seatedWeight + dt / .24f) : 0;
        float seat = supported ? body.HalfHeight * float.Lerp(.68f, .62f, body.Curl) : 0;
        if (desk != null && supported) seat -= DeskSession.Seat * body.HalfHeight / 135;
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
        // Work only on free idle channels, before IK and secondary dynamics.
        bool idle = states.Physics == OverrideState.None &&
            states.Base is BaseState.Idle or BaseState.Breathe or BaseState.SitRest &&
            body.Habit == Habit.None && !body.Moving && !body.Busy && !body.Surprised;
        if (idle && Expression is { } cue && FreeLook == LookChannels.EyesAndHead && desk == null)
        {
            var feeling = cue.Feeling;
            float blend = Ease(6);
            float hover = cue.Attention == AttentionKind.Hover ? 1 : 0;
            delight = float.Lerp(delight, Math.Clamp(.95f * feeling.Mood + cue.Welcome + .18f * hover, 0, 1), blend);
            wary = float.Lerp(wary, MathF.Max(feeling.Guard, -.6f * feeling.Mood), blend);
            expect = float.Lerp(expect, feeling.Reserved ? -hover : hover, blend);
            sleepy = float.Lerp(sleepy, cue.Sleepy, blend);
            alert = float.Lerp(alert, feeling.Excitement, blend);
            target = new(cue.Look.X - .28f * wary, cue.Look.Y + .18f * wary);
            if (!cue.Speaking)
            {
                float native = Math.Clamp(NativeSmile, 0, 1);
                float smile = (native + (1 - native) * delight) * (1 - wary);
                if (delight > 0 || wary > 0) Shape("smile", smile - NativeSmile, true);
                Shape("shy", .68f * wary);
                Shape("surprise", .26f * alert);
            }
        }
        else delight = wary = expect = sleepy = alert = 0;
        if (body.Reaching)
        {
            var delta = (body.PointerTarget - body.Center) / body.HalfHeight;
            target = new(Math.Clamp(delta.X, -.6f, .6f), Math.Clamp((delta.Y + .64f) * 3, -1, 1));
        }
        if (body.Habit == Habit.Tilt) target = (cursorFromHead / 86).LimitLength();
        if (body.Habit is Habit.Sleep or Habit.Nod or Habit.Stretch || body.Busy || body.Glance > 0) target = default;
        if (PerformancePose is { Clip.Prop: { } prop } held)
        {
            float t = held.Position / held.Clip.Daily!.Seconds;
            float w = DailyMotion.Pulse(t, 0, .15f, .82f, 1);
            float bite = Math.Max(prop.Lift(t, 1), prop.Lift(t, 2));
            float scan = MathF.Sin(t * 16);
            target = w * (prop.Id switch
            {
                "phone" or "console" => new Vector2(.1f * scan, .94f),
                "book" when held.Clip.Id == "book_peek" => new Vector2(-.6f, .1f),
                "book" => new Vector2(.42f * scan, .86f),
                "mirror" => new Vector2(-.72f + .23f * scan, .13f),
                "coins" => new Vector2(.6f * scan, .94f),
                "gem" => new Vector2(.52f, .72f - .67f * DailyMotion.Pulse(t, .3f, .44f, .47f, .61f)),
                "biscuit" when t < .38f => new Vector2(.92f * scan, -.1f),
                "donut" => new Vector2(0, .12f),
                _ => new Vector2(0, .65f - .45f * bite)
            });
            if (Expression is not { Speaking: true })
            {
                float chew = dailyProps.Mask != 0 && prop.Id != "tea" && t < .78f
                    ? .25f * MathF.Max(0, MathF.Sin(t * 87)) * (1 - bite) : 0;
                Shape("jaw", w * (bite * (prop.Id == "tea" ? .23f : .79f) + chew));
                Shape("smile", DailyMotion.Pulse(t, .63f, .72f, .81f, .92f) * .82f);
            }
        }
        if (desk is { } work)
        {
            if (PerformancePose?.Clip.Prop == null)
                target = work.Work * (work.Beat switch
                {
                    DeskBeat.Think => new Vector2(-.24f, -.48f),
                    DeskBeat.Write or DeskBeat.Draw => new Vector2(.06f, .94f),
                    DeskBeat.Nap => new Vector2(0, .65f),
                    _ => new Vector2(-.44f + .1f * MathF.Sin(time * 2), .29f)
                });
            if (work.Caught)
            {
                target = target.Lerp(new(-.45f, -.1f), work.PhoneHide);
                Shape("surprise", MathF.Sin(Mathf.Pi * work.PhoneHide));
            }
        }
        if (idle && Expression is { Tracking: true } gaze && FreeLook != LookChannels.None)
        {
            var lookDirection = new Vector2(gaze.Look.X, gaze.Look.Y);
            // The office camera sees the character from the side. Bias toward the viewer.
            if (desk != null) lookDirection.X = .46f + .54f * lookDirection.X;
            float near = gaze.Proximity;
            var aim = FreeLook == LookChannels.Eyes ? target : lookDirection * (1.22f + .35f * near);
            // The eyes lead. Cap the vector step even on a full reversal at low frame rates.
            var eyeAim = (lookDirection - head * .29f).LimitLength(.86f);
            eyes += ((eyeAim - eyes) * Ease(22 + 12 * near)).LimitLength(16 * dt);
            head += ((aim - head) * Ease(6 + 4 * near)).LimitLength((4.6f + 2.6f * near) * dt);
        }
        else
        {
            head = head.Lerp(target, Ease(4));
            eyes = eyes.Lerp((target - head * .38f).LimitLength(), Ease(15));
        }
        float blink = MathF.Max(0, 1 - MathF.Abs(time - nextBlink) / (.095f + .075f * sleepy));
        if (time > nextBlink + .10f) nextBlink = time + 2.1f + random.NextSingle() * 3.8f;
        if (PerformancePose is { Clip.Daily: { } detail } current)
        {
            float phase = current.Position / detail.Seconds;
            if (current.Clip.Id == "blink_tilt")
                blink = MathF.Max(blink, DailyMotion.Pulse(phase, .07f, .122f, .138f, .196f) * current.Weight);
            if (current.Clip.Id == "bashful" && Expression is not { Speaking: true })
                Shape("shy", .72f * current.Weight * DailyMotion.Pulse(phase, .05f, .38f, .58f, .98f));
        }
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
        if (desk != null) blink = Math.Max(blink, desk.Rest);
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
        if (desk != null) DeskTorso(desk);
        HangModesty(body);
        Kitten(body, dt);
        Reel(body);
        if (PerformancePose is { } sample && !body.Dragging && body.Grounded)
        {
            graph.Performances.Apply(skeleton, sample);
            if (sample.Clip.Daily is { } detail) DailyPose(sample, detail);
        }
        ik.SeatSwing = PerformancePose is { Clip.Id: "seat_swing", Clip.Daily: { } swing } foot
            ? foot.Position / swing.Seconds : 0;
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
        if (ExpressionWeight > 0)
        {
            pose.Add("head", .19f * sleepy - .07f * delight, -.11f * wary, .14f * expect + .065f * delight);
            pose.Add("chest", .08f * wary - .045f * delight + .06f * sleepy);
            foreach (var side in sides)
            {
                pose.Add(side.Sign > 0 ? "clavicleL" : "clavicleR", 0, 0, side.Sign * (.13f * wary - .045f * expect));
                pose.Add(side.Wing, .06f * alert, side.Sign * (.22f * wary - .14f * delight),
                    side.Sign * (.17f * delight - .10f * sleepy));
            }
        }
        pose.End(dt, body, SeatOffset);
        float seated = MotionDynamics.Smooth(seatedWeight);
        ik.Apply(body, desktopOrigin, SeatOffset, seated);
        pose.BlendRelease(body);
        float floor = -body.Lip - desktopOrigin.Y;
        float unit = body.HalfHeight / 135;
        var deskFrame = new Transform3D(Basis.Identity.Scaled(Vector3.One * unit), new(0, floor, 0));
        support.Align(pose, floor + (desk == null ? 0 : DeskSession.Seat * unit), 2 * body.HalfHeight, body.Curl, seated);
        if (desk != null) DeskFootError = ik.DeskFeet(deskFrame, seated);
        secondary.Solve(dt, desktopOrigin, body, motion.Trot, Seated(body), SeatOffset, sprint, turn, delight, wary, desk?.Blend ?? 0);
        ik.ReachTail(body, seated);
        if (desk != null) DeskHands(desk, deskFrame);
        if (PerformancePose is { Clip.Prop: not null } held && body.Grounded && !body.Dragging)
            dailyProps.Apply(held, ik, Expression is { Speaking: true }, dt, desk, deskFrame);
        else dailyProps.Clear();
        if (desk is { Theme: DeskTheme.Office } session && session.Beat != DeskBeat.Tea)
            dailyProps.ParkTea(deskFrame, session.Work);
        ik.Capture(body);
        Head = headId < 0 ? skeleton.GlobalPosition : skeleton.ToGlobal(skeleton.GetBoneGlobalPose(headId).Origin);
    }
}
