using System;
using DesktopPet.Core;

namespace DesktopPet.Character;

public enum BaseState { Idle, Breathe, Listen, Wave, Hello, ParabolicJump, LandRecovery, Walk, LightJog, Run = LightJog, SitRest, ClimbVerticalEdge, LedgeGrab, FastRun, WingFlight, FeatherFall, PeekBehindWindow, Takeoff, PointerGrab, Drowsy, LieSleep, WakeStretch, CursorLatch, Tug, WindowPush, Panting }
public enum LifeState { Relaxed, Attentive, Happy, Surprised }
public enum OverrideState { None, Pendulum, Airborne, FacePlant, Landing }

public sealed class ThreeLayerHfsm
{
    public BaseState Base { get; private set; }
    public LifeState Life { get; private set; }
    public OverrideState Physics { get; private set; }
    public float AimWeight => Physics != OverrideState.None ? .08f : Base is BaseState.ClimbVerticalEdge or BaseState.LedgeGrab ? .15f : 1;
    public float BreathWeight => Physics == OverrideState.None ? 1 : .22f;
    float reaction, idleTime;
    Gesture gesture;

    public void React(Gesture input)
    {
        if (input == Gesture.None) return;
        gesture = input;
        reaction = input switch { Gesture.DoubleClick => 5, Gesture.Poke => 2.6f, Gesture.Petting => 1.8f, _ => .85f };
    }
    public void Tick(float dt, PetMotion body, bool attentive)
    {
        reaction -= dt;
        Physics = body.Dragging ? OverrideState.Pendulum : body.Tumbling ? OverrideState.FacePlant :
            body.Busy && body.Play != PlayPhase.Recoil ? OverrideState.None :
            body.Flapping || body.Peeking || body.Preparing ? OverrideState.None :
            body.Climbing ? OverrideState.None : !body.Grounded ? OverrideState.Airborne : body.Recovery > 0 ? OverrideState.Landing : OverrideState.None;
        if (Physics != OverrideState.None && gesture != Gesture.Shake) reaction = 0;
        if (reaction <= 0) gesture = Gesture.None;
        Life = body.Surprised || gesture == Gesture.Shake || Physics is OverrideState.Airborne or OverrideState.FacePlant ? LifeState.Surprised :
            body.GrabbingPointer || body.CursorHeld || gesture is Gesture.Petting or Gesture.DoubleClick ? LifeState.Happy : attentive ? LifeState.Attentive : LifeState.Relaxed;
        if (Physics == OverrideState.None && gesture == Gesture.None) idleTime = (idleTime + dt) % 19;
        Base = Physics switch
        {
            OverrideState.Landing => BaseState.LandRecovery,
            OverrideState.Airborne or OverrideState.FacePlant => BaseState.ParabolicJump,
            OverrideState.Pendulum => BaseState.Listen,
            _ when body.Play == PlayPhase.Hang => BaseState.CursorLatch,
            _ when body.Play == PlayPhase.Pull => BaseState.Tug,
            _ when body.Play == PlayPhase.Push => BaseState.WindowPush,
            _ when body.Play == PlayPhase.Pant => BaseState.Panting,
            _ when body.Play == PlayPhase.Approach => BaseState.WingFlight,
            _ when body.Play == PlayPhase.Recoil => BaseState.SitRest,
            _ when body.Habit == Habit.Nod => BaseState.Drowsy,
            _ when body.Habit == Habit.Sleep => BaseState.LieSleep,
            _ when body.Habit == Habit.Stretch => BaseState.WakeStretch,
            _ when body.Peeking => BaseState.PeekBehindWindow,
            _ when body.GrabbingPointer => BaseState.PointerGrab,
            _ when body.Preparing => BaseState.Takeoff,
            _ when body.Gliding => BaseState.FeatherFall,
            _ when body.Flapping => BaseState.WingFlight,
            _ when body.Climbing => body.PullingUp ? BaseState.LedgeGrab : BaseState.ClimbVerticalEdge,
            _ => gesture switch
            {
                Gesture.Poke => BaseState.Wave,
                Gesture.DoubleClick => BaseState.Hello,
                Gesture.Petting => BaseState.Listen,
                _ when body.TravelSpeed > 155 => BaseState.FastRun,
                _ when body.TravelSpeed > 90 => BaseState.LightJog,
                _ when body.TravelSpeed > 1 => BaseState.Walk,
                _ when body.Mode == Travel.Sit => BaseState.SitRest,
                _ => idleTime > 15 ? BaseState.Breathe : BaseState.Idle
            }
        };
    }
}
