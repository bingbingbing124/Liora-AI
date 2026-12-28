using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core.Ai;

namespace DesktopPet.Core;

public enum DesktopAction { Window, Taskbar, Chase, Peek, Latch, Tug, Push, Nap, Tilt, LookDown }
public enum ActionKind { Clip, Travel, Navigation, Habit, Interaction, Story }
public enum IdleStyle { None, Calm, Curious, Active, Shy, Game }
public enum StartPose { Settled, Stand, Elevated, Resting, Peeking, Seated, StandOrSit }
public enum Completion { Clip, Posture, Moving, Window, Taskbar, SafePlace, Peek, ExitPeek, Sleep, Habit, Play, Pounce, Tail, Story, Desk }
[Flags]
public enum Requirement { None = 0, Mouse = 1, Mischief = 2, Windows = 4, Titles = 8 }

public record ActionDefinition(string Id, string Label, string Description, ActionKind Kind,
    IReadOnlyList<ActionSource> Sources, Completion End, Intent Intent = Intent.None,
    StartPose Pose = StartPose.Settled, Requirement Requires = Requirement.None, bool Intrusive = false,
    double Timeout = 30, double Hold = 0, double StepDelay = .05,
    Travel? Mode = null, DesktopAction? Menu = null, bool Keyword = false, bool Gift = false,
    DeskTheme? ShortDesk = null)
{
    public bool Allows(ActionSource source) => Sources.Contains(source);
    public bool Permitted(ActionPermissions permissions, bool titles = false) =>
        (!Requires.HasFlag(Requirement.Mouse) || permissions.Mouse) &&
        (!Requires.HasFlag(Requirement.Windows) || permissions.Windows) &&
        (!Requires.HasFlag(Requirement.Mischief) || permissions.Mischief) &&
        (!Requires.HasFlag(Requirement.Titles) || titles);

    // A preview can explicitly return to standing. Model offers describe the current pose.
    public bool Fits(PetMotion pet, bool prepareStand = false) => Pose switch
    {
        StartPose.Peeking => pet.PeekHandle != 0,
        StartPose.Resting => pet.CanResize && pet.Resting,
        StartPose.StandOrSit => pet.CanResize && pet.Habit == Habit.None && (prepareStand || pet.Mode is Travel.Stand or Travel.Sit),
        StartPose.Seated => pet.CanResize && pet.Habit == Habit.None && pet.Mode == Travel.Sit,
        StartPose.Elevated => pet.CanResize && pet.Habit == Habit.None && pet.Elevated,
        StartPose.Stand => pet.CanResize && pet.Habit == Habit.None && (prepareStand || pet.Mode == Travel.Stand),
        _ => pet.CanResize && pet.Habit == Habit.None
    };
}

public sealed record Performance(string Id, string Label, string Description, string Clip, PoseRegion Region,
    int Cycles, IReadOnlyList<ActionSource> Sources, bool Gift = false, int Version = 1, DailyMotion? Daily = null, HandProp? Prop = null,
    string Parts = "", IdleStyle Idle = IdleStyle.None)
    : ActionDefinition(Id, Label, Description, ActionKind.Clip, Sources, Completion.Clip, Pose: Daily?.Pose ?? StartPose.Stand,
        Timeout: 20, Gift: Gift, Intrusive: Prop != null || Id == "stretch_up");

public static class ActionCatalog
{
    static readonly IReadOnlyList<ActionSource> Shared = Array.AsReadOnly(new[] { ActionSource.Tray, ActionSource.Autonomous, ActionSource.Model });
    static readonly IReadOnlyList<ActionSource> Local = Array.AsReadOnly(new[] { ActionSource.Tray, ActionSource.Autonomous });
    static readonly IReadOnlyList<ActionSource> Model = Array.AsReadOnly(new[] { ActionSource.Model });
    static readonly IReadOnlyList<ActionSource> Autonomous = Array.AsReadOnly(new[] { ActionSource.Autonomous });
    static readonly IReadOnlyList<ActionSource> Previews = Array.AsReadOnly(new[]
        { ActionSource.Tray, ActionSource.Touch, ActionSource.Autonomous, ActionSource.Model, ActionSource.Gallery });
    static readonly IReadOnlyList<ActionSource> LocalDetails = [ActionSource.Tray, ActionSource.Autonomous, ActionSource.Gallery];
    static readonly IReadOnlyList<ActionSource> Requested = [ActionSource.Tray, ActionSource.Model, ActionSource.Gallery];
    static readonly IReadOnlyList<ActionSource> DailySources = [ActionSource.Tray, ActionSource.Autonomous, ActionSource.Model, ActionSource.Gallery];

    static Performance Detail(string id, string label, string usage, IdleStyle idle,
        string parts, float seconds, StartPose pose = StartPose.Stand, bool freeLook = false, string[]? tracks = null, bool localOnly = false) =>
        new(id, label, usage, id, PoseRegion.Detail, 1,
            localOnly ? LocalDetails : idle == IdleStyle.None ? Requested : DailySources,
            Daily: new(seconds, pose, freeLook, tracks), Parts: parts, Idle: idle);
    static Performance Hold(string id, string label, string usage, IdleStyle idle,
        string group, string parts, float seconds, HandProp prop, StartPose pose = StartPose.Stand) =>
        new(id, label, usage, id, PoseRegion.Detail, 1, idle == IdleStyle.None ? Requested : DailySources,
            Daily: new(seconds, pose, false, null), Prop: prop with { Group = group }, Parts: parts, Idle: idle);
    const Requirement Play = Requirement.Mouse | Requirement.Mischief;
    const Requirement Named = Requirement.Windows | Requirement.Titles;

    public static readonly Performance Wave = new("wave", "挥手", "抬手打招呼", "Wave", PoseRegion.UpperBody, 1, Previews, Gift: true);
    public static readonly Performance Breathe = new("breathe", "深呼吸 · 三轮", "慢慢做三次深呼吸", "Breathe", PoseRegion.Torso, 3, Previews, Gift: true);
    public static readonly Performance Bow = new("bow", "点头致意", "轻轻点头回应", "Bow", PoseRegion.Neck, 1, Previews, Gift: true);
    public static readonly IReadOnlyList<ActionDefinition> Entries = Array.AsReadOnly<ActionDefinition>(
    [
        new("stand", "站立", "停下来站稳", ActionKind.Travel, Local, Completion.Posture, Intent.Stand, Mode: Travel.Stand),
        new("walk", "散步", "沿脚下的平台散步", ActionKind.Travel, Shared, Completion.Moving, Intent.Stroll,
            Intrusive: true, Hold: 15, StepDelay: 2, Mode: Travel.Walk),
        new("light_jog", "小步慢跑", "沿平台慢跑", ActionKind.Travel, Shared, Completion.Moving, Intent.Jog,
            Intrusive: true, Hold: 15, StepDelay: 2, Mode: Travel.LightJog),
        new("sit", "坐下", "在落脚处坐下", ActionKind.Travel, Shared, Completion.Posture, Intent.Rest,
            Hold: 22, StepDelay: 1, Mode: Travel.Sit),
        new("fast_run", "快跑冲刺", "沿平台快跑", ActionKind.Travel, Shared, Completion.Moving, Intent.Sprint,
            Intrusive: true, Hold: 15, StepDelay: 2, Mode: Travel.FastRun),
        new("visit_window", "前往指针下的窗口", "前往本地选定的窗口", ActionKind.Navigation, Local, Completion.Window,
            Intent.Explore, Requires: Requirement.Windows, Menu: DesktopAction.Window),
        new("return_taskbar", "回到任务栏（跳跃或飞行）", "回到任务栏落稳", ActionKind.Navigation, Shared,
            Completion.Taskbar, Intent.Taskbar, Menu: DesktopAction.Taskbar),
        new("pounce_cursor", "追到指针 / 起跳飞扑", "朝指针做飞扑动作", ActionKind.Interaction, Shared, Completion.Pounce,
            Intent.Pounce, Requires: Play, Intrusive: true, Hold: 18, Menu: DesktopAction.Chase),
        new("peek_window", "躲到边框后探头", "躲到可用窗口边缘探头", ActionKind.Navigation, Shared, Completion.Peek,
            Intent.Peek, Requires: Requirement.Windows, Intrusive: true, Hold: 22, StepDelay: 22, Menu: DesktopAction.Peek),
        new("exit_peek", "起身", "从探头位置退回", ActionKind.Navigation, [ActionSource.Tray, ActionSource.Model], Completion.ExitPeek, Pose: StartPose.Peeking),
        new("swing_cursor", "抓鼠标荡秋千", "挂在指针上荡秋千", ActionKind.Interaction, Shared, Completion.Play,
            Intent.Latch, Requires: Play, Intrusive: true, Hold: 8, Menu: DesktopAction.Latch),
        new("tug_cursor", "拔河拽慢鼠标", "与指针拔河", ActionKind.Interaction, Local, Completion.Play,
            Intent.Tug, Requires: Play, Menu: DesktopAction.Tug),
        new("push_window", "推动附近窗口", "尝试推动本地选定的窗口", ActionKind.Interaction, Local, Completion.Play,
            Intent.Push, Requires: Requirement.Windows | Requirement.Mischief, Menu: DesktopAction.Push),
        new("sleep", "打瞌睡与卧倒", "打瞌睡后卧倒睡觉", ActionKind.Habit, Shared, Completion.Sleep,
            Intent.Nap, Hold: 30, StepDelay: 30, Menu: DesktopAction.Nap),
        new("tilt_head", "好奇歪头", "好奇地歪头", ActionKind.Habit, Shared, Completion.Habit,
            Intent.Tilt, Hold: 3, Menu: DesktopAction.Tilt, Gift: true),
        new("edge_look_down", "边缘探崖", "从高处向下看", ActionKind.Habit, Shared, Completion.Habit,
            Intent.LookDown, StartPose.Elevated, Intrusive: true, Hold: 3, Menu: DesktopAction.LookDown),
        new("wake_up", "醒来", "从睡眠中起身", ActionKind.Habit, Model, Completion.Habit, Pose: StartPose.Resting, Hold: 3),
        new("climb_window", "攀窗", "爬上附近可达窗口", ActionKind.Navigation, [ActionSource.Autonomous, ActionSource.Model],
            Completion.Window, Intent.Climb, Requires: Requirement.Windows, Intrusive: true),
        new("fly_to_active_window", "飞往前台", "飞到前台窗口顶沿", ActionKind.Navigation, Model, Completion.Window,
            Requires: Named, Intrusive: true),
        new("fly_to_window", "飞往指定窗口", "按标题关键词飞到可见窗口顶沿", ActionKind.Navigation, Model, Completion.Window,
            Requires: Named, Intrusive: true, Keyword: true),
        new("lower_right", "去右下角", "移到当前屏幕右下角安全落脚，给用户腾空间", ActionKind.Navigation, Model, Completion.SafePlace),
        new("lower_left", "去左下角", "移到当前屏幕左下角安全落脚，减少遮挡", ActionKind.Navigation, Model, Completion.SafePlace),
        new("come_near", "靠近指针", "在指针附近安全落脚，靠近陪伴", ActionKind.Navigation, Model, Completion.SafePlace, Requires: Requirement.Mouse),
        new("happy_tail", "摇尾巴", "高兴地摇尾巴", ActionKind.Interaction, Model, Completion.Tail, Hold: 3, Gift: true),
        new("desk_office", "陪我办公", "摆好桌椅和电脑，陪你工作", ActionKind.Story, [ActionSource.Tray], Completion.Desk),
        new("companion_office", "限时办公", "陪伴工作后自动收桌", ActionKind.Story, Autonomous, Completion.Desk),
        new("work_brief", "短时陪我办公", "陪你工作一小会儿，打字后自动收桌", ActionKind.Story, Model, Completion.Desk,
            Intrusive: true, ShortDesk: DeskTheme.Office),
        new("desk_diary", "写日记", "在小书桌上写几行字后收桌", ActionKind.Story, [ActionSource.Tray, ActionSource.Model],
            Completion.Desk, Intrusive: true, ShortDesk: DeskTheme.Diary),
        new("desk_paint", "画画", "画一张小画给你看后收桌", ActionKind.Story, [ActionSource.Tray, ActionSource.Model],
            Completion.Desk, Intrusive: true, ShortDesk: DeskTheme.Paint),
        Wave, Breathe, Bow,
        Detail("loosen", "轻轻松肩", "久站后轻轻松肩", IdleStyle.Calm,
            "双肩、上臂", 2.2f, freeLook: true),
        Detail("stretch_up", "伸个懒腰", "站着伸懒腰舒展双臂", IdleStyle.Active,
            "胸背、双臂、头颈", 3.6f),
        Detail("offer_hand", "伸手邀请", "伸手邀请你过来", IdleStyle.None,
            "左臂、手腕", 2.6f, freeLook: true, tracks: ["handL0", "handL1", "handL2"]),
        Detail("listen_in", "凑近倾听", "凑近听你说悄悄话", IdleStyle.None,
            "胸背、头颈", 3.2f, tracks: ["chest", "neck", "head"]),
        Detail("bashful", "害羞收肩", "被夸时害羞收肩", IdleStyle.Shy,
            "双肩、头颈、脸颊", 2.8f),
        Detail("blink_tilt", "眨眼歪头", "好奇时眨眼歪头", IdleStyle.Curious,
            "眼睑、头颈", 2.4f, localOnly: true),
        Detail("wing_flick", "抖抖翅尖", "高兴时轻抖翅尖", IdleStyle.Active,
            "翼臂、翼尖", 1.9f, freeLook: true, localOnly: true),
        Detail("seat_swing", "坐着晃脚", "坐稳后悠闲晃脚", IdleStyle.Active,
            "坐姿 · 右小腿、脚尖", 3.5f, StartPose.Seated, freeLook: true),
        Detail("seat_ease", "托腮放松", "坐稳后托腮发呆", IdleStyle.Calm,
            "坐姿 · 胸背、头颈、托腮手", 3.1f, StartPose.Seated, tracks: ["chest", "neck", "head"]),
        Hold("eat_watermelon", "吃西瓜", "站着咬两口西瓜", IdleStyle.None,
            "饮食", "双手、嘴 · 换边咬两口", 5.8f,
            new("melon", new(20.8f, -10, 6), new(-23.8f, -11, 6), new(-6,0,0), new(6,0,0), ["watermelon"])),
        Hold("eat_meal", "吃饭", "站着端碗吃饭", IdleStyle.None,
            "饮食", "左手端碗、右手夹饭", 6.2f,
            new("rice", new(14, -8, 4), new(-2, -3, 3), new(0,0,0), null, ["bowl","chopstick"])),
        Hold("chew_gpu", "啃电子设备", "站着把迷你显卡当零食啃，调皮搞怪", IdleStyle.None,
            "饮食", "双手、嘴 · 尝一角显卡", 5.1f,
            new("gpu", new(23, -3, 6), new(-23, -1, 6), new(14,9,-2))),
        Hold("drink_milk_tea", "喝奶茶", "站着喝一口奶茶，休息片刻", IdleStyle.Calm,
            "饮食", "双手、嘴 · 吸一口再摇匀", 5.4f,
            new("tea", new(10.9f, -2, 3.8f), new(-10.9f, 1, 3.8f), new(0,23,-12), null, ["glass"])),
        Hold("play_phone", "玩手机", "站着刷手机回消息，打发时间", IdleStyle.Curious,
            "娱乐与阅读", "双手、头眼 · 滑动打字", 6,
            new("phone", new(10, -4, 3), new(-10, -2, 3))),
        Hold("read_book", "看书", "站着或坐稳后翻书阅读，安静陪伴", IdleStyle.Calm,
            "娱乐与阅读", "站姿或坐稳 · 双手翻页、头眼", 6.4f,
            new("book", new(13, -6, 3), new(-13, -5, 3)), StartPose.StandOrSit),
        Hold("taste_ice", "尝薄荷甜筒", "站着尝薄荷甜筒", IdleStyle.None,
            "饮食", "右手、嘴 · 低头轻尝", 4.8f,
            new("cone", null, new(-7, -1, 4), new(0,16,-4), null, ["ice-cream-cne","ice-cream-scoop-mint"])),
        Hold("sneak_bite", "偷吃饼干", "站着偷吃饼干", IdleStyle.None,
            "饮食", "右手、嘴 · 左右张望", 4.5f,
            new("biscuit", null, new(-10, -5, 4), new(2,8,-2), null, ["biscuit"])),
        Hold("share_donut", "递给你甜甜圈", "站着递给你甜甜圈", IdleStyle.None,
            "饮食", "左手前伸、头颈", 4.3f,
            new("donut", new(14, -6, 6), null, Models: ["donut-sprinkles"])),
        Hold("play_console", "玩掌机", "坐稳后玩掌机游戏，自娱自乐", IdleStyle.Game,
            "娱乐与阅读", "坐稳 · 双手、肩颈", 6,
            new("console", new(23.5f, -3, 4), new(-23.5f, -2, 4)), StartPose.Seated),
        Hold("book_peek", "书后偷看", "站着躲到书后偷看", IdleStyle.Shy,
            "娱乐与阅读", "双手、头眼 · 探出又躲回", 5.3f,
            new("book", new(13, -6, 3), new(-13, -5, 3))),
        Hold("check_mirror", "照小圆镜", "站着照镜子整理头发", IdleStyle.Curious,
            "生活与魔法", "右手持镜、左手拢发", 5,
            new("mirror", new(0,0,0), new(-4, -2, 3))),
        Hold("count_coins", "清点金币", "坐稳后清点金币", IdleStyle.Curious,
            "生活与魔法", "坐稳 · 双手、头眼", 5.6f,
            new("coins", new(3, -4, -3), new(-3, -4, -3)), StartPose.Seated),
        Hold("inspect_gem", "把玩宝石", "站着抛接宝石", IdleStyle.None,
            "生活与魔法", "左手抛接、头眼", 4.8f,
            new("gem", new(3, -10, -3), null)),
        Hold("palm_spell", "掌心魔法", "站着让掌心亮起魔法", IdleStyle.None,
            "生活与魔法", "双掌聚光、头眼", 5.2f,
            new("spell", new(14, -5, 0), new(-14, -5, 0))),
        Story(StoryKind.Patrol, "巡游"), Story(StoryKind.Bedtime, "准备入睡"), Story(StoryKind.Hide, "躲猫猫"),
        Story(StoryKind.Tail, "玩尾巴"), Story(StoryKind.Welcome, "迎接")
    ]);

    static ActionDefinition Story(StoryKind kind, string label) =>
        new("story_" + kind, label, "自主" + label, ActionKind.Story, Autonomous, Completion.Story);
    static readonly Dictionary<string, ActionDefinition> ById = Entries.ToDictionary(x => x.Id);
    public static readonly IReadOnlyList<Performance> Clips = Array.AsReadOnly(Entries.OfType<Performance>().ToArray());
    public static ActionDefinition? Lookup(string id) => ById.GetValueOrDefault(id);
    public static Performance? Find(string id) => Lookup(id) as Performance;
    public static Performance? Reaction(Gesture gesture) => gesture == Gesture.Poke ? Wave : null;
    public static string Name(Intent intent) => Entries.Single(x => x.Intent != Intent.None && x.Intent == intent).Id;
    public static ActionDefinition TravelItem(Travel mode) => Entries.Single(x => x.Mode == mode);
    public static ActionDefinition TrayItem(DesktopAction menu, bool peeking = false) =>
        menu == DesktopAction.Peek && peeking ? ById["exit_peek"] : Entries.Single(x => x.Menu == menu);
}
