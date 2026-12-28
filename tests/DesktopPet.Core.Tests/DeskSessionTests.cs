using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class DeskSessionTests
{
    readonly List<CompanionEvent> log = [];
    readonly ActionDirector director;
    readonly PetMotion pet = new(new(), .5f, new(1920, 1040), () => .1f);
    readonly Random seed = new(306);
    double now;

    public DeskSessionTests()
    {
        var bus = new CompanionEventBus();
        bus.Received += log.Add;
        director = new(bus, p => p.Daily?.Seconds ?? 1);
        World();
        pet.RestorePosition(new("", 1, .5f, .5f));
    }

    void World(float left = 510, float top = 520, float right = 1410, bool window = true, uint pid = 11)
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        var bar = new DesktopWindow(2, new(0, 1040, 1920, 1080), Bar: BarEdge.Bottom);
        pet.SetDesktop(DesktopTopologyBuilder.Build(new(screen, [new(screen, screen with { Bottom = 1040 }, true)],
            window ? [bar, new(8, new(left, top, right, 845), 8, ProcessId: pid)] : [bar], false)));
    }

    void Tick(bool near = false, bool enabled = true, bool speaking = false, float dt = .05f)
    {
        now += dt;
        pet.Step(dt);
        director.Advance(now, dt, pet, director.Desk?.InRange(enabled, near ? 30 : 700, pet.HalfHeight) == true, speaking);
    }

    void Until(DeskBeat beat, bool enabled = true)
    {
        for (int i = 0; i < 12000 && director.Desk?.Beat != beat; i++) Tick(!enabled, enabled);
        Assert.Equal(beat, director.Desk?.Beat);
    }

    void Start(DeskTheme theme = DeskTheme.Office) => Assert.True(director.StartDesk(theme, now, pet, seed));

    [Fact]
    public void TenMinutesUseOneOwnerAndBoundedDeadlines()
    {
        Start();
        var run = director.Owner;
        HashSet<DeskBeat> seen = [];
        for (int i = 0; i < 36000; i++)
        {
            Tick(dt: 1f / 60);
            Assert.Equal(run, director.Current?.Run);
            Assert.InRange(director.Current!.Deadline - now, 0, 20);
            seen.Add(director.Desk!.Beat);
            if (director.Sample is { } sample) Assert.Equal(run, sample.Run);
        }
        Assert.Equal(9, seen.Count);
        Assert.False(director.Start("wave", ActionSource.Autonomous, now, pet));
        director.Desk!.Close();
        for (int i = 0; i < 300 && director.Current != null; i++) Tick();
        Assert.Null(director.Desk);
        Assert.Null(director.Sample);
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
        Assert.Equal(Travel.Stand, pet.Mode);
        Assert.Single(log.OfType<ActionStarted>());
        Assert.Single(log.OfType<ActionEnded>(), x => x.Run == run);
    }

    [Fact]
    public void PhoneReactsToNewApproachOnlyThenWaitsForDepartureAndCooldown()
    {
        Start();
        Until(DeskBeat.Phone);
        Tick(near: true);
        Assert.True(director.Desk!.Caught);
        var start = now;
        for (int i = 0; i < 12; i++) Tick(near: true);
        Assert.Equal(DeskBeat.Type, director.Desk.Beat);
        Assert.Null(director.Sample);
        for (int i = 0; i < 600; i++)
        {
            Tick(near: i < 350);
            Assert.NotEqual(DeskBeat.Phone, director.Desk.Beat);
        }
        Until(DeskBeat.Phone);
        Assert.True(now >= start + 35);
        Tick(near: true);
        Assert.True(director.Desk.Caught);
        for (int i = 0; i < 3000; i++)
        {
            Tick(near: true);
            if (i > 12) Assert.NotEqual(DeskBeat.Phone, director.Desk.Beat);
        }
        Until(DeskBeat.Phone);
    }

    [Fact]
    public void DisabledInteractionNeverHidesPhone()
    {
        Start();
        Until(DeskBeat.Phone, false);
        for (int i = 0; i < 110; i++)
        {
            Tick(near: true, enabled: false);
            Assert.False(director.Desk!.Caught);
            Assert.Equal(DeskBeat.Phone, director.Desk.Beat);
        }
    }

    [Theory]
    [InlineData(.5f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void ScaleAndTaskbarAllowWideSurfacesOnly(float scale)
    {
        pet.Resize(scale);
        pet.RestorePosition(new("", 1, .5f, 1));
        Tick();
        Assert.Null(pet.DeskSpace());
        Start();
        Tick();
        director.Interrupt("test");
        World(875, 620, 1045);
        pet.RestorePosition(new("", 1, .5f, 620f / 1040));
        Tick();
        Assert.Equal(8, pet.AnchorHandle);
        Assert.False(director.StartDesk(DeskTheme.Office, now, pet, seed));
        Assert.Null(director.Desk);
        Assert.True(director.Start("play_phone", ActionSource.Tray, now, pet));
    }

    [Fact]
    public void HostAndMonitorMarginsCheckedBeforeUnpacking()
    {
        var small = new PetMotion(new AppSettings(ViewportSize: 360), .5f, new(1920, 1040));
        Assert.NotNull(small.DeskSpace());
        pet.RestorePosition(new("", 1, .04f, 1));
        Assert.NotNull(pet.DeskSpace());
    }

    [Fact]
    public void FollowsWindowThenRechecksNarrowedSupport()
    {
        Start();
        Until(DeskBeat.Type);
        var center = pet.Center;
        World(515, 526, 1415);
        Tick();
        Assert.Equal(center.X + 5, pet.Center.X, 2);
        Assert.Equal(center.Y + 6, pet.Center.Y, 2);
        Assert.NotNull(director.Desk);
        World(855, 526, 1075);
        Tick();
        Assert.True(pet.Grounded);
        Assert.Equal(ActionResult.TargetLost, director.Last?.Result);
        Assert.Null(director.Desk);
    }

    [Theory]
    [InlineData(false, 11u)]
    [InlineData(true, 22u)]
    public void RemovedOrReplacedWindowHandsControlBackToGravity(bool window, uint pid)
    {
        Start();
        Until(DeskBeat.Tea);
        World(window: window, pid: pid);
        Tick();
        Assert.False(pet.Grounded);
        Assert.Null(director.Sample);
        Assert.Null(director.Desk);
        Assert.Equal(ActionResult.TargetLost, director.Last?.Result);
    }

    [Theory]
    [InlineData(DeskBeat.Nap)]
    [InlineData(DeskBeat.Phone)]
    [InlineData(DeskBeat.Tea)]
    [InlineData(DeskBeat.Pack)]
    public void GrabWinsOverEveryStageAndStaleFinishCannotClearReplay(DeskBeat beat)
    {
        Start();
        if (beat == DeskBeat.Pack) director.Desk!.Close();
        Until(beat);
        var old = director.Owner;
        pet.Grab(pet.Center, now);
        Tick();
        Assert.True(pet.Dragging);
        Assert.Null(director.Sample);
        Assert.Null(director.Desk);
        Assert.Equal(ActionResult.Interrupted, director.Last?.Result);
        pet.Recall();
        Start();
        Assert.False(director.Finish(old, ActionResult.Completed, "stale"));
        Assert.Equal(DeskBeat.Unpack, director.Desk!.Beat);
    }

    [Fact]
    public void SpeakingPausesSipButNotDeadline()
    {
        Start();
        Until(DeskBeat.Tea);
        var clip = director.Sample;
        Tick(speaking: true);
        Assert.Equal(clip, director.Sample);
        for (int i = 0; i < 200; i++) Tick(speaking: true);
        Assert.Equal(ActionResult.TimedOut, director.Last?.Result);
        Assert.Null(director.Desk);
        Assert.Null(director.Sample);
    }

    [Theory]
    [InlineData(DeskTheme.Paint, DeskBeat.Draw)]
    [InlineData(DeskTheme.Diary, DeskBeat.Write)]
    public void PaperThemesAreFiniteForTrayAndModel(DeskTheme theme, DeskBeat beat)
    {
        Assert.True(director.Start(DeskSession.Id(theme), ActionSource.Model, now, pet));
        Until(beat);
        Until(DeskBeat.Pack);
        for (int i = 0; i < 60; i++) Tick();
        Assert.Equal(ActionResult.Completed, director.Last?.Result);
        Assert.False(director.Start(DeskSession.Id(theme), ActionSource.Autonomous, now, pet, () => true));
        Start(theme);
        Until(beat);
        Until(DeskBeat.Pack);
        for (int i = 0; i < 60; i++) Tick();
        Assert.Equal(ActionResult.Completed, director.Last?.Result);
        Assert.Null(director.Desk);
    }

    [Fact]
    public void MissingTeaBlocksOnlyOffice()
    {
        var missing = new ActionDirector(new CompanionEventBus(), x => x.Prop?.Id == "tea" ? 0 : 1);
        Assert.False(missing.StartDesk(DeskTheme.Office, now, pet, seed));
        Assert.True(missing.StartDesk(DeskTheme.Diary, now, pet, seed));
    }
}
