#if DEBUG
using System;
using System.Net;
using System.Net.Http;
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

    sealed class LocalAnswer : HttpMessageHandler
    {
        int turn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            const string chat = """
                data: {"choices":[{"delta":{"reasoning_content":"hidden","content":"<thi"}}]}

                data: {"choices":[{"delta":{"content":"nk>hidden</think>哼，窗台给你留着呢。[ACT:sit]"}}]}

                data: [DONE]

                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.Method == HttpMethod.Get ? """{"data":[{"id":"local-demo"}]}""" :
                    turn++ == 0 ? chat : """{"choices":[{"message":{"content":"[SILENT][ACT:sleep]"}}]}""")
            });
        }
    }

    void StartAiProbe()
    {
        var file = new AiConfigFile(ProjectSettings.GlobalizePath("res://.godot/ai-probe-" + Guid.NewGuid() + ".json"),
            _ => "dummy", _ => "dummy");
        ai = new CompanionSession(this, platform!, tray!, body, events, PhysicalState, new OpenAiClient(new LocalAnswer()), file,
            (state, _, _, _) => (Perception.Describe(DateTime.Now, state, 0, []), null));
    }
}
#endif
