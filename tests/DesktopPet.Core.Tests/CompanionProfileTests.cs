using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DesktopPet.Behavior;
using DesktopPet.Core.Ai;
using Xunit;

namespace DesktopPet.Tests;

public class CompanionProfileTests
{
    static readonly DateTimeOffset Day = new(2026, 12, 21, 13, 0, 0, TimeSpan.FromHours(8));
    static PetMemory Fresh => new(Day, Day);

    [Fact]
    public void FencesDefaultsHashAndNonFiniteNumbers()
    {
        var before = new BehaviorRecipe { MemoryEnabled = false };
        var recipe = before.Compile("龙娘", """
            ```json
            {"summary":"慵懒又警惕","weights":{"mischief":NaN,"lazy":Infinity,"peek":-Infinity,"chattiness":-8,"clingy":5,"unknown":8}}
            ```
            """);
        Assert.Equal(new Weights(1, 2.5f, .2f, 1, 2.5f, 0), recipe.Weights);
        Assert.False(recipe.MemoryEnabled);
        Assert.False(recipe.Changed(" 龙娘 "));
        Assert.True(recipe.Changed("龙女"));
        Assert.Equal("慵懒又警惕", recipe.Summary);
        Assert.ThrowsAny<JsonException>(() => recipe.Compile("不同", "{oops"));
        Assert.ThrowsAny<JsonException>(() => recipe.Compile("不同", "{}"));
        Assert.Equal(30, recipe.Compile("x", JsonSerializer.Serialize(new { summary = new string('啊', 35), weights = new { peek = 1 } })).Summary.Length);
        Assert.Equal(2, new Weights(Chattiness: 2.2f).Clamp().Chattiness);
    }

    [Theory]
    [InlineData(0,29,false)]
    [InlineData(0,30,true)]
    [InlineData(5,59,true)]
    [InlineData(6,0,false)]
    public void LocalNight(int hour, int minute, bool night)
    {
        var now = new DateTimeOffset(2026, 12, 21, hour, minute, 0, Day.Offset);
        var m = Fresh.Record(Interaction.Chat, now);
        Assert.Equal(night ? 1 : 0, m.LateNightCount);
        Assert.Equal(night ? new(.4f, 1, 1, .5f, 1.6f, 1) : Weights.Neutral, m.Mood(now));
        Assert.Equal(Weights.Neutral, m.Effective(new() { HabitDriftEnabled = false, DynamicMoodEnabled = false }, now));
    }

    [Fact]
    public void TriggerPersistsWithSparseLaterGrabsThenExpires()
    {
        var m = Fresh.Record(Interaction.Grab, Day).Record(Interaction.Shake, Day.AddMinutes(1));
        Assert.Equal(0, m.Record(Interaction.Grab, Day.AddSeconds(121)).Grudge(Day.AddSeconds(121)));
        var start = Day.AddMinutes(2);
        m = m.Record(Interaction.Grab, start);
        Assert.Equal(1.5f, m.Mood(start).Mischief);
        Assert.Equal(.6f, m.Mood(start).Clingy);
        m = m.Record(Interaction.Grab, start.AddMinutes(4));
        Assert.Equal(.5f, m.Grudge(start.AddMinutes(5)));
        Assert.Equal(0, m.Grudge(start.AddMinutes(10)));
        Assert.Empty(m.Normalize(start.AddMinutes(11)).RecentGrabShakeEvents);
        for (int i = 0; i < 500; i++) m = m.Record(Interaction.Shake, start.AddMinutes(12).AddSeconds(i));
        Assert.InRange(m.RecentGrabShakeEvents.Length, 3, 5);
        Assert.Equal(1, m.Grudge(start.AddMinutes(12).AddSeconds(499)));
    }

    [Fact]
    public void NeglectClearsOnChatAndNotesSurviveReset()
    {
        var now = Day.AddMinutes(31);
        Assert.False(Fresh.Neglected(Day.AddMinutes(30)));
        Assert.Equal(new Weights(1, 1.2f, 1.4f), Fresh.Mood(now));
        var m = Fresh.AddNote("  ");
        Assert.Empty(m.Notes);
        for (int i = 0; i < 20; i++) m = m.AddNote($"{i} " + new string('龙', 50));
        Assert.Equal(15, m.Notes.Length);
        Assert.All(m.Notes, note => Assert.Equal(40, note.Length));
        Assert.Empty(m.Brief(now, false));
        var brief = m.Brief(now, true);
        Assert.Contains("半小时", brief);
        Assert.DoesNotContain("半小时", m.Brief(now, true, false));
        Assert.Contains("14 ", brief);
        Assert.InRange(brief.Length, 1, 200);
        m = m.Record(Interaction.Chat, now);
        Assert.False(m.Neglected(now));
        Assert.Equal(1, m.TotalChats);
        Assert.Equal(now, m.LastInteractionAt);
        var reset = m.Reset(now.AddDays(1));
        Assert.Equal(m.Notes, reset.Notes);
        Assert.Equal(2, reset.Days(now.AddDays(1)));
        Assert.Equal(Weights.Zero, reset.Drift(true));
    }

    [Fact]
    public void DriftSaturatesAndClampPrecedesMood()
    {
        var soft = (Fresh with { TotalChats = 30, TotalPats = 50 }).Drift(true);
        var rough = (Fresh with { TotalGrabs = long.MaxValue, TotalShakes = long.MaxValue }).Drift(true);
        Assert.InRange(soft.Clingy, .08f, .09f);
        Assert.True(soft.Peek < 0 && rough.Peek > 0 && rough.Mischief > 0);
        Assert.InRange(rough.Clingy, -.25f, -.2f);
        Assert.Equal(0, rough.Chattiness);
        Assert.Equal(Weights.Zero, (Fresh with { TotalChats = 4 }).Drift(false));
        var w = new Weights(2.5f, .2f, 2.5f, 1, 2.5f, 0).Combine(rough, new(.4f, .6f, 1.4f, 1, 1.6f));
        Assert.Equal(1, w.Mischief);
        Assert.Equal(.15f, w.Clingy);
        Assert.Equal(3, w.Peek);
        Assert.Equal(3, w.Lazy);
        Assert.Equal(0, w.Chattiness);
        Assert.Equal(1.7f, new Weights(Mischief: 2).For(Intent.Tug), 5);
        Assert.Equal(2, new Weights(2, 2, 2, 2, 2).For(Intent.Pounce));
    }

    [Fact]
    public void ProfilesPersistIndependentlyAndDoNotOverwriteCorruption()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var p = new CompanionProfile(dir.FullName, Day);
            Assert.True(p.Update(p.Recipe with { Weights = new(1.6f), MemoryEnabled = false }, Day));
            p.Record(Interaction.Grab, Day);
            Assert.True(p.Update(p.Memory.AddNote("茶"), Day));
            var reloaded = new CompanionProfile(dir.FullName, Day);
            Assert.Equal(p.Recipe, reloaded.Recipe);
            Assert.Equal(1, reloaded.Memory.TotalGrabs);
            reloaded.ExpireEvents(Day.AddMinutes(3));
            Assert.Empty(reloaded.Memory.RecentGrabShakeEvents);
            Assert.True(reloaded.Update(reloaded.Memory.Reset(Day), Day));
            var again = new CompanionProfile(dir.FullName, Day);
            Assert.Equal(p.Recipe, again.Recipe);
            Assert.Equal("茶", Assert.Single(again.Memory.Notes));
            Assert.Equal(0, again.Memory.TotalGrabs);
            Assert.Equal(2, dir.GetFiles().Length);
            var path = Path.Combine(dir.FullName, "pet_memory.json");
            File.WriteAllText(path, "broken");
            var broken = new CompanionProfile(dir.FullName, Day);
            broken.Record(Interaction.Chat, Day);
            Assert.Equal("broken", File.ReadAllText(path));
            Assert.Equal(p.Recipe, broken.Recipe);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void HighWeightsRespectSafetyAndCooldown()
    {
        var brain = new UtilityBrain(931, PersonalityMode.Playful);
        var high = new Weights(3, 3, 3, 3, .15f);
        long lastCatch = -600, lastTug = -1800, lastPush = -3600;
        int pounces = 0;
        for (int i = 0; i < 60000; i++)
        {
            bool allow = i % 5 != 0;
            bool near = i % 130 == 0;
            var intent = brain.Tick(new(0, 260, near, true, CanCatch: allow, CanPush: allow), high);
            Assert.DoesNotContain(intent, new[] { Intent.Climb, Intent.Peek, Intent.Explore });
            if (intent == Intent.Push)
            {
                Assert.True(allow && i - lastPush >= 3600);
                lastPush = i;
            }
            if (intent is Intent.Tug or Intent.Latch or Intent.Pounce)
            {
                Assert.True(allow && i - lastCatch >= 600);
                lastCatch = i;
                if (intent == Intent.Pounce) pounces++;
                if (intent == Intent.Tug) { Assert.True(i - lastTug >= 1800); lastTug = i; }
            }
        }
        Assert.True(pounces > 0);
    }

    [Fact]
    public void SeededScoresRespondToLocalWeights()
    {
        int Count(float factor)
        {
            var brain = new UtilityBrain(184, PersonalityMode.Gentle);
            var weights = new Weights(Peek: factor);
            return Enumerable.Range(0, 12000).Count(_ =>
                brain.Tick(new(0, 20, false, true, CanPeek: true), weights) == Intent.Peek);
        }
        Assert.True(Count(2.5f) > Count(.2f));
    }

    [Fact]
    public void TalkSliderOnlyScalesExistingTimers()
    {
        var timer = new ObservationTimer();
        Assert.False(timer.Due(10000, 0, false, 2));
        Assert.False(timer.Due(10000, 2, false, 0));
        Assert.False(timer.TryReaction(10, 0));
        Assert.True(timer.Due(60, 2, false, 2));
        Assert.False(timer.Due(119, 2, false, .5f));
    }
}
