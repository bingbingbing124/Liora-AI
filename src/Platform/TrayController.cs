using System;
using System.Linq;
using Godot;
using DesktopPet.Core;
using DesktopPet.Behavior;

namespace DesktopPet.Platform;

public partial class TrayController : StatusIndicator
{
    // The top level keeps visibility, recall, size and quit. Everything else
    // lives in one submenu per category. Item IDs are unique across popup,
    // actions, behavior, companion and system, so one dispatcher serves them
    // all. Always address items by ID: indices shift whenever items move.
    readonly PopupMenu popup = new() { PreferNativeMenu = true };
    readonly PopupMenu actions = new() { PreferNativeMenu = true };
    readonly PopupMenu behavior = new() { PreferNativeMenu = true };
    readonly PopupMenu companion = new() { PreferNativeMenu = true };
    readonly PopupMenu system = new() { PreferNativeMenu = true };
    readonly PopupMenu sizes = new() { PreferNativeMenu = true };
    readonly PopupMenu personality = new() { PreferNativeMenu = true };
    readonly PopupMenu previews = new() { PreferNativeMenu = true };
    readonly PopupMenu tests = new() { PreferNativeMenu = true };
    readonly PopupMenu resistance = new() { PreferNativeMenu = true };
    const int ActionsMenu = 60, BehaviorMenu = 61, CompanionMenu = 62, SystemMenu = 63;
    static readonly string[] Travels = ActionCatalog.Entries.Where(x => x.Mode != null && x.Allows(ActionSource.Tray))
        .OrderBy(x => x.Mode).Select(x => x.Label).ToArray();
    int selected = 0;
    public bool Hidden { get; private set; }
    public bool InteractionEnabled { get; private set; } = true;
    public bool WindowsEnabled { get; private set; } = true;
    public PerformanceMode Performance { get; private set; }
    public PersonalityMode Personality { get; private set; }
    public bool MischiefEnabled { get; private set; }
    public bool Autonomous { get; private set; }
    public bool Quiet { get; private set; }
    public event Action<DeskTheme?>? DeskRequested;
    public void ShowDesk(bool busy) => actions.SetItemDisabled(actions.GetItemIndex(74), !busy);
    public event Action? Changed;
    public event Action? SettingsRequested, ChatRequested, VolumeRequested, MuteRequested;
    public event Action? CancelRequested;
    public event Action? ShareRequested, KeepsakesRequested, JournalRequested;
    static void Check(PopupMenu menu, int id, bool value) => menu.SetItemChecked(menu.GetItemIndex(id), value);
    static void Label(PopupMenu menu, int id, string text) => menu.SetItemText(menu.GetItemIndex(id), text);
    public void ShowSound(int percent, bool mute)
    {
        Label(companion, 42, $"气泡音量 · {percent}%...");
        Check(companion, 43, mute);
    }
    public TugStrength Strength { get; private set; }
    void SelectStrength(TugStrength strength)
    {
        Strength = strength;
        for (int i = 0; i < 3; i++) resistance.SetItemChecked(i, i == (int)strength);
        Label(behavior, 34, "拔河阻力 · " + resistance.GetItemText((int)strength));
    }
    public void Setup(IDesktopPlatformBridge platform, Action recall, Action<Travel> choose,
        Action<DesktopAction> act, Action<Core.Performance?> preview, Func<Core.Performance, bool> canPreview,
        Func<Core.Performance, bool> hasAsset, Action<float> scale, PetState state)
    {
        var image = Image.CreateEmpty(32, 32, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        foreach (var (x, y, r) in new[] { (16, 21, 9), (5, 13, 4), (12, 6, 4), (21, 6, 4), (28, 13, 4) })
            for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++)
                    if ((i - x) * (i - x) + (j - y) * (j - y) <= r * r) image.SetPixel(i, j, new Color("f6aa57"));
        Icon = ImageTexture.CreateFromImage(image);
        Tooltip = "Liora · DesktopPet";

        // Top level. Submenus are attached before they are filled.
        AddChild(popup);
        popup.AddItem("隐藏桌宠", 0);
        popup.AddItem("召回主任务栏", 1);
        popup.AddSeparator();
        popup.AddSubmenuNodeItem("动作", actions, ActionsMenu);
        popup.AddSubmenuNodeItem("角色大小", sizes, 24);
        popup.AddSeparator();
        popup.AddSubmenuNodeItem("互动与性格", behavior, BehaviorMenu);
        popup.AddSubmenuNodeItem("AI 陪伴", companion, CompanionMenu);
        popup.AddSubmenuNodeItem("系统设置", system, SystemMenu);
        popup.AddSeparator();
        popup.AddItem("退出", 9);

        // 动作: travel mode, one-shot commands and the quick tests.
        for (int i = 0; i < Travels.Length; i++) actions.AddRadioCheckItem(Travels[i], 11 + i);
        Check(actions, 11, true);
        Label(popup, ActionsMenu, "动作 · " + Travels[0]);
        actions.AddSeparator();
        string MenuLabel(DesktopAction command)
        {
            var item = ActionCatalog.TrayItem(command);
            return item.Label + (command switch
            {
                DesktopAction.Peek => " / " + ActionCatalog.TrayItem(command, true).Label,
                DesktopAction.Taskbar => "",
                DesktopAction.Tug => "（真实强阻力，2 秒后）",
                _ => "（2 秒后）"
            });
        }
        for (int i = 0; i < (int)DesktopAction.Latch; i++)
            actions.AddItem(MenuLabel((DesktopAction)i), 20 + i);
        actions.AddSeparator();
        foreach (var theme in Enum.GetValues<DeskTheme>())
            actions.AddItem(ActionCatalog.Lookup(DeskSession.Id(theme))!.Label, 71 + (int)theme);
        actions.AddItem("收工 · 收起桌椅", 74);
        ShowDesk(false);
        actions.AddSeparator();
        actions.AddSubmenuNodeItem("动作预览", previews, 35);
        var clips = ActionCatalog.Clips.Where(x => x.Allows(ActionSource.Tray)).ToArray();
        foreach (var group in clips.GroupBy(c => c.Prop?.Group))
        {
            var menu = group.Key == null ? previews : new PopupMenu { PreferNativeMenu = true };
            if (menu != previews) previews.AddSubmenuNodeItem(group.Key!, menu);
            var items = group.ToArray();
            foreach (var clip in items)
            {
                string name = clip.Daily == null ? clip.Label : $"{clip.Label}  ·  {clip.Parts}";
                if (clip.Prop != null && !hasAsset(clip)) name += "（道具不可用）";
                menu.AddItem(name, Array.IndexOf(clips, clip));
            }
            menu.AboutToPopup += () =>
            {
                for (int i = 0; i < items.Length; i++) menu.SetItemDisabled(i, Hidden || !canPreview(items[i]));
            };
            menu.IdPressed += id =>
            {
                if (id == 99) preview(null);
                else if (id >= 0 && id < clips.Length) preview(clips[(int)id]);
            };
        }
        previews.AddSeparator();
        previews.AddItem("停止表演", 99);
        actions.AddSubmenuNodeItem("快捷测试（2 秒后）", tests, 33);
        foreach (var command in Enum.GetValues<DesktopAction>())
        {
            if (command < DesktopAction.Latch) continue;
            if (command == DesktopAction.Nap) tests.AddSeparator();
            tests.AddItem("测试：" + MenuLabel(command), (int)command);
        }
        tests.IdPressed += id => act((DesktopAction)id);

        // 角色大小
        for (int percent = 50; percent <= 200; percent += 25) sizes.AddRadioCheckItem($"{percent}%", percent);
        sizes.IdPressed += id => scale(id * .01f);
        ShowScale(state.UserScale);

        // 互动与性格: behavior switches, personality and tug strength.
        Autonomous = state.Autonomous;
        Quiet = state.Quiet;
        InteractionEnabled = state.InteractionEnabled;
        WindowsEnabled = state.WindowsEnabled;
        MischiefEnabled = state.MischiefEnabled;
        Personality = state.Personality;
        platform.PassThrough(!InteractionEnabled);
        behavior.AddCheckItem("自主行动", 30);
        behavior.AddCheckItem("安静陪伴模式", 36);
        Check(behavior, 36, Quiet);
        behavior.AddCheckItem("允许鼠标交互", 2);
        behavior.AddCheckItem("允许窗口互动", 10);
        behavior.AddCheckItem("允许调皮互动（抓鼠标 / 推窗口）", 32);
        Check(behavior, 30, Autonomous);
        Check(behavior, 2, InteractionEnabled);
        Check(behavior, 10, WindowsEnabled);
        Check(behavior, 32, MischiefEnabled);
        behavior.AddSeparator();
        behavior.AddSubmenuNodeItem("性格模式", personality, 31);
        personality.AddRadioCheckItem("乖巧陪伴", 0);
        personality.AddRadioCheckItem("活泼调皮", 1);
        void SyncPersonality()
        {
            for (int i = 0; i < 2; i++) personality.SetItemChecked(i, (int)Personality == i);
            Label(behavior, 31, "性格模式 · " + personality.GetItemText((int)Personality));
        }
        SyncPersonality();
        personality.IdPressed += id => { Personality = (PersonalityMode)id; SyncPersonality(); Changed?.Invoke(); };
        behavior.AddSubmenuNodeItem("拔河阻力", resistance, 34);
        resistance.AddRadioCheckItem("强", 0);
        resistance.AddRadioCheckItem("中", 1);
        resistance.AddRadioCheckItem("仅动作", 2);
        SelectStrength(state.Tug);
        resistance.IdPressed += id =>
        {
            platform.StopTug();
            SelectStrength((TugStrength)id);
            Changed?.Invoke();
        };

        // AI 陪伴
        companion.AddItem("呼出聊天气泡", 41);
        companion.AddItem("投喂文字或图片…", 45);
        companion.AddItem("情景记忆与牵挂…", 46);
        companion.AddItem("观察手记与习惯…", 47);
        companion.AddItem("停止 AI 回复、动作与氛围", 44);
        companion.AddItem("气泡音量...", 42);
        companion.AddCheckItem("气泡静音", 43);
        companion.AddSeparator();
        companion.AddItem("AI 陪伴与聊天设置...", 40);

        // 系统设置: frame rate and autostart.
        for (int i = 0; i < 3; i++) system.AddRadioCheckItem(new[] { "帧率 · 自动", "帧率 · 60 FPS", "帧率 · 省电" }[i], 4 + i);
        Performance = state.Performance;
        Check(system, 4 + (int)Performance, true);
        system.AddSeparator();
        system.AddCheckItem("登录 Windows 时启动", 8);
        Check(system, 8, platform.StartWithWindows);

        void SyncTests()
        {
            bool play = MischiefEnabled && !Hidden;
            foreach (var item in ActionCatalog.Entries)
                if (item.Menu is { } menu && menu >= DesktopAction.Latch)
                    tests.SetItemDisabled(tests.GetItemIndex((int)menu), Hidden ||
                        !item.Permitted(new(WindowsEnabled, InteractionEnabled, MischiefEnabled)));
            behavior.SetItemDisabled(behavior.GetItemIndex(34), !play || !InteractionEnabled);
            if (!play || !InteractionEnabled) platform.StopTug();
        }
        SyncTests();
        void SelectTravel(int item)
        {
            choose((Travel)item);
            ShowTravel((Travel)item);
        }
        void Show(bool visible)
        {
            Hidden = !visible;
            Label(popup, 0, visible ? "隐藏桌宠" : "显示桌宠");
        }
        void Dispatch(long id)
        {
            switch (id)
            {
                case 0: Show(Hidden); break;
                case 1: recall(); Show(true); break;
                case 2:
                    InteractionEnabled = !InteractionEnabled;
                    Check(behavior, 2, InteractionEnabled);
                    platform.PassThrough(!InteractionEnabled);
                    break;
                case >= 4 and <= 6:
                    Performance = (PerformanceMode)(id - 4);
                    for (int i = 0; i < 3; i++) Check(system, 4 + i, i == (int)Performance);
                    break;
                case 8:
                    try { platform.StartWithWindows = !platform.StartWithWindows; Check(system, 8, platform.StartWithWindows); }
                    catch (Exception ex) { GD.PushError(ex.Message); }
                    break;
                case 10:
                    WindowsEnabled = !WindowsEnabled;
                    Check(behavior, 10, WindowsEnabled);
                    break;
                case >= 11 and <= 15: SelectTravel((int)id - 11); break;
                case >= 20 and <= 23: act((DesktopAction)(id - 20)); break;
                case >= 71 and <= 73: DeskRequested?.Invoke((DeskTheme)(id - 71)); return;
                case 74: DeskRequested?.Invoke(null); return;
                case 30:
                    Autonomous = !Autonomous;
                    Check(behavior, 30, Autonomous);
                    break;
                case 36:
                    Quiet = !Quiet;
                    Check(behavior, 36, Quiet);
                    break;
                case 32:
                    MischiefEnabled = !MischiefEnabled;
                    Check(behavior, 32, MischiefEnabled);
                    break;
                case 40: SettingsRequested?.Invoke(); return;
                case 41: ChatRequested?.Invoke(); return;
                case 42: VolumeRequested?.Invoke(); return;
                case 43: MuteRequested?.Invoke(); return;
                case 44: CancelRequested?.Invoke(); return;
                case 45: ShareRequested?.Invoke(); return;
                case 46: KeepsakesRequested?.Invoke(); return;
                case 47: JournalRequested?.Invoke(); return;
                case 9: platform.StopTug(); GetTree().Quit(); return;
                default: return;
            }
            SyncTests();
            if (id is 0 or 2 or 4 or 5 or 6 or 8 or 10 or 30 or 32 or 36) Changed?.Invoke();
        }
        // Each menu emits IdPressed only for its own items.
        foreach (var menu in new[] { popup, actions, behavior, companion, system }) menu.IdPressed += Dispatch;
        if (!NativeMenu.HasFeature(NativeMenu.Feature.PopupMenu))
            throw new NotSupportedException("Windows native tray menu unavailable.");
        Menu = GetPathTo(popup);
        Visible = true;
    }
    public void ShowTravel(Travel travel)
    {
        if ((int)travel == selected) return;
        selected = (int)travel;
        for (int i = 0; i < Travels.Length; i++) Check(actions, 11 + i, i == selected);
        Label(popup, ActionsMenu, "动作 · " + Travels[selected]);
    }
    public void ShowScale(float value)
    {
        for (int i = 0; i < 7; i++) sizes.SetItemChecked(i, MathF.Abs(value * 100 - 50 - i * 25) < .01f);
        Label(popup, 24, $"角色大小 · {value * 100:0.#}%");
    }
}
