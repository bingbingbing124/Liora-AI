using System;
using System.Linq;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class TopologyTests
{
    static readonly DesktopRect Screen = new(0, 0, 1920, 1080);
    static readonly MonitorArea Main = new(Screen, new(0, 0, 1920, 1040), true);
    static DesktopTopology Build(params DesktopWindow[] windows) => DesktopTopologyBuilder.Build(new(Screen, [Main], windows, false));

    [Fact]
    public void UnsortedNestedTouchingCutsAndEmptyIntervals()
    {
        Interval[] cuts = [new(80, 90), new(10, 30), new(-10, 0), new(30, 40), new(10, 20), new(52, 51), new(90, 110), new(62, 62)];
        Assert.Equal(new Interval[] { new(0, 10), new(40, 80) }, IntervalSubtractor.Subtract(new(0, 100), cuts));
        Assert.Empty(IntervalSubtractor.Subtract(new(4, 4), []));
        Assert.Empty(IntervalSubtractor.Subtract(new(1, 8), [new(-5, 10)]));
    }
    [Fact]
    public void RandomIntervalsAgreeWithPixelOracle()
    {
        Random rng = new(823);
        for (int k = 0; k < 300; k++)
        {
            var cuts = Enumerable.Range(0, rng.Next(20)).Select(_ => new Interval(rng.Next(-60, 61), rng.Next(-60, 61))).ToArray();
            var parts = IntervalSubtractor.Subtract(new(-40, 40), cuts).ToArray();
            Assert.All(parts, p => Assert.True(p.Length > 0));
            Assert.Equal(Enumerable.Range(-40, 80).Where(x => !cuts.Any(c => c.Contains(x))),
                parts.SelectMany(p => Enumerable.Range((int)p.Start, (int)p.Length)));
        }
    }
    [Fact]
    public void FrontToBackUnionSplitsTopAndBothSidesIndependently()
    {
        var world = Build(new(1, new(0, 90, 140, 160)), new(2, new(190, 50, 240, 110)),
            new(3, new(210, 70, 260, 190)), new(4, new(280, 200, 320, 250)), new(5, new(100, 100, 300, 300)));
        Assert.Equal(new Interval[] { new(140, 190), new(260, 300) }, world.Ledges.Where(l => l.Handle == 5).Select(l => l.Span));
        Assert.Equal(new ClimbableWall[] { new(5, 100, new(160, 300), false), new(5, 300, new(100, 200), true), new(5, 300, new(250, 300), true) }, world.Walls.Where(l => l.Handle == 5));
        Assert.Equal(new Interval(0, 140), world.Ledges[0].Span);
    }
    [Fact]
    public void TouchingOuterBorderDoesNotOccludeButIdenticalBoundsDo()
    {
        DesktopWindow target = new(5, new(100, 100, 300, 300));
        var world = Build(new(1, new(100, 0, 300, 100)), new(2, new(300, 100, 500, 300)), target, target with { Handle = 6 });
        Assert.Equal(200, Assert.Single(world.Ledges, l => l.Handle == 5).Span.Length);
        Assert.Equal(2, world.Walls.Count(l => l.Handle == 5));
        Assert.DoesNotContain(world.Ledges, l => l.Handle == 6);
        Assert.DoesNotContain(world.Walls, l => l.Handle == 6);
    }
    [Fact]
    public void RoundedCornersCutOnlyCoveredPixelsAndSkipUnplantableArcs()
    {
        var world = Build(new(1, new(100, 80, 300, 260), 8), new(2, new(0, 80, 400, 400)));
        Assert.Equal(new Interval(108, 292), world.Ledges[0].Span);
        Assert.Equal(new Interval(88, 252), world.Walls[0].Span);
        Assert.Equal(new Interval[] { new(0, 108), new(292, 400) }, world.Ledges.Skip(1).Select(l => l.Span));
    }
    [Fact]
    public void NegativeMonitorCoordinatesGapsAndDpiRemainInOneSpace()
    {
        DesktopRect b = new(-1600, -200, -200, 800);
        MonitorArea left = new(b, b, false, 1.5f);
        var world = DesktopTopologyBuilder.Build(new(new(-1600, -200, 1920, 1080), [left, Main],
            [new(1, new(-1700, 200, 600, 900))], false), 2);
        Assert.Equal(new WalkableLedge[] { new(1, 100, new(-800, -100)), new(1, 100, new(0, 300)) }, world.Ledges);
        Assert.True(Assert.Single(world.Walls).Right);
        Assert.False(world.Nearest(new(-300, 0)).Primary);
        Assert.True(world.Nearest(new(-5, 120)).Primary);
    }
    [Fact]
    public void TaskbarOccludesWindowsInActualOrderWithoutClimbableSides()
    {
        DesktopWindow bar = new(1, new(0, 1040, 1920, 1080), 0, BarEdge.Bottom);
        DesktopWindow app = new(2, new(300, 900, 500, 1080));
        var front = Build(bar, app);
        Assert.All(front.Walls, w => { Assert.Equal(2, w.Handle); Assert.Equal(1040, w.Span.End); });
        Assert.Equal(2, Build(app, bar).Ledges.Count(l => l.Handle == 1));
        var off = DesktopTopologyBuilder.Build(new(Screen, [Main], [app, bar], false), 1, false);
        Assert.Equal(1, Assert.Single(off.Ledges).Handle);
        Assert.Empty(off.Walls);
    }
    [Fact]
    public void SideAndSlidingBarsDoNotReserveHiddenPixels()
    {
        MonitorArea m = new(Screen, Screen, true);
        Assert.Equal(2, DesktopPolicy.WorkWithBar(m, new(1, new(-38, 0, 2, 1080), 0, BarEdge.Left)).Left);
        Assert.Equal(1900, DesktopPolicy.WorkWithBar(m, new(1, new(1900, 0, 1940, 1080), 0, BarEdge.Right)).Right);
        Assert.Equal(40, DesktopPolicy.WorkWithBar(m, new(1, new(0, 0, 1920, 40), 0, BarEdge.Top)).Top);
        Assert.Equal(1080, DesktopPolicy.WorkWithBar(m, new(1, new(0, 1080, 1920, 1120), 0, BarEdge.Bottom)).Bottom);
    }
    [Fact]
    public void FullscreenExcludesOrdinaryMaximizedWindows()
    {
        Assert.False(DesktopPolicy.ShouldHide(Main.Work, Main, true, false, false, false));
        Assert.False(DesktopPolicy.ShouldHide(Screen, Main, true, true, false, false));
        Assert.False(DesktopPolicy.ShouldHide(Screen, Main with { Work = Screen }, true, false, false, false));
        Assert.True(DesktopPolicy.ShouldHide(Screen, Main, false, false, false, false));
        Assert.True(DesktopPolicy.ShouldHide(Screen, Main, true, false, false, false));
        Assert.True(DesktopPolicy.ShouldHide(default, Main, false, false, true, false));
        Assert.True(DesktopPolicy.ShouldHide(default, Main, false, false, false, true));
    }
}
