using System;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.World;

namespace DesktopPet.Core;

public enum PlayPhase { None, Approach, Hang, Pull, Push, Pant, Recoil }

public sealed partial class PetMotion
{
    public PlayPhase Play { get; private set; }
    public Intent Game { get; private set; }
    public Vector2 ContactPoint { get; private set; }
    public Vector2 TugAnchor { get; private set; }
    public float PlayTime { get; private set; }
    public float HoldSeconds { get; private set; }
    public bool Busy => Play != PlayPhase.None;
    public bool CursorHeld => Play is PlayPhase.Pull or PlayPhase.Hang;
    public bool Engaged => Play is PlayPhase.Push or PlayPhase.Pull or PlayPhase.Hang;
    public bool PlayWings => Play is PlayPhase.Push or PlayPhase.Pull || Play == PlayPhase.Approach && longApproach;
    public float Effort => Play == PlayPhase.Pull ? CursorResistance.Pulse(PlayTime) : .5f - .5f * MathF.Cos(PlayTime * MathF.Tau * 4 / 1.42f);
    public float ContactWeight => Engaged ? 1 : Play == PlayPhase.Approach ?
        MotionDynamics.Smooth((PlayTime / playDuration - .66f) / .34f) : 0;

    Vector2 playStart, lastCursor, lastSpeed, pointerVelocity;
    float playDuration;
    bool longApproach, pushSucceeded, sitOnLanding;
    public bool PushConfirmed => pushSucceeded;
    public bool PushAccepted { get; private set; }
    ShakeOff shakeOff = new();
    public bool ExternalShakeSampling { get; set; }
    public float PixelScale { get; set; } = 1;
    public bool TryCatchPointer(Vector2 cursor, Vector2 left, Vector2 right, float random)
    {
        if (visualPounce) return false;
        bool air = Pounce is PouncePhase.Jump or PouncePhase.Fly or PouncePhase.Touch;
        // Preserve both grounded taps. Convert the second contact to a tug.
        if (!air && (!GrabbingPointer || pounceTime < .46f)) return false;
        if (ReachBlend < .75f || MathF.Min(Vector2.Distance(cursor, left), Vector2.Distance(cursor, right)) >
            MathF.Max(9, StandHeight * .061f)) return false;
        int facing = Facing;
        var old = Center;
        var launch = Velocity;
        var intent = air ? Intent.Latch : Intent.Tug;
        PreparePlay(intent, cursor, random, 0);
        direction = facing;
        Play = air ? PlayPhase.Hang : PlayPhase.Pull;
        if (air)
        {
            Angle = Math.Clamp(MathF.Atan2(cursor.X - old.X, old.Y - cursor.Y), -.8f, .8f);
            angularSpeed = Math.Clamp(-launch.X / (.58f * StandHeight), -3, 3);
        }
        Center = PlayCenter();
        if (!air) SetTugAnchor();
        SetLimits(Center);
        return true;
    }
    public bool HasCursorRoom(Vector2 contact, Intent game)
    {
        if (desktop == null) return true;
        var area = desktop.Nearest(contact).Work;
        return area.Contains(contact) && area.Bottom - contact.Y > StandHeight * (game == Intent.Latch ? .43f : .23f);
    }
    public bool StartPlay(Intent game, Vector2 contact, float random, int pushSign = 0, bool test = false)
    {
        if (Dragging || Busy || (!CanResize && !(test && game == Intent.Tug)) || game is not (Intent.Latch or Intent.Tug or Intent.Push) ||
            game == Intent.Push && Math.Abs(pushSign) != 1) return false;
        PreparePlay(game, contact, random, pushSign);
        return true;
    }
    void PreparePlay(Intent game, Vector2 contact, float random, int pushSign)
    {
        shakeOff = new(game == Intent.Tug ? 4 : 3);
        ExternalShakeSampling = false;
        CancelRoute();
        EndPeek();
        ClearSupport();
        Recovery = LandingCompression = springSpeed = retainedImpact = 0;
        Tumbling = false;
        EndHabit();
        Mode = Travel.Stand;
        Play = PlayPhase.Approach;
        Game = game;
        Grounded = false;
        PlayTime = WingPhase = Angle = angularSpeed = 0;
        PushAccepted = pushSucceeded = sitOnLanding = false;
        lastCursor = ContactPoint = contact;
        direction = game == Intent.Push ? pushSign : Center.X <= contact.X ? 1 : -1;
        if (game == Intent.Tug && desktop != null)
        {
            var screen = desktop.Nearest(contact).Bounds;
            float space = direction > 0 ? contact.X - screen.Left : screen.Right - contact.X;
            if (space < StandHeight * .25f) direction = -direction;
        }
        lastSpeed = pointerVelocity = Velocity = default;
        playStart = Center;
        float distance = Vector2.Distance(playStart, PlayCenter());
        longApproach = distance > StandHeight * .84f || game is Intent.Push or Intent.Tug;
        playDuration = Math.Clamp(distance / (StandHeight * 3.6f), .23f, game == Intent.Push ? 2.4f : 1.3f);
        random = Math.Clamp(random, 0, 1);
        HoldSeconds = game == Intent.Latch ? 5 + random * 2 : game == Intent.Tug ? 3.5f + random : 1.5f;
    }
    public void TrackPlay(Vector2 target, bool pushed = false, bool accepted = false)
    {
        ContactPoint = target;
        // The platform bridge releases its plan before the director publishes completion.
        PushAccepted |= accepted;
        pushSucceeded |= pushed;
    }
    Vector2 PlayCenter() => ContactPoint + StandHeight * (Game switch
    {
        Intent.Latch => Rotate(new(0, .485f), Angle),
        Intent.Tug => new(-direction * .133f, .229f),
        _ => new Vector2(-direction * .216f, .251f)
    });
    void SetTugAnchor()
    {
        // The hands pull toward the chest at contact, not a target that
        // retreats by the same amount as the pointer every frame.
        TugAnchor = ContactPoint + new Vector2(-direction * .133f, .026f) * StandHeight;
        if (desktop != null)
        {
            var screen = desktop.Nearest(ContactPoint).Bounds;
            TugAnchor = Vector2.Clamp(TugAnchor, screen.Min, screen.Max - Vector2.One);
        }
    }
    void ClearPlay()
    {
        Game = Intent.None;
        Play = PlayPhase.None;
        PlayTime = angularSpeed = 0;
        sitOnLanding = false;
    }
    public void ReleasePlay(bool interrupted = false, Vector2? measuredVelocity = null)
    {
        if (!Busy) return;
        bool hung = Play == PlayPhase.Hang;
        bool pulled = Play == PlayPhase.Pull;
        if (measuredVelocity is { } measured && measured.Length() > 50) pointerVelocity = measured;
        var throwSpeed = pointerVelocity + Rotate(new(-angularSpeed * StandHeight * .485f, 0), Angle);
        ClearPlay();
        if (Grounded) return;
        if (pulled) throwSpeed = .43f * pointerVelocity + new Vector2(-direction * 148 * UserScale, -65 * UserScale);
        Velocity = hung || pulled ? throwSpeed / MathF.Max(1, throwSpeed.Length() / settings.MaxThrowSpeed) : Vector2.Zero;
        surprise = hung || pulled ? .50f : 0;
        SetLimits(Center);
        Center = Vector2.Clamp(Center, Lower, Upper);
        fallStart = Center.Y;
        eligible = hung && !interrupted && roll() < .30f;
        sitOnLanding = pulled;
    }
    void LandAfterTug()
    {
        if (!sitOnLanding) return;
        sitOnLanding = false;
        Mode = Travel.Sit;
        Play = PlayPhase.Recoil;
        PlayTime = 0;
    }
    bool AdvancePlay(float dt)
    {
        PlayTime += dt;
        if (Play == PlayPhase.Recoil)
        {
            if (PlayTime > 1.45f || !Grounded) ClearPlay();
            return false; // ordinary landing spring and support follow stay active
        }
        if (Play == PlayPhase.Pant)
        {
            if (PlayTime >= 2) ReleasePlay();
            return Busy;
        }
        if (PlayWings) WingPhase = (WingPhase + dt * MathF.Tau * (Play == PlayPhase.Pull ? 3.8f : 2.82f)) % MathF.Tau;
        if (Play == PlayPhase.Approach)
        {
            float t = MathF.Min(1, PlayTime / playDuration);
            var old = Center;
            Center = Vector2.Lerp(playStart, PlayCenter(), MotionDynamics.Smooth(t)) -
                Vector2.UnitY * (MathF.Sin(MathF.PI * t) * StandHeight * .18f);
            Velocity = (Center - old) / MathF.Max(.001f, dt);
            SetLimits(Center);
            if (t >= 1)
            {
                PlayTime = 0;
                Play = Game switch { Intent.Latch => PlayPhase.Hang, Intent.Tug => PlayPhase.Pull, _ => PlayPhase.Push };
                lastCursor = ContactPoint;
                if (Play == PlayPhase.Pull) SetTugAnchor();
                Velocity = default;
                if (Play == PlayPhase.Hang) angularSpeed = .93f * direction;
            }
            return true;
        }
        if (CursorHeld)
        {
            var delta = ContactPoint - lastCursor;
            var speed = delta / MathF.Max(.001f, dt);
            // Differentiate a low-pass velocity only for the pendulum drive.
            // The visual pin and deliberate reversal detection use raw input.
            var filtered = Vector2.Lerp(lastSpeed, speed, 1 - MathF.Exp(-dt * 22));
            var acceleration = (filtered - lastSpeed) / MathF.Max(.001f, dt);
            lastSpeed = filtered;
            lastCursor = ContactPoint;
            pointerVelocity = Vector2.Lerp(pointerVelocity, speed, 1 - MathF.Exp(-dt * 32));
            if (!ExternalShakeSampling && shakeOff.Sample(delta * PixelScale, dt, PlayTime))
            {
                pointerVelocity = speed;
                ReleasePlay();
                return false;
            }
            if (Play == PlayPhase.Hang)
            {
                float drive = Math.Clamp(acceleration.X * 1.12f, -23500, 23500);
                float gravity = settings.Gravity - Math.Clamp(acceleration.Y, -2700, 1400);
                for (float left = dt; left > 0; left -= 1f / 180)
                {
                    float h = MathF.Min(1f / 180, left);
                    angularSpeed += h * ((drive * MathF.Cos(Angle) - gravity * MathF.Sin(Angle)) /
                        (StandHeight * .58f) - 1.96f * angularSpeed);
                    Angle = Math.Clamp(Angle + h * angularSpeed, -.87f, .87f);
                    if (MathF.Abs(Angle) >= .87f) angularSpeed *= .3f;
                }
            }
            Velocity = pointerVelocity;
        }
        Center = PlayCenter();
        if (Play == PlayPhase.Pull)
        {
            var brace = TugAnchor + Vector2.UnitY * (.203f * StandHeight);
            Center += (brace - Center) / MathF.Max(1, (brace - Center).Length() / (.099f * StandHeight));
        }
        SetLimits(Center);
        if (PlayTime >= HoldSeconds)
        {
            if (Play == PlayPhase.Push && !pushSucceeded)
            {
                PlayTime = 0;
                Play = PlayPhase.Pant;
            }
            else ReleasePlay();
        }
        return Busy;
    }
}
