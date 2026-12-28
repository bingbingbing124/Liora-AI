using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.Core;
using Xunit;

namespace DesktopPet.Tests;

public class SuspensionTests
{
    static readonly Vector2 Pivot = new(1500, 500);

    static PetMotion Lift(GrabPart part, float reach = 132, float scale = 1)
    {
        var pet = new PetMotion(new(), .76f, new(3200, 2000), () => 1);
        pet.Resize(scale);
        var hit = new GripHit(part, default, new Vector2(0, 100 * scale), reach * scale);
        pet.Grab(pet.Center + hit.End, 0, hit);
        for (int i = 1; i <= 180; i++) pet.Drag(Pivot, i / 60d);
        Assert.True(pet.HangingInverted);
        Assert.InRange(pet.Inversion, .999f, 1);
        return pet;
    }

    [Theory]
    [InlineData(GrabPart.LeftFoot)]
    [InlineData(GrabPart.RightFoot)]
    [InlineData(GrabPart.Tail)]
    public void ReversalKeepsMovingAndStopSettlesWithoutLosingGrip(GrabPart part)
    {
        var pet = Lift(part);
        float peak = 0, step = 0;
        for (int i = 1; i <= 120; i++)
        {
            float last = pet.Swing;
            var p = Pivot + new Vector2(96 * MathF.Sin(MathF.Tau * i / 40), 0);
            pet.Drag(p, 3 + i / 60d);
            peak = MathF.Max(peak, MathF.Abs(pet.Swing));
            step = MathF.Max(step, MathF.Abs(pet.Swing - last));
            Assert.Equal(p, pet.GripTarget);
        }
        Assert.InRange(peak, .3f, .94f);
        Assert.InRange(step, .01f, .13f);
        Assert.True(pet.Struggle > .25f);
        float before = pet.Swing;
        for (int i = 1; i <= 300; i++)
        {
            pet.Drag(Pivot, 5 + i / 60d);
            if (i == 6) Assert.True(MathF.Abs(pet.Swing - before) > .01f);
        }
        Assert.InRange(MathF.Abs(pet.Swing) + MathF.Abs(pet.HeadLag) + pet.Struggle, 0, .005f);
        pet.Release(Pivot, 10);
        Assert.Equal(Vector2.Zero, pet.Velocity);
        float angle = pet.Angle;
        pet.Step(1f / 30);
        Assert.InRange(MathF.Abs(pet.Angle - angle), .01f, .2f);
        Assert.InRange(pet.ReleasedPoseWeight, .75f, .99f);
        for (int i = 0; i < 150; i++) pet.Step(1f / 60);
        Assert.True(pet.Grounded);
        Assert.Equal(0, pet.ReleasedPoseWeight);
        Assert.Equal(0, pet.Angle, 4);
    }

    [Fact]
    public void ShorterLoadRespondsFasterAndSimilarMotionScalesWithHeight()
    {
        static float Pull(float reach, int fps, float scale)
        {
            var pet = Lift(GrabPart.Tail, reach, scale);
            for (int i = 1; i <= fps / 5; i++)
                pet.Drag(Pivot + new Vector2(400 * scale * i / fps, 0), 3 + (double)i / fps);
            return pet.Swing;
        }
        float near = Pull(48, 60, 1);
        Assert.True(near > Pull(264, 60, 1) + .1f);
        Assert.Equal(near, Pull(48, 30, .5f), 3);
        Assert.Equal(near, Pull(48, 120, 2), 3);
    }

    [Fact]
    public void ThrowIsBoundedAndCancelClearsTheFollowers()
    {
        var pet = Lift(GrabPart.LeftFoot);
        pet.Release(Pivot + new Vector2(350, 0), 3.05);
        Assert.True(pet.Velocity.X > 0);
        Assert.InRange(pet.Velocity.Length(), 1, new AppSettings().MaxThrowSpeed + .001f);
        pet.Recall();
        pet.Grab(pet.Center, 4, new(GrabPart.Tail, default, default, 48));
        pet.Drag(Pivot, 4.05);
        Assert.True(pet.Struggle > 0);
        pet.CancelGrab();
        Assert.False(pet.HangingInverted);
        Assert.Equal((0f, 0f, 0f, 0f, 0f, 0f),
            (pet.Inversion, pet.TorsoLag, pet.HeadLag, pet.LegLag, pet.Struggle, pet.TailLook));
    }

    [Fact]
    public void MovingPinLeavesTheTipFreeAndMaintainsSegmentLengthsAfterSolving()
    {
        float[] lengths = [20, 20, 20, 20];
        Vector3[] guide = [-Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY, -Vector3.UnitY];
        var chain = new SpringChain(lengths, true);
        for (int i = 0; i < 90; i++)
        {
            var target = new Vector3(16 * MathF.Sin(i * .15f), -30, 0);
            chain.Step(1f / 60, default, guide, default, 270, 1, default, [], _ => -200, pin: 1, anchor: target);
            var p = chain.Points;
            Assert.Equal(target, p[1]);
            Assert.Equal(20, Vector3.Distance(p[1], p[2]), 3);
            TwoBone.PullTail(default, p, lengths, 1, target);
            Assert.InRange(Vector3.Distance(p[1], target), 0, .06f);
            for (int j = 0; j < p.Length; j++)
                Assert.Equal(20, Vector3.Distance(j == 0 ? default : p[j - 1], p[j]), 3);
            if (i == 12) Assert.True(MathF.Abs(p[3].X - target.X) > 1);
        }
    }
}
