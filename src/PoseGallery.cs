using System;
using System.Linq;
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
    bool galleryProbe, dailyGallery, baselineGallery;
    int dailyView;
    Core.Performance[] DailyClips = [];
    int Slot = 360;
    const int Lead = 66;
    void DriveDaily()
    {
        if (frame == 0)
        {
            body.RestorePosition(new("", dpi, 865f / 1920, 340f / 1040));
            bool props = OS.GetCmdlineUserArgs().Contains("--daily-start-4a");
            Slot = props ? 480 : 360;
            DailyClips = ActionCatalog.Clips.Where(c => c.Daily != null && (c.Prop != null) == props).ToArray();
        }
        int index = frame / Slot, tick = frame % Slot;
        var item = DailyClips[index];
        if (!body.Grounded || body.AnchorHandle != 8) throw new InvalidOperationException("Lost preview ledge");
        if (tick == 0) body.Choose(item.Pose is StartPose.Seated or StartPose.StandOrSit ? Travel.Sit : Travel.Stand);
        if (tick == Lead)
        {
            GD.Print($"DAILY {frame} {item.Id} {item.Parts} {item.Daily!.Seconds:F2}s baseline={baselineGallery}");
            bool ready = animation.ReadyFor(item), fits = item.Fits(body), available = director.Available(item);
            bool started = ready && fits && available && (baselineGallery || director.Start(item.Id, ActionSource.Gallery, frame / 60d, body));
            if (!started)
                throw new InvalidOperationException($"Daily preview unavailable: {item.Id}, ready={ready}, fits={fits}, available={available}, mode={body.Mode}, habit={body.Habit}, grounded={body.Grounded}, busy={body.Busy}, draggable={body.Dragging}");
        }
        // A fixed cadence for comparison only. No selection or requests in live idle.
        dailyView = baselineGallery ? 0 : (tick % 12) switch { 3 => 1, 9 => 2, _ => 0 };
        float angle = dailyView * Mathf.Pi / 2;
        camera.Position = new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle)) * 800;
        camera.Rotation = new Vector3(0, angle, 0);
        SetMeta("daily_frame", frame);
        SetMeta("daily_view", dailyView);
        SetMeta("daily_name", item.Id);
        animation.Expression = new Behavior.Expression(default);
    }

    void CheckDaily()
    {
        if (director.Sample is { Clip.Prop: not null } held && animation.Props.Visible)
        {
            var e = animation.Props.Errors;
            float t = held.Position / held.Clip.Daily!.Seconds;
            if (t is > .15f and < .85f)
            {
                if (!e.IsFinite() || !animation.Props.ThumbErrors.IsFinite() ||
                    Math.Max(e.X, Math.Max(e.Y, e.Z)) > 3 || animation.Props.ThumbErrors.Length() > 3)
                    throw new InvalidOperationException($"Prop contact failed {held.Clip.Id} at {frame}");
                if (t > .8f && animation.Props.Mask != (1 << held.Clip.Prop!.Portions) - 1)
                    throw new InvalidOperationException($"Portion count failed {held.Clip.Id}");
                GD.Print($"GRIP {held.Clip.Id} {frame} {e.X:F3} {e.Y:F3} {e.Z:F3} {animation.Props.Mask} {animation.Props.ThumbErrors.X:F3} {animation.Props.ThumbErrors.Y:F3}");
            }
        }
        if (frame % Slot == Slot - 1 && animation.Props.Visible)
            throw new InvalidOperationException("Prop still on stage");
        if (!baselineGallery && frame % Slot == Slot - 1 &&
            (director.Last is not { Result: ActionResult.Completed } last || last.Id != DailyClips[frame / Slot].Id))
            throw new InvalidOperationException("Daily preview did not complete");
        if (++frame == DailyClips.Length * Slot)
        {
            GD.Print($"DAILY passed {DailyClips.Length} clips, {frame / 60}s");
            ready = false;
            SetMeta("gallery_done", true);
            if (headless) GetTree().Quit();
        }
    }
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
