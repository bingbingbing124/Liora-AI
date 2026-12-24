using System;
using System.Collections.Generic;
using DesktopPet.Core.Ai;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Godot;
using static DesktopPet.Companion.Ui;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Companion;

internal sealed class HistoryPanel
{
    const int Width = 314, MaxHeight = 300;
    static readonly Color Back = new("161224", .80f);
    readonly Window window;
    readonly BubbleWindow pointer = new();
    readonly float dpi;
    readonly Control surface = new(), clip = new() { ClipContents = true }, list = new(), scrollMask = new();
    readonly Label empty = Text("暂无聊天记录", 14, new Color("ddd6ee"));
    readonly Label latest = Text("新消息 ↓", 13, Colors.White);
    readonly HistoryScroll scroll = new();
    readonly Queue<(long Id, Control Row)> rows = new();
    long lastId;
    float height, contentHeight;
    public Point Size => new(window.Size.X, window.Size.Y);

    public HistoryPanel(Node owner, Theme theme, float dpi)
    {
        this.dpi = dpi;
        window = Native(owner, "Liora · 聊天记录", new(1, 1), theme, true, true);
        window.ContentScaleFactor = dpi;
        Fill(window, surface);
        var background = Box(Back, 17);
        surface.Draw += () => surface.DrawStyleBox(background, new(Vector2.Zero, surface.Size));
        surface.AddChild(clip);
        clip.AddChild(list);
        clip.AddChild(scrollMask);
        scrollMask.Draw += () =>
        {
            if (scroll.Offset > 0)
                for (int i = 0; i < 24; i++)
                    scrollMask.DrawRect(new(0, i, clip.Size.X, 1), new Color(Back, 1 - i / 24f));
            if (scroll.Maximum <= 0) return;
            float length = Math.Max(18, clip.Size.Y * clip.Size.Y / contentHeight);
            float top = (clip.Size.Y - length) * scroll.Offset / scroll.Maximum;
            scrollMask.DrawRect(new(clip.Size.X - 3, top, 2, length), new Color("c1b1ea", .60f));
        };
        surface.AddChild(empty);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        surface.AddChild(latest);
        latest.HorizontalAlignment = HorizontalAlignment.Center;
        latest.VerticalAlignment = VerticalAlignment.Center;
        latest.AddThemeStyleboxOverride("normal", Box(new Color("6c4cd6"), 13, 8, 2));
    }

    void Append(HistoryMessage entry, string nickname)
    {
        var row = new Control { Position = new(0, contentHeight) };
        list.AddChild(row);
        bool user = entry.Role == HistoryRole.User;
        var name = Text(user ? "你" : nickname, 13, new Color(user ? "c6aaff" : "95deee"));
        var time = Text(entry.Timestamp.ToString("HH:mm"), 11, new Color("beb5d1"));
        var body = Text(entry.Text, 15, new Color("faf7ff"));
        row.AddChild(name);
        row.AddChild(time);
        row.AddChild(body);
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.Size = new(47, 18);
        time.Position = new(0, 18);
        body.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        body.AddThemeConstantOverride("line_spacing", 2);
        body.Position = new(51, 0);
        body.Size = new(Width - 88, 1);
        int lines = body.GetLineCount();
        body.Size = new(body.Size.X, (body.GetLineHeight() + 2) * lines);
        row.Size = new(Width - 30, Math.Max(36, body.Size.Y) + 10);
        rows.Enqueue((entry.Id, row));
        contentHeight += row.Size.Y;
        lastId = entry.Id;
    }

    // Measure rows only on open or append. Keep surviving controls when the queue wraps.
    public void Sync(ChatHistory history, float available, string nickname)
    {
        bool appended = lastId != history.LatestId;
        float removed = 0;
        if (appended)
        {
            while (rows.TryPeek(out var first) && first.Id < history.OldestId)
            {
                removed += first.Row.Size.Y;
                rows.Dequeue().Row.QueueFree();
            }
            if (removed > 0)
            {
                contentHeight -= removed;
                foreach (var row in rows) row.Row.Position -= Vector2.Down * removed;
            }
            foreach (var message in history.Entries)
                if (message.Id > lastId) Append(message, nickname);
        }

        float desired = Math.Min(Math.Clamp(contentHeight + 24, 76, MaxHeight), available);
        if (height == desired && !appended) return;
        if (height != desired)
        {
            height = desired;
            var extent = new Vector2(Width, height);
            window.Size = (Vector2I)(extent * dpi).Ceil();
            window.MousePassthroughPolygon = ChatBubble.RoundedOutline(extent, dpi, 17, 17);
            clip.Position = new(16, 7);
            scrollMask.Size = new(Width - 23, height - 14);
            latest.Size = new(92, 27);
            latest.Position = new((Width - latest.Size.X) / 2, height - 37);
            empty.Size = extent;
        }
        empty.Visible = rows.Count == 0;
        scroll.Layout(contentHeight + 10, height - 14, removed, appended);
        Refresh();
    }

    void Refresh()
    {
        list.Position = new(0, 8 - MathF.Round(scroll.Offset));
        // Clip the bottom edge instead of covering text or moving the reading anchor.
        clip.Size = new(Width - 23, height - (scroll.Unread ? 48 : 14));
        latest.Visible = scroll.Unread;
        scrollMask.QueueRedraw();
    }

    public bool Contains(Vector2I mouse) =>
        window.Visible && new Rect2I(window.Position, window.Size).HasPoint(mouse);

    public void Place(DesktopRect rect)
    {
        Vector2I position = new((int)rect.Left, (int)rect.Top);
        if (window.Position != position) window.Position = position;
        if (!window.Visible)
        {
            window.Show();
            pointer.Attach(window);
            scroll.ToLatest();
            Refresh();
        }
        if (pointer.Wheel != 0)
        {
            scroll.ScrollBy(-pointer.Wheel * 48);
            Refresh();
        }
        if (pointer.Click is { } click && latest.Visible && latest.GetRect().HasPoint((Vector2)click / dpi))
        {
            scroll.ToLatest();
            Refresh();
        }
        pointer.Reset();
    }

    public void Hide()
    {
        window.Hide();
        pointer.Reset();
        while (rows.TryDequeue(out var row)) row.Row.QueueFree();
        lastId = 0;
        height = contentHeight = 0;
        scroll.ToLatest();
    }
}
