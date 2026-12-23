using System;
using System.Globalization;
using System.Text;
using DesktopPet.Core.Ai;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Godot;
using static DesktopPet.Companion.Ui;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Companion;

internal sealed class ChatOverlay
{
    sealed class Bubble
    {
        public readonly Window Window;
        public readonly PanelContainer Surface = new();
        readonly StyleBoxFlat surfaceStyle = Box(new Color("fffaf0"), 39, 18, 10, new Color("dbceed"));
        public readonly Label Caption = Text("", 13, Plum), Line = Text("", 17);
        public readonly BubbleWindow Click = new();
        public readonly Label Glyph = Text("", 17);
        Vector2I hitRegionSize;
        public void Settle()
        {
            Line.VisibleCharacters = -1;
            Glyph.Hide();
        }
        public DesktopRect? Rect;
        public Bubble(Node owner, Theme style, float dpi)
        {
            Window = Native(owner, "Liora", new((int)(314 * dpi), (int)(78 * dpi)), style, true, true);
            Window.ContentScaleFactor = dpi;
            Surface.AddThemeStyleboxOverride("panel", surfaceStyle);
            var stack = new VBoxContainer();
            stack.AddThemeConstantOverride("separation", 3);
            Surface.AddChild(stack);
            stack.AddChild(Row(Grow(Caption), Text("对话  ›", 13, Subtle)));
            Line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            Line.MaxLinesVisible = 3;
            Line.CustomMinimumSize = new Vector2(274, 22);
            Line.AddThemeConstantOverride("line_spacing", 0);
            Line.VisibleCharactersBehavior = TextServer.VisibleCharactersBehavior.CharsAfterShaping;
            stack.AddChild(Line);
            Line.AddChild(Glyph);
            Glyph.Hide();
            Fill(Window, Surface);
        }
        public void FitHeight()
        {
            int lines = Math.Clamp(Line.GetLineCount(), 1, 3);
            int logicalHeight = 47 + lines * 23;
            var size = new Vector2I((int)(314 * Window.ContentScaleFactor),
                (int)(logicalHeight * Window.ContentScaleFactor));
            if (Window.Size != size) Window.Size = size;
            surfaceStyle.SetCornerRadiusAll(logicalHeight / 2);
        }
        public void Place(DesktopRect? rect, float opacity, Point? position = null)
        {
            Rect = rect;
            if (rect == null) { Hide(); return; }
            FitHeight();
            var p = position ?? rect.Value.Min;
            var pos = new Vector2I((int)p.X, (int)p.Y);
            if (Window.Position != pos) Window.Position = pos;
            Surface.Modulate = new Color(1, 1, 1, opacity);
            if (!Window.Visible)
            {
                Window.Show();
                Click.Attach(Window);
                // Clip the native hit region as well as the drawn corners.
            }
            if (hitRegionSize != Window.Size)
            {
                hitRegionSize = Window.Size;
                float w = Window.Size.X, h = Window.Size.Y, r = h * .5f;
                Window.MousePassthroughPolygon = [new(r, 0), new(w-r, 0), new(w, r), new(w, h-r),
                    new(w-r,h), new(r,h), new(0,h-r), new(0,r)];
            }
        }
        public void Hide()
        {
            if (Window.Visible) Window.Hide();
            Click.Clicked = false;
            Rect = null;
        }
    }

    readonly Window editor;
    readonly LineEdit field = Grow(new LineEdit { PlaceholderText = "想和我说什么？", MaxLength = 4096 });
    readonly Action<string> send;
    readonly BubbleVoice voice;
    readonly float dpi;
    Bubble front, old;
    DesktopRect? start;
    float age, previousAge = 10, delay, bounce;
    bool complete, speaking, requestInput, lostFocus;
    int offset, characters;
    string target = "";
    bool automaticBubble;
    public bool Editing => editor.Visible;
    public bool FullyShown(string text) => target == text && !Revealing && front.Rect != null &&
        front.Window.Visible && front.Surface.Modulate.A > .9f && front.Line.Text == text;
    public event Action? CancelRequested;
    public bool Revealing => target.Length > 0 && (offset < target.Length || delay > 0);
    public bool Visible => Editing || target != "" || front.Rect != null || old.Rect != null || requestInput;
    public bool Animating => requestInput || Editing || target != "" && (age < .25f || offset < target.Length || age > 9) || previousAge < 4.6f;
    public ChatOverlay(Node owner, Theme style, float dpi, Action<string> send)
    {
        this.dpi = dpi;
        this.send = send;
        voice = new(owner);
        front = new(owner, style, dpi);
        old = new(owner, style, dpi);
        editor = Native(owner, "与 Liora 聊天", new((int)(314 * dpi), (int)(64 * dpi)), style, true);
        editor.ContentScaleFactor = dpi;
        var box = new PanelContainer();
        box.AddThemeStyleboxOverride("panel", Box(Paper, 19, 10, 10, new Color("dbceed")));
        box.AddChild(Row(field, Button("发送", Submit, true)));
        Fill(editor, box);
        field.TextSubmitted += _ => Submit();
        field.TextChanged += _ => CancelRequested?.Invoke();
        editor.FocusExited += () => lostFocus = true;
        editor.WindowInput += e =>
        {
            if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
            {
                lostFocus = true;
                CancelRequested?.Invoke();
            }
        };
    }

    void Submit()
    {
        string value = field.Text.Trim();
        if (value == "") return;
        field.Clear();
        editor.Hide();
        EndStream();
        var clean = new ReplyFilter();
        clean.Feed(value);
        if (clean.VisibleText != "" && !SharingPolicy.Confidential(value)) Begin(clean.VisibleText, "你", false);
        send(value);
    }
    public void Invite()
    {
        if (!Editing && target == "") Begin("点这里，跟我说句话吧。", "Liora", false);
    }
    public void Clear()
    {
        front.Hide();
        old.Hide();
        front.Line.Text = old.Line.Text = front.Glyph.Text = old.Glyph.Text = "";
        previousAge = 10;
        target = "";
        field.Clear();
        editor.Hide();
        voice.Stop();
        requestInput = false;
        speaking = false;
    }
    public void Begin(string text, string who, bool reply)
    {
        automaticBubble = false;
        if (front.Rect != null && front.Line.Text != "")
        {
            (old, front) = (front, old);
            if (old.Line.Size.X > 100) old.Line.LinesSkipped = Math.Max(0, old.Line.GetLineCount() - 3);
            old.Settle();
            start = old.Rect;
            previousAge = 0;
        }
        front.Caption.Text = who;
        front.Line.Text = reply ? "" : text;
        front.Line.LinesSkipped = 0;
        front.Settle();
        age = delay = bounce = 0;
        if (reply) delay = .16f;
        target = text;
        characters = 0;
        offset = reply ? 0 : text.Length;
        complete = !reply;
        speaking = reply;
    }
    public void SilenceAutomatic()
    {
        if (!automaticBubble) return;
        automaticBubble = speaking = false;
        target = "";
        front.Hide();
        voice.Stop();
    }
    public void Receive(string text, bool final, bool automatic = false)
    {
        if (text == "")
        {
            if (speaking) { front.Hide(); target = ""; speaking = false; voice.Stop(); }
            return;
        }
        if (!speaking) Begin(text, "Liora", true);
        automaticBubble = automatic;
        target = text;
        complete = final;
    }
    public void EndStream() { speaking = false; complete = true; }
    public void StopAudio() => voice.Stop();
    public void CancelPlayback()
    {
        voice.Stop();
        if (!Revealing) return;
        target = front.Line.Text;
        offset = target.Length;
        delay = bounce = 0;
        front.Settle();
        EndStream();
    }

    void Reveal(float dt, AiSettings settings)
    {
        delay -= dt;
        bounce -= dt;
        if (offset < target.Length && delay <= 0)
        {
            string glyph = StringInfo.GetNextTextElement(target, offset);
            offset += glyph.Length;
            front.Settle();
            front.Line.Text = target[..offset];
            if (front.Line.Size.X > 100)
                front.Line.LinesSkipped = Math.Max(0, front.Line.GetLineCount() - 3);
            var bounds = front.Line.GetCharacterBounds(characters);
            if (bounds.HasArea() && !string.IsNullOrWhiteSpace(glyph))
            {
                front.Line.VisibleCharacters = characters;
                front.Glyph.Text = glyph;
                front.Glyph.ResetSize();
                front.Glyph.Position = bounds.Position;
                front.Glyph.PivotOffset = bounds.Size * .5f;
                front.Glyph.Show();
            }
            foreach (var rune in glyph.EnumerateRunes()) characters++;
            bool question = glyph is "?" or "？";
            bool punctuation = char.IsPunctuation(glyph, 0);
            if (!punctuation || question) voice.Chirp(glyph, question, settings);
            delay = punctuation ? .19f : .062f;
            bounce = .063f;
        }
        if (complete && offset >= target.Length) age += dt;
        if (front.Line.Size.X > 100)
            front.Line.LinesSkipped = Math.Max(0, front.Line.GetLineCount() - 3);
        if (bounce <= 0) front.Settle();
        else if (front.Glyph.Visible)
        {
            float pop = MathF.Sin(MathF.PI * bounce / .063f);
            front.Glyph.Scale = Vector2.One * (1 + .15f * pop);
            front.Glyph.Position = front.Line.GetCharacterBounds(front.Line.VisibleCharacters).Position - Vector2.Down * (3 * pop);
        }
    }

    public void Update(float dt, AiSettings settings, DesktopRect work, DesktopRect body, bool outsidePress)
    {
        if (front.Click.Clicked || old.Click.Clicked)
        {
            front.Click.Clicked = old.Click.Clicked = false;
            requestInput = settings.Ready;
        }
        if (Editing && (lostFocus || outsidePress && !new Rect2I(editor.Position, editor.Size).HasPoint(DisplayServer.MouseGetPosition())))
            editor.Hide();
        lostFocus = false;
        previousAge += dt;
        float gap = 8 * dpi;
        Point SizeOf(Window window) => new(window.Size.X, window.Size.Y);
        DesktopRect? input = null;
        if (Editing || requestInput)
        {
            input = BubbleLayout.Place(work, body, SizeOf(editor), gap);
            if (input is { } area)
            {
                var pos = new Vector2I((int)area.Left, (int)area.Top);
                if (editor.Position != pos) editor.Position = pos;
                if (requestInput)
                {
                    requestInput = false;
                    editor.Show();
                    editor.GrabFocus();
                    field.GrabFocus();
                }
            }
            else editor.Hide();
        }
        if (target != "")
        {
            Reveal(dt, settings);
            if (age >= 10) { target = ""; voice.Stop(); }
        }
        front.FitHeight();
        var primary = target == "" ? null : BubbleLayout.Place(work, body, SizeOf(front.Window), gap, input);
        front.Place(primary, 1 - Mathf.SmoothStep(9, 10, age));
        if (previousAge < 4.6f && start is { } from && primary != null)
        {
            var previous = BubbleLayout.Place(work, body, SizeOf(old.Window), gap, primary, input);
            float opacity = (1 - .7f * Mathf.SmoothStep(0, .38f, previousAge)) * (1 - Mathf.SmoothStep(3.6f, 4.6f, previousAge));
            old.Place(previous, opacity, previous is { } dest ? BubbleLayout.Slide(from, dest, body, previousAge / .38f) : null);
        }
        else old.Hide();
    }
}
