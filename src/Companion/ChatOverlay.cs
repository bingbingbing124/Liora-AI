using System;
using System.Globalization;
using System.Text;
using DesktopPet.Core.Ai;
using DesktopPet.World;
using Godot;
using static DesktopPet.Companion.Ui;
using Point = System.Numerics.Vector2;

namespace DesktopPet.Companion;

internal sealed class ChatOverlay
{
    readonly Window editor;
    readonly LineEdit field = Grow(new LineEdit { PlaceholderText = "想和我说什么？", MaxLength = 4096 });
    readonly Action<string> send;
    readonly BubbleVoice voice;
    readonly float dpi;
    readonly ChatBubble activeReply, activePrompt;
    readonly ChatHistory history = new();
    readonly Lazy<HistoryPanel> panel;
    bool isHistoryOpen;
    BubblePlacementState placement;
    float age, promptAge, replyAge, delay, bounce;
    bool waiting, automaticBubble, requestInput, lostFocus;
    int offset, characters;
    string target = "";
#if DEBUG
    internal int ReviewCount => history.Entries.Count;
#endif
    public string Nickname { get; set; } = Persona.DefaultNickname;
    public bool Editing => editor.Visible;
    public bool FullyShown(string text) => target == text && !Revealing && activeReply.Shown &&
        activeReply.Line.Text == text;
    public event Action? CancelRequested;
    public bool Revealing => target.Length > 0 && (offset < target.Length || delay > 0);
    public bool Visible => Editing || waiting || target != "" || requestInput;
    public bool Animating => requestInput || Editing || waiting || Revealing ||
        target != "" && (replyAge < .2f || age >= 9.7f);
    public ChatOverlay(Node owner, Theme style, float dpi, Action<string> send)
    {
        this.dpi = dpi;
        this.send = send;
        voice = new(owner);
        panel = new(() => new HistoryPanel(owner, style, dpi));
        activeReply = new(owner, style, dpi, prompt: false);
        activePrompt = new(owner, style, dpi, prompt: true);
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
                CloseHistory();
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
        send(value);
    }

    public void Invite()
    {
        if (!Editing && !waiting && target == "") ShowNotice("点这里，跟我说句话吧。", Nickname);
    }

    public void CloseHistory()
    {
        if (!isHistoryOpen) return;
        isHistoryOpen = false;
        panel.Value.Hide();
        activeReply.HighlightHistory(false);
    }

    void Dismiss()
    {
        CloseHistory();
        activeReply.Hide();
        activeReply.SetReply(Nickname, false);
        activePrompt.SetPrompt("");
        target = "";
        placement = default;
        waiting = automaticBubble = false;
        age = delay = bounce = 0;
        voice.Stop();
    }

    public void Clear(bool forgetHistory = true)
    {
        Dismiss();
        if (forgetHistory) history.Clear();
        field.Clear();
        editor.Hide();
        requestInput = false;
    }

    // Start only after the existing session accepts the send and cancels its predecessor.
    public void WaitForReply(string text, bool reviewable = true)
    {
        var clean = new ReplyFilter();
        clean.Feed(text);
        string prompt = clean.VisibleText;
        activePrompt.SetPrompt(prompt);
        if (reviewable) history.Add(HistoryRole.User, prompt, DateTimeOffset.Now);
        activeReply.SetReply(Nickname, true);
        target = "";
        automaticBubble = false;
        waiting = true;
        age = promptAge = bounce = delay = 0;
        activeReply.FitReply();
    }

    public void CancelWait()
    {
        if (waiting) Dismiss();
    }

    public void ShowNotice(string text, string title)
    {
        activePrompt.SetPrompt("");
        activeReply.SetReply(title, false);
        activeReply.Line.Text = target = text;
        activeReply.FitReply();
        offset = text.Length;
        waiting = automaticBubble = false;
        age = delay = bounce = 0;
        replyAge = .2f;
    }

    public void SilenceAutomatic()
    {
        if (automaticBubble) Dismiss();
    }

    // Only validated, complete messages reach the overlay. Reveal remains local.
    public void Receive(string text, bool automatic, bool reviewable = true)
    {
        if (text == "") { CancelWait(); return; }
        if (reviewable) history.Add(HistoryRole.Liora, text, DateTimeOffset.Now);
        if (automatic || !waiting) activePrompt.SetPrompt("");
        activeReply.SetReply(Nickname, false);
        waiting = false;
        automaticBubble = automatic;
        target = text;
        offset = characters = 0;
        age = replyAge = delay = bounce = 0;
    }

    public void StopAudio() => voice.Stop();
    public void CancelPlayback()
    {
        voice.Stop();
        if (!Revealing) return;
        target = activeReply.Line.Text;
        if (target == "") { Dismiss(); return; }
        offset = target.Length;
        delay = bounce = 0;
        activeReply.Settle();
    }

    void Reveal(float dt, AiSettings settings)
    {
        delay -= dt;
        bounce -= dt;
        replyAge += dt;
        activeReply.Line.Modulate = new Color(1, 1, 1, Mathf.SmoothStep(0, .14f, replyAge));
        if (offset < target.Length && delay <= 0)
        {
            string glyph = StringInfo.GetNextTextElement(target, offset);
            offset += glyph.Length;
            activeReply.Settle();
            activeReply.Line.Text = target[..offset];
            activeReply.FitReply();
            activeReply.Pop(glyph, characters);
            foreach (var rune in glyph.EnumerateRunes()) characters++;
            bool question = glyph is "?" or "？";
            bool punctuation = char.IsPunctuation(glyph, 0);
            if (!punctuation || question) voice.Chirp(glyph, question, settings);
            delay = punctuation ? .19f : .062f;
            bounce = .063f;
        }
        activeReply.AnimateGlyph(bounce);
    }

    public void Update(float dt, AiSettings settings, DesktopRect work, DesktopRect body, float headX, bool outsidePress, Vector2I mouse, bool escape = false)
    {
        bool toggle = activeReply.HistoryClicked;
        bool clicked = !toggle && (activeReply.Clicked || activePrompt.Clicked);
        bool outside = outsidePress && isHistoryOpen && !activeReply.Hovered(mouse) && !panel.Value.Contains(mouse);
        if (escape || clicked || outside || isHistoryOpen && toggle)
            CloseHistory();
        else if (!isHistoryOpen && (toggle || activeReply.WheelUp || activePrompt.WheelUp))
        {
            isHistoryOpen = true;
            activeReply.HighlightHistory(true);
        }
        if (clicked) requestInput = settings.Ready;
        if (Editing && (lostFocus || outsidePress && !new Rect2I(editor.Position, editor.Size).HasPoint(mouse)))
            editor.Hide();
        lostFocus = false;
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

        if (!waiting && target == "") return;
        if (!waiting) Reveal(dt, settings);
        promptAge += dt;
        bool hovered = activeReply.Hovered(mouse) || activePrompt.Hovered(mouse);
        // Hover restores full opacity even if the cursor enters during the short exit.
        if (hovered || isHistoryOpen) age = Math.Min(age, 9.7f);
        else if (!waiting && !Revealing) age += dt;
        if (age >= 10) { Dismiss(); return; }

        var upper = activePrompt.Line.Text == "" ? Point.Zero : activePrompt.Size;
        if (isHistoryOpen)
        {
            float room = BubbleLayout.HistoryRoom(work, body, activeReply.Size, input, gap, dpi);
            panel.Value.Sync(history, room, Nickname);
            upper = panel.Value.Size;
        }
        var layout = BubbleLayout.Dialogue(work, body, headX, activeReply.Size,
            upper, gap, input, activeReply.Rect, dt, placement);
        if (isHistoryOpen && layout.Prompt == null) CloseHistory();
        placement = layout.State;
        float exit = Mathf.SmoothStep(9.7f, 10, age);
        float enter = Mathf.SmoothStep(0, .2f, promptAge);
        float top = layout.Prompt?.Top ?? layout.Reply?.Top ?? work.Top;
        float limit = work.Top;
        if (layout.Reply is { } reply)
        {
            if (reply.Left < body.Right && reply.Right > body.Left && top >= body.Bottom)
                limit = Math.Max(limit, body.Bottom);
            if (input is { } box && reply.Left < box.Right && reply.Right > box.Left && top >= box.Bottom)
                limit = Math.Max(limit, box.Bottom);
        }
        float shift = -Math.Min(top - limit, 6 * dpi * exit);
        activeReply.Place(layout.Reply, headX, 1 - exit, shift, dt);
        if (isHistoryOpen && layout.Prompt is { } areaAbove)
        {
            activePrompt.Hide();
            float inset = MathF.Round((activeReply.Size.X - areaAbove.X.Length) / 2);
            panel.Value.Place(areaAbove with { Left = areaAbove.Left - inset, Right = areaAbove.Right - inset });
        }
        else activePrompt.Place(layout.Prompt, headX, enter * (1 - exit), shift + 6 * dpi * (1 - enter), dt);
    }
}
