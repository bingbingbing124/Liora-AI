using System;
using System.IO;
using System.Text.Json;
using DesktopPet.Character;

namespace DesktopPet.Behavior;

// The UI and real interaction events run on the main thread. Probes use no user directory.
public sealed class CompanionProfile
{
    readonly string? recipePath, memoryPath;
    public BehaviorRecipe Recipe { get; private set; }
    public PetMemory Memory { get; private set; }
    public event Action? HistoryReset;
    public bool ResetHistory(DateTimeOffset now)
    {
        if (!Update(Memory.Reset(now), now)) return false;
        HistoryReset?.Invoke();
        return true;
    }
    public string Warning { get; private set; } = "";

    public CompanionProfile(string? directory, DateTimeOffset now, string prompt = "")
    {
        Recipe = new() { UpdatedAt = now, PersonaHash = BehaviorRecipe.Hash(prompt) };
        Memory = new(now, now);
        if (directory == null) return;
        recipePath = Path.Combine(directory, "behavior_weights.json");
        memoryPath = Path.Combine(directory, "pet_memory.json");
        try
        {
            if (File.Exists(recipePath))
            {
                var data = Read<BehaviorRecipe>(recipePath);
                if (data.Version != 1) throw new JsonException();
                Recipe = data.Normalize();
            }
            else Write(recipePath, Recipe);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            recipePath = null;
            Warning = "人设配方文件不可用，保留原文件。";
        }
        try
        {
            if (File.Exists(memoryPath))
            {
                var data = Read<PetMemory>(memoryPath);
                if (data.Version != 1 || data.FirstMetAt == default || data.LastInteractionAt == default ||
                    data.TotalChats < 0 || data.TotalPats < 0 || data.TotalGrabs < 0 || data.TotalShakes < 0 || data.LateNightCount < 0)
                    throw new JsonException();
                Memory = data.Normalize(now);
                if (data.RecentGrabShakeEvents?.Length != Memory.RecentGrabShakeEvents.Length)
                    Save(memoryPath, Memory);
            }
            else Write(memoryPath, Memory);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            memoryPath = null;
            Warning += "相处账本不可用，保留原文件。";
        }
    }

    static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), RigInspector.Json) ?? throw new JsonException();

    static void Write<T>(string path, T data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(data, RigInspector.Json));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    bool Save<T>(string? path, T data)
    {
        if (path == null) return Warning.Length == 0;
        try { Write(path, data); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warning = "保存失败，请检查用户目录权限和磁盘空间。";
            return false;
        }
    }
    public bool Update(BehaviorRecipe recipe, DateTimeOffset now)
    {
        var next = recipe.Normalize() with { UpdatedAt = now };
        if (!Save(recipePath, next)) return false;
        Recipe = next;
        return true;
    }
    public bool Update(PetMemory memory, DateTimeOffset now)
    {
        var next = memory.Normalize(now);
        if (!Save(memoryPath, next)) return false;
        Memory = next;
        return true;
    }
    public void Record(Interaction kind, DateTimeOffset now) =>
        Update(Memory.Record(kind, now) with { RecentGrabShakeEvents = [] }, now);
    public void ExpireEvents(DateTimeOffset now)
    {
        if (Memory.RecentGrabShakeEvents.Length == 0) return;
        var next = Memory.Normalize(now);
        if (next.RecentGrabShakeEvents.Length != Memory.RecentGrabShakeEvents.Length && Save(memoryPath, next))
            Memory = next;
    }
}
