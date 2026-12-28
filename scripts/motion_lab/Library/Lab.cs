using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopPet.Character;

namespace DesktopPet.MotionLab;

internal record Entry(string File, string SourceHash, int Index, string Name)
{
    public string? Id { get; set; }
    public string? Rig { get; set; }
    public Options? Parameters { get; set; }
    public float Seconds { get; set; }
    public float Fps { get; set; }
    public float[]? RootDelta { get; set; }
    public float RootTravel { get; set; }
    public string? RootJoint { get; set; }
    public string[]? Joints { get; set; }
    public int DroppedChannels { get; set; }
    public string[]? Roles { get; set; }
    public string? Error { get; set; }
    public string? CandidateHash { get; set; }
    public string? Revision { get; set; }
    public string Status { get; set; } = "pending";
}
internal record Report(int Version, string Target, List<Entry> Clips);
internal record Decision(string Revision, string Status);

internal sealed class Lab(string folder, TargetRig target)
{
    static readonly JsonSerializerOptions Json = new(RigInspector.Json)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Digest<T>(T value) => Hash(JsonSerializer.SerializeToUtf8Bytes(value, Json));
    static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException("Empty JSON");
    public static void Save<T>(string path, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(data, Json));
        File.Move(temp, path, true);
    }
    public string Inbox => Path.Combine(folder, "inbox");
    string PathFor(string dir, string id)
    {
        if (id.Length is not (20 or 64) || !id.All(char.IsAsciiHexDigit)) throw new InvalidDataException("Invalid ID");
        return Path.Combine(folder, dir, id + ".json");
    }
    string Manifest => Path.Combine(folder, "approved.json");
    string Index => Path.Combine(folder, "report.json");
    public Report Open()
    {
        var report = Load<Report>(Index);
        if (report.Version != 1 || report.Target != target.Version) throw new InvalidDataException("Target changed, rescan required");
        return report;
    }
    public Report Approved() => Load<Report>(Manifest);
    public Candidate Read(Entry entry)
    {
        var bytes = File.ReadAllBytes(PathFor("candidates", entry.CandidateHash!));
        if (Hash(bytes) != entry.CandidateHash) throw new InvalidDataException("Candidate changed, rescan required");
        var data = JsonSerializer.Deserialize<Candidate>(bytes, Json)!;
        if (data.Version != 1 || data.Target != target.Version || data.Tracks.Keys.Any(k => !target.Joints.ContainsKey(k)))
            throw new InvalidDataException("Wrong target or track");
        return data;
    }

    public Report Scan()
    {
        Directory.CreateDirectory(Inbox);
        var report = new Report(1, target.Version, []);
        Save(Manifest, report);
        foreach (var file in Directory.EnumerateFiles(Inbox).Order(StringComparer.Ordinal))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is not (".bvh" or ".glb" or ".fbx" or ".gltf")) continue;
            string label = Path.GetFileName(file), hash = "";
            try
            {
                if (new FileInfo(file).Length > (ext == ".bvh" ? 16 : 80) * 1024 * 1024)
                    throw new InvalidDataException("Input size limit");
                var bytes = File.ReadAllBytes(file);
                hash = Hash(bytes);
                var source = ext switch
                {
                    ".bvh" => Source.Bvh(bytes, Path.GetFileNameWithoutExtension(file)),
                    ".glb" => new Glb(bytes).Source,
                    _ => throw new InvalidDataException("Convert to self-contained GLB first")
                };
                string rig = Digest(source.Bones.Select(b => new { b.Name, b.Parent }))[..20];
                string profile = PathFor("maps", rig);
                if (!File.Exists(profile)) Save(profile, Retarget.Suggest(source.Bones));
                for (int i = 0; i < source.Count; i++)
                {
                    var row = new Entry(label, hash, i, $"#{i}") { Rig = rig };
                    try
                    {
                        row = row with { Name = source.Name(i), Id = Digest(new { label, i })[..20] };
                        ConvertOne(source, row, profile);
                    }
                    catch (Exception e) { Fail(row, e); }
                    report.Clips.Add(row);
                }
            }
            catch (Exception e)
            {
                var row = new Entry(label, hash, -1, label);
                Fail(row, e);
                report.Clips.Add(row);
            }
        }
        Publish(report);
        return report;
    }

    static void Fail(Entry row, Exception e)
    {
        row.Error = e is InvalidDataException or JsonException or FormatException ? e.Message :
            "Invalid input or inaccessible file (" + e.GetType().Name + ")";
        row.Status = "failed";
    }

    void ConvertOne(Source source, Entry row, string profile)
    {
        var take = source.Read(row.Index);
        if (!float.IsFinite(take.Duration) || !float.IsFinite(take.Fps)) throw new InvalidDataException("Invalid timing");
        row.Seconds = take.Duration;
        row.Fps = take.Fps;
        row.Joints = take.Rotations.Keys.Select(i => source.Bones[i].Name).ToArray();
        row.DroppedChannels = take.Ignored + take.Translations.Count;
        string options = PathFor("options", row.Id!);
        if (!File.Exists(options)) Save(options, new Options());
        row.Parameters = Load<Options>(options);
        var map = Load<Mapping>(profile);
        int root = Array.FindIndex(source.Bones, b => b.Name == map.Roles.GetValueOrDefault("hips"));
        if (root < 0) root = Array.FindIndex(source.Bones, b => b.Parent < 0);
        Vector3 delta = default;
        float travel = 0;
        // Prefer a moving armature root over a stationary pelvis channel.
        for (int i = root, depth = 0; i >= 0; i = source.Bones[i].Parent)
        {
            if (++depth > 128) throw new InvalidDataException("Cyclic or deep hierarchy");
            if (!take.Translations.TryGetValue(i, out var points)) continue;
            var distance = points.Skip(1).Select((v, j) => Vector3.Distance(points[j], v)).Sum();
            if (!float.IsFinite(distance)) throw new InvalidDataException("Invalid root motion");
            if (row.RootJoint != null && distance <= travel) continue;
            row.RootJoint = source.Bones[i].Name;
            delta = points[^1] - points[0];
            travel = distance;
        }
        row.RootDelta = [delta.X, delta.Y, delta.Z];
        row.RootTravel = travel;
        var clip = Retarget.Convert(source.Bones, take, map, row.Parameters, target);
        row.Roles = clip.Tracks.Keys.ToArray();
        row.CandidateHash = Digest(clip);
        Save(PathFor("candidates", row.CandidateHash), clip);
        row.Revision = Digest(new { row.SourceHash, row.Index, row.Parameters, map, row.CandidateHash });
        row.Status = Status(row);
    }

    string Status(Entry row)
    {
        string path = PathFor("reviews", row.Id!);
        if (!File.Exists(path)) return "pending";
        var decision = Load<Decision>(path);
        return decision.Revision == row.Revision ? decision.Status : "pending";
    }

    public void Mark(Report report, string id, string status)
    {
        if (status is not ("pending" or "repair" or "reject" or "approved")) throw new InvalidDataException("Unknown decision");
        var entry = report.Clips.Single(c => c.Id == id && c.Error == null);
        if (Open().Clips.SingleOrDefault(c => c.Id == id)?.Revision != entry.Revision)
            throw new InvalidDataException("Scan changed, reopen preview");
        Read(entry);
        Save(Manifest, new Report(1, target.Version, []));
        Save(PathFor("reviews", id), new Decision(entry.Revision!, status));
        foreach (var item in report.Clips.Where(c => c.Error == null))
        {
            try { Read(item); item.Status = Status(item); }
            catch (Exception e) { Fail(item, e); }
        }
        Publish(report);
    }

    void Publish(Report report)
    {
        Save(Index, report);
        Save(Manifest, report with { Clips = report.Clips.Where(c => c.Error == null && c.Status == "approved").ToList() });
    }
}
