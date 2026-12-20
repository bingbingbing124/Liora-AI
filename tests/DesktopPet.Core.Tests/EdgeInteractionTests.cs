using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class EdgeInteractionTests
{
    static readonly DesktopRect Screen = new(0, 0, 1920, 1080);
    static readonly DesktopWindow Bar = new(2, new(0, 1040, 1920, 1080), 0, BarEdge.Bottom);
    static readonly DesktopWindow App = new(7, new(600, 340, 1120, 810), 8);
    static DesktopTopology World(params DesktopWindow[] apps) => DesktopTopologyBuilder.Build(
        new(Screen, [new(Screen, Screen with { Bottom = 1040 }, true)], [Bar, .. apps], false));
    static void Tick(PetMotion b, int n = 1)
    {
        for (int i = 0; i < n; i++) b.Step(1f / 60);
    }
    static PetMotion At(float x, float y)
    {
        var b = new PetMotion(new(), .76f, Screen.Max, () => .9f);
        b.SetDesktop(World(App)); b.Recall();
        b.Grab(b.Center, 0); b.Drag(new(x, y), .5); b.Release(new(x, y), .8);
        Tick(b, 85);
        return b;
    }
    [Theory]
    [InlineData(410, -1)]
    [InlineData(1300, 1)]
    public void AppSideWinsOverTaskbarAndEntryAndExitAreContinuous(int x, int side)
    {
        var b = At(x, 905);
        var pos = b.Center;
        Assert.True(b.TogglePeek());
        Assert.Equal(7, b.PeekHandle); Assert.Equal(side, b.PeekSide);
        Assert.Equal(pos, b.Center);
        int enter = 0, pause = 0, reveal = 0;
        bool flew = false;
        for (int i = 0; i < 300 && b.PeekPhase != PeekStage.Watch; i++)
        {
            Tick(b);
            flew |= b.Flapping;
            if (b.PeekPhase == PeekStage.Enter) enter++;
            if (b.PeekPhase == PeekStage.Pause) pause++;
            if (b.PeekPhase == PeekStage.Reveal) reveal++;
            Assert.True(Vector2.Distance(pos, b.Center) < 18);
            pos = b.Center;
        }
        Assert.True(flew);
        Assert.InRange(enter, 35, 38); Assert.InRange(pause, 8, 10); Assert.InRange(reveal, 22, 25);
        Assert.Equal(PeekStage.Watch, b.PeekPhase);
        Assert.Equal(-.25f, b.PlaneOffset, 4);
        Assert.InRange(MathF.Abs(b.PeekLean) * 180 / MathF.PI, 30, 38);
        Assert.InRange((b.PeekContact.X - b.Center.X) * side - .145f * 270, 40, 55);
        Assert.Equal(b.PeekContact.X, b.PalmPoint(true).X);
        Assert.Equal(b.PeekContact.X, b.PalmPoint(false).X);
        Assert.True(MathF.Abs(b.PalmPoint(true).Y - b.PalmPoint(false).Y) > 30);
        b.Duck(); Tick(b, 30);
        Assert.True(MathF.Abs(b.PeekLean) < .12f && b.PeekGrip < .01f);
        Tick(b, 130);
        pos = b.Center;
        Assert.True(b.TogglePeek());
        int count = 0;
        while (b.Peeking && count++ < 55)
        {
            Tick(b);
            Assert.True(Vector2.Distance(pos, b.Center) < 18);
            pos = b.Center;
        }
        Assert.InRange(count, 38, 41);
        Assert.False(b.Grounded);
        Assert.True(b.Velocity.X * side > 0 && b.Gliding);
        Tick(b, 360); Assert.True(b.Grounded);
        Assert.Equal(1040, b.Lip, 2);
    }
    [Fact]
    public void TopExitPressesThenUsesKneeRecoveryOnOriginalLedge()
    {
        var b = At(873, 161);
        Assert.True(b.TogglePeek());
        Assert.Equal(0, b.PeekSide);
        Tick(b, 80);
        Assert.Equal(1, b.PeekGrip);
        Assert.Equal(b.PeekContact.Y, b.PalmPoint(true).Y);
        Assert.Equal(b.PeekContact.Y, b.PalmPoint(false).Y);
        var start = b.Center;
        b.Choose(Travel.Walk);
        Assert.Equal(start, b.Center);
        Tick(b, 9);
        Assert.True(b.Center.Y < start.Y && b.PeekGrip > .9f);
        Tick(b, 35);
        Assert.True(b.Grounded && !b.Peeking && b.LandingCompression > 0);
        Assert.Equal(7, b.AnchorHandle);
        Assert.Equal(App.Bounds.Top, b.Lip, 2);
        Assert.Equal(Travel.Walk, b.Mode);
    }
    [Fact]
    public void SideAnchorFollowsBothAxesThenDropsIfCoveredOrClosed()
    {
        var b = At(1290, 905);
        Assert.True(b.TogglePeek()); Tick(b, 170);
        var old = b.Center;
        b.SetDesktop(World(App with { Bounds = new(610, 345, 1130, 815) })); Tick(b);
        Assert.Equal(old.X + 10, b.Center.X, 2); Assert.Equal(old.Y + 5, b.Center.Y, 2);
        b.SetDesktop(World(new(30, new(1020, 300, 1310, 900)), App)); Tick(b);
        Assert.False(b.Peeking); Assert.False(b.Grounded);
        Assert.Equal(0, b.MaskHandle);
        Assert.True(b.Surprised);
    }
    [Fact]
    public void UnusableAppFallsBackToTaskbarAndUnrelatedWindowCannotWinByZAlone()
    {
        var full = new DesktopWindow(1, Screen with { Bottom = 1040 });
        var bar = PeekPlanner.Nearest(World(full), new(600, 905), 270, 103, 0);
        Assert.Equal(2, bar?.Window.Handle);
        var front = new DesktopWindow(3, new(200, 350, 520, 760), 8);
        var best = PeekPlanner.Nearest(World(front, App), new(1300, 650), 270, 103, 0);
        Assert.Equal(7, best?.Window.Handle);
        Assert.Equal(1, best?.Side);
        Assert.False(PeekPlanner.Exposed(World(front, App), 7, -1, new(600, 334), 270));
    }
    [Theory]
    [InlineData(35.99f, 40, PouncePhase.None)]
    [InlineData(-48, -91, PouncePhase.None)]
    [InlineData(-61, -91, PouncePhase.Grab)]
    [InlineData(61, 40, PouncePhase.Grab)]
    [InlineData(36, 100, PouncePhase.None)]
    [InlineData(-36, 300, PouncePhase.None)]
    [InlineData(0, 260, PouncePhase.None)]
    [InlineData(0, 300, PouncePhase.None)]
    [InlineData(80, 60, PouncePhase.Jump)]
    [InlineData(-218, 260, PouncePhase.Jump)]
    [InlineData(220, 260.1f, PouncePhase.Fly)]
    [InlineData(-221, 300, PouncePhase.None)]
    [InlineData(215, 80, PouncePhase.None)]
    [InlineData(88, 230, PouncePhase.None)]
    public void PointerConeAndGrabRanges(float dx, float dy, PouncePhase expected)
        => Assert.Equal(expected, PetMotion.PointerAction(dx, dy));
    [Theory]
    [InlineData(41, false)]
    [InlineData(159, false)]
    [InlineData(260, false)]
    [InlineData(261, true)]
    [InlineData(470, true)]
    public void LiveAimLaunchesDiagonallyTouchesThenLands(float above, bool flight)
    {
        var b = At(1460, 905);
        Assert.True(b.ChasePointer(new(1280, 850), 814));
        Tick(b, 20);
        b.TrackPointer(new(1330, 814 - above), 814);
        bool launched = false, flapped = false, glided = false, contact = false, flex = false;
        for (int i = 0; i < 500; i++)
        {
            var previous = b.Center;
            Tick(b);
            if (!launched && !b.Grounded)
            {
                launched = true;
                Assert.InRange(previous.X - 1330, 79.99f, 220.01f);
                Assert.True(b.Velocity.X < 0 && b.Velocity.Y < 0);
            }
            flapped |= b.Pounce == PouncePhase.Fly && b.Flapping;
            glided |= b.Gliding;
            flex |= b.LandingCompression > .01f;
            if (b.Pounce != PouncePhase.Touch) continue;
            contact = true;
            Assert.Equal(1330, b.Center.X, 2);
            Assert.Equal(1, b.ReachBlend, 2);
            Assert.True(b.Center.Y < 905);
            Assert.False(b.CanResize);
        }
        Assert.True(launched && contact && flex && b.Grounded);
        Assert.Equal(flight, flapped); Assert.Equal(flight, glided);
        Assert.Equal(PouncePhase.None, b.Pounce);
        Assert.Equal(1040, b.Lip, 2);
    }
    [Fact]
    public void NearOverheadTargetGetsADiagonalRunUp()
    {
        var b = At(1470, 905);
        Assert.True(b.ChasePointer(new(1470, 658), 814));
        for (int i = 0; i < 120 && b.Grounded; i++) Tick(b);
        Assert.Equal(PouncePhase.Jump, b.Pounce);
        Assert.True(MathF.Abs(b.Velocity.X) > 60 && b.Velocity.Y < 0);
    }
    [Theory]
    [InlineData(-1, 60, 120)]
    [InlineData(1, 30, 230)]
    [InlineData(1, 144, 360)]
    public void RunningInterceptHasNoStopAndLeadsMovingCursor(int sign, int fps, float above)
    {
        var b = At(1300, 905);
        var pointer = new Vector2(b.Center.X + sign * 350, 814 - above);
        Assert.True(b.ChasePointer(pointer, 814));
        for (int i = 0; i < fps * 3; i++)
        {
            var old = b.Center;
            pointer.X += sign * 26f / fps;
            b.TrackPointer(pointer, 814);
            b.Step(1f / fps);
            Assert.True((b.Center.X - old.X) * sign > 0);
            if (b.Grounded) continue;
            float range = MathF.Abs(pointer.X - old.X);
            Assert.InRange(range, 80, 221);
            Assert.InRange(MathF.Atan2(above, range) * 180 / MathF.PI, 34.7f, 65.1f);
            Assert.InRange((b.PointerTarget.X - pointer.X) * sign, 1, 41);
            Assert.True(b.Velocity.X * sign > 0 && b.Velocity.Y < 0);
            return;
        }
        Assert.Fail("No intercept");
    }
    [Theory]
    [InlineData(-230, 814)]
    [InlineData(125, 905)]
    [InlineData(0, 852)]
    public void GroundGrabTapsTwiceAndKeepsSupport(int dx, int y)
    {
        var b = At(1400, 905);
        var pointer = new Vector2(1400 + dx, y);
        Assert.True(b.ChasePointer(pointer, 814));
        var state = new ThreeLayerHfsm();
        int taps = 0;
        bool last = false;
        for (int i = 0; i < 300 && b.Navigating; i++)
        {
            Tick(b);
            Assert.True(b.Grounded && !b.Flapping);
            if (!b.GrabbingPointer) continue;
            state.Tick(.016f, b, false);
            Assert.Equal(BaseState.PointerGrab, state.Base);
            Assert.Equal(LifeState.Happy, state.Life);
            Assert.InRange(MathF.Abs(b.Center.X - pointer.X), b.GrabDistance(b.Facing) - .001f, b.GrabDistance(b.Facing) + 1.5f);
            bool touching = b.ReachBlend >= .999f && b.Tap < .01f;
            if (touching && !last) taps++;
            last = touching;
        }
        Assert.Equal(2, taps);
        Assert.True(b.CanResize);
    }
    [Theory]
    [InlineData(-1, .50f, 35)]
    [InlineData(1, .75f, 43.2f)]
    [InlineData(-1, 1f, 64.8f)]
    [InlineData(1, 1.5f, 86.4f)]
    [InlineData(-1, 2f, 129.6f)]
    public void GrabStopsAtTheMeasuredArmLengthWithoutOvershoot(int facing, float scale, float expected)
    {
        var b = At(1380, 905);
        b.SetArmLengths(new(80, 90));
        b.Resize(scale);
        Tick(b);
        Assert.Equal(expected, b.GrabDistance(facing), 3);
        var pointer = b.Center + new Vector2(facing * 210, -60 * scale);
        Assert.True(b.ChasePointer(pointer, b.Center.Y - 91 * scale));
        for (int i = 0; i < 500 && !b.GrabbingPointer; i++)
        {
            b.Step(1f / 30);
            Assert.True(b.Grounded && !b.Flapping);
            Assert.True((pointer.X - b.Center.X) * facing >= MathF.Max(35, expected - .001f));
        }
        Assert.True(b.GrabbingPointer);
        Assert.Equal(facing, b.Facing);
        Assert.InRange(MathF.Abs(pointer.X - b.Center.X), expected - .001f, expected + 1.5f * scale);
        b.TrackPointer(b.Center + new Vector2(facing * 29, -60 * scale), b.Center.Y - 91 * scale);
        Assert.Equal(pointer, b.PointerTarget);
    }
    [Fact]
    public void CloseGrabBacksUpWithoutChangingSides()
    {
        var b = At(1350, 905);
        b.SetArmLengths(new(84, 84));
        var point = b.Center + new Vector2(16, -70);
        Assert.True(b.ChasePointer(point, 814));
        for (int i = 0; i < 60 && !b.GrabbingPointer; i++)
        {
            float prev = b.Center.X;
            Tick(b);
            Assert.True(b.Center.X <= prev);
        }
        Assert.True(b.GrabbingPointer);
        Assert.Equal(.72f * 84, point.X - b.Center.X, 3);
    }
    [Fact]
    public void ShortOrResizedFrameCannotExposeTheLowerBody()
    {
        var shortApp = App with { Bounds = App.Bounds with { Top = 120, Bottom = 280 } };
        Assert.Equal(Bar.Handle, PeekPlanner.Nearest(World(shortApp), new(1250, 600), 270, 100, 0)?.Window.Handle);
        var b = At(1300, 905);
        Assert.True(b.TogglePeek()); Tick(b, 200);
        b.SetDesktop(World(App with { Bounds = App.Bounds with { Bottom = 700 } }));
        Tick(b);
        Assert.False(b.Peeking);
    }
    [Fact]
    public void HighPounceGlidesToFirstExposedWindow()
    {
        var b = At(850, 905);
        b.SetDesktop(World(new DesktopWindow(10, new(600, 792, 940, 960))));
        Assert.True(b.ChasePointer(new(850, 364), 814));
        Tick(b, 400);
        Assert.Equal(10, b.AnchorHandle); Assert.Equal(792, b.Lip, 2);
    }
    [Fact]
    public void GrabCancelsFlightAndPeekWithoutReturningToOldContact()
    {
        var b = At(1380, 905);
        Assert.True(b.ChasePointer(new(1380, 300), 814)); Tick(b, 85);
        Assert.True(b.Flapping);
        b.Grab(b.Center, 5);
        Assert.False(b.Flapping); Assert.False(b.Navigating);
        b.CancelGrab(); Tick(b, 220);
        Assert.True(b.TogglePeek()); Tick(b, 210); var pos = b.Center;
        b.Grab(pos, 10);
        Assert.Equal(pos, b.Center); Assert.Equal(0, b.MaskHandle);
    }
    [Fact]
    public void WorldDrapeClearsHeadSphereAlongWholePanel()
    {
        var sphere = new Capsule(new(0, -.34f, 0), new(0, -.34f, 0), .13f);
        var axis = SkirtSkinGuard.Drape(default, -Vector3.UnitY, 1.2f, -Vector3.UnitZ, [sphere]);
        Assert.True(axis.Y < -.8f);
        Assert.True(SkirtSkinGuard.RestDistance(default, axis * 1.2f, sphere) >= sphere.Radius);
    }
}
