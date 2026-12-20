using System;
using Godot;

namespace DesktopPet.Companion;

internal static class Ui
{
    public static readonly Color Ink = new("392f52"), Subtle = new("685e80"), Plum = new("6a4cb2");
    public static readonly Color Paper = new("fbf9ff"), Mist = new("eee9f8");
    public static StyleBoxFlat Box(Color fill, int radius = 9, int x = 12, int y = 8, Color? stroke = null)
    {
        var b = new StyleBoxFlat { BgColor = fill, BorderColor = stroke ?? fill, AntiAliasing = true };
        b.SetCornerRadiusAll(radius);
        b.SetBorderWidthAll(stroke == null ? 0 : 1);
        b.ContentMarginLeft = b.ContentMarginRight = x;
        b.ContentMarginTop = b.ContentMarginBottom = y;
        return b;
    }
    public static Theme Style()
    {
        var t = new Theme { DefaultFont = new SystemFont { FontNames = ["Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI"] }, DefaultFontSize = 15 };
        foreach (string type in new[] { "Button", "OptionButton", "Label", "CheckBox", "LineEdit", "TextEdit", "PopupMenu" })
        {
            foreach (string key in new[] { "font_color", "font_focus_color", "font_pressed_color", "font_hover_color", "font_hover_pressed_color" })
                t.SetColor(key, type, Ink);
            t.SetColor("font_disabled_color", type, Subtle);
            t.SetColor("caret_color", type, Plum);
            t.SetColor("font_placeholder_color", type, Subtle);
            t.SetColor("selection_color", type, new Color("c7b5f5"));
            if (type is "Button" or "OptionButton" or "LineEdit" or "TextEdit")
            {
                var fill = type == "Button" ? Mist : Colors.White;
                t.SetStylebox("normal", type, Box(fill, stroke: new Color("ded6ed")));
                t.SetStylebox("focus", type, Box(Colors.Transparent, stroke: Plum));
                t.SetStylebox("hover", type, Box(new Color("e2daf7")));
                t.SetStylebox("pressed", type, Box(new Color("d4c5ff")));
                t.SetStylebox("read_only", type, Box(Mist));
            }
        }
        t.SetStylebox("panel", "PopupMenu", Box(Paper));
        t.SetStylebox("hover", "PopupMenu", Box(Mist));
        t.SetConstant("separation", "VBoxContainer", 11);
        t.SetConstant("separation", "HBoxContainer", 9);
        return t;
    }
    public static T Grow<T>(T c) where T : Control { c.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; return c; }
    public static Label Text(string value, int px = 15, Color? color = null)
    {
        var label = new Label { Text = value };
        label.AddThemeColorOverride("font_color", color ?? Ink);
        label.AddThemeFontSizeOverride("font_size", px);
        return label;
    }
    public static Label Hint(string value)
    {
        var h = Text(value, 13, Subtle);
        h.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return h;
    }
    public static Button Button(string text, Action go, bool primary = false)
    {
        var b = new Button { Text = text };
        if (primary)
        {
            foreach (string type in new[] { "normal", "pressed", "hover" })
                b.AddThemeStyleboxOverride(type, Box(type == "normal" ? Plum : new Color("53359a")));
            foreach (string key in new[] { "font_color", "font_pressed_color", "font_hover_color", "font_focus_color" })
                b.AddThemeColorOverride(key, Colors.White);
        }
        b.Pressed += go;
        return b;
    }
    public static HBoxContainer Row(params Control[] children)
    {
        var row = new HBoxContainer();
        foreach (var c in children) row.AddChild(c);
        return row;
    }
    public static void Fill(Window window, Control root)
    {
        window.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }
    public static Window Native(Node parent, string title, Vector2I size, Theme theme, bool floating = false, bool passive = false)
    {
        var w = new Window
        {
            Title = title, Visible = false, ForceNative = true, Transient = false, Exclusive = false, Unfocusable = passive,
            Borderless = floating, AlwaysOnTop = floating, Transparent = floating, TransparentBg = floating,
            Unresizable = true, Size = size, Theme = theme, WrapControls = false, InitialPosition = Window.WindowInitialPosition.Absolute
        };
        parent.AddChild(w);
        w.CloseRequested += w.Hide;
        return w;
    }
    public static void Center(Window window, int width, int height, float dpi)
    {
        int screen = DisplayServer.GetScreenFromRect(new Rect2I(DisplayServer.MouseGetPosition(), Vector2I.One));
        var area = DisplayServer.ScreenGetUsableRect(screen);
        float scale = MathF.Min(dpi, MathF.Min((area.Size.X - 36f) / width, (area.Size.Y - 78f) / height));
        scale = MathF.Max(.65f, scale);
        window.ContentScaleFactor = scale;
        window.Size = new((int)MathF.Ceiling(width * scale), (int)MathF.Ceiling(height * scale));
        window.Position = area.Position + (area.Size - window.Size) / 2;
        window.Show();
        window.GrabFocus();
    }
}
