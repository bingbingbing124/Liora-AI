using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class DesktopMotionTests
{
    static readonly DesktopRect Bounds = new(0, 0, 1920, 1080);
    static readonly MonitorArea Monitor = new(Bounds, new(0, 0, 1920, 1040), true);
    static readonly DesktopWindow App = new(7, new(400, 500, 1200, 900), 8);
    static DesktopTopology World(params DesktopWindow[] windows) => DesktopTopologyBuilder.Build(new(Bounds, [Monitor], windows, false));
    static PetMotion Body(DesktopTopology world)
    {
        var b = new PetMotion(new(), .75f, new(1920, 1040));
        b.SetDesktop(world); b.Recall(); return b;
    }
    static void ReleaseAt(PetMotion b, Vector2 center)
    {
        b.Grab(b.Center, 0);
        b.Drag(center, .3);
        b.Release(center, .5);
    }
    static void Tick(PetMotion b, int frames = 1)
    {
        for (int i = 0; i < frames; i++) b.Step(1f / 60);
    }
    static PetMotion Standing()
    {
        var b = Body(World(App));
        ReleaseAt(b, new(800, 190)); Tick(b, 120);
        Assert.Equal(App.Handle, b.AnchorHandle);
        Assert.Equal(new Vector2(800, 365), b.Center);
        return b;
    }
    [Fact]
    public void WalkRunAndSitUseTheCurrentExposedSpanOrTaskbar()
    {
        var b = Standing(); var hfsm = new ThreeLayerHfsm();
        b.Mode = Travel.Walk; Tick(b, 60); hfsm.Tick(.1f, b, false);
        Assert.Equal(BaseState.Walk, hfsm.Base);
        Assert.InRange(b.Center.X, 732, 734);
        b.Mode = Travel.Run; Tick(b, 60); hfsm.Tick(.1f, b, false);
        Assert.Equal(BaseState.Run, hfsm.Base);
        Assert.InRange(b.Center.X, 608, 610);
        b.SetDesktop(World(new(1, new(200, 400, 550, 600)), App));
        for (int i = 0; i < 400; i++) { Tick(b); Assert.InRange(b.Center.X, 550, 1192); }
        b.Mode = Travel.Sit; var still = b.Center; Tick(b, 80); hfsm.Tick(.1f, b, false);
        Assert.Equal(still, b.Center); Assert.Equal(BaseState.SitRest, hfsm.Base);
        b.Recall(); b.Mode = Travel.Walk; Tick(b, 60);
        Assert.Equal(905, b.Center.Y); Assert.InRange(b.Center.X, 1690, 1693);
    }
    [Fact]
    public void ResizeAndMoveFollowNormalizedAnchorThenCloseInheritsVelocity()
    {
        var b = Standing(); b.Mode = Travel.Sit;
        b.SetDesktop(World(new DesktopWindow(7, new(410, 506, 1230, 930)))); Tick(b);
        Assert.Equal(new Vector2(820, 371), b.Center); Assert.NotEqual(0, b.Lean);
        b.SetDesktop(World()); Tick(b);
        Assert.False(b.Grounded); Assert.True(b.Surprised);
        Assert.InRange(b.Velocity.X, 1199, 1201); Assert.InRange(b.Velocity.Y, 390, 392);
        Assert.Equal(0, b.AnchorHandle);
        Tick(b, 240); Assert.True(b.Grounded); Assert.Equal(905, b.Center.Y);
    }
    [Fact]
    public void OcclusionDropsToNextVisiblePlatformAndIdleAnchorDoesNotKeepStaleSpeed()
    {
        var b = Standing();
        DesktopWindow moved = new(7, new(405, 505, 1205, 905));
        b.SetDesktop(World(moved)); Tick(b, 30);
        b.SetDesktop(World(new(9, new(700, 350, 900, 650)), new(8, new(400, 720, 1100, 960)), moved)); Tick(b);
        Assert.True(b.Surprised); Assert.Equal(0, b.Velocity.X);
        Tick(b, 150); Assert.Equal(8, b.AnchorHandle); Assert.Equal(585, b.Center.Y);
    }
    [Fact]
    public void ShakeDetachesEvenWhenWindowStillUnderFeet()
    {
        var b = Standing(); b.SetDesktop(World(new DesktopWindow(7, new(432, 500, 1232, 900)))); Tick(b);
        Assert.False(b.Grounded); Assert.Equal(0, b.AnchorHandle); Assert.True(b.Surprised);
        Assert.InRange(b.Velocity.X, 1919, 1921); Assert.True(b.Center.Y > 365);
        Tick(b, 300); Assert.Equal(905, b.Center.Y);
    }
    [Theory]
    [InlineData(350)]
    [InlineData(1250)]
    public void ClimbFollowsBothAxesThenPullsOntoTop(int x)
    {
        var b = Body(World(App)); ReleaseAt(b, new(x, 700)); Tick(b);
        Assert.True(b.Climbing); var initial = b.Center;
        var hfsm = new ThreeLayerHfsm(); hfsm.Tick(.01f, b, false);
        Assert.Equal(BaseState.ClimbVerticalEdge, hfsm.Base);
        b.SetDesktop(World(new DesktopWindow(7, new(411, 510, 1211, 910), 8))); Tick(b);
        Assert.Equal(initial.X + 11, b.Center.X, 2); Assert.InRange(b.Center.Y - initial.Y, 8, 9);
        bool pulled = false;
        for (int i = 0; i < 200; i++) { Tick(b); pulled |= b.PullingUp; }
        Assert.True(pulled); Assert.True(b.Grounded); Assert.False(b.Climbing);
        Assert.Equal(7, b.AnchorHandle); Assert.Equal(375, b.Center.Y); Assert.InRange(b.Center.X, 419, 1203);
    }
    [Fact]
    public void BrokenClimbRouteAndFastThrowsDoNotLatch()
    {
        var b = Body(World(new(8, new(310, 540, 500, 620)), App));
        ReleaseAt(b, new(350, 700)); Tick(b); Assert.False(b.Climbing);
        b.SetDesktop(World(App)); b.Grab(b.Center, 1); b.Drag(new(220, 700), 1.4); b.Release(new(350, 700), 1.45); Tick(b);
        Assert.True(b.Tumbling); Assert.False(b.Climbing);
        ReleaseAt(b, new(350, 700)); Tick(b); Assert.True(b.Climbing);
        b.SetDesktop(World()); Tick(b); Assert.False(b.Climbing); Assert.True(b.Surprised); Assert.True(b.Velocity.Y > 0);
    }
    [Fact]
    public void DragOverridesAnchorAndCrossesToNegativeMonitorWithLocalFloor()
    {
        var b = Standing(); DesktopRect left = new(-1280, -200, 0, 824);
        b.SetDesktop(DesktopTopologyBuilder.Build(new(new(-1280, -200, 1920, 1080), [Monitor, new(left, left with { Bottom = 780 }, false, 1.5f)], [App], false)));
        b.Grab(b.Center, 0); Assert.Equal(0, b.AnchorHandle);
        b.Drag(new(-40, 300), .2); Assert.Equal(-40, b.Center.X);
        b.Release(new(-500, 300), .6); Tick(b, 240);
        Assert.Equal(new Vector2(-500, 645), b.Center);
        b.Recall(); Assert.Equal(905, b.Center.Y); Assert.True(b.Center.X > 0);
    }
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void UpwardFlingPassesThroughAndFallsOntoHighestLedge(int fps)
    {
        var b = Body(World(new(6, new(410, 780, 1210, 900)), App));
        b.Grab(b.Center, 0);
        b.Drag(new(800, 890), .25);
        b.Release(new(800, 770), .32);
        bool above = false;
        for (int i = 0; i < 5 * fps; i++)
        {
            b.Step(1f / fps);
            above |= b.Center.Y < 350;
        }
        Assert.True(above);
        Assert.Equal(7, b.AnchorHandle);
        Assert.Equal(365, b.Center.Y);
    }
    [Fact]
    public void DisablingWindowInteractionDuringClimbFallsAndCancelDoesNotThrow()
    {
        var b = Body(World(App)); ReleaseAt(b, new(350, 700)); Tick(b);
        Assert.True(b.Climbing);
        b.SetDesktop(DesktopTopologyBuilder.Build(new(Bounds, [Monitor], [App], false), 1, false)); Tick(b);
        Assert.False(b.Climbing); Assert.True(b.Surprised);
        b.Grab(b.Center, 1); b.Drag(new(800, 250), 1.03); b.CancelGrab(); Tick(b);
        Assert.False(b.Dragging); Assert.False(b.Tumbling); Assert.Equal(0, b.Velocity.X);
        Tick(b, 240); Assert.Equal(905, b.Center.Y);
    }
    [Fact]
    public void DownwardDiagonalShakeIsSpeedLimitedAndTransfersBothAxes()
    {
        var b = Standing(); b.SetDesktop(World(new DesktopWindow(7, new(464, 564, 1264, 964)))); Tick(b);
        Assert.True(b.Surprised); Assert.False(b.Grounded);
        Assert.InRange(b.Velocity.X, 1555, 1556); Assert.InRange(b.Velocity.Y, 1586, 1587);
    }
    // A monitor stacked above the primary with its own bottom taskbar: the
    // work areas are 40 px apart, but the screens share the y = 0 seam.
    static readonly DesktopRect Above = new(0, -1080, 1920, 0);
    static readonly DesktopWindow AboveBar = new(9, new(0, -40, 1920, 0), 0, BarEdge.Bottom);
    static DesktopTopology Stacked(params DesktopWindow[] windows) => DesktopTopologyBuilder.Build(new(new(0, -1080, 1920, 1080),
        [Monitor, new(Above, new(0, -1080, 1920, -40), false)], [AboveBar, .. windows], false));
    [Fact]
    public void StackedMonitorSeamBehindATaskbarIsNotACeiling()
    {
        var b = Body(Stacked());
        b.Grab(b.Center, 0); b.Drag(new(800, -500), .4); b.Release(new(800, -500), 1);
        Assert.Equal(-500, b.Center.Y);
        Tick(b, 240);
        // Released above the upper taskbar, she lands on it instead of the primary floor.
        Assert.True(b.Grounded); Assert.Equal(AboveBar.Handle, b.AnchorHandle); Assert.Equal(-175, b.Center.Y);
    }
    [Fact]
    public void GoToReachesAWindowOnAMonitorStackedAbove()
    {
        var upper = new DesktopWindow(11, new(400, -800, 1200, -300), 0);
        var b = Body(Stacked(upper));
        Assert.Equal(905, b.Center.Y);
        Assert.True(b.GoTo(new(800, -600)));
        Tick(b, 900);
        Assert.True(b.Grounded); Assert.Equal(upper.Handle, b.AnchorHandle); Assert.Equal(-935, b.Center.Y);
    }
    // Easter egg: swung hard while held, she lands dizzy, then duck-sits.
    static PetMotion SwingAndDrop(float reach)
    {
        var b = Body(World());
        var start = b.Center;
        b.Grab(start, 0);
        double t = 0;
        foreach (var x in new[] { 0, reach, -reach, reach, 0 })
        {
            t += .1;
            b.Drag(start + new Vector2(x, -200), t);
        }
        // Released long after the last sample: no throw, just a drop.
        b.Release(start + new Vector2(0, -200), t + .5);
        Tick(b, 120);
        return b;
    }
    [Fact]
    public void ShakenHardThenDroppedSheReelsThenDuckSits()
    {
        var b = SwingAndDrop(150);
        Assert.True(b.Grounded);
        Assert.Equal(Habit.Dizzy, b.Habit);
        Tick(b, (int)(PetMotion.DizzySeconds * 60) + 5);
        Assert.Equal(Habit.DuckSit, b.Habit);
        Assert.Equal(Travel.Sit, b.Mode);
        Tick(b, (int)(PetMotion.DuckSitSeconds * 60) + 5);
        Assert.Equal(Habit.None, b.Habit);
        Assert.Equal(Travel.Stand, b.Mode);
    }
    [Fact]
    public void GentleSwayDoesNotMakeHerDizzy()
    {
        var b = SwingAndDrop(25);
        Assert.True(b.Grounded);
        Assert.Equal(Habit.None, b.Habit);
    }
    [Fact]
    public void LeftAndRightMonitorSeamIsNotABounceWall()
    {
        DesktopRect left = new(-1280, -200, 0, 824);
        var b = Body(DesktopTopologyBuilder.Build(new(new(-1280, -200, 1920, 1080), [Monitor, new(left, left, false)], [], false)));
        b.Grab(b.Center, 0); b.Drag(new(180, 300), .4); b.Release(new(100, 300), .48);
        Tick(b, 12);
        Assert.True(b.Center.X < 0); Assert.True(b.Velocity.X < 0);
        Tick(b, 180); Assert.Equal(689, b.Center.Y);
    }
}
