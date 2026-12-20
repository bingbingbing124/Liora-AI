namespace DesktopPet.Behavior;

public enum PerformanceMode { Auto, Always60, Saver }

public sealed class DynamicFrameScheduler
{
    double activeUntil;
    public int Target { get; private set; } = 60;
    // 0 signals render-loop suspension, never Engine.MaxFps = 0 (unlimited).
    public int Evaluate(double now, bool hidden, bool active, bool sleeping, PerformanceMode mode)
    {
        if (hidden) { activeUntil = 0; return Target = 0; }
        if (active) activeUntil = now + (mode == PerformanceMode.Saver ? .08 : .45);
        return Target = mode == PerformanceMode.Always60 || active || now < activeUntil ? 60 :
            sleeping || mode == PerformanceMode.Saver ? 10 : 24;
    }
}
