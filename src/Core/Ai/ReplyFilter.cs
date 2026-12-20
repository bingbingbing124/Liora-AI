using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DesktopPet.Core.Ai;

public sealed record CompanionCommand(string Name, string Target = "")
{
    public static readonly string[] Names =
    [
        "walk","light_jog","fast_run","sit","sleep","wake_up","fly_to_active_window","fly_to_window",
        "return_taskbar","climb_window","peek_window","exit_peek","push_window","pounce_cursor",
        "swing_cursor","tug_cursor","tilt_head","edge_look_down","happy_tail"
    ];
    public static CompanionCommand? Parse(string body)
    {
        var pair = body.Split(':', 2, StringSplitOptions.TrimEntries);
        var name = pair[0].ToLowerInvariant();
        if (name == "fly_to_window") return pair.Length == 2 && pair[1].Length is > 0 and <= 128 ? new(name, pair[1]) : null;
        return pair.Length == 1 && Names.Contains(name) ? new(name) : null;
    }
}

public sealed record CompanionReply(string Text, CompanionCommand[] Actions)
{
    public bool Silent => Text.Length == 0;
}

public sealed class ReplyFilter(int limit = 0)
{
    readonly StringBuilder visible = new(), token = new();
    readonly List<CompanionCommand> actions = [];
    int depth, brackets;
    bool silent, inTarget;
    int targetStart;
    static bool IsThought(string inner)
    {
        var name = inner.TrimStart('/').TrimStart().Split(new[] { ' ', '\t', '\n', '\r', '/' }, 2)[0].ToLowerInvariant();
        return name is "think" or "thinking" or "reasoning_content" or "reasoning";
    }
    char closing;
    public bool HasContent => visible.Length > 0 || silent || actions.Count > 0;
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
        foreach (var c in fragment)
        {
            if (closing == ']' && c == '[')
            {
                if (token.ToString().TrimStart().StartsWith("ACT", StringComparison.OrdinalIgnoreCase)) brackets++;
                else { token.Clear(); continue; }
            }
            // Window keywords may contain angle brackets. A nested reasoning
            // delimiter still overrides an action, so it cannot expose a thought.
            if (closing == ']' && c == '<' && token.ToString().TrimStart().StartsWith("ACT", StringComparison.OrdinalIgnoreCase))
            {
                inTarget = true;
                targetStart = token.Length;
                if (token.Length < 512) token.Append(c);
                continue;
            }
            if (inTarget && c == '>')
            {
                inTarget = false;
                string targetTag = token.ToString()[Math.Min(targetStart + 1, token.Length)..].Trim();
                if (IsThought(targetTag))
                {
                    depth++;
                    closing = default;
                    token.Clear();
                    continue;
                }
            }
            if (c == '<' || depth == 0 && c == '[' && closing == 0)
            {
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
                    inTarget = false;
                    var inner = token.ToString().Trim();
                    if (closing == '>')
                    {
                        if (IsThought(inner))
                        {
                            if (inner.StartsWith('/')) depth = Math.Max(0, depth - 1);
                            else if (!inner.EndsWith('/')) depth++;
                        }
                        else if (depth == 0 && !silent && visible.Length < 32768) visible.Append('<').Append(inner).Append('>');
                    }
                    else if (inner.Equals("SILENT", StringComparison.OrdinalIgnoreCase)) silent = true;
                    else if (inner.StartsWith("ACT", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = inner[3..].TrimStart();
                        if (value.StartsWith(':') && actions.Count < 8 && CompanionCommand.Parse(value[1..]) is { } a) actions.Add(a);
                    }
                    else if (!silent && visible.Length < 32768) visible.Append('[').Append(inner).Append(']');
                    closing = default;
                    token.Clear();
                }
                else
                {
                    if (c == ']' && brackets > 0) brackets--;
                    if (token.Length < 512) token.Append(c);
                }
                continue;
            }
            if (!silent && depth == 0 && visible.Length < 32768) visible.Append(c);
        }
    }
    public CompanionReply Finish() => new(VisibleText, actions.ToArray());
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
