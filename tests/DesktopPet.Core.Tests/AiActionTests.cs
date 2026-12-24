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
            var prompt = new Vector2(134, 40) * dpi;
            var pair = BubbleLayout.Dialogue(area, body, x + 110 * dpi, size, prompt, 8 * dpi, editor, null, .016f, default);
            var replyRect = pair.Reply!.Value;
            var promptRect = pair.Prompt!.Value;
            foreach (var r in new[] { editor, replyRect, promptRect })
            {
                Assert.False(BubbleLayout.Overlap(body, r));
                Assert.True(area.Contains(r.Min));
                Assert.True(area.Contains(r.Max - Vector2.One));
            }
            Assert.False(BubbleLayout.Overlap(editor, replyRect));
            Assert.False(BubbleLayout.Overlap(editor, promptRect));
            Assert.Equal(replyRect.Right, promptRect.Right);
            Assert.Equal(replyRect.Top, promptRect.Bottom);
            Assert.Equal(prompt.X, promptRect.X.Length);
        }
        Assert.Null(BubbleLayout.Place(area, area, size, 0));
    }

    [Fact]
    public void DialogueTracksHeadAndKeepsReplyAnchoredWhenPromptChanges()
    {
        var work = new DesktopRect(0, 0, 1920, 1080);
        var body = new DesktopRect(600, 600, 940, 960);
        var size = new Vector2(350, 100);
        var pair = BubbleLayout.Dialogue(work, body, 730, size, new(60, 40), 8, null, null, .016f, default);
        Assert.Equal(new DesktopRect(555, 492, 905, 592), pair.Reply);
        var next = BubbleLayout.Dialogue(work, body, 730, size, new(250, 40), 8, null, pair.Reply, .016f, pair.State);
        Assert.Equal(pair.Reply, next.Reply);
        Assert.Equal(pair.Prompt!.Value.Right, next.Prompt!.Value.Right);
        var solo = BubbleLayout.Dialogue(work, body, 730, size, Vector2.Zero, 8, null, next.Reply, .016f, next.State);
        Assert.Null(solo.Prompt);
        Assert.Equal(next.Reply, solo.Reply);
    }

    [Fact]
    public void DialoguePrioritizesReplyIfOnlyOneSlotFits()
    {
        var work = new DesktopRect(0, 0, 360, 360);
        var body = new DesktopRect(60, 110, 300, 360);
        var pair = BubbleLayout.Dialogue(work, body, 180, new(350, 100), new(80, 40), 8, null, null, .016f, default);
        Assert.Null(pair.Prompt);
        Assert.Equal(new DesktopRect(5, 2, 355, 102), pair.Reply);
    }

    [Fact]
    public void ReviewKeepsTwentyIndividualMessagesWithoutChangingModelContext()
    {
        var history = new ChatHistory();
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 25; i++)
            history.Add(i % 2 == 0 ? HistoryRole.User : HistoryRole.Liora, i.ToString(), now.AddSeconds(i));
        history.Add(HistoryRole.Liora, "  ", now);
        Assert.Equal(20, history.Entries.Count);
        Assert.Equal(new HistoryMessage(6, HistoryRole.Liora, "5", now.AddSeconds(5)), history.Entries.First());
        Assert.Equal(new HistoryMessage(25, HistoryRole.User, "24", now.AddSeconds(24)), history.Entries.Last());
        history.Clear();
        Assert.Empty(history.Entries);
        history.Add(HistoryRole.User, "again", now);
        Assert.Equal(26, history.LatestId);
    }

    [Fact]
    public void HistoryFollowsBottomButPreservesOlderRowsAcrossEviction()
    {
        var scroll = new HistoryScroll();
        scroll.Layout(800, 300, 0, true);
        Assert.Equal(500, scroll.Offset);
        scroll.Layout(860, 300, 0, true);
        Assert.Equal(560, scroll.Offset);
        Assert.False(scroll.Unread);
        scroll.ScrollBy(-180);
        scroll.Layout(900, 300, 0, true);
        Assert.Equal(380, scroll.Offset);
        Assert.True(scroll.Unread);
        scroll.Layout(880, 300, 80, true);
        Assert.Equal(300, scroll.Offset);
        scroll.ScrollBy(-1000);
        Assert.Equal(0, scroll.Offset);
        Assert.True(scroll.Unread);
        scroll.ToLatest();
        Assert.Equal(580, scroll.Offset);
        Assert.False(scroll.Unread);
        scroll.ScrollBy(-50);
        scroll.Layout(960, 300, 0, true);
        scroll.ScrollBy(200);
        Assert.Equal(660, scroll.Offset);
        Assert.False(scroll.Unread);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2f)]
    public void HistoryUsesSpaceAboveHeadAndAvoidsInput(float dpi)
    {
        var screen = new DesktopRect(-1920, -1080, 0, 0).Scale(dpi);
        var body = new DesktopRect(-1090, -650, -830, -320).Scale(dpi);
        var editor = BubbleLayout.Place(screen, body, new Vector2(314, 64) * dpi, 8 * dpi);
        var reply = new Vector2(350, 100) * dpi;
        float height = BubbleLayout.HistoryRoom(screen, body, reply, editor, 8 * dpi, dpi);
        Assert.InRange(height, 240, 260);
        var pair = BubbleLayout.Dialogue(screen, body, -960 * dpi, reply, new Vector2(314, height) * dpi,
            8 * dpi, editor, null, .016f, default);
        Assert.Equal(pair.Reply!.Value.Top, pair.Prompt!.Value.Bottom);
        Assert.True(pair.Prompt.Value.Top >= screen.Top);
        Assert.True(pair.Reply.Value.Bottom <= editor!.Value.Top);
    }

    [Fact]
    public void OverlayHoldsItsSideWhilePetBobsAtTheTopScreenEdge()
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        var size = new Vector2(314, 70);
        DesktopRect Body(float top) => new(830, top, 1090, top + 330);
        var position = BubbleLayout.Place(screen, Body(69), size, 8)!.Value;
        var state = default(BubblePlacementState);

        foreach (float top in new[] { 70, 69, 70, 69, 70, 69, 70, 69 })
        {
            var proposed = BubbleLayout.Place(screen, Body(top), size, 8);
            var stable = BubbleLayout.Stabilize(screen, Body(top), size, proposed, position, null, .05f, state);
            position = stable.Position!.Value;
            state = stable.State;
            Assert.True(position.Left < 830 || position.Left >= 1090);
        }

        DesktopRect? accepted = null;
        for (int i = 0; i < 5; i++)
        {
            var proposed = BubbleLayout.Place(screen, Body(100), size, 8);
            var stable = BubbleLayout.Stabilize(screen, Body(100), size, proposed, position, null, .05f, state);
            position = stable.Position!.Value;
            state = stable.State;
            accepted = stable.Position;
        }
        Assert.NotNull(accepted);
        Assert.True(accepted.Value.Bottom <= Body(100).Top);
    }

    [Fact]
    public void OverlayDoesNotSwitchSidesWhenTopEdgeCandidatesAlternate()
    {
        var screen = new DesktopRect(0, 0, 1920, 1080);
        var size = new Vector2(314, 70);
        var body = new DesktopRect(803, 2, 1117, 332);
        var current = new DesktopRect(481, 2, 795, 72);
        var state = default(BubblePlacementState);

        foreach (var proposed in new DesktopRect?[]
        {
            new(1125, 2, 1439, 72), new(481, 2, 795, 72),
            new(1125, 2, 1439, 72), new(481, 2, 795, 72),
            new(1125, 2, 1439, 72), new(481, 2, 795, 72)
        })
        {
            var stable = BubbleLayout.Stabilize(screen, body, size, proposed, current, null, .05f, state);
            Assert.Equal(current, stable.Position);
            state = stable.State;
        }
    }
}
