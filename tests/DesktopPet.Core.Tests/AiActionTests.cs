using System;
using System.Linq;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class AiActionTests
{
    readonly PetMotion pet = new(new AppSettings(), .5f, new(1920, 1040));
    readonly CompanionActions commands = new();
    readonly Perception seen = Perception.Describe(DateTime.Now, "站立", 7, [new(7, 22, "项目笔记", "editor")]);
    double time;
    public AiActionTests()
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        pet.SetDesktop(DesktopTopologyBuilder.Build(new(screen, [new(screen, screen with { Bottom = 1040 }, true)],
            [new(7, new(500, 420, 1050, 800), 8, ProcessId: 22)], false)));
        pet.Recall();
        pet.Step(.01f);
    }
    void Run(double seconds)
    {
        double end = time + seconds;
        for (; time < end; time += 1d / 60)
        {
            commands.Tick(time, pet, default, true, true, new(1000, 640), 800, i =>
            {
                if (i == Intent.Rest) { pet.Choose(Travel.Sit); return true; }
                return pet.StartHabit(i);
            }, () => { });
            pet.Step(1f / 60);
        }
    }
    [Theory]
    [InlineData("fly_to_active_window", "")]
    [InlineData("fly_to_window", "笔记")]
    public void FlightArrivesBeforeSitAndLocksFromArrival(string name, string target)
    {
        commands.Enqueue([new(name, target), new("sit")], seen, time);
        Run(.12);
        Assert.Equal(RouteKind.Flight, pet.RouteType);
        Assert.NotEqual(Travel.Sit, pet.Mode);
        Run(8);
        Assert.True(pet.Grounded);
        Assert.Equal(7, pet.AnchorHandle);
        Assert.Equal(Travel.Sit, pet.Mode);
        Run(13);
        Assert.True(commands.Locked(time));
        Run(10);
        Assert.False(commands.Locked(time));
        Assert.Equal(Travel.Sit, pet.Mode);
    }
    [Fact]
    public void ReusedHandleDoesNotBecomeDifferentDestination()
    {
        Assert.False(pet.FlyTo(7, 23));
        Assert.False(pet.FlyTo(99, 22));
        commands.Enqueue([new("fly_to_window", "不存在")], seen, time);
        Run(1);
        Assert.False(commands.Locked(time));
    }
    [Fact]
    public void SleepHoldsThenReturnsToUtilityBrainWithoutTouch()
    {
        commands.Enqueue([new("sleep")], seen, time);
        Run(24);
        Assert.True(pet.DeepSleep && commands.Locked(time));
        Run(9);
        Assert.True(pet.CanResize && !commands.Locked(time));
        Assert.Equal(Habit.None, pet.Habit);
        Assert.Equal(Travel.Stand, pet.Mode);
    }
    [Fact]
    public void PeekCanBeInterruptedByManualChoiceOrReleasedAutomatically()
    {
        commands.Enqueue([new("peek_window")], seen, time);
        Run(15);
        Assert.True(pet.Peeking);
        Assert.True(commands.Locked(time));
        commands.Cancel(pet);
        Assert.False(commands.Locked(time));
        Run(6);
        Assert.False(pet.Peeking);
        commands.Enqueue([new("peek_window")], seen, time);
        Run(27);
        Assert.False(pet.Peeking || commands.Locked(time));
    }
    [Fact]
    public void BrainUpdatesButCannotReplacePose()
    {
        var brain = new UtilityBrain(72, PersonalityMode.Playful);
        commands.Enqueue([new("sit")], seen, time);
        Run(.2);
        for (int i = 0; i < 180; i++)
        {
            var intent = brain.Tick(new(0, 350, true, !commands.Locked(time), CanPush: true, CanCatch: true));
            Assert.Equal(Intent.None, intent);
            Run(.1);
        }
        Assert.Equal(180, brain.Ticks);
        Assert.Equal(Travel.Sit, pet.Mode);
    }
    [Fact]
    public void AutomaticObservationsHaveNoIdleCatchUpAndGlobalCooldown()
    {
        var timer = new ObservationTimer();
        Assert.False(timer.Due(10000, 0, false));
        Assert.False(timer.Due(119, 2, false));
        Assert.False(timer.Due(7200, 2, true));
        Assert.True(timer.Due(1, 2, false));
        Assert.False(timer.Due(1, 2, false));
        Assert.True(timer.TryReaction(500));
        Assert.False(timer.TryReaction(619.999));
        Assert.True(timer.TryReaction(620));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void OverlayAvoidsModelAndSiblingsAcrossNegativeScreenCorners(float dpi)
    {
        var area = new DesktopRect(-1920, -240, 0, 800).Scale(dpi);
        var size = new Vector2(314, 121) * dpi;
        foreach (int x in new[] { -1970, -1770, -1080, -360, -130 })
        foreach (int y in new[] { -310, -218, 0, 300, 550 })
        {
            var body = new DesktopRect(x, y, x + 260, y + 330).Scale(dpi);
            var editor = BubbleLayout.Place(area, body, new Vector2(314, 64) * dpi, 8 * dpi)!.Value;
            var current = BubbleLayout.Place(area, body, size, 8 * dpi, editor)!.Value;
            var old = BubbleLayout.Place(area, body, size, 8 * dpi, current, editor)!.Value;
            foreach (var r in new[] { editor, current, old })
            {
                Assert.False(BubbleLayout.Overlap(body, r));
                Assert.True(area.Contains(r.Min));
                Assert.True(area.Contains(r.Max - Vector2.One));
            }
            Assert.False(BubbleLayout.Overlap(editor, current));
            Assert.False(BubbleLayout.Overlap(editor, old));
            Assert.False(BubbleLayout.Overlap(current, old));
            for (int i = 0; i <= 10; i++)
            {
                var p = BubbleLayout.Slide(current, old, body, .1f * i);
                Assert.False(BubbleLayout.Overlap(body, new(p.X, p.Y, p.X + size.X, p.Y + size.Y)));
            }
        }
        Assert.Null(BubbleLayout.Place(area, area, size, 0));
    }
}
