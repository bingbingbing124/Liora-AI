using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core.Ai;
using Godot;
using static DesktopPet.Companion.Ui;

namespace DesktopPet.Companion;

internal sealed partial class SettingsPanel
{
    readonly Window window, sound;
    readonly float dpi;
    readonly CheckBox enabled = new() { Text = "启用 AI 陪伴" }, vision = new() { Text = "发送活动屏幕截图" },
        context = new() { Text = "保留上下文" }, reactions = new() { Text = "互动后偶尔吐槽（至少间隔 2 分钟）" },
        brief = new() { Text = "限制短句回复" }, mute = new() { Text = "静音" }, trayMute = new() { Text = "静音" };
    readonly CheckBox titles = new() { Text = "发送过滤后的窗口标题与进程名" },
        shareState = new() { Text = "分享心情、精力、最近互动类型与熟悉程度" };
    readonly LineEdit url = new() { PlaceholderText = "https://api.example.com" },
        key = new() { Secret = true, PlaceholderText = "仅在本机用户目录加密保存" },
        model = new() { PlaceholderText = "可直接输入模型名" }, name = new(),
        nickname = new() { PlaceholderText = "留空使用 Liora" };
    readonly Label modelsUrl = Hint(""), chatUrl = Hint(""), status = Hint(""), percent = Text(""), trayPercent = Text("");
    readonly OptionButton provider = Options("自定义 OpenAI 兼容中转站", "DeepSeek 官方 (https://api.deepseek.com)"),
        models = Options("选择模型"), effort = Options("关闭", "低 (low)", "中 (medium)", "高 (high)"),
        interval = Options(AiSettings.Intervals.Select(i => i == 0 ? "关闭" : $"{i} 分钟").ToArray()), people = Options();
    readonly TextEdit prompt = new() { WrapMode = TextEdit.LineWrappingMode.Boundary, CustomMinimumSize = new(0, 184) };
    readonly SpinBox count = Number(0, 50), tokens = Number(1, 393216), limit = Number(1, 4096);
    readonly HSlider volume = Slider(), trayVolume = Slider();
    readonly Button fetch;
    readonly string[] efforts = ["", "low", "medium", "high"];
    readonly List<Persona> personas = [];
    readonly Action<AiSettings, bool> save;
    readonly Action<AiSettings> list;
    readonly Action<int, bool> setSound;
    int selected;
    bool loading;
    public bool Open => window.Visible || sound.Visible;
    public bool Authorized => window.Visible && enabled.ButtonPressed;
    public event Action? AuthorizationChanged;
    void Invalidate()
    {
        if (!loading && window.Visible) AuthorizationChanged?.Invoke();
    }
    public bool Querying { get => fetch.Disabled; set => fetch.Disabled = value; }

    static HSlider Slider() => Grow(new HSlider { MinValue = 0, MaxValue = 100, Step = 1, CustomMinimumSize = new(110, 30) });
    static SpinBox Number(int min, int max) => new() { MinValue = min, MaxValue = max, Step = 1, CustomMinimumSize = new(113, 0) };
    static OptionButton Options(params string[] labels)
    {
        var choice = new OptionButton { FitToLongestItem = false, ClipText = true, CustomMinimumSize = new(135, 0) };
        foreach (var label in labels) choice.AddItem(label);
        return choice;
    }
    static HBoxContainer Field(string caption, Control field, Control? other = null)
    {
        var label = Text(caption);
        label.CustomMinimumSize = new(98, 0);
        var row = Row(label, Grow(field));
        if (other != null) row.AddChild(other);
        return row;
    }
    static VBoxContainer Content(Window w, int margin)
    {
        var surface = new PanelContainer();
        surface.AddThemeStyleboxOverride("panel", Box(Paper, 0, margin, margin));
        Fill(w, surface);
        var root = new VBoxContainer();
        surface.AddChild(root);
        return root;
    }
    public SettingsPanel(Node owner, float dpi, Theme style, Action<AiSettings, bool> save, Action<AiSettings> list,
        Action clear, Action<int, bool> setSound, Action onVisibility, CompanionProfile profile, Action<AiSettings> compile)
    {
        this.dpi = dpi;
        this.profile = profile;
        this.save = save;
        this.list = list;
        this.setSound = setSound;
        window = Native(owner, "Liora  ·  AI 陪伴与聊天设置", new(660, 670), style);
        sound = Native(owner, "Liora  ·  气泡音量", new(370, 116), style);
        window.VisibilityChanged += onVisibility;
        sound.VisibilityChanged += onVisibility;
        var mini = Content(sound, 15);
        mini.AddChild(Row(Text("气泡音量", 17), Grow(new Control()), trayMute));
        mini.AddChild(Row(trayVolume, trayPercent));
        trayVolume.ValueChanged += _ => SoundEdited();
        trayMute.Toggled += _ => SoundEdited();
        var root = Content(window, 22);
        root.AddChild(Row(Grow(Text("Liora   /   AI 陪伴", 22, Plum)), enabled));
        enabled.Toggled += on =>
        {
            if (loading) return;
            Invalidate();
            Notice(on ? "获取模型会发送密钥，人设生成会发送所选人设。保存后聊天和已开启的主动请求可能产生费用。" :
                "已取消在途请求。保存即可关闭 AI，取消设置将恢复原开关。");
        };
        context.Toggled += _ => Invalidate();
        reactions.Toggled += _ => Invalidate();
        model.TextChanged += _ => Invalidate();
        prompt.TextChanged += Invalidate;
        nickname.TextChanged += _ => Invalidate();
        memoryEnabled.Toggled += _ => Invalidate();
        var nav = new HBoxContainer();
        root.AddChild(nav);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        root.AddChild(scroll);
        var stack = Grow(new VBoxContainer());
        scroll.AddChild(stack);
        VBoxContainer[] pages = [new(), new(), new(), new(), new()];
        string[] names = ["连接与对话", "龙娘人设", "行为权重", "相处记忆", "感知与声音"];
        var group = new ButtonGroup();
        for (int i = 0; i < pages.Length; i++)
        {
            int page = i;
            var b = Grow(Button(names[i], () =>
            {
                for (int p = 0; p < pages.Length; p++) pages[p].Visible = p == page;
                if (page == 2) RefreshRecipe();
                if (page == 3) RefreshJournal();
                scroll.ScrollVertical = 0;
            }));
            b.ToggleMode = true;
            b.ButtonGroup = group;
            b.ButtonPressed = i == 0;
            nav.AddChild(b);
            pages[i].Visible = i == 0;
            stack.AddChild(pages[i]);
        }
        var api = pages[0];
        api.AddChild(Field("渠道", provider));
        api.AddChild(Field("API 地址", url));
        api.AddChild(Field("API Key", key));
        fetch = Button("获取模型", Fetch);
        api.AddChild(Field("模型", model, Row(models, fetch)));
        api.AddChild(Row(Text("思考强度"), Grow(effort), Text("最大输出 tokens"), tokens));
        api.AddChild(Row(context, count, Text("条"), Grow(new Control()), Button("清空对话记忆", clear)));
        api.AddChild(Row(brief, limit, Text("字以内")));
        foreach (var option in new[] { vision, titles, shareState }) option.Toggled += _ => Invalidate();
        api.AddChild(Hint("密钥仅用于所选服务的身份验证。启用后发送人设、对话、时间、姿态与可用动作。可在「感知与声音」分别开关标题、截图和相处状态。"));
        api.AddChild(Hint("「相处记忆」默认随聊天发送相识天数、印象和纸条，可单独关闭。勿填密码。"));
        models.ItemSelected += i => { if (i > 0) model.Text = models.GetItemText((int)i); };
        provider.ItemSelected += i =>
        {
            if (loading) return;
            Invalidate();
            ResetSharing();
            url.Editable = i == 0;
            key.Clear();
            url.Text = i == 1 ? AiSettings.DeepSeek : "";
            model.Clear();
            Endpoints();
        };
        void ResetSharing()
        {
            vision.ButtonPressed = titles.ButtonPressed = shareState.ButtonPressed = false;
        }
        string? boundAuthority = null;
        url.TextChanged += _ =>
        {
            Invalidate();
            if (!loading) ResetSharing();
            var authority = ApiEndpoints.Parse(url.Text)?.Chat.Authority;
            if (boundAuthority != null && !string.Equals(boundAuthority, authority, StringComparison.OrdinalIgnoreCase))
            {
                key.Clear();
                boundAuthority = null;
            }
            Endpoints();
        };
        window.VisibilityChanged += () =>
        {
            boundAuthority = window.Visible ? ApiEndpoints.Parse(url.Text)?.Chat.Authority : null;
            if (!window.Visible) { AuthorizationChanged?.Invoke(); key.Text = ""; }
        };
        key.TextChanged += _ =>
        {
            Invalidate();
            if (!loading)
            {
                ResetSharing();
                Notice("请核对服务地址。「感知与声音」可单独开启截图、标题和相处状态。保存后持续生效，随时可关。");
            }
            boundAuthority = ApiEndpoints.Parse(url.Text)?.Chat.Authority;
            ClearModels();
        };
        var character = pages[1];
        character.AddChild(Row(Grow(people), Button("新建预设", () =>
        {
            Remember();
            personas.Add(new($"自定义 {personas.Count - 1}", ""));
            SelectPerson(personas.Count - 1);
            name.GrabFocus();
            name.SelectAll();
        })));
        character.AddChild(Field("人设名称", name));
        character.AddChild(Field("桌宠昵称", nickname));
        character.AddChild(Hint($"最多 {Persona.NicknameLimit} 字，留空使用 Liora。聊天、主动搭话和生成行为权重时会随人设发送给 API。"));
        character.AddChild(Text("角色提示词", 15, Plum));
        character.AddChild(prompt);
        character.AddChild(personaNotice);
        people.ItemSelected += i => { Remember(); SelectPerson((int)i); };
        BuildProfile(pages[2], pages[3], compile);
        var sense = pages[4];
        sense.AddChild(Text("聊天与手动观察", 18, Plum));
        sense.AddChild(titles);
        sense.AddChild(vision);
        sense.AddChild(Hint("截图包含前台所在的整块屏幕，即使关闭标题也可能拍到文字。检测到密码框、敏感标题或状态不明时跳过桌面内容。无法识别所有网页或画面隐私，处理敏感内容前请关闭。"));
        sense.AddChild(shareState);
        sense.AddChild(Hint("三项默认关闭，保存后持续生效。相处状态仅含概况，不含原文和次数。更换地址或密钥后需重新选择。"));
        sense.AddChild(Text("主动陪伴", 18, Plum));
        sense.AddChild(Row(Text("主动观察"), Grow(interval), Button("立即观察发言一次", () => Apply(true))));
        sense.AddChild(reactions);
        sense.AddChild(Hint("定时与吐槽不附桌面内容、聊天记录或纸条，共用每小时 6 轮额度。安静时暂停。立即观察会保存并收起设置，按上方开关请求一次。"));
        sense.AddChild(new HSeparator());
        sense.AddChild(Row(Grow(Text("气泡声音", 18, Plum)), mute));
        sense.AddChild(Row(volume, percent));
        volume.ValueChanged += x => percent.Text = $"{x:0}%";
        root.AddChild(new HSeparator());
        foreach (var label in new[] { modelsUrl, chatUrl })
        {
            label.MaxLinesVisible = 1;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            root.AddChild(label);
        }
        status.MaxLinesVisible = 2;
        root.AddChild(Row(Grow(status), Button("取消", window.Hide), Button("保存设置", () => Apply(false), true)));
    }

    void SoundEdited()
    {
        if (!loading) setSound((int)trayVolume.Value, trayMute.ButtonPressed);
    }
    public void SyncSound(AiSettings s)
    {
        loading = true;
        volume.Value = trayVolume.Value = s.Volume;
        percent.Text = trayPercent.Text = $"{s.Volume}%";
        mute.ButtonPressed = trayMute.ButtonPressed = s.Mute;
        loading = false;
    }
    public void ShowSound(AiSettings s)
    {
        SyncSound(s);
        Center(sound, 370, 116, dpi);
    }
    public void Show(AiSettings s)
    {
        if (window.Visible) { window.GrabFocus(); return; }
        loading = true;
        enabled.ButtonPressed = s.Enabled;
        provider.Select(s.Official ? 1 : 0);
        url.Editable = !s.Official;
        url.Text = s.BaseUrl;
        key.Text = s.Key;
        model.Text = s.Model;
        effort.Select(Array.IndexOf(efforts, s.Effort));
        context.ButtonPressed = s.Context;
        count.Value = s.HistoryCount;
        tokens.Value = s.MaxTokens;
        brief.ButtonPressed = s.Short;
        limit.Value = s.Limit;
        vision.ButtonPressed = s.Vision;
        titles.ButtonPressed = s.Titles;
        shareState.ButtonPressed = s.ShareState;
        reactions.ButtonPressed = s.Reactions;
        interval.Select(Array.IndexOf(AiSettings.Intervals, s.Minutes));
        personas.Clear();
        personas.AddRange(s.Personas);
        SelectPerson(s.Selected);
        RefreshRecipe();
        RefreshJournal();
        SyncSound(s);
        Endpoints();
        Center(window, 660, 670, dpi);
    }
    public void Notice(string text) => status.Text = text;
    void Endpoints()
    {
        var api = ApiEndpoints.Parse(url.Text);
        modelsUrl.Text = modelsUrl.TooltipText = $"GET    {api?.Models?.AbsoluteUri ?? "请输入 HTTPS 地址或本机 HTTP 地址"}";
        chatUrl.Text = chatUrl.TooltipText = $"POST  {api?.Chat?.AbsoluteUri ?? "…"}";
        ClearModels();
    }
    void ClearModels() { models.Clear(); models.AddItem("选择模型"); }
    public void Populate(AiSettings from, string[] ids)
    {
        if (from.Api != ApiEndpoints.Parse(url.Text) || key.Text.Trim() != from.Key) return;
        ClearModels();
        foreach (string id in ids) models.AddItem(id);
        int index = Array.IndexOf(ids, model.Text);
        if (index < 0 && model.Text == "" && ids.Length > 0) { model.Text = ids[0]; index = 0; }
        models.Select(index + 1);
        Notice($"获取到 {ids.Length} 个模型，可手动填写。");
    }
    void Remember() => personas[selected] = new(name.Text.Trim(), prompt.Text.Trim(), Persona.CleanNickname(nickname.Text));
    void SelectPerson(int i)
    {
        people.Clear();
        foreach (var p in personas) people.AddItem(p.Name);
        selected = i;
        people.Select(i);
        name.Text = personas[i].Name;
        nickname.Text = personas[i].Nickname;
        prompt.Text = personas[i].Prompt;
        CheckPersona();
    }
    AiSettings Draft()
    {
        Remember();
        foreach (var n in new[] { tokens, count, limit }) n.Apply();
        return new AiSettings
        {
            Enabled = enabled.ButtonPressed, Official = provider.Selected == 1, BaseUrl = url.Text,
            Key = key.Text, Model = model.Text, Effort = efforts[effort.Selected], Context = context.ButtonPressed,
            HistoryCount = (int)count.Value, MaxTokens = (int)tokens.Value, Short = brief.ButtonPressed, Limit = (int)limit.Value,
            Vision = vision.ButtonPressed, Titles = titles.ButtonPressed, ShareState = shareState.ButtonPressed,
            Minutes = AiSettings.Intervals[interval.Selected], Reactions = reactions.ButtonPressed,
            Volume = (int)volume.Value, Mute = mute.ButtonPressed, Personas = personas.ToArray(), Selected = selected
        }.Normalize();
    }
    void Fetch()
    {
        if (!Authorized) { Notice("请先确认联网范围并勾选「启用 AI 陪伴」。"); return; }
        var s = Draft();
        if (s.Api == null || s.Key == "") { Notice("请先填写有效的地址和 API Key。"); return; }
        list(s);
    }
    bool ValidNicknames(AiSettings s)
    {
        if (personas.Any(p => SharingPolicy.Confidential(p.Nickname, s.Key)))
        { Notice("桌宠昵称可能含有敏感信息，请修改后再试。"); return false; }
        if (personas.Any(p => p.NicknameTooLong()))
        { Notice($"桌宠昵称最多 {Persona.NicknameLimit} 个字符，请缩短后再试。"); return false; }
        return true;
    }
    void Apply(bool observe)
    {
        var s = Draft();
        if (!ValidNicknames(s)) return;
        if (s.Enabled && personas.Any(p => p.Name == "" || p.Prompt == "")) { Notice("请补全人设名称和提示词。"); return; }
        if ((observe || s.Enabled) && !s.Ready) { Notice("请启用 AI 并填写有效地址、密钥和模型。"); return; }
        if (s.Enabled && s.BaseUrl != "" && s.Api == null) { Notice("地址需要 HTTPS 或本机 HTTP，不能含查询参数。"); return; }
        save(s, observe);
    }
    public void Hide() => window.Hide();
}
