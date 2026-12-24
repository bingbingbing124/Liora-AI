using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DesktopPet.Core.Ai;
using Godot;
using static DesktopPet.Companion.Ui;

namespace DesktopPet.Companion;

internal sealed partial class CompanionSession
{
    Node owner = null!;
    Theme style = null!;
    Window? desk;
    VBoxContainer page = null!;
    Label message = null!;
    ScrollContainer scroll = null!;
    long revision;
    Offering? preview;
    double inspectUntil;
    internal bool Inspecting => now < inspectUntil;

    void ResetPage()
    {
        CancelPolish();
        revision++;
        preview?.Dispose();
        preview = null;
        foreach (Node child in page.GetChildren())
        {
            page.RemoveChild(child);
            child.QueueFree();
        }
        scroll.ScrollVertical = 0;
        message.Text = "";
    }

    bool ShowDesk(bool manage)
    {
        if (Blocked || panel.Open || pet.Dragging)
        {
            Status("请先显示桌宠，关闭设置或结束抓取。");
            return false;
        }
        Manual();
        chat.Clear(forgetHistory: false);
        if (desk == null)
        {
            desk = Native(owner, "Liora  ·  分享与牵挂", new(610, 620), style);
            var panelBox = new PanelContainer();
            panelBox.AddThemeStyleboxOverride("panel", Box(Paper, 0, 22, 20));
            Fill(desk, panelBox);
            var stack = new VBoxContainer();
            panelBox.AddChild(stack);
            stack.AddChild(Row(Grow(Button("投喂", OpenOffering)), Grow(Button("情景记忆", OpenBook)),
                Grow(Button("手记与习惯", OpenJournal)),
                Button("关闭", desk.Hide)));
            scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            page = Grow(new VBoxContainer());
            stack.AddChild(scroll);
            scroll.AddChild(page);
            message = Hint("");
            stack.AddChild(message);
            desk.FilesDropped += Dropped;
            desk.VisibilityChanged += () =>
            {
                if (!desk.Visible) { journaling = managing = false; ResetPage(); inspectUntil = 0; }
            };
        }
        managing = manage;
        journaling = false;
        ResetPage();
        if (!desk.Visible) Center(desk, 610, 620, platform.DpiScale);
        else desk.GrabFocus();
        return true;
    }

    void OpenOffering()
    {
        if (!ShowDesk(false)) return;
        page.AddChild(Text("给 Liora 看看", 22, Plum));
        page.AddChild(Hint("在下方输入或按 Ctrl+V 粘贴文字，也可拖入一个文件。先在本机预览，确认后才会发送。"));
        var field = new TextEdit { WrapMode = TextEdit.LineWrappingMode.Boundary, CustomMinimumSize = new(0, 230),
            PlaceholderText = "想分享什么？" };
        page.AddChild(field);
        field.TextChanged += () =>
        {
            if (field.Text.Length <= Offering.TextLimit) return;
            field.Clear();
            field.ClearUndoHistory();
            message.Text = "文字过长，已丢弃。请截取 8 KiB 以内的片段。";
        };
        page.AddChild(Row(Grow(Button("选择文件…", PickFile)), Grow(Button("端详文字", () =>
        {
            try { Preview(Offering.Text(field.Text)); }
            catch { message.Text = "请提供非空文字，限 8 KiB UTF-8，不含特殊控制字符。"; }
        }, true))));
        page.AddChild(Hint("UTF-8 TXT ≤ 8 KiB。普通 JPEG、8 位非交错 PNG ≤ 5 MiB，最多 838 万像素。图片会铺白底、去元数据并缩至最长边 1536 像素。"));
        page.AddChild(Hint("不会读取其他文件、自动读取剪贴板或保存投喂记录。关闭窗口即放弃本次预览。"));
        field.GrabFocus();
    }
    void PickFile()
    {
        long current = revision;
        var callback = Callable.From<bool, string[], int>((ok, files, _) => FileChosen(current, ok, files));
        var result = DisplayServer.FileDialogShow("选择一份文字或图片", "", "", false,
            DisplayServer.FileDialogMode.OpenFile, ["*.txt,*.png,*.jpg,*.jpeg;文字或图片"], callback, desk!.GetWindowId());
        if (result != Error.Ok) message.Text = "系统文件选择器暂不可用，可以拖入文件或粘贴文字。";
    }

    void FileChosen(long current, bool ok, string[] files)
    {
        if (current == revision && ok) Dropped(files);
    }
    Task? reading;
    void Dropped(string[] files)
    {
        if (managing || journaling || Blocked || panel.Open || pet.Dragging || reading is { IsCompleted: false }) return;
        if (!ShowDesk(false)) return;
        if (files.Length != 1) { OpenOffering(); message.Text = "每次只接收一个文件。"; return; }
        page.AddChild(Text("正在本机检查文件…", 18, Plum));
        var current = revision;
        reading = Task.Run(() =>
        {
            Offering? gift = null;
            try { gift = OfferingReader.Load(files[0]); }
            catch { }
            pending.Enqueue(() =>
            {
                if (current != revision || Blocked) { gift?.Dispose(); return; }
                if (gift != null) Preview(gift);
                else
                {
                    OpenOffering();
                    message.Text = "无法端详这份文件。请检查格式、大小、像素数及文件是否完整。";
                }
            });
        });
    }

    void Preview(Offering gift)
    {
        ResetPage();
        preview = gift;
        inspectUntil = now + 2.2;
        page.AddChild(Text("只在本机端详中", 21, Plum));
        if (gift.Jpeg != null)
        {
            using var image = new Image();
            if (image.LoadJpgFromBuffer(gift.Jpeg) != Error.Ok)
            { OpenOffering(); message.Text = "无法显示预览，已取消发送。"; return; }
            page.AddChild(new TextureRect { Texture = ImageTexture.CreateFromImage(image),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new(0, 210) });
            page.AddChild(Hint($"实际发送 JPEG · {image.GetWidth()} × {image.GetHeight()} 及下方提问。请检查画面中的隐私。"));
        }
        var content = new TextEdit { Text = gift.Message, Editable = false, WrapMode = TextEdit.LineWrappingMode.Boundary,
            CustomMinimumSize = new(0, gift.Jpeg == null ? 220 : 60) };
        content.AddThemeColorOverride("font_readonly_color", Ink);
        page.AddChild(content);
        var recipient = Keepsake.Target(settings);
        bool offline = !Running || recipient == null;
        bool unavailable = gift.Jpeg != null && !client.AcceptsImages(gift.Isolate(settings));
        bool sensitive = SharingPolicy.Confidential(gift.Message, settings.Key);
        page.AddChild(Hint(offline ? "当前为离线陪伴。Liora 会低头看看，尚未分析内容。" :
            unavailable ? "当前模型不支持或曾拒收图片。请切换到视觉模型，图片没有发送。" :
            sensitive ? "检测到疑似敏感信息，已阻止外发。" :
            $"发送到 {recipient}\n仅附简短回应规则和可用表情动作，不附人设、历史、截图、路径或记忆。可能产生费用，已发送的内容无法撤回。"));
        var cancel = Button("取消并丢弃", desk!.Hide);
        if (offline || sensitive || unavailable) page.AddChild(cancel);
        else
        {
            long current = revision;
            page.AddChild(Row(Grow(cancel), Grow(Button("确认发送一次", () =>
            {
                if (current != revision || gift != preview || !Running || recipient != Keepsake.Target(settings) ||
                    Blocked || panel.Open || pet.Dragging) return;
                preview = null;
                desk.Hide();
                Start(gift.Message, true, gift: gift);
            }, true))));
        }
        cancel.GrabFocus();
    }

    void OpenBook()
    {
        if (ShowDesk(true)) BookPage();
    }

    void BookPage()
    {
        ResetPage();
        page.AddChild(Text("情景记忆与牵挂", 22, Plum));
        if (bookBusy) { page.AddChild(Hint("正在核对本机存档…")); return; }
        if (bookError)
        {
            page.AddChild(Hint("读取、保存或清理未完成，已暂停检索和回访。请检查存档版本、写权限或是否有其他实例，重试前不要恢复旧副本。"));
            page.AddChild(Button("重新读取", () => AccessBook(null)));
            return;
        }
        page.AddChild(Hint("只有你在这里确认的事实才会保存。资料以明文保存在本机。停用后保留条目，暂停保存、调用及回访。手写纸条单独管理。"));
        var actions = Row(Grow(Button(book.Enabled ? "停用情景记忆" : "启用情景记忆",
            () => EditBook(book with { Enabled = !book.Enabled }), !book.Enabled)));
        if (book.Enabled && book.Items.Length < Keepsakes.Limit)
            actions.AddChild(Button("新增事项", AddPage, true));
        if (book.Items.Length > 0) actions.AddChild(Button("清空全部", () => ConfirmRemove(null)));
        page.AddChild(actions);
        page.AddChild(Text($"已记住  {book.Items.Length} / {Keepsakes.Limit}", 15, Plum));
        foreach (var item in book.Items)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", Box(Colors.White, 10, 14, 12, Mist));
            page.AddChild(card);
            var stack = new VBoxContainer();
            card.AddChild(stack);
            var title = Text((item.Important ? "★  " : "") + item.Fact, 16);
            title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            stack.AddChild(title);
            stack.AddChild(Hint($"{item.Source}  ·  {item.Created:yyyy-MM-dd HH:mm zzz}\n" +
                (item.Audience == null ? "仅本机" : "相关聊天可提供给 " + item.Audience) +
                (item.Due == null ? "" : $"\n{item.State(Clock())}  ·  {item.Due:yyyy-MM-dd HH:mm zzz}  ·  {item.Question}")));
            var row = Row(Button("删除", () => ConfirmRemove(item)));
            if (item.Audience != null) row.AddChild(Button("撤销模型授权", () =>
                EditBook(book.Change(item.Id, x => x with { Audience = null }))));
            if (item.Due != null && item.Asked == null) row.AddChild(Button("取消回访", () =>
                EditBook(book.Change(item.Id, x => x with { Due = null, Question = "", LastAttempt = null, Attempts = 0 }))));
            stack.AddChild(row);
        }
        message.Text = "删除、撤权或停用会中止当前回复并清除会话缓存，无法撤回服务商已收到的内容。";
    }

    void ConfirmRemove(Keepsake? item)
    {
        ResetPage();
        page.AddChild(Text(item == null ? "清空所有情景记忆？" : "删除这条情景记忆？", 20, Plum));
        if (item != null) page.AddChild(Hint(item.Fact));
        page.AddChild(Hint("同时取消回访、移除手记中的引用、清理本机主档与备份。操作无法撤销，也无法撤回已经发送给第三方的资料。手写纸条保留。"));
        page.AddChild(Row(Button("返回", BookPage), Button("确认删除", () =>
            EditBook(item == null ? book with { Items = [] } : book.Change(item.Id, _ => null)), true)));
    }

    void AddPage()
    {
        ResetPage();
        page.AddChild(Text("请记住这件事", 21, Plum));
        var fact = new LineEdit { PlaceholderText = "我想让 Liora 记住的事实（限 200 字）", MaxLength = 200 };
        page.AddChild(fact);
        var priority = new CheckBox { Text = "重要事项，相关时优先想起" };
        page.AddChild(priority);
        var target = Running ? Keepsake.Target(settings) : null;
        var share = new CheckBox { Text = "允许在相关的手动聊天中提供此事实", Disabled = target == null };
        page.AddChild(share);
        page.AddChild(Hint(target == null ? "未连接模型，仅保存在本机。" : "仅限 " + target + "，每次最多两条，附记录日期。"));
        var follow = new CheckBox { Text = "到指定时间后，在桌面问我一次（本地气泡）" };
        page.AddChild(follow);
        var due = new LineEdit { PlaceholderText = "年-月-日 时:分 +08:00", Editable = false };
        var question = new LineEdit { PlaceholderText = "希望她问的话，如「答辩还顺利吗？」", MaxLength = 60, Editable = false };
        page.AddChild(due);
        page.AddChild(question);
        follow.Toggled += on => due.Editable = question.Editable = on;
        page.AddChild(Hint($"现在是 {Clock().ToString(Keepsake.Timestamp, CultureInfo.InvariantCulture)}。请按此格式填写未来时间和 UTC 偏移。安静时顺延，24 小时内最多尝试三次。问题会出现在屏幕上，关闭 AI 后仍可回访。"));
        page.AddChild(Row(Button("取消", BookPage), Grow(Button("确认保存到本机", () =>
        {
            var nowAt = Clock();
            var visit = follow.ButtonPressed ? Keepsake.ParseDue(due.Text, nowAt) : null;
            if (follow.ButtonPressed && visit == null)
            { message.Text = "请输入准确的未来时间和时区偏移，例如 2030-05-26 17:30 +08:00。"; return; }
            var item = new Keepsake(Guid.NewGuid(), fact.Text.Trim(), nowAt, priority.ButtonPressed,
                share.ButtonPressed ? target : null, visit, follow.ButtonPressed ? question.Text.Trim() : "");
            if (!item.Valid || SharingPolicy.Confidential(item.Fact + " " + item.Question, settings.Key))
            { message.Text = "请检查事实和回访问题。内容不能为空或包含疑似敏感资料。"; return; }
            EditBook(book.Add(item));
        }, true))));
        fact.GrabFocus();
    }
}
