using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DesktopPet.Core.Ai;

public sealed record CompanionCommand(string Name, string Target = "")
{
    public static readonly string[] Names = ActionCatalog.Entries.Where(x => x.Allows(ActionSource.Model)).Select(x => x.Id).ToArray();
    public static bool Allowed(string name) => ActionCatalog.Lookup(name)?.Allows(ActionSource.Model) == true;
    public bool Valid => Allowed(Name) && (ActionCatalog.Lookup(Name)!.Keyword
        ? Target.Length is > 0 and <= 128 && !string.IsNullOrWhiteSpace(Target) : Target.Length == 0);
    public static string Protocol(IEnumerable<string> names) => string.Join("\n", names.Where(Allowed)
        .Select(name => ActionCatalog.Lookup(name)!)
        .Select(item => $"[ACT:{item.Id}{(item.Keyword ? ":窗口标题关键词" : "")}] {item.Description}{Condition(item)}"));

    static string Condition(ActionDefinition item)
    {
        string pose = item.Pose switch
        {
            StartPose.Seated => "坐稳后",
            StartPose.Stand => "站姿",
            StartPose.StandOrSit => "站或坐稳",
            StartPose.Elevated => "高处",
            StartPose.Resting => "休息中",
            StartPose.Peeking => "探头中",
            _ => "停稳"
        };
        string duration = item switch
        {
            Performance { Daily: { } daily } => FormattableString.Invariant($"，{daily.Seconds:0.#}秒"),
            { ShortDesk: not null } => "，约15秒",
            _ => ""
        };
        return $"（{pose}{duration}）";
    }

    public static CompanionCommand? Parse(string body)
    {
        var pair = body.Split(':', 2, StringSplitOptions.TrimEntries);
        var name = pair[0].ToLowerInvariant();
        if (ActionCatalog.Lookup(name)?.Keyword == true)
            return pair.Length == 2 && pair[1].Length is > 0 and <= 128 ? new(name, pair[1]) : null;
        // Recognize retired tags to strip them from speech and report a local denial.
        return pair.Length == 1 && (Allowed(name) || name is "push_window" or "tug_cursor") ? new(name) : null;
    }
}

public enum ResponseCue { None, Comfort, Praise, Joy, Shy, Puzzled, Sulk, Tease }
public enum Atmosphere { None, Relax, Focus, Play, Sleepy, Cancel, SelfPlay, StayNear, Work }

public sealed record CompanionReply(string Text, CompanionCommand[] Actions,
    ResponseCue Cue = ResponseCue.None, Atmosphere Vibe = Atmosphere.None)
{
    public bool ActionsDiscarded { get; init; }
    public bool Silent => Text.Length == 0;
}

public sealed class ReplyFilter(int limit = 0)
{
    readonly StringBuilder visible = new(), token = new();
    readonly List<CompanionCommand> actions = [];
    readonly Stack<string> thoughts = new();
    int brackets, actionCount;
    bool unknown, textAfterAction;
    bool silent, inTarget;
    ResponseCue cue;
    Atmosphere vibe;
    bool malformed;
    int length;
    int targetStart;
    static string? Thought(string inner)
    {
        var name = inner.TrimStart('/').TrimStart().Split(new[] { ' ', '\t', '\n', '\r', '/' }, 2)[0].ToLowerInvariant();
        return name is "think" or "thinking" or "reasoning_content" or "reasoning" ? name : null;
    }
    char closing;
    public bool HasContent => visible.Length > 0 || silent || actionCount > 0;
    public string VisibleText => silent ? "" : Truncate(visible.ToString().Trim());
    string Truncate(string s)
    {
        if (limit <= 0) return s;
        s = s.ReplaceLineEndings(" ");
        var offsets = StringInfo.ParseCombiningCharacters(s);
        return offsets.Length <= limit ? s : s[..offsets[limit]].TrimEnd();
    }
    public void Feed(string fragment)
    {
        length += fragment.Length;
        if (length > 32768) { malformed = true; return; }
        foreach (var c in fragment)
        {
            if (closing == ']' && c == '[')
            {
                if (token.ToString().TrimStart().StartsWith("ACT", StringComparison.OrdinalIgnoreCase)) brackets++;
                else { malformed = true; token.Clear(); continue; }
            }
            // Window keywords may contain angle brackets. A nested reasoning
            // delimiter still overrides an action, so it cannot expose a thought.
            if (closing == ']' && c == '<' && token.ToString().TrimStart().StartsWith("ACT", StringComparison.OrdinalIgnoreCase))
            {
                if (inTarget || token.Length >= 512) malformed = true;
                inTarget = true;
                targetStart = token.Length;
                if (token.Length < 512) token.Append(c);
                continue;
            }
            if (inTarget && c == '>')
            {
                inTarget = false;
                string targetTag = token.ToString()[Math.Min(targetStart + 1, token.Length)..].Trim();
                if (Thought(targetTag) is { } nested)
                {
                    malformed = true;
                    thoughts.Push(nested);
                    closing = default;
                    token.Clear();
                    continue;
                }
            }
            if (c == '<' || thoughts.Count == 0 && c == '[' && closing == 0)
            {
                if (closing != 0) malformed = true;
                brackets = 0;
                inTarget = false;
                closing = c == '<' ? '>' : ']';
                token.Clear();
                continue;
            }
            if (closing != 0)
            {
                if (c == closing && brackets == 0)
                {
                    if (inTarget) malformed = true;
                    inTarget = false;
                    var inner = token.ToString().Trim();
                    if (closing == '>')
                    {
                        if (Thought(inner) is { } thought)
                        {
                            if (inner.StartsWith('/'))
                            {
                                if (!thoughts.TryPop(out var opened) || opened != thought) malformed = true;
                            }
                            else if (!inner.EndsWith('/')) thoughts.Push(thought);
                        }
                        else if (thoughts.Count == 0 && !silent && visible.Length < 32768) visible.Append('<').Append(inner).Append('>');
                    }
                    else if (inner.Equals("SILENT", StringComparison.OrdinalIgnoreCase)) silent = true;
                    else if (inner.StartsWith("FEEL", StringComparison.OrdinalIgnoreCase))
                    {
                        if (cue != ResponseCue.None || !ParseTag(inner, out cue)) malformed = true;
                    }
                    else if (inner.StartsWith("VIBE", StringComparison.OrdinalIgnoreCase))
                    {
                        if (vibe != Atmosphere.None || !ParseTag(inner, out vibe)) malformed = true;
                    }
                    else if (inner.StartsWith("ACT", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = inner[3..].TrimStart();
                        if (!value.StartsWith(':') || ++actionCount > CompanionActions.MaxSteps) malformed = true;
                        else
                        {
                            var body = value[1..].Trim();
                            if (CompanionCommand.Parse(body) is { } a)
                            {
                                if (a.Target.Contains("[ACT", StringComparison.OrdinalIgnoreCase) ||
                                    a.Target.Contains("[FEEL", StringComparison.OrdinalIgnoreCase) ||
                                    a.Target.Contains("[VIBE", StringComparison.OrdinalIgnoreCase) ||
                                    a.Target.Contains("[SILENT", StringComparison.OrdinalIgnoreCase)) malformed = true;
                                actions.Add(a);
                            }
                            else if (body.Length is > 0 and <= 64 && char.IsAsciiLetter(body[0]) &&
                                body.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') &&
                                !CompanionCommand.Allowed(body.ToLowerInvariant())) unknown = true;
                            else malformed = true;
                        }
                    }
                    else
                    {
                        if (inner.Contains(':') || inner.StartsWith("SILENT", StringComparison.OrdinalIgnoreCase)) malformed = true;
                        if (!silent && visible.Length < 32768) visible.Append('[').Append(inner).Append(']');
                    }
                    closing = default;
                    token.Clear();
                }
                else
                {
                    if (c == ']' && brackets > 0) brackets--;
                    if (token.Length < 512) token.Append(c);
                    else malformed = true;
                }
                continue;
            }
            if (!silent && thoughts.Count == 0 && visible.Length < 32768)
            {
                if (actionCount > 0 && !char.IsWhiteSpace(c)) textAfterAction = true;
                visible.Append(c);
            }
        }
    }
    static bool ParseTag<T>(string tag, out T value) where T : struct, Enum
    {
        value = default;
        return tag.Length > 5 && tag[4] == ':' && Enum.TryParse(tag[5..], true, out value) &&
            Enum.IsDefined(value) && !value.Equals(default(T)) && value.ToString().Equals(tag[5..], StringComparison.OrdinalIgnoreCase);
    }

    public CompanionReply Finish() => unknown
        ? new(VisibleText, []) { ActionsDiscarded = true }
        : new(VisibleText, actions.ToArray(), cue, vibe);

    // The transport can stream fragments. Only a complete, bounded turn is presentable.
    public CompanionReply FinishValidated(string key = "")
    {
        string raw = visible.ToString().Trim();
        if (SharingPolicy.Confidential(raw, key)) throw new PrivateContentException();
        if (malformed || closing != 0 || thoughts.Count != 0 || brackets != 0 ||
            unknown && (textAfterAction || raw.IndexOfAny(['[', ']', '<', '>']) >= 0) ||
            raw.Length > 4096 || raw.StartsWith('{') || raw.StartsWith('[') || raw.Contains("```") ||
            raw.Contains("{\"") || raw.Contains("Traceback (most recent call") || raw.Contains("System.Exception:") ||
            silent && (cue != ResponseCue.None || vibe != Atmosphere.None && !(vibe == Atmosphere.Focus && actionCount == 0)) ||
            raw.Contains("[ACT", StringComparison.OrdinalIgnoreCase) || raw.Contains("[VIBE", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("[FEEL", StringComparison.OrdinalIgnoreCase) || raw.Any(c => char.IsControl(c) && !char.IsWhiteSpace(c)) ||
            (!silent && raw.Length == 0 && actionCount == 0))
            throw new InvalidDataException();
        return Finish();
    }
}

public sealed record ChatLine(string Role, string Text);
public sealed class ChatMemory
{
    readonly List<ChatLine> lines = [];
    public void Clear() => lines.Clear();
    public void Trim(int capacity)
    {
        int n = lines.Count - Math.Clamp(capacity, 0, 50);
        if (n > 0) lines.RemoveRange(0, n);
    }
    public ChatLine[] Snapshot(int capacity) { Trim(capacity); return lines.ToArray(); }
    public void Commit(int capacity, string? user, CompanionReply reply)
    {
        if (!string.IsNullOrWhiteSpace(user)) lines.Add(new("user", user));
        if (!reply.Silent) lines.Add(new("assistant", reply.Text));
        Trim(capacity);
    }
}
