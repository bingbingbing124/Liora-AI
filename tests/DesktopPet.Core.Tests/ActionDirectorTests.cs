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
    public void CatalogCoversExistingSourcesAndProtocol()
    {
        foreach (var item in ActionCatalog.Entries)
        {
            Assert.Same(item, ActionCatalog.Lookup(item.Id));
            Assert.NotEmpty(item.Label);
            Assert.NotEmpty(item.Description);
            Assert.InRange(item.Timeout, 1, 30);
            Assert.Equal(item.Allows(ActionSource.Model), CompanionCommand.Names.Contains(item.Id));
            if (item.Allows(ActionSource.Model))
            {
                var tag = item.Id + (item.Keyword ? ":窗口标题关键词" : "");
                Assert.Contains("[ACT:" + tag + "] " + item.Description, seen.Prompt(new AiSettings { Titles = true }));
                Assert.True(CompanionCommand.Parse(tag)!.Valid);
            }
            if (item.Mode.HasValue || item.Menu.HasValue) Assert.True(item.Allows(ActionSource.Tray));
        }
        foreach (var intent in Enum.GetValues<Intent>().Except([Intent.None]))
            Assert.Equal(intent, ActionCatalog.Lookup(ActionCatalog.Name(intent))!.Intent);
        foreach (var menu in Enum.GetValues<DesktopAction>()) Assert.Equal(menu, ActionCatalog.TrayItem(menu).Menu);
        foreach (var mode in Enum.GetValues<Travel>()) Assert.Equal(mode, ActionCatalog.TravelItem(mode).Mode);
        Assert.Equal("exit_peek", ActionCatalog.TrayItem(DesktopAction.Peek, true).Id);
        Assert.Equal(new[] { "wave", "breathe", "bow" }, ActionCatalog.Clips.Where(x => x.Daily == null && x.Allows(ActionSource.Model)).Select(x => x.Id));
        Assert.Equal(48, CompanionCommand.Names.Length);
        Assert.False(actions.Start("lower_right", ActionSource.Tray, now, pet, () => throw new Exception()));
    }

    [Fact]
    public void OffersCheckPoseAndPermissionAgainAtDispatch()
    {
        string[] Offer(bool quiet = false, bool titles = false) =>
            ActionOffer.Available(pet, new(true, true, true), actions, quiet, titles, new(1000, 640));
        Assert.Contains("wave", Offer());
        Assert.DoesNotContain("fly_to_window", Offer());
        Assert.Contains("fly_to_window", Offer(titles: true));
        Assert.DoesNotContain("walk", Offer(quiet: true));
        Assert.DoesNotContain("edge_look_down", Offer());
        pet.Choose(Travel.Sit);
        Assert.DoesNotContain("bow", Offer());
        Assert.True(pet.StartHabit(Intent.Nap));
        Assert.Equal(new[] { "wake_up" }, Offer());
        pet.EndHabit();
        queue.Enqueue([new("pounce_cursor"), new("sit")], seen, now);
        Step(20);
        Assert.False(queue.Locked(now));
        Assert.Empty(log.OfType<ActionStarted>());
    }

    [Fact]
    public void NoSequenceCanBypassTheOfferOrUseAFilteredWindow()
    {
        queue.Enqueue([new("wave"), new("sit")], seen with { Offered = ["wave"] }, now);
        Step(120);
        Assert.Equal(ActionResult.Denied, actions.Last?.Result);
        queue.Enqueue([new("fly_to_window", "fixture"), new("sit")], seen with { Private = true }, now);
        Step(120);
        Assert.False(queue.Locked(now));
        Assert.Empty(log.OfType<ActionStarted>());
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

    [Theory]
    [InlineData("loosen", false, true)]
    [InlineData("stretch_up", false, false)]
    [InlineData("offer_hand", false, true)]
    [InlineData("listen_in", false, false)]
    [InlineData("bashful", false, false)]
    [InlineData("blink_tilt", false, false)]
    [InlineData("wing_flick", false, true)]
    [InlineData("seat_swing", true, true)]
    [InlineData("seat_ease", true, false)]
    [InlineData("eat_watermelon", false, false)]
    [InlineData("eat_meal", false, false)]
    [InlineData("chew_gpu", false, false)]
    [InlineData("drink_milk_tea", false, false)]
    [InlineData("play_phone", false, false)]
    [InlineData("read_book", true, false)]
    [InlineData("taste_ice", false, false)]
    [InlineData("sneak_bite", false, false)]
    [InlineData("share_donut", false, false)]
    [InlineData("play_console", true, false)]
    [InlineData("book_peek", false, false)]
    [InlineData("check_mirror", false, false)]
    [InlineData("count_coins", true, false)]
    [InlineData("inspect_gem", false, false)]
    [InlineData("palm_spell", false, false)]
    public void DailyClipsRespectSourcesReplayAndReleaseOnGrab(string id, bool seated, bool look)
    {
        var clip = ActionCatalog.Find(id)!;
        Assert.Equal(look, clip.Daily!.FreeLook);
        Assert.InRange(clip.Daily.Seconds, 1f, clip.Prop == null ? 4f : 7f);
        Assert.Equal(id is not ("wing_flick" or "blink_tilt"), CompanionCommand.Allowed(id));
        pet.Choose(seated ? Travel.Stand : Travel.Sit);
        if (clip.Pose == StartPose.StandOrSit)
        {
            Assert.True(actions.Start(id, ActionSource.Gallery, now, pet));
            actions.Interrupt("切换姿态");
        }
        else Assert.False(actions.Start(id, ActionSource.Gallery, now, pet));
        if (seated && clip.Pose != StartPose.StandOrSit) Assert.False(clip.Fits(pet, prepareStand: true));
        pet.Choose(seated ? Travel.Sit : Travel.Stand);
        foreach (var source in new[] { ActionSource.Model, ActionSource.Autonomous })
        {
            Assert.Equal(clip.Allows(source), actions.Start(id, source, now, pet));
            actions.Interrupt("切换来源");
        }
        var player = new ActionDirector(bus, c => c.Daily!.Seconds);
        void Advance(int count)
        {
            for (int i = 0; i < count; i++)
            {
                now += Dt;
                pet.Step(Dt);
                player.Advance(now, Dt, pet);
            }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            Assert.True(player.Start(id, ActionSource.Tray, now, pet));
            Advance(20);
            Assert.Equal(1f, player.Sample!.Value.Weight);
            Advance((int)(clip.Daily.Seconds / Dt));
            Assert.Null(player.Sample);
            Assert.Equal(ActionResult.Completed, player.Last!.Result);
            Assert.Equal(seated ? Travel.Sit : Travel.Stand, pet.Mode);
        }
        Assert.True(player.Start(id, ActionSource.Gallery, now, pet));
        Advance(32);
        pet.Grab(pet.Center, now);
        Advance(1);
        Assert.Null(player.Sample);
        Assert.Equal(ActionResult.Interrupted, player.Last!.Result);
        Assert.True(pet.Dragging);
    }

    [Fact]
    public void PropContactRejectsSpeechMissesAndStaleRuns()
    {
        var contact = new PropContact();
        contact.Reset(11);
        Assert.False(contact.Touch(11, 1, 3.01f, false));
        Assert.False(contact.Touch(11, 1, float.NaN, false));
        Assert.False(contact.Touch(11, 1, 0, true));
        Assert.Equal(0, contact.Mask);
        Assert.True(contact.Touch(11, 1, 3, false));
        Assert.False(contact.Touch(11, 1, 0, false));
        Assert.True(contact.Touch(11, 2, 0, false));
        Assert.Equal(3, contact.Mask);
        contact.Reset(12);
        Assert.False(contact.Touch(11, 1, 0, false));
        Assert.Equal(0, contact.Mask);
        Assert.True(contact.Touch(12, 2, 0, false));
        Assert.Equal(2, contact.Mask);
    }

    [Fact]
    public void PropsHaveAssetsAndReachEveryContactAtLowFrameRates()
    {
        var clips = ActionCatalog.Clips.Where(c => c.Prop != null).ToArray();
        Assert.InRange(clips.Length, 15, 25);
        Assert.All(clips, clip => Assert.Contains(clip.Id, CompanionCommand.Names));
        foreach (var clip in clips)
        {
            var prop = clip.Prop!;
            Assert.False(string.IsNullOrEmpty(prop.Group));
            Assert.True(prop.Left.HasValue || prop.Right.HasValue);
            foreach (var name in prop.Models ?? [])
                Assert.True(File.Exists(Path.Combine(Root, "assets", "props", name + ".glb")));
            foreach (int rate in new[] { 10, 24, 60 })
            {
                var contact = new PropContact();
                contact.Reset(1);
                int count = 0;
                for (int frame = 0; frame < rate * clip.Daily!.Seconds; frame++)
                    for (int bite = 1; bite <= prop.Portions; bite++)
                        if (prop.Lift(frame / (rate * clip.Daily.Seconds), bite) >= .999f &&
                            contact.Touch(1, bite, 0, false)) count++;
                Assert.Equal(prop.Portions, count);
            }
        }
    }

    [Fact]
    public void MissingBowlOnlyBlocksMealsAndDoesNotInterruptAnExistingRun()
    {
        var player = new ActionDirector(bus, c => c.Prop?.Models?.Contains("bowl") == true ? 0 : c.Daily!.Seconds);
        Assert.False(player.Start("eat_meal", ActionSource.Tray, now, pet));
        Assert.Equal(ActionResult.Failed, player.Last!.Result);
        Assert.True(player.Start("drink_milk_tea", ActionSource.Tray, now, pet));
        long run = player.Owner;
        Assert.False(player.Start("eat_meal", ActionSource.Tray, now, pet));
        Assert.Equal(run, player.Sample!.Value.Run);
        player.Interrupt("隐藏");
        player.Interrupt("停止");
        Assert.Single(log.OfType<ActionEnded>(), e => e.Run == run);
        Assert.True(player.Start("drink_milk_tea", ActionSource.Tray, now, pet));
        Assert.False(player.Finish(run, ActionResult.Completed, "迟到"));
        Assert.NotNull(player.Sample);
    }

    [Fact]
    public void StandingUpReleasesSeatedDetail()
    {
        pet.Choose(Travel.Sit);
        Assert.True(actions.Start("seat_swing", ActionSource.Tray, now, pet));
        Step(18);
        pet.Choose(Travel.Stand);
        Step();
        Assert.Null(actions.Sample);
        Assert.Equal(ActionResult.Interrupted, actions.Last!.Result);
    }

    [Fact]
    public void DailyAssetsHaveOnlyReviewedTracksAndRejectBadRotations()
    {
        var exports = File.ReadAllText(Path.Combine(Root, "export_presets.cfg"));
        var imported = ActionCatalog.Clips.Where(c => c.Daily?.Tracks != null).ToArray();
        Assert.Equal(3, imported.Length);
        foreach (var clip in imported)
        {
            string path = $"config/gestures/{clip.Id}.json";
            Assert.Contains(path, exports);
            var data = JsonSerializer.Deserialize<Dictionary<string, float[][]>>(File.ReadAllText(Path.Combine(Root, path)))!;
            var motion = clip.Daily!;
            motion.Validate(data);
            data.Add("hips", data.Values.First());
            Assert.Throws<InvalidDataException>(() => motion.Validate(data));
            data.Remove("hips");
            data.Values.First()[0][0] = float.NaN;
            Assert.Throws<InvalidDataException>(() => motion.Validate(data));
        }
    }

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
