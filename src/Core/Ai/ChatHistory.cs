using System;
using System.Collections.Generic;

namespace DesktopPet.Core.Ai;

public enum HistoryRole { User, Liora }

public readonly record struct HistoryMessage(long Id, HistoryRole Role, string Text, DateTimeOffset Timestamp);

// Display only. This queue has no connection to the provider's context budget.
public sealed class ChatHistory
{
    public const int MAX_HISTORY = 20;
    readonly Queue<HistoryMessage> entries = new(MAX_HISTORY);
    long nextId;
    public IReadOnlyCollection<HistoryMessage> Entries => entries;
    public long OldestId => entries.TryPeek(out var first) ? first.Id : 0;
    public long LatestId => entries.Count == 0 ? 0 : nextId;

    public void Add(HistoryRole role, string text, DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (entries.Count == MAX_HISTORY) entries.Dequeue();
        entries.Enqueue(new(++nextId, role, text, timestamp));
    }

    public void Clear() => entries.Clear();
}

// Logical pixels from the top. Removing the oldest row shifts every surviving row up.
public sealed class HistoryScroll
{
    public float Offset { get; private set; }
    public float Maximum { get; private set; }
    public bool Unread { get; private set; }
    public void Layout(float content, float viewport, float removed, bool appended)
    {
        bool following = Maximum - Offset <= 1;
        Maximum = Math.Max(0, content - viewport);
        if (following) ToLatest();
        else
        {
            Unread |= appended;
            ScrollBy(-removed);
        }
    }

    public void ScrollBy(float pixels)
    {
        Offset = Math.Clamp(Offset + pixels, 0, Maximum);
        if (Maximum - Offset <= 1) Unread = false;
    }

    public void ToLatest()
    {
        Offset = Maximum;
        Unread = false;
    }
}
