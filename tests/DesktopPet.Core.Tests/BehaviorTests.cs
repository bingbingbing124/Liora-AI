using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Events;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class BehaviorTests
{
    [Fact]
    public void SeedReplaysEightTraitsAndMixedChoicesAtTenHertz()
    {
        var a = new UtilityBrain(972, PersonalityMode.Playful);
        var b = new UtilityBrain(972, PersonalityMode.Playful);
        Assert.Equal(.1, UtilityBrain.Period);
        Assert.Equal(a.Traits, b.Traits);
        Assert.NotEqual(a.Traits, Personality.FromSeed(973));
        Assert.Equal(8, typeof(Personality).GetProperties().Length);
        HashSet<Intent> seen = [];
        long lastTug = -1800, lastPush = -3600, catchAt = -600;
        for (int i = 0; i < 72000; i++)
        {
            var o = new Observation(0, i % 7 == 0 ? 320 : 0, i % 7 == 0, true, i % 2 == 0, false, i % 200 == 0,
                true, true, true, true, true, true, i % 250 < 75);
            var intent = a.Tick(o);
            Assert.Equal(intent, b.Tick(o));
            seen.Add(intent);
            if (intent == Intent.Tug) { Assert.True(i - lastTug >= 1800); lastTug = i; }
            if (intent is Intent.Tug or Intent.Latch) { Assert.True(i - catchAt >= 600); catchAt = i; }
            if (intent == Intent.Push) { Assert.True(i - lastPush >= 3600); lastPush = i; }
        }
        Assert.Equal(72000, a.Ticks);
        foreach (var intent in Enum.GetValues<Intent>().Except([Intent.Nap, Intent.Tilt])) Assert.Contains(intent, seen);
    }
    [Fact]
    public void PersonalitySwitchDoesNotReseedOrResetDrives()
    {
        var quiet = new UtilityBrain(102, PersonalityMode.Gentle);
        var playful = new UtilityBrain(102, PersonalityMode.Playful);
        int a = 0, b = 0;
        for (int i = 0; i < 5000; i++)
        {
            Observation input = new(1, 0, false, true);
            if (quiet.Tick(input) is Intent.Jog or Intent.Sprint) a++;
            if (playful.Tick(input) is Intent.Jog or Intent.Sprint) b++;
        }
        Assert.True(b > a);
        float e = playful.Energy;
        playful.Mode = PersonalityMode.Gentle;
        Assert.Equal(quiet.Traits, playful.Traits);
        Assert.Equal(e, playful.Energy);
    }
    [Fact]
    public void EyesNeedAStillCursorAndLongInactivityDrainsEnergy()
    {
        var brain = new UtilityBrain(33, PersonalityMode.Playful);
        for (int i = 0; i < 7; i++) Assert.Equal(Intent.None, brain.Tick(new(0, 0, true, true)));
        Assert.Equal(Intent.Tilt, brain.Tick(new(0, 0, true, true)));
        for (int i = 0; i < 3500; i++)
        {
            var intent = brain.Tick(new(i * .1f, 0, false, true));
            if (intent == Intent.Nap)
            {
                Assert.True(i > 1200 && brain.Energy < .52f);
                return;
            }
        }
        Assert.Fail("No nap");
    }
    [Fact]
    public void ManualControlPreemptsAutonomyAndDisabledMischiefNeverRuns()
    {
        var brain = new UtilityBrain(100, PersonalityMode.Playful);
        for (int i = 0; i < 7000; i++)
        {
            Assert.Equal(Intent.None, brain.Tick(new(200, 400, true, false)));
            Assert.DoesNotContain(brain.Tick(new(0, 0, false, true)), new[] { Intent.Tug, Intent.Latch, Intent.Push });
        }
    }

    [Theory]
    [InlineData(PerformanceMode.Auto)]
    [InlineData(PerformanceMode.Saver)]
    [InlineData(PerformanceMode.Always60)]
    public void SchedulerHidesImmediatelyAndPromotesOnInput(PerformanceMode mode)
    {
        var s = new DynamicFrameScheduler();
        int Target(double now, bool hide, bool active, bool sleep) => s.Evaluate(now, hide, active, sleep, mode);
        Assert.Equal(60, Target(0, false, true, false));
        Assert.Equal(60, Target(.05, false, false, false));
        Assert.Equal(mode == PerformanceMode.Always60 ? 60 : mode == PerformanceMode.Auto ? 24 : 10, Target(1, false, false, false));
        Assert.Equal(mode == PerformanceMode.Always60 ? 60 : 10, Target(2, false, false, true));
        Assert.Equal(0, Target(2.1, true, true, false));
        Assert.Equal(60, Target(2.2, false, true, true));
    }
    [Fact]
    public void EventSubscriberErrorsCannotBlockOtherSubscribers()
    {
        var bus = new CompanionEventBus();
        CompanionEvent? got = null;
        bus.Received += _ => throw new Exception();
        bus.Received += message => got = message;
        bus.Publish(new Touched(Gesture.Poke));
        Assert.Equal(new Touched(Gesture.Poke), got);
    }
    [Fact]
    public void MigratesScaleOnlyAndRoundTripsPreferencesWithoutRealCursorConsent()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "pet_state.json");
            File.WriteAllText(path, """{"userScale":1.25,"future":true}""");
            var original = PetState.Load(path);
            Assert.True(original.MischiefEnabled);
            var next = original with { MischiefEnabled = false, Personality = PersonalityMode.Playful, WindowsEnabled = false,
                InteractionEnabled = false, Performance = PerformanceMode.Saver, StartWithWindows = true,
                Position = new("screen", 1.25f, .15f, .8f) };
            next.Save(path);
            var saved = PetState.Load(path);
            Assert.Equal(1.25f, saved.UserScale);
            Assert.Equal(original.PersonalitySeed, saved.PersonalitySeed);
            Assert.Equal(next.Position, saved.Position);
            Assert.True(saved.Other!["future"].GetBoolean());
            Assert.True(saved.StartWithWindows);
            Assert.False(saved.MischiefEnabled || saved.WindowsEnabled || saved.InteractionEnabled);
            Assert.DoesNotContain("resistance", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
            Assert.Single(dir.GetFiles());
            File.WriteAllText(path, "{");
            var fallback = PetState.Load(path);
            Assert.False(fallback.MischiefEnabled);
            Assert.Single(dir.GetFiles("*.invalid"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void NegativeScreenRecoveryFollowsDeviceDpiAndFallsBackWhenRemoved()
    {
        var b = new PetMotion(new(), .76f, new(1920, 1040));
        DesktopRect screen = new(0, 0, 1920, 1080);
        MonitorArea main = new(screen, screen with { Bottom = 1040 }, true, 1, "main");
        DesktopRect aux = new(-1600, -200, 0, 800);
        MonitorArea other = new(aux, aux, false, 1.5f, "other");
        var world = new DesktopTopology([main, other], [], [], []);
        b.SetDesktop(world);
        b.RestorePosition(new("other", 1, .5f, .4f));
        Assert.Equal(-800, b.Center.X);
        Assert.Equal(800, b.Lip);
        var saved = b.SavePosition();
        Assert.Equal(1.5f, saved!.Dpi);
        b.SetDesktop(world with { Monitors = [main] });
        b.RestorePosition(saved);
        Assert.Equal(960, b.Center.X);
        Assert.Equal(1040, b.Lip);
        Assert.True(b.Grounded);
    }

    [Fact]
    public void RecoversOnlyExposedLedgesWithoutTrustingOldWindowHandles()
    {
        DesktopRect screen = new(0, 0, 1920, 1000);
        var b = new PetMotion(new(), .76f, screen.Max);
        b.SetDesktop(DesktopTopologyBuilder.Build(new(screen, [new(screen, screen, true, 1, "main")],
            [new(34, new(300, 500, 1300, 750))], false)));
        b.RestorePosition(new("main", 1, .5f, .5f));
        Assert.Equal(34, b.AnchorHandle);
        Assert.Equal(500, b.Lip);
        b.RestorePosition(new("main", 1, 1.5f, .5f));
        Assert.Equal(0, b.AnchorHandle);
        Assert.True(b.Center.X <= b.Upper.X);
    }
}
