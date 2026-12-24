using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using DesktopPet.Platform.Windows;
using DesktopPet.World;
using Xunit;

namespace DesktopPet.Tests;

public class AiTests
{
    static readonly AiSettings Settings = new() { Enabled = true, Titles = true, Vision = true, BaseUrl = "https://relay.invalid", Model = "desk", Key = "dummy-local-value" };
    static Perception Seen => Perception.Describe(new(2026, 12, 18, 1, 2, 3), "坐在窗框", 51,
        [new(50, 12, "项目 - Code", "code"), new(51, 13, "文稿", "editor")]);
    [Theory]
    [InlineData("https://relay.invalid", "")]
    [InlineData("https://relay.invalid/", "")]
    [InlineData("https://relay.invalid/v1/", "")]
    [InlineData("https://relay.invalid/v1/chat/completions", "")]
    [InlineData("https://relay.invalid/chat/completions/", "")]
    [InlineData("https://relay.invalid/v1/models", "")]
    [InlineData("https://relay.invalid/proxy/v1", "/proxy")]
    [InlineData("https://relay.invalid/a/b/models/", "/a/b")]
    public void Endpoints(string input, string prefix)
    {
        var endpoints = ApiEndpoints.Parse(input)!;
        Assert.Equal("https://relay.invalid" + prefix + "/v1/models", endpoints.Models.AbsoluteUri);
        Assert.Equal("https://relay.invalid" + prefix + "/v1/chat/completions", endpoints.Chat.AbsoluteUri);
    }
    [Fact]
    public void InvalidAddressesAndMissingKeyStayLocal()
    {
        Assert.Null(ApiEndpoints.Parse("file:///tmp"));
        Assert.Null(ApiEndpoints.Parse("https://name:secret@proxy.invalid"));
        Assert.Null(ApiEndpoints.Parse("https://relay.invalid?key=example"));
        Assert.NotNull(ApiEndpoints.Parse("http://127.0.0.1:1234/v1"));
        Assert.False(new AiSettings().Ready);
        Assert.False((Settings with { Key = "" }).Ready);
        Assert.False((Settings with { Enabled = false }).Ready);
        Assert.Equal("api.deepseek.com", (Settings with { Official = true }).Api!.Chat.Host);
    }
    [Theory]
    [InlineData("哼，看我！[ACT:push_window]", "哼，看我！", "push_window")]
    [InlineData("[SILENT][ACT:fly_to_active_window][ACT:sit]", "", "fly_to_active_window,sit")]
    [InlineData(" [ACT:walk] ", "", "walk")]
    [InlineData("[silent]不能出声[ACT:sleep]", "", "sleep")]
    [InlineData("前<think>不能看[ACT:sleep]<THINK>也不行</THINK></think>后[ACT:wake_up]", "前后", "wake_up")]
    [InlineData("<think>保密</think>你[ACT:fly_to_window:代码]好", "你好", "fly_to_window")]
    [InlineData("这边<think>绝不显示", "这边", "")]
    [InlineData("这边[ACT:bad]", "这边", "")]
    [InlineData("这边[ACT:fly_to_window:[项目]工作]", "这边", "fly_to_window")]
    [InlineData("看这[ACT:happy_tail][ACT:walk]", "看这", "happy_tail,walk")]
    [InlineData("好的[ACT:fly_to_window:<main>]", "好的", "fly_to_window")]
    [InlineData("好[ACT:walk<think>隐藏]秘密</think>呀", "好呀", "")]
    [InlineData("这边[ACT:si", "这边", "")]
    [InlineData("<think a='x'>隐藏\n[ACT:sit]</think>哼[ACT:walk:extra]", "哼", "")]
    [InlineData("[ACT:fly_to_window:  ]   [ACT:xyz]", "", "")]
    public void EveryStreamBoundaryIsSafe(string stream, string visible, string acts)
    {
        var filter = new ReplyFilter();
        foreach (char c in stream)
        {
            filter.Feed(c.ToString());
            Assert.StartsWith(filter.VisibleText, visible);
        }
        var result = filter.Finish();
        Assert.Equal(visible, result.Text);
        Assert.Equal(acts, string.Join(',', result.Actions.Select(a => a.Name)));
        Assert.Equal(visible == "", result.Silent);
    }
    [Fact]
    public void GraphemeLimitDoesNotLoseTrailingCommands()
    {
        var f = new ReplyFilter(3);
        f.Feed("甲🙂乙丙[ACT:fly_to_window:文稿:第一章]");
        Assert.Equal("甲🙂乙", f.VisibleText);
        Assert.Equal("文稿:第一章", Assert.Single(f.Finish().Actions).Target);
    }
    [Fact]
    public void MemoryIsBoundedByMessagesAndContainsOnlyVisibleReplies()
    {
        var memory = new ChatMemory();
        for (int i = 0; i < 15; i++) memory.Commit(20, i.ToString(), new("好的", []));
        Assert.Equal(20, memory.Snapshot(50).Length);
        Assert.Equal("5", memory.Snapshot(20)[0].Text);
        memory.Commit(20, null, new("", [new("walk")]));
        Assert.Equal(20, memory.Snapshot(20).Length);
        Assert.Empty(memory.Snapshot(0));
        Assert.Empty(memory.Snapshot(20));
        Assert.Equal(50, (Settings with { HistoryCount = 90 }).Normalize().HistoryCount);
        Assert.Equal(0, (Settings with { Context = false }).Capacity);
    }
    [Fact]
    public void ConfigRoundTripUsesCurrentUserEncryption()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var store = new AiConfigFile(path, WindowsSecrets.Protect, WindowsSecrets.Unprotect);
            Assert.False(store.Load().Ready);
            var s = Settings with { Selected = 2, Personas = [.. Settings.Personas, new("小龙", "你是小龙。")] };
            store.Save(s);
            Assert.DoesNotContain(s.Key, File.ReadAllText(path));
            var copy = store.Load();
            Assert.Equal(s.Key, copy.Key);
            Assert.Equal("小龙", copy.Personas[copy.Selected].Name);
            Assert.DoesNotContain(s.Key, copy.ToString());
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void NicknameMigratesAndPersistsPerPersona()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, """{"personas":[{"name":"旧预设","prompt":"安静陪伴"}]}""");
            var store = new AiConfigFile(path, x => x, x => x);
            var legacy = store.Load();
            Assert.Equal("Liora", legacy.Personas[0].Nickname);
            store.Save(legacy with { Selected = 1, Personas = [legacy.Personas[0], new("新预设", "爱讲故事", "  小霜  ")] });
            var copy = store.Load();
            Assert.Equal("Liora", copy.Personas[0].Nickname);
            Assert.Equal("小霜", copy.Personas[copy.Selected].Nickname);
            Assert.Equal("爱讲故事", copy.Personas[1].Prompt);
            Assert.Equal("Liora", Persona.CleanNickname("   "));
            Assert.Equal("小 霜", Persona.CleanNickname("小\n霜"));
            Assert.True(new Persona("预设", "提示", new string('龙', 17)).NicknameTooLong());
            Assert.False(new Persona("预设", "提示", new string('龙', 15) + "🐉").NicknameTooLong());
            Assert.DoesNotContain("你的桌宠昵称", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task OnlySelectedNicknameTravelsWithPersonaAndNeverWithOfferingsOrJournal()
    {
        var stub = new Stub((200, Final), (200, Final), (200, Final), (200, Final), (200, Final));
        using var api = new OpenAiClient(stub);
        var s = Settings with { Selected = 1, Personas = [new("旧", "旧提示", "旧昵称"), new("私人预设名", "爱讲故事", "小霜")] };
        await api.Complete(s, Seen, [], "你好", null, _ => { }, default);
        await api.Complete(SharingPolicy.ForTurn(s, true), Seen, [], "观察", null, _ => { }, default);
        await api.CompilePersona(s, default);
        await api.Complete(s with { OfferingOnly = true }, Seen, [], "分享", null, _ => { }, default);
        await api.Polish(s, "摘要", default);
        Assert.Equal(5, stub.Requests.Count);
        for (int i = 0; i < stub.Requests.Count; i++)
        {
            using var json = JsonDocument.Parse(stub.Requests[i]);
            var messages = json.RootElement.GetProperty("messages");
            var contents = messages.EnumerateArray().Select(m => m.GetProperty("content").GetString()!).ToArray();
            var all = string.Join(" ", contents);
            Assert.DoesNotContain("私人预设名", all);
            Assert.DoesNotContain("旧昵称", all);
            Assert.DoesNotContain("旧提示", all);
            if (i < 3)
            {
                string persona = contents[i == 2 ? 1 : 0];
                Assert.Contains("爱讲故事", persona);
                Assert.Contains("小霜", persona);
            }
            else
            {
                Assert.DoesNotContain("小霜", all);
                Assert.DoesNotContain("爱讲故事", all);
            }
        }
    }

    [Fact]
    public async Task SensitiveNicknameIsBlockedBeforeTransport()
    {
        var stub = new Stub();
        using var api = new OpenAiClient(stub);
        var s = Settings with { Personas = [new("预设", "安静陪伴", Settings.Key)] };
        await Assert.ThrowsAsync<PrivateContentException>(() => api.Complete(s, Seen, [], "你好", null, _ => { }, default));
        await Assert.ThrowsAsync<PrivateContentException>(() => api.CompilePersona(s, default));
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public void WindowsJpegFromSyntheticPixelsOnly()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pixels = new byte[1024 * 576 * 4];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i / 4 % 255);
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            byte[]? jpeg = MonitorJpeg.Encode(pin.AddrOfPinnedObject(), 1024, 576);
            Assert.NotNull(jpeg);
            Assert.Equal(0xff, jpeg[0]);
            Assert.Equal(0xd8, jpeg[1]);
            Assert.Equal(0xd9, jpeg[^1]);
            Assert.InRange(jpeg.Length, 500, 70_000);
        }
        finally { pin.Free(); }
    }

    [Theory]
    [InlineData("密码")]
    [InlineData("pASSword")]
    [InlineData("登录")]
    [InlineData("银行")]
    [InlineData("支付")]
    [InlineData("Bitwarden")]
    [InlineData("1Password")]
    [InlineData("KeePass")]
    [InlineData("InPrivate")]
    [InlineData("无痕")]
    public void BackgroundSecretsVetoAndRedact(string word)
    {
        var desktop = Perception.Describe(DateTime.Now, "安静", 51, [.. Seen.Windows, new(56, 8, "秘密" + word, "app")]);
        Assert.True(desktop.Private);
        Assert.DoesNotContain("秘密", desktop.Prompt(Settings));
        Assert.Equal(51, desktop.Active);
        Assert.Equal(50, desktop.Resolve(new("fly_to_window", "code"))!.Handle);
    }
    sealed class Stub(params (int Status, string Body)[] responses) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            var reply = responses[Requests.Count];
            Requests.Add(request.Content == null ? request.RequestUri!.AbsolutePath :
                await request.Content.ReadAsStringAsync(cancellationToken));
            return new((HttpStatusCode)reply.Status) { Content = new StringContent(reply.Body, Encoding.UTF8) };
        }
    }
    [Fact]
    public async Task SilentSseDoesNotInvokeTextCallback()
    {
        var stub = new Stub((200, """
            data: {"choices":[{"delta":{"content":"[SI","reasoning_content":"不要说话"}}]}
            data: {"choices":[{"delta":{"content":"LENT][ACT:fly_to_active_window][ACT:sit]"}}]}
            data: [DONE]
            """));
        using var client = new OpenAiClient(stub);
        var result = await client.Complete(Settings, Seen, [], "观察", null, _ => Assert.Fail("Silent turn reached bubble"), default);
        Assert.True(result.Silent);
        Assert.Equal(new[] { "fly_to_active_window", "sit" }, result.Actions.Select(a => a.Name));
    }
    [Fact]
    public async Task IncompleteStreamCannotDispatchActions()
    {
        var stub = new Stub((200, """data: {"choices":[{"delta":{"content":"[ACT:tug_cursor]"}}]}"""));
        using var client = new OpenAiClient(stub);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.Complete(Settings, Seen, [], "消息", null, _ => { }, default));
    }
    [Fact]
    public async Task DeepSeekThinkingAndCustomPet()
    {
        var stub = new Stub((200, Final), (200, Final));
        using var client = new OpenAiClient(stub);
        var s = Settings with { Official = true, Personas = [new("custom", "Original custom persona")] };
        await client.Complete(s, Seen, [], "Hi", null, _ => { }, default);
        await client.Complete(s with { Effort = "high" }, Seen, [], "Hi", null, _ => { }, default);
        Assert.Contains("\"type\":\"disabled\"", stub.Requests[0]);
        Assert.Contains("Original custom persona", stub.Requests[0]);
        Assert.Contains("\"type\":\"enabled\"", stub.Requests[1]);
        Assert.Contains("\"reasoning_effort\":\"high\"", stub.Requests[1]);
    }

    const string Final = """{"choices":[{"message":{"reasoning_content":"绝密","content":"你好[ACT:tilt_head]"}}]}""";

    [Fact]
    public async Task CompileOnlySendsPersonaOnceEvenOnFailure()
    {
        var stub = new Stub((200, Final), (400, "max_tokens"));
        using var api = new OpenAiClient(stub);
        await Assert.ThrowsAsync<InvalidOperationException>(() => api.CompilePersona(Settings with { Key = "" }, default));
        var answer = await api.CompilePersona(Settings, default);
        Assert.Equal("你好[ACT:tilt_head]", answer);
        using var json = JsonDocument.Parse(Assert.Single(stub.Requests));
        var root = json.RootElement;
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal(.3, root.GetProperty("temperature").GetDouble());
        var messages = root.GetProperty("messages");
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal(BehaviorRecipe.Instruction, messages[0].GetProperty("content").GetString());
        Assert.Equal(Settings.Personas[0].ForApi(), messages[1].GetProperty("content").GetString());
        await Assert.ThrowsAsync<HttpRequestException>(() => api.CompilePersona(Settings, default));
        Assert.Equal(2, stub.Requests.Count);
    }

    [Fact]
    public async Task BriefIsOnlyOnTheCurrentSystemMessage()
    {
        var stub = new Stub((200, Final), (200, Final));
        using var api = new OpenAiClient(stub);
        var history = new ChatMemory();
        for (int i = 0; i < 30; i++) history.Commit(50, i.ToString(), new("回复", []));
        var snapshot = history.Snapshot(20);
        const string note = "相识第1天，喜欢茉莉茶";
        var reply = await api.Complete(Settings, Seen, snapshot, "消息", null, _ => { }, default, note);
        history.Commit(20, "消息", reply);
        await api.Complete(Settings, Seen, history.Snapshot(20), "下一条", null, _ => { }, default);
        using var json = JsonDocument.Parse(stub.Requests[0]);
        var messages = json.RootElement.GetProperty("messages");
        Assert.Equal(22, messages.GetArrayLength());
        Assert.Equal(Seen.Prompt(Settings) + "\n" + note, messages[0].GetProperty("content").GetString());
        Assert.DoesNotContain(history.Snapshot(50), x => x.Text.Contains(note));
        using var next = JsonDocument.Parse(stub.Requests[1]);
        Assert.DoesNotContain(next.RootElement.GetProperty("messages").EnumerateArray(), m => m.GetProperty("content").GetString()!.Contains(note));
    }
    [Fact]
    public async Task ModelDiscoveryAndRealSseFragments()
    {
        string Delta(string s) => "data: " + JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = s, reasoning_content = "不可见" } } } }) + "\n\n";
        var stub = new Stub((200, """{"data":[{"id":"beta"},{"id":"alpha"}]}"""),
            (200, Delta("<th") + Delta("ink>隐藏") + Delta("</think>嗨[AC") + Delta("T:walk]呀") + "data: [DONE]\n\n"));
        using var api = new OpenAiClient(stub);
        Assert.Equal(new[] { "alpha", "beta" }, await api.Models(Settings, default));
        Assert.Equal("/v1/models", stub.Requests[0]);
        List<string> updates = [];
        var result = await api.Complete(Settings, Seen, [], "问候", null, updates.Add, default);
        Assert.Equal(new[] { "嗨", "嗨呀" }, updates);
        Assert.Equal("walk", result.Actions.Single().Name);
    }
    [Fact]
    public async Task RetryTextOnlyThenRememberTheModel()
    {
        var stub = new Stub((400, "image_url unsupported"), (200, Final), (200, Final));
        using var api = new OpenAiClient(stub);
        var result = await api.Complete(Settings, Seen, [], "看", [1,2,3], _ => { }, default);
        Assert.False(api.AcceptsImages(Settings));
        Assert.Equal("你好", result.Text);
        Assert.Contains("image_url", stub.Requests[0]);
        Assert.Contains("data:image/jpeg;base64,AQID", stub.Requests[0]);
        await api.Complete(Settings, Seen, [], "看", [1], _ => { }, default);
        foreach (string text in stub.Requests.Skip(1))
        {
            Assert.DoesNotContain("image_url", text);
            var prompt = JsonDocument.Parse(text).RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
            Assert.Contains("文稿", prompt);
            Assert.Contains("坐在窗框", prompt);
            Assert.Contains("editor", prompt);
            Assert.Contains("2026-12-18", prompt);
            Assert.Contains("30 字", prompt);
            foreach (string action in CompanionCommand.Names) Assert.Contains("[ACT:" + action, prompt);
        }
    }
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task NeverUploadVetoedImages(bool vision, bool veto)
    {
        var stub = new Stub((200, Final));
        using var api = new OpenAiClient(stub);
        await api.Complete(Settings with { Vision = vision }, Seen with { Private = veto }, [], "你好", [1], _ => { }, default);
        Assert.DoesNotContain("image_url", stub.Requests.Single());
    }
    [Fact]
    public async Task ReasoningAndOutputCompatibility()
    {
        var stub = new Stub((400, "use max_completion_tokens"), (422, "reasoning_effort unsupported"), (200, Final));
        using var api = new OpenAiClient(stub);
        var s = Settings with { Effort = "low", MaxTokens = 80, Short = false, Context = false };
        await api.Complete(s, Seen, [new("assistant","stale")], "问", null, _ => { }, default);
        Assert.Contains("\"max_tokens\":80", stub.Requests[0]);
        Assert.Contains("\"reasoning_effort\":\"low\"", stub.Requests[1]);
        Assert.Contains("\"max_completion_tokens\":80", stub.Requests[2]);
        Assert.DoesNotContain("reasoning_effort", stub.Requests[2]);
        Assert.DoesNotContain("stale", stub.Requests[2]);
    }
    [Fact]
    public async Task NoRetryOrRemoteEchoOnBadCredentials()
    {
        var stub = new Stub((401, "secret body"));
        using var api = new OpenAiClient(stub);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => api.Complete(Settings, Seen, [], "问", [1], _ => { }, default));
        Assert.DoesNotContain("secret body", error.Message);
        Assert.Single(stub.Requests);
    }
}
