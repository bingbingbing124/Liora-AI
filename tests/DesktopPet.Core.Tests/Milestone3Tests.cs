using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class Milestone3Tests
{
    static readonly DesktopRect Screen = new(0, 0, 1920, 1080);
    static readonly DesktopWindow Bar = new(2, new(0, 1040, 1920, 1080), 0, BarEdge.Bottom);
    static readonly DesktopWindow High = new(7, new(700, 330, 1200, 620), 8);
    static DesktopTopology World(params DesktopWindow[] windows) => DesktopTopologyBuilder.Build(
        new(Screen, [new(Screen, Screen with { Bottom = 1040 }, true)], [Bar, .. windows], false));
    static PetMotion Pet(DesktopTopology world, Func<float>? roll = null)
    {
        var p = new PetMotion(new(), .76f, Screen.Max, roll);
        p.SetDesktop(world); p.Recall();
        return p;
    }
    static void Tick(PetMotion p, int frames = 1)
    {
        for (int i = 0; i < frames; i++) p.Step(1f / 60);
    }
    static void Place(PetMotion p, Vector2 point)
    {
        p.Grab(p.Center, 0); p.Drag(point, .4); p.Release(point, .6); Tick(p, 100);
    }
    [Fact]
    public void BoundWingTreeMatchesImportedGLBIncludingBothRayParents()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var profile = JsonSerializer.Deserialize<RigProfile>(File.ReadAllText(Path.Combine(root, "config/rig_profile.json")), RigInspector.Json)!;
        using var file = File.OpenRead(Path.Combine(root, profile.Asset));
        var rig = RigInspector.Read(file, profile.Asset);
        var defaults = RigInspector.Suggest(rig);
        foreach (string side in new[] { "L", "R" })
        {
            var wing = profile.Chains["wing" + side];
            var rays = profile.Chains["wingRays" + side];
            Assert.Equal(defaults.Chains["wing" + side], wing);
            Assert.Equal(defaults.Chains["wingRays" + side], rays);
            Assert.Equal(2, wing.Length); Assert.Equal(4, rays.Length);
            for (int j = 0; j < 4; j++)
                Assert.EndsWith("/" + wing[j > 0 ? 1 : 0] + "/" + rays[j], rig.Bones.Single(b => b.Name == rays[j]).Path);
        }
    }
    [Fact]
    public void LongChaseUsesSprintWhileJogStillHasItsOriginalStride()
    {
        var b = Pet(World());
        Tick(b);
        Assert.True(b.Chase(b.Center.X - 510));
        float x = b.Center.X;
        Tick(b, 60);
        var state = new ThreeLayerHfsm(); state.Tick(.01f, b, false);
        Assert.Equal(BaseState.FastRun, state.Base);
        Assert.InRange(x - b.Center.X, 198.2f, 198.6f);
        Assert.InRange(SprintStride.Speed / RunStride.Speed, 1.5f, 1.7f);
        Assert.True(SprintStride.Recovery(.73f).Thigh >= 40);
        Assert.True(SprintStride.Recovery(.49f).Flexion >= 85);
        Tick(b, 160);
        Assert.Equal(x - 510, b.Center.X, 2);
        Assert.True(b.Chase(b.Center.X - 160));
        Tick(b, 30);
        state.Tick(.01f, b, false);
        Assert.Equal(BaseState.LightJog, state.Base);
        Assert.Equal(124, RunStride.Speed);
        Assert.Equal(95.85f, RunStride.Length * 270, 3);
    }
    [Fact]
    public void JumpReachesEndAndAnalyticSweepRejectsOnePixelDescendingObstacle()
    {
        Assert.True(PlatformNavGraph.TryArc(new(200, 700), new(500, 660), 1850, 100, 0, 650, out var arc));
        Assert.InRange(Vector2.Distance(new(500, 660), arc.At(arc.Duration)), 0, .001f);
        Assert.Equal(560, arc.ApexY, 3);
        float x = arc.At(arc.DescendThrough(610)).X;
        var obstruction = new DesktopWindow(1, new(x - .5f, 745, x + .5f, 980));
        Assert.False(new PlatformNavGraph(World(obstruction), 270, 1850).Clear(arc, arc.Duration));
        Assert.True(new PlatformNavGraph(World(), 270, 1850).Clear(arc, arc.Duration));
        Assert.False(PlatformNavGraph.TryArc(new(0, 200), new(30, 100), 1850, 10, 100, 500, out _));
    }
    [Theory]
    [InlineData(900, 1240, 1500, RouteKind.Jump)]
    [InlineData(650, 1240, 1450, RouteKind.Catch)]
    [InlineData(330, 700, 1000, RouteKind.Flight)]
    [InlineData(890, 400, 540, RouteKind.Flight)]
    public void PlannerLaunchesCatchesOrFliesAndLandsOnSelectedWindow(int y, int left, int x, RouteKind kind)
    {
        var b = Pet(World(new DesktopWindow(7, new(left, y, left + 400, y + 180), 8)));
        Assert.True(b.GoTo(new(x, y + 50)));
        Assert.Equal(kind, b.RouteType);
        bool crouched = false, grabbed = false, reached = false, pulse = false, sink = false;
        for (int i = 0; i < 600; i++)
        {
            Tick(b);
            crouched |= b.Crouch > .6f;
            grabbed |= b.Climbing;
            reached |= b.CatchBlend > .85f;
            pulse |= b.LiftAcceleration > 1000;
            sink |= b.Flapping && b.Velocity.Y > 0;
            if (b.Navigating || b.Climbing) Assert.False(b.CanResize);
        }
        Assert.True(crouched);
        Assert.Equal(kind == RouteKind.Catch, grabbed);
        Assert.Equal(grabbed, reached);
        Assert.Equal(kind == RouteKind.Flight, pulse && sink);
        Assert.True(b.Grounded && b.CanResize);
        Assert.Equal(7, b.AnchorHandle); Assert.Equal(y, b.Lip, 2);
        Assert.True(b.GoTo(b.Center, true));
        Tick(b, 600);
        Assert.Equal(1040, b.Lip, 2);
    }
    [Fact]
    public void ShortRaysFindLowerStepOrRetractHeelAtExposedCorner()
    {
        var step = new DesktopWindow(12, new(660, 338, 700, 810));
        var b = Pet(World(High, step)); Place(b, new(710, 151));
        Assert.Equal(new Vector2(690, 338), b.FootContact(new(690, 331), 12));
        b.SetDesktop(World(High)); Tick(b);
        var heel = b.FootContact(new(690, 331), 12);
        Assert.True(heel.HasValue);
        Assert.InRange(heel.Value.X, 708, 714); Assert.Equal(330, heel.Value.Y);
        Assert.Null(b.FootContact(new(660, 385), 15));
    }
    [Fact]
    public void FlightWithoutTargetReturnsToGravity()
    {
        var b = Pet(World(High));
        Assert.True(b.GoTo(new(970, 450))); Tick(b, 52);
        Assert.True(b.Flapping); b.SetDesktop(World()); Tick(b);
        Assert.True(b.Surprised); Assert.False(b.Navigating);
        Tick(b, 600); Assert.True(b.Grounded); Assert.Equal(1040, b.Lip);
    }
    [Theory]
    [InlineData(.2999f, true)]
    [InlineData(.30f, false)]
    [InlineData(.95f, false)]
    public void LongUnsupportedFallRollsOnlyOnceAndPreservesImpactWhenNotGliding(float sample, bool glide)
    {
        int count = 0;
        var b = Pet(World(High), () => { count++; return sample; });
        Place(b, new(910, 142));
        Assert.Equal(7, b.AnchorHandle);
        b.SetDesktop(World());
        bool deployed = false;
        float impact = 0, compression = 0;
        for (int j = 0; j < 480; j++)
        {
            Tick(b);
            if (b.Gliding) Assert.True(b.Center.Y > 260);
            deployed |= b.Gliding;
            impact = MathF.Max(impact, b.ImpactSpeed);
            compression = MathF.Max(compression, b.LandingCompression);
        }
        Assert.Equal(1, count); Assert.Equal(glide, deployed);
        Assert.True(glide ? impact < 205 : impact > 1400 && compression > .15f);
        Assert.True(b.Grounded && !b.Gliding);
    }
    [Fact]
    public void DownwardFlingAndShortDropNeverGlide()
    {
        var b = Pet(World(new DesktopWindow(8, new(450, 870, 1200, 980))), () => throw new InvalidOperationException());
        Place(b, new(760, 700)); b.SetDesktop(World()); Tick(b, 100);
        b.Grab(b.Center, 1); b.Drag(new(760, 200), 1.2); b.Release(new(760, 365), 1.29);
        Assert.True(b.Tumbling);
        for (int i = 0; i < 180; i++) { Tick(b); Assert.False(b.Gliding); }
    }
    [Fact]
    public void ScaleDebouncesPreservesFootAndMergesState()
    {
        var s = new DisplayScale();
        s.Wheel(1, 0); s.Wheel(1, .12);
        Assert.False(s.Commit(.21, true)); Assert.False(s.Commit(2, false)); Assert.True(s.Commit(2, true));
        Assert.Equal(1.1025f, s.Applied, 4);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"extra":{"curiosity":0.4}}""");
            s.Save(path);
            var other = new DisplayScale(); other.Load(path);
            Assert.Equal(s.Applied, other.Applied);
            Assert.Contains("curiosity", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
        var b = Pet(World(new DesktopWindow(8, new(400, 780, 1160, 980))));
        Place(b, new(740, 540));
        foreach (float scale in new[] { .5f, .75f, 1f, 1.25f, 1.5f, 1.75f, 2f })
        {
            b.Resize(scale); Tick(b);
            Assert.Equal(780, b.Lip, 2);
            var map = new CoordinateMapper(420, 270, 1.85688f, 1.5f, scale);
            Assert.Equal((int)MathF.Round(420 * scale * 1.5f), map.PhysicalSize);
            Assert.Equal(b.HalfHeight * 2, map.PixelsPerMeter * map.ModelHeight, 3);
            Assert.Equal(map.PhysicalSize / 1.5f, map.CameraSize);
        }
    }
    [Theory]
    [InlineData(GrabPart.LeftHand)]
    [InlineData(GrabPart.RightHand)]
    [InlineData(GrabPart.LeftFoot)]
    [InlineData(GrabPart.RightFoot)]
    [InlineData(GrabPart.Tail)]
    public void LocalDragHoldsSupportUntilRangeExceeded(GrabPart part)
    {
        var b = Pet(World(High)); Place(b, new(890, 145));
        var origin = b.Center;
        var hit = new GripHit(part, new(0, -40), new(32, 30), 110, 3);
        var click = b.Center + hit.End;
        b.Grab(click, 1, hit); b.Drag(click - Vector2.UnitY * 18, 1.05); Tick(b);
        Assert.Equal(origin, b.Center); Assert.Equal(7, b.AnchorHandle);
        b.Release(click, 1.2); Assert.True(b.Grounded);
        b.Grab(click, 2, hit);
        for (int j = 0; j < 60; j++) b.Drag(click - new Vector2(0, 210), 2.1 + j / 60d);
        Assert.False(b.Grounded); Assert.Equal(0, b.AnchorHandle);
        if (hit.Leg) Assert.True(MathF.Abs(b.Angle) > 2.65f);
        b.CancelGrab(); Tick(b, 180); Assert.True(b.Grounded);
    }
    [Fact]
    public void LimbSolverKeepsLengthsAndPoleEvenAtExtensionOrZeroDistance()
    {
        foreach (var target in new[] { Vector3.Zero, new(0, -1, 0), new(3, 2, 4), new(.2f, -.4f, 0) })
        {
            var s = TwoBone.Solve(Vector3.Zero, target, Vector3.UnitZ, .25f, .23f);
            Assert.Equal(.25f, s.Joint.Length(), 4);
            Assert.Equal(.23f, (s.End - s.Joint).Length(), 4);
            if (target.Z == 0) Assert.True(s.Joint.Z >= 0);
        }
        Vector3[] chain = [new(0,0,1),new(0,0,2),new(0,0,3)];
        TwoBone.PullTail(default, chain, [1,1,1], 1, new(1,1,0));
        Assert.Equal(1, chain[0].Length(), 4);
        Assert.Equal(1, Vector3.Distance(chain[1], chain[2]), 4);
        Assert.InRange(Vector3.Distance(chain[1],new(1,1,0)),0,.06f);
    }
    [Fact]
    public void RegionRejectsOccludedTorsoAndHigherWindowEvenOverHands()
    {
        var map = new CoordinateMapper(420,270,1.857f,1,1);
        var planes = PhantomWindow.Overlap([new(3,new(-190,110,-140,140)),new(2,new(-500,20,-460,400)),
            new(1,new(-200,100,100,300),8),new(8,Screen)], 1, map, new(-250, 0));
        Assert.Equal(2, planes.Length); Assert.Equal(-1.6f, planes[1].Z);
        Vector2[] Box(float x, float y, float w, float h) => [new(x,y),new(x+w,y),new(x+w,y+h),new(x,y+h)];
        var visible = VisibleRegion.Clip(Box(0,0,420,420), [Box(65,95,25,38), Box(280,95,25,38)], planes);
        Assert.True(visible.Contains(new(175,70)));
        Assert.True(visible.Contains(new(51,101)));
        Assert.False(visible.Contains(new(200,180)));
        Assert.True(visible.Contains(new(70,104)));
        Assert.False(visible.Contains(new(70,124)));
        Assert.True(visible.Contains(new(288,120)));
        Assert.False(visible.Contains(new(250,110)));
    }
    [Fact]
    public void DeferredScaleSettlesAtOddRefreshRateAndResumesPatrol()
    {
        var b = Pet(World());
        b.Choose(Travel.FastRun);
        b.Step(1f / 59);
        Assert.False(b.SettleForScale());
        for (int i = 0; i < 30 && !b.SettleForScale(); i++) b.Step(1f / 59);
        Assert.Equal(0, b.TravelSpeed);
        Assert.True(b.SettleForScale());
        b.Resize(1.625f); Tick(b, 5);
        Assert.Equal(Travel.FastRun, b.Mode); Assert.True(b.TravelSpeed > 180);
        Assert.Equal(1040, b.Lip, 2);
        b.Grab(b.Center, 0);
        Assert.False(b.SettleForScale());
        Assert.Throws<InvalidOperationException>(() => b.Resize(1));
    }
    [Fact]
    public void NearestSegmentHonoursDepthSideFallbackAndPressedIdentity()
    {
        GrabPart Select(Vector2 point) => PickBone.Nearest([
            new(new(GrabPart.Tail, default, default, 200), new(0, 0), new(200,0), 8, -20),
            new(new(GrabPart.LeftHand, default, default, 60), new(8,-12), new(8,12), 9, 20),
            new(new(GrabPart.RightFoot, default, default, 130), new(-22,65), new(-24,110), 15, 2)
        ], point).Part;
        Assert.Equal(GrabPart.LeftHand, Select(new(8, 0)));
        Assert.Equal(GrabPart.RightFoot, Select(new(-21, 97)));
        Assert.Equal(GrabPart.Tail, Select(new(121, 4)));
        Assert.Equal(GrabPart.Body, Select(new(0, -50)));
    }
    [Fact]
    public void BottomBarPeekDoesNotSpillIntoStackedMonitorOrExtendUnrelatedMask()
    {
        var map = new CoordinateMapper(420, 270, 1.857f, 1, 1);
        var bar = PhantomWindow.Overlap([Bar], Bar.Handle, map, new(700, 900));
        Assert.Equal(140, bar[0].Bounds.Top);
        Assert.Equal(420, bar[0].Bounds.Bottom);
        var app = new DesktopWindow(9, new(700, 1030, 1120, 1200));
        var both = PhantomWindow.Overlap([Bar, app], app.Handle, map, new(700, 900));
        Assert.Equal(180, both[0].Bounds.Bottom);
    }
    [Fact]
    public void PeekOnBarAndAppDucksThenRestoresAndDisconnects()
    {
        var b = Pet(World()); Tick(b);
        Assert.True(b.TogglePeek()); Assert.Equal(Bar.Handle,b.PeekHandle);
        Tick(b, 75); float offset = b.PeekOffset;
        b.Duck(); Tick(b, 22); Assert.True(b.PeekOffset > offset + 45);
        Tick(b, 130); Assert.InRange(b.PeekOffset - offset, 0, .1f);
        Assert.True(b.TogglePeek()); Tick(b, 65);
        b.SetDesktop(World(High)); Place(b, new(910, 145)); Assert.True(b.TogglePeek());
        Assert.Equal(High.Handle,b.PeekHandle);
        b.SetDesktop(World()); Tick(b); Assert.False(b.Peeking); Assert.False(b.Grounded);
    }
}
