using System;
using System.IO;
using System.Numerics;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class ContactFixTests
{
    [Theory]
    [InlineData("tug", "2")]
    [InlineData("Tug", "\"Simulated\"")]
    [InlineData("tugMode", "\"动作模拟\"")]
    [InlineData("tug", "\"VisualOnly\"")]
    public void OldSimulationMigratesOnceAndModernOptOutSurvives(string key, string value)
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"" + key + "\":" + value + ",\"userScale\":1.5,\"personalitySeed\":956,\"custom\":true}");
            var migrated = PetState.Load(file);
            Assert.Equal(TugStrength.Strong, migrated.Tug);
            Assert.Equal(1, migrated.TugVersion);
            (migrated with { Tug = TugStrength.VisualOnly }).Save(file);
            var modern = PetState.Load(file);
            Assert.Equal(TugStrength.VisualOnly, modern.Tug);
            Assert.Equal(956, modern.PersonalitySeed);
            Assert.Equal(1.5f, modern.UserScale);
            Assert.True(modern.Other!["custom"].GetBoolean());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void HistoricalMenuClickIsNotANewEdge()
    {
        ButtonEdges edges = new(1);
        Assert.False(edges.Sample(1));
        Assert.False(edges.Sample(0));
        Assert.True(edges.Sample(1));
        Assert.False(edges.Sample(1));
        Assert.True(edges.Sample(3));
        Assert.False(edges.Sample(0));
        Assert.True(edges.Sample(2));
    }

    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(250)]
    [InlineData(1000)]
    public void SubpixelImpulseAccumulatesInBothAxesAtAllSamplingRates(int rate)
    {
        Vector2 p = new(-450, 130);
        var model = new CursorResistance(p, p + new Vector2(600, -800), TugStrength.Strong);
        int writes = 0;
        CursorWrite Set(Vector2 next)
        {
            Assert.Equal(MathF.Round(next.X), next.X);
            Assert.Equal(MathF.Round(next.Y), next.Y);
            p = next;
            writes++;
            return CursorWrite.Applied;
        }
        for (int i = 0; i < rate; i++)
        {
            Assert.True(model.Step(p, 1f / rate, (double)i / rate, false, Set));
            Assert.Equal(Vector2.Zero, model.UserVelocity);
        }
        Assert.InRange(Vector2.Distance(p, new(-450, 130)), 205, 214);
        Assert.InRange(p.X, -327, -321);
        Assert.InRange(p.Y, -41, -34);
        Assert.True(writes >= 55);
    }

    [Fact]
    public void LastAppliedPositionIsTheOnlyBaselineForHandMovement()
    {
        Vector2 p = new(100, 70);
        var model = new CursorResistance(p, new(-3000, 70), TugStrength.Strong);
        CursorWrite Set(Vector2 next) { p = next; return CursorWrite.Applied; }
        // 1000 physical px outward, 250 retained, about 208 px of active pull.
        for (int i = 0; i < 250; i++)
        {
            Assert.True(model.Step(p + new Vector2(4, 0), .004f, i * .004, false, Set));
            Assert.Equal(1000, model.UserVelocity.X, 2);
        }
        Assert.InRange(p.X, 137, 145);
    }

    [Fact]
    public void TugRequiresFourFastReversalsNotOneOrThree()
    {
        var model = new CursorResistance(default, new(200, 0), TugStrength.Strong);
        for (int i = 0; i < 5; i++)
        {
            var raw = model.LastAppliedCursorPos + new Vector2(i % 2 == 0 ? 20 : -20, 0);
            Assert.Equal(i < 4, model.Step(raw, .01f, i * .10, false, _ => CursorWrite.Applied));
        }
        Assert.True(model.Released);
    }

    [Theory]
    [InlineData(1f,1f)]
    [InlineData(1.25f,1.5f)]
    [InlineData(1.5f,.75f)]
    [InlineData(1.75f,2f)]
    public void HostRoundingIsCancelledExactlyOnceAtFractionalDpi(float dpi, float scale)
    {
        CoordinateMapper map = new(420, 270, 1.857f, dpi, scale);
        for (int i = 0; i < 1500; i++)
        {
            Vector2 exact = new(-220.132f + i * .271f, -170.71f + i * .19f);
            var origin = map.Origin(exact);
            var correction = map.Residual(exact, origin);
            Assert.True(MathF.Abs(correction.X * dpi) <= .5001f && MathF.Abs(correction.Y * dpi) <= .5001f);
            Assert.InRange(Vector2.Distance((map.ViewCenter(origin) + correction) * dpi, exact * dpi), 0, .0001f);
        }
    }

    [Fact]
    public void ManualTugCanInterceptAcrossScreensWhileAirborne()
    {
        DesktopRect a = new(0, 0, 1920, 1080), b = new(-1920, 0, 0, 1080);
        var pet = new PetMotion(new(), .76f, a.Max);
        pet.SetDesktop(new([new(a, a, true), new(b, b, false)], [], [], []));
        pet.Recall();
        pet.Grab(pet.Center, 0);
        pet.Drag(new(800, 300), .2);
        pet.Release(new(800, 300), .5);
        var cursor = new Vector2(-1905, 1060);
        Assert.False(pet.Grounded);
        Assert.True(pet.StartPlay(Intent.Tug, cursor, .5f, test: true));
        for (int i = 0; i < 85 && !pet.CursorHeld; i++) pet.Step(1f / 60);
        Assert.Equal(PlayPhase.Pull, pet.Play);
        Assert.Equal(4, pet.HoldSeconds);
        Assert.True(b.Contains(pet.TugAnchor));
        Assert.Equal(cursor, pet.ContactPoint);
    }
}
