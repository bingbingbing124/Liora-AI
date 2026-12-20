using System;
using System.Numerics;

namespace DesktopPet.World;

// Desktop physics and the orthographic scene use logical pixels. Depth
// planes and grip targets are specified in metres, just like the rig.
public readonly record struct CoordinateMapper(int BaseSize, float Height, float ModelHeight, float Dpi, float UserScale)
{
    public int PhysicalSize => (int)MathF.Round(BaseSize * UserScale * Dpi);
    public float CameraSize => PhysicalSize / Dpi;
    public float PixelsPerMeter => Height * UserScale / ModelHeight;
    public static float Plane(int index) => -.8f * index;
    public float Depth(float meters) => meters * PixelsPerMeter;
    public Vector2 Origin(Vector2 center)
    {
        var p = center * Dpi - new Vector2(PhysicalSize * .5f);
        return new(MathF.Round(p.X), MathF.Round(p.Y));
    }
    public Vector2 ViewCenter(Vector2 origin) => (origin + new Vector2(PhysicalSize * .5f)) / Dpi;
    public Vector2 Residual(Vector2 exactCenter, Vector2 origin) => exactCenter - ViewCenter(origin);
    public DesktopRect Local(DesktopRect physical, Vector2 origin) =>
        new(physical.Left - origin.X, physical.Top - origin.Y, physical.Right - origin.X, physical.Bottom - origin.Y);
}
