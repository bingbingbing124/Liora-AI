using System;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class MischiefTests
{
    static readonly DesktopRect Screen = new(-1600, -40, 0, 1040);
    static readonly DesktopRect Work = Screen with { Bottom = 1000 };
    static readonly DesktopWindow App = new(7, new(-1200, 300, -560, 900), ProcessId: 42);
    static DesktopTopology World(params DesktopWindow[] apps) => DesktopTopologyBuilder.Build(new(Screen,
        [new(Screen, Work, true, 1.5f)], apps, false));
    static PetMotion Pet(float sample = .9f)
    {
        var b = new PetMotion(new(), .76f, new(1920, 1040), () => sample);
        b.SetDesktop(World());
        b.Recall();
        return b;
    }
    const float Step = 1f / 60;
    static void Tick(PetMotion b, int n = 1)
    {
        for (int i = 0; i < n; i++) b.Step(Step);
    }
    [Theory]
    [InlineData(Intent.Latch, 0, 5)]
    [InlineData(Intent.Latch, 1, 7)]
    [InlineData(Intent.Tug, 0, 3.5)]
    [InlineData(Intent.Tug, 1, 4.5)]
    public void CursorTimingStartsAtContactAndHandsReleaseToGravity(Intent intent, float random, double duration)
    {
        var b = Pet();
        Assert.True(b.StartPlay(intent, new(-630, 210), random));
        for (int i = 0; i < 120 && !b.CursorHeld; i++) Tick(b);
        Assert.True(b.CursorHeld && !b.CanResize);
        int held = 0;
        while (b.CursorHeld && held++ < 450) Tick(b);
        Assert.InRange(held * Step, duration - .02, duration + .02);
        bool sat = false;
        for (int i = 0; i < 240; i++) { Tick(b); sat |= b.Play == PlayPhase.Recoil && b.Mode == Travel.Sit; }
        Assert.True(b.Grounded && !b.Busy);
        Assert.Equal(intent == Intent.Tug, sat);
    }
    [Theory]
    [InlineData(.299f, true)]
    [InlineData(.30f, false)]
    public void ThirdFastReversalBreaksPendulumAndReleaseInheritsMotion(float sample, bool shouldGlide)
    {
        var b = Pet(sample);
        var point = new Vector2(-860, 200);
        b.StartPlay(Intent.Latch, point, 1);
        Tick(b, 95);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(b.CursorHeld);
            b.TrackPlay(point + new Vector2(i % 2 == 0 ? -65 : 0, 0));
            Tick(b);
        }
        Assert.False(b.Busy);
        Assert.True(b.Velocity.X > 1000);
        bool glided = false;
        for (int i = 0; i < 480; i++) { Tick(b); glided |= b.Gliding; }
        Assert.Equal(shouldGlide, glided);
        Assert.True(b.Grounded);
    }
    [Fact]
    public void SwingTracksCursorAndRespectsScaleAndManualOverride()
    {
        var b = Pet();
        b.Resize(1.5f);
        b.StartPlay(Intent.Latch, new(-680, 120), .5f);
        Tick(b, 75);
        float angle = 0;
        for (int i = 0; i < 90; i++)
        {
            var p = new Vector2(-680 + 110 * MathF.Sin(i * .08f), 120);
            b.TrackPlay(p);
            Tick(b);
            Assert.Equal(PlayPhase.Hang, b.Play);
            Assert.True(b.Center.Y > p.Y);
            Assert.InRange(Vector2.Distance(b.Center, p), 196, 197);
            angle = MathF.Max(angle, MathF.Abs(b.Angle));
        }
        Assert.True(angle > .2f);
        b.Grab(b.Center, 0);
        Assert.True(b.Dragging);
        Assert.False(b.Busy || b.Navigating);
        b.Recall();
        Assert.True(b.CanResize);
    }
    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void AnyAbortSignalPreventsThisAndAllFutureWrites(bool button, bool esc, bool typing, bool blocked)
    {
        var input = new SafetySample(button, esc, typing, blocked, 0, 1);
        var model = new CursorResistance(default, new(-120, 0), TugStrength.Strong);
        Assert.False(model.Step(new(20, 10), Step, .1, input.Cancel, _ => throw new Exception()));
        Assert.False(model.Step(new(21, 10), Step, .2, false, _ => throw new Exception()));
    }
    [Theory]
    [InlineData(TugStrength.Strong, 25)]
    [InlineData(TugStrength.Medium, 32)]
    public void SpringOnlyDampsTheOutwardComponentAndNeverCountsItsOwnWrites(TugStrength strength, int outward)
    {
        var b = new CursorResistance(new(400, 30), new(300, 30), strength);
        var p = b.LastAppliedCursorPos;
        CursorWrite Set(Vector2 v) { p = v; return CursorWrite.Applied; }
        Assert.True(b.Step(p + new Vector2(100, 0), Step, 0, false, Set));
        Assert.Equal(400 + outward - (strength == TugStrength.Strong ? 3 : 2), p.X);
        for (int i = 1; i <= 120; i++)
        {
            var before = p;
            Assert.True(b.Step(p, Step, i * Step, false, Set));
            Assert.True(MathF.Abs(before.X - p.X) <= 8);
            Assert.Equal(Vector2.Zero, b.UserVelocity);
        }
        Assert.Equal(new Vector2(300, 30), p);
    }
    [Fact]
    public void RefusedWriteStopsButRacingHardwareCanResample()
    {
        var b = new CursorResistance(Vector2.Zero, new(50, 0), TugStrength.Strong);
        Assert.True(b.Step(new(40, 0), Step, .1, false, _ => CursorWrite.Resample));
        Assert.Equal(40, b.LastAppliedCursorPos.X);
        Assert.False(b.Step(new(25, 0), Step, .2, false, _ => CursorWrite.Refused));
        Assert.True(b.Released);
        Assert.False(b.Step(new(12, 0), Step, .3, false, _ => throw new Exception()));
    }
    [Fact]
    public void SingleFastSweepEdgeAndSlowReversalsNeverDrop()
    {
        var b = Pet();
        b.StartPlay(Intent.Latch, new(-1580, 125), 0);
        Tick(b, 100);
        for (int i = 0; i < 12; i++)
        {
            b.TrackPlay(new(-1580 + i * 140, 125 + 80 * i));
            Tick(b);
            Assert.True(b.CursorHeld);
        }
        for (int i = 0; i < 60; i++)
        {
            b.TrackPlay(new(-40 + 8 * (i % 2), 999));
            Tick(b);
            Assert.True(b.CursorHeld);
        }
        var shake = new ShakeOff();
        for (int i = 0; i < 12; i++) Assert.False(shake.Sample(new(50 * (i % 2 == 0 ? 1 : -1), 0), Step, .24 * i));
        for (int i = 0; i < 12; i++) Assert.False(shake.Sample(new(16 * (i % 2 == 0 ? 1 : -1), 0), .01f, 4 + i * .01));
    }
    [Fact]
    public void AirborneContactBypassesApproachAndGroundSecondTapTugs()
    {
        foreach (int above in new[] { 0, 130, 330 })
        {
            var b = Pet();
            Tick(b);
            float head = b.Center.Y - 91;
            var cursor = new Vector2(b.Center.X - 225, head - above);
            Assert.True(b.ChasePointer(cursor, head));
            int touches = 0;
            bool previous = false;
            for (int i = 0; i < 200 && !b.CursorHeld; i++)
            {
                Tick(b);
                bool hit = b.ReachBlend >= .999f && b.Tap == 0;
                if (hit && !previous) touches++;
                previous = hit;
                if (!hit) continue;
                Assert.False(b.TryCatchPointer(cursor, cursor + new Vector2(40), cursor + new Vector2(30), 0));
                b.TryCatchPointer(cursor, cursor, cursor, 0);
            }
            Assert.Equal(above == 0 ? 2 : 1, touches);
            Assert.Equal(above == 0 ? PlayPhase.Pull : PlayPhase.Hang, b.Play);
            Assert.Equal(PouncePhase.None, b.Pounce);
            Assert.False(b.Grounded);
            Assert.Equal(cursor, b.ContactPoint);
        }
    }
    [Fact]
    public void PrefersFloatingWindowsAndRejectsScreenGeometry()
    {
        var max = new DesktopWindow(10, Work, ProcessId: 55, Maximized: true);
        var plan = PushPlan.Find(World(App, max), new(-90, 400), new(-85, 350), 270, 115);
        Assert.Equal(App.Handle, plan!.Value.Window.Handle);
        Assert.Null(PushPlan.Find(World(App with { ProcessId = 0 }), default, null, 270, 100));
        Assert.Null(PushPlan.Find(World(App with { Handle = 0 }), default, null, 270, 100));
        Assert.Null(PushPlan.Find(World(App with { Bounds = Work }), default, null, 270, 100));
        Assert.Null(PushPlan.Find(World(App with { Bounds = new(-1536, 100, -64, 900) }, max), default, null, 270, 110));
        Assert.True(PushPlan.Find(World(max), default, null, 270, 110)!.Value.Contact(0).X < Work.Right);
    }
    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(19)]
    public void DelayedCompositorFramesAreNotMistakenForStalls(int lag)
    {
        var plan = PushPlan.Find(World(App), new(-1450, 600), null, 270, 80)!.Value;
        var push = new WindowPush(plan);
        int[] queued = new int[150];
        for (int i = 0; i < 120; i++)
        {
            int dx = i < lag ? 0 : queued[i-lag];
            var w = App with { Bounds = App.Bounds with { Left = App.Bounds.Left + dx, Right = App.Bounds.Right + dx } };
            var result = push.Advance(w, i * Step, i * Step, (_, _) => true);
            Assert.True(result is PushResult.Moved or PushResult.Waiting);
            queued[i] = push.Requested * plan.Sign;
            if (i == 27) Assert.True(push.Requested >= 30);
        }
        Assert.True(push.Complete && push.Moving);
    }
    [Theory]
    [InlineData(-1500, 1, 45, 80)]
    [InlineData(-200, -1, 200, 160)]
    [InlineData(-200, -1, 113, 113)]
    public void AsyncPushTakesFourStrokesAndStaysInWorkArea(int petX, int sign, int request, int distance)
    {
        var plan = PushPlan.Find(World(App), new(petX, 650), null, 270, request)!.Value;
        Assert.Equal(sign, plan.Sign);
        Assert.Equal(distance, plan.Distance);
        var state = new WindowPush(plan);
        var current = App;
        int count = 0, last = 0;
        bool Write(PushPlan p, int dx)
        {
            count++;
            Assert.True(p.SafeAt(dx));
            Assert.True((dx - last) * sign > 0);
            last = dx;
            current = App with { Bounds = App.Bounds with { Left = App.Bounds.Left + dx, Right = App.Bounds.Right + dx } };
            return true;
        }
        for (int i = 0; i < 100; i++) state.Advance(current, i * Step, i * Step, Write);
        Assert.True(state.Complete);
        Assert.InRange(count, 30, 95);
        Assert.Equal(sign * distance, state.Actual);
        Assert.Equal(App.Bounds.Top, current.Bounds.Top);
        Assert.Equal(App.Bounds.X.Length, current.Bounds.X.Length);
    }
    [Fact]
    public void DelayedOrDeniedMovesGetFullGraceIntervalBeforeBlockedFeedback()
    {
        var plan = PushPlan.Find(World(App), new(-240, 500), null, 270, 100)!.Value;
        int count = 0;
        var push = new WindowPush(plan);
        for (int i = 0; i < 120; i++) push.Advance(App, i * Step, i * Step, (_, _) => { count++; return true; });
        Assert.True(count > 10 && push.Requested >= 30);
        Assert.True(push.Blocked);
        var refused = new WindowPush(plan);
        Assert.Equal(PushResult.Waiting, refused.Advance(App, .3f, .3, (_, _) => false));
        Assert.Equal(PushResult.Waiting, refused.Advance(App, .50f, .5, (_, _) => false));
        Assert.Equal(PushResult.Blocked, refused.Advance(App, .8f, .8, (_, _) => false));
        Assert.True(refused.Blocked);
    }
    [Fact]
    public void MaximizedNeverMovesButHasReachableInsideBraceAndTwoSecondsOfPanting()
    {
        var w = App with { Bounds = Work, Maximized = true };
        Assert.True(PushPlan.Find(World(w), new(-310, 560), null, 270, 100)!.Value.Inside);
        var plan = PushPlan.Find(World(w), new(-310, 560), new(-250, 600), 270, 100)!.Value;
        Assert.True(plan.Inside);
        var push = new WindowPush(plan);
        Assert.Equal(PushResult.Blocked, push.Advance(w, 1, 1, (_, _) => throw new Exception()));
        var b = Pet();
        b.StartPlay(Intent.Push, plan.Contact(0), 0, plan.Sign);
        int pushing = 0, panting = 0;
        for (int i = 0; i < 500; i++)
        {
            Tick(b);
            if (b.Play == PlayPhase.Push) { Assert.True(Work.Contains(b.Center)); pushing++; }
            if (b.Play == PlayPhase.Pant) panting++;
        }
        Assert.InRange(pushing, 90, 91);
        Assert.InRange(panting, 120, 121);
        Assert.True(b.Grounded);
    }
    [Fact]
    public void ProtectedHiddenCoveredAndReusedHandlesAreNotMoved()
    {
        var cover = App with { Handle = 9, Bounds = Work, Pushable = false };
        Assert.Null(PushPlan.Find(World(cover, App), default, new(-820, 580), 270, 95));
        // Even a small protected popup with both walls of the rear app exposed
        // must not cause a manual request to move the wrong application.
        var popup = cover with { Bounds = new(-930, 530, -700, 650) };
        Assert.Null(PushPlan.Find(World(popup, App), default, new(-820, 580), 270, 95));
        Assert.NotNull(PushPlan.Find(World(popup, App), default, new(-1080, 580), 270, 95));
        Assert.Null(PushPlan.Find(World(App), default, null, 270, 95, App.Handle));
        Assert.Null(PushPlan.Find(World(App with { Bar = BarEdge.Bottom }), default, null, 270, 95));
        Assert.Null(PushPlan.Find(World(App with { Bounds = App.Bounds with { Top = -100 } }), default, null, 270, 95));
        var plan = PushPlan.Find(World(App), default, null, 270, 95)!.Value;
        foreach (var lost in new[] { default, App with { ProcessId = 2 }, App with { Pushable = false },
            App with { Bounds = App.Bounds with { Bottom = 911 } } })
        {
            var push = new WindowPush(plan);
            Assert.Equal(PushResult.Lost, push.Advance(lost, .3f, .3, (_, _) => throw new Exception()));
        }
    }
    [Fact]
    public void TiltNodSleepAndStretchRemainInterruptible()
    {
        var b = Pet();
        Assert.True(b.StartHabit(Intent.Tilt));
        Tick(b, 45);
        Assert.InRange(.2356f * b.Tilt * 180 / MathF.PI, 12, 15);
        Tick(b, 140);
        Assert.True(b.StartHabit(Intent.Nap));
        Tick(b, 93);
        Assert.True(b.Nod > .9f && b.Mode == Travel.Sit);
        Tick(b, 30);
        Assert.True(b.Nod < .1f);
        Tick(b, 410);
        Assert.True(b.DeepSleep);
        var state = new ThreeLayerHfsm();
        state.Tick(.1f, b, false);
        Assert.Equal(BaseState.LieSleep, state.Base);
        b.Wake();
        Tick(b, 43);
        Assert.True(b.Stretch > .9f);
        Tick(b, 50);
        Assert.Equal(Habit.None, b.Habit);
        Assert.Equal(Travel.Stand, b.Mode);
    }
}
