using System;

namespace DesktopPet.Behavior;

public enum PersonalityMode { Gentle, Playful }
public enum Intent { None, Stand, Stroll, Jog, Sprint, Rest, Explore, Climb, Taskbar, Peek, LookDown, Tilt, Nap, Latch, Tug, Push, Pounce }

public readonly record struct Personality(float Curiosity, float EnergyDecay, float Playfulness, float Shyness,
    float ClimberAffinity, float NapPreference, float CursorInterest, float Mischief)
{
    public static Personality FromSeed(int seed)
    {
        var random = new Random(seed);
        float Trait() => .12f + random.NextSingle() * .76f;
        return new(Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait(), Trait());
    }
}

public readonly record struct Observation(float IdleSeconds, float PointerSpeed, bool Near, bool Available,
    bool Moving = false, bool Sleeping = false, bool AtEdge = false, bool Elevated = false, bool CanVisit = false,
    bool CanClimb = false, bool CanPeek = false, bool CanPush = false, bool CanCatch = false, bool JustFocused = false);

public sealed class UtilityBrain
{
    public const double Period = .1;
    public Personality Traits { get; }
    public PersonalityMode Mode { get; set; }
    public float Energy { get; private set; } = .85f;
    public float Curiosity { get; private set; } = .4f;
    public float Activity { get; private set; }
    public float Sleepiness { get; private set; }
    public float CursorActivity { get; private set; }
    public long Ticks { get; private set; }
    readonly Random random;
    long nextChoice = 80, nextCatch = 180, nextTug = 600, nextPush = 1800, nextEdge, nextTilt;
    int still;
    bool passing, wasAtEdge;

    public UtilityBrain(int seed, PersonalityMode mode)
    {
        Traits = Personality.FromSeed(seed);
        Mode = mode;
        random = new(seed ^ 0x3d71a2);
    }
    public void Interacted(int graceTicks = 65)
    {
        Energy = MathF.Min(1, Energy + .09f);
        nextChoice = Ticks + graceTicks;
        nextCatch = Math.Max(nextCatch, Ticks + graceTicks);
        still = 0;
    }
    public void RecoverEnergy(float saved, double seconds)
    {
        if (saved is >= 0 and <= 1 && double.IsFinite(seconds) && seconds >= 0)
            Energy = float.Lerp(saved, .85f, (float)(1 - Math.Exp(-seconds / 3600)));
    }
    public void Cooldown(Intent action)
    {
        nextChoice = Ticks + 65;
        if (action == Intent.Push) nextPush = Ticks + 3600;
        if (action is Intent.Latch or Intent.Tug or Intent.Pounce) nextCatch = Ticks + 600;
        if (action == Intent.Tug) nextTug = Ticks + 1800;
    }

    // One 100 ms step. No wall clock, window handles or platform RNG.
    public Intent Tick(Observation o, Weights? weights = null, float night = 0, bool reserved = false)
    {
        var w = weights ?? Weights.Neutral;
        Ticks++;
        bool lively = Mode == PersonalityMode.Playful;
        float play = Traits.Playfulness * .55f + (lively ? .45f : .08f);
        float motion = Math.Clamp(o.PointerSpeed / 650, 0, 1);
        CursorActivity = float.Lerp(CursorActivity, motion, .18f);
        bool quiet = o.IdleSeconds > 45;
        Energy = Math.Clamp(Energy + (o.Sleeping ? .0014f :
            (quiet ? -.00035f : .00014f) - Traits.EnergyDecay * .00021f - (o.Moving ? .00032f : 0)), 0, 1);
        Curiosity = float.Lerp(Curiosity, Math.Clamp(Traits.Curiosity * .65f + CursorActivity * Traits.CursorInterest +
            (o.JustFocused ? .6f : 0), 0, 1), .12f);
        Activity = float.Lerp(Activity, (.3f + .7f * Energy) * play * (quiet ? .38f : 1), .09f);
        Sleepiness = Math.Clamp((1 - Energy) * .56f + Math.Clamp((o.IdleSeconds - 75) / 220, 0, 1) *
            (.54f + Traits.NapPreference * .25f) + .23f * night, 0, 1);
        still = o.Near && o.PointerSpeed < 5 ? Math.Min(500, still + 1) : 0;
        bool pass = o.Near && o.PointerSpeed is > 85 and < 1450;
        bool arrive = pass && !passing;
        passing = pass;
        bool edge = o.AtEdge && !wasAtEdge;
        wasAtEdge = o.AtEdge;
        if (!o.Available || o.Sleeping) return Intent.None;
        if (!reserved && arrive && o.CanCatch && Ticks >= nextCatch)
        {
            var action = Ticks >= nextTug && random.NextSingle() < .35f ? Intent.Tug : Intent.Latch;
            if (random.NextSingle() < (.12f + Traits.Mischief * .48f) * (lively ? 1 : .34f) * w.For(action))
            {
                Cooldown(action);
                return action;
            }
        }
        if (edge && o.Elevated && Ticks >= nextEdge && random.NextSingle() < (.34f + .4f * Traits.Curiosity) * w.For(Intent.LookDown))
        {
            nextEdge = Ticks + 100;
            nextChoice = Ticks + 16;
            return Intent.LookDown;
        }
        if (!reserved && still > 0 && Ticks >= nextTilt && !o.Moving && still * w.For(Intent.Tilt) >= 8)
        {
            nextTilt = Ticks + 70;
            nextChoice = Ticks + 32;
            return Intent.Tilt;
        }
        if (Ticks < nextChoice) return Intent.None;
        nextChoice = Ticks + random.Next(lively ? 40 : 80, lively ? 95 : 180);
        float best = -1;
        Intent choice = Intent.Stand;
        void Score(Intent candidate, float utility)
        {
            float factor = candidate == Intent.Stand && o.Near ? (w.Lazy + w.Clingy) / 2 : w.For(candidate);
            float score = (utility + .65f * random.NextSingle()) * factor;
            if (score > best) { best = score; choice = candidate; }
        }
        Score(Intent.Stand, .33f + (lively ? 0 : .17f));
        Score(Intent.Rest, .22f + Sleepiness * .62f + .13f * Traits.NapPreference);
        if (o.IdleSeconds > 120 - 30 * night && Energy < .52f + .16f * night && Sleepiness > .69f)
            Score(Intent.Nap, .9f + Sleepiness);
        Score(Intent.Stroll, .38f + Activity * .14f);
        Score(Intent.Jog, .18f + Activity * .55f);
        Score(Intent.Sprint, .06f + Activity * .74f);
        if (o.CanVisit) Score(Intent.Explore, .19f + Curiosity * .42f + Activity * .22f + (o.JustFocused ? .24f : 0));
        if (o.CanClimb) Score(Intent.Climb, .12f + Traits.ClimberAffinity * .41f + Activity * .24f);
        if (o.Elevated) Score(Intent.Taskbar, .38f);
        if (o.CanPeek) Score(Intent.Peek, .14f + Traits.Shyness * .32f + Curiosity * .2f + (o.Near ? .17f : 0));
        if (o.CanPush && Ticks >= nextPush && !quiet && random.NextSingle() < (lively ? .23f : .05f))
            Score(Intent.Push, .32f + .38f * Traits.Mischief);
        if (!reserved && o.CanCatch && !o.Near && !quiet && Ticks >= nextCatch)
            Score(Intent.Pounce, .11f + .28f * Traits.CursorInterest + .22f * Activity);
        if (choice is Intent.Push or Intent.Pounce) Cooldown(choice);
        return choice;
    }
}
