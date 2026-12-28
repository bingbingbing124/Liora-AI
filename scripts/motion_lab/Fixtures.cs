using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DesktopPet.MotionLab;

namespace DesktopPet.MotionLab;

// A tiny independent six-node rig. Two equally named valid takes straddle a corrupt take.
internal static class Fixtures
{
    public static byte[] Multi()
    {
        var bin = new MemoryStream();
        using var floats = new BinaryWriter(bin);
        List<object> views = [], accessors = [];
        int Keys(string type, params float[] data)
        {
            views.Add(new { buffer = 0, byteOffset = bin.Position, byteLength = data.Length * 4 });
            foreach (float v in data) floats.Write(v);
            accessors.Add(new { bufferView = views.Count - 1, type, componentType = 5126, count = 3,
                min = type == "SCALAR" ? new[] { 0 } : null, max = type == "SCALAR" ? new[] { 1 } : null });
            return views.Count - 1;
        }
        int time = Keys("SCALAR", 0, .5f, 1);
        int tilt = Keys("VEC4", 0,0,0,1, 0,0,.258819f,.965926f, 0,0,0,1);
        int bad = Keys("VEC4", 0,0,0,1, 0,0,0,0, 0,0,0,1);
        int turn = Keys("VEC4", 0,0,0,1, 0,.173648f,0,.984808f, 0,.087156f,0,.996195f);
        int drift = Keys("VEC3", 0,0,0, .5f,0,0, 1,0,0);
        int scale = Keys("VEC3", 1,1,1, 2,2,2, 1,1,1);
        object Take(int output, int joint) => new
        {
            name = output == bad ? "Broken" : "Study",
            samplers = new[] { output, drift, scale, tilt }.Select(k => new { input = time, output = k }),
            channels = new[]
            {
                new { sampler = 0, target = new { node = joint, path = "rotation" } },
                new { sampler = 1, target = new { node = 0, path = "translation" } },
                new { sampler = 2, target = new { node = 2, path = "scale" } },
                new { sampler = 3, target = new { node = 5, path = "rotation" } }
            }
        };
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            asset = new { version = "2.0" }, scene = 0, scenes = new[] { new { nodes = new[] { 0, 5 } } },
            nodes = new object[]
            {
                new { name = "Pelvis", children = new[] { 1,3,4 } },
                new { name = "Neck01", translation = new[] { 0,2,0 }, children = new[] { 2 } },
                new { name = "Head01", translation = new[] { 0,1,0 } },
                new { name = "Arm_L", translation = new[] { 0,1,-1 } },
                new { name = "Arm_R", translation = new[] { 0,1,1 } },
                new { name = "Prop" }
            },
            skins = new[] { new { joints = new[] { 0,1,2,3,4 } } },
            buffers = new[] { new { byteLength = bin.Length } }, bufferViews = views, accessors,
            animations = new[] { Take(tilt, 1), Take(bad, 2), Take(turn, 2) }
        }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        int padded = (json.Length + 3) & ~3;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(0x46546c67); w.Write(2); w.Write(28 + padded + (int)bin.Length);
        w.Write(padded); w.Write(0x4e4f534a); w.Write(json);
        for (int i = json.Length; i < padded; i++) w.Write((byte)32);
        w.Write((int)bin.Length); w.Write(0x004e4942); w.Write(bin.ToArray());
        return stream.ToArray();
    }

    public static void Create(string root, Lab lab)
    {
        Directory.CreateDirectory(lab.Inbox);
        void Put(string name, byte[] data)
        {
            string path = Path.Combine(lab.Inbox, name);
            if (!File.Exists(path)) File.WriteAllBytes(path, data);
        }
        Put("Multi.glb", Multi());
        string courtesy = File.ReadAllText(Path.Combine(root, "tests/gesture_fixture/Courtesy.bvh"));
        Put("Courtesy.bvh", System.Text.Encoding.UTF8.GetBytes(courtesy));
        Put("Missing.bvh", System.Text.Encoding.UTF8.GetBytes(courtesy.Replace("Crown", "Unknown")));
        Put("FixtureJog.bvh", File.ReadAllBytes(Path.Combine(root, "tests/motion_fixture/FixtureJog.bvh")));
        string id = Lab.Digest(new { label = "FixtureJog.bvh", i = 0 })[..20];
        string options = Path.Combine(Path.GetDirectoryName(lab.Inbox)!, "options", id + ".json");
        if (!File.Exists(options)) Lab.Save(options, new Options("full", Loop: true, Amplitude: .32f));
    }
}
