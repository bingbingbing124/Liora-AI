using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DesktopPet.Behavior;

namespace DesktopPet.Core.Ai;

// Captured on the main thread. Revocation also invalidates a result already queued for presentation.
public readonly record struct ActionPermissions(bool Windows, bool Mouse, bool Mischief);
public readonly record struct TurnTicket(long Revision, ActionPermissions Permissions, bool Automatic);
public sealed class TurnGate
{
    long revision;
    public TurnTicket Begin(ActionPermissions permissions, bool automatic) => new(++revision, permissions, automatic);
    public void Revoke() => revision++;
    public bool Current(TurnTicket ticket, ActionPermissions permissions, bool enabled, bool blocked, bool paused) =>
        ticket.Revision == revision && ticket.Revision > 0 && ticket.Permissions == permissions &&
        enabled && !blocked && !(ticket.Automatic && paused);
}

public sealed class Outreach
{
    const int Limit = 6;
    readonly Queue<double> attempts = new();
    double next, sent, focusStart = double.NaN, previous = double.NaN;
    int ignored;
    bool awaiting;
    public string Reason { get; private set; } = "尚未触发";
    public double Remaining(double now) => Math.Max(0, next - now);
    public int Budget(double now)
    {
        while (attempts.TryPeek(out double at) && now - at >= 3600) attempts.Dequeue();
        return Limit - attempts.Count;
    }
    public bool TryBegin(double now, bool allowed, float frequency)
    {
        if (!allowed || !double.IsFinite(now) || !(frequency > 0)) { Reason = "暂停"; return false; }
        if (now < next) { Reason = "冷却"; return false; }
        if (Budget(now) == 0) { Reason = "每小时上限"; return false; }
        attempts.Enqueue(now);
        sent = now;
        next = now + 120 / Math.Clamp(frequency, .2f, 1);
        Reason = "已发起";
        return true;
    }
    public void Delivered(double now)
    {
        awaiting = true;
        next = Math.Max(next, now + 120);
    }
    public void Engaged(double now)
    {
        ignored = 0;
        awaiting = false;
        next = Math.Max(now + 120, sent + 120);
    }
    public bool Update(double now, bool focused)
    {
        if (awaiting && now >= next)
        {
            awaiting = false;
            ignored = Math.Min(4, ignored + 1);
            next = now + 120 * ((1 << ignored) - 1);
            Reason = "未回应";
        }
        if (now - previous > 5 || now < previous) focusStart = double.NaN;
        previous = now;
        if (focused)
        {
            if (double.IsNaN(focusStart)) focusStart = now;
            return false;
        }
        bool finished = now - focusStart >= 180;
        focusStart = double.NaN;
        return finished;
    }
}

public sealed class CompanionMood
{
    double until, cueUntil, started;
    Atmosphere vibe;
    ResponseCue cue;
    public Atmosphere Active(double now, bool quiet = false) =>
        !quiet && now >= started && now < until ? vibe : Atmosphere.None;
    public void Clear()
    {
        vibe = Atmosphere.None;
        cue = ResponseCue.None;
        cueUntil = until = 0;
    }
    public void EndCue() => cueUntil = 0;
    public void Respond(CompanionReply reply, double now, bool user, Emotion emotion)
    {
        cue = reply.Cue;
        cueUntil = reply.Silent ? 0 : now + 3.5;
        if (!user) return;
        emotion.Respond(reply.Cue);
        if (reply.Vibe == Atmosphere.None) return;
        vibe = reply.Vibe == Atmosphere.Cancel ? Atmosphere.None : reply.Vibe;
        started = now;
        until = now + 900;
    }

    public Weights Bias(Weights weights, double now, bool quiet) => Active(now, quiet) switch
    {
        Atmosphere.Play => (weights with { Playful = weights.Playful * 1.35f, Peek = weights.Peek * 1.5f }).Clamp(),
        Atmosphere.Relax => (weights with { Playful = weights.Playful * .8f, Lazy = weights.Lazy * 1.3f }).Clamp(),
        Atmosphere.Sleepy => (weights with { Lazy = weights.Lazy * 1.7f, Playful = weights.Playful * .45f }).Clamp(),
        _ => weights
    };

    public Expression Pose(Expression basis, double now, bool quiet, bool thinking)
    {
        if (thinking) return basis with { Look = new(.22f, -.32f), Attention = AttentionKind.Foreground };
        if (now < cueUntil)
        {
            var (look, smile, sleepy) = cue switch
            {
                ResponseCue.Shy => (new Vector2(-.6f, .45f), .26f, .12f),
                ResponseCue.Sulk => (new Vector2(.65f, -.1f), 0f, .23f),
                ResponseCue.Puzzled => (new Vector2(-.3f, -.37f), 0f, 0f),
                ResponseCue.Tease => (new Vector2(.38f, .06f), .48f, 0f),
                _ => (new Vector2(0, -.08f), cue == ResponseCue.None ? .06f : .55f, 0f)
            };
            return basis with { Look = look, Welcome = smile, Sleepy = sleepy,
                Feeling = cue switch
                {
                    ResponseCue.Shy => basis.Feeling.Add(new(0, .05f, .48f, 0)),
                    ResponseCue.Sulk => basis.Feeling.Add(new(-.38f, .1f, .28f, 0)),
                    ResponseCue.Puzzled => basis.Feeling.Add(new(0, .46f, 0, 0)),
                    _ => basis.Feeling
                },
                Attention = cue == ResponseCue.Puzzled ? AttentionKind.Hover : AttentionKind.Welcome };
        }
        return Active(now, quiet) switch
        {
            Atmosphere.Relax => basis with { Welcome = .19f + .15f * MathF.Sin((float)(now * 3)) },
            Atmosphere.Sleepy => basis with { Sleepy = .75f },
            _ => basis
        };
    }
}

public static class ActionOffer
{
    public static string[] Available(PetMotion pet, ActionPermissions permissions, ActionDirector director,
        bool quiet, bool namedWindows, Vector2 cursor)
    {
        if (pet.Dragging || pet.Busy || director.Current is { Source: ActionSource.Tray or ActionSource.Touch }) return [];
        if (pet.PeekHandle != 0) return ["exit_peek"];
        if (!pet.CanResize || pet.Habit != Habit.None && !pet.Resting) return [];
        if (pet.Resting) return ["wake_up"];
        List<string> choices = ["sit", "sleep", "happy_tail", "tilt_head", "lower_right", "lower_left", "return_taskbar"];
        if (permissions.Mouse) choices.Add("come_near");
        foreach (var clip in ActionCatalog.All)
            if (clip.ModelAllowed && director.Available(clip)) choices.Add(clip.Id);
        if (!quiet)
        {
            choices.AddRange(["walk", "light_jog", "fast_run"]);
            if (pet.Elevated) choices.Add("edge_look_down");
            if (permissions.Mouse && permissions.Mischief)
            {
                choices.Add("pounce_cursor");
                if (pet.HasCursorRoom(cursor, Intent.Latch)) choices.Add("swing_cursor");
            }
            if (permissions.Windows)
            {
                if (pet.CanPeekHere()) choices.Add("peek_window");
                if (pet.VisitTarget(0, true) != null) choices.Add("climb_window");
                if (namedWindows && pet.VisitTarget(0, false) != null) choices.AddRange(["fly_to_active_window","fly_to_window"]);
            }
        }
        return choices.ToArray();
    }
    public static bool Accepts(CompanionCommand command, string[] offer) =>
        CompanionCommand.Allowed(command.Name) && offer.Contains(command.Name) &&
        (command.Name == "fly_to_window" ? command.Target.Length is > 0 and <= 128 : command.Target.Length == 0);
}
