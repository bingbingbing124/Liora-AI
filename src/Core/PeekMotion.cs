using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.World;

namespace DesktopPet.Core;

public enum PeekStage { None, Approach, Enter, Pause, Reveal, Watch, Exit }

public sealed partial class PetMotion
{
    public PeekStage PeekPhase { get; private set; }
    public nint PeekHandle => site.Window.Handle;
    public int PeekSide => site.Side;
    public bool Peeking => PeekPhase >= PeekStage.Enter;
    public nint MaskHandle => Climbing ? anchor.Handle : Peeking ? PeekHandle : 0;
    public float PlaneOffset => Climbing ? -.02f : float.Lerp(.23f, -.25f, depthBlend);
    public float Shyness { get; private set; }
    public float PeekBlend { get; private set; }
    public float PeekGrip { get; private set; }
    public float PeekHuddle { get; private set; }
    public float PeekLean => -(36 * MathF.PI / 180) * PeekSide * PeekBlend * (1 - PeekHuddle);
    public float PeekVault => PeekPhase == PeekStage.Exit ? MathF.Sin(MathF.PI * peekTime / .65f) : 0;
    public float PeekDip => PeekPhase == PeekStage.Enter ? MathF.Sin(MathF.PI * peekTime / .6f) : 0;
    public float PeekGlance => PeekPhase == PeekStage.Watch ? .145f * MathF.Sin(2.4f * peekTime) : 0;
    public float PeekOffset => Peeking ? Center.Y - (anchor.Contact.Y - half.Y) : 0;
    public Vector2 PeekContact => anchor.Contact;
    public bool PeekFlying => PeekPhase == PeekStage.Approach && !jogToPeek && !jumpToPeek ||
        PeekPhase == PeekStage.Exit && PeekSide != 0 && peekTime > .20f;

    PeekSite site;
    Vector2 approachStart, exitOffset;
    JumpArc approachArc;
    float shyTime, peekTime, approachDuration, depthBlend, exitDepth, exitGrip, exitBlend, exitHuddle;
    bool jogToPeek, jumpToPeek;
    Travel afterPeek;

    public Vector2 PalmPoint(bool left)
    {
        float sign = left ? 1 : -1;
        return anchor.Contact + StandHeight * (PeekSide == 0
            ? new Vector2(.122f * sign, 0)
            : new Vector2(0, .048f + .071f * sign * PeekSide));
    }
    public bool CanPeekHere() => CanResize && desktop != null &&
        PeekPlanner.Nearest(desktop, Center, StandHeight, half.X, anchor.Handle) != null;
    public bool TogglePeek(nint avoidForeground = 0, bool appOnly = false)
    {
        if (PeekHandle != 0) { ExitPeek(Travel.Stand); return true; }
        if (!CanResize || desktop == null ||
            PeekPlanner.Nearest(desktop, Center, StandHeight, half.X, anchor.Handle, avoidForeground) is not { } target ||
            appOnly && target.Window.Bar != BarEdge.None) return false;
        site = target;
        var stage = site.Staging(StandHeight);
        approachStart = Center;
        float distance = Vector2.Distance(stage, Center);
        jogToPeek = site.Side == 0 && MathF.Abs(stage.Y - Center.Y) < .1f && path.Contains(stage.X);
        jumpToPeek = !jogToPeek && site.Side == 0 &&
            PlatformNavGraph.TryArc(Center, stage, settings.Gravity, StandHeight * .19f, Lower.Y, 1.8f * StandHeight, out approachArc) &&
            Center.Y - approachArc.ApexY < StandHeight && new PlatformNavGraph(desktop, StandHeight, settings.Gravity).Clear(approachArc, approachArc.Duration);
        approachDuration = jumpToPeek ? approachArc.Duration :
            jogToPeek ? distance / (RunStride.Speed * UserScale) : MathF.Max(.36f, distance / (1.43f * StandHeight));
        direction = stage.X > Center.X ? 1 : -1;
        Mode = jogToPeek && distance > .01f ? Travel.LightJog : Travel.Stand;
        peekTime = 0;
        if (distance < .01f) AttachPeek();
        else
        {
            PeekPhase = PeekStage.Approach;
            if (!jogToPeek) { ClearSupport(); Grounded = false; WingPhase = 0; }
        }
        return true;
    }
    void AttachPeek()
    {
        anchor.Attach(site.Window, site.Point);
        Grounded = false;
        Mode = Travel.Stand;
        Velocity = default;
        peekTime = 0;
        PeekPhase = PeekStage.Enter;
    }
    public void Duck()
    {
        if (PeekPhase is PeekStage.Watch or PeekStage.Reveal) shyTime = 1.15f;
    }
    void EndPeek()
    {
        site = default;
        PeekPhase = PeekStage.None;
        shyTime = peekTime = Shyness = PeekBlend = PeekGrip = PeekHuddle = depthBlend = 0;
    }
    void ExitPeek(Travel mode)
    {
        afterPeek = mode;
        if (PeekPhase == PeekStage.Exit) return;
        if (PeekPhase == PeekStage.Approach)
        {
            EndPeek();
            Mode = mode;
            if (!Grounded) BeginFall();
            return;
        }
        exitOffset = (Center - anchor.Contact) / StandHeight;
        exitDepth = depthBlend;
        exitGrip = PeekGrip;
        exitBlend = PeekBlend;
        exitHuddle = PeekHuddle;
        PeekPhase = PeekStage.Exit;
        peekTime = 0;
    }
    bool ApproachPeek(float dt)
    {
        var w = Array.Find(desktop!.Windows, item => item.Handle == PeekHandle);
        if (w.Handle == 0 || w.ProcessId != site.Window.ProcessId || w.Bounds != site.Window.Bounds ||
            !PeekPlanner.Exposed(desktop, PeekHandle, PeekSide, site.Point, StandHeight))
        {
            ExitPeek(Travel.Stand);
            return false;
        }
        Vector2 destination = site.Staging(StandHeight);
        float t = MathF.Min(1, peekTime / approachDuration);
        if (jogToPeek)
        {
            UpdateSupport(dt);
            if (!Grounded || MathF.Abs(Center.Y - destination.Y) > .1f || !path.Contains(destination.X))
            { EndPeek(); Mode = Travel.Stand; return false; }
            float step = RunStride.Speed * UserScale * dt;
            float dx = destination.X - Center.X;
            travelDistance = MathF.Min(step, MathF.Abs(dx));
            TravelSpeed = dt > 0 ? travelDistance / (UserScale * dt) : 0;
            Center += Vector2.UnitX * MathF.CopySign(travelDistance, dx);
            if (anchor.Handle != 0) anchor.SetContact(new(Center.X, Lip));
            if (MathF.Abs(dx) > step) return true;
        }
        else
        {
            var old = Center;
            if (jumpToPeek) Center = approachArc.At(t * approachDuration);
            else
            {
                WingPhase = (WingPhase + dt * MathF.Tau * 2.28f) % MathF.Tau;
                float arc = MathF.Sin(t * MathF.PI);
                Center = Vector2.Lerp(approachStart, destination, MotionDynamics.Smooth(t));
                Center -= Vector2.UnitY * (arc * StandHeight * (.135f - .028f * MathF.Sin(WingPhase)));
                SetLimits(Center);
                Center = new(Center.X, MathF.Max(Lower.Y, Center.Y));
            }
            if (dt > 0) Velocity = (Center - old) / dt;
            if (t < 1) return true;
        }
        Center = destination;
        AttachPeek();
        return true;
    }
    bool UpdatePeek(float dt)
    {
        peekTime += dt;
        if (PeekPhase == PeekStage.Approach) return ApproachPeek(dt);
        if (!anchor.Follow(desktop!, dt, settings.DetachThreshold) ||
            !PeekPlanner.Exposed(desktop!, PeekHandle, PeekSide, anchor.Contact, StandHeight))
        { Drop(); return false; }

        var edge = anchor.Contact;
        SetLimits(edge);
        if (PeekPhase == PeekStage.Exit) return RiseFromPeek(edge, dt);
        shyTime -= dt;
        Shyness = float.Lerp(Shyness, shyTime > 0 ? 1 : 0, 1 - MathF.Exp(-(shyTime > 0 ? 16 : 6) * dt));
        float enter = MotionDynamics.Smooth(peekTime / .60f);
        float reveal = MotionDynamics.Smooth((peekTime - .75f) / .39f);
        PeekPhase = peekTime < .60f ? PeekStage.Enter : peekTime < .75f ? PeekStage.Pause :
            peekTime < 1.14f ? PeekStage.Reveal : PeekStage.Watch;
        depthBlend = MotionDynamics.Smooth(peekTime / .27f);
        PeekBlend = enter;
        float shown = reveal * (1 - Shyness);
        PeekHuddle = (1 - shown) * MotionDynamics.Smooth(peekTime / .21f);
        if (PeekSide == 0)
        {
            float brace = MotionDynamics.Smooth((enter - .54f) / .14f) * (1 - MotionDynamics.Smooth((enter - .76f) / .12f));
            PeekGrip = MathF.Max(brace, MotionDynamics.Smooth((shown - .48f) / .37f));
            float offset = float.Lerp(-.5f, .51f, enter) - .202f * shown + .044f * Shyness;
            Center = edge + new Vector2(0, offset * StandHeight);
        }
        else
        {
            // Keep the hips an extra 43 px inside during the reveal.
            PeekGrip = MotionDynamics.Smooth((shown - .80f) / .18f);
            float inset = float.Lerp(-.19f, .34f, enter) - .035f * shown + .025f * Shyness;
            Center = edge + new Vector2(-PeekSide * inset, .22f - .044f * MathF.Sin(MathF.PI * enter)) * StandHeight;
        }
        return true;
    }
    bool RiseFromPeek(Vector2 edge, float dt)
    {
        float t = MathF.Min(1, peekTime / .65f);
        float press = MotionDynamics.Smooth(t / .26f);
        float spring = MotionDynamics.Smooth((t - .22f) / .78f);
        float release = MotionDynamics.Smooth((t - .31f) / .36f);
        depthBlend = exitDepth * (1 - MotionDynamics.Smooth((t - .74f) / .26f));
        PeekBlend = exitBlend * (1 - spring);
        PeekHuddle = float.Lerp(exitHuddle, PeekSide == 0 ? .38f : .91f, press) * (1 - spring);
        PeekGrip = PeekSide == 0 ? float.Lerp(exitGrip, 1, press) * (1 - release)
            : exitGrip * (1 - MotionDynamics.Smooth(t / .12f));
        Shyness *= 1 - press;
        if (PeekSide == 0)
        {
            // Push through the hands, vault above the sill and return to
            // it from above. Reuse the ordinary landing spring on contact.
            float y = float.Lerp(exitOffset.Y - .075f * press, -.5f, spring)
                - .112f * MathF.Sin(MathF.PI * MathF.Max(0, (t - .22f) / .78f));
            Center = edge + Vector2.UnitY * (y * StandHeight);
        }
        else
        {
            if (PeekFlying) WingPhase = (WingPhase + dt * MathF.Tau * 3.6f) % MathF.Tau;
            var from = exitOffset - Vector2.UnitX * PeekSide * (.075f * press);
            var to = new Vector2(PeekSide * .405f, .12f);
            var pos = Vector2.Lerp(from, to, spring);
            pos.Y -= .20f * MathF.Sin(spring * MathF.PI);
            Center = Vector2.Clamp(edge + pos * StandHeight, Lower, Upper);
        }
        if (t < 1) return true;
        int side = PeekSide;
        bool bar = site.Window.Bar != BarEdge.None;
        EndPeek();
        Mode = afterPeek;
        if (side != 0)
        {
            ClearSupport();
            Velocity = new(side * StandHeight * .42f, StandHeight * .35f);
            Gliding = true;
        }
        else
        {
            if (bar) anchor.Clear();
            else anchor.SetContact(edge);
            Grounded = true;
            Recovery = .34f;
            springSpeed = 1.35f;
        }
        return true;
    }
}
