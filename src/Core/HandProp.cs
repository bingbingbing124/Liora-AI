using System.Numerics;

namespace DesktopPet.Core;

// Offsets are in the object's frame at 270 logical pixels. +Z faces the viewer.
// Books and coins use one frame per side. The meal right hand follows the chopstick hinge.
public sealed record HandProp(string Id, Vector3? Left, Vector3? Right, Vector3? Lip = null,
    Vector3? SecondLip = null, string[]? Models = null, string Group = "")
{
    public int Portions => SecondLip != null ? 2 : Lip != null ? 1 : 0;
    public float Lift(float t, int bite) => (Id, bite) switch
    {
        ("melon", 1) => DailyMotion.Pulse(t, .17f, .29f, .34f, .44f),
        ("melon", 2) => DailyMotion.Pulse(t, .48f, .59f, .64f, .74f),
        ("tea", 1) => DailyMotion.Pulse(t, .18f, .34f, .55f, .68f),
        ("rice", 1) => DailyMotion.Pulse(t, .35f, .49f, .54f, .68f),
        ("cone", 1) => DailyMotion.Pulse(t, .24f, .39f, .48f, .66f),
        ("biscuit", 1) => DailyMotion.Pulse(t, .38f, .48f, .54f, .63f),
        ("gpu", 1) => DailyMotion.Pulse(t, .36f, .51f, .56f, .68f),
        _ => 0
    };
}

// Only the current playback can consume a portion. A missed contact stays missed.
public sealed class PropContact
{
    public long Owner { get; private set; }
    public int Mask { get; private set; }
    public void Reset(long run) { Owner = run; Mask = 0; }
    public bool Touch(long run, int bite, float error, bool speaking)
    {
        if (Owner == 0 || run != Owner || speaking || bite is not (1 or 2) || !(error >= 0 && error <= 3)) return false;
        int bit = 1 << (bite - 1);
        if ((Mask & bit) != 0) return false;
        Mask |= bit;
        return true;
    }
}
