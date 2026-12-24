using System;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Godot;
using static DesktopPet.Companion.Ui;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Companion;

// The two passive native windows keep their roles for their entire lifetime.
internal sealed class ChatBubble
{
    const int Padding = 18, Top = 9, Bottom = 24, Width = 314;
    static readonly Color Accent = new("7b5ce6"), Body = new("241f31");
    readonly bool prompt;
    readonly float dpi;
    readonly StyleBoxFlat style;
    readonly Control surface = new();
    readonly Label? caption, glyph, history;
    readonly BubbleWindow click = new();
    readonly Window window;
    readonly Vector2[] triangle = new Vector2[3];
    public readonly Label Line;
    Rect2 panel;
    float phase, tail;
    bool thinking;
    public DesktopRect? Rect { get; private set; }
    public Point Size => new(window.Size.X, window.Size.Y);
    public bool Shown => window.Visible && surface.Modulate.A > .9f;
    public bool Clicked => click.Click != null;
    public bool WheelUp => click.Wheel > 0;
    public bool HistoryClicked => history != null && click.Click is { } p &&
        history.GetGlobalRect().GrowIndividual(5, 4, 5, 4).HasPoint((Vector2)p / dpi);

    public void HighlightHistory(bool open) =>
        history?.AddThemeColorOverride("font_color", open ? Accent : new Color("756c8c"));

    public ChatBubble(Node owner, Theme theme, float dpi, bool prompt)
    {
        this.dpi = dpi;
        this.prompt = prompt;
        window = Native(owner, "Liora", new(1, 1), theme, true, true);
        window.ContentScaleFactor = dpi;
        Fill(window, surface);
        surface.Draw += Paint;
        Line = Text("", 17, prompt ? Colors.White : Body);
        surface.AddChild(Line);
        if (prompt)
        {
            style = Box(new Color("6c4cd6", .88f), 17);
            style.CornerRadiusBottomRight = 4;
            Line.ClipText = true;
            Line.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            Line.VerticalAlignment = VerticalAlignment.Center;
            return;
        }

        style = Box(new Color("f7f5fc", .97f), 18, stroke: new Color("9376e0", .28f));
        style.ShadowColor = new Color("120c26", .26f);
        style.ShadowSize = 18;
        style.ShadowOffset = new(0, 6);
        caption = Text("", 13, Accent);
        caption.ClipText = true;
        caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        glyph = Text("", 17, Body);
        history = Text("记录", 13, new Color("756c8c"));
        var header = Row(Grow(caption), history, Text("回复 ›", 13, new Color("756c8c")));
        header.AddThemeConstantOverride("separation", 14);
        header.Position = new(Padding + 31, Top + 9);
        header.Size = new(Width - 49, 19);
        surface.AddChild(header);
        Line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Line.MaxLinesVisible = 3;
        Line.AddThemeConstantOverride("line_spacing", 0);
        Line.VisibleCharactersBehavior = TextServer.VisibleCharactersBehavior.CharsAfterShaping;
        Line.AddChild(glyph);
        glyph.Hide();
        FitReply();
    }

    public void SetPrompt(string text)
    {
        Line.Text = text.ReplaceLineEndings(" ");
        if (text == "") { Hide(); return; }
        float measured = Line.GetThemeFont("font").GetStringSize(Line.Text, fontSize: 17).X;
        float width = Math.Clamp(MathF.Ceiling(measured) + 30, 48, 250);
        Resize(new(0, 0, width, 40), new(width, 40));
        Line.Position = new(15, 0);
        Line.Size = new(width - 30, 40);
    }

    public void SetReply(string title, bool waiting)
    {
        if (caption == null || glyph == null) return;
        caption.Text = title;
        thinking = waiting;
        Line.LinesSkipped = 0;
        Line.Text = glyph.Text = "";
        Line.Modulate = Colors.White;
        Settle();
    }

    public void FitReply()
    {
        Line.Position = new(Padding + 18, Top + 31);
        if (Line.Size.X != Width - 36) Line.Size = new(Width - 36, 23);
        int count = Line.GetLineCount();
        Line.LinesSkipped = Math.Max(0, count - 3);
        int height = 43 + Math.Clamp(count, 1, 3) * 24;
        if (Line.Size.Y != height - 40) Line.Size = new(Width - 36, height - 40);
        Resize(new(Padding, Top, Width, height), new(Width + 2 * Padding, Top + height + Bottom));
    }

    void Resize(Rect2 rect, Vector2 extent)
    {
        if (panel == rect) return;
        panel = rect;
        window.Size = (Vector2I)(extent * dpi).Ceil();
        // On Windows this polygon clips the drawing too. Allow room for the reply shadow.
        window.MousePassthroughPolygon = RoundedOutline(extent, dpi, prompt ? 17 : 32, prompt ? 4 : 32);
    }

    internal static Vector2[] RoundedOutline(Vector2 extent, float dpi, float radius, float bottomRight)
    {
        Vector2[] outline = new Vector2[4 * 13];
        for (int i = 0; i < 4; i++)
        {
            float r = i == 2 ? bottomRight : radius;
            Vector2 center = new(i is 0 or 3 ? r : extent.X - r, i < 2 ? r : extent.Y - r);
            for (int j = 0; j <= 12; j++)
            {
                float angle = MathF.PI + (i + j / 12f) * MathF.PI / 2;
                outline[i * 13 + j] = (center + Vector2.FromAngle(angle) * r) * dpi;
            }
        }
        return outline;
    }

    void Paint()
    {
        surface.DrawStyleBox(style, panel);
        if (prompt) return;
        Vector2 basePoint = new(tail, panel.End.Y - 1);
        triangle[0] = basePoint + new Vector2(-10, 0);
        triangle[1] = basePoint + new Vector2(0, 11);
        triangle[2] = basePoint + new Vector2(10, 0);
        surface.DrawColoredPolygon(triangle, style.BgColor);
        surface.DrawPolyline(triangle, style.BorderColor, 1, true);
        float breath = .5f + .5f * MathF.Sin(phase * 2.6f);
        surface.DrawCircle(new(Padding + 21, Top + 19), 3 + breath * .6f, new Color(Accent, .65f + .35f * breath), true, -1, true);
        if (!thinking) return;
        for (int i = 0; i < 3; i++)
        {
            float lift = MathF.Max(0, MathF.Sin(phase * 7 - i * .8f));
            surface.DrawCircle(new(Padding + 21 + i * 10, Top + 45 - 4 * lift), 2.4f,
                new Color(Accent, .5f + .5f * lift), true, -1, true);
        }
    }

    public void Place(DesktopRect? rect, float headX, float opacity, float shiftY, float dt)
    {
        if (rect is not { } area) { Hide(); return; }
        Rect = area;
        Vector2I pos = new((int)area.Left, (int)MathF.Round(area.Top + shiftY));
        if (window.Position != pos) window.Position = pos;
        surface.Modulate = new Color(1, 1, 1, opacity);
        if (!prompt)
        {
            phase += dt;
            tail = Math.Clamp((headX - pos.X) / dpi, panel.Position.X + 30, panel.End.X - 30);
            surface.QueueRedraw();
        }
        if (!window.Visible)
        {
            window.Show();
            click.Attach(window);
        }
        click.Reset();
    }

    public bool Hovered(Vector2I mouse)
    {
        if (!window.Visible) return false;
        Vector2 p = (Vector2)(mouse - window.Position) / dpi;
        return panel.HasPoint(p) || !prompt && p.Y >= panel.End.Y &&
            MathF.Abs(p.X - tail) + p.Y - panel.End.Y <= 10;
    }

    public void Hide()
    {
        if (window.Visible) window.Hide();
        click.Reset();
        Rect = null;
    }

    public void Settle()
    {
        Line.VisibleCharacters = -1;
        glyph?.Hide();
    }

    public void Pop(string text, int index)
    {
        var bounds = Line.GetCharacterBounds(index);
        if (glyph == null || !bounds.HasArea() || string.IsNullOrWhiteSpace(text)) return;
        Line.VisibleCharacters = index;
        glyph.Text = text;
        glyph.ResetSize();
        glyph.PivotOffset = bounds.Size * .5f;
        glyph.Show();
    }

    public void AnimateGlyph(float remaining)
    {
        if (remaining <= 0) { Settle(); return; }
        if (glyph == null || !glyph.Visible) return;
        float pop = MathF.Sin(MathF.PI * remaining / .063f);
        glyph.Scale = Vector2.One * (1 + .15f * pop);
        glyph.Position = Line.GetCharacterBounds(Line.VisibleCharacters).Position - Vector2.Down * (3 * pop);
    }
}
