using System;

namespace DesktopPet.Behavior;

// Read only existing coarse input flags. No key, text or application history.
public sealed class FocusBuffer
{
    double last = double.NegativeInfinity, active, until;
    public bool Reading { get; private set; }

    public void Sample(double now, bool typing, bool interacting)
    {
        double elapsed = now - last;
        last = now;
        if (elapsed is < 0 or > 2) { active = until = 0; elapsed = 0; }
        active = Math.Clamp(active + elapsed * (typing || interacting ? 1 : -1.5), 0, 4);
        if (active >= 2 || now < until && (typing || interacting)) until = now + 45;
        Reading = typing || now < until;
    }
}
