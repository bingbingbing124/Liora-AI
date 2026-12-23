using System;
using System.Numerics;
using DesktopPet.World;

namespace DesktopPet.Core;

public sealed class WindowAnchorController
{
    DesktopRect frame;
    uint process;
    Vector2 uv;
    float sinceMove;
    public nint Handle { get; private set; }
    public Vector2 Velocity { get; private set; }
    public float Lean { get; private set; }
    public Vector2 Contact => frame.Min + uv * (frame.Max - frame.Min);
    public void Attach(DesktopWindow window, Vector2 contact)
    {
        Clear();
        Handle = window.Handle;
        process = window.ProcessId;
        frame = window.Bounds;
        SetContact(contact);
    }
    public void SetContact(Vector2 contact) => uv = (contact - frame.Min) / (frame.Max - frame.Min);
    public void Clear()
    {
        Handle = 0;
        Velocity = default;
        sinceMove = Lean = 0;
    }
    public bool Follow(DesktopTopology world, float dt, float detachThreshold)
    {
        var window = Array.Find(world.Windows, w => w.Handle == Handle);
        if (window.Handle == 0 || window.ProcessId != process) return false;
        var previous = Contact;
        frame = window.Bounds;
        var delta = Contact - previous;
        sinceMove += dt;
        var old = Velocity;
        if (delta.LengthSquared() > .0001f)
        {
            // A paused window starts a new sample. Let coalesced move events
            // span multiple frames without turning every other tick into a shake.
            Velocity = delta / MathF.Max(1f / 120, sinceMove > .08f ? dt : sinceMove);
            sinceMove = 0;
        }
        else if (sinceMove > .08f) Velocity = default;
        Lean = Math.Clamp(Lean * MathF.Exp(-7 * dt) + (Velocity.X - old.X) * .00022f, -.19f, .19f);
        return Velocity.LengthSquared() <= detachThreshold * detachThreshold;
    }
}
