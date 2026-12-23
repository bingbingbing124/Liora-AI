using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.World;
using Godot;

namespace DesktopPet;

public partial class Main
{
    bool storyProbe, storyStarted, lifeProbe;
    StoryKind[] demos = [];
    int demoIndex, demoStart;
    StoryStep? observedStep;
    WindowPush? simulatedPush;
    DesktopWindow simulatedWindow;
    bool reachedTail;

    // Run only with --smoke-runtime --test-life. All geometry and input are synthetic.
    void DriveLifeProbe(double now)
    {
        switch (frame++)
        {
            case 0:
                RebuildDesktop(M3Desktop());
                body.Recall();
                break;
            case 1:
                if (!TryStory(Intent.Rest, now, default) || director.Story?.Kind != StoryKind.Tail)
                    throw new InvalidOperationException("Autonomous dispatch failed");
                for (int i = 0; i <= 30; i++) focusBuffer.Sample(now - 3 + i * .1, true, false);
                break;
            case 2:
                if (!Quiet || director.Story != null || director.OwnerResult?.Result != ActionResult.Interrupted)
                    throw new InvalidOperationException("Quiet did not interrupt the story");
                var screen = new DesktopRect(-500, -1080, 1420, 0).Scale(dpi);
                var desktop = snapshot!;
                RebuildDesktop(desktop with { Monitors = [desktop.Monitors[0], new(screen, screen, false, 1.5f, "B")] });
                body.Grab(body.Center, now);
                body.Drag(new(300, -500), now + .01);
                RebuildDesktop(desktop);
                Recall();
                if (!body.Dragging || !recallPending || body.Center.Y >= 0)
                    throw new InvalidOperationException("Unplug or recall stole the grab");
                break;
            case 3:
                body.Release(new(300, 500), now + .1);
                break;
            case 4:
                if (body.Dragging || recallPending || !body.Grounded || body.Center.Y != body.Upper.Y ||
                    body.Center.X < 1200 || !focusBuffer.Reading || director.Current != null)
                    throw new InvalidOperationException("Deferred recall failed");
                GD.Print("LIFE PASS focus interrupt stacked unplug deferred recall");
                GetTree().Quit();
                break;
        }
    }

    void ConfigureStoryProbe(string[] args)
    {
        if (!OS.HasFeature("editor")) return;
        var option = args.FirstOrDefault(a => a.StartsWith("--smoke-story=", StringComparison.Ordinal));
        if (option == null) return;
        string name = option.Split('=')[1];
        if (name == "all") demos = Enum.GetValues<StoryKind>();
        else if (Enum.TryParse<StoryKind>(name, true, out var kind) && Enum.IsDefined(kind)) demos = [kind];
        else throw new ArgumentException("Expected all, Patrol, Bedtime, Hide, Tail, Push or Welcome.");
        storyProbe = true;
        pushFixture = probeHandle = 0;
    }

    bool SimulatePush()
    {
        simulatedWindow = snapshot!.Windows[1] with { ProcessId = 42 };
        var fixture = snapshot with { Windows = [simulatedWindow] };
        var plan = PushPlan.Find(DesktopTopologyBuilder.Build(fixture), body.Center * dpi, null,
            body.HalfHeight * 2 * dpi, 100);
        if (plan == null || !body.StartPlay(Intent.Push, plan.Value.Contact(0) / dpi, 0, plan.Value.Sign)) return false;
        simulatedPush = new(plan.Value);
        return true;
    }

    void DriveStory(double now)
    {
        SetMeta("story_frame", frame);
        if (frame == demoStart) body.Recall();
        if (frame < demoStart + 35) return;
        if (!storyStarted)
        {
            storyStarted = director.StartStory(demos[demoIndex], now, body, push: SimulatePush, reunion: Reunion.Overnight);
            if (!storyStarted) throw new InvalidOperationException($"Story refused: {demos[demoIndex]}");
        }
        if (simulatedPush is { } test)
        {
            var result = test.Advance(simulatedWindow, body.Play == PlayPhase.Push ? body.PlayTime : 0, now,
                (plan, dx) =>
                {
                    var b = plan.Window.Bounds;
                    simulatedWindow = plan.Window with { Bounds = b with { Left = b.Left + dx, Right = b.Right + dx } };
                    return true;
                });
            if (result == PushResult.Lost) throw new InvalidOperationException("Synthetic push lost");
            body.TrackPlay(test.Plan.Contact(test.Actual) / dpi, MathF.Abs(test.Actual) >= 3, test.Accepted);
        }
    }

    void CheckStory()
    {
        frame++;
        if (frame - demoStart > 1900 || !DesktopRecovery.Writable(body.Center) || GetWindow().Size != expectedSize)
            throw new InvalidOperationException("Story timeout, invalid point or host resize");
        if (!storyStarted) return;
        if (director.Story is { } story)
        {
            if (observedStep != story.Step)
            {
                observedStep = story.Step;
                GD.Print($"STORY frame={frame} kind={story.Kind} step={story.Step} pose={body.Habit} peek={body.PeekPhase}");
            }
            if (body.TailReach > .8f && animation.TailReached) reachedTail = true;
            return;
        }
        var kind = demos[demoIndex];
        if (director.OwnerResult?.Result != ActionResult.Completed ||
            kind == StoryKind.Bedtime && !body.DeepSleep || kind == StoryKind.Hide && observedStep != StoryStep.Exit ||
            kind == StoryKind.Tail && !reachedTail || kind == StoryKind.Push && !body.PushConfirmed)
            throw new InvalidOperationException($"Story {kind} failed at {observedStep}, result={director.OwnerResult?.Result} hand={reachedTail}");
        GD.Print($"STORY completed={kind} frames={frame - demoStart}");
        demoStart = frame;
        observedStep = null;
        simulatedPush = null;
        storyStarted = false;
        if (++demoIndex < demos.Length) return;
        GD.Print($"STORY PASS count={demos.Length}");
        GetTree().Quit();
    }
}
