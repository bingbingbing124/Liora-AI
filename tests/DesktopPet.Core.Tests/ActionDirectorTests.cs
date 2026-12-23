using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.Core.Events;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class ActionDirectorTests
{
    readonly PetMotion pet = new(new(), .5f, new(1920, 1040), () => .95f);
    readonly CompanionEventBus bus = new();
    readonly List<CompanionEvent> log = [];
    readonly ActionDirector actions;
    readonly CompanionActions queue;
    readonly InteractionObserver observer = new();
    readonly Perception seen = Perception.Describe(DateTime.UnixEpoch, "", 7, [new(7, 22, "fixture", "fixture")]);
    const float Dt = 1f / 60;
    double now;
    int calls;

    public ActionDirectorTests()
    {
        World(22);
        pet.Recall();
        bus.Received += log.Add;
        actions = new(bus, item => item == ActionCatalog.Breathe ? 4 : 1);
        queue = new(actions);
    }

    void World(uint pid)
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        pet.SetDesktop(DesktopTopologyBuilder.Build(new(screen, [new(screen, screen with { Bottom = 1040 }, true)],
            pid == 0 ? [] : [new(7, new(500, 420, 1050, 800), 8, ProcessId: pid)], false)));
    }
    void Step(int n = 1, SafetySample input = default)
    {
        for (int i = 0; i < n; i++)
        {
            queue.Tick(now, pet, input, true, true, new(1000, 640), 800, intent =>
            {
                calls++;
                if (intent == Intent.Rest) { pet.Choose(Travel.Sit); return true; }
                return pet.StartHabit(intent);
            }, () => calls++);
            pet.Step(Dt);
            observer.AfterMotion(pet, bus);
            actions.Advance(now, Dt, pet);
            now += Dt;
        }
    }

    [Theory]
    [InlineData(ActionSource.Tray)]
    [InlineData(ActionSource.Autonomous)]
    [InlineData(ActionSource.Touch)]
    [InlineData(ActionSource.Gallery)]
    [InlineData(ActionSource.Model)]
    public void SameClipAndSingleResultAcrossSources(ActionSource source)
    {
        Assert.True(actions.Start("wave", source, now, pet));
        Step(30);
        Assert.InRange(actions.Sample!.Value.Position, .49f, .51f);
        Step(31);
        Assert.Null(actions.Sample);
        Assert.Equal(ActionResult.Completed, Assert.Single(log.OfType<ActionEnded>()).Result);
        var first = actions.Owner;
        Assert.True(actions.Start("wave", source, now, pet));
        Assert.NotEqual(first, actions.Owner);
        Assert.False(actions.Finish(first, ActionResult.Failed, "late"));
        Assert.Equal(0, actions.Sample!.Value.Position);
        actions.Interrupt("grab");
        actions.Interrupt("again");
        Assert.Equal(2, log.OfType<ActionEnded>().Count());
        Assert.Equal(ActionResult.Interrupted, actions.Last!.Result);
        Assert.Null(actions.Sample);
    }

    [Fact]
    public void GuardedReplayAndGrabDoNotLeak()
    {
        Assert.True(actions.Start("wave", ActionSource.Tray, now, pet));
        Assert.False(actions.Start("bow", ActionSource.Autonomous, now, pet));
        Assert.Equal("wave", actions.Current!.Id);
        var pos = pet.Center;
        pet.Grab(pos, now);
        Step();
        Assert.Equal(ActionResult.Interrupted, actions.Last!.Result);
        Assert.False(actions.Start("wave", ActionSource.Model, now, pet));
        pet.Release(pos, now);
        Step(180);
        Assert.Null(actions.Sample);
        Assert.True(pet.Grounded);
    }

    [Fact]
    public void BoundedLoopsTimeoutAndMissingClip()
    {
        var missing = new ActionDirector(bus, _ => 0);
        Assert.False(missing.Start("wave", ActionSource.Tray, now, pet));
        Assert.Equal(ActionResult.Failed, missing.Last!.Result);
        Assert.True(actions.Start("breathe", ActionSource.Tray, now, pet));
        Step(245);
        Assert.InRange(actions.Sample!.Value.Position, .07f, .10f);
        actions.Advance(15, Dt, pet);
        Assert.Equal(ActionResult.TimedOut, actions.Last!.Result);
        Assert.Null(actions.Sample);
        Assert.True(actions.Start("breathe", ActionSource.Tray, now, pet));
        Step(719);
        Assert.NotNull(actions.Current);
        Step(2);
        Assert.Equal(ActionResult.Completed, actions.Last!.Result);
    }

    [Fact]
    public void ModelSequenceWaitsForRealClipEnd()
    {
        queue.Enqueue([new("wave"), new("wave"), new("sit")], seen, now);
        Step(58);
        Assert.Single(log.OfType<ActionStarted>());
        Step(10);
        Assert.Equal(2, actions.Current!.Step);
        Assert.Equal(0, calls);
        Step(90);
        Assert.Equal(Travel.Sit, pet.Mode);
        Assert.Equal(1, calls);
        Assert.Equal(3, log.OfType<ActionEnded>().Count(e => e.Result == ActionResult.Completed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(23)]
    public void ChangedWindowInFlightCancelsDependentSteps(int pid)
    {
        queue.Enqueue([new("fly_to_active_window"), new("sit")], seen, now);
        Step(40);
        Assert.False(pet.Grounded);
        World((uint)pid);
        Step(360);
        Assert.True(pet.Grounded);
        Assert.False(pet.Navigating || queue.Locked(now));
        Assert.Equal(0, calls);
        Assert.Equal(ActionResult.TargetLost, actions.Last!.Result);
    }

    [Fact]
    public void SettledWindowLostDuringPoseClearsOwnership()
    {
        Assert.True(pet.FlyTo(7, 22));
        Step(420);
        Assert.Equal(7, pet.AnchorHandle);
        Assert.True(actions.Start("bow", ActionSource.Touch, now, pet));
        World(99);
        Step();
        Assert.False(pet.Grounded);
        Assert.Equal(ActionResult.TargetLost, actions.Last!.Result);
        Assert.Null(actions.Sample);
    }

    [Theory]
    [InlineData("push_window")]
    [InlineData("tug_cursor")]
    [InlineData("unknown")]
    public void ModelCannotDispatchUntrustedWritesOrContinueSequence(string name)
    {
        Assert.DoesNotContain(name, CompanionCommand.Names);
        queue.Enqueue([new(name), new("sit")], seen, now);
        Step(80);
        Assert.Equal(0, calls);
        Assert.Equal(ActionResult.Denied, actions.Last!.Result);
        Assert.False(queue.Locked(now));
        Assert.False(actions.Start(name, ActionSource.Model, now, pet, () => throw new Exception()));
    }

    [Fact]
    public void ModelPointerReachCannotTurnIntoPull()
    {
        pet.Step(Dt); // Resolve the taskbar walking interval before targeting.
        var point = pet.Center - new Vector2(pet.GrabDistance(-1), 60);
        Assert.True(pet.ChasePointer(point, pet.Center.Y - 80, visualOnly: true));
        bool reached = false;
        for (int i = 0; i < 150; i++)
        {
            pet.TrackPointer(point, pet.Center.Y - 80);
            pet.Step(Dt);
            reached |= pet.GrabbingPointer && pet.ReachBlend >= .75f;
            Assert.False(pet.TryCatchPointer(point, point, point, 0));
        }
        Assert.True(reached);
    }

    [Fact]
    public void EscapeAndExpiredQueueDoNotStartAnythingLater()
    {
        queue.Enqueue([new("wave"), new("sit")], seen, now);
        Step(5);
        Step(1, new(false, true, false, false, 0, 0));
        Step(90);
        Assert.Equal(ActionResult.Interrupted, actions.Last!.Result);
        queue.Enqueue([new("sit")], seen, now);
        now += 31;
        Step();
        Assert.Equal(ActionResult.TimedOut, actions.Last!.Result);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ReplacementCancelsOnlyOldRunAndDiscardsItsNextStep()
    {
        queue.Enqueue([new("breathe"), new("sit")], seen, now);
        Step(10);
        long first = actions.Owner;
        queue.Enqueue([new("bow")], seen, now);
        Step();
        Assert.Equal("bow", actions.Current!.Id);
        Assert.Equal(ActionResult.Interrupted, Assert.Single(log.OfType<ActionEnded>()).Result);
        Assert.False(actions.Finish(first, ActionResult.Completed, "late"));
        Step(80);
        Assert.Equal(0, calls);
        Assert.Null(actions.Sample);
    }

    [Fact]
    public void MissingFlightTargetStopsTheRestOfTheSequence()
    {
        queue.Enqueue([new("fly_to_window", "missing"), new("sit")], seen, now);
        Step(120);
        Assert.Equal(ActionResult.TargetLost, actions.Last!.Result);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void OfflineShakeLandingFiresOnceWithoutSession()
    {
        var start = pet.Center + new Vector2(23, 110);
        pet.Grab(start, now, new(GrabPart.LeftFoot, default, new(23, 110), 130));
        for (int i = 0; i < 100; i++)
        {
            pet.Drag(start - new Vector2(0, 260), now);
            Step();
        }
        Assert.True(pet.Inversion > .5f);
        observer.Touch(Gesture.Shake);
        pet.Release(start - new Vector2(0, 260), now);
        Step(240);
        Assert.Equal(InteractionOutcome.InvertedLanding, Assert.Single(log.OfType<InteractionFinished>()).Outcome);
    }

    [Fact]
    public void StaleCancellationCannotReleaseNewOwnersPose()
    {
        queue.Enqueue([new("sleep")], seen, now);
        Step(520);
        Assert.True(pet.DeepSleep);
        pet.EndHabit();
        Assert.True(actions.Start("sleep", ActionSource.Tray, now, pet, () => pet.StartHabit(Intent.Nap)));
        queue.Cancel(pet);
        Assert.Equal(Habit.Nod, pet.Habit);
        Assert.Equal(ActionSource.Tray, actions.Current!.Source);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PushUsesMeasuredResultNotAnimationEnd(bool moved)
    {
        Assert.True(actions.Start("push_window", ActionSource.Autonomous, now, pet,
            () => pet.StartPlay(Intent.Push, new(800, 500), 0, 1)));
        for (int i = 0; i < 480; i++)
        {
            if (pet.Play == PlayPhase.Push) pet.TrackPlay(new(800, 500), moved);
            Step();
        }
        Assert.Equal(moved ? ActionResult.Completed : ActionResult.Failed, actions.Last!.Result);
        Assert.Equal(moved ? 0 : 1, log.OfType<InteractionFinished>().Count(e => e.Outcome == InteractionOutcome.PushFailed));
    }

    [Fact]
    public void OfflineTugPublishesExactlyOnceAndResetDropsStaleEdges()
    {
        Assert.True(pet.StartPlay(Intent.Tug, new(800, 500), 0));
        Step(480);
        Assert.Equal(InteractionOutcome.TugEnded, Assert.Single(log.OfType<InteractionFinished>()).Outcome);
        Assert.True(pet.StartPlay(Intent.Tug, new(800, 500), 0));
        Step(100);
        Assert.Equal(PlayPhase.Pull, pet.Play);
        observer.Reset();
        pet.ReleasePlay(true);
        Step(100);
        Assert.Single(log.OfType<InteractionFinished>());
    }

    static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));

    [Fact]
    public void EmbeddedBowMatchesMappedRotationsAndRejectsInvalidInput()
    {
        var original = File.ReadAllText(Path.Combine(Root, "tests/gesture_fixture/Courtesy.bvh"));
        var output = File.ReadAllText(Path.Combine(Root, "config/gestures/bow.json")).Trim();
        var bow = BowMotion.ConvertBvh(original);
        Assert.Equal(output, JsonSerializer.Serialize(bow));
        Assert.Equal(17, bow.Head.Length);
        Assert.Equal(1.6f, (bow.Head.Length - 1) * bow.Step);
        Assert.Equal(output, JsonSerializer.Serialize(BowMotion.ConvertBvh(original.Replace("0 -3 0 0 0 0", "0 50 0 0 0 0"))));
        Assert.Throws<InvalidDataException>(() => BowMotion.ConvertBvh(original.Replace("Crown", "Unknown")));
        Assert.Throws<InvalidDataException>(() => BowMotion.ConvertBvh(original.Replace("Time: 0.1", "Time: NaN")));
        Assert.Throws<InvalidDataException>(() => BowMotion.ConvertBvh(original + " 42"));
        Assert.Throws<InvalidDataException>(() => (bow with { Neck = [] }).Validate());
        Assert.Throws<InvalidDataException>(() => (bow with { Head = bow.Head.Select(_ => new float[] { 0, 0, 0, 1 }).ToArray() }).Validate());
        Assert.Throws<InvalidDataException>(() => (bow with { Step = float.PositiveInfinity }).Validate());
        bow.Head[0][0] = float.NaN;
        Assert.Throws<InvalidDataException>(bow.Validate);
    }
}
