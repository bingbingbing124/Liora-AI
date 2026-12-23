using System;
using System.Numerics;
using DesktopPet.World;
using DesktopPet.Core;

namespace DesktopPet.Platform;

public readonly record struct PointerEdge(bool Down, Vector2 Position, double Time, bool Cancel = false, float Zoom = 0);

public interface IDesktopPlatformBridge : IDisposable
{
    float DpiScale { get; }
    DesktopSnapshot PollDesktop(double now);
    bool Locked { get; }
    bool IsExternal(nint handle);
    (Core.Ai.Perception Desktop, byte[]? Jpeg) Observe(string pose, nint previous, bool vision, System.Threading.CancellationToken ct);
    SafetySample SampleInput(double now, out Vector2 position);
    bool TryPush(PushPlan plan, int dx);
    void BeginTug(float duration, Vector2 start, Vector2 chest, TugStrength strength, bool manual);
    bool HoldReleased { get; }
    bool DraggingCursor { get; }
    int ConfirmedWrites { get; }
    string TugReport { get; }
    string SafetyReport { get; }
    Vector2 HoldVelocity { get; }
    DesktopWindow? ReadPushTarget(nint handle);
    void StopTug();
    void PassThrough(bool enabled);
    bool TryRead(out PointerEdge edge);
    string[]? TakeDrop() => null;
    void Move(Vector2 physicalOrigin);
    void Clip(VisibleRegion region);
    void Show(bool visible);
    bool StartWithWindows { get; set; }
}
