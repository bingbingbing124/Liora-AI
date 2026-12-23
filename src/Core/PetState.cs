using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using DesktopPet.Behavior;
using DesktopPet.Character;
using DesktopPet.World;

namespace DesktopPet.Core;

public sealed record SavedPosition(string Monitor, float Dpi, float X, float FootY);

public sealed record PetState
{
    public float UserScale { get; init; } = 1;
    public int PersonalitySeed { get; init; } = Random.Shared.Next(1, int.MaxValue);
    public PersonalityMode Personality { get; init; }
    public PerformanceMode Performance { get; init; }
    public int TugVersion { get; init; } = 1;
    public TugStrength Tug { get; init; } = TugStrength.Strong;
    public bool MischiefEnabled { get; init; } = true;
    public bool WindowsEnabled { get; init; } = true;
    public bool InteractionEnabled { get; init; } = true;
    public bool Autonomous { get; init; } = true;
    public bool Quiet { get; init; }
    public bool StartWithWindows { get; init; }
    public SavedPosition? Position { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Other { get; init; }

    public static PetState Load(string path)
    {
        if (!File.Exists(path)) return new();
        PetState state;
        try
        {
            var data = JsonNode.Parse(File.ReadAllBytes(path), nodeOptions: new JsonNodeOptions { PropertyNameCaseInsensitive = true })
                as JsonObject ?? throw new JsonException();
            // Pre-versioned builds stored VisualOnly as 2 or "Simulated".
            // Never reset a deliberate choice made after this migration.
            bool legacy = !int.TryParse(data["tugVersion"]?.ToString(), out int version) || version < 1;
            var value = data["tug"] ?? data["tugMode"];
            if (value is JsonValue field)
            {
                var text = field.ToString();
                if (text.Equals("Simulated", StringComparison.OrdinalIgnoreCase) || text is "动作模拟" or "仅动作")
                    text = nameof(TugStrength.VisualOnly);
                if (Enum.TryParse<TugStrength>(text, true, out var mode) && Enum.IsDefined(mode))
                    data["tug"] = (int)(legacy && mode == TugStrength.VisualOnly ? TugStrength.Strong : mode);
                else data["tug"] = (int)TugStrength.Strong;
            }
            data.Remove("tugMode");
            data["tugVersion"] = legacy ? 1 : version;
            state = data.Deserialize<PetState>(RigInspector.Json) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            File.Copy(path, path + "." + Guid.NewGuid().ToString("N") + ".invalid");
            return new() { MischiefEnabled = false };
        }
        return state with
        {
            Tug = Enum.IsDefined(state.Tug) ? state.Tug : TugStrength.VisualOnly,
            UserScale = DisplayScale.Limit(state.UserScale),
            Personality = Enum.IsDefined(state.Personality) ? state.Personality : default,
            Performance = Enum.IsDefined(state.Performance) ? state.Performance : default
        };
    }

    public void Save(string path)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, this, RigInspector.Json);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public sealed partial class PetMotion
{
    public SavedPosition? SavePosition()
    {
        if (desktop == null || !Grounded || Dragging || Busy || Navigating || !DesktopRecovery.Writable(Center)) return null;
        var m = desktop.Nearest(Center);
        var work = m.Work;
        if (work.X.Length <= 0 || work.Y.Length <= 0) return null;
        return new(m.Device, m.DpiScale, (Center.X - work.Left) / work.X.Length, (Lip - work.Top) / work.Y.Length);
    }
    public void RestorePosition(SavedPosition? saved)
    {
        Recall();
        if (desktop == null || saved == null || !float.IsFinite(saved.X) || !float.IsFinite(saved.FootY)) return;
        int index = Array.FindIndex(desktop.Monitors, m => m.Device == saved.Monitor);
        var area = index >= 0 ? desktop.Monitors[index].Work : desktop.Primary.Work;
        float x = area.Left + Math.Clamp(saved.X, 0, 1) * area.X.Length;
        float y = area.Top + Math.Clamp(saved.FootY, 0, 1) * area.Y.Length;
        x = Math.Clamp(x, area.Left + half.X, MathF.Max(area.Left + half.X, area.Right - half.X));
        Center = new(x, area.Bottom - half.Y);
        path = area.X;
        // HWNDs do not survive reboot. Only reattach to a matching exposed edge.
        if (index >= 0 && y < area.Bottom - .5f)
        foreach (var ledge in desktop.Ledges)
        {
            if (MathF.Abs(ledge.Y - y) > 2 || !ledge.Span.Contains(x) ||
                ledge.Y < area.Top + StandHeight || ledge.Y > area.Bottom) continue;
            var w = Array.Find(desktop.Windows, a => a.Handle == ledge.Handle);
            if (w.Handle == 0 || w.Bar != BarEdge.None) continue;
            path = ledge.Span;
            Center = new(x, ledge.Y - half.Y);
            anchor.Attach(w, new(x, ledge.Y));
            break;
        }
        SetLimits(Center);
    }
}
