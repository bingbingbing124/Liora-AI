using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using DesktopPet.Core.Ai;

namespace DesktopPet.Behavior;

// Store facts, never a generated paragraph. The only reference to a private item is its ID.
public sealed record DayNote(DateOnly Date, int Minutes = 0, int Pats = 0, int Taps = 0,
    int Grabs = 0, int Shakes = 0, int Messages = 0, bool Cheered = false, bool Wary = false,
    Guid? Source = null, int Style = 0)
{
    public const string Instruction = "为一位傲娇的古龙大小姐选择第一人称手记措辞。根据摘要只回复一个词：矜持（哼，本小姐…）或亲昵（今天呀，我…）。不要续写事实。";
    [JsonIgnore] public bool HasEvents => Minutes + Pats + Taps + Grabs + Shakes + Messages > 0 || Cheered || Wary;
    [JsonIgnore] public bool Valid => Date != default && Minutes is >= 0 and <= 1500 &&
        Pats is >= 0 and <= 9999 && Taps is >= 0 and <= 9999 && Grabs is >= 0 and <= 9999 &&
        Shakes is >= 0 and <= 9999 && Messages is >= 0 and <= 9999 && Style is >= 0 and <= 2 &&
        Source != Guid.Empty && (HasEvents || Source != null) && (Style == 0 || HasEvents);

    public DayNote Record(Interaction kind)
    {
        static int More(int value) => Math.Min(9999, value + 1);
        return kind switch
        {
            Interaction.Pat => this with { Pats = More(Pats) },
            Interaction.Click => this with { Taps = More(Taps) },
            Interaction.Grab => this with { Grabs = More(Grabs) },
            Interaction.Shake => this with { Shakes = More(Shakes) },
            Interaction.Chat => this with { Messages = More(Messages) },
            _ => this
        };
    }

    public string Summary()
    {
        List<string> facts = [];
        if (Minutes > 0) facts.Add($"可见陪伴 {Minutes} 分钟");
        if (Pats > 0) facts.Add($"摸头 {Pats} 次");
        if (Taps > 0) facts.Add($"点按 {Taps} 次");
        if (Grabs > 0) facts.Add($"抓起 {Grabs} 次");
        if (Shakes > 0) facts.Add($"摇晃 {Shakes} 次");
        if (Messages > 0) facts.Add($"主动发消息 {Messages} 次");
        if (Cheered) facts.Add("心情变好过");
        if (Wary) facts.Add("戒备增加过");
        return string.Join(" · ", facts);
    }

    public DayNote Polish(string answer) => this with
    {
        Style = !HasEvents ? 0 : answer.Trim() switch { "矜持" => 1, "亲昵" => 2, _ => 0 }
    };

    public string Render(Keepsakes book)
    {
        var text = new List<string>();
        if (Minutes > 0) text.Add($"在桌面陪了你 {Minutes} 分钟");
        if (Pats > 0) text.Add($"被你摸了 {Pats} 次头");
        if (Taps > 0) text.Add($"被你点了 {Taps} 次");
        if (Grabs > 0) text.Add($"被你拎起来 {Grabs} 次");
        if (Shakes > 0) text.Add($"被晃了 {Shakes} 次");
        if (Messages > 0) text.Add($"收到了你发来的 {Messages} 条消息");
        if (Cheered) text.Add(Style == 1 ? "也有过心情不错的时候" : "有一阵子开心了些");
        if (Wary) text.Add("一度有点戒备");
        string intro = Style switch { 1 => "哼，本小姐今天", 2 => "今天呀，我", _ => "今天我" };
        string body = text.Count == 0 ? "" : intro + string.Join("，", text) + "。";
        if (book.Enabled && book.Items.FirstOrDefault(x => x.Id == Source && LocalDay(x.Created) == Date) is { } item)
            body += $"我记下了你说的这件事：「{item.Fact}」。";
        return body;
    }
    public static DateOnly LocalDay(DateTimeOffset time) => DateOnly.FromDateTime(time.Date);
}

public sealed record Journal([property: JsonRequired] int Version, [property: JsonRequired] bool Enabled,
    [property: JsonRequired] bool Learning, DayNote[] Days, Habits Preferences)
{
    public static Journal Empty => new(1, false, false, [], Habits.Empty);
    public const int Limit = 30;
    [JsonIgnore] public bool Valid => Version == 1 && Days is { Length: <= Limit } &&
        Days.All(d => d is { Valid: true }) && Days.Select(d => d.Date).Distinct().Count() == Days.Length &&
        Preferences is { Valid: true };

    public Journal Note(DateOnly date, Func<DayNote, DayNote> update)
    {
        if (!Enabled) return this;
        var old = Days.FirstOrDefault(d => d.Date == date);
        var next = update(old ?? new(date));
        if (old == next || next.Date != date || !next.Valid) return this;
        return this with { Days = Days.Where(d => d.Date != date).Prepend(next).Take(Limit).ToArray() };
    }

    public Journal Link(DateTimeOffset now, Keepsakes book, Guid id)
    {
        var date = DayNote.LocalDay(now);
        return book.Enabled && book.Items.Any(x => x.Id == id && x.Created <= now && DayNote.LocalDay(x.Created) == date)
            ? Note(date, note => note with { Source = id }) : this;
    }

    public Journal Prune(Keepsakes book)
    {
        bool Lost(DayNote d) => d.Source != null && !book.Items.Any(x => x.Id == d.Source && DayNote.LocalDay(x.Created) == d.Date);
        if (!Days.Any(Lost)) return this;
        return this with { Days = Days.Select(d => Lost(d) ? d with { Source = null } : d)
            .Where(d => d.HasEvents || d.Source != null).ToArray() };
    }

    public Journal Delete(DateOnly? date) => this with { Days = Days.Where(d => date != null && d.Date != date).ToArray() };
    public Journal Learn(Func<Habits, Habits> change) => Learning ? this with { Preferences = change(Preferences) } : this;
    public Journal Reset() => this with { Preferences = Habits.Empty };
}
