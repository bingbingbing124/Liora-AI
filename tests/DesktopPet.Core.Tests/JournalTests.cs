using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class JournalTests
{
    static readonly DateTimeOffset Now = new(2030, 12, 31, 23, 50, 0, TimeSpan.FromHours(8));
    static readonly DateOnly Today = DayNote.LocalDay(Now);
    static Journal Active => Journal.Empty with { Enabled = true, Learning = true };
    static readonly DesktopRect Work = new(-1800, -1000, 0, 0);
    static readonly Vector2 Seat = new(-1700, -160);
    static readonly Keepsake Source = new(Guid.NewGuid(), "local-only", Now, false, null, null, "");
    static Keepsakes Book => (Keepsakes.Empty with { Enabled = true }).Add(Source);
    readonly JournalSampler sampler = new();

    Journal Sample(Journal value, int second, bool rest = false) =>
        sampler.Sample(value, Now.AddSeconds(second), second, Work, Seat, rest);

    [Fact]
    public void DefaultOptOutLeavesNoFactsOrLearning()
    {
        var data = Journal.Empty;
        foreach (Interaction kind in Enum.GetValues<Interaction>())
            data = sampler.Interact(data, Now, 5, kind);
        for (int i = 0; i < 200; i++) data = Sample(data, i, true);
        Assert.Empty(data.Link(Now, Book, Source.Id).Days);
        Assert.All(data.Preferences.Seats, x => Assert.Equal(0, x));
        Assert.Equal(0, data.Preferences.Play);
        Assert.Equal("", new DayNote(Today).Render(Book));
        Assert.Empty(Active.Note(Today, d => d).Days);
    }

    [Fact]
    public void LocalMidnightPauseGapsAndNegativeDeltasAreNotCompanionship()
    {
        var data = Active;
        for (int i = 540; i < 600; i++) data = Sample(data, i);
        Assert.Empty(data.Days);
        for (int i = 600; i <= 660; i++) data = Sample(data, i);
        Assert.Equal(Today.AddDays(1), Assert.Single(data.Days).Date);
        data = Sample(data, 900);
        data = Sample(data, 720);
        sampler.Break();
        Assert.Equal(1, Assert.Single(Sample(data, 721).Days).Minutes);
    }

    [Fact]
    public void NewEventsAfterDeletionDoNotReplayOldFacts()
    {
        var data = Active;
        foreach (Interaction kind in Enum.GetValues<Interaction>())
            data = sampler.Interact(data, Now, 10, kind);
        var first = Assert.Single(data.Days);
        Assert.Equal(5, first.Pats + first.Messages + first.Shakes + first.Grabs + first.Taps);
        var fresh = sampler.Interact(data.Delete(Today), Now, 45, Interaction.Pat);
        Assert.Equal(new DayNote(Today, Pats: 1), Assert.Single(fresh.Days));
        var off = fresh with { Enabled = false };
        Assert.Equal(fresh.Days, sampler.Interact(off, Now, 120, Interaction.Click).Days);
        Assert.True(sampler.Interact(off, Now, 200, Interaction.Pat).Preferences.Play > 0);
    }

    [Fact]
    public void OnlySameDayManuallySelectedLiveSourcesAreShown()
    {
        Assert.Empty(Active.Link(Now.AddDays(1), Book, Source.Id).Days);
        Assert.Empty(Active.Link(Now.AddMinutes(-1), Book, Source.Id).Days);
        Assert.Empty(Active.Link(Now, Book with { Enabled = false }, Source.Id).Days);
        var linked = Active.Link(Now, Book, Source.Id);
        var note = Assert.Single(linked.Days);
        Assert.Contains(Source.Fact, note.Render(Book));
        Assert.DoesNotContain(Source.Fact, JsonSerializer.Serialize(linked));
        Assert.Equal("", note.Render(Book with { Enabled = false }));
        Assert.Empty(linked.Prune(Keepsakes.Empty).Days);
        Assert.Empty(linked.Delete(Today).Days);
        Assert.Single(Book.Items);
        var kept = linked.Note(Today, d => d.Record(Interaction.Pat)).Prune(Keepsakes.Empty);
        Assert.Null(kept.Days.Single().Source);
        Assert.DoesNotContain(Source.Fact, kept.Days.Single().Render(Book));
    }

    [Theory]
    [InlineData("矜持", 1)]
    [InlineData("亲昵", 2)]
    [InlineData("亲昵。还一起看了电影。", 0)]
    [InlineData("[ACT:push_window]", 0)]
    [InlineData("", 0)]
    public void OnlyReviewedLanguageCanReachTheDiary(string reply, int style)
    {
        var note = new DayNote(Today, 25, 2, Cheered: true, Source: Source.Id);
        var polished = note.Polish(reply);
        Assert.Equal(style, polished.Style);
        Assert.Equal(note.Summary(), polished.Summary());
        Assert.DoesNotContain(Source.Fact, polished.Summary());
        string body = polished.Render(Book);
        Assert.Contains("25 分钟", body);
        Assert.Contains("2 次头", body);
        Assert.DoesNotContain("电影", body);
        Assert.DoesNotContain("ACT", body);
        Assert.DoesNotContain("戒备", body);
    }

    sealed class Mock : HttpMessageHandler
    {
        internal int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var messages = json.RootElement.GetProperty("messages");
            Assert.Equal(2, messages.GetArrayLength());
            Assert.Equal(DayNote.Instruction, messages[0].GetProperty("content").GetString());
            Assert.Equal("摸头 2 次", messages[1].GetProperty("content").GetString());
            return new(HttpStatusCode.OK) { Content = new StringContent("""{"choices":[{"message":{"content":"亲昵"}}]}""") };
        }
    }

    [Fact]
    public async Task EvenWithFullChatPermissionsPolishOnlySendsReviewedSummary()
    {
        var mock = new Mock();
        using var client = new OpenAiClient(mock);
        var config = new AiSettings { Enabled = true, Key = "synthetic", Model = "demo", BaseUrl = "https://local.invalid",
            ShareState = true, Context = true, Vision = true, Titles = true };
        string summary = new DayNote(Today, Pats: 2, Source: Source.Id).Summary();
        Assert.Equal("亲昵", await client.Polish(config, summary, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Polish(config with { Enabled = false }, summary, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Polish(config, summary, new(true)));
        Assert.Equal(1, mock.Count);
    }

    [Fact]
    public void PreferencesAreSlowBoundedAndNeverRecreatedFromTheLedger()
    {
        var data = Active;
        for (int i = 0; i < 300; i++) data = sampler.Interact(data, Now, 0, Interaction.Pat);
        Assert.Equal(1, data.Preferences.Play);
        for (int i = 1; i < 300; i++)
            data = sampler.Interact(data, Now, i * 60, Interaction.Pat).Learn(h => h.Visit(3, false));
        var h = data.Preferences;
        Assert.Equal(30, h.Play);
        Assert.Equal(30, h.Rest);
        Assert.Equal(12, h.Seats[3]);
        var memory = new PetMemory(Now, Now) { TotalPats = 800, TotalChats = 100 };
        var recipe = new BehaviorRecipe { DynamicMoodEnabled = false };
        var emotion = new Emotion();
        var baseline = emotion.WeightsFor(recipe, memory, Now);
        var learned = emotion.WeightsFor(recipe, memory, Now, h);
        Assert.Equal(baseline with { Lazy = 1.12f, Playful = 1.12f }, learned);
        Assert.Equal(baseline, emotion.WeightsFor(recipe, memory, Now, data.Reset().Preferences));
        data = data with { Learning = false };
        for (int i = 0; i < 400; i++)
            data = Sample(sampler.Interact(data, Now, i * 120, Interaction.Shake), i, true);
        Assert.Same(h, data.Preferences);
        Assert.Same(h, data.Delete(null).Preferences);
        Assert.NotEmpty(data.Reset().Days);
    }

    [Fact]
    public void RelocationNeedsRealDisplacementAndStableRestNeedsTwoMinutes()
    {
        var data = Active;
        for (int i = 0; i < 120; i++) data = Sample(data, i, true);
        Assert.Equal(0, data.Preferences.Seats[3]);
        data = Sample(data, 120, true);
        Assert.Equal(1, data.Preferences.Seats[3]);
        sampler.Press(Work, Seat, true);
        data = sampler.Release(data, Seat + new Vector2(10, 0), 55);
        Assert.Equal(1, data.Preferences.Seats[3]);
        sampler.Press(Work, Seat, true);
        data = Sample(data, 121);
        data = Sample(data, 122);
        data = sampler.Release(data, Seat + new Vector2(120, 0), 55);
        data = sampler.Release(data, Seat + new Vector2(240, 0), 55);
        Assert.Equal(-2, data.Preferences.Seats[3]);
        Assert.Equal(0, data.Preferences.Rest);
    }

    [Fact]
    public void NeutralRegionsKeepOriginalSideAndDoNotPullTowardCenter()
    {
        Assert.Equal(-1700, Habits.Empty.Choose(Work, new(-970, -140), -1700, -100, -1700));
        Assert.Equal(-100, Habits.Empty.Choose(Work, new(-810, -140), -1700, -100, -100));
    }

    [Fact]
    public void OnlyReachableAreasOnCurrentScreenInfluenceBedtime()
    {
        var h = Habits.Empty.Visit(5, false).Visit(5, false);
        Assert.Equal(-100, h.Choose(Work, Seat, -1700, -100, -1700));
        Assert.Equal(-1700, h.Choose(Work, Seat, -1700, -1500, -1700));
        Assert.Equal(-1700, h.Visit(5, true).Choose(Work, Seat, -1700, -100, -1700));
        Assert.Equal(-1700, h.Choose(default, Seat, -1700, -100, -1700));
        var screen = new DesktopRect(200, 0, 1480, 900);
        Assert.Equal(1380, h.Choose(screen, new(300, 700), 300, 1380, 300));
        Assert.Equal(300, h.Choose(screen, Seat, 300, 1380, 300));
        Assert.DoesNotContain("Device", JsonSerializer.Serialize(h));
    }

    [Fact]
    public void BedtimeWalkUsesCurrentPathAndReturnsToDefaultAfterReset()
    {
        var pet = new PetMotion(new(), .5f, new(1800, 1000));
        pet.SetDesktop(new([new(Work, Work, true)], [], [], []));
        pet.Recall();
        pet.Preferences = Habits.Empty.Visit(3, false).Visit(3, false);
        Assert.True(pet.WalkToRest(true));
        for (int i = 0; i < 900; i++) pet.Step(1f / 60);
        Assert.True(pet.Grounded);
        Assert.Equal(3, Habits.Area(Work, pet.Center));
        pet.Recall();
        pet.Preferences = Habits.Empty;
        Assert.True(pet.WalkToRest(true));
        for (int i = 0; i < 200; i++) pet.Step(1f / 60);
        Assert.Equal(5, Habits.Area(Work, pet.Center));
    }

    [Fact]
    public void InterruptedClearCommitsOnlyTheMarkedGenerationAndUnknownVersionIsPreserved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "journal-recovery-" + Guid.NewGuid());
        string At(string name) => Path.Combine(dir, "journal." + name);
        void Stage(Journal next)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(next);
            File.WriteAllBytes(At("next"), bytes);
            File.WriteAllText(At("current"), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
        }
        try
        {
            var data = Active.Link(Now, Book, Source.Id).Learn(h => h.Visit(3, true));
            using var file = new SnapshotStore<Journal>(dir, "journal", Journal.Empty, j => j.Valid);
            file.Load();
            file.Save(data);
            var old = File.ReadAllBytes(At("bak"));
            Stage(data.Delete(null).Reset() with { Enabled = false, Learning = false });
            File.WriteAllBytes(At("mirror"), old);
            var recovered = file.Load();
            Assert.Empty(recovered.Days);
            Assert.False(recovered.Enabled || recovered.Learning);
            Assert.All(recovered.Preferences.Seats, value => Assert.Equal(0, value));
            Assert.False(File.Exists(At("next")) || File.Exists(At("mirror")));
            Assert.Equal(File.ReadAllBytes(At("json")), File.ReadAllBytes(At("bak")));
            File.WriteAllBytes(At("json"), old);
            File.WriteAllBytes(At("bak"), old);
            Assert.Throws<InvalidDataException>(() => file.Load());
            Stage(data with { Version = 99 });
            var unknown = File.ReadAllBytes(At("next"));
            Assert.Throws<InvalidDataException>(() => file.Load());
            Assert.Throws<InvalidOperationException>(() => file.Save(Journal.Empty));
            Assert.Equal(unknown, File.ReadAllBytes(At("next")));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void ResetCancelsPendingMovementAndLongIdleCannotCreatePreferences()
    {
        var data = Active with { Enabled = false };
        for (int i = 0; i <= 119; i++) data = Sample(data, i, true);
        sampler.Press(Work, Seat, true);
        sampler.ResetLearning();
        data = sampler.Release(data.Reset(), Seat + new Vector2(200, 0), 55);
        data = Sample(data, 120, true);
        data = Sample(data, 10000, true);
        Assert.All(data.Preferences.Seats, x => Assert.Equal(0, x));
        Assert.Empty(data.Days);
    }

    [Fact]
    public void MoveAwayPenaltyOutweighsPreviousVisitsButCannotEscapeTheLedge()
    {
        var h = Habits.Empty.Visit(3, false).Visit(3, false);
        for (int i = 0; i < 60; i++) h = h.Visit(3, true).Feedback(Interaction.Shake);
        Assert.Equal(-12, h.Seats[3]);
        Assert.Equal(-30, h.Rest);
        Assert.Equal(-30, h.Play);
        Assert.True(h.Valid);
        Assert.NotEqual(-1700, h.Choose(Work, Seat, -1700, -100, -1700));
        Assert.InRange(h.Choose(Work, Seat, -1700, -1550, -1700), -1700, -1550);
    }

    [Fact]
    public void PersistenceBoundsAndStaleFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "journal-" + Guid.NewGuid());
        try
        {
            var data = Active;
            for (int i = 0; i < 50; i++) data = data.Note(Today.AddDays(i), d => d.Record(Interaction.Pat));
            Assert.Equal(30, data.Days.Length);
            Assert.False((data with { Version = 2 }).Valid);
            Assert.False((data with { Preferences = new(0, 0, [99]) }).Valid);
            Assert.False((data with { Days = [new(Today, Pats: -1)] }).Valid);
            using var file = new SnapshotStore<Journal>(dir, "journal", Journal.Empty, j => j.Valid);
            Assert.Empty(file.Load().Days);
            file.Save(data);
            var stale = File.ReadAllBytes(Path.Combine(dir, "journal.json"));
            file.Save(data.Delete(null).Reset() with { Learning = false });
            File.WriteAllBytes(Path.Combine(dir, "journal.bak"), stale);
            var result = file.Load();
            Assert.Empty(result.Days);
            Assert.False(result.Learning);
            Assert.Equal(File.ReadAllBytes(Path.Combine(dir, "journal.json")), File.ReadAllBytes(Path.Combine(dir, "journal.bak")));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
