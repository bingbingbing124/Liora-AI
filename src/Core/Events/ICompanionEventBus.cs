using System;
using DesktopPet.Behavior;
using DesktopPet.Character;

namespace DesktopPet.Core.Events;

public abstract record CompanionEvent;
public enum InteractionOutcome { InvertedLanding, TugEnded, PushFailed }
public sealed record InteractionFinished(InteractionOutcome Outcome) : CompanionEvent;
public sealed record Touched(Gesture Gesture) : CompanionEvent;
public sealed record ActionChosen(Intent Action, bool Automatic) : CompanionEvent;
public sealed record PoseChanged(BaseState State, OverrideState Physics) : CompanionEvent;
public sealed record VisibilityChanged(bool Visible) : CompanionEvent;

public interface ICompanionEventBus
{
    event Action<CompanionEvent>? Received;
    void Publish(CompanionEvent message);
}

public sealed class CompanionEventBus : ICompanionEventBus
{
    public event Action<CompanionEvent>? Received;
    public event Action<Exception>? SubscriberError;
    public void Publish(CompanionEvent message)
    {
        if (Received is not { } handlers) return;
        foreach (Action<CompanionEvent> handle in handlers.GetInvocationList())
            try { handle(message); }
            catch (Exception e) { SubscriberError?.Invoke(e); }
    }
}
