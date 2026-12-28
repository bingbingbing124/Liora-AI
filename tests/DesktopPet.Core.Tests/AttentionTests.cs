using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using DesktopPet.Behavior;
using Xunit;
using Xunit.Abstractions;

namespace DesktopPet.Tests;

public class AttentionTests(ITestOutputHelper output)
{
    static Expression At(Attention attention, double now, Vector2 point, float radius = 135,
        Vector2? focus = null, bool enabled = true) =>
        attention.Sample(now, point, point, radius, focus, default, enabled);

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 6)]
    [InlineData(4, 10)]
    public void FarWindowsAreClockedOnceAndSeparated(int seed, int first)
    {
        int[]? expected = null;
        foreach (int hz in new[] { 10, 24, 60, 144 })
        {
            var attention = new Attention(new Random(seed));
            List<double> lengths = [];
            double start = -1, stop = -20;
            for (int i = 0; i < hz * 180; i++)
            {
                double now = (double)i / hz;
                bool looking = At(attention, now, new(1800, 0)).Attention == AttentionKind.Curious;
                if (looking && start < 0)
                {
                    Assert.True(now - stop >= 12 - 1e-8);
                    start = now;
                }
                if (!looking && start >= 0)
                {
                    lengths.Add(now - start);
                    stop = now;
                    start = -1;
                }
            }
            output.WriteLine($"seed={seed} {hz} Hz completed={lengths.Count} seconds={string.Join(",", lengths.Select(x => x.ToString("F3")))}");
            Assert.True(lengths.Count >= 4);
            Assert.Equal(first, lengths[0], 6);
            var durations = lengths.Select(x => (int)Math.Round(x)).ToArray();
            for (int i = 0; i < lengths.Count; i++)
            {
                Assert.InRange(durations[i], 3, 10);
                Assert.Equal(durations[i], lengths[i], 6);
            }
            expected ??= durations;
            Assert.Equal(expected, durations);
        }
    }

    [Fact]
    public void FarUpdatesBothAxesAndNearTakesOverBeyondDeadline()
    {
        var a = new Attention(new Random(1));
        for (int i = 0; i <= 60; i++) At(a, i * .1, new(1500, 0));
        double time = 6;
        foreach (var p in new Vector2[] { new(1300, 900), new(-1500, 900), new(-1500, -850), new(1700, -850) })
        {
            var e = At(a, time += .04, p);
            Assert.Equal(AttentionKind.Curious, e.Attention);
            Assert.True(Vector2.Dot(e.Look, Vector2.Normalize(p)) > .78f);
        }
        for (int i = 62; i <= 213; i++)
        {
            var e = At(a, i * .1, new(98 * MathF.Sin(.4f * i), 120));
            Assert.Equal(AttentionKind.Passing, e.Attention);
            Assert.InRange(e.Look.Length(), 0, 1);
        }
        for (int i = 214; i < 262; i++)
        {
            var e = At(a, i * .1, new(800, 0));
            if (i > 217) Assert.Equal(AttentionKind.None, e.Attention);
        }
        Assert.Equal(AttentionKind.Passing, At(a, 26.2, new(110, 0)).Attention);
    }

    [Theory]
    [InlineData(.5f, 1)]
    [InlineData(1, 1.25f)]
    [InlineData(1.5f, 1.5f)]
    [InlineData(2, 2)]
    public void LogicalRadiusCoversTorsoAndHysteresis(float scale, float dpi)
    {
        var a = new Attention();
        float r = scale * 135;
        var head = new Vector2(-1250, 441);
        Expression Sample(double time, float x, float y)
        {
            var cursor = head + new Vector2(x, y) * r * dpi;
            return a.Sample(time, (cursor - head) / dpi, cursor / dpi, r, null, default, true);
        }
        Sample(0, 1.8f, 0);
        Assert.False(Sample(.1, 1.14f, .2f).Tracking);
        Assert.True(Sample(.2, .78f, 1.72f).Tracking);
        for (int i = 3; i < 28; i++)
            Assert.True(Sample(i * .1, i % 2 == 0 ? 1.15f : 1.24f, .4f).Tracking);
        Assert.True(Sample(2.8, 1.35f, .4f).Tracking);
        Assert.False(Sample(3.2, 1.18f, .4f).Tracking);
        Assert.True(Sample(3.3, .88f, .4f).Tracking);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(24)]
    [InlineData(60)]
    [InlineData(144)]
    public void SlowMotionWinsOverFocusThenPausesAndRelaxes(int hz)
    {
        var a = new Attention();
        var p = new Vector2(76, 48);
        Assert.Equal(AttentionKind.Foreground, At(a, 0, p, focus: -p).Attention);
        for (int i = 1; i <= hz * 2; i++)
        {
            var e = At(a, (double)i / hz, p + new Vector2(20f * i / hz, 0), focus: -p);
            if (i >= .2 * hz) Assert.Equal(AttentionKind.Passing, e.Attention);
        }
        Assert.True(At(a, 2.35, new(116, 48)).Tracking);
        Assert.False(At(a, 2.8, new(116, 48)).Tracking);
        Assert.True(At(a, 2.9, new(111, 48)).Tracking);
    }

    [Fact]
    public void TinyJitterAndHeadMotionAreNotPointerActivity()
    {
        var a = new Attention();
        for (int i = 0; i < 600; i++)
        {
            var e = a.Sample(i * .05, new(70, 60 + 20 * MathF.Sin(i)), new(-200 + i % 2, 120),
                135, null, default, true);
            Assert.False(e.Tracking);
        }
    }

    [Fact]
    public void SwitchTimeDiscontinuityAndExplicitClearForgetTheLastPoint()
    {
        var a = new Attention(new Random(1));
        for (int i = 0; i <= 60; i++) At(a, i * .1, new(1500, 0));
        Assert.True(At(a, 6.1, new(1500, 0)).Tracking);
        Assert.False(At(a, 6.2, new(120, 0), enabled: false).Tracking);
        Assert.False(At(a, 6.3, new(50, 0)).Tracking);
        Assert.True(At(a, 6.4, new(60, 0)).Tracking);
        Assert.False(At(a, 6, new(40, 0)).Tracking);
        Assert.False(At(a, 7, new(30, 0)).Tracking);
        Assert.True(At(a, 7.1, new(60, 0)).Tracking);
        a.Clear();
        Assert.False(At(a, 7.2, new(80, 0)).Tracking);
    }
}
