using System.IO;
using System.Text.Json;
using Godot;
using FileAccess = Godot.FileAccess;

namespace DesktopPet.Character;

// Raw CPU geometry is distinct from Godot's imported PackedScene. Use the
// embedded PCK in releases, including when launched from a read-only folder.
internal static class PackedRig
{
    const string Data = "res://release_data/";
    static T Load<T>(string path) => JsonSerializer.Deserialize<T>(FileAccess.GetFileAsString(path).TrimStart('\ufeff'),
        RigInspector.Json) ?? throw new InvalidDataException(path);
    public static MemoryStream Model() => new(FileAccess.GetFileAsBytes(Data + "model.bin"), false);
    public static string[] References() => Load<string[]>(Data + "motions.json");
    public static byte[] Reference(string file) => FileAccess.GetFileAsBytes(Data + file + ".bin");
    public static (RigProfile, AppSettings, RigDump) Scan(bool inspect)
    {
        var profile = Load<RigProfile>("res://config/rig_profile.json");
        var options = Load<AppSettings>("res://config/app_settings.json");
        using var stream = Model();
        var rig = RigInspector.Read(stream, profile.Asset);
        if (inspect) GD.Print(JsonSerializer.Serialize(new[] { rig }, RigInspector.Json));
        return (profile, options, rig);
    }
}
