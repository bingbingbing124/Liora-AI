using System;
using System.Linq;
using System.Threading.Tasks;
using DesktopPet.Core.Ai;
using Godot;

namespace DesktopPet.Companion;

internal sealed partial class CompanionSession
{
    KeepsakeStore store = null!;
    Keepsakes book = Keepsakes.Empty;
    bool bookBusy, bookError, managing;
    Task storage = Task.CompletedTask;
    Keepsake? asking;
    double nextQuestion, questionDeadline;
    long generation;
    internal Func<DateTimeOffset> Clock = () => DateTimeOffset.Now;
#if DEBUG
    internal int ProbeVisits => bookBusy ? -1 : book.Items.Count(x => x.Asked != null);
    internal bool ProbeDeleted => !bookBusy && !bookError && book.Items.Length == 0;
    internal void ProbeSelection() => FileChosen(revision, true, [ProjectSettings.GlobalizePath("res://.godot/drop.txt")]);
    internal void ProbeEnable() => Save(new AiSettings { Enabled = true, Key = "dummy",
        Model = "local-demo", BaseUrl = "https://local.invalid", Vision = true, Titles = true }, false);
#endif

    void SetupSharing(Node parent, Theme theme, bool fixture)
    {
        owner = parent;
        style = theme;
        tray.ShareRequested += OpenOffering;
        tray.KeepsakesRequested += OpenBook;
        owner.GetWindow().FilesDropped += Dropped;
        string dir = ProjectSettings.GlobalizePath(fixture ? "res://.godot/memory-" + Guid.NewGuid() : "user://");
        store = new(dir);
        SetupJournal(dir);
        AccessBook(null);
    }

    void CloseSharing()
    {
        tray.ShareRequested -= OpenOffering;
        tray.KeepsakesRequested -= OpenBook;
        owner.GetWindow().FilesDropped -= Dropped;
        desk?.Hide();
        CloseJournal();
        // Only on shutdown. Finish a committed deletion before releasing the exclusive profile.
        storage.GetAwaiter().GetResult();
        store.Dispose();
    }

    // Single writer. Commit before announcing success or displaying a reserved question.
    void AccessBook(Keepsakes? change, Action? done = null)
    {
        if (bookBusy || bookError && change != null) return;
        bookBusy = true;
        if (managing) BookPage();
        storage = Task.Run(() =>
        {
            try
            {
                var result = change ?? store.Load();
                if (change != null) store.Save(result);
                pending.Enqueue(() =>
                {
                    book = result;
                    bookBusy = bookError = false;
                    PruneJournal();
                    done?.Invoke();
                    if (managing) BookPage();
                });
            }
            catch
            {
                pending.Enqueue(() =>
                {
                    bookBusy = false;
                    bookError = true;
                    book = Keepsakes.Empty;
                    if (journaling) JournalPage();
                    ForgetContext();
                    Status("情景记忆读写或清理未完成。已停用，请检查文件和版本后重试。");
                    if (managing) BookPage();
                });
            }
        });
    }

    void ForgetContext()
    {
        Revoke();
        memory.Clear();
        chat.Clear();
    }
    void EditBook(Keepsakes change)
    {
        if (!managing || bookBusy || bookError) return;
        if (book.Items.Any(old => !change.Items.Contains(old)) || book.Enabled && !change.Enabled)
            ForgetContext();
        AccessBook(change);
    }

    void RecordRecall(Keepsake[] facts)
    {
        var updated = book;
        var time = Clock();
        foreach (var fact in book.Items.Where(x => facts.Any(hit => hit.Fact == x.Fact && hit.Audience == x.Audience)))
            updated = updated.Change(fact.Id, x => x with { Recalled = time });
        AccessBook(updated);
    }

    void CancelQuestion()
    {
        generation++;
        if (asking == null) return;
        asking = null;
        chat.SilenceAutomatic();
    }

    bool CanAsk => book.Enabled && !Paused && !input.Button && !input.Typing && !input.JustPressed &&
        request == null && !Actions.Locked(now) && director.Current == null && !pet.Busy && !pet.DeepSleep &&
        pet.CanResize && !pet.Moving;

    void TickQuestion()
    {
        if (asking is { } active)
        {
            var time = Clock();
            if (!CanAsk || now > questionDeadline || time < active.LastAttempt ||
                time - active.Due >= TimeSpan.FromDays(1)) { CancelQuestion(); return; }
            // Placement and the typewriter both have to succeed on a previous frame.
            if (!chat.FullyShown(active.Question)) return;
            asking = null;
            outreach.Delivered(now);
            AccessBook(book.MarkShown(active.Id, active.Attempts, time));
            if (Trace) GD.Print("KEEPSAKE shown");
            return;
        }
        if (now < nextQuestion || bookBusy || !book.Enabled) return;
        nextQuestion = now + 2;
        if (!CanAsk || chat.Visible) return;
        var at = Clock();
        if (book.Next(at) is not { } item || !outreach.TryBegin(now, true, profile.Recipe.Weights.Chattiness)) return;
        var reserved = book.Reserve(item.Id, at);
        long expected = generation;
        AccessBook(reserved, () =>
        {
            var current = Clock();
            if (expected != generation || !CanAsk || chat.Visible || current < at ||
                current - item.Due >= TimeSpan.FromDays(1)) return;
            asking = book.Items.Single(x => x.Id == item.Id);
            questionDeadline = now + 20;
            chat.Receive(asking.Question, true, true);
            chat.EndStream();
            if (Trace) GD.Print($"KEEPSAKE attempt={asking.Attempts}");
        });
    }
}
