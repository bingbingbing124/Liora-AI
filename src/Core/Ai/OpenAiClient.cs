using System;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Behavior;

namespace DesktopPet.Core.Ai;

public interface ICompanionClient : IDisposable
{
    Task<string[]> Models(AiSettings settings, CancellationToken token);
    Task<string> CompilePersona(AiSettings settings, CancellationToken token);
    bool AcceptsImages(AiSettings settings);
    Task<CompanionReply> Complete(AiSettings settings, Perception desktop, ChatLine[] history,
        string message, byte[]? jpeg, Action<string> onText, CancellationToken token, string brief = "");
}

public sealed class OpenAiClient(HttpMessageHandler? transport = null) : ICompanionClient
{
    // Write the data URL directly from a disposable byte buffer. There is no
    // immutable base64 string kept alive by the stream or the conversation.
    [JsonConverter(typeof(ImageWriter))]
    sealed record JpegUrl(byte[] Bytes);
    sealed class ImageWriter : JsonConverter<JpegUrl>
    {
        public override JpegUrl Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, JpegUrl value, JsonSerializerOptions options)
        {
            ReadOnlySpan<byte> prefix = "data:image/jpeg;base64,"u8;
            var utf8 = new byte[prefix.Length + Base64.GetMaxEncodedToUtf8Length(value.Bytes.Length)];
            try
            {
                prefix.CopyTo(utf8);
                Base64.EncodeToUtf8(value.Bytes, utf8.AsSpan(prefix.Length), out _, out int written);
                writer.WriteStringValue(utf8.AsSpan(0, prefix.Length + written));
            }
            finally { Array.Clear(utf8); }
        }
    }

    readonly HttpClient http = new(transport ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { MaxResponseContentBufferSize = 4_194_304 };
    readonly ConcurrentDictionary<(Uri, string), bool> textOnly = new();
    public bool AcceptsImages(AiSettings s) => s.Ready && s.Vision && !textOnly.ContainsKey((s.Api!.Chat, s.Model));

    static HttpRequestMessage Request(AiSettings s, HttpMethod method, Uri endpoint)
    {
        var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Key);
        return request;
    }

    public async Task<string[]> Models(AiSettings s, CancellationToken token)
    {
        using var req = Request(s, HttpMethod.Get, s.Api!.Models);
        using var response = await http.SendAsync(req, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        return doc.RootElement.GetProperty("data").EnumerateArray().Select(m => m.GetProperty("id").GetString())
            .OfType<string>().Where(id => id.Length is > 0 and <= 256).Distinct().Order().ToArray();
    }

    static bool CompletionTokens(AiSettings s) =>
        !s.Api!.Chat.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase) &&
        new[] { "gpt-5", "o1", "o3", "o4" }.Any(id => s.Model.StartsWith(id, StringComparison.OrdinalIgnoreCase));

    public async Task<string> CompilePersona(AiSettings s, CancellationToken token)
    {
        if (s.Api == null || s.Key.Length == 0 || s.Model.Length == 0) throw new InvalidOperationException();
        using var req = Request(s, HttpMethod.Post, s.Api.Chat);
        bool reasoning = CompletionTokens(s);
        var payload = new Dictionary<string, object>
        {
            ["model"] = s.Model, ["stream"] = false, [reasoning ? "max_completion_tokens" : "max_tokens"] = 1024,
            ["messages"] = new[] {
                new { role = "system", content = BehaviorRecipe.Instruction },
                new { role = "user", content = s.Personas[s.Selected].Prompt }
            }
        };
        if (!reasoning) payload["temperature"] = .3;
        if (s.Api.Chat.Host == "api.deepseek.com") payload["thinking"] = new { type = "disabled" };
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(req, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
            ?? throw new JsonException();
    }

    public async Task<CompanionReply> Complete(AiSettings s, Perception desktop, ChatLine[] history,
        string message, byte[]? jpeg, Action<string> onText, CancellationToken token, string brief = "")
    {
        if (!s.Ready) throw new InvalidOperationException();
        var endpoint = s.Api!.Chat;
        bool image = jpeg is { Length: > 0 } && !desktop.Private && AcceptsImages(s);
        bool deep = endpoint.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase);
        bool thinking = deep;
        bool effort = s.Effort.Length > 0 || !deep && s.Model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase);
        bool completionTokens = CompletionTokens(s);
        bool changedTokens = false, downgraded = false;
        string system = desktop.Prompt(s) + (brief.Length == 0 ? "" : "\n" + brief);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var messages = new List<object> { new { role = "system", content = system } };
            foreach (var line in history.TakeLast(s.Capacity)) messages.Add(new { role = line.Role, content = line.Text });
            object content = message;
            if (image)
                content = new object[] {
                    new { type = "text", text = message },
                    new { type = "image_url", image_url = new { url = new JpegUrl(jpeg!) } }
                };
            messages.Add(new { role = "user", content });
            var payload = new Dictionary<string, object>
            {
                ["model"] = s.Model, ["messages"] = messages, ["stream"] = true,
                [completionTokens ? "max_completion_tokens" : "max_tokens"] = s.MaxTokens
            };
            if (thinking) payload["thinking"] = new { type = s.Effort == "" ? "disabled" : "enabled" };
            if (effort) payload["reasoning_effort"] = s.Effort == "" ? "none" : s.Effort;
            using var request = Request(s, HttpMethod.Post, endpoint);
            request.Headers.Accept.Add(new("text/event-stream"));
            using var body = new MemoryStream();
            try
            {
                JsonSerializer.Serialize(body, payload);
                body.Position = 0;
                request.Content = new StreamContent(body);
                request.Content.Headers.ContentType = new("application/json");
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.UnsupportedMediaType)
                {
                    // Inspect only to classify validation errors. Never display or log a provider echo.
                    var error = (await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)).ToLowerInvariant();
                    if (!changedTokens && (error.Contains("max_tokens") || error.Contains("max_completion_tokens")))
                    { completionTokens = !completionTokens; changedTokens = true; continue; }
                    if (effort && (error.Contains("effort") || error.Contains("reasoning")))
                    { effort = false; continue; }
                    if (thinking && error.Contains("thinking")) { thinking = false; continue; }
                    if (image) { image = false; downgraded = true; continue; }
                    if (effort) { effort = false; continue; }
                    if (thinking) { thinking = false; continue; }
                }
                response.EnsureSuccessStatusCode();
                Array.Clear(body.GetBuffer());
                if (jpeg != null) Array.Clear(jpeg);
                var reply = await Read(response.Content, s.Short ? s.Limit : 0, onText, token).ConfigureAwait(false);
                if (downgraded) textOnly[(endpoint, s.Model)] = true;
                return reply;
            }
            finally { Array.Clear(body.GetBuffer()); }
        }
        throw new InvalidDataException();
    }

    static async Task<CompanionReply> Read(HttpContent content, int limit, Action<string> onText, CancellationToken ct)
    {
        var filter = new ReplyFilter(limit);
        bool done = false;
        string last = "";
        void Part(string data)
        {
            if (data == "[DONE]") { done = true; return; }
            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out _)) throw new InvalidDataException();
            if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) return;
            var first = choices[0];
            if (first.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String) done = true;
            if (!first.TryGetProperty("delta", out var delta) && !first.TryGetProperty("message", out delta)) return;
            if (delta.ValueKind != JsonValueKind.Object || !delta.TryGetProperty("content", out var value)) return;
            if (value.ValueKind == JsonValueKind.String) filter.Feed(value.GetString()!);
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var p in value.EnumerateArray())
                    if (p.TryGetProperty("type", out var t) && t.GetString() is "text" or "output_text" &&
                        p.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) filter.Feed(text.GetString()!);
            var clean = filter.VisibleText;
            if (last != clean) onText(last = clean);
        }

        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        int size = 0;
        while (!done && await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if ((size += line.Length) > 4_194_304) throw new InvalidDataException();
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                string data = line[5..].Trim();
                if (data != "") Part(data);
            }
            else if (line.TrimStart().StartsWith('{'))
            {
                Part(line + "\n" + await reader.ReadToEndAsync(ct).ConfigureAwait(false));
                done = true;
            }
        }
        if (!done || !filter.HasContent) throw new InvalidDataException();
        return filter.Finish();
    }
    public void Dispose() => http.Dispose();
}
