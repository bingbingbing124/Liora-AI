using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DesktopPet.Behavior;
using DesktopPet.Core;
using DesktopPet.Core.Ai;
using Godot;

namespace DesktopPet.Companion;

internal sealed partial class CompanionSession
{
    SnapshotStore<Journal> journalStore = null!;
    Journal journal = Journal.Empty;
    JournalSampler sampler = new();
    bool journaling, journalReady, journalError, journalWriting;
    Task journalIo = Task.CompletedTask;
    double nextSample;
    CancellationTokenSource? polishing;

    void SetupJournal(string directory)
    {
        tray.JournalRequested += OpenJournal;
        journalStore = new(directory, "journal", Journal.Empty, value => value.Valid);
        LoadJournal();
    }

    void LoadJournal()
    {
        journalError = false;
        journalIo = Task.Run(() =>
        {
            try
            {
                var result = journalStore.Load();
                pending.Enqueue(() =>
                {
                    journalReady = true;
                    SetJournal(result);
                    PruneJournal();
                    if (journaling) JournalPage();
                });
            }
            catch { pending.Enqueue(JournalFailed); }
        });
    }

    void SetJournal(Journal value)
    {
        journal = value;
        pet.Preferences = value.Preferences.Play != 0 || value.Preferences.Rest != 0 ||
            value.Preferences.Seats.Any(x => x != 0) ? value.Preferences : null;
    }

    void JournalFailed()
    {
        CancelPolish();
        journalReady = journalWriting = false;
        journalError = true;
        sampler = new();
        SetJournal(Journal.Empty);
        Status("手记与习惯存档异常。已暂停，请检查版本、权限及其他实例后重试。");
        if (journaling) JournalPage();
    }

    // One writer, one latest snapshot. A completion never overwrites newer edits.
    void UpdateJournal(Journal next)
    {
        if (!journalReady || next == journal) return;
        SetJournal(next);
        if (!journalWriting) FlushJournal();
    }

    void FlushJournal()
    {
        journalWriting = true;
        var snapshot = journal;
        journalIo = Task.Run(() =>
        {
            journalStore.Save(snapshot);
            pending.Enqueue(() =>
            {
                journalWriting = false;
                if (snapshot != journal) FlushJournal();
                else if (journaling && message.Text == Saving) message.Text = "已保存到本机。";
            });
        });
        _ = journalIo.ContinueWith(_ => pending.Enqueue(JournalFailed), TaskContinuationOptions.OnlyOnFaulted);
    }

    void CloseJournal()
    {
        tray.JournalRequested -= OpenJournal;
        CancelPolish();
        try
        {
            journalIo.GetAwaiter().GetResult();
            if (journalWriting) journalStore.Save(journal);
        }
        catch { GD.PushWarning("手记与习惯存档未完成，请重新打开检查。"); }
        finally { journalStore.Dispose(); pet.Preferences = null; }
    }

    void PruneJournal()
    {
        if (!journalReady || bookBusy || bookError) return;
        UpdateJournal(journal.Prune(book));
        if (journaling) JournalPage();
    }

    void NoteInteraction(Interaction kind)
    {
        if (!Blocked && (journal.Enabled || journal.Learning))
            UpdateJournal(sampler.Interact(journal, Clock(), now, kind));
    }

    internal void NoteFeeling(Feeling before, Feeling after)
    {
        if (!journal.Enabled || Blocked || after.Mood <= before.Mood && after.Guard <= before.Guard) return;
        UpdateJournal(journal.Note(DayNote.LocalDay(Clock()), d => d with
        {
            Cheered = d.Cheered || after.Mood > before.Mood,
            Wary = d.Wary || after.Guard > before.Guard
        }));
    }

    bool Settled => pet.SafeSeat && !pet.Moving && (pet.DeepSleep ||
        pet.Mode == Travel.Sit && pet.Habit == Habit.None && director.Current == null);

    internal void NotePress()
    {
        if (journal.Learning) sampler.Press(pet.CurrentWork, pet.Center, !Blocked && Settled);
    }

    internal void NoteRelease()
    {
        if (journal.Learning && !Blocked) UpdateJournal(sampler.Release(journal, pet.Center, pet.HalfHeight * .4f));
    }

    void TickJournal()
    {
        if (!journal.Enabled && !journal.Learning) return;
        if (Blocked) { sampler.Break(); return; }
        if (now < nextSample) return;
        nextSample = now + .1;
        UpdateJournal(sampler.Sample(journal, Clock(), now, journal.Learning ? pet.CurrentWork : default,
            pet.Center, journal.Learning && Settled));
    }

    void CancelPolish()
    {
        polishing?.Cancel();
        polishing?.Dispose();
        polishing = null;
    }

    void PolishNote(DayNote note, string target, long pageId)
    {
        if (pageId != revision || !journaling || Blocked || !Running || !journal.Enabled ||
            target != Keepsake.Target(settings) || !note.HasEvents || !journal.Days.Contains(note) ||
            polishing != null || pet.Dragging)
        {
            message.Text = "记录或授权已变化，请返回重新核对。";
            return;
        }
        var config = settings;
        var source = polishing = new(TimeSpan.FromSeconds(20));
        var token = source.Token;
        message.Text = "正在选择措辞，返回或关闭即可取消。";
        _ = Task.Run(async () =>
        {
            string answer = "";
            try
            {
                token.ThrowIfCancellationRequested();
                answer = await client.Polish(config, note.Summary(), token).ConfigureAwait(false);
            }
            catch { /* Untrusted or missing results use the local draft. */ }
            pending.Enqueue(() =>
            {
                if (source != polishing) return;
                polishing = null;
                source.Dispose();
                if (pageId != revision || !journaling || Blocked || !Running || !journal.Enabled ||
                    target != Keepsake.Target(settings) || pet.Dragging) return;
                var result = note.Polish(token.IsCancellationRequested ? "" : answer);
                bool current = journal.Days.Contains(note);
                if (current) UpdateJournal(journal.Note(note.Date, _ => result));
                JournalPage();
                message.Text = !current ? "记录已更新，忽略旧回复。" :
                    result.Style == 0 ? "无法核对回复，保留本地文字。" : "已按核对过的措辞润色。";
            });
        });
    }
}
