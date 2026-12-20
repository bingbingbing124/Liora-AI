using System;
using System.IO;
using System.Numerics;
using DesktopPet.Character;
using Xunit;

namespace DesktopPet.Tests;

public class CalibrationTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void FrontClearanceIsMeasuredAlongEntireHem(int side)
    {
        Vector3 origin = new(.0766129f * side, 1.1854838f, .0094086f);
        Vector3 axis = new(.126159f * side, -.964507f, .23197f);
        var leg = new Capsule(new(.0766129f * side, 1.0739248f, 0), new(.1317203f * side, .642473f, .018817f), .094701f);
        var end = origin + axis * .332f;
        float d = SkirtSkinGuard.RestDistance(origin, end, leg);
        float effective = SkirtSkinGuard.EffectiveRadius(leg.Radius, d);
        Assert.InRange(d, .03769f, .03771f);
        Assert.InRange(effective, .03090f, .03093f);
        Assert.Equal(.01f, SkirtSkinGuard.EffectiveRadius(.01f, d));
        Assert.Equal(end, SpringChain.PreventClipping(origin, end, .332f, -1, Vector3.UnitZ, [leg with { Radius = effective }]));
    }
    [Fact]
    public void RestDistanceHandlesParallelAndPointSegments()
    {
        var leg = new Capsule(Vector3.Zero, Vector3.UnitY, 1);
        Assert.Equal(2, SkirtSkinGuard.RestDistance(new(2, -1, 0), new(2, 2, 0), leg), 5);
        Assert.Equal(3, SkirtSkinGuard.RestDistance(new(3, 1, 0), new(3, 1, 0), leg), 5);
        Assert.Equal(0, SkirtSkinGuard.RestDistance(-Vector3.UnitX, Vector3.UnitX, leg), 5);
    }
    [Fact]
    public void ExtremeImpulsesCannotFlipPanelOrBreachPitchLimit()
    {
        var rest = Vector3.Normalize(new Vector3(.126159f, -.964507f, .23197f));
        for (int degrees = -180; degrees <= 180; degrees++)
        {
            var desired = SkirtSkinGuard.AtPitch(rest, degrees * MathF.PI / 180);
            var jogging = SkirtSkinGuard.Front(rest, desired, 0, 1.5f);
            var sitting = SkirtSkinGuard.Front(rest, desired, 1, 1.57f);
            Assert.True(SkirtSkinGuard.Pitch(jogging) <= SkirtSkinGuard.Pitch(rest) + SkirtSkinGuard.FrontLimit + .00001f);
            Assert.True(sitting.Y < 0 && sitting.Z > .9f);
            Assert.InRange(sitting.Length(), .99999f, 1.00001f);
        }
    }
    [Fact]
    public void TailHasNoSideBiasAndMirrorsAcrossHalfPeriod()
    {
        var a = new TailBrain(42);
        var b = new TailBrain(42);
        b.Advance(TailBrain.Period * .5f, true);
        for (int i = 0; i <= 10; i++)
        {
            float u = i / 10f;
            var neutral = TailBrain.Neutral(u);
            Assert.Equal(0, neutral.X); Assert.True(neutral.Z < 0);
            Assert.InRange(MathF.Abs(a.Direction(u, 1, 0).X + b.Direction(u, 1, 0).X), 0, .00001f);
            Assert.Equal(0, a.Direction(u, 1, 1).X);
        }
    }
    [Fact]
    public void TailGesturesHaveAnIndependentBoundedClock()
    {
        var tail = new TailBrain(108);
        for (int i = 0; i < 16; i++)
        {
            Assert.InRange(tail.TimeToNext, 6, 12);
            float remaining = tail.TimeToNext;
            tail.Advance(.5f, false);
            Assert.Equal(remaining, tail.TimeToNext);
            tail.Advance(remaining, true);
            Assert.Equal(i + 1, tail.Gestures);
            Assert.Equal(1, tail.Direction(1, 1, 0).Length(), 5);
        }
    }
    [Fact]
    public void BvhUsesDeclaredChannelOrderAndDoesNotBakeRootTravel()
    {
        var motion = BvhMotion.Parse("""
            HIERARCHY ROOT Hips { OFFSET 0 2 0 CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation
            JOINT LeftLeg { OFFSET 0 -1 0 CHANNELS 3 Yrotation Xrotation Zrotation End Site { OFFSET 0 -1 0 } } }
            MOTION Frames: 2 Frame Time: 0.02
            9 8 7 90 90 0 0 0 0
            8 7 6 0 0 0 0 90 0
            """);
        Assert.Equal(new[] { -1, 0 }, motion.Parents);
        Assert.Equal(new Vector3(0, 2, 0), motion.Offsets[0]);
        Assert.True(Vector3.Distance(Vector3.UnitZ, Vector3.Transform(Vector3.UnitY, motion.Frames[0][0])) < .00001f);
        Assert.Equal(Quaternion.Identity, motion.Frames[1][0]);
        Assert.Throws<InvalidDataException>(() => BvhMotion.Parse("HIERARCHY ROOT hips { OFFSET 0 1 0"));
    }
}
