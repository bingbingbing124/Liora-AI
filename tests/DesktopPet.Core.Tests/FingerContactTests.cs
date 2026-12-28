using System;
using System.Numerics;
using DesktopPet.Core;
using Xunit;

namespace DesktopPet.Tests;

public class FingerContactTests
{
    [Fact]
    public void FreeHandAndDistantPropsKeepAuthoredJointAngles()
    {
        var angles = new Vector3(.3f, .84f, 1.18f);
        foreach (var body in new GripVolume[] { default, new(GripShape.Ball, new(2, 0, 0)) })
            Assert.Equal(angles, FingerContact.Limit(body, new(10, 0, 0), Vector3.UnitY, -Vector3.UnitX,
                new(4, 3, 3), angles, 1));
    }

    [Theory]
    [InlineData(GripShape.Block, 8, 14, 2.85f, 10, 3)]
    [InlineData(GripShape.Round, 10.23f, 11, 0, 10.9f, 3.8f)]
    [InlineData(GripShape.Disc, 14, 0, 5.8f, 15, 6)]
    public void ClosingChainRespectsSurfaceAndFingerLengthOnEitherSide(GripShape shape, float x,
        float y, float z, float knuckleX, float knuckleZ)
    {
        var volume = new GripVolume(shape, new(x, y, z));
        var lengths = new Vector3(4.8f, 3.2f, 4.2f);
        var full = new Vector3(.8f, 1.6f, 2.1f);
        Vector3? first = null;
        foreach (int side in new[] { -1, 1 })
        {
            var p = new Vector3(side * knuckleX, 0, knuckleZ);
            var straight = Vector3.Normalize(new(-side * .4f, 0, 1));
            var inward = Vector3.Normalize(new(-side, 0, -.4f));
            var angles = FingerContact.Limit(volume, p, straight, inward, lengths, full, 1);
            if (first.HasValue) Assert.Equal(first.Value, angles);
            first = angles;
            Assert.NotEqual(full, angles);
            for (int i = 0; i < 3; i++)
            {
                var delta = lengths[i] * (straight * MathF.Cos(angles[i]) + inward * MathF.Sin(angles[i]));
                Assert.Equal(lengths[i], delta.Length(), 4);
                for (int j = 1; j <= 16; j++) Assert.True(volume.Clearance(p + delta * (j / 16f)) > .93f);
                p += delta;
            }
        }
    }

    [Fact]
    public void ThinCoverCannotBeCrossedBetweenClearJoints()
    {
        var book = new GripVolume(GripShape.Block, new(12, 12, .32f));
        var requested = new Vector3(MathF.PI / 2);
        var angles = FingerContact.Limit(book, new(0, 0, 2), Vector3.UnitY, -Vector3.UnitZ,
            new(4, 3, 3), requested, .85f);
        Assert.True(angles.X < requested.X);
    }
}
