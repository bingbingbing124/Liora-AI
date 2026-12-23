using System;
using System.Text.Json.Serialization;
using DesktopPet.Core;
using DesktopPet.Core.Events;

namespace DesktopPet.Behavior;

// Zero is the familiar baseline. Warmth is willingness to initiate contact.
public readonly record struct Feeling(
    [property: JsonRequired] float Mood, [property: JsonRequired] float Excitement,
    [property: JsonRequired] float Guard, [property: JsonRequired] float Warmth)
{
    [JsonIgnore]
    public bool Valid => Mood is >= -1 and <= 1 && Excitement is >= 0 and <= 1 &&
        Guard is >= 0 and <= 1 && Warmth is >= -1 and <= 1;
    [JsonIgnore] public bool Reserved => Guard > .28f || Warmth < -.35f;

    public Feeling Recover(double seconds, bool resting)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return this;
        if (this == default) return this;
        float Fade(float lifetime) => (float)Math.Exp(-seconds / lifetime);
        return new(Mood * Fade(resting && Mood < 0 ? 55 : 300), Excitement * Fade(resting ? 6 : 22),
            Guard * Fade(resting ? 26 : 115), Warmth * Fade(resting && Warmth < 0 ? 65 : 240));
    }

    public Feeling Add(Feeling impulse) => new(Math.Clamp(Mood + impulse.Mood, -1, 1),
        Math.Clamp(Excitement + impulse.Excitement, 0, 1), Math.Clamp(Guard + impulse.Guard, 0, 1),
        Math.Clamp(Warmth + impulse.Warmth, -1, 1));

    public Weights Factors(bool neglected, float night) => new(
        (1 - .60f * night) * (1 - .65f * Guard),
        (neglected ? 1.2f : 1) * (1 + .55f * Warmth),
        (neglected ? 1.4f : 1) * (1 + .22f * Guard),
        (1 - .5f * night) * (1 + .28f * Mood + .15f * Excitement - .35f * Guard),
        1 + .6f * night + .2f * Guard, 1);
}

public sealed class Emotion
{
    public Feeling Current { get; private set; }
    public bool Enabled { get; private set; } = true;
    public float Night { get; private set; }
    double clock, pat, poke, shake, push, conversation;
    long lastPush;
    public static float NightAt(DateTimeOffset local)
    {
        double hour = local.TimeOfDay.TotalHours;
        if (hour >= 12) hour -= 24;
        return (float)Math.Clamp(Math.Min((hour + 2) / 2.5, (8 - hour) / 2), 0, 1);
    }

    public void Reset()
    {
        Current = default;
        pat = poke = shake = push = conversation = 0;
    }

    public void Restore(Feeling saved) => Current = Enabled && saved.Valid ? saved : default;

    public void Advance(double seconds, DateTimeOffset local, bool resting, bool enabled)
    {
        if (Enabled != enabled) Reset();
        Enabled = enabled;
        Night = enabled ? NightAt(local) : 0;
        if (!double.IsFinite(seconds) || seconds <= 0) return;
        clock += seconds;
        Current = Current.Recover(seconds, resting);
    }

    public void Respond(Core.Ai.ResponseCue cue)
    {
        if (!Enabled || clock < conversation) return;
        Feeling change = cue switch
        {
            Core.Ai.ResponseCue.Comfort => new(.14f, -.08f, -.15f, .1f),
            Core.Ai.ResponseCue.Praise => new(.13f, .05f, -.05f, .08f),
            Core.Ai.ResponseCue.Joy => new(.12f, .12f, 0, .05f),
            Core.Ai.ResponseCue.Tease => new(.04f, .08f, 0, .03f),
            _ => default
        };
        if (change == default) return;
        conversation = clock + 30;
        Current = Current.Add(change);
    }

    public void Observe(CompanionEvent message, bool moveAccepted = false)
    {
        if (!Enabled) return;
        switch (message)
        {
            case Touched { Gesture: Gesture.Petting } when clock >= pat:
                pat = clock + 3;
                Current = Current.Add(new(.36f, .18f, -.16f, .28f));
                break;
            case Touched { Gesture: Gesture.Poke or Gesture.DoubleClick } when clock >= poke:
                poke = clock + 2;
                Current = Current.Add(new(.10f, .31f, 0, .06f));
                break;
            case Touched { Gesture: Gesture.Shake } when clock >= shake:
                shake = clock + 5;
                Current = Current.Add(new(-.67f, .82f, .78f, -.74f));
                break;
            // The director confirms displacement. A pant, denial or disappearance alone is not a failed effort.
            case ActionEnded { Id: "push_window" } result when result.Run > lastPush:
                lastPush = result.Run;
                if (!moveAccepted || clock < push || result.Result is not (ActionResult.Completed or ActionResult.Failed)) return;
                push = clock + 8;
                Current = Current.Add(result.Result == ActionResult.Completed
                    ? new(.28f, .32f, 0, .06f) : new(-.23f, .14f, .07f, 0));
                break;
        }
    }

    public Weights WeightsFor(BehaviorRecipe recipe, PetMemory? memory, DateTimeOffset local, Habits? habits = null)
    {
        var drift = memory?.Drift(recipe.HabitDriftEnabled) ?? Weights.Zero;
        if (habits != null) drift = habits.Adjust(drift);
        var factors = Enabled && recipe.DynamicMoodEnabled
            ? Current.Factors(memory?.Neglected(local) == true, Night) : Weights.Neutral;
        return recipe.Weights.Combine(drift, factors);
    }
}
