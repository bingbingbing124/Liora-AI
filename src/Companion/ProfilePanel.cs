using System;
using System.Linq;
using DesktopPet.Behavior;
using DesktopPet.Core.Ai;
using Godot;
using static DesktopPet.Companion.Ui;

namespace DesktopPet.Companion;

internal sealed partial class SettingsPanel
{
    readonly CompanionProfile profile;
    readonly Label summary = Hint(""), changed = Hint(""), personaNotice = Hint(""), drift = Hint(""), ledger = Hint("");
    readonly CheckBox mood = new() { Text = "动态小脾气" }, habits = new() { Text = "长期相处变化" },
        memoryEnabled = new() { Text = "聊天时附上记忆小抄" };
    readonly HSlider[] sliders = new HSlider[6];
    readonly Label[] values = new Label[6];
    readonly LineEdit note = Grow(new LineEdit { PlaceholderText = "手写小纸条，最多 40 字", MaxLength = 40 });
    readonly OptionButton notes = Options();
    Button generate = null!;
    public bool Compiling { set => generate.Disabled = value; }
    public bool Matches(AiSettings from) => window.Visible && prompt.Text.Trim() == from.Personas[from.Selected].Prompt &&
        Persona.CleanNickname(nickname.Text) == from.Personas[from.Selected].Nickname &&
        ApiEndpoints.Parse(url.Text) == from.Api && model.Text.Trim() == from.Model && key.Text.Trim() == from.Key;

    void BuildProfile(VBoxContainer behavior, VBoxContainer journal, Action<AiSettings> compile)
    {
        generate = Button("根据人设生成行为权重", () =>
        {
            if (!Authorized) { Notice("请先确认联网范围并勾选「启用 AI 陪伴」。"); return; }
            if (prompt.Text.Trim().Length == 0 || personas.Where((p, i) => i != selected).Any(p => p.Prompt == "" || p.Name == "") ||
                name.Text.Trim() == "") { Notice("请先补全人设名称和提示词。"); return; }
            var draft = Draft();
            if (!ValidNicknames(draft)) return;
            if (draft.Api == null || draft.Key == "" || draft.Model == "")
            {
                Notice("生成需要地址、密钥和模型。原权重已保留，可离线调节。");
                return;
            }
            compile(draft);
        }, true);
        behavior.AddChild(Row(generate, Grow(new Control()), Button("恢复默认", () =>
            SaveRecipe(profile.Recipe with { Weights = new(), Summary = "", PersonaHash = BehaviorRecipe.Hash(prompt.Text) }))));
        behavior.AddChild(Hint("生成仅发送当前人设与昵称一次。滑块和开关立即保存，关闭窗口也会保留。1.00 为原频率。"));
        behavior.AddChild(summary);
        behavior.AddChild(changed);
        prompt.TextChanged += CheckPersona;
        string[] captions = ["捣蛋欲", "黏人度", "偷看 / 警惕", "好动 / 玩心", "懒散 / 犯困", "话痨度"];
        for (int i = 0; i < sliders.Length; i++)
        {
            var slider = sliders[i] = Grow(new HSlider
            {
                MinValue = i == 5 ? 0 : .2, MaxValue = i == 5 ? 2 : 2.5, Step = .01,
                CustomMinimumSize = new(120, 24), TooltipText = captions[i], Scrollable = false
            });
            var value = values[i] = Text("", 15, Plum);
            value.CustomMinimumSize = new(48, 0);
            behavior.AddChild(Field(captions[i], slider, value));
            slider.ValueChanged += _ =>
            {
                float At(int index) => (float)sliders[index].Value;
                SaveRecipe(profile.Recipe with { Weights = new(At(0), At(1), At(2), At(3), At(4), At(5)) });
            };
        }
        behavior.AddChild(Hint("话痨度只调节已开启的主动观察和互动吐槽。0 关闭主动搭话，手动聊天不受影响。"));
        behavior.AddChild(Row(mood, habits));
        behavior.AddChild(drift);
        mood.Toggled += on => SaveRecipe(profile.Recipe with { DynamicMoodEnabled = on });
        habits.Toggled += on => SaveRecipe(profile.Recipe with { HabitDriftEnabled = on });

        journal.AddChild(Text("印象小账本", 18, Plum));
        journal.AddChild(ledger);
        journal.AddChild(Row(Button("重置相处记录", () => JournalResult(profile.ResetHistory(DateTimeOffset.Now))),
            Grow(Hint("重置统计、情绪和相处变化，保留相识日期、纸条与配方。"))));
        journal.AddChild(new HSeparator());
        journal.AddChild(memoryEnabled);
        memoryEnabled.Toggled += on => SaveRecipe(profile.Recipe with { MemoryEnabled = on });
        journal.AddChild(Hint("开关立即生效。开启时，手动聊天会向所选服务发送相识天数、简短印象和纸条，共最多 200 字。关闭后仍在本机计数。"));
        journal.AddChild(Text("手写小纸条", 18, Plum));
        journal.AddChild(Row(note, Button("新增纸条", AddNote)));
        note.TextSubmitted += _ => AddNote();
        journal.AddChild(Row(Grow(notes), Button("删除选中", () =>
        {
            var m = profile.Memory;
            int index = notes.Selected;
            if (index >= 0 && index < m.Notes.Length) SaveJournal(m with { Notes = m.Notes.Where((_, i) => i != index).ToArray() });
        })));
        journal.AddChild(Row(Grow(Hint("最多 15 条，优先使用最新纸条。不会从聊天自动摘录。")), Button("清空小纸条", () =>
            SaveJournal(profile.Memory with { Notes = [] }))));
    }

    void CheckPersona()
    {
        changed.Text = personaNotice.Text = profile.Recipe.Changed(prompt.Text) ? "人设已变更，可重新生成权重" : "";
        changed.Visible = personaNotice.Visible = changed.Text != "";
    }
    public void SaveRecipe(BehaviorRecipe next)
    {
        Notice(profile.Update(next, DateTimeOffset.Now) ? "行为设置已保存，立即生效。" : profile.Warning);
        RefreshRecipe();
    }
    void RefreshRecipe()
    {
        var r = profile.Recipe;
        var w = r.Weights;
        float[] numbers = [w.Mischief, w.Clingy, w.Peek, w.Playful, w.Lazy, w.Chattiness];
        for (int i = 0; i < sliders.Length; i++)
        {
            sliders[i].SetValueNoSignal(numbers[i]);
            values[i].Text = numbers[i].ToString("0.00");
        }
        mood.SetPressedNoSignal(r.DynamicMoodEnabled);
        habits.SetPressedNoSignal(r.HabitDriftEnabled);
        memoryEnabled.SetPressedNoSignal(r.MemoryEnabled);
        summary.Text = r.Summary == "" ? "AI 总结尚未生成" : "AI 总结　" + r.Summary;
        CheckPersona();
        var d = profile.Memory.Drift(r.HabitDriftEnabled);
        drift.Text = $"相处变化　捣蛋 {d.Mischief:+0.00;-0.00;0.00}　黏人 {d.Clingy:+0.00;-0.00;0.00}　偷看 {d.Peek:+0.00;-0.00;0.00}";
    }
    void AddNote()
    {
        var m = profile.Memory;
        if (m.Notes.Length >= 15) { Notice("已满 15 条，请先删除一条。"); return; }
        if (string.IsNullOrWhiteSpace(note.Text)) { Notice("请填写纸条内容。"); return; }
        if (SaveJournal(m.AddNote(note.Text))) note.Clear();
    }
    bool SaveJournal(PetMemory next) => JournalResult(profile.Update(next, DateTimeOffset.Now));
    bool JournalResult(bool saved)
    {
        if (!saved) { Notice(profile.Warning); return false; }
        RefreshJournal();
        RefreshRecipe();
        Notice("相处记录已保存。");
        return true;
    }
    void RefreshJournal()
    {
        var m = profile.Memory;
        var now = DateTimeOffset.Now;
        ledger.Text = $"相识第 {m.Days(now)} 天　{m.Impression(now, profile.Recipe.DynamicMoodEnabled)}\n聊天 {m.TotalChats}　抚摸 {m.TotalPats}　抓起 {m.TotalGrabs}　甩动 {m.TotalShakes}　深夜互动 {m.LateNightCount}";
        notes.Clear();
        foreach (var text in m.Notes) notes.AddItem(text);
        if (m.Notes.Length > 0) notes.Select(m.Notes.Length - 1);
        else notes.Text = "还没有纸条";
    }
}
