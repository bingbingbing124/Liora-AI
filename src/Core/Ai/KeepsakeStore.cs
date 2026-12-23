using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace DesktopPet.Core.Ai;

// The commit marker contains only the digest of the allowed generation. Never import
// unmarked data, even if both the primary and mirror were replaced by older copies.
public sealed class KeepsakeStore(string directory) :
    SnapshotStore<Keepsakes>(directory, "keepsakes", Keepsakes.Empty, x => x.Valid) { }

public class SnapshotStore<T>(string directory, string namePrefix, T empty, Func<T, bool> valid) : IDisposable where T : class
{
    const int MaxBytes = 1024 * 1024;
    FileStream? lease;
    bool loaded;
    string PathOf(string suffix) => Path.Combine(directory, namePrefix + "." + suffix);
    static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    T Validate(byte[] data)
    {
        if (data.Length > MaxBytes || JsonSerializer.Deserialize<T>(data) is not { } value || !valid(value))
            throw new InvalidDataException();
        return value;
    }
    static void Write(string path, byte[] data)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(data);
        stream.Flush(true);
    }
    static byte[] Read(string path, int limit)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > limit) throw new InvalidDataException();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    public T Load()
    {
        loaded = false;
        Directory.CreateDirectory(directory);
        lease ??= File.Open(PathOf("lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string[] copies = ["json", "bak", "next"];
        if (!File.Exists(PathOf("current")))
        {
            if (File.Exists(PathOf("json")) || File.Exists(PathOf("bak"))) throw new InvalidDataException();
            File.Delete(PathOf("next"));
            File.Delete(PathOf("marker"));
            loaded = true;
            return empty;
        }
        string marker = System.Text.Encoding.ASCII.GetString(Read(PathOf("current"), 64));
        byte[]? committed = null;
        bool repair = false;
        foreach (string name in copies)
        {
            string path = PathOf(name);
            bool matches = false;
            if (File.Exists(path) && new FileInfo(path).Length <= MaxBytes)
            {
                var bytes = Read(path, MaxBytes);
                if (Digest(bytes) == marker) { committed = bytes; matches = true; }
            }
            repair |= name != "next" && !matches;
        }
        if (committed == null) throw new InvalidDataException();
        var result = Validate(committed);
        if (repair) Publish(committed);
        File.Delete(PathOf("next"));
        File.Delete(PathOf("marker"));
        File.Delete(PathOf("mirror"));
        loaded = true;
        return result;
    }

    public void Save(T value)
    {
        if (!loaded || lease == null || !valid(value)) throw new InvalidOperationException();
        loaded = false;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        Validate(bytes);
        Write(PathOf("next"), bytes);
        Write(PathOf("marker"), System.Text.Encoding.ASCII.GetBytes(Digest(bytes)));
        File.Move(PathOf("marker"), PathOf("current"), true);
        Publish(bytes);
        loaded = true;
    }
    void Publish(byte[] bytes)
    {
        // Keep at least one committed copy throughout recovery, including a second interruption.
        Write(PathOf("mirror"), bytes);
        File.Move(PathOf("mirror"), PathOf("json"), true);
        Write(PathOf("mirror"), bytes);
        File.Move(PathOf("mirror"), PathOf("bak"), true);
        File.Delete(PathOf("next"));
    }
    public void Dispose() { loaded = false; lease?.Dispose(); }
}
