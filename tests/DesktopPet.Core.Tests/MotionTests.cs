using System;
using System.Collections.Generic;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class MotionTests
{
    [Fact]
    public void ImportedClipsOverrideOldWalkAliasButNotExplicitBindings()
    {
        Dictionary<string, string> map = new() { ["Idle"] = "Idle", ["Run"] = "Walk", ["Walk"] = "Walk", ["Land"] = "MyImpact" };
        RigInspector.BindMotionClips(map, ["Idle", "Walk", "Locomotion/Jog", "Climb_Up", "Jump", "Falling", "Land", "MyImpact"]);
        Assert.Equal("Locomotion/Jog", map["Run"]);
        Assert.Equal("Climb_Up", map["Climb"]);
        Assert.Equal("Jump", map["Jump"]);
        Assert.Equal("Falling", map["Fall"]);
        Assert.Equal("MyImpact", map["Land"]);
        Assert.False(map.ContainsKey("Mantle"));
        map = new() { ["Idle"] = "Idle", ["Run"] = "Walk", ["Walk"] = "Walk" };
        RigInspector.BindMotionClips(map, ["Idle", "Walk"]);
        Assert.False(map.ContainsKey("Run"));
    }
    [Fact]
    public void PullPulseIsContinuousAtHandOffAndClimbsAtTheSameMeanSpeed()
    {
        const float period = ClimbStroke.Seconds;
        ClimbStroke At(float fraction) => ClimbStroke.At(fraction * period);
        Assert.True(At(0).Left > At(0).Right);
        Assert.True(At(1).Right > At(1).Left);
        Assert.True(At(2).Left > At(2).Right);
        Assert.Equal(At(0).WeightShift, -At(1).WeightShift);
        Assert.Equal(2 * 106 * period, At(2).Height, 3);
        Assert.True(At(.45f).Height - At(.35f).Height > 8 * (At(.95f).Height - At(.85f).Height));
        for (int i = 1; i <= 500; i++)
        {
            var a = At((i - 1) * .01f); var b = At(i * .01f);
            Assert.InRange(b.Height - a.Height, 0, 1);
            Assert.InRange(MathF.Abs(b.Left - a.Left), 0, .04f);
            Assert.InRange(MathF.Abs(b.Right - a.Right), 0, .04f);
        }
    }
    [Fact]
    public void RunHasTwoFlightsAndAlternatesKneeRecovery()
    {
        Assert.True(RunStride.Bounce(.41f) > 0 && RunStride.Bounce(.91f) > 0);
        Assert.True(RunStride.Bounce(.16f) < 0 && RunStride.Bounce(.66f) < 0);
        Assert.InRange(RunStride.Recovery(.51f).Flexion, 45, 65);
        Assert.InRange(RunStride.Recovery(.74f).Thigh, 15, 28);
        var pose = new MotionDynamics();
        pose.Advance(.1f, default, 0, false, false, false, 67);
        Assert.Equal(0, pose.Trot);
        pose.Advance(.03f, default, 0, false, false, false, RunStride.Speed);
        Assert.InRange(pose.Trot, .2f, .35f);
    }
    [Theory]
    [InlineData(.025f)]
    [InlineData(.12f)]
    [InlineData(.255f)]
    public void FlexionKeepsSoleOnPlaneWithoutStretchingLegs(float drop)
    {
        Vector2 upper = new(.4315f, .0188f), lower = new(.4745f, -.0215f);
        var angles = KneeBend.At(upper, lower, drop);
        var thigh = Vector2.Transform(upper, Matrix3x2.CreateRotation(angles.Thigh));
        var shin = Vector2.Transform(lower, Matrix3x2.CreateRotation(angles.Shin));
        Assert.True(angles.Thigh > 0 && angles.Shin < 0);
        Assert.Equal(upper.Length(), thigh.Length(), 5);
        Assert.Equal(lower.Length(), shin.Length(), 5);
        Assert.InRange(Vector2.Distance(upper + lower, new Vector2(drop, 0) + thigh + shin), 0, .00001f);
    }
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void DragImpulseReachesChestBeforeShinAndDecaysAfterRelease(int fps)
    {
        var m = new MotionDynamics();
        for (int i = 0; i < fps * .07f; i++) m.Advance(1f / fps, new(1200, 0), .4f, true, false, false, 0);
        Assert.True(m.Chest > m.Pelvis && m.Pelvis > m.Thigh && m.Thigh > m.Shin && m.Shin > 0);
        float initial = m.Shin;
        for (int i = 0; i < fps * .11f; i++) m.Advance(1f / fps, default, 0, false, false, false, 0);
        Assert.True(m.Shin > initial && m.Hair > 0);
        for (int i = 0; i < fps * 2; i++) m.Advance(1f / fps, default, 0, false, false, false, 0);
        Assert.InRange(MathF.Abs(m.Shin) + MathF.Abs(m.Hair), 0, .0001f);
    }
    [Fact]
    public void AirPoseEasesThroughApexAndBanksWithVelocity()
    {
        var m = new MotionDynamics();
        void Fly(float x, float y, int frames)
        {
            for (int i = 0; i < frames; i++) m.Advance(1f / 60, new(x, y), 0, false, true, false, 0);
        }
        Fly(900, -800, 25);
        Assert.True(m.Pitch < -.15f && m.Bank > .1f);
        Fly(0, 0, 1); Assert.True(m.Pitch < 0);
        Fly(0, 0, 23); Assert.InRange(MathF.Abs(m.Vertical), 0, .02f);
        Fly(-900, 1100, 25);
        Assert.True(m.Pitch > .2f && m.Bank < -.1f);
    }
    [Fact]
    public void FasterImpactProducesDeeperCrouchAndPausesPatrolOnWindow()
    {
        float Fall(float distance)
        {
            DesktopRect bounds = new(0, 0, 1920, 1080);
            var b = new PetMotion(new(), .75f, bounds.Max);
            b.SetDesktop(DesktopTopologyBuilder.Build(new(bounds, [new(bounds, bounds, true)], [new(7, new(300, 840, 1400, 980))], false)));
            var target = new Vector2(800, 705 - distance);
            b.Grab(b.Center, 0); b.Drag(target, .3); b.Release(target, .5);
            b.Mode = Travel.Run;
            float deepest = 0, lead = 0;
            for (int i = 0; i < 180; i++)
            {
                b.Step(1f / 60);
                if (!b.Grounded) lead = MathF.Max(lead, b.Touchdown);
                if (b.Recovery <= 0) continue;
                Assert.Equal(new Vector2(800, 705), b.Center);
                Assert.Equal(7, b.AnchorHandle);
                deepest = MathF.Max(deepest, b.LandingCompression);
            }
            Assert.True(lead > .4f && b.TravelSpeed > 100);
            return deepest;
        }
        Assert.True(Fall(520) > 2 * Fall(55));
    }
}
