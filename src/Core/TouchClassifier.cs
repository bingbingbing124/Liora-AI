using System;
using System.Numerics;

namespace DesktopPet.Core;

public enum Gesture { None, Poke, DoubleClick, Petting, Shake }

public sealed class TouchClassifier
{
    double pressedAt, clickAt = double.NegativeInfinity, strokeSince, lastMove, lastReversal;
    Vector2 previous, lastDirection, lastClick;
    float distance;
    int reversals;
    bool tracking;
    public Vector2 Start { get; private set; }
    public bool Pressed { get; private set; }
    public bool Dragging { get; private set; }
    public double StartedAt => pressedAt;

    public void Press(Vector2 point, double now)
    {
        Start = previous = point;
        pressedAt = lastMove = now;
        Pressed = true;
        Dragging = tracking = false;
        distance = reversals = 0;
        lastDirection = Vector2.Zero;
    }
    public Gesture Move(Vector2 point, double now, bool overHeadOrBack)
    {
        var delta = point - previous;
        float dt = (float)(now - lastMove);
        if (!Pressed && !overHeadOrBack) { tracking = false; return Gesture.None; }
        if (Pressed && Vector2.Distance(Start, point) > 6) Dragging = true;
        if (!Pressed && !tracking)
        {
            previous = point; strokeSince = lastMove = now; tracking = true; distance = 0;
            return Gesture.None;
        }
        if (dt <= .001f || delta.LengthSquared() < .25f) return Gesture.None;
        previous = point; lastMove = now;
        float speed = delta.Length() / dt;
        if (Dragging && speed > 600)
        {
            var direction = Vector2.Normalize(delta);
            if (now - lastReversal > .32) reversals = 0;
            if (Vector2.Dot(direction, lastDirection) < -.55f) { lastReversal = now; reversals++; }
            lastDirection = direction;
            if (reversals >= 3) { reversals = 0; return Gesture.Shake; }
        }
        if (Pressed) return Gesture.None;
        if (dt > .16f || speed is < 8 or > 245) { distance = 0; strokeSince = now; return Gesture.None; }
        distance += delta.Length();
        if (distance >= 26 && now - strokeSince > .32) { tracking = false; return Gesture.Petting; }
        return Gesture.None;
    }
    public Gesture Release(Vector2 point, double now)
    {
        bool click = Pressed && !Dragging && now - pressedAt < .42 && Vector2.Distance(Start, point) <= 6;
        Pressed = Dragging = false;
        if (!click) return Gesture.None;
        if (now - clickAt <= .32 && Vector2.Distance(lastClick, point) < 12)
        {
            clickAt = double.NegativeInfinity;
            return Gesture.DoubleClick;
        }
        lastClick = point; clickAt = now;
        return Gesture.None;
    }
    public Gesture Poll(double now)
    {
        if (!double.IsFinite(clickAt) || now - clickAt <= .32) return Gesture.None;
        clickAt = double.NegativeInfinity;
        return Gesture.Poke;
    }
}
