using System;
using DesktopPet.Character;

namespace DesktopPet.Core;

public enum DeskTheme { Office, Diary, Paint }
public enum DeskBeat { Unpack, Type, Mouse, Think, Chin, Tea, Loosen, Phone, Nap, Write, Draw, Pack }

public sealed partial class PetMotion
{
    // Physical ledges have already been clipped by higher windows and converted to logical units.
    public string? DeskSpace()
    {
        if (!Grounded || Dragging || Busy || Peeking || Navigating || Climbing || Habit != Habit.None)
            return "请先在平整的地方停稳";
        float unit = HalfHeight / 135;
        if (settings.ViewportSize * UserScale < 388 * unit)
            return "视口余量不足，可以先玩手持道具";
        float left = Center.X - 177 * unit, right = Center.X + 85 * unit;
        if (desktop != null)
        {
            var area = desktop.Nearest(Center).Work;
            if (left < area.Left || right > area.Right || Lip - StandHeight < area.Top - .5f)
                return "离屏幕边缘太近，请往中间挪一点";
            if (!path.Contains(left) || !path.Contains(right))
                return "平台放不下桌椅，请换到宽一点的地方";
        }
        return null;
    }
}

// One bounded beat at a time. Only the director owns the run and its deadline.
public sealed class DeskSession
{
    public const int OfficeSeconds = 300;
    internal double Expires { get; }
    public const float Seat = 82, Top = 121;
    public static string Id(DeskTheme theme) => theme switch
    {
        DeskTheme.Diary => "desk_diary", DeskTheme.Paint => "desk_paint", _ => "desk_office"
    };

    readonly Random random;
    readonly bool showcase, brief;
    double last, phoneAfter;
    bool nearby, ending;
    float hideFrom, hideTime = -1;
    int sequence;
    DeskBeat previous = DeskBeat.Unpack;
    public DeskTheme Theme { get; }
    public DeskBeat Beat { get; private set; }
    public float Time { get; private set; }
    public float Duration { get; private set; }
    public float Phase => Math.Clamp(Time / Duration, 0, 1);
    public bool Caught => hideTime >= 0;
    public int Serial { get; private set; }
    public float Blend => Beat switch
    {
        DeskBeat.Unpack => MotionDynamics.Smooth(Time / 1.35f),
        DeskBeat.Pack => 1 - MotionDynamics.Smooth((Time - .55f) / 1.6f),
        _ => 1
    };
    public float Work => Beat switch
    {
        DeskBeat.Unpack => MotionDynamics.Smooth((Time - 2.1f) / .85f),
        DeskBeat.Pack => 1 - MotionDynamics.Smooth(Time / .5f),
        _ => 1
    };
    public float Accent => DailyMotion.Pulse(Phase, 0, .24f, .74f, 1);
    public float Rest => Beat == DeskBeat.Nap ? DailyMotion.Pulse(Phase, .12f, .34f, .76f, .99f) : 0;
    public float PhoneHide => Caught ? MotionDynamics.Smooth((Time - hideTime) / .45f) : 0;
    internal DeskSession(DeskTheme theme, double now, Random random, bool showcase, bool brief = false, bool limited = false)
    {
        Theme = theme;
        this.random = random;
        this.showcase = showcase;
        this.brief = brief;
        Expires = limited ? now + OfficeSeconds : double.PositiveInfinity;
        last = now;
        Enter(DeskBeat.Unpack);
    }

    void Enter(DeskBeat beat)
    {
        Time = 0;
        hideTime = -1;
        Serial++;
        Beat = beat;
        Duration = beat switch
        {
            DeskBeat.Unpack => 3.2f, DeskBeat.Pack => 2.3f,
            DeskBeat.Type when brief => 9,
            DeskBeat.Type => showcase ? 3 : random.Next(7, 16),
            DeskBeat.Mouse => showcase ? 3 : random.Next(3, 7),
            DeskBeat.Think or DeskBeat.Chin => showcase ? 2.6f : random.Next(3, 6),
            DeskBeat.Nap => showcase ? 6 : random.Next(8, 15),
            DeskBeat.Write or DeskBeat.Draw => 9,
            _ => Clip!.Daily!.Seconds
        };
    }

    Performance? Clip => Beat switch
    {
        DeskBeat.Tea => ActionCatalog.Find("drink_milk_tea"),
        DeskBeat.Phone => ActionCatalog.Find("play_phone"),
        DeskBeat.Loosen => ActionCatalog.Find("loosen"),
        _ => null
    };

    public PoseSample? Pose(long owner)
    {
        if (Clip is not { } clip) return null;
        float t = Caught ? hideFrom : Time;
        float weight = MotionDynamics.Smooth(Math.Min(t, Duration - t) / .19f);
        return new(clip, owner, t, weight * (1 - PhoneHide));
    }

    public bool InRange(bool enabled, float headDistance, float halfHeight) =>
        Theme == DeskTheme.Office && enabled && headDistance < halfHeight * .92f;

    public void Close() => ending = true;

    DeskBeat Next(double now)
    {
        if (ending || Beat is DeskBeat.Write or DeskBeat.Draw) return DeskBeat.Pack;
        if (Theme != DeskTheme.Office) return Theme == DeskTheme.Diary ? DeskBeat.Write : DeskBeat.Draw;
        if (brief) return Beat == DeskBeat.Unpack ? DeskBeat.Type : DeskBeat.Pack;
        if (Beat == DeskBeat.Tea) return DeskBeat.Loosen;
        if (Beat != DeskBeat.Type) return DeskBeat.Type;
        if (showcase)
            return sequence++ switch
            {
                0 => DeskBeat.Mouse, 1 => DeskBeat.Think, 2 => DeskBeat.Chin,
                3 => DeskBeat.Phone, 4 => DeskBeat.Tea, 5 => DeskBeat.Nap, _ => DeskBeat.Pack
            };
        Span<DeskBeat> choices = stackalloc DeskBeat[6];
        int count = 0;
        foreach (var beat in Variations)
        {
            if (beat == previous || beat == DeskBeat.Phone && (nearby || now < phoneAfter)) continue;
            choices[count++] = beat;
        }
        return previous = choices[random.Next(count)];
    }

    static readonly DeskBeat[] Variations = [DeskBeat.Mouse, DeskBeat.Think, DeskBeat.Chin, DeskBeat.Phone, DeskBeat.Tea, DeskBeat.Nap];

    internal ActionResult? Advance(double now, PetMotion pet, bool near, bool speaking)
    {
        if (now < last) return ActionResult.Failed;
        // Leave time for the current gesture to finish and the furniture to fold.
        if (now >= Expires - 12) Close();
        float elapsed = (float)(now - last);
        last = now;
        if (pet.DeskSpace() != null) return ActionResult.TargetLost;
        bool standing = Beat == DeskBeat.Unpack && Time < 1.35f || Beat == DeskBeat.Pack && Time >= .55f;
        if (pet.Mode != (standing ? Travel.Stand : Travel.Sit))
            return ActionResult.Interrupted;
        if (Beat != DeskBeat.Tea || !speaking) Time += elapsed;
        if (near && !nearby && Beat == DeskBeat.Phone && !Caught && Phase < .92f)
        {
            hideFrom = hideTime = Time;
            phoneAfter = now + 35;
        }
        nearby = near;
        if (Beat == DeskBeat.Unpack && Time >= 1.35f && pet.Mode == Travel.Stand) pet.Choose(Travel.Sit);
        if (Beat == DeskBeat.Pack && Time >= .55f && pet.Mode == Travel.Sit) pet.Choose(Travel.Stand);
        if (Beat == DeskBeat.Pack) return Time >= Duration ? ActionResult.Completed : null;

        // Let the cup land and the resting torso unfold before packing up.
        if (ending && Beat == DeskBeat.Phone && !Caught) hideFrom = hideTime = Time;
        if (ending && Beat is DeskBeat.Mouse or DeskBeat.Think or DeskBeat.Chin && Accent > 0)
            Time = Math.Max(Time, Duration - Math.Min(Time, Duration * .26f));
        if (ending && Beat == DeskBeat.Nap)
            Time = Math.Max(Time, Duration - Math.Min(Time, Duration * .24f));
        if (Caught ? PhoneHide >= 1 : Time >= Duration || ending && Beat == DeskBeat.Type)
            Enter(Next(now));
        return null;
    }
}
