using System;
using System.Numerics;

namespace DesktopPet.Character;

// Desktop-world inertial input shared by the skirt panels. Displacement of
// the moving origin itself is removed from both Verlet samples in SpringChain.
public sealed class SkirtDynamics
{
    public const float MaxAngularSpeed = 315 * MathF.PI / 180;
    public const float AccelerationLimit = 32;
    public float FilteredUprightDot { get; private set; } = 1;
    public float LocalWeight => MotionDynamics.Smooth((FilteredUprightDot + .35f) / .8f);
    public Vector3 Acceleration { get; private set; }
    public Vector3 AngularVelocity { get; private set; }

    Vector3 lastRoot, lastVelocity;
    Quaternion lastRotation;
    bool ready;

    static Vector3 ClampMagnitude(Vector3 v, float limit)
    {
        float length = v.Length();
        return length < 1e-6f ? v : v * (MathF.Tanh(length / limit) * limit / length);
    }
    public void Advance(float dt, Vector3 root, Quaternion rotation, float height, bool reset)
    {
        float upright = Vector3.Transform(Vector3.UnitY, rotation).Y;
        if (!ready || reset)
        {
            ready = true;
            lastRoot = root;
            lastRotation = rotation;
            lastVelocity = Acceleration = AngularVelocity = default;
            FilteredUprightDot = upright;
            return;
        }
        if (dt <= 0) return;
        FilteredUprightDot = float.Lerp(FilteredUprightDot, upright, 1 - MathF.Exp(-dt / .16f));
        var velocity = ClampMagnitude((root - lastRoot) / dt, 6 * height);
        var acceleration = ClampMagnitude((velocity - lastVelocity) / dt, AccelerationLimit * height);
        var delta = rotation * Quaternion.Conjugate(lastRotation);
        if (delta.W < 0) delta = -delta;
        var axis = new Vector3(delta.X, delta.Y, delta.Z);
        float length = axis.Length();
        var omega = length < 1e-6f ? Vector3.Zero : axis * (2 * MathF.Atan2(length, delta.W) / (dt * length));
        float blend = 1 - MathF.Exp(-dt / .032f);
        AngularVelocity = Vector3.Lerp(AngularVelocity, ClampMagnitude(omega, MaxAngularSpeed), blend);
        Acceleration = Vector3.Lerp(Acceleration, acceleration, blend);
        lastVelocity = velocity;
        lastRoot = root;
        lastRotation = rotation;
    }

    public static Quaternion LimitRotation(Quaternion previous, Quaternion target, float dt)
    {
        if (previous == default) return target;
        float angle = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(previous, target))));
        float step = MaxAngularSpeed * dt;
        return angle <= step ? target : Quaternion.Normalize(Quaternion.Slerp(previous, target, step / angle));
    }
}
