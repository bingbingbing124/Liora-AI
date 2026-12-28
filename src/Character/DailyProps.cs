using System;
using System.Collections.Generic;
using DesktopPet.Core;
using Godot;
using static DesktopPet.Core.DailyMotion;
using Vec = System.Numerics.Vector3;

namespace DesktopPet.Character;

internal sealed class DailyProps
{
    readonly Dictionary<string, PropModel> models = new();
    readonly PropContact contact = new();
    readonly Skeleton3D rig;
    readonly int head;
    readonly Vector3 lip;
    readonly float unit;
    PropModel? active;
    float speech;
    public bool Visible => active?.Root.Visible == true;
    public int Mask => contact.Mask;
    public Vector2 ThumbErrors { get; private set; }
    public Vector3 Errors { get; private set; }
    public bool Available(HandProp prop) => models.ContainsKey(prop.Id);

    public DailyProps(Skeleton3D rig, int head, RigProfile profile, float height, LimbIkController ik)
    {
        this.rig = rig;
        this.head = head;
        unit = height / 270f;
        if (!ik.HandsMapped || head < 0) return;
        bool mapped = profile.MouthOffset is [_, _, _];
        if (profile.MouthOffset is [var x, var y, var z]) lip = new(x, y, z);
        foreach (var clip in ActionCatalog.Clips)
        {
            if (clip.Prop is not { } prop || models.ContainsKey(prop.Id) ||
                prop.Lip != null && (!mapped || !lip.IsFinite() || lip.Length() > height * .15f)) continue;
            try
            {
                var model = new PropModel(prop);
                rig.GetParent().AddChild(model.Root);
                models.Add(prop.Id, model);
            }
            catch (Exception e) when (e is System.IO.InvalidDataException or InvalidOperationException)
            {
                GD.PushWarning($"道具不可用 · {prop.Id}");
            }
        }
    }

    public void Clear()
    {
        if (active == null) return;
        active.Root.Visible = false;
        active = null;
        contact.Reset(0);
        speech = 0;
        Errors = default;
        ThumbErrors = default;
    }

    static Vector3 V(Vec v) => new(v.X, v.Y, v.Z);
    static float Ease(float t, float from, float to) => MotionDynamics.Smooth((t - from) / (to - from));
    static float Wave(float t, float cycles) => MathF.Sin(t * Mathf.Tau * cycles);

    internal void AddDeskBounds(List<(Node3D, Vector3, Vector3)> bounds)
    {
        if (models.TryGetValue("tea", out var tea))
        {
            bounds.Add((tea.Root, default, new(21, 23, 21)));
            bounds.Add((tea.Root, new(0, 17, -6), new(3, 14, 15)));
        }
        if (models.TryGetValue("phone", out var phone)) bounds.Add((phone.Root, default, new(16, 28, 6)));
    }

    public void ClearDesk()
    {
        Clear();
        if (models.TryGetValue("tea", out var cup)) cup.Root.Visible = false;
    }

    public void ParkTea(Transform3D frame, float weight)
    {
        var cup = models["tea"].Root;
        cup.Visible = weight > .001f;
        if (cup.Visible) cup.GlobalTransform = frame.TranslatedLocal(DeskFurniture.Coaster).ScaledLocal(Vector3.One * weight);
    }

    public void Apply(PoseSample sample, LimbIkController ik, bool speaking, float dt,
        DeskSession? desk, Transform3D deskFrame)
    {
        var prop = sample.Clip.Prop!;
        if (contact.Owner != sample.Run)
        {
            Clear();
            active = models[prop.Id];
            contact.Reset(sample.Run);
            active.Bite(0);
        }
        var m = active!;
        float t = sample.Position / sample.Clip.Daily!.Seconds;
        float w = Pulse(t, 0, .095f, .905f, 1) * sample.Weight;
        float show = Pulse(t, .06f, .14f, .86f, .94f);
        m.Root.Visible = show > .001f;
        float scale = rig.GlobalBasis.Scale.Y * unit;
        var headPose = rig.GetBoneGlobalPose(head);
        var mouth = rig.ToGlobal(headPose * lip);
        // Anchor all movements to the final supported body, in the same frame as IK.
        var origin = rig.ToGlobal(headPose.Origin);
        var point = (mouth - origin) / scale;
        speech = Mathf.MoveToward(speech, speaking ? 1 : 0, dt * 6);
        float first = prop.Lift(t, 1), second = prop.Lift(t, 2);
        float lift = Math.Max(first, second) * (1 - speech);
        int bite = second > first ? 2 : 1;
        var lipTarget = V((bite == 2 ? prop.SecondLip : prop.Lip) ?? Vec.Zero);
        var center = new Vector3(0, -40 - 21 * (1 - show), 38);
        var rotation = Vector3.Zero;
        Vector3? left = prop.Left is { } a ? V(a) : null, right = prop.Right is { } b ? V(b) : null;
        float tapL = 0, tapR = 0, turn = 0, wipe = 0, pinch = 0;
        Transform3D leftPart = Transform3D.Identity, rightPart = Transform3D.Identity;
        Vector3 tip = default;
        float beat = Wave(t, 3);
        switch (prop.Id)
        {
            case "tea":
                float shake = Pulse(t, .66f, .72f, .79f, .86f) * Wave(t, 12);
                center += new Vector3(4 * shake, 3, 0);
                rotation.Z = -.13f * shake;
                m["pearls"].Position = new(1.4f * shake, MathF.Abs(shake), 0);
                break;
            case "melon":
                center.Y += 10;
                center.Z += 6;
                center.X = -5 * Wave(t, 1);
                wipe = Pulse(t, .70f, .79f, .82f, .93f);
                if (wipe > 0)
                {
                    center.X += 12 * wipe;
                    center.Y -= 6 * wipe;
                    right = right!.Value.Lerp(point - center + new Vector3(-8 + 11 * Ease(t, .77f, .84f), -2, 6), wipe)
                        + new Vector3(-13, 6, 7.5f) * 4 * wipe * (1 - wipe);
                }
                break;
            case "gpu":
                float study = Pulse(t, .12f, .23f, .3f, .42f);
                rotation.Y = .7f * study;
                rotation.Z = -.18f * study;
                center.Y += study * 10;
                for (int i = 0; i < 2; i++) m["fan" + i].Rotation = new(0, 0, 18 * t);
                break;
            case "rice":
                center += new Vector3(15, -2, 0);
                float scoop = Pulse(t, .14f, .27f, .38f, .52f);
                tip = new Vector3(-8, -21, 38).Lerp(center + new Vector3(-5, 10, 0), scoop).Lerp(point, lift);
                m["sticks"].Position = tip - center;
                var utensil = Basis.FromEuler(new(0, .62f * lift, .52f * lift));
                m["sticks"].Basis = utensil;
                pinch = Pulse(t, .245f, .31f, .50f, .58f);
                float gapAngle = .17f * (1 - pinch);
                m["upper"].Rotation = new(0, 0, -gapAngle);
                rightPart = m["sticks"].Transform * new Transform3D(new Basis(Vector3.Back, -.588f), new Vector3(-16, 11, 2));
                break;
            case "phone":
                float swipe = Pulse(t, .17f, .28f, .3f, .35f);
                float typing = Pulse(t, .38f, .43f, .62f, .68f);
                tapL = .72f * swipe + .48f * typing * Math.Max(0, Wave(t, 14));
                tapR = .5f * typing * Math.Max(0, -Wave(t, 14));
                rotation.X = -.33f;
                rotation.Z = -.1f * swipe + .05f * typing * beat;
                center.Y += 4 * swipe + 1.7f * Pulse(t, .67f, .7f, .8f, .85f) * Wave(t, 15);
                break;
            case "book":
                center.Z += 9;
                bool peek = sample.Clip.Id == "book_peek";
                float open = Pulse(t, .1f, .23f, .77f, .9f);
                float angle = Mathf.Lerp(1.43f, .32f, open);
                float flip = Ease(t, .43f, .61f);
                m["left"].Rotation = new(0, angle, 0);
                m["right"].Rotation = new(0, -angle, 0);
                m["page"].Rotation = new(0, peek ? -angle : -angle - (Mathf.Pi - 2 * angle) * flip, 0);
                m["page"].Position = new(0, peek ? 0 : 6 * Wave(flip, .5f), -3.65f);
                leftPart = m["left"].Transform * new Transform3D(Basis.Identity, new Vector3(11, 0, -1));
                rightPart = m["right"].Transform * new Transform3D(Basis.Identity, new Vector3(-11, 0, -1));
                rotation.X = -.38f;
                if (peek)
                {
                    float up = Pulse(t, .2f, .3f, .71f, .82f);
                    float look = Pulse(t, .35f, .46f, .56f, .68f);
                    center += new Vector3(14 * look, 36 * up - 16 * look, 0);
                }
                else
                {
                    turn = Pulse(t, .30f, .43f, .61f, .76f);
                    var edge = m["page"].Transform * new Vector3(-15, 12, 0);
                    var reach = edge + new Vector3(-5, 9.55f, 3);
                    var pageArc = new Vector3(-18, 34, 5) * 4 * turn * (1 - turn);
                    right = right!.Value.Lerp(rightPart.AffineInverse() * reach, turn)
                        + rightPart.Basis.Transposed() * pageArc;
                }
                break;
            case "cone":
                rightPart.Origin = new(0, -5, 0);
                center.X = -19;
                center.Y += 6;
                rotation.Z = -.2f;
                break;
            case "biscuit":
                center.X = -26;
                center.Y -= 10 * Pulse(t, .6f, .65f, .8f, .9f);
                break;
            case "donut":
                float offer = Pulse(t, .18f, .42f, .61f, .85f);
                center += new Vector3(19 - 12 * offer, 10 * offer, 20 * offer);
                rotation.X = .55f * (1 - offer);
                break;
            case "console":
                rotation.Z = .28f * beat;
                rotation.X = -.3f;
                center += new Vector3(6 * beat, 4 * Wave(t, 6), 0);
                tapL = .55f * MathF.Max(0, Wave(t, 12));
                tapR = .6f * MathF.Max(0, Wave(t, 19));
                break;
            case "mirror":
                center += new Vector3(-22 + 7 * beat, 34 * show, 0);
                rotation.Y = -.42f;
                rightPart.Origin = new(0, -13, 0);
                left = Basis.FromEuler(rotation).Transposed() *
                    (new Vector3(28, -26, 25).Lerp(new(18, 7 + 4 * beat, 13), Pulse(t, .2f, .35f, .62f, .77f)) - center);
                break;
            case "coins":
                center.X = 16;
                for (int i = 0; i < 3; i++)
                {
                    float u = t - .21f * i;
                    pinch += Pulse(u, .12f, .18f, .195f, .26f);
                    tapR += Pulse(u, .26f, .31f, .325f, .385f);
                }
                // Toss one coin at a time, with a waiting palm beneath each stack.
                for (int i = 0; i < 3; i++)
                {
                    float u = t - .21f * i;
                    float pass = Math.Clamp((u - .18f) / .13f, 0, 1);
                    var coin = m["coin" + i];
                    float height = float.Lerp(3 * (2 - i) + pinch, 3 * i - tapR, pass);
                    coin.Position = new(-32 * pass, height + 14 * 4 * pass * (1 - pass), 0);
                    coin.Rotation = new(.15f, 0, 1.4f * Wave(pass, .5f));
                }
                center.Y -= (1 - show) * 6;
                leftPart.Origin = Vector3.Up * pinch;
                rightPart.Origin = new Vector3(-32, -tapR, 0);
                break;
            case "gem":
            case "spell":
                bool spell = prop.Id == "spell";
                float arc = Math.Clamp((t - .3f) / .31f, 0, 1);
                float power = Pulse(t, .16f, .46f, .59f, .84f);
                center.X = spell ? 0 : 20;
                center.Y += 6 * power;
                var crystal = m["crystal"];
                crystal.Position = new(0, spell ? 9 * power : 4 * arc * (1 - arc) * 33, 0);
                crystal.Rotation = new(0, 13 * t, spell ? 0 : arc * Mathf.Tau);
                crystal.Scale = Vector3.One * (spell ? .05f + power : 1);
                for (int i = 0; i < 6; i++)
                {
                    var star = m["star" + i];
                    float f = i * Mathf.Tau / 6 + 12 * t;
                    star.Position = crystal.Position + new Vector3(MathF.Sin(f), MathF.Cos(f), 0) * (spell ? 10 : 12.5f);
                    if (!spell) star.Position += Vector3.Up * 8;
                    star.Scale = Vector3.One * Math.Max(.001f, power * (spell ? 1 : .44f));
                }
                if (spell)
                {
                    left += Vector3.Right * (10 - 10 * power);
                    right -= Vector3.Right * (10 - 10 * power);
                }
                break;
        }
        // Lean the bottom outward, keeping the cut edge at the lip.
        float tilt = prop.Id switch { "melon" => -.84f, "gpu" => -.48f, "cone" => -.55f, "biscuit" => -.55f, _ => 0 };
        var basis = Basis.FromEuler(rotation * (1 - lift) + Vector3.Right * (tilt * lift));
        if (prop.Id != "rice") center = center.Lerp(point - basis * lipTarget, lift);
        var frame = new Transform3D(basis.Scaled(Vector3.One * scale), origin + center * scale);
        if (desk != null)
        {
            if (prop.Id == "tea")
            {
                float carry = Pulse(t, .115f, .245f, .79f, .9f);
                frame = deskFrame.TranslatedLocal(DeskFurniture.Coaster).InterpolateWith(frame, carry);
                frame.Origin += Vector3.Up * (36 * carry * (1 - carry) * scale);
                m.Root.Visible = true;
                show = 1;
            }
            else
            {
                show *= 1 - desk.PhoneHide;
                m.Root.Visible = show > .001f;
                frame.Origin.Y = Math.Max(frame.Origin.Y, deskFrame.Origin.Y + (DeskSession.Top + 17) * scale);
            }
        }
        m.Root.GlobalTransform = frame.ScaledLocal(Vector3.One * Math.Max(.001f, show));
        float effort = lift + (prop.Id == "tea" ? Pulse(t, .66f, .72f, .8f, .86f) : 0);
        float tl = 0, tr = 0;
        float l = left.HasValue ? ik.Hold(true, frame * leftPart,
            PropGrip.At(prop.Id, true, left.Value, t, tapL, lift, turn, wipe, pinch), t, w, effort, out tl) : 0;
        float r = right.HasValue ? ik.Hold(false, frame * rightPart,
            PropGrip.At(prop.Id, false, right.Value, t, tapR, lift, turn, wipe, pinch), t, w, effort, out tr) : 0;
        ThumbErrors = prop.Id is "phone" or "console" ? new(tl, tr) : default;
        float gap = lift >= .999f ? (m.Root.GlobalTransform * (prop.Id == "rice" ? m["sticks"].Position : lipTarget)).DistanceTo(mouth) / scale : -1;
        Errors = new(l, r, gap);
        if (gap >= 0 && contact.Touch(sample.Run, bite, Math.Max(gap, Math.Max(l, r)), speaking))
            m.Bite(Mask);
        switch (prop.Id)
        {
            case "rice":
                m["mound"].Scale = new(1, Mask == 0 ? 1 : .72f, 1);
                m["grain"].Visible = t >= .29f && Mask == 0;
                break;
            case "tea":
                float sip = Mask == 0 ? 0 : Ease(t, .34f, .55f);
                m["level"].Position = new(0, 7 - 6 * sip, 0);
                m["level"].Scale = new(1, 1 - .42f * sip, 1);
                break;
            case "cone":
                m["scoop"].Scale = new(1, Mask == 0 ? 1 : 1 - .24f * (1 - lift), 1);
                break;
            case "gpu":
                m["corner"].Visible = Mask == 0;
                float burst = Ease(t, .51f, .64f);
                for (int i = 0; i < 4; i++)
                {
                    var spark = m["spark" + i];
                    spark.Visible = Mask != 0 && burst < 1;
                    spark.Position = new(15 + burst * (i * 4 - 3), 8 + burst * (11 - i * 6), 5);
                }
                break;
        }
    }
}
