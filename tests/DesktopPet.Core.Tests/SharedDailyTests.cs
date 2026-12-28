using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.Core.Events;
using Xunit;
using Xunit.Abstractions;

namespace DesktopPet.Tests;

public class SharedDailyTests
{
    readonly ITestOutputHelper output;
    readonly PetMotion pet = new(new(), .5f, new(1920, 1040));
    readonly List<CompanionEvent> log = [];
    readonly ActionDirector director;
    readonly CompanionActions queue;
    readonly Perception seen = new(DateTime.UnixEpoch, "站立", "", 0, [], false);
    bool ready = true, deskReady = true;
    string? missing;
    double now;

    public SharedDailyTests(ITestOutputHelper output)
    {
        this.output = output;
        var bus = new CompanionEventBus();
        bus.Received += log.Add;
        director = new(bus, clip => clip.Id == missing ? 0 : clip.Daily?.Seconds ?? 1,
            clip => clip.Pose != StartPose.Seated || ready, () => deskReady);
        queue = new(director);
    }

    string[] Offer(bool quiet = false) =>
        ActionOffer.Available(pet, default, director, quiet, false, default);

    void Run(int frames, bool quiet = false, bool speaking = false, bool focused = false)
    {
        const float dt = .05f;
        for (int i = 0; i < frames; i++)
        {
            queue.Tick(now, pet, default, false, false, default, 0, intent =>
            {
                if (intent != Intent.Rest) return false;
                pet.Choose(Travel.Sit);
                return true;
            }, () => { }, quiet, focused: focused, speaking: speaking);
            pet.Step(dt);
            director.Advance(now, dt, pet);
            now += dt;
        }
    }

    [Fact]
    public void FullTableAlwaysIncludesEveryEligibleDailyOption()
    {
        var actions = Offer();
        var daily = ActionCatalog.Entries.Where(a => a.Allows(ActionSource.Model) &&
            (a is Performance { Daily: not null } || a.ShortDesk != null)).ToArray();
        Assert.Equal(25, daily.Length);
        Assert.All(daily, item => Assert.Contains(item.Id, actions));
        Assert.Contains("sit", actions);
        Assert.Contains("lower_right", actions);
        Assert.DoesNotContain("desk_office", actions);
        Assert.DoesNotContain("companion_office", actions);
        Assert.DoesNotContain("fly_to_window", actions);
        Assert.DoesNotContain("pounce_cursor", actions);
        Assert.DoesNotContain("come_near", actions);
        var options = CompanionMood.Options(actions, true, false, director.CanAccompany(pet));
        var view = seen with { Offered = actions, Vibes = options };
        string prompt = view.Prompt(new());
        Assert.Contains("用户无需点名动作", prompt);
        Assert.Contains("坐稳后玩掌机", prompt);
        Assert.Contains("安静陪伴", prompt);
        Assert.Contains("[VIBE:SelfPlay]", prompt);
        Assert.Contains("[VIBE:Work]", prompt);
        Assert.DoesNotContain("[VIBE:StayNear]", prompt);
        Assert.DoesNotContain("[VIBE:", view.Prompt(new() { Automatic = true }));
        output.WriteLine($"full prompt {prompt.Length} chars, {actions.Length} options including {daily.Length} daily actions");
    }

    [Fact]
    public void TypingStillAllowsRequestedDailyActionsButSuppressesIntrusiveTravel()
    {
        var actions = ActionOffer.Available(pet, new(true, true, true), director, false, true, default, reading: true);
        Assert.Contains("work_brief", actions);
        Assert.Contains("play_console", actions);
        Assert.Contains("read_book", actions);
        Assert.DoesNotContain("walk", actions);
        Assert.DoesNotContain("pounce_cursor", actions);
        Assert.DoesNotContain("fly_to_active_window", actions);
        Assert.DoesNotContain("work_brief", Offer(quiet: true));
        queue.Enqueue([new("read_book")], seen with { Offered = actions }, now);
        queue.Tick(now, pet, default, false, false, default, 0, _ => false, () => { }, reading: true);
        Assert.Equal("read_book", director.Current?.Id);
        Run(1, quiet: true);
        Assert.Equal(ActionResult.Interrupted, director.OwnerResult?.Result);
    }

    [Fact]
    public void IntentRequiresBothOriginalAndLiveEligibility()
    {
        var all = CompanionMood.Options([.. Offer(), "come_near"], true, false, true);
        foreach (var mode in new[] { Atmosphere.Work, Atmosphere.SelfPlay, Atmosphere.StayNear })
        {
            var reply = new CompanionReply("好", [], Vibe: mode);
            Assert.True(CompanionMood.Accepts(reply, all, all));
            Assert.False(CompanionMood.Accepts(reply, [], all));
            Assert.False(CompanionMood.Accepts(reply, all, CompanionMood.Options(Offer(), false, false, true)));
            Assert.False(CompanionMood.Accepts(reply, all, CompanionMood.Options(Offer(), true, true, true)));
            Assert.False(CompanionMood.Accepts(reply with { Actions = [new("pounce_cursor")] }, all, all));
        }
        missing = "play_phone";
        Assert.False(director.CanAccompany(pet));
        Assert.Contains("work_brief", Offer());
        Assert.False(director.StartCompanionOffice(0, pet, new(6)));
        Assert.DoesNotContain(Atmosphere.Work, CompanionMood.Options(Offer(), true, false, director.CanAccompany(pet)));
        Assert.True(CompanionMood.Accepts(new("好", [new("lower_right"), new("sit"), new("play_console")],
            Vibe: Atmosphere.SelfPlay), all, all));
    }

    [Fact]
    public void PreviousFocusRequiresExplicitChangeForDisruptiveActions()
    {
        var options = CompanionMood.Options(Offer(), true, false, true);
        var play = new CompanionReply("好", [new("play_phone")]);
        Assert.False(CompanionMood.Accepts(play, options, options, focused: true));
        Assert.True(CompanionMood.Accepts(play with { Vibe = Atmosphere.Cancel }, options, options, focused: true));
        Assert.True(CompanionMood.Accepts(play with { Vibe = Atmosphere.SelfPlay }, options, options, focused: true));
        Assert.True(CompanionMood.Accepts(new("好", [new("read_book")]), options, options, focused: true));
    }

    [Fact]
    public void SelfPlayContinuesLocallyAfterFirstPropAndRespectsCooldowns()
    {
        var activity = new DailyActivity(306);
        pet.Choose(Travel.Sit);
        activity.Started(ActionCatalog.Find("play_console")!, 0);
        var started = new List<string>();
        for (int i = 1; i < 3000; i++)
        {
            double t = i * .1;
            var next = activity.Choose(t, true, pet, director, default, .8f, Atmosphere.SelfPlay);
            if (next == null) continue;
            Assert.True(t >= 24);
            if (next.Prop != null) Assert.True(t >= 90);
            Assert.NotEqual(started.LastOrDefault(), next.Id);
            started.Add(next.Id);
            activity.Started(next, t);
        }
        Assert.True(started.Count >= 4);
        Assert.Contains(started, id => id is "read_book" or "play_console");
    }

    [Fact]
    public void OfficeFinishesOnceWithinFiveMinutesAndNeverOwnsModelQueue()
    {
        Assert.True(director.StartCompanionOffice(0, pet, new(306)));
        var run = director.Owner;
        Run(1000);
        Assert.NotNull(director.Desk);
        Assert.False(queue.Locked(now));
        Assert.Equal(ActionSource.Autonomous, director.Current!.Source);
        Run(5000);
        Assert.Null(director.Desk);
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
        Assert.Equal(run, director.OwnerResult?.Run);
        Assert.Single(log.OfType<ActionStarted>());
        Assert.Equal(Travel.Stand, pet.Mode);
    }

    [Fact]
    public void OnlyFocusMayAccompanySilenceAndItCanBeCancelled()
    {
        var filter = new ReplyFilter();
        filter.Feed("[SILENT][VIBE:Focus]");
        var reply = filter.FinishValidated();
        Assert.True(reply.Silent);
        Assert.Equal(Atmosphere.Focus, reply.Vibe);
        foreach (var body in new[] { "[SILENT][VIBE:Work]", "[SILENT][ACT:sit][VIBE:Focus]",
            "好[VIBE:Work:9999]", "行[VIBE:SelfPlay][VIBE:StayNear]" })
        {
            filter = new();
            filter.Feed(body);
            Assert.Throws<System.IO.InvalidDataException>(() => filter.FinishValidated());
        }
        var mood = new CompanionMood();
        mood.Respond(reply, 0, true, new());
        Assert.Equal(Atmosphere.Focus, mood.Active(10));
        mood.Respond(new("好", [], Vibe: Atmosphere.Cancel), 11, true, new());
        Assert.Equal(Atmosphere.None, mood.Active(12));
    }

    [Fact]
    public void GameIsAnAutonomousChoiceOnlyDuringSelfPlay()
    {
        var activity = new DailyActivity(306);
        pet.Choose(Travel.Sit);
        var onlyGame = new ActionDirector(new CompanionEventBus(), clip => clip.Id == "play_console" ? 6 : 0);
        Performance? result = null;
        for (int i = 0; i < 50; i++)
            Assert.Null(activity.Choose(i * .1, true, pet, onlyGame, default, .8f));
        for (int i = 50; i < 100; i++)
            result ??= activity.Choose(i * .1, true, pet, onlyGame, default, .8f, Atmosphere.SelfPlay);
        Assert.Equal("play_console", result?.Id);
        Assert.False(CompanionMood.BlockedInFocus(ActionCatalog.Find("read_book")!));
        Assert.True(CompanionMood.BlockedInFocus(result!));
    }

    [Fact]
    public void MissingResourcesAndQuietRemoveIneligibleChoices()
    {
        missing = "drink_milk_tea";
        Assert.DoesNotContain(missing, Offer());
        Assert.DoesNotContain("work_brief", Offer());
        Assert.Contains("desk_diary", Offer());
        Assert.False(director.Start("work_brief", ActionSource.Model, now, pet));
        missing = null;
        Assert.Contains("work_brief", Offer());
        Assert.Contains("seat_swing", Offer());
        Assert.DoesNotContain("work_brief", Offer(true));
        Assert.DoesNotContain("stretch_up", Offer(true));
        Assert.Contains("loosen", Offer(true));
        deskReady = false;
        Assert.DoesNotContain("work_brief", Offer());
        pet.Choose(Travel.Sit);
        ready = false;
        Assert.DoesNotContain("seat_swing", Offer());
        ready = true;
        Assert.Contains("seat_swing", Offer());
        Assert.DoesNotContain("stretch_up", Offer());
        Assert.Contains("read_book", Offer());
    }

    [Fact]
    public void FollowUpRequiresSitInOrderAndActualAnimationReadiness()
    {
        var offered = Offer();
        Assert.False(ActionOffer.ValidOrder([new("lower_right"), new("seat_swing")], pet.Mode));
        Assert.False(ActionOffer.ValidOrder([new("sit"), new("lower_right"), new("seat_swing")], pet.Mode));
        Assert.False(ActionOffer.ValidOrder([new("sit"), new("stretch_up")], pet.Mode));
        CompanionCommand[] commands = [new("sit"), new("seat_swing")];
        Assert.True(ActionOffer.ValidOrder(commands, pet.Mode));
        ready = false;
        queue.Enqueue(commands, seen with { Offered = offered }, now);
        Run(36);
        Assert.True(queue.Locked(now));
        Assert.Null(director.Sample);
        Assert.Single(log.OfType<ActionStarted>());
        ready = true;
        Run(1);
        Assert.Equal("seat_swing", director.Sample?.Clip.Id);
        Run(80);
        Assert.Equal(Travel.Sit, pet.Mode);
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
    }

    [Fact]
    public void MouthWaitsForSpeechAndResourceLossCancelsRemainingSteps()
    {
        queue.Enqueue([new("drink_milk_tea"), new("sit")], seen with { Offered = Offer() }, now);
        Run(80, speaking: true);
        Assert.Null(director.Sample);
        Assert.True(queue.Locked(now));
        missing = "drink_milk_tea";
        Run(50);
        Assert.Equal(ActionResult.Failed, director.Last?.Result);
        Assert.Empty(log.OfType<ActionStarted>());
        Assert.False(queue.Locked(now));
    }

    [Fact]
    public void BriefOfficePacksAutomaticallyAndHonorsQuietEvenDuringFocus()
    {
        Assert.False(director.Start("desk_office", ActionSource.Model, now, pet, () => true));
        queue.Enqueue([new("work_brief")], seen, now);
        Run(100, focused: true);
        Assert.Equal(DeskBeat.Type, director.Desk?.Beat);
        Run(210, focused: true);
        Assert.Null(director.Desk);
        Assert.Equal(Travel.Stand, pet.Mode);
        Assert.Equal(ActionResult.Completed, director.OwnerResult?.Result);
        queue.Enqueue([new("work_brief"), new("sit")], seen, now);
        Run(100);
        Run(1, quiet: true, focused: true);
        Assert.Equal(ActionResult.Interrupted, director.OwnerResult?.Result);
        Assert.Null(director.Desk);
        Assert.False(queue.Locked(now));
    }

    [Fact]
    public void TrayClosePacksAndDropsTheRestOfTheModelQueue()
    {
        queue.Enqueue([new("work_brief"), new("sit")], seen, now);
        Run(100);
        queue.CloseDesk();
        Run(2);
        Assert.Equal(DeskBeat.Pack, director.Desk?.Beat);
        Run(55);
        Assert.Null(director.Desk);
        Assert.Single(log.OfType<ActionStarted>());
        Assert.False(queue.Locked(now));
        Assert.Equal(Travel.Stand, pet.Mode);
    }

    [Fact]
    public void ManualTakeoverNeverResumesAnInterruptedPropOrTheNextStep()
    {
        queue.Enqueue([new("drink_milk_tea"), new("sit")], seen, now);
        Run(25);
        Assert.NotNull(director.Sample);
        pet.Grab(pet.Center, now);
        Run(1);
        Assert.Null(director.Sample);
        Assert.Equal(ActionResult.Interrupted, director.OwnerResult?.Result);
        pet.Release(pet.Center, now);
        Run(300);
        Assert.Single(log.OfType<ActionStarted>());
        Assert.False(queue.Locked(now));
        Assert.Equal(Travel.Stand, pet.Mode);
    }

    [Fact]
    public void FourStepBudgetCannotBeExtendedByDeskBeatChanges()
    {
        queue.Enqueue(Enumerable.Repeat(new CompanionCommand("work_brief"), 5).ToArray(), seen, now);
        Run(1);
        Assert.Equal(ActionResult.Denied, director.Last?.Result);
        queue.Enqueue(Enumerable.Repeat(new CompanionCommand("work_brief"), 4).ToArray(), seen, now);
        Run(805);
        Assert.Equal(3, log.OfType<ActionStarted>().Count());
        Assert.Equal(ActionResult.TimedOut, director.Last?.Result);
        Assert.Null(director.Desk);
        Assert.False(queue.Locked(now));
    }

    [Theory]
    [InlineData("desk_office")]
    [InlineData("companion_office")]
    [InlineData("blink_tilt")]
    [InlineData("wing_flick")]
    public void LocalOnlyTagsLeaveSafeSpeechWithoutSideEffects(string name)
    {
        var filter = new ReplyFilter();
        filter.Feed($"先歇会儿吧。[ACT:sit][ACT:{name}][VIBE:Play]");
        var reply = filter.FinishValidated();
        Assert.True(reply.ActionsDiscarded);
        Assert.Equal("先歇会儿吧。", reply.Text);
        Assert.Empty(reply.Actions);
        Assert.Equal(Atmosphere.None, reply.Vibe);
    }

    [Fact]
    public void IdleChoiceUsesEmotionEnergyAndResourcesWithoutAdvancingDuringTakeover()
    {
        var daily = new DailyActivity(306);
        Performance? Pick(Feeling feeling, float energy, bool available = true)
        {
            for (int i = 0; i < 30; i++)
                if (daily.Choose(now += .1, available, pet, director, feeling, energy) is { } choice) return choice;
            return null;
        }
        Assert.Null(Pick(default, 1, false));
        Assert.Equal(IdleStyle.Calm, Pick(default, .1f)?.Idle);
        now += 4;
        missing = "loosen";
        pet.Choose(Travel.Sit);
        Assert.Equal(IdleStyle.Calm, Pick(default, .1f)?.Idle);
        now += 4;
        pet.Choose(Travel.Stand);
        var guarded = Pick(new(-.2f, 0, .75f, 0), .9f);
        Assert.True(guarded?.Idle is IdleStyle.Calm or IdleStyle.Shy);
        Assert.NotEqual(missing, guarded!.Id);
        pet.Grab(pet.Center, now);
        Assert.Null(Pick(default, 1));
    }

    [Fact]
    public void SeededIdleTraceAvoidsConsecutiveRepeatsAndFrequentProps()
    {
        var daily = new DailyActivity(306);
        var starts = new Dictionary<string, double>();
        double last = -100, prop = -100;
        string? previous = null;
        int count = 0, props = 0;
        for (int tick = 0; tick < 12000; tick++)
        {
            now = tick * .1;
            pet.Choose(tick / 1500 % 2 == 0 ? Travel.Stand : Travel.Sit);
            if (daily.Choose(now, true, pet, director, new(.7f,.5f,0,0), .8f) is not { } item) continue;
            Assert.True(item.Fits(pet));
            Assert.NotEqual(previous, item.Id);
            Assert.True(now - last >= 23.99);
            Assert.True(now - starts.GetValueOrDefault(item.Id, -100) >= 99.99);
            if (item.Prop != null)
            {
                Assert.True(now - prop >= 89.99);
                prop = now;
                props++;
            }
            count++;
            starts[item.Id] = last = now;
            previous = item.Id;
            daily.Started(item, now);
        }
        output.WriteLine($"1200s idle starts {count}, props {props}, distinct {starts.Count}");
        Assert.True(count >= 18 && props > 0 && starts.Count >= 6);
    }
}
