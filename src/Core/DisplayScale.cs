using System;

namespace DesktopPet.Core;

// Delay bursty wheel input and commit only at a supported, settled pose.
public sealed class DisplayScale
{
    double due;
    public float Applied { get; private set; } = 1;
    public float Requested { get; private set; } = 1;
    public static float Limit(float value) => float.IsFinite(value) ? Math.Clamp(value, .5f, 2) : 1;
    public void Request(float scale, double when) { Requested = Limit(scale); due = when; }
    public void Wheel(float delta, double now) => Request(Requested * MathF.Pow(1.05f, delta), now + .18);
    public bool Due(double now) => now >= due && MathF.Abs(Requested - Applied) >= .0001f;
    public bool Commit(double now, bool stable)
    {
        if (!stable || !Due(now)) return false;
        Applied = Requested;
        return true;
    }

    public void Restore(float value) => Requested = Applied = Limit(value);
    public void Load(string path) => Restore(PetState.Load(path).UserScale);
    public void Save(string path) => (PetState.Load(path) with { UserScale = Applied }).Save(path);
}
