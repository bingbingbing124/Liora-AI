namespace DesktopPet.Core.Events;

// Observation runs after the local physics step, even with no AI session.
public sealed class InteractionObserver
{
    bool inverted, shaken;
    PlayPhase previous;
    public void Reset()
    {
        inverted = shaken = false;
        previous = PlayPhase.None;
    }
    public void Touch(Gesture gesture)
    {
        if (gesture == Gesture.Shake) shaken = true;
    }
    public void AfterMotion(PetMotion pet, ICompanionEventBus events)
    {
        if (pet.Dragging && pet.Grip.Leg && pet.Inversion > .5f) inverted = true;
        if (inverted && pet.Tumbling) shaken = true;
        bool landing = false;
        if (pet.Grounded && !pet.Dragging)
        {
            landing = inverted && (shaken || pet.ImpactSpeed > 1200);
            inverted = shaken = false;
        }
        var before = previous;
        previous = pet.Play;
        if (landing) events.Publish(new InteractionFinished(InteractionOutcome.InvertedLanding));
        if (before == PlayPhase.Pull && previous != PlayPhase.Pull) events.Publish(new InteractionFinished(InteractionOutcome.TugEnded));
        if (before != PlayPhase.Pant && previous == PlayPhase.Pant) events.Publish(new InteractionFinished(InteractionOutcome.PushFailed));
    }
}
