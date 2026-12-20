using System;
using System.Numerics;
using DesktopPet.World;

namespace DesktopPet.Core;

public sealed partial class PetMotion
{
    float pauseForScale;
    public bool SettleForScale()
    {
        if (!CanResize) return false;
        if (TravelSpeed > 0) pauseForScale = .25f;
        return pauseForScale <= 0;
    }
    public float Lip => Center.Y + half.Y;
    float ClimbLip => desktop == null ? Lip : Array.Find(desktop.Windows, w => w.Handle == anchor.Handle).Bounds.Top;
    public void Resize(float scale)
    {
        if (!CanResize) throw new InvalidOperationException("Cannot resize during motion");
        float before = Lip;
        var work = Upper + half;
        scale = DisplayScale.Limit(scale);
        half *= scale / UserScale;
        UserScale = scale;
        Lower = half;
        ResizeWorkArea(work);
        Center = new(Center.X, before - half.Y);
        SetLimits(Center);
        Center = Vector2.Clamp(Center, Lower, Upper);
        if (anchor.Handle != 0)
        {
            if (!path.Contains(Center.X) || MathF.Abs(before - Lip) > .1f) Drop();
            else anchor.SetContact(new(Center.X, Lip));
        }
    }

    // Short analytic rays against layer 2. Query the actual exposed span
    // at this boot's X, including neighbouring ledges and the local floor.
    public float? FootPlane(Vector2 sole, float tolerance)
    {
        float y = desktop?.Nearest(sole).Work.Bottom ?? Upper.Y + half.Y;
        float best = MathF.Abs(y - sole.Y);
        if (desktop != null)
            foreach (var edge in desktop.Ledges)
            {
                float gap = MathF.Abs(sole.Y - edge.Y);
                if (gap < best && edge.Span.Contains(sole.X)) { y = edge.Y; best = gap; }
            }
        return best <= tolerance ? y : null;
    }
    public Vector2? FootContact(Vector2 sole, float tolerance)
    {
        if (FootPlane(sole, tolerance) is float y) return new(sole.X, y);
        // A heel beyond the end of an exposed interval has no vertical
        // contact. Bring it just inside the lip instead of stretching down
        // toward an unrelated window far below.
        if (anchor.Handle == 0 || path.Length <= 0 || MathF.Abs(sole.Y - Lip) > tolerance) return null;
        float inset = MathF.Min(path.Length * .25f, StandHeight * .014f);
        float x = Math.Clamp(sole.X, path.Start + inset, path.End - inset);
        return MathF.Abs(x - sole.X) <= StandHeight * .11f ? new(x, Lip) : null;
    }
}
