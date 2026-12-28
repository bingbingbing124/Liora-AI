using System;
using System.Collections.Generic;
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
using DesktopPet.Core.Events;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class DialogueTests
{
    static readonly AiSettings Ready = new() { Enabled = true, BaseUrl = "https://mock.invalid", Model = "local", Key = "dummy-local-key" };
    static readonly Perception Seen = Perception.Describe(DateTime.UnixEpoch, "坐着", 7, [new(7, 45, "机房测试", "mockprog")]);
    static readonly ActionPermissions All = new(true, true, true);

    sealed class Transport(params string[] messages) : HttpMessageHandler
    {
        public readonly List<string> Bodies = [];
        public HttpStatusCode Status = HttpStatusCode.OK;
        public Action? BeforeReturn;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Bodies.Add(req.Content == null ? "" : await req.Content.ReadAsStringAsync(token));
            BeforeReturn?.Invoke();
            return new(Status) { Content = new StringContent(messages.Length > 0 ? messages[Bodies.Count - 1] :
                """{"choices":[{"message":{"content":"好呀"}}]}""") };
        }
    }

    [Fact]
    public void NewLegacyAndUnknownSharingVersions()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"enabled":true,"vision":true,"titles":true,"shareState":true,"protectedKey":"dummy","model":"test","baseUrl":"https://mock.invalid"}""");
            var config = new AiConfigFile(file, s => s, s => s);
            var old = config.Load();
            Assert.True(old.Ready);
            Assert.False(old.Vision || old.Titles || old.ShareState);
            config.Save(old with { Titles = true, Vision = true, ShareState = true });
            var saved = config.Load();
            Assert.True(saved.Vision && saved.Titles && saved.ShareState);
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            Assert.False(doc.RootElement.GetProperty("vision").GetBoolean());
            config.Save(saved with { Vision = false });
            Assert.False(config.Load().Vision);
            Assert.True(config.Load().Titles);
            const string future = """{"sharingVersion":20,"untouched":true}""";
            File.WriteAllText(file, future);
            Assert.Throws<JsonException>(() => config.Load());
            Assert.Throws<InvalidDataException>(() => config.Save(saved));
            Assert.Equal(future, File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    public async Task ContentActuallySentFollowsIndependentChoices(bool titles, bool screen, bool automatic, bool veto)
    {
        var handler = new Transport();
        using var client = new OpenAiClient(handler);
        var s = SharingPolicy.ForTurn(Ready with { Titles = titles, Vision = screen }, automatic);
        var seen = Seen with { Private = veto, Offered = ["sit", "lower_right"] };
        await client.Complete(s, seen, [new("assistant","old-line")], "测试", [2,3,4], _ => { }, default);
        var body = Assert.Single(handler.Bodies);
        using var doc = JsonDocument.Parse(body);
        string system = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Equal(titles && !automatic && !veto, system.Contains("机房测试"));
        Assert.Equal(titles && !automatic && !veto, system.Contains("mockprog"));
        Assert.Equal(screen && !automatic && !veto, body.Contains("image_url"));
        Assert.Equal(!automatic, body.Contains("old-line"));
        Assert.Contains("[ACT:lower_right]", system);
        Assert.DoesNotContain("[ACT:walk]", system);
        Assert.DoesNotContain("push_window", system);
    }

    [Theory]
    [InlineData("密码：test-only")]
    [InlineData("{\"password\":\"fixture-only\"}")]
    [InlineData("password is fixture-only")]
    [InlineData("OTP 123456")]
    [InlineData("动态码 123456")]
    [InlineData("验证码是000000")]
    [InlineData("Authorization: Bearer example")]
    [InlineData("API_KEY=example")]
    [InlineData("银行卡 4444 4444 4444 4444")]
    [InlineData("dummy-local-key")]
    public async Task SensitiveTextNotesAndPersonasStopBeforeNetwork(string sample)
    {
        var handler = new Transport();
        using var client = new OpenAiClient(handler);
        await Assert.ThrowsAsync<PrivateContentException>(() => client.Complete(Ready, Seen, [], sample, null, _ => { }, default));
        await Assert.ThrowsAsync<PrivateContentException>(() => client.Complete(Ready, Seen, [], "测试", null, _ => { }, default, sample));
        await Assert.ThrowsAsync<PrivateContentException>(() => client.CompilePersona(Ready with { Personas = [new("a", sample)] }, default));
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData("authenticator")]
    [InlineData("私钥")]
    [InlineData("机密.env")]
    [InlineData("隐私浏览")]
    [InlineData("验证码")]
    [InlineData("Windows 凭据")]
    public void SensitiveBackgroundBlocksEvenUnrelatedTitles(string word)
    {
        var seen = Perception.Describe(DateTime.UnixEpoch, "", 7, [.. Seen.Windows, new(8, 2, word, "tool")]);
        var safe = SharingPolicy.Filter(seen, Ready with { Titles = true });
        Assert.True(safe.Private);
        Assert.Empty(safe.Windows);
        Assert.Equal(0, safe.Active);
        Assert.Empty(safe.Process);
        Assert.True(SharingPolicy.PasswordControl("Edit", 0x20));
        Assert.True(SharingPolicy.PasswordControl("RichEdit50W", 0x50200020));
        Assert.False(SharingPolicy.PasswordControl("Button", 0x20));
    }

    [Fact]
    public void DamagedConfigurationCannotBeOverwrittenBySavingSound()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{");
            var config = new AiConfigFile(file, x => x, x => x);
            Assert.ThrowsAny<JsonException>(() => config.Load());
            Assert.Throws<InvalidDataException>(() => config.Save(Ready));
            Assert.Equal("{", File.ReadAllText(file));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task BackoffAndQuotaPrecedeTheMockTransport()
    {
        var transport = new Transport();
        using var client = new OpenAiClient(transport);
        var policy = new Outreach();
        async Task Attempt(double time, bool allowed = true)
        {
            policy.Update(time, false);
            if (!policy.TryBegin(time, allowed, 1)) return;
            var reply = await client.Complete(SharingPolicy.ForTurn(Ready, true), Seen, [], "问候", null, _ => { }, default);
            if (!reply.Silent) policy.Delivered(time);
        }
        await Attempt(0, false);
        Assert.Empty(transport.Bodies);
        await Attempt(0);
        await Attempt(120);
        Assert.Single(transport.Bodies);
        await Attempt(240);
        Assert.Equal(2, transport.Bodies.Count);
        await Attempt(360);
        await Attempt(480);
        Assert.Equal(2, transport.Bodies.Count);
        policy.Engaged(500);
        await Attempt(620);
        Assert.Equal(3, transport.Bodies.Count);
    }

    [Fact]
    public void QuietCancelsPendingMovementAndTimeoutStopsEvenAChainedHold()
    {
        var pet = new PetMotion(new(), .5f, new(1920,1040));
        var actions = new CompanionActions();
        void Tick(double time, bool quiet) => actions.Tick(time, pet, default, true, true, default, 0,
            i => { pet.Choose(Travel.Walk); return true; }, () => { }, quiet);
        actions.Enqueue([new("walk")], Seen, 0);
        Tick(0, true);
        Assert.False(actions.Locked(0));
        Assert.Equal(Travel.Stand, pet.Mode);
        actions.Enqueue([new("walk"),new("sit")], Seen, 1);
        Tick(1, false);
        Assert.Equal(Travel.Walk, pet.Mode);
        Tick(42, false);
        Assert.False(actions.Locked(42));
        Assert.Equal(Travel.Stand, pet.Mode);
    }

    [Fact]
    public void ActionOffersRespectDesktopAndCurrentPose()
    {
        var pet = new PetMotion(new(), .5f, new(1920,1040));
        var director = new ActionDirector(new CompanionEventBus(), _ => 0);
        string[] Offer() => ActionOffer.Available(pet, default, director, true, false, default);
        Assert.DoesNotContain("wave", Offer());
        Assert.DoesNotContain("swing_cursor", Offer());
        Assert.DoesNotContain("fly_to_window", Offer());
        Assert.DoesNotContain("come_near", Offer());
        Assert.Contains("sit", Offer());
        pet.Grab(pet.Center, 0);
        Assert.Empty(Offer());
    }

    [Fact]
    public void RelationshipSummaryHasNoRawData()
    {
        var memory = new PetMemory(DateTimeOffset.Now, DateTimeOffset.Now) { TotalChats = 247, Notes = ["never-send"] };
        var summary = SharingPolicy.DescribeState(new(-.6f, .3f, .8f, 0), .23f, Interaction.Shake, memory);
        Assert.Contains("摇晃", summary);
        Assert.Contains("熟悉", summary);
        Assert.DoesNotContain("247", summary);
        Assert.DoesNotContain("never-send", summary);
    }

    [Fact]
    public async Task NoClientWorkWhenDisabledOrCancelled()
    {
        var handler = new Transport();
        using var client = new OpenAiClient(handler);
        var off = Ready with { Enabled = false };
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Models(off, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CompilePersona(off, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Complete(off, Seen, [], "", null, _ => { }, default));
        Assert.Empty(handler.Bodies);
        using var cancel = new CancellationTokenSource();
        handler.BeforeReturn = cancel.Cancel;
        handler.Status = HttpStatusCode.BadRequest;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.Complete(Ready with { Vision = true }, Seen, [], "", [1], _ => { }, cancel.Token));
        Assert.Single(handler.Bodies);
    }

    [Fact]
    public async Task AutomaticBudgetCountsPhysicalPostsEvenIfServiceFails()
    {
        var transport = new Transport { Status = HttpStatusCode.BadRequest };
        using var client = new OpenAiClient(transport);
        var s = SharingPolicy.ForTurn(Ready with { Official = true }, true);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.Complete(s, Seen, [], "", null, _ => { }, default));
        Assert.Single(transport.Bodies);
        Assert.Equal(256, s.MaxTokens);
    }

    [Theory]
    [InlineData("好[ACT:wave][ACT:si")]
    [InlineData("好[ACT:lower_right:0,0]")]
    [InlineData("好[FEEL:999]")]
    [InlineData("好[VIBE:Play][VIBE:Sleepy]")]
    [InlineData("好[ACT:wave][ACT:wave][ACT:wave][ACT:wave][ACT:wave]")]
    [InlineData("好[ACT:arbitrary:1]")]
    [InlineData("好[ACT:fly_to_window]")]
    [InlineData("好[ACT:jump][ACT:wave")]
    [InlineData("好[ACT:jump]后续正文")]
    [InlineData("好[ACT:jump[ACT:wave]]")]
    [InlineData("好[ACT:fly_to_window:[ACT:wave]][ACT:jump]")]
    [InlineData("好[ACT:jump<think>隐藏]</think>呀")]
    [InlineData("好</think>[ACT:jump]")]
    [InlineData("<think>漏出</reasoning>好[ACT:jump]")]
    [InlineData("好[ACT:jump][ACT:wave][ACT:sit][ACT:wave][ACT:wave]")]
    [InlineData("好<think>")]
    [InlineData("{\"text\":\"test\"}")]
    public async Task InvalidProtocolsHaveNoPartialCallbacks(string value)
    {
        string body = "data: " + JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = value } } } }) +
            "\n\ndata: [DONE]\n\n";
        using var client = new OpenAiClient(new Transport(body));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.Complete(Ready, Seen, [], "问", null, _ => Assert.Fail("leaked"), default));
    }

    [Fact]
    public void RedactedWindowActionsStayOutOfPrompt()
    {
        var seen = Seen with { Offered = ["fly_to_window", "fly_to_active_window", "wave", "tug_cursor", "invented"] };
        foreach (string prompt in new[] { seen.Prompt(Ready), (seen with { Private = true }).Prompt(Ready with { Titles = true }) })
        {
            Assert.Contains("[ACT:wave]", prompt);
            Assert.DoesNotContain("fly_to_", prompt);
            Assert.DoesNotContain("tug_cursor", prompt);
            Assert.DoesNotContain("invented", prompt);
        }
    }

    [Fact]
    public void UnknownTagDiscardsWholeGroupAtEverySplit()
    {
        const string text = "<think>隐藏</think>还不会呢。[FEEL:Joy][ACT:wave][ACT:jump_high][ACT:sit][VIBE:Play]";
        for (int i = 0; i <= text.Length; i++)
        {
            var f = new ReplyFilter();
            f.Feed(text[..i]);
            f.Feed(text[i..]);
            var reply = f.FinishValidated();
            Assert.Equal("还不会呢。", reply.Text);
            Assert.True(reply.ActionsDiscarded);
            Assert.Empty(reply.Actions);
            Assert.Equal(ResponseCue.None, reply.Cue);
            Assert.Equal(Atmosphere.None, reply.Vibe);
        }
    }

    [Theory]
    [InlineData("跳一下", "还不会跳呢。", "还不会跳呢。", false)]
    [InlineData("跳一下", "还不会呢。[ACT:jump]", "还不会呢。", true)]
    [InlineData("跳一下", "[ACT:jump]", "", true)]
    [InlineData("飞一下", "得有地方落脚呀。", "得有地方落脚呀。", false)]
    [InlineData("飞一下", "不能原地飞。[ACT:fly]", "不能原地飞。", true)]
    [InlineData("飞一下", "[ACT:fly]", "", true)]
    [InlineData("去右下角坐好", "这就去。[ACT:lower_right][ACT:sit]", "这就去。", false)]
    public async Task ManualTurnReachesTransportBeforeReplyValidation(string input, string output, string expected, bool denied)
    {
        var body = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = output } } } });
        var transport = new Transport(body);
        using var client = new OpenAiClient(transport);
        var callbacks = new List<string>();
        var reply = await client.Complete(Ready, Seen with { Offered = ["lower_right", "sit"] },
            [], input, null, callbacks.Add, default);
        using var sent = JsonDocument.Parse(Assert.Single(transport.Bodies));
        var messages = sent.RootElement.GetProperty("messages");
        Assert.Equal(input, messages[1].GetProperty("content").GetString());
        var prompt = messages[0].GetProperty("content").GetString()!;
        Assert.Contains("人设自然回应", prompt);
        Assert.Contains("做不到", prompt);
        Assert.Contains("[ACT:sit] 在落脚处坐下", prompt);
        Assert.DoesNotContain("[ACT:fly", prompt);
        Assert.Equal(expected, reply.Text);
        Assert.Equal(denied, reply.ActionsDiscarded);
        Assert.Equal(expected.Length == 0 ? [] : new[] { expected }, callbacks);
        if (input == "去右下角坐好") Assert.Equal(new[] { "lower_right", "sit" }, reply.Actions.Select(a => a.Name));
        else Assert.Empty(reply.Actions);
    }

    [Theory]
    [InlineData("好呀。密码：123456[ACT:fly]")]
    [InlineData("好呀。dummy-local-key[ACT:jump]")]
    public async Task CheckSensitiveBodyBeforeShorteningOrCallbacks(string output)
    {
        var body = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = output } } } });
        using var client = new OpenAiClient(new Transport(body));
        await Assert.ThrowsAsync<PrivateContentException>(() =>
            client.Complete(Ready with { Short = true, Limit = 2 }, Seen, [], "问", null, _ => Assert.Fail("leaked"), default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("data: {\"choices\":[{\"finish_reason\":\"length\"}]}")]
    public async Task UnknownTagDoesNotRescueUnfinishedStream(string end)
    {
        using var client = new OpenAiClient(new Transport(
            "data: {\"choices\":[{\"delta\":{\"content\":\"好[ACT:jump]\"}}]}\n" + end));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.Complete(Ready, Seen, [], "问", null, _ => Assert.Fail("leaked"), default));
    }

    [Fact]
    public void TagsSurviveEverySplitAndDoNotReachChat()
    {
        const string text = "别担心。[FEEL:Comfort][VIBE:Relax][ACT:lower_right][ACT:sit]";
        for (int split = 0; split <= text.Length; split++)
        {
            var filter = new ReplyFilter();
            filter.Feed(text[..split]); filter.Feed(text[split..]);
            var answer = filter.FinishValidated();
            Assert.Equal("别担心。", answer.Text);
            Assert.Equal(ResponseCue.Comfort, answer.Cue);
            Assert.Equal(Atmosphere.Relax, answer.Vibe);
            Assert.Equal(new[] { "lower_right", "sit" }, answer.Actions.Select(a => a.Name));
        }
        var tooLong = new ReplyFilter(30);
        tooLong.Feed(new string('a', 4097));
        Assert.Throws<InvalidDataException>(() => tooLong.FinishValidated());
    }

    [Fact]
    public async Task HundredReversedReplyPairsOnlyAdmitTheLatestAuthorizedTurn()
    {
        using var transport = new ReversedReplies();
        using var client = new OpenAiClient(transport);
        var gate = new TurnGate();
        for (int i = 0; i < 100; i++)
        {
            var first = gate.Begin(All, false);
            var pending = client.Complete(Ready, Seen, [], "之前", null, _ => { }, default);
            var latest = gate.Begin(All, false);
            var reply = await client.Complete(Ready, Seen, [], "现在", null, _ => { }, default);
            Assert.False(reply.Silent);
            Assert.True(gate.Current(latest, All, true, false, false));
            Assert.False(pending.IsCompleted);
            if (i % 2 == 0) gate.Revoke();
            transport.FinishFirst();
            Assert.False((await pending).Silent);
            Assert.False(gate.Current(first, All, true, false, false));
            Assert.Equal(i % 2 != 0, gate.Current(latest, All, true, false, false));
        }
        Assert.Equal(200, transport.Sent);
    }

    sealed class ReversedReplies : HttpMessageHandler
    {
        public int Sent { get; private set; }
        TaskCompletionSource<HttpResponseMessage>? pending;
        static HttpResponseMessage Reply() => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"content":"好呀"}}]}""")
        };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (++Sent % 2 == 0) return Task.FromResult(Reply());
            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return pending.Task.WaitAsync(token);
        }
        public void FinishFirst() => pending!.SetResult(Reply());
    }

    [Fact]
    public void OldCompletionsAndAuthorityChangesAreRejected()
    {
        var gate = new TurnGate();
        var first = gate.Begin(All, true);
        var second = gate.Begin(All, false);
        Assert.True(gate.Current(second, All, true, false, true));
        Assert.False(gate.Current(first, All, true, false, false));
        Assert.False(gate.Current(second, All, false, false, false));
        Assert.False(gate.Current(second, All, true, true, false));
        Assert.False(gate.Current(second, All with { Mouse = false }, true, false, false));
        gate.Revoke();
        Assert.False(gate.Current(second, All, true, false, false));
        var automatic = gate.Begin(All, true);
        Assert.False(gate.Current(automatic, All, true, false, true));
    }

    [Fact]
    public void ComfortIsRealBoundedAndRespectsTheSwitch()
    {
        var emotion = new Emotion();
        var local = DateTimeOffset.UnixEpoch;
        emotion.Advance(0, local, false, true);
        emotion.Observe(new Touched(Gesture.Shake));
        var mood = new CompanionMood();
        var reply = new CompanionReply("好", [], ResponseCue.Comfort, Atmosphere.Focus);
        var before = emotion.Current;
        mood.Respond(reply, 1, false, emotion);
        Assert.Equal(before, emotion.Current);
        Assert.Equal(Atmosphere.None, mood.Active(1));
        mood.Respond(reply, 1, true, emotion);
        var after = emotion.Current;
        Assert.InRange(before.Guard - after.Guard, .14f, .16f);
        Assert.True(after.Mood > before.Mood);
        for (int i = 0; i < 20; i++) mood.Respond(reply, 1, true, emotion);
        Assert.Equal(after, emotion.Current);
        emotion.Advance(31, local, false, true);
        float guard = emotion.Current.Guard;
        emotion.Respond(ResponseCue.Comfort);
        Assert.True(emotion.Current.Guard < guard);
        emotion.Advance(1, local, false, false);
        emotion.Respond(ResponseCue.Joy);
        Assert.Equal(default, emotion.Current);
    }

    [Theory]
    [InlineData(Atmosphere.SelfPlay)]
    [InlineData(Atmosphere.StayNear)]
    [InlineData(Atmosphere.Play)]
    [InlineData(Atmosphere.Relax)]
    [InlineData(Atmosphere.Focus)]
    [InlineData(Atmosphere.Sleepy)]
    public void VibesExpireYieldAndCancel(Atmosphere vibe)
    {
        var mood = new CompanionMood();
        mood.Respond(new("好", [], Vibe: vibe), 10, true, new());
        Assert.Equal(vibe, mood.Active(909));
        Assert.Equal(Atmosphere.None, mood.Active(10, true));
        Assert.Equal(Atmosphere.None, mood.Active(910));
        mood.Respond(new("好", [], Vibe: Atmosphere.Cancel), 911, true, new());
        Assert.Equal(Atmosphere.None, mood.Active(912));
        Assert.Equal(Weights.Neutral, mood.Bias(Weights.Neutral, 912, false));
    }

    [Fact]
    public void CooldownBackoffInteractionAndRollingQuota()
    {
        Outreach policy = new();
        Assert.False(policy.TryBegin(0, false, 1));
        Assert.False(policy.TryBegin(0, true, 0));
        Assert.Equal(6, policy.Budget(0));
        Assert.True(policy.TryBegin(0, true, 1));
        policy.Delivered(1);
        policy.Update(121, false);
        Assert.False(policy.TryBegin(150, true, 1));
        Assert.True(policy.TryBegin(241, true, 1));
        policy.Delivered(242);
        policy.Update(362, false);
        Assert.False(policy.TryBegin(490, true, 1));
        policy.Engaged(500);
        foreach (int time in new[] { 620, 740, 860, 980 }) Assert.True(policy.TryBegin(time, true, 1));
        Assert.False(policy.TryBegin(1100, true, 1));
        Assert.Equal(0, policy.Budget(1100));
        Assert.True(policy.TryBegin(3600, true, 1));
        for (int i = 3600; i < 3800; i++) Assert.False(policy.Update(i, true));
        Assert.True(policy.Update(3800, false));
        Assert.False(policy.Update(3801, false));
    }

    [Theory]
    [InlineData("lower_right")]
    [InlineData("lower_left")]
    [InlineData("come_near")]
    public void MoveToSemanticPlaceThenSitOnOffsetScreen(string command)
    {
        var pet = new PetMotion(new(), .5f, new(1920,1040));
        var a = new DesktopRect(0, 0, 1920, 1040);
        var b = new DesktopRect(-1600, -1100, 0, 0);
        pet.SetDesktop(DesktopTopologyBuilder.Build(new(new(-1600,-1100,1920,1040),
            [new(a,a,true,1,"A"),new(b,b,false,1.5f,"B")], [], false)));
        pet.RestorePosition(new("B", 1.5f, .5f, 1));
        var actions = new CompanionActions();
        actions.Enqueue([new(command),new("sit")], Seen, 0);
        for (int i = 0; i < 700; i++)
        {
            actions.Tick(i / 60d, pet, default, true, true, new(-1200,-400), 0, intent =>
            {
                if (intent != Intent.Rest) return false;
                pet.Choose(Travel.Sit);
                return true;
            }, () => { });
            pet.Step(1f/60);
        }
        Assert.Equal(Travel.Sit, pet.Mode);
        Assert.True(pet.Grounded);
        Assert.True(b.Contains(pet.Center));
        Assert.InRange(pet.Center.X, command switch { "lower_right" => -210, "lower_left" => -1599, _ => -1190 },
            command switch { "lower_right" => -1, "lower_left" => -1390, _ => -960 });
    }
}
