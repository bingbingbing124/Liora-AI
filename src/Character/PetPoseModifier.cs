using System;
using Godot;

namespace DesktopPet.Character;

// Skeleton3D snapshots and restores the AnimationTree pose around this pass.
// Run once after base evaluation; do not integrate again on a zero-time redraw.
public partial class PetPoseModifier : SkeletonModifier3D
{
    internal Action<float>? Apply;
    float pending;
    internal void Schedule(float dt)
    {
        pending = MathF.Min(.1f, pending + dt);
        GetSkeleton().Advance(dt);
    }
    // 4.7 replaces _ProcessModification() with this delta-aware override.
    // Consume only the queued simulation time, not incidental redraws.
#if GODOT4_7_OR_GREATER
    public override void _ProcessModificationWithDelta(double delta)
#else
    public override void _ProcessModification()
#endif
    {
        float dt = pending;
        pending = 0;
        Apply?.Invoke(dt);
    }
}
