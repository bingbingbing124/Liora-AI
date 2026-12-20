using System;
using DesktopPet.Core;
using Godot;

namespace DesktopPet.Character;

internal sealed partial class LimbIkController
{
    Basis PelvisAxes()
    {
        var bind = new Basis(Vector3.Up, Mathf.Atan2(forward.X, forward.Z));
        if (!ids.TryGetValue("hips", out int hips)) return bind;
        return rig.GetBoneGlobalPose(hips).Basis.Orthonormalized() *
            rig.GetBoneGlobalRest(hips).Basis.Orthonormalized().Transposed() * bind;
    }
    float AnkleSpan(Limb l)
    {
        float a = Length(l.B), b = Length(l.End);
        return pixels * MathF.Sqrt(a * a + b * b + 2 * a * b * MathF.Cos(Mathf.DegToRad(8)));
    }
    void BalanceOnAnkle(Limb l, PetMotion body)
    {
        var hip = World(l.A);
        var goal = Goal(body.GripTarget, hip.Z);
        float w = MotionDynamics.Smooth((body.Inversion - .48f) / .45f);
        // As the pendulum settles, the ankle carries the pelvis. Correct
        // residual base-animation motion before solving either leg.
        var up = new Vector3(MathF.Sin(body.Swing), MathF.Cos(body.Swing), 0);
        var offset = goal - up * AnkleSpan(l) - hip;
        pose.ShiftWorld(offset.LimitLength(size * .042f) * w);
    }
    void HangLeg(Limb l, PetMotion body, bool loaded)
    {
        var hips = PelvisAxes();
        var root = World(l.A);
        var target = Goal(body.GripTarget, root.Z);
        float w = MotionDynamics.Smooth((body.Inversion - .15f) / .70f);
        Vector3 thigh, shin;
        if (!loaded)
        {
            // Knees together: the free thigh runs parallel to the held one and
            // the knee folds deeply (~145°), tucking the heel back toward the
            // seat. Hanging straight down, or bending toward the chest, it swept
            // through the curled-up torso, the guarding hands and the head.
            // Set the shafts directly: an IK pole is degenerate here because
            // the held thigh points almost at the viewer.
            var held = limbs.Find(x => x.Leg && x.Part == body.Grip.Part);
            var along = (Bone(held.B) - Bone(held.A)).Normalized();
            var back = hips.X.Cross(along).Normalized();
            float fold = Mathf.DegToRad(35 + 4 * body.Swing);
            thigh = along * Length(l.B);
            shin = (-along * MathF.Cos(fold) + back * MathF.Sin(fold)) * Length(l.End);
        }
        else
        {
            var delta = target - root;
            float span = AnkleSpan(l);
            float dz = MathF.Sqrt(MathF.Max(0, span * span - delta.LengthSquared()));
            target.Z += MathF.Min(dz, span * .22f);
            var result = TwoBone.Solve(Num(Bone(l.A)), Num(rig.ToLocal(target)), Num(hips.Z), Length(l.B), Length(l.End));
            thigh = God(result.Joint) - Bone(l.A);
            shin = God(result.End) - God(result.Joint);
        }
        // Align the bend plane as well as the shafts. Minimal swing alone
        // is ambiguous when a segment points opposite its rest axis.
        void Shaft(int id, int child, Vector3 dir)
        {
            var start = rig.GetBoneGlobalRest(id);
            var rest = rig.GetBoneGlobalRest(child).Origin - start.Origin;
            var across = Vector3.Up.Cross(forward);
            var rotation = Frame(dir, hips.X) * Frame(rest, across).Transposed();
            pose.Orient(id, rotation * start.Basis, loaded ? 1 : w);
        }
        Shaft(l.A, l.B, thigh);
        Shaft(l.B, l.End, shin);
        var foot = rig.GetBoneGlobalRest(l.End);
        var flat = hips * new Basis(Vector3.Up, Mathf.Atan2(forward.X, forward.Z)).Transposed();
        var toe = loaded ? .14f : .51f;
        var lower = Frame(shin, hips.X) * Frame(foot.Origin - rig.GetBoneGlobalRest(l.B).Origin, Vector3.Up.Cross(forward)).Transposed();
        pose.Orient(l.End, new Basis(hips.X, toe) * (loaded ? flat : lower) * foot.Basis, loaded ? 1 : w);
    }
}
