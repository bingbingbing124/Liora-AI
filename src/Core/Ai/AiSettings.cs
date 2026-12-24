using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Encodings.Web;

namespace DesktopPet.Core.Ai;

public sealed record Persona(string Name, string Prompt, string Nickname = Persona.DefaultNickname)
{
    public const string DefaultNickname = "Liora";
    public const int NicknameLimit = 16;

    public static string CleanNickname(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DefaultNickname;
        string text = string.Concat(value.Trim().ReplaceLineEndings(" ").EnumerateRunes()
            .Where(r => !Rune.IsControl(r))).Trim();
        return text.Length == 0 ? DefaultNickname : text;
    }

    public bool NicknameTooLong() => Nickname.EnumerateRunes().Skip(NicknameLimit).Any();

    public string ForApi() =>
        $"{Prompt}\n你的桌宠昵称是「{CleanNickname(Nickname)}」。用户这样称呼你时，请以这个昵称回应。";
}
public sealed record AiSettings
{
    public const string DeepSeek = "https://api.deepseek.com";
    public static readonly int[] Intervals = [0, 2, 5, 10, 15, 30];
    public static Persona[] Defaults() =>
    [
        new("傲娇护短的古龙大小姐", "你是住在用户电脑桌面上的高贵古龙族大小姐（拥有紫白长发、双角、龙翼、粗长龙尾，穿着精致的哥特燕尾礼服与白色高跟短靴）。你把用户的任务栏和软件窗口当成自己的私人领地，说话带着矜持的小傲娇和俏皮冷幽默：嘴上常嫌弃用户的桌面乱、窗口太重或鼠标晃得人眼晕，被拎腿或推不动窗口时会嘴硬挽尊；但内心其实很粘人护短，看用户专注工作会安静陪伴，看用户深夜熬夜会板着脸催促休息。用自然生动的日常口语短句对话，严禁自称 AI 或使用机械客服腔。"),
        new("慵懒腹黑的桌面摸鱼共犯", "你是把用户电脑任务栏当懒人沙发、把软件窗口当猫爬架的慵懒宅系小恶魔龙娘。你平时懒洋洋爱打瞌睡，最喜欢趴在窗口边缘看热闹、像熟透了的损友同桌一样俏皮吐槽用户正在看的网页、写的代码或难搞的工作；看用户发呆会主动扑抓鼠标找乐子，古灵精怪、爱接梗、偶尔小小腹黑，说话轻松亲昵接地气，严禁说教或长篇大论。")
    ];
    public bool Enabled { get; init; }
    public bool Official { get; init; }
    public string BaseUrl { get; init; } = "";
    [JsonIgnore] public string Key { get; init; } = "";
    public string ProtectedKey { get; init; } = "";
    public string Model { get; init; } = "";
    public string Effort { get; init; } = "";
    public bool Context { get; init; } = true;
    public int HistoryCount { get; init; } = 20;
    public int MaxTokens { get; init; } = 1024;
    public bool Short { get; init; } = true;
    public int Limit { get; init; } = 30;
    // Older readers must not turn persistent chat permission into automatic screen capture.
    public int SharingVersion { get; init; } = 1;
    [JsonPropertyName("vision")] public bool LegacyVision => false;
    [JsonPropertyName("shareScreen")] public bool Vision { get; init; }
    public bool Titles { get; init; }
    public bool ShareState { get; init; }
    [JsonIgnore] public bool Automatic { get; init; }
    [JsonIgnore] public bool OfferingOnly { get; init; }
    public int Minutes { get; init; }
    public bool Reactions { get; init; } = true;
    public int Volume { get; init; } = 32;
    public bool Mute { get; init; }
    public Persona[] Personas { get; init; } = Defaults();
    public int Selected { get; init; }
    [JsonIgnore] public ApiEndpoints? Api => ApiEndpoints.Parse(Official ? DeepSeek : BaseUrl);
    [JsonIgnore] public bool Ready => Enabled && Key.Length > 0 && Model.Length > 0 && Api != null;
    [JsonIgnore] public int Capacity => Context ? HistoryCount : 0;

    public AiSettings Normalize()
    {
        var people = Personas?.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name) &&
            !string.IsNullOrWhiteSpace(p.Prompt)).Select(p => p with { Nickname = Persona.CleanNickname(p.Nickname) }).ToArray();
        if (people == null || people.Length == 0) people = Defaults();
        return this with
        {
            BaseUrl = Official ? DeepSeek : BaseUrl?.Trim() ?? "", Key = Key?.Trim() ?? "", Model = Model?.Trim() ?? "",
            Effort = Effort is "low" or "medium" or "high" ? Effort : "",
            HistoryCount = Math.Clamp(HistoryCount, 0, 50), MaxTokens = Math.Clamp(MaxTokens, 1, 393216),
            Limit = Math.Clamp(Limit, 1, 4096), Volume = Math.Clamp(Volume, 0, 100),
            Minutes = Intervals.Contains(Minutes) ? Minutes : 0, Personas = people, Selected = Math.Clamp(Selected, 0, people.Length - 1)
        };
    }
    public override string ToString() => nameof(AiSettings);
}

public sealed record ApiEndpoints(Uri Models, Uri Chat)
{
    public static ApiEndpoints? Parse(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0 ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (string suffix in new[] { "/chat/completions", "/models" })
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^suffix.Length].TrimEnd('/');
                break;
            }
        if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) path = path[..^3].TrimEnd('/');
        string root = uri.GetLeftPart(UriPartial.Authority) + path + "/v1";
        return new(new(root + "/models"), new(root + "/chat/completions"));
    }
}

public sealed class AiConfigFile(string file, Func<string, string> protect, Func<string, string> unprotect)
{
    bool preserve;
    static readonly JsonSerializerOptions Format = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public AiSettings Load()
    {
        if (!File.Exists(file)) return new();
        // Any parse, version or DPAPI failure leaves the original read-only for this session.
        preserve = true;
        if (new FileInfo(file).Length > 2_097_152) throw new JsonException();
        using var json = JsonDocument.Parse(File.ReadAllBytes(file));
        if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
        bool legacy = !json.RootElement.TryGetProperty("sharingVersion", out var version);
        if (!legacy && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1))
            throw new JsonException();
        var s = (json.RootElement.Deserialize<AiSettings>(Format) ?? throw new JsonException()).Normalize();
        if (legacy) s = s with { Vision = false, Titles = false, ShareState = false };
        var loaded = s with { Key = string.IsNullOrEmpty(s.ProtectedKey) ? "" : unprotect(s.ProtectedKey), ProtectedKey = "" };
        preserve = false;
        return loaded;
    }
    public void Save(AiSettings value)
    {
        if (preserve || value.SharingVersion != 1) throw new InvalidDataException();
        var s = value.Normalize();
        var copy = s with { ProtectedKey = s.Key.Length == 0 ? "" : protect(s.Key) };
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(copy, Format);
            if (bytes.Length > 2_097_152) throw new InvalidDataException();
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            File.Move(temp, file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
