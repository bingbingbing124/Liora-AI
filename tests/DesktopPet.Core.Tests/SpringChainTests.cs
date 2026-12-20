using System;
using System.Linq;
using System.Numerics;
using DesktopPet.Character;
using Xunit;

namespace DesktopPet.Tests;

public class SpringChainTests
{
    static readonly float[] lengths = [24, 24, 25, 25, 25, 24, 23, 22, 22, 24, 26];
    static readonly Vector3[] rest = Enumerable.Repeat(-Vector3.UnitZ, 11).ToArray();
    static float Open(float x) => -1000;

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void SkirtGravityUsesFrameIndependentFilteredPelvis(int fps)
    {
        var s = new SkirtDynamics();
        s.Advance(0, default, Quaternion.Identity, 270, true);
        var inverted = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI);
        float last = 1;
        int blends = 0;
        for (int i = 1; i <= fps; i++)
        {
            s.Advance(1f / fps, default, inverted, 270, false);
            float expected = 2 * MathF.Exp(-i / (.16f * fps)) - 1;
            Assert.Equal(expected, s.FilteredUprightDot, 4);
            Assert.Equal(MotionDynamics.Smooth((expected + .35f) / .80f), s.LocalWeight, 4);
            Assert.InRange(s.LocalWeight, 0, last);
            if (s.LocalWeight is > 0 and < 1) blends++;
            last = s.LocalWeight;
        }
        Assert.True(blends >= 3);
        Assert.Equal(0, s.LocalWeight);
    }
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void AlternatingAnkleImpulsesStayBoundedAfterLargeFrameOffsets(int fps)
    {
        var s = new SkirtDynamics();
        var cloth = new SpringChain([128], false);
        float dt = 1f / fps;
        var q = Quaternion.Identity;
        for (int i = 0; i < fps * 3; i++)
        {
            int sign = (i & 1) == 0 ? 1 : -1;
            var root = i < fps ? new Vector3(450 * sign, 50 * sign, 0) : default;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, i < fps ? sign * 1.65f : MathF.PI);
            s.Advance(dt, root, turn, 270, i == 0);
            Assert.InRange(s.Acceleration.Length(), 0, 270 * SkirtDynamics.AccelerationLimit);
            Assert.InRange(s.AngularVelocity.Length(), 0, SkirtDynamics.MaxAngularSpeed + .00001f);
            var next = SkirtDynamics.LimitRotation(q, turn, dt);
            float change = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(next, q))));
            Assert.InRange(change / dt, 0, 320 * MathF.PI / 180);
            q = next;
            cloth.Step(dt, root, [-Vector3.UnitY], -s.Acceleration, 270, 0, Vector3.UnitZ, [], Open,
                angularVelocity: s.AngularVelocity);
            Assert.InRange(Vector3.Distance(root, cloth.Points[0]), 127.999f, 128.001f);
            Assert.InRange(cloth.Velocity(0).Length(), 0, 270 * 5.5f + .01f);
        }
        Assert.InRange(cloth.Velocity(0).Length(), 0, .05f);
        Assert.InRange(s.Acceleration.Length(), 0, .01f);
    }
    [Fact]
    public void MovingThighDrivesDampedForceWithoutTeleportingOrFlippingSides()
    {
        Vector3 end = new(0, -48, 0);
        var away = Vector3.UnitZ;
        Capsule[] leg = [new(new(0, -20, 1), new(0, -60, 1), 8)];
        Vector3 Force(float speed) => SpringChain.Repulsion(default, end, speed * away, 48, away, leg);
        Assert.True(Force(0).Z > 0);
        Assert.True(Force(200).Z < Force(0).Z);
        var cloth = new SpringChain([48], false);
        cloth.Step(1f / 120, default, [-Vector3.UnitY], default, 270, 0, away, leg, Open);
        Assert.InRange(cloth.Points[0].Z, .001f, 1);
        leg[0] = new(new(0, -20, -1), new(0, -60, -1), 8);
        Assert.True(Force(0).Z > 0);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void SuspensionSagsMoreAtTipAndPreservesEverySegment(int fps)
    {
        var rope = new SpringChain(lengths, true);
        var root = new Vector3(-1120, 100, 0);
        for (int frame = 0; frame < fps * 3; frame++)
        {
            rope.Step(1f / fps, root, rest, new(0, -2800, 0), 270, 1, default, [], Open);
            var prev = root;
            for (int i = 0; i < lengths.Length; i++)
            {
                Assert.InRange(MathF.Abs(Vector3.Distance(prev, rope.Points[i]) - lengths[i]), 0, .001f);
                prev = rope.Points[i];
            }
        }
        float tipY = (rope.Points[^1].Y - rope.Points[^2].Y) / lengths[^1];
        float rootY = (rope.Points[0].Y - root.Y) / lengths[0];
        Assert.True(tipY < rootY && tipY < -.75f);
        Assert.True(root.Y - rope.Points[^1].Y > 160);
    }
    [Fact]
    public void MovingBaseTransmitsDelayedImpulseAndReversals()
    {
        var rope = new SpringChain(lengths, true);
        void Step(float x) => rope.Step(1f / 120, new(x, 0, 0), rest, Vector3.Zero, 270, 0, default, [], Open);
        Step(0);
        for (int i = 1; i <= 12; i++) Step(i * 2);
        Assert.True(rope.Points[0].X > rope.Points[5].X && rope.Points[5].X > rope.Points[^1].X);
        bool opposite = false;
        for (int i = 0; i < 120; i++)
        {
            Step(24 * MathF.Cos(MathF.Tau * i / 44));
            opposite |= rope.Velocity(1).X * rope.Velocity(10).X < -100;
        }
        Assert.True(opposite);
        for (int i = 0; i < 480; i++) Step(0);
        Assert.InRange(MathF.Abs(rope.Points[^1].X), 0, .2f);
    }
    [Fact]
    public void FloorAndScreenContainTailEvenAfterRecall()
    {
        var chain = new SpringChain(lengths, true);
        var directions = Enumerable.Repeat(Vector3.Normalize(new Vector3(1, -1, 0)), 11).ToArray();
        for (int i = 0; i < 160; i++)
        {
            float x = i < 80 ? 2200 : -1600;
            var root = new Vector3(x, 100, 0);
            chain.Step(1f / 60, root, directions, new(0, -2000, 0), 270, 0, default, [], _ => 10, false, x, 180);
            for (int j = 0; j < chain.Points.Length; j++)
            {
                var end = chain.Points[j];
                Assert.True(end.Y >= 9.999f);
                Assert.InRange(end.X, x - 180.001f, x + 180.001f);
                Assert.InRange(MathF.Abs(Vector3.Distance(root, end) - lengths[j]), 0, .001f);
                root = end;
            }
        }
    }
    [Fact]
    public void CapsuleHandlesAxisCoincidenceAndDegeneratePelvis()
    {
        foreach (var capsule in new[] { new Capsule(default, new(0, 80, 0), 12), new Capsule(default, default, 12) })
        {
            var moved = capsule.Push(default, Vector3.UnitZ);
            Assert.True(moved.Z >= 12);
            Assert.True(capsule.Clearance(moved) >= 0);
            Assert.Equal(moved, capsule.Push(moved, Vector3.UnitZ));
        }
    }
    [Theory]
    [InlineData(0)]
    [InlineData(35)]
    [InlineData(60)]
    public void FrontPanelIsProjectedOffHighThighAndPelvis(int flex)
    {
        var root = new Vector3(11, 16, 1.4f);
        var hip = new Vector3(11, 0, 0);
        float a = flex * MathF.PI / 180;
        Capsule[] shapes = [new(hip, hip + new Vector3(2, -63 * MathF.Cos(a), 63 * MathF.Sin(a)), 13.77f), new(hip, new(-11, 0, 0), 16.2f)];
        var end = SpringChain.PreventClipping(root, root + new Vector3(0, -48, 0), 48, -200, Vector3.UnitZ, shapes);
        Assert.InRange(Vector3.Distance(root, end), 47.999f, 48.001f);
        foreach (var capsule in shapes)
            for (int i = 3; i <= 8; i++) Assert.True(capsule.Clearance(Vector3.Lerp(root, end, i / 8f)) > -.05f);
    }
    [Fact]
    public void StanceSweepExactlyCancelsTravelAtDifferentDpiAndCadence()
    {
        foreach (float height in new[] { 180, 270, 405 })
        {
            float phase = 0;
            for (int i = 0; i < 12; i++) phase = RunStride.Advance(phase, height * .01f, height);
            Assert.Equal(.12f, RunStride.Sweep(0) - RunStride.Sweep(phase), 5);
            for (int i = 0; i < 100; i++) Assert.InRange(RunStride.Elbow(i * .01f), 95, 110);
        }
    }
}
