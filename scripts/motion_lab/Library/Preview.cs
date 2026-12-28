using System;
using System.Collections.Generic;
using System.Numerics;

namespace DesktopPet.MotionLab;

internal sealed class PreviewTimeline
{
    readonly Candidate candidate;
    public PreviewTimeline(Candidate candidate) => this.candidate = candidate;
    public float Duration => candidate.Duration;
    public bool Loop => candidate.Loop;
    public IEnumerable<string> Roles => candidate.Tracks.Keys;
    public Quaternion Sample(string role, float seconds)
    {
        if (!candidate.Tracks.TryGetValue(role, out var values) || values.Length == 0)
            return Quaternion.Identity;
        float t = candidate.Duration <= 0 ? 0 : seconds;
        if (candidate.Loop) t = MathF.Abs(t % candidate.Duration);
        else t = Math.Clamp(t, 0, candidate.Duration);
        float f = candidate.Duration <= 0 || values.Length == 1 ? 0 :
            t / candidate.Duration * (values.Length - 1);
        int i = Math.Clamp((int)MathF.Floor(f), 0, values.Length - 1);
        int j = Math.Min(values.Length - 1, i + 1);
        float weight = i == j ? 0 : f - i;
        var a = new Quaternion(values[i][0], values[i][1], values[i][2], values[i][3]);
        var b = new Quaternion(values[j][0], values[j][1], values[j][2], values[j][3]);
        return Quaternion.Normalize(Quaternion.Slerp(a, b, weight));
    }
}
