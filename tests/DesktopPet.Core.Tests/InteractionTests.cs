using System;
using System.Numerics;
using DesktopPet.Character;
using DesktopPet.Core;
using Xunit;

namespace DesktopPet.Tests;

public class InteractionTests
{
    static PetMotion Body() => new(new(), .75f, new(1920, 1040));
    [Fact]
    public void HundredReleasesOnSamePetSettleWithoutCarryingDragOrThrow()
    {
        var pet = Body();
        for (int i = 0; i < 100; i++)
        {
            double now = i * 7;
            var target = new Vector2(300 + i * 137 % 1300, 300 + i * 79 % 400);
            pet.Grab(pet.Center, now);
            Assert.True(pet.Dragging);
            pet.Drag(target, now + .2);
            bool drop = i % 2 == 1;
            pet.Release(drop ? target : target + new Vector2(110, -80), now + (drop ? .4 : .28));
            Assert.False(pet.Dragging);
            Assert.Equal(drop, pet.Velocity == Vector2.Zero);
            for (int tick = 0; tick < 360; tick++) pet.Step(1f / 60);
            Assert.True(pet.Grounded);
            Assert.Equal(Vector2.Zero, pet.Velocity);
            Assert.InRange(pet.Center.X, pet.Lower.X, pet.Upper.X);
            Assert.Equal(905, pet.Center.Y);
        }
    }

    [Fact]
    public void ReleaseUsesOnlyRecent100msAndCapsFling()
    {
        var history = new ThrowHistory();
        history.Reset(0, new(1000, 0));
        history.Add(.1, new(0, 0));
        history.Add(.15, new(40, 0));
        Assert.Equal(800, history.Release(.2, new(80, 0), 1200).X, 3);
        Assert.Equal(1200, history.Release(.21, new(5000, 400), 1200).Length(), 2);
        Assert.Equal(Vector2.Zero, history.Release(1, new(7000, 400), 1200));
    }
    [Fact]
    public void PivotTracksCursorAndPendulumSettles()
    {
        var body = Body();
        var grab = new Vector2(0, -80);
        var origin = body.Center + grab;
        body.Grab(origin, 0);
        var cursor = origin - new Vector2(200, 300);
        body.Drag(cursor, .04);
        Assert.True(body.Angle < 0);
        Assert.True(Vector2.Distance(cursor, body.Center + Vector2.Transform(grab, Matrix3x2.CreateRotation(body.Angle))) < .001);
        for (int i = 1; i <= 240; i++) body.Drag(cursor, .04 + i / 60.0);
        Assert.InRange(Math.Abs(body.Angle), 0, .002f);
        body.Release(cursor, 4.05);
        Assert.Equal(Vector2.Zero, body.Velocity);
    }
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void WorkAreaBoundsBounceFrictionAndSpringSettle(int fps)
    {
        var body = Body();
        body.Grab(body.Center, 0);
        body.Drag(new(1650, 300), .2);
        body.Release(new(1780, 200), .28);
        bool wall = false, ceiling = false, impact = false, compression = false, rebound = false;
        for (int i = 0; i < fps * 6; i++)
        {
            body.Step(1f / fps);
            wall |= body.Velocity.X < 0;
            ceiling |= body.Center.Y <= body.Lower.Y + 10 && body.Velocity.Y > 0;
            impact |= body.ImpactSpeed > 300;
            compression |= body.LandingCompression > .05;
            rebound |= body.LandingCompression < -.001;
            Assert.InRange(body.Center.X, body.Lower.X, body.Upper.X);
            Assert.InRange(body.Center.Y, body.Lower.Y, body.Upper.Y);
        }
        Assert.True(wall && ceiling && impact && compression && rebound);
        Assert.True(body.Grounded);
        Assert.Equal(1040, body.Center.Y + 135);
        Assert.Equal(Vector2.Zero, body.Velocity);
        Assert.InRange(MathF.Abs(body.LandingCompression), 0, .0001f);
    }
    [Fact]
    public void ClickWaitsForDoubleClickAndDragIsNotAPoke()
    {
        var t = new TouchClassifier();
        var p = new Vector2(50, 85);
        t.Press(p, 0); t.Release(p, .1);
        Assert.Equal(Gesture.None, t.Poll(.3));
        Assert.Equal(Gesture.Poke, t.Poll(.45));
        t.Press(p, 1); t.Release(p, 1.01); t.Press(p, 1.12);
        Assert.Equal(Gesture.DoubleClick, t.Release(p, 1.16));
        Assert.Equal(Gesture.None, t.Poll(1.7));
        t.Press(p, 2); t.Move(p * 2, 2.12, true); t.Release(p, 2.2);
        Assert.Equal(Gesture.None, t.Poll(3));
    }
    [Fact]
    public void SlowStrokeRequiresHoverOnUpperBodyAndShakeRequiresReversals()
    {
        var t = new TouchClassifier();
        for (int i = 0; i <= 10; i++) Assert.Equal(Gesture.None, t.Move(new(5 * i, 0), i * .05, false));
        bool happy = false;
        for (int i = 0; i <= 10; i++) happy |= t.Move(new(5 * i, 0), 1 + i * .05, true) == Gesture.Petting;
        Assert.True(happy);
        t.Press(Vector2.Zero, 2);
        for (int i = 1; i <= 3; i++) t.Move(new(i % 2 * 80, 0), 2 + i * .05, false);
        Assert.Equal(Gesture.Shake, t.Move(Vector2.Zero, 2.2, false));
    }
    [Fact]
    public void OverrideSuppressesGestureUntilLandingRecoveryCompletes()
    {
        var body = Body();
        var state = new ThreeLayerHfsm();
        state.React(Gesture.Petting);
        state.Tick(.01f, body, true);
        Assert.Equal(LifeState.Happy, state.Life);
        body.Grab(body.Center, 0); state.Tick(.01f, body, true);
        Assert.Equal(OverrideState.Pendulum, state.Physics);
        Assert.True(state.AimWeight < 1);
        body.Release(body.Center - new Vector2(300, 200), .06); state.Tick(.01f, body, false);
        Assert.Equal(OverrideState.FacePlant, state.Physics);
        Assert.Equal(LifeState.Surprised, state.Life);
        bool recovered = false;
        for (int i = 0; i < 360; i++)
        {
            body.Step(1f / 60); state.Tick(1f / 60, body, false);
            recovered |= state.Base == BaseState.LandRecovery;
        }
        Assert.True(recovered);
        Assert.Equal(OverrideState.None, state.Physics);
        Assert.Equal(BaseState.Idle, state.Base);
    }
}
