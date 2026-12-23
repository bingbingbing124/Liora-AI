using System;
using System.Numerics;
using DesktopPet.World;

namespace DesktopPet.Core;

public enum RecoveryDecision { Keep, Recheck, Recall, Emergency }

public sealed class DesktopRecovery
{
    double outside = double.NaN, falling = double.NaN;
    public static bool Writable(Vector2 point) =>
        MathF.Abs(point.X) < int.MaxValue && MathF.Abs(point.Y) < int.MaxValue;

    public RecoveryDecision Check(double now, Vector2 center, float dpi, MonitorArea[] monitors,
        bool held, bool freeFall, bool navigating)
    {
        var physical = center * dpi;
        if (!Writable(physical) || !(dpi > 0)) return RecoveryDecision.Emergency;
        if (held || monitors.Length == 0)
        {
            outside = falling = double.NaN;
            return RecoveryDecision.Keep;
        }
        bool visible = false;
        foreach (var m in monitors)
            if (m.Work.Contains(physical)) { visible = true; break; }
        if (visible) outside = double.NaN;
        if (!freeFall) falling = double.NaN;
        if (visible && !freeFall) return RecoveryDecision.Keep;
        if (!visible && !(outside <= now)) outside = now;
        if (freeFall && !(falling <= now)) falling = now;
        // A planned flight can traverse a gap between offset displays.
        if (now - outside >= (navigating ? 6 : 1.25) || now - falling >= 6)
        {
            outside = falling = double.NaN;
            return RecoveryDecision.Recall;
        }
        return RecoveryDecision.Recheck;
    }
}
