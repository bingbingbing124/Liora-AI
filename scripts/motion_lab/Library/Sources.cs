using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using DesktopPet.Character;

namespace DesktopPet.MotionLab;

internal sealed record Bone(string Name, int Parent, Vector3 Offset, Quaternion Rest);
internal sealed record Take(string Name, float Duration, float Fps, Dictionary<int, Curve> Rotations,
    Dictionary<int, Vector3[]> Translations, int Ignored, bool Periodic = false);
internal sealed record Source(Bone[] Bones, int Count, Func<int, string> Name, Func<int, Take> Read)
{
    public static Source Bvh(byte[] bytes, string name)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
        var data = BvhMotion.Parse(reader.ReadToEnd());
        var bones = data.Names.Select((n, i) => new Bone(n, data.Parents[i], data.Offsets[i], Quaternion.Identity)).ToArray();
        int count = data.Frames.Length;
        var times = Enumerable.Range(0, count).Select(i => i * data.FrameTime).ToArray();
        return new(bones, 1, _ => name, _ => new(name, times[^1], 1 / data.FrameTime,
            data.RotationJoints.ToDictionary(i => i, i => new Curve(times, data.Frames.Select(f => f[i]).ToArray(), false)),
            new() { [0] = data.RootPositions }, 0, true));
    }
}

internal sealed record Curve(float[] Times, Quaternion[] Values, bool Step)
{
    public Quaternion Sample(float time, float period = 0)
    {
        int i = Array.BinarySearch(Times, time);
        if (i >= 0) return Values[i];
        i = ~i;
        if (i == 0) return Values[0];
        if (Step) return Values[i - 1];
        if (i == Times.Length)
            return period > Times[^1] ? Quaternion.Slerp(Values[^1], Values[0], (time - Times[^1]) / (period - Times[^1])) : Values[^1];
        return Quaternion.Slerp(Values[i - 1], Values[i], (time - Times[i - 1]) / (Times[i] - Times[i - 1]));
    }
}
