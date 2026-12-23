using System;
using System.Text.RegularExpressions;
using DesktopPet.Behavior;

namespace DesktopPet.Core.Ai;

public static class SharingPolicy
{
    // Do not persist or report the matched value. The same check covers notes, history and personas.
    static readonly Regex Secrets = new(
        @"(?:密码|口令|验证码|动态码|助记词|私钥|password|passcode|api[ _-]?key|access[ _-]?token|client[ _-]?secret|authorization)\s*(?:是|为|[：:=])\s*\S|(?:密码|验证码|动态码)\s*\d{4,}|bearer\s+[a-z0-9._-]{8,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|(?:sk-|ghp_|github_pat_)[a-z0-9_-]{12,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    static readonly Regex Identifiers = new(
        @"\d{17}[\dx]|(?:\d[ -]?){15,18}\d",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static readonly Regex Fields = new(
        @"(?:password|passcode|pin|otp|api[ _-]?key|token|secret|口令|密码|验证码|私钥|助记词)[""']?\s*(?:is\s+|[：:=]\s*[""']?|\s+)\S{4,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool Confidential(string text, string key = "") =>
        key.Length >= 8 && text.Contains(key, StringComparison.Ordinal) ||
        Secrets.IsMatch(text) || Fields.IsMatch(text) || Identifiers.IsMatch(text);

    public static bool PasswordControl(string name, long style) =>
        (name.Equals("Edit", StringComparison.OrdinalIgnoreCase) || name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase))
        && (style & 0x20) != 0;

    public static AiSettings ForTurn(AiSettings settings, bool automatic) =>
        automatic ? settings with { Titles = false, Vision = false, Context = false,
            Automatic = true, MaxTokens = Math.Min(256, settings.MaxTokens) } : settings;

    public static Perception Filter(Perception source, AiSettings settings)
    {
        if (source.Private || !settings.Titles)
            return source with { Process = "", Active = 0, Windows = [] };
        return source;
    }

    public static string DescribeState(Feeling state, float energy, Interaction? recent, PetMemory memory) =>
        $"心情{(state.Mood > .25f ? "开心" : state.Mood < -.25f ? "低落" : "平稳")}，" +
        $"戒备{(state.Reserved ? "较高" : "较低")}，精力{(energy < .35f ? "低" : energy > .7f ? "高" : "一般")}，" +
        $"最近互动{recent switch { Interaction.Pat => "抚摸", Interaction.Shake => "摇晃", Interaction.Grab => "抓取",
            Interaction.Chat => "聊天", Interaction.Click => "轻触", _ => "无" }}，" +
        $"关系{(memory.TotalChats >= 10 || memory.TotalPats >= 10 ? "熟悉" : "相识中")}";
}

public sealed class PrivateContentException : Exception { }
