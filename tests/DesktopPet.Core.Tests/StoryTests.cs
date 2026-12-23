using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class StoryTests
{
    readonly PetMotion pet = new(new(), .5f, new(1920, 1040), () => .1f);
    readonly CompanionEventBus bus = new();
    readonly List<CompanionEvent> log = [];
    readonly ActionDirector director;
    static readonly Vector2 Contact = new(900, 520);
    const float Dt = 1f / 60;
    double now;

    public StoryTests()
    {
        World();
        pet.Recall();
        bus.Received += log.Add;
        director = new(bus, _ => 1);
    }

    void World(bool window = true)
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        pet.SetDesktop(DesktopTopologyBuilder.Build(new(screen,
            [new(screen, screen with { Bottom = 1040 }, true, Device: "A")],
            window ? [new(8, new(600, 340, 1120, 810), 8, ProcessId: 42)] : [], false)));
    }

    void Start(StoryKind kind) => Assert.True(director.StartStory(kind, now, pet,
        push: () => pet.StartPlay(Intent.Push, Contact, 0, 1), reunion: Reunion.Overnight));
    void Tick(bool accepted = true, bool moved = true)
    {
        now += Dt;
        if (pet.Play == PlayPhase.Push) pet.TrackPlay(Contact, moved, accepted);
        pet.Step(Dt);
        director.Advance(now, Dt, pet);
    }

    public static IEnumerable<object[]> Steps()
    {
        static StoryStep[] StepsFor(StoryKind kind) => kind switch
        {
            StoryKind.Patrol => [StoryStep.Travel, StoryStep.Look],
            StoryKind.Bedtime => [StoryStep.Travel, StoryStep.Sit, StoryStep.Doze],
            StoryKind.Hide => [StoryStep.Approach, StoryStep.Watch, StoryStep.Exit],
            StoryKind.Tail => [StoryStep.Sit, StoryStep.Curl, StoryStep.Reach, StoryStep.Relax],
            StoryKind.Push => [StoryStep.Approach, StoryStep.Push],
            _ => [StoryStep.Greet, StoryStep.Stretch]
        };
        foreach (var kind in Enum.GetValues<StoryKind>())
            foreach (var step in StepsFor(kind))
                foreach (string stop in new[] { "grab", "cancel", "lost" })
                    yield return [kind, step, stop];
    }

    [Theory, MemberData(nameof(Steps))]
    public void EveryStepReleasesControlExactlyOnce(StoryKind kind, StoryStep step, string stop)
    {
        // For seated and local stories, start on the fixture ledge so the support can disappear.
        if (stop == "lost" && kind is StoryKind.Bedtime or StoryKind.Welcome or StoryKind.Tail)
            pet.RestorePosition(new("A", 1, 780f / 1920, 340f / 1040));
        Start(kind);
        long run = director.Owner;
        for (int i = 0; i < 1500 && director.Story?.Step != step; i++) Tick();
        Assert.Equal(step, director.Story?.Step);
        Tick();
        switch (stop)
        {
            case "grab": pet.Grab(pet.Center, now); break;
            case "cancel": director.Interrupt("Esc"); break;
            case "lost":
                if (kind == StoryKind.Push) director.Finish(run, ActionResult.TargetLost, "fixture closed");
                else World(false);
                break;
        }
        Tick();
        Assert.Null(director.Story);
        Assert.False(director.Finish(run, ActionResult.Completed, ""));
        Assert.Equal(stop == "lost" ? ActionResult.TargetLost : ActionResult.Interrupted, director.OwnerResult?.Result);
        Assert.Single(log.OfType<ActionEnded>());
        Assert.Equal(0, pet.TailCurl);
        Assert.Equal(0, pet.TailReach);
        if (stop == "grab")
        {
            Assert.True(pet.Dragging);
            pet.Release(pet.Center, now + Dt);
        }
        for (int i = 0; i < 900; i++) Tick();
        Assert.True(pet.Grounded);
        Assert.False(pet.Busy || pet.Navigating || pet.Resting);
        Assert.Null(director.Current);
    }

    [Theory]
    [InlineData(StoryKind.Patrol)]
    [InlineData(StoryKind.Bedtime)]
    [InlineData(StoryKind.Hide)]
    [InlineData(StoryKind.Tail)]
    [InlineData(StoryKind.Push)]
    [InlineData(StoryKind.Welcome)]
    public void FinishesOnceAfterPhysicalMilestones(StoryKind kind)
    {
        Start(kind);
        var steps = new HashSet<StoryStep>();
        while (director.Story is { } story && now < 30)
        {
            steps.Add(story.Step);
            if (story.Step == StoryStep.Watch) Assert.Equal(PeekStage.Watch, pet.PeekPhase);
            if (story.Step == StoryStep.Look) Assert.Equal((nint)8, pet.AnchorHandle);
            if (story.Step == StoryStep.Reach) Assert.Equal(Travel.Sit, pet.Mode);
            Tick();
        }
        Assert.True(steps.Count >= 2);
        Assert.Equal(ActionResult.Completed, Assert.Single(log.OfType<ActionEnded>()).Result);
        Assert.Equal(kind == StoryKind.Bedtime, pet.DeepSleep);
        Assert.Equal(0, pet.TailReach);
        Assert.Equal(0, pet.TailCurl);
    }

    [Theory]
    [InlineData(true, true, ActionResult.Completed)]
    [InlineData(true, false, ActionResult.Failed)]
    [InlineData(false, false, ActionResult.Denied)]
    public void AcceptedWriteAndMeasuredMovementAreSeparate(bool accepted, bool moved, ActionResult expected)
    {
        Start(StoryKind.Push);
        while (director.Story != null && now < 10) Tick(accepted, moved);
        Assert.Equal(expected, director.OwnerResult?.Result);
        Assert.Equal(expected == ActionResult.Failed, pet.Play == PlayPhase.Pant);
    }

    [Fact]
    public void DisabledPushNeverDispatchesOrTakesAnotherOwner()
    {
        bool Forbidden() => throw new InvalidOperationException();
        Assert.False(director.StartStory(StoryKind.Push, now, pet, windows: false, push: Forbidden));
        Assert.Null(director.Current);
        Start(StoryKind.Tail);
        long current = director.Owner;
        Assert.False(director.StartStory(StoryKind.Push, now, pet, push: Forbidden));
        Assert.Equal(current, director.Owner);
        Assert.Equal(StoryKind.Tail, director.Story?.Kind);
    }

    [Fact]
    public void NoWindowUsesSideLookAndLocalWalk()
    {
        World(false);
        Start(StoryKind.Hide);
        Assert.Equal(StoryStep.Look, director.Story?.Step);
        Tick();
        Assert.NotEqual(0, director.Story!.Cue(default).Look.X);
        while (director.Story != null && now < 4) Tick();
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
        float x = pet.Center.X;
        Start(StoryKind.Patrol);
        while (director.Story != null && now < 15) Tick();
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
        Assert.NotEqual(x, pet.Center.X);
    }

    [Fact]
    public void WakeDuringDozeKeepsOriginalStretchAndTimeoutCannotResume()
    {
        Start(StoryKind.Bedtime);
        while (pet.Habit != Habit.Nod && now < 15) Tick();
        pet.Wake();
        Tick();
        Assert.Equal(Habit.Stretch, pet.Habit);
        Assert.Equal(ActionResult.Interrupted, director.OwnerResult?.Result);
        for (int i = 0; i < 120; i++) Tick();
        Start(StoryKind.Tail);
        now += 40;
        Tick();
        Assert.Equal(ActionResult.TimedOut, director.OwnerResult?.Result);
        Assert.Null(director.Story);
    }

    [Fact]
    public void ReadingBufferUsesMonotonicTimeAndExtendsOnRenewedInput()
    {
        var focus = new FocusBuffer();
        focus.Sample(0, true, false);
        Assert.True(focus.Reading);
        focus.Sample(.3, false, false);
        Assert.False(focus.Reading);
        for (int i = 1; i <= 5; i++) focus.Sample(i, true, false);
        for (int i = 6; i <= 40; i++) focus.Sample(i, false, false);
        Assert.True(focus.Reading);
        focus.Sample(41, false, true);
        for (int i = 42; i <= 85; i++) focus.Sample(i, false, false);
        Assert.True(focus.Reading);
        focus.Sample(87, false, false);
        Assert.False(focus.Reading);
        for (int i = 88; i <= 94; i++) focus.Sample(i, false, true);
        Assert.True(focus.Reading);
        focus.Sample(500, false, false);
        Assert.False(focus.Reading);
    }

    [Fact]
    public void OldPreferencesDefaultToNormalAndKeepUnknownSettingsOnQuietSave()
    {
        string file = System.IO.Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(file, """{"autonomous":false,"futureOption":7}""");
            var before = PetState.Load(file);
            Assert.False(before.Quiet);
            (before with { Quiet = true }).Save(file);
            var after = PetState.Load(file);
            Assert.True(after.Quiet);
            Assert.False(after.Autonomous);
            Assert.Equal(7, after.Other!["futureOption"].GetInt32());
        }
        finally { System.IO.File.Delete(file); }
    }

    [Fact]
    public void PhysicalDpiStackedScreensGapsUnplugAndDeferredRecovery()
    {
        var guard = new DesktopRecovery();
        var a = new DesktopRect(0, 0, 1920, 1080);
        var b = new DesktopRect(-800, -1440, 1760, 0);
        MonitorArea[] screens = [new(a, a, true), new(b, b, false, 1.25f)];
        var point = new Vector2(-480, -900);
        RecoveryDecision Check(double t, bool held = false, bool flying = false) =>
            guard.Check(t, point, 1.5f, screens, held, false, flying);
        Assert.Equal(RecoveryDecision.Keep, Check(0));
        screens = screens[..1];
        Assert.Equal(RecoveryDecision.Recheck, Check(1));
        Assert.Equal(RecoveryDecision.Keep, Check(3, true));
        Assert.Equal(RecoveryDecision.Keep, Check(12, true));
        Assert.Equal(RecoveryDecision.Recheck, Check(13));
        Assert.Equal(RecoveryDecision.Recall, Check(14.3));
        Assert.Equal(RecoveryDecision.Recheck, Check(15, flying: true));
        Assert.Equal(RecoveryDecision.Recheck, Check(18, flying: true));
        point = new(300, 600);
        Assert.Equal(RecoveryDecision.Keep, Check(19));
        Assert.Equal(RecoveryDecision.Recheck, guard.Check(25, point, 1.5f, screens, false, true, false));
        Assert.Equal(RecoveryDecision.Recall, guard.Check(31, point, 1.5f, screens, false, true, false));
        point = new(300, float.NaN);
        Assert.Equal(RecoveryDecision.Emergency, Check(35, true));
        Assert.False(DesktopRecovery.Writable(new(float.PositiveInfinity, 0)));
        Assert.False(DesktopRecovery.Writable(new(0, float.MinValue)));
    }
}
