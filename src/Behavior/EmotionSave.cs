using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace DesktopPet.Behavior;

public enum Reunion { Hello, Brief, Overnight, LongAway }
public sealed record EmotionSave(
    [property: JsonRequired] int Version, [property: JsonRequired] DateTimeOffset SavedAt,
    [property: JsonRequired] bool Exited, [property: JsonRequired] Feeling Feeling, [property: JsonRequired] float Energy)
{
    [JsonIgnore] public bool Valid => Version == 1 && SavedAt != default && Feeling.Valid && Energy is >= 0 and <= 1;

    public Reunion Resume(DateTimeOffset local, Emotion emotion, UtilityBrain brain)
    {
        double seconds = (local - SavedAt).TotalSeconds;
        if (!Valid || seconds < 0) return Reunion.Hello;
        emotion.Restore(Feeling.Recover(seconds, false));
        brain.RecoverEnergy(Energy, seconds);
        // A checkpoint can age out a mood but cannot prove when the user left.
        if (!Exited) return Reunion.Hello;
        if (seconds >= 48 * 3600) return Reunion.LongAway;
        if (seconds >= 4 * 3600 && local.TimeOfDay.TotalSeconds < seconds) return Reunion.Overnight;
        return seconds < 1800 ? Reunion.Brief : Reunion.Hello;
    }
}

// Bounded, independent of preferences and the old journal. A single writer owns the temp file.
public sealed class EmotionStore(string path)
{
    Task<bool>? pending;
    public bool Unavailable { get; private set; }

    public EmotionSave? Load()
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            if (file.Length > 2048) throw new JsonException();
            var save = JsonSerializer.Deserialize<EmotionSave>(file);
            return save is { Valid: true } ? save : throw new JsonException();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Unavailable = true;
            return null;
        }
    }

    public bool Save(EmotionSave save)
    {
        if (Unavailable || !save.Valid) return false;
        if (pending is { IsCompleted: true } && !pending.GetAwaiter().GetResult())
        {
            Unavailable = true;
            return false;
        }
        // A reset or switch change during a checkpoint must survive the earlier write.
        var previous = pending is { IsCompletedSuccessfully: true, Result: true } ? null : pending;
        pending = Task.Run(async () =>
        {
            if (previous != null && !await previous.ConfigureAwait(false)) return false;
            return Write(save);
        });
        return !save.Exited || pending.GetAwaiter().GetResult();
    }

    bool Write(EmotionSave save)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, save);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
