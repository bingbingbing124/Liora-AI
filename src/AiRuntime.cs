using System;
using System.Linq;
using DesktopPet.Companion;
using DesktopPet.World;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

public partial class Main
{
    CompanionSession? ai;

    void StartCompanion()
    {
        try
        {
            ai = new CompanionSession(this, platform!, tray!, body, events, PhysicalState);
        }
        catch (Exception e) { DisableCompanion(e); }
    }
    void DisableCompanion(Exception exception)
    {
        ai?.Manual();
        ai?.Dispose();
        ai = null;
        GD.PushWarning($"AI 陪伴暂不可用，保留本地行动。{exception.GetType().Name}");
    }
    string PhysicalState() => $"姿态 {animation.State}，物理 {animation.Physics}，行动 {body.Mode}，习惯 {body.Habit}，" +
        $"互动 {body.Play}，抓取 {body.Grip.Part}，倒挂 {body.Inversion:F1}，探头 {body.PeekPhase}，" +
        $"脚下 {(body.Elevated ? "窗口" : body.Grounded ? "任务栏" : "无支撑")}，位置 ({body.Center.X:F0},{body.Center.Y:F0})，" +
        $"速度 ({body.Velocity.X:F0},{body.Velocity.Y:F0})，能量 {brain.Energy:P0}，" +
        $"允许窗口互动 {tray!.WindowsEnabled}，允许调皮 {tray.MischiefEnabled}，允许鼠标互动 {tray.InteractionEnabled}";
    void TickCompanion(double now, float dt, Point cursor)
    {
        if (ai == null) return;
        try
        {
            ai.Tick(now, dt, input);
            if (!ai.Running || touch.Pressed || pendingAction.HasValue) return;
            ai.Actions.Tick(now, body, input, tray!.WindowsEnabled, tray.InteractionEnabled, cursor,
                desktopCenter.Y - animation.Head.Y, intent => Perform(intent, cursor, true, aiRequest: true), animation.HappyTail);
        }
        catch (Exception e) { DisableCompanion(e); }
    }
    void PlaceCompanion(float dt)
    {
        if (ai?.OverlayVisible != true || snapshot == null || hull.Polygon.Length == 0) return;
        try
        {
            var work = snapshot.Monitors.MinBy(m => Point.DistanceSquared(body.Center * dpi,
                Point.Clamp(body.Center * dpi, m.Bounds.Min, m.Bounds.Max))).Work;
            float l = float.PositiveInfinity, t = l, r = float.NegativeInfinity, b = r;
            foreach (var p in hull.Polygon)
            {
                l = MathF.Min(l, p.X);
                r = MathF.Max(r, p.X);
                t = MathF.Min(t, p.Y);
                b = MathF.Max(b, p.Y);
            }
            var padding = 6 * dpi;
            // The bubbles are Godot windows: their Position is relative to the
            // top-left of all screens, while snapshot rects are Win32 virtual
            // screen pixels. They differ whenever a monitor sits above or left
            // of the primary one (e.g. a stacked monitor at y = -1440).
            var shift = GodotScreenOffset(snapshot.VirtualScreen.Min);
            DesktopRect ToGodot(DesktopRect a) => new(a.Left - shift.X, a.Top - shift.Y, a.Right - shift.X, a.Bottom - shift.Y);
            ai.Place(dt, ToGodot(work), ToGodot(new DesktopRect(windowOrigin.X + l - padding, windowOrigin.Y + t - padding,
                windowOrigin.X + r + padding, windowOrigin.Y + b + padding)));
        }
        catch (Exception e) { DisableCompanion(e); }
    }
    // Win32 virtual-screen origin minus Godot's screen-space origin. Measured
    // from Godot itself so it stays correct if the engine changes convention.
    static Point GodotScreenOffset(Point virtualOrigin)
    {
        int x = int.MaxValue, y = int.MaxValue;
        for (int i = 0; i < DisplayServer.GetScreenCount(); i++)
        {
            var p = DisplayServer.ScreenGetPosition(i);
            x = Math.Min(x, p.X);
            y = Math.Min(y, p.Y);
        }
        return x == int.MaxValue ? Point.Zero : virtualOrigin - new Point(x, y);
    }
}
