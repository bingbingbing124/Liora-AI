using System;
using DesktopPet.Behavior;
using DesktopPet.Core;
using Godot;
using Point = System.Numerics.Vector2;

namespace DesktopPet;

// Pose gallery: walks the pet through every locomotion and rest mode on the
// synthetic M3 desktop and tags frames for tests/pose_gallery.gd to capture.
// Synthetic input only. Never touches user saves or the OS cursor.
public partial class Main
{
    bool galleryProbe;
    // Locomotion runs on the taskbar; rest poses sit on window 8's top edge.
    internal static readonly (string Name, int[] Frames)[] GalleryShots =
    [
        ("stand", [60]),
        ("walk", [200, 236, 272, 308]),
        ("jog", [400, 412, 424, 436]),
        ("sprint", [540, 548, 556, 564]),
        ("sit", [780, 840]),
        ("nod", [940, 999]),
        ("sleep", [1350, 1420]),
        ("dragleg", [Drag(0) + 70, Drag(0) + 95, Drag(0) + 105]),
        ("dragbody", [Drag(1) + 70, Drag(1) + 95, Drag(1) + 105]),
        ("draghead", [Drag(2) + 70, Drag(2) + 95, Drag(2) + 105]),
        ("dragtail", [Drag(3) + 70, Drag(3) + 95, Drag(3) + 105]),
        ("draghand", [Drag(4) + 70, Drag(4) + 95, Drag(4) + 105]),
        // Shaken hard while held, released: reels dizzily, then a duck sit.
        ("dizzy", [Drag(5) + 175, Drag(5) + 215]),
        ("ducksit", [Drag(5) + 340, Drag(5) + 430]),
    ];
    // Grab scenarios: press a body part, lift 220 px, hang still, sway, release.
    static int Drag(int i) => 1440 + 160 * i;
    static readonly string[] DragParts = ["leg", "body", "head", "tail", "hand", "shake"];
    const int GalleryEnd = 1440 + 160 * 5 + 460;
    Point dragFrom;
    void DriveDrag()
    {
        int i = Math.Min((frame - 1440) / 160, DragParts.Length - 1), t = frame - Drag(i);
        if (i >= DragParts.Length) return;
        double now = frame / 60.0;
        if (t == 0) body.Recall();
        if (t == 5)
        {
            var c = desktopCenter;
            dragFrom = DragParts[i] switch
            {
                "leg" => c + new Point(23, 110),
                "body" => body.Center - new Point(0, 60),
                "head" => c + new Point(0, -105),
                "tail" => animation.TailPoint,
                "hand" => c + new Point(animation.Palms.Left.X, -animation.Palms.Left.Y),
                _ => body.Center - new Point(0, 60),
            };
            var hit = animation.Pick(dragFrom);
            GD.Print($"Gallery grab {DragParts[i]}: part={hit.Part} link={hit.Link}");
            body.Grab(dragFrom, now, hit);
        }
        if (t > 5 && t <= 120)
        {
            float lift = MathF.Min(1, (t - 5) / 40f) * 220;
            float sway = DragParts[i] == "shake"
                ? t is > 50 and <= 110 ? 160 * MathF.Sin((t - 50) / 20f * MathF.Tau) : 0
                : t is > 80 and <= 110 ? 60 * MathF.Sin((t - 80) / 30f * MathF.Tau) : 0;
            var p = dragFrom + new Point(sway, -lift);
            if (t == 120) body.Release(p, now);
            else body.Drag(p, now);
        }
    }
    void DriveGallery()
    {
        switch (frame)
        {
            case 1: body.Recall(); break;
            case 90: body.Choose(Travel.Walk); break;
            case 330: body.Choose(Travel.LightJog); break;
            case 480: body.Choose(Travel.FastRun); break;
            case 600:
                body.Recall();
                body.Grab(body.Center, 0);
                body.Drag(new(865, 162), .5);
                body.Release(new(865, 162), .75);
                break;
            case 700:
                if (body.AnchorHandle != 8 || !body.Grounded) throw new InvalidOperationException("Gallery missed the seat ledge");
                body.Choose(Travel.Sit);
                break;
            case 880: body.Choose(Travel.Stand); break;
            case 900:
                if (!body.StartHabit(Intent.Nap)) throw new InvalidOperationException("Gallery cannot nap: " + body.ResizeBlocker);
                break;
        }
        if (frame >= 1440) DriveDrag();
        string shot = "";
        foreach (var (name, frames) in GalleryShots)
            if (Array.IndexOf(frames, frame) >= 0) shot = name;
        SetMeta("gallery_shot", shot);
    }
    void CheckGallery()
    {
        // tests/pose_gallery.gd saves the strips, then quits.
        if (++frame >= GalleryEnd) SetMeta("gallery_done", true);
    }
}
