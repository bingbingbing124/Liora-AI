#if DEBUG
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Companion;
using DesktopPet.Core.Ai;
using Godot;

namespace DesktopPet;

public partial class Main
{
    [System.Runtime.InteropServices.DllImport("user32")]
    static extern bool PostMessageW(nint hwnd, uint message, nint wparam, nint lparam);
    public void ClickProbeBubble()
    {
        if (!runtimeProbe || ai == null) return;
        foreach (var child in GetChildren())
        {
            if (child is not Window { Visible: true, Unfocusable: true, Title: "Liora" } bubble) continue;
            nint handle = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, bubble.GetWindowId());
            if (handle == 0) return;
            PostMessageW(handle, 0x201, 1, 0x200020);
            PostMessageW(handle, 0x202, 0, 0x200020);
            return;
        }
    }

    [DllImport("user32")] static extern bool ClientToScreen(nint hwnd, ref Vector2I point);

    // Only post to our own isolated, passive test windows. No global mouse or keyboard input.
    public bool ProbeHistory(string action, Vector2I point)
    {
        if (!runtimeProbe || fixtureAnswer == null || ai == null ||
            !OS.GetCmdlineUserArgs().Any(arg => arg is "--test-history" or "--test-nickname"))
            return false;
        var chat = ai.ProbeOverlay;
        if (action == "clear")
        {
            chat.Clear();
            chat.Invite();
            return true;
        }
        if (action is "fill" or "append")
        {
            for (int i = action == "fill" ? 1 : 11; i <= (action == "fill" ? 10 : 11); i++)
            {
                chat.WaitForReply($"第 {i} 次散步，走到哪儿了？");
                chat.Receive(i % 3 == 0 ? "我在窗台上歇一会儿，等你忙完再去下一站。" : $"今天走到第 {i} 扇窗啦。", false);
            }
            return true;
        }
        if (action is "outside" or "escape" or "hold")
        {
            chat.Update(action == "hold" ? 15 : 0, new AiSettings { Mute = true }, new(0,0,1920,1080),
                new(800,680,1100,1000), 930, action == "outside", point, action == "escape");
            return chat.Visible;
        }
        string title = action is "open" or "header" ? "Liora" : "Liora · 聊天记录";
        var window = GetChildren().OfType<Window>().FirstOrDefault(w => w.Visible && w.Unfocusable && w.Title == title);
        if (window == null) return false;
        nint handle = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
        if (handle == 0) return false;
        static nint Pack(Vector2I p) => (p.Y << 16) | (p.X & 65535);
        if (action is "open" or "scroll" or "down")
        {
            if (!ClientToScreen(handle, ref point)) return false;
            return PostMessageW(handle, 0x20A, (action == "down" ? -240 : 240) << 16, Pack(point));
        }
        return PostMessageW(handle, 0x201, 1, Pack(point)) && PostMessageW(handle, 0x202, 0, Pack(point));
    }

    sealed class LocalAnswer(string commands) : HttpMessageHandler
    {
        int turn, compilations;
        public int Requests;
        public bool DelayNext;
        public string? Expected, Result;
        public int Matched;
        public bool ProtocolReady, CheckIntents;
        public string[] Required = [];
        public string? Excluded;
        public TaskCompletionSource<HttpResponseMessage> Late = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool LateStarted;
        public bool SawFact, SawImage, ChatNickname, CompileNickname;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            if (request.Content is StreamContent body)
            {
                var bytes = body.ReadAsByteArrayAsync(ct).GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(bytes);
                var messages = doc.RootElement.GetProperty("messages");
                string system = messages[0].GetProperty("content").GetString()!;
                if (Expected != null && messages[messages.GetArrayLength() - 1].GetProperty("content").GetString() == Expected)
                {
                    ProtocolReady = (Required.Length > 0 ? Required : new[] { "wave", "breathe", "bow", "lower_right", "sit" })
                        .All(id => system.Contains($"[ACT:{id}]")) &&
                        !new[] { "jump", "fly", "tug_cursor", "push_window", "desk_office", "blink_tilt", "wing_flick" }.Any(id => system.Contains($"[ACT:{id}]"));
                    if (CheckIntents) ProtocolReady &= system.Contains("[VIBE:SelfPlay]") &&
                        system.Contains("[VIBE:Work]") && system.Contains("[VIBE:StayNear]") &&
                        !system.Contains("[ACT:companion_office]") &&
                        !system.Contains("[ACT:pounce_cursor]");
                    if (Excluded != null && system.Contains($"[ACT:{Excluded}]")) ProtocolReady = false;
                    Interlocked.Increment(ref Matched);
                }
                ChatNickname = system.Contains("小霜");
                SawFact = system.Contains("明天下午答辩") || system.Contains(@"\u7B54\u8FA9");
                SawImage = System.Text.Encoding.UTF8.GetString(bytes).Contains("data:image/jpeg");
                Array.Clear(bytes);
            }
            if (DelayNext)
            {
                DelayNext = false;
                Volatile.Write(ref LateStarted, true);
                return Late.Task;
            }
            if (request.Method == HttpMethod.Post && request.Content is StringContent)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(request.Content.ReadAsStringAsync(ct).GetAwaiter().GetResult());
                var messages = doc.RootElement.GetProperty("messages");
                CompileNickname = messages[1].GetProperty("content").GetString()!.Contains("小霜");
                if (messages[0].GetProperty("content").GetString() == Behavior.DayNote.Instruction)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"choices":[{"message":{"content":"亲昵"}}]}""")
                    });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(compilations++ == 0 ?
                        """{"choices":[{"message":{"content":"{\"weights\":{\"peek\":1.6},\"summary\":\"好奇又警惕\"}"}}]}""" :
                        """{"choices":[{"message":{"content":"invalid"}}]}""")
                });
            }
            if (Result != null)
            {
                var data = System.Text.Json.JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = Result } } } });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("data: " + data + "\n\ndata: [DONE]\n\n")
                });
            }
            const string chat = """
                data: {"choices":[{"delta":{"reasoning_content":"hidden","content":"<thi"}}]}

                data: {"choices":[{"delta":{"content":"nk>hidden</think>哼，窗台给你留着呢。[ACT:sit]"}}]}

                data: [DONE]

                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.Method == HttpMethod.Get ? """{"data":[{"id":"local-demo"}]}""" :
                    turn++ == 0 ? chat.Replace("[ACT:sit]", commands) : """{"choices":[{"message":{"content":"[SILENT][ACT:sleep]"}}]}""")
            });
        }
    }

    LocalAnswer? fixtureAnswer;
    int fixtureObservations;
    public int ProbeRequests() => fixtureAnswer?.Requests ?? -1;
    public int ProbeObservations() => fixtureObservations;
    [DllImport("kernel32")] static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32")] static extern nint GlobalFree(nint memory);
    public bool ProbeFileDrop()
    {
        if (!runtimeProbe || fixtureAnswer == null || !OS.GetCmdlineUserArgs().Contains("--test-sharing")) return false;
        var handle = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
        var name = ProjectSettings.GlobalizePath("res://.godot/drop.png");
        var bytes = System.Text.Encoding.Unicode.GetBytes(name + "\0\0");
        var block = GlobalAlloc(0x42, (nuint)(20 + bytes.Length));
        var data = GlobalLock(block);
        if (data == 0) { GlobalFree(block); return false; }
        Marshal.WriteInt32(data, 20);
        Marshal.WriteInt32(data, 16, 1);
        Marshal.Copy(bytes, 0, data + 20, bytes.Length);
        GlobalUnlock(block);
        if (PostMessageW(handle, 0x233, block, 0)) return true;
        GlobalFree(block);
        return false;
    }
    public bool CheckSharing(string stage)
    {
        if (!runtimeProbe || ai == null || fixtureAnswer == null) return false;
        switch (stage)
        {
            case "today": ai.Clock = () => new DateTimeOffset(2030,12,31,16,0,0,TimeSpan.FromHours(8)); return true;
            case "tomorrow": ai.Clock = () => new DateTimeOffset(2031,1,1,9,1,0,TimeSpan.Zero); return true;
            case "quiet": return ai.ProbeVisits == 0 && !ai.Speaking;
            case "asked": return ai.ProbeVisits == 1;
            case "enable": ai.ProbeEnable(); return ai.Running;
            case "inspect": return ai.Inspecting;
            case "pat": events.Publish(new Core.Events.Touched(Core.Gesture.Petting)); return true;
            case "defer": fixtureAnswer.DelayNext = true; return true;
            case "polishing": return Volatile.Read(ref fixtureAnswer.LateStarted);
            case "resume": return fixtureAnswer.Late.TrySetResult(new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"矜持"}}]}""")
            });
            case "select": ai.ProbeSelection(); return true;
            case "image": return fixtureAnswer.SawImage && ai.ProbeHistory == 0 &&
                ai.ProbeOverlay.ReviewCount == 0 && !ai.ProbeWaiting;
            case "late":
                fixtureAnswer.DelayNext = true;
                ai.ProbeTurn("我想聊聊答辩");
                return true;
            case "sent": return Volatile.Read(ref fixtureAnswer.LateStarted) && fixtureAnswer.SawFact &&
                ai.ProbeOverlay.ReviewCount == 0;
            case "removed": return ai.ProbeDeleted && !ai.ProbeWaiting && ai.ProbeHistory == 0 &&
                !ai.Speaking && !ai.OverlayVisible && ai.Mood.Active(Time.GetTicksUsec()/1e6) == Atmosphere.None;
            case "again": ai.ProbeTurn("再聊聊答辩"); return true;
            case "absent": return !ai.ProbeWaiting && !fixtureAnswer.SawFact;
            default: return false;
        }
    }
    // Advance only the isolated overlay, with synthetic window coordinates and no pointer writes.
    public bool ProbeBubbleTiming()
    {
        if (!runtimeProbe || fixtureAnswer == null || ai == null || !OS.GetCmdlineUserArgs().Contains("--test-bubbles"))
            return false;
        var chat = ai.ProbeOverlay;
        var windows = GetChildren().OfType<Window>().Where(w => w.Title == "Liora" && w.Unfocusable).ToArray();
        if (windows.Length != 2 || windows.Any(w => !w.Visible)) return false;
        var muted = new AiSettings { Mute = true };
        void Step(float dt, Vector2I mouse = default) =>
            chat.Update(dt, muted, new(0, 0, 1920, 1080), new(800, 680, 1100, 1000), 930, false, mouse);
        Step(.25f);
        foreach (var w in windows)
        {
            Step(12, w.Position + w.Size / 2);
            if (!chat.Visible || w.GetChild<Control>(0).Modulate.A < .99f) return false;
        }
        chat.Receive("。", automatic: true);
        if (windows[1].Visible) return false;
        Step(.05f);
        Step(.25f);
        if (!chat.FullyShown("。")) return false;
        Step(9.45f);
        int top = windows[0].Position.Y;
        Step(.15f);
        float alpha = windows[0].GetChild<Control>(0).Modulate.A;
        if (alpha is < .4f or > .6f || windows[0].Position.Y >= top) return false;
        Step(.16f);
        return !chat.Visible && windows.All(w => !w.Visible);
    }

    public bool CheckDialogue(string stage)
    {
        if (!runtimeProbe || fixtureAnswer == null || ai == null) return false;
        switch (stage)
        {
            case "nickname": return fixtureAnswer.ChatNickname && fixtureAnswer.CompileNickname;
            case "shake":
                emotion.Observe(new Core.Events.Touched(Core.Gesture.Shake));
                return emotion.Current.Guard > .7f;
            case "comfort":
                return emotion.Current.Guard is > .3f and < .65f && body.Mode == Core.Travel.Sit &&
                    body.Grounded && body.Center.X > 1700 && ai.Mood.Active(Time.GetTicksUsec() / 1e6) == Atmosphere.Relax;
            case "late":
                fixtureAnswer.DelayNext = true;
                ai.ProbeTurn("模拟过时的请求");
                return true;
            case "waiting":
                return Volatile.Read(ref fixtureAnswer.LateStarted) && ai.Thinking;
            case "replace":
                ai.ProbeTurn("新的请求");
                return true;
            case "release":
                if (ai.ProbeWaiting) return false;
                fixtureAnswer.Late.SetResult(new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"choices":[{"message":{"content":"过时回复[ACT:wave][VIBE:Play][FEEL:Joy]"}}]}""")
                });
                return true;
            case "clean":
                return !ai.ProbeWaiting && !ai.Speaking && ai.ProbeHistory == 3 &&
                    ai.Mood.Active(Time.GetTicksUsec() / 1e6) == Atmosphere.Relax && director.Current?.Id != "wave";
            case "off":
                ai.ProbeTurn("禁用后测试");
                return !ai.Running && !ai.ProbeWaiting && ai.ProbeHistory == 0 &&
                    ai.Mood.Active(Time.GetTicksUsec() / 1e6) == Atmosphere.None;
            default: return false;
        }
    }

    int reviewBefore, historyBefore, matchedBefore, motionStage;
    public bool ProbeFeedback(string stage, string input, string output, int history, int review)
    {
        if (!runtimeProbe || fixtureAnswer is not { } mock || ai == null ||
            !OS.GetCmdlineUserArgs().Contains("--test-feedback")) return false;
        switch (stage)
        {
            case "enable":
                ai.ProbeEnable();
                ai.ProbeOverlay.Clear();
                ai.Trace = true;
                events.Received += message =>
                {
                    if (message is Core.ActionStarted { Source: Core.ActionSource.Model } start)
                        motionStage = (motionStage, start.Id) switch
                        {
                            (0, "lower_right") => 1,
                            (2, "sit") when body.Grounded && body.CanResize && body.Center.X > 1700 => 3,
                            _ => -1
                        };
                    if (message is Core.ActionEnded { Source: Core.ActionSource.Model, Result: Core.ActionResult.Completed } end)
                        motionStage = (motionStage, end.Id) switch
                        {
                            (1, "lower_right") when body.Grounded && body.CanResize => 2,
                            (3, "sit") when body.Mode == Core.Travel.Sit => 4,
                            _ => -1
                        };
                };
                return ai.Running;
            case "auto": case "send": case "defer":
                reviewBefore = ai.ProbeOverlay.ReviewCount;
                historyBefore = ai.ProbeHistory;
                matchedBefore = mock.Matched;
                mock.Expected = input;
                mock.Result = output;
                mock.DelayNext = stage == "defer";
                if (mock.DelayNext) mock.Late = new(TaskCreationOptions.RunContinuationsAsynchronously);
                if (stage == "auto") ai.ProbeAutomatic();
                else ai.ProbeTurn(input);
                return ai.ProbeWaiting;
            case "sent": return Volatile.Read(ref mock.Matched) == matchedBefore + 1 && mock.ProtocolReady;
            case "timeout": ai.ProbeTimeout(); return true;
            case "release": return mock.Late.TrySetResult(new(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"迟到[ACT:sit][VIBE:Play]"}}]}""")
            });
            case "done":
                return !ai.ProbeWaiting && !ai.Speaking && ai.ProbeHistory == historyBefore + history &&
                    ai.ProbeOverlay.ReviewCount == reviewBefore + review &&
                    ai.Mood.Active(Time.GetTicksUsec() / 1e6) == Atmosphere.None &&
                    motionStage == (input == "sit" ? 4 : 0);
            default: return false;
        }
    }

    int dailyStep;
    public string ProbeIntent(string stage, string line, string answer)
    {
        if (!runtimeProbe || fixtureAnswer is not { } mock || ai == null || tray?.Autonomous != true ||
            !OS.GetCmdlineUserArgs().Contains("--test-intent")) return "failed";
        double now = Time.GetTicksUsec() / 1e6;
        if (stage == "enable")
        {
            ai.ProbeEnable();
            body.RestorePosition(new("", dpi, .5f, 1));
            for (int i = 0; i <= 30; i++) focusBuffer.Sample(now - 3 + i * .1, true, false);
            mock.CheckIntents = true;
            mock.Required = Core.ActionCatalog.Entries.Where(a => a.Allows(Core.ActionSource.Model) &&
                (a is Core.Performance { Daily: not null } || a.ShortDesk != null)).Select(a => a.Id).ToArray();
            return mock.Required.Length == 25 && ai.Running ? "ready" : "failed";
        }
        if (stage == "send")
        {
            // Hold the same physical conditions for unrelated utterances.
            body.RestorePosition(new("", dpi, .5f, 1));
            matchedBefore = mock.Matched;
            mock.Expected = line;
            mock.Result = answer;
            ai.ProbeTurn(line);
            return ai.ProbeWaiting ? "waiting" : "failed";
        }
        if (ai.ProbeWaiting) return "waiting";
        if (!focusBuffer.Reading || !mock.ProtocolReady || mock.Matched != matchedBefore + 1 ||
            mock.Requests != mock.Matched) return "failed";
        var mood = ai.Mood.Active(now);
        if (stage == "stop")
            return mood == Atmosphere.None && director.Desk == null && animation.Furniture?.Root.Visible != true &&
                director.OwnerResult is { Id: "companion_office", Result: Core.ActionResult.Interrupted } ? "done" : "failed";
        if (stage == "Work")
            return mood == Atmosphere.Work && director.Current?.Id == "companion_office" &&
                director.Desk is { Beat: Core.DeskBeat.Type, Time: > 1 } && animation.Furniture?.Root.Visible == true
                ? "done" : "waiting";
        if (stage == "StayNear")
            return mood == Atmosphere.StayNear && body.Grounded && !body.Navigating &&
                director.OwnerResult is { Id: "come_near", Result: Core.ActionResult.Completed } &&
                (body.Center - body.SafeGoal).Length() < 2 ? "done" : "waiting";
        if (stage == "Focus") return ai.Focused && !ai.Speaking && !ai.OverlayVisible ? "done" : "waiting";
        if (stage == "Cancel") return mood == Atmosphere.None && !ai.Speaking ? "done" : "waiting";
        bool solo = stage == "SelfPlay";
        if (solo && (mood != Atmosphere.SelfPlay || body.Center.X < 1700 || body.Mode != Core.Travel.Sit) ||
            !solo && !ai.Focused) return "waiting";
        string clip = solo ? "play_console" : "read_book";
        if (director.Sample is { Position: > 1.7f } sample && sample.Clip.Id == clip && animation.Props.Visible)
            return "capture";
        return director.OwnerResult is { Result: Core.ActionResult.Completed } end && end.Id == clip &&
            !animation.Props.Visible ? "done" : "waiting";
    }

    public string ProbeDaily(string stage, string line, string sequence)
    {
        if (!runtimeProbe || fixtureAnswer is not { } mock || ai == null ||
            !OS.GetCmdlineUserArgs().Contains("--test-daily")) return "failed";
        if (stage == "enable")
        {
            ai.ProbeEnable();
            body.RestorePosition(new("", dpi, .5f, 1));
            events.Received += message =>
            {
                if (message is not Core.ActionEnded { Source: Core.ActionSource.Model } end) return;
                if (mock.Excluded == end.Id && end.Result == Core.ActionResult.Denied) return;
                if (dailyStep < 0 || dailyStep >= mock.Required.Length || mock.Required[dailyStep] != end.Id ||
                    end.Result != Core.ActionResult.Completed ||
                    end.Id == "lower_right" && (!body.CanResize || body.Center.X < 1700) ||
                    end.Id == "seat_swing" && body.Mode != Core.Travel.Sit) dailyStep = -1;
                else dailyStep++;
            };
            return ai.Running ? "ready" : "failed";
        }
        if (stage == "send")
        {
            dailyStep = 0;
            matchedBefore = mock.Matched;
            // The corner fixture deliberately leaves too little room for a desk.
            if (sequence == "work_brief") body.RestorePosition(new("", dpi, .5f, 1));
            mock.Excluded = sequence == "unavailable" ? "drink_milk_tea" : null;
            mock.Required = mock.Excluded != null ? ["sit"] : sequence.Split(',');
            mock.Expected = line;
            mock.Result = "好呀。" + string.Concat(mock.Required.Select(id => $"[ACT:{id}]")) +
                (sequence == "work_brief" ? "[VIBE:Focus]" : "");
            if (mock.Excluded != null) mock.Result = "坐着先歇会儿。[ACT:sit][ACT:drink_milk_tea][VIBE:Play]";
            ai.ProbeTurn(line);
            return ai.ProbeWaiting ? "waiting" : "failed";
        }
        if (ai.ProbeWaiting) return "waiting";
        if (mock.Matched != matchedBefore + 1 || !mock.ProtocolReady || dailyStep < 0) return "failed";
        if (mock.Excluded != null)
            return dailyStep == 0 && director.Last?.Result == Core.ActionResult.Denied && !ai.Speaking &&
                ai.Mood.Active(Time.GetTicksUsec() / 1e6) == Atmosphere.None ? "done" : "waiting";
        if (director.Sample is { Position: > 1.7f } sample &&
            (sample.Clip.Prop == null || animation.Props.Visible)) return sample.Clip.Id;
        if (director.Desk is { Beat: Core.DeskBeat.Type, Time: > 1 } && animation.Furniture?.Root.Visible == true)
            return "work_brief";
        if (dailyStep == mock.Required.Length && !ai.Speaking && !animation.Props.Visible &&
            animation.Furniture?.Root.Visible != true) return "done";
        return "waiting";
    }

    void StartAiProbe()
    {
        // Match the synthetic input and mock transport with a fixed, non-fullscreen desktop.
        RebuildDesktop(M3Desktop());
        var file = new AiConfigFile(ProjectSettings.GlobalizePath("res://.godot/ai-probe-" + Guid.NewGuid() + ".json"),
            _ => "dummy", _ => "dummy");
        var args = OS.GetCmdlineUserArgs();
        var tags = args.Contains("--test-embodied") ? "[FEEL:Comfort][VIBE:Relax][ACT:lower_right][ACT:sit]" :
            args.Contains("--test-denied") ? "[ACT:push_window][ACT:sit]" :
            args.Contains("--test-denied-tug") ? "[ACT:tug_cursor][ACT:sit]" :
            args.Contains("--test-wave") ? "[ACT:wave][ACT:sit]" : "[ACT:sit]";
        fixtureAnswer = new LocalAnswer(tags);
        ai = new CompanionSession(this, platform!, tray!, body, events, PhysicalState, director, new OpenAiClient(fixtureAnswer), file,
            (state, _, _, _) =>
            {
                Interlocked.Increment(ref fixtureObservations);
                return (Perception.Describe(DateTime.Now, state, 0, []), null);
            });
    }
}
#endif
