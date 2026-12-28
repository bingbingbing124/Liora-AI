using System;
using System.Collections.Generic;
using DesktopPet.Core;
using DesktopPet.Core.Ai;

namespace DesktopPet.Behavior;

// Runs only in idle gaps of the 10 Hz brain. Does not advance its random stream.
public sealed class DailyActivity(int seed)
{
    readonly Random random = new(seed ^ 0x61b3);
    readonly Dictionary<string, double> cooldown = new();
    string? previous;
    double next, nextProp;
    int still;

    public void Started(Performance clip, double now)
    {
        if (clip.Daily == null) return;
        previous = clip.Id;
        next = now + random.Next(24, 43);
        cooldown[clip.Id] = now + 100;
        if (clip.Prop != null) nextProp = now + 90;
        still = 0;
    }

    public Performance? Choose(double now, bool available, PetMotion pet, ActionDirector director,
        Feeling feeling, float energy, Atmosphere intent = Atmosphere.None)
    {
        if (!available || director.Current != null || !pet.CanResize || pet.Habit != Habit.None ||
            pet.Mode is not (Travel.Stand or Travel.Sit))
        {
            still = 0;
            return null;
        }
        if (still < 30) still++;
        if (still < 30 || now < next) return null;
        next = now + 3;
        Performance? choice = null;
        float total = 0;
        foreach (var clip in ActionCatalog.Clips)
        {
            if (clip.Idle == IdleStyle.None || !clip.Allows(ActionSource.Autonomous) ||
                clip.Id == previous || now < cooldown.GetValueOrDefault(clip.Id) ||
                clip.Prop != null && now < nextProp || !clip.Fits(pet) ||
                !director.ReadyFor(clip) || !director.Available(clip)) continue;
            bool solo = intent == Atmosphere.SelfPlay;
            if (intent == Atmosphere.Relax && clip.Idle is not (IdleStyle.Calm or IdleStyle.Active)) continue;
            if (intent == Atmosphere.StayNear && clip.Prop != null) continue;
            float weight = clip.Idle switch
            {
                IdleStyle.Game when solo && energy >= .3f => 2,
                IdleStyle.Calm => 1.5f - energy,
                IdleStyle.Shy => feeling.Reserved ? 2 : .12f,
                IdleStyle.Curious when !feeling.Reserved && energy >= .3f => .5f + feeling.Excitement,
                IdleStyle.Active when !feeling.Reserved && energy >= .55f && feeling.Mood >= -.2f =>
                    energy + feeling.Excitement + feeling.Mood,
                _ => 0
            };
            if (clip.Prop != null) weight *= solo && clip.Prop.Group == "娱乐与阅读" ? 4 : .35f;
            if (intent == Atmosphere.Relax && clip.Idle == IdleStyle.Calm) weight *= 2;
            if (weight <= 0) continue;
            total += weight;
            if (random.NextSingle() * total < weight) choice = clip;
        }
        return choice;
    }
}
