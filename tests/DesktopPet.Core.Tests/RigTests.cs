using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using DesktopPet.Character;
using DesktopPet.Core;
using Xunit;

namespace DesktopPet.Tests;

public class RigTests
{
    static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    static string Asset => Path.Combine(Root, "assets/character/Liora_R12_Pet.glb");

    [Fact]
    public void SuppliedAssetKeepsPathsChannelsAndDurations()
    {
        using var source = File.OpenRead(Asset);
        var rig = RigInspector.Read(source, "Liora_R12_Pet.glb");
        Assert.True(source.Position < source.Length / 2);
        Assert.Equal(89, rig.Bones.Length);
        var head = Assert.Single(rig.Bones, b => b.Name == "Head");
        Assert.Equal("Root/Hips/Spine/Chest/Neck/Head", head.Path);
        Assert.Equal(new float[] { 0, 0, 1 }, head.Forward);
        Assert.Equal(4, rig.Meshes.Length);
        Assert.Equal(58, rig.Meshes.Sum(m => m.Morphs.Length));
        Assert.Equal(1.8568783f, Bounds.Union(rig.Meshes.Select(m => m.LocalBounds)).Max[1], 5);
        Assert.Equal(12, rig.Animations.Length);
        var idle = Assert.Single(rig.Animations, a => a.Name == "Idle");
        Assert.Equal(5f, idle.DurationSeconds);
        Assert.Contains("Visage:Blink_L", idle.WeightTracks);
        var profile = RigInspector.Suggest(rig);
        Assert.Equal("Visage", profile.FaceMesh);
        Assert.Null(profile.Bones["EyeR"]);
        Assert.Equal("GazeY_R", profile.Morphs["GazeYR"]);
        Assert.Equal("Tail01", profile.Bones["tail"]);
        Assert.Equal(Enumerable.Range(1, 11).Select(i => $"Tail{i:00}"), profile.Chains["tail"]);
        Assert.Equal(new[] { "SkirtTrain", "SkirtHem" }, profile.Chains["skirtBack"]);
        Assert.Equal("SkirtFront_L", Assert.Single(profile.Chains["skirtFrontL"]));
        Assert.Equal(new[] { "UpperArm_L", "Forearm_L", "Hand_L" }, profile.Chains["handL"]);
    }
    static MemoryStream Glb(string json)
    {
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        var bytes = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) / 4 * 4));
        writer.Write(0x46546c67); writer.Write(2); writer.Write(bytes.Length + 20);
        writer.Write(bytes.Length); writer.Write(0x4e4f534a); writer.Write(bytes);
        stream.Position = 0;
        return stream;
    }
    [Fact]
    public void ParentRotationAndMatrixTransformAreIncludedForArbitraryNames()
    {
        using var file = Glb("""
        {"nodes":[{"name":"base","rotation":[0,0.70710678,0,0.70710678],"children":[1]},
        {"name":"leaf","matrix":[1,0,0,0,0,1,0,0,0,0,1,0,0,0,2,1]}],"skins":[{"joints":[1]}]}
        """);
        var rig = RigInspector.Read(file, "plant.glb");
        var leaf = Assert.Single(rig.Bones);
        Assert.Equal("base/leaf", leaf.Path);
        Assert.Equal(2, leaf.Origin[0], 5);
        Assert.Equal(1, leaf.Forward[0], 5);
        Assert.Null(RigInspector.Suggest(rig).Bones["head"]);
    }
    [Fact]
    public void CyclesAndCorruptHeadersAreRejected()
    {
        using var cycle = Glb("""{"nodes":[{"children":[0]}],"skins":[{"joints":[0]}]}""");
        Assert.Throws<InvalidDataException>(() => RigInspector.Read(cycle, "cycle"));
        using var bad = new MemoryStream(new byte[24]);
        Assert.Throws<InvalidDataException>(() => RigInspector.Read(bad, "corrupt"));
    }
    [Fact]
    public void RescanPreservesUserConfigAndFindsNestedAssets()
    {
        var temp = Directory.CreateTempSubdirectory("pet-test-");
        try
        {
            var path = temp.CreateSubdirectory("assets/character/extra");
            using var stream = Glb("""{"nodes":[{"name":"test"}],"skins":[{"joints":[0]}]}""");
            File.WriteAllBytes(Path.Combine(path.FullName, "sample.glb"), stream.ToArray());
            RigInspector.Scan(temp.FullName);
            var profile = Path.Combine(temp.FullName, "config/rig_profile.json");
            File.WriteAllText(profile, File.ReadAllText(profile).Replace("\"yawDegrees\": 0", "\"yawDegrees\": 180"));
            Assert.Equal(180, RigInspector.Scan(temp.FullName).Profile.YawDegrees);
        }
        finally { temp.Delete(true); }
    }
    [Fact]
    public void CpuHullIncludesActualSkinnedExtremes()
    {
        var samples = SkinHull.Read(Asset);
        Assert.Contains("Head", samples.Keys);
        var all = samples.Values.SelectMany(points => points).ToArray();
        Assert.Equal(1.8568783f, all.Max(p => p.Y), 5);
        Assert.InRange(all.Length, 50, 89 * 26);
        var outline = SkinHull.Outline([new(0, 0), new(0, 10), new(10, 0), new(10, 10), new(5, 5)], 6);
        Assert.Equal(-6, outline.Min(p => p.X), 4);
        Assert.Equal(16, outline.Max(p => p.Y), 4);
        Assert.DoesNotContain(new Vector2(5, 5), outline);
    }
}
