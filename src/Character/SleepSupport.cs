using System;
using System.Collections.Generic;
using Godot;

namespace DesktopPet.Character;

// Contact proxies are confined to the load-bearing anatomy. Neither boot
// height nor the orientation of a garment can raise a seated or sleeping pet.
internal sealed class SleepSupport(Skeleton3D rig, Dictionary<string, int> ids, float pelvisRadius)
{
    public void Align(BonePoseLayer pose, float surface, float height, float curl, float weight)
    {
        if (weight <= 0 || !ids.TryGetValue("hips", out int hips)) return;
        float Y(int id) => rig.ToGlobal(rig.GetBoneGlobalPose(id).Origin).Y;
        float seat = Y(hips) - height * pelvisRadius;
        float support = seat;
        if (curl > 0)
        {
            // Both anatomical sides are measured. Only the lower side bears
            // weight. The upper arm on the lifted side cannot prop up the pose.
            float Underside(string role, float radius)
                => ids.TryGetValue(role, out int id) ? Y(id) - radius * height : float.PositiveInfinity;
            float lowerHip = MathF.Min(Underside("footL0", .070f), Underside("footR0", .070f));
            float ribs = MathF.Min(Underside("spine", .074f), Underside("chest", .078f));
            float Arm(string side) => MathF.Min(Underside("hand" + side + "0", .037f),
                MathF.Min(Underside("hand" + side + "1", .029f), Underside("hand" + side + "2", .017f)));
            float low = MathF.Min(MathF.Min(lowerHip, ribs), MathF.Min(Arm("L"), Arm("R")));
            if (float.IsFinite(low)) support = float.Lerp(seat, low, curl);
        }
        pose.ShiftWorld(Vector3.Up * ((surface - support) * weight));
    }
}
