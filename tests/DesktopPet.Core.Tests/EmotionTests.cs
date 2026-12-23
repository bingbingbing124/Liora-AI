using System;
using System.IO;
using System.Numerics;
using System.Text.Json;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using Xunit;

namespace DesktopPet.Tests;

public class EmotionTests
{
    static readonly DateTimeOffset Day = new(2026, 12, 23, 13, 0, 0, TimeSpan.FromHours(8));
    static readonly Feeling Upset = new(-.6f, .8f, .78f, -.74f);
    static UtilityBrain Brain() => new(306, PersonalityMode.Playful);
    static EmotionSave Saved(double hours) => new(1, Day.AddHours(-hours), true, Upset, .12f);

    [Theory]
    [InlineData(Gesture.Poke)]
    [InlineData(Gesture.DoubleClick)]
    [InlineData(Gesture.Petting)]
    [InlineData(Gesture.Shake)]
    public void BurstsAreBoundedAndLandingDoesNotDoubleCharge(Gesture gesture)
    {
        var e = new Emotion();
        e.Observe(new Touched(gesture));
        var first = e.Current;
        Assert.Equal(gesture == Gesture.Shake, first.Reserved);
        Assert.NotEqual(default, first);
        for (int i = 0; i < 100; i++) e.Observe(new Touched(gesture));
        e.Observe(new InteractionFinished(InteractionOutcome.InvertedLanding));
        Assert.Equal(first, e.Current);
        for (int i = 0; i < 500; i++)
        {
            e.Advance(6, Day, false, true);
            e.Observe(new Touched(gesture));
            Assert.True(e.Current.Valid);
        }
        e.Advance(3600, Day, false, true);
        Assert.False(e.Current.Reserved);
        Assert.InRange(Math.Abs(e.Current.Mood), 0, .001f);
    }

    [Fact]
    public void OnlyAcceptedPushesAffectMoodOnce()
    {
        var e = new Emotion();
        ActionEnded End(long run, ActionResult result) => new(run, "push_window", ActionSource.Tray, result, "");
        e.Observe(End(1, ActionResult.Denied), true);
        e.Observe(End(2, ActionResult.TargetLost), true);
        e.Observe(End(3, ActionResult.Interrupted), true);
        e.Observe(End(4, ActionResult.Failed), false);
        e.Observe(new InteractionFinished(InteractionOutcome.PushFailed));
        Assert.Equal(default, e.Current);
        e.Observe(End(5, ActionResult.Failed), true);
        Assert.True(e.Current.Mood < 0);
        e.Advance(10, Day, false, true);
        var before = e.Current;
        e.Observe(End(5, ActionResult.Failed), true);
        Assert.Equal(before, e.Current);
        e.Observe(End(6, ActionResult.Completed), true);
        Assert.True(e.Current.Mood > 0);
    }

    [Fact]
    public void ReservedBrainKeepsItsDistanceAndResumesAfterRecovery()
    {
        var brain = Brain();
        var e = new Emotion();
        e.Observe(new Touched(Gesture.Shake));
        var still = new Observation(0, 0, true, true);
        for (int i = 0; i < 6000; ++i)
        {
            var o = still with { PointerSpeed = i % 3 == 0 ? 300 : 0, Near = i % 20 < 16, CanCatch = true };
            Assert.DoesNotContain(brain.Tick(o, reserved: e.Current.Reserved),
                new[] { Intent.Tilt, Intent.Latch, Intent.Tug, Intent.Pounce });
        }
        e.Advance(300, Day, false, true);
        bool tilted = false;
        for (int i = 0; i < 20; i++) tilted |= brain.Tick(still, reserved: e.Current.Reserved) == Intent.Tilt;
        Assert.True(tilted);
    }

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(true, false, -1)]
    [InlineData(false, false, 0)]
    public void PushEvidenceSurvivesRelease(bool accepted, bool moved, int sign)
    {
        var pet = new PetMotion(new(), .5f, new(1920, 1040));
        var bus = new CompanionEventBus();
        var director = new ActionDirector(bus, _ => 0);
        var e = new Emotion();
        bus.Received += message => e.Observe(message, pet.PushAccepted);
        var target = new Vector2(800, 500);
        Assert.True(director.Start("push_window", ActionSource.Tray, 0, pet, () => pet.StartPlay(Intent.Push, target, 0, 1)));
        for (int i = 0; i < 480; ++i)
        {
            if (pet.Play == PlayPhase.Push) pet.TrackPlay(target, moved, accepted);
            pet.Step(1f / 60);
            director.Advance(i / 60d, 1f / 60, pet);
        }
        Assert.Equal(sign, Math.Sign(e.Current.Mood));
        pet.Recall();
        Assert.True(pet.StartPlay(Intent.Push, target, 0, 1));
        Assert.False(pet.PushAccepted);
    }

    [Fact]
    public void RecoveryAndSwitch()
    {
        var e = new Emotion();
        e.Restore(Upset);
        e.Advance(-10, Day, true, true);
        Assert.Equal(Upset, e.Current);
        e.Advance(70, Day, true, true);
        var moving = Upset.Recover(70, false);
        Assert.True(e.Current.Guard < moving.Guard && e.Current.Mood > moving.Mood);
        Assert.True(moving.Excitement < moving.Guard);
        Assert.False(e.Current.Reserved);
        e.Advance(1, Day.AddHours(12), false, false);
        e.Observe(new Touched(Gesture.Shake));
        Assert.Equal(default, e.Current);
        Assert.Equal(0, e.Night);
        Assert.Equal(Weights.Neutral, e.WeightsFor(new(), null, Day));
    }

    [Fact]
    public void CombinedLegacyEventsAndOrdinaryMovesAreNeutral()
    {
        var m = new PetMemory(Day, Day) { RecentGrabShakeEvents = [Day, Day, Day], TotalGrabs = 3 };
        Assert.True(m.Grudge(Day) > 0);
        var e = new Emotion();
        Assert.Equal(Weights.Neutral, e.WeightsFor(new(), m, Day));
        Assert.DoesNotContain("记仇", m.Brief(Day, true));
        var p = new CompanionProfile(null, Day);
        p.Update(m, Day);
        p.Record(Interaction.Grab, Day);
        Assert.Equal(4, p.Memory.TotalGrabs);
        Assert.Empty(p.Memory.RecentGrabShakeEvents);
        Assert.Equal(Weights.Zero, p.Memory.Drift(true));
        e.Observe(new Touched(Gesture.Shake));
        Assert.True(e.WeightsFor(new(), p.Memory, Day).Clingy < .8f);
        p.HistoryReset += e.Reset;
        Assert.True(p.ResetHistory(Day));
        Assert.Equal(default, e.Current);
    }

    [Theory]
    [InlineData(0.01, Reunion.Brief)]
    [InlineData(1, Reunion.Hello)]
    [InlineData(14, Reunion.Overnight)]
    [InlineData(72, Reunion.LongAway)]
    [InlineData(-2, Reunion.Hello)]
    public void TimeAndReunion(double hours, Reunion expected)
    {
        var e = new Emotion();
        var brain = Brain();
        Assert.Equal(expected, Saved(hours).Resume(Day, e, brain));
        if (expected == Reunion.Brief)
        {
            Assert.True(e.Current.Reserved);
            Assert.InRange(brain.Energy, .12f, .15f);
        }
        else if (hours < 0 || hours > 48)
        {
            Assert.Equal(default, e.Current);
            Assert.Equal(.85f, brain.Energy, 4);
        }
        Assert.Equal(AttentionKind.None, Attention.Welcome(expected, 5, default, 0).Attention);
    }

    [Fact]
    public void CrashCheckpointAndTimezoneUseElapsedInstants()
    {
        var e = new Emotion();
        var point = Saved(.02) with { Exited = false, SavedAt = Day.AddSeconds(-72).ToOffset(TimeSpan.FromHours(-7)) };
        Assert.Equal(Reunion.Hello, point.Resume(Day, e, Brain()));
        Assert.Equal(Upset.Recover(72, false), e.Current);
        e.Advance(8 * 3600, Day.AddHours(8), false, true);
        Assert.False(e.Current.Reserved);
    }

    [Fact]
    public void LocalNightPromotesEarlierNapsWithoutAnExtraEnergyPool()
    {
        Assert.Equal(0, Emotion.NightAt(Day));
        Assert.Equal(1, Emotion.NightAt(Day.AddHours(12)));
        var day = Brain();
        var night = Brain();
        int firstDay = 0, firstNight = 0;
        for (int i = 1; i <= 3000; i++)
        {
            var o = new Observation(i / 10f, 0, false, true);
            if (day.Tick(o) == Intent.Nap && firstDay == 0) firstDay = i;
            if (night.Tick(o, default(Feeling).Factors(false, 1), 1) == Intent.Nap && firstNight == 0) firstNight = i;
            Assert.Equal(day.Energy, night.Energy);
        }
        Assert.True(firstNight > 0 && firstNight < firstDay);
    }

    [Fact]
    public void FastPassHoverAndFocusExpire()
    {
        var a = new Attention();
        var left = new Vector2(-200, 0);
        a.Sample(0, left, left, 100, null, default, true);
        Assert.Equal(AttentionKind.Passing, a.Sample(.1, -left, -left, 100, null, default, true).Attention);
        var head = new Vector2(0, -20);
        for (int i = 2; i <= 10; i++) a.Sample(i * .1, head, head, 100, null, Upset, true);
        Assert.Equal(AttentionKind.Hover, a.Sample(1.1, head, head, 100, null, Upset, true).Attention);
        for (int i = 12; i < 70; i++) a.Sample(i * .1, head, head, 100, null, Upset, true);
        Assert.Equal(AttentionKind.None, a.Sample(7, head, head, 100, null, Upset, true).Attention);
        Assert.Equal(AttentionKind.Foreground, a.Sample(7.1, head, head, 100, left, default, false).Attention);
        Assert.Equal(AttentionKind.Foreground, a.Sample(7.5, head, head, 100, null, default, false).Attention);
        Assert.Equal(AttentionKind.None, a.Sample(7.95, head, head, 100, left, default, false).Attention);
    }

    [Fact]
    public void MissingFileInterruptedWriteAndExitRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "pet_emotion.json");
            var store = new EmotionStore(path);
            Assert.Null(store.Load());
            Assert.True(store.Save(Saved(2) with { Exited = false }));
            Assert.True(store.Save(Saved(.02)));
            File.WriteAllText(path + ".tmp", "{");
            Assert.Equal(Saved(.02), new EmotionStore(path).Load());
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("version")]
    [InlineData("bounds")]
    [InlineData("oversize")]
    public void UnsafeDataIsPreserved(string input)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "pet_emotion.json");
            string content = input switch
            {
                "version" => JsonSerializer.Serialize(Saved(3) with { Version = 99 }),
                "bounds" => JsonSerializer.Serialize(Saved(3) with { Feeling = Upset with { Mood = 2 } }),
                "oversize" => new string(' ', 2049), _ => input
            };
            File.WriteAllText(path, content);
            var store = new EmotionStore(path);
            Assert.Null(store.Load());
            Assert.False(store.Save(Saved(1)));
            Assert.Equal(content, File.ReadAllText(path));
        }
        finally { dir.Delete(true); }
    }
}
