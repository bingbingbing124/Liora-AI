using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core.Ai;
using Godot;
using static DesktopPet.Companion.Ui;

namespace DesktopPet.Companion;

internal sealed partial class CompanionSession
{
    const string Saving = "正在保存到本机…";

    void OpenJournal()
    {
        if (!ShowDesk(false)) return;
        journaling = true;
        JournalPage();
    }

    void ChangeJournal(Journal next, bool resetMinutes = false)
    {
        if (!journaling || !journalReady) return;
        if (resetMinutes || next.Enabled != journal.Enabled) sampler.ResetMinutes();
        if (next.Learning != journal.Learning || next.Preferences != journal.Preferences) sampler.ResetLearning();
        UpdateJournal(next);
        JournalPage();
    }

    void ConfirmJournal(string title, string detail, Action apply)
    {
        ResetPage();
        page.AddChild(Text(title, 21, Plum));
        page.AddChild(Hint(detail));
        page.AddChild(Row(Button("返回", JournalPage), Button("确认操作", apply, true)));
    }

    void JournalPage()
    {
        ResetPage();
        if (!journalReady)
        {
            page.AddChild(Hint(journalError ? "手记与习惯读写或清理未完成，已停用。原档保留，请核对版本、写权限及其他实例。重试后请核对开关和删除结果。" :
                "正在核对本机存档…"));
            if (journalError) page.AddChild(Button("重新读取", () => { LoadJournal(); JournalPage(); }));
            return;
        }
        if (journalWriting) message.Text = Saving;
        page.AddChild(Row(Grow(Text("观察手记", 21, Plum)),
            Button("刷新", JournalPage), Button(journal.Enabled ? "停止记录" : "启用手记", () =>
                ChangeJournal(journal with { Enabled = !journal.Enabled }), !journal.Enabled)));
        page.AddChild(Hint("在本机明文保存每天的互动次数、情绪变化和可见陪伴分钟，最多 30 天。停用后只读旧手记。情景记忆需逐条选入，联网润色需每次确认。"));

        var buttons = Row(Grow(Button(journal.Learning ? "停止学习" : "启用习惯学习", () =>
            ChangeJournal(journal with { Learning = !journal.Learning }))),
            Button("查看偏好", ShowHabits), Button("重置偏好", () =>
                ConfirmJournal("重置习惯与休息角落？", "将清除玩心、休息倾向和六个区域的评分。学习开关保持原样。保留手记、记忆、原有相处统计和配方。",
                    () => ChangeJournal(journal.Reset()))));
        page.AddChild(buttons);
        page.AddChild(Hint("学习只在本机统计互动倾向、相对区域的安稳停留与被挪走情况。停止后保留偏好。原有「长期相处变化」单独设置。"));
        page.AddChild(new HSeparator());
        var tools = Row(Grow(Text($"手记  ·  {journal.Days.Length} / {Journal.Limit}", 16, Plum)));
        var at = Clock();
        if (journal.Enabled && book.Enabled && !bookBusy && book.Items.Any(x => x.Created <= at &&
            DayNote.LocalDay(x.Created) == DayNote.LocalDay(at)))
            tools.AddChild(Button("选入今日记忆", ChooseSource));
        if (journal.Days.Length > 0)
            tools.AddChild(Button("清空手记", () => ConfirmDelete(null)));
        page.AddChild(tools);
        if (journal.Days.Length == 0)
            page.AddChild(Hint(journal.Enabled ? "还没有手记。摸摸我的头，或陪我待满一分钟，再来刷新吧。" : "尚无手记。启用后从此刻开始记录。"));
        foreach (var note in journal.Days.OrderByDescending(d => d.Date))
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", Box(Colors.White, 10, 14, 12, Mist));
            page.AddChild(card);
            var stack = new VBoxContainer();
            card.AddChild(stack);
            stack.AddChild(Text($"{note.Date:yyyy-MM-dd}   ·   " + (note.Style == 0 ? "本地手记" : "已润色"), 15, Plum));
            string body = note.Render(bookBusy ? Keepsakes.Empty : book);
            if (body.Length > 0)
            {
                var paragraph = Text(body, 16);
                paragraph.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                stack.AddChild(paragraph);
            }
            if (note.HasEvents) stack.AddChild(Hint(note.Summary()));
            if (note.Source != null && (bookBusy || !book.Enabled)) stack.AddChild(Hint("来源记忆当前不可用，引用已隐藏。"));
            var row = Row(Button("删除手记", () => ConfirmDelete(note.Date)));
            if (note.Source != null) row.AddChild(Button("管理来源记忆", OpenBook));
            if (journal.Enabled && note.HasEvents && Running && Keepsake.Target(settings) is { } target)
                row.AddChild(Button("润色预览", () => PreviewPolish(note, target)));
            stack.AddChild(row);
        }
    }

    void ConfirmDelete(DateOnly? date) => ConfirmJournal(date == null ? "清空全部手记？" : $"删除 {date:yyyy-MM-dd} 的手记？",
        "同时清理手记主档和备份，保留原情景记忆、回访、纸条及习惯。开启记录时，新事件仍会写入。无法撤回服务商已收到的资料。",
        () => ChangeJournal(journal.Delete(date), date == null || date == DayNote.LocalDay(Clock())));

    void ShowHabits()
    {
        ResetPage();
        var h = journal.Preferences;
        page.AddChild(Text("习惯与休息角落", 21, Plum));
        page.AddChild(Hint(journal.Learning ? "学习中，变化只影响本地选择。" : "学习已停止，已有偏好仍可使用。"));
        page.AddChild(Text($"玩心  {h.Play * .004:+0.000;-0.000;0.000}      休息  {h.Rest * .004:+0.000;-0.000;0.000}", 17));
        page.AddChild(Hint("摸头和点按会略微增加玩心，摇晃会降低玩心。每分钟最多一次。安稳坐卧或被挪走会影响休息倾向。两项调整都限于 ±0.12。"));
        string[] areas = ["左上", "中上", "右上", "左下", "中下", "右下"];
        for (int i = 0; i < 6; i += 3)
            page.AddChild(Row(Enumerable.Range(i, 3).Select(k => Grow(Text($"{areas[k]}  {h.Seats[k]:+0;-0;0}", 16, Plum))).ToArray()));
        page.AddChild(Hint("安稳休息两分钟加 1 分，被挪走减 3 分，范围 ±12。睡前只在当前能走到的同一段边缘挑选，不保存屏幕编号、窗口或坐标。"));
        page.AddChild(Button("返回手记", JournalPage));
    }

    void ChooseSource()
    {
        ResetPage();
        page.AddChild(Text("选一条今天确认的记忆", 20, Plum));
        page.AddChild(Hint("只在本机引用。新选择会替换今日旧引用，删除来源时引用一并移除。润色不会发送这段文字。"));
        page.AddChild(Button("返回手记", JournalPage));
        var at = Clock();
        foreach (var fact in book.Items.Where(x => x.Created <= at && DayNote.LocalDay(x.Created) == DayNote.LocalDay(at)))
        {
            page.AddChild(Hint(fact.Fact));
            page.AddChild(Button("仅在今日手记引用", () => ChangeJournal(journal.Link(Clock(), book, fact.Id))));
        }
    }

    void PreviewPolish(DayNote note, string target)
    {
        ResetPage();
        long id = revision;
        page.AddChild(Text("确认本次润色", 21, Plum));
        page.AddChild(Hint("将这份摘要和固定的选词说明发送至 " + target));
        page.AddChild(Hint(note.Summary()));
        page.AddChild(Hint("模型只能选择矜持或亲昵的措辞。不会发送记忆原文、日期、纸条、人设、聊天记录或桌面内容。可能产生费用，发送后无法撤回。"));
        page.AddChild(Row(Button("返回手记", JournalPage),
            Button("确认润色一次", () => PolishNote(note, target, id), true)));
    }
}
