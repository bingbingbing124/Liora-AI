using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace DesktopPet.Core;

// Reviewed role-local deltas relative to the first sample. Only the catalog
// chooses the mask, timing and posture. No animation events or translations.
public sealed record DailyMotion(float Seconds, StartPose Pose, bool FreeLook, IReadOnlyList<string>? Tracks)
{
    public void Validate(Dictionary<string, float[][]>? data)
    {
        if (data == null || Tracks == null || data.Count != Tracks.Count) throw new InvalidDataException();
        int count = 0;
        foreach (string role in Tracks)
        {
            if (!data.TryGetValue(role, out var keys) || keys is not { Length: >= 2 and <= 128 } ||
                count != 0 && keys.Length != count) throw new InvalidDataException();
            count = keys.Length;
            var previous = Quaternion.Identity;
            foreach (var key in keys)
            {
                if (key is not [var x, var y, var z, var w]) throw new InvalidDataException();
                var q = new Quaternion(x, y, z, w);
                if (!(MathF.Abs(q.LengthSquared() - 1) < .001f && w > .84f && Quaternion.Dot(q, previous) > .96f))
                    throw new InvalidDataException();
                previous = q;
            }
        }
    }

    public static float Pulse(float phase, float start, float peak, float release, float end)
    {
        float t = Math.Clamp(MathF.Min((phase - start) / (peak - start), (end - phase) / (end - release)), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
