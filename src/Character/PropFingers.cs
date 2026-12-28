using System;
using DesktopPet.Core;
using Godot;
using static DesktopPet.Core.DailyMotion;

namespace DesktopPet.Character;

// All points are relative to a moving part, in 270 px reference units. The
// middle knuckle sets the palm frame. Thumb targets are the end of the pad.
internal readonly record struct PropGrip(
    Vector3 Knuckle, Vector3 Axis, Vector3 Normal, Vector3 Thumb, Vector3 ThumbPole,
    Vector4 Flex, float Spread, GripVolume Body, float IndexLift, float Release, Vector2 FreeThumb, bool Cup, bool ReleaseSurface)
{
    public static PropGrip At(string id, bool left, Vector3 p, float t, float tap, float lift,
        float turn, float wipe, float pinch)
    {
        float s = left ? 1 : -1;
        float change = MathF.Sin(Mathf.Tau * (t * 2 + s * .12f));
        Vector3 side = new(-s, 0, 0);
        Vector3 back = new(0, .3f, -1);
        Vector3 axis = new(-s * .46f, .15f, 1);
        Vector3 normal = side;
        Vector3 thumb = p + new Vector3(-s * 3, 2, -7);
        Vector4 flex = new(.73f, .89f, .91f, .82f);
        float spread = .08f;
        float extend = 0, release = 0;
        Vector2 freeThumb = new(.53f, .29f);
        GripVolume volume = default;
        switch (id)
        {
            case "phone":
                volume = new(GripShape.Block, new(8, 14, 2.85f));
                axis = new(-s * .48f, .12f, 1);
                float typing = Pulse(t, .38f, .43f, .62f, .68f);
                float slide = left ? Pulse(t, .16f, .19f, .31f, .36f) : 0;
                thumb = new(s * (5.5f - .52f * tap), -2 + (left ? 7 : 3) * tap,
                    -4.7f + 1.53f * MathF.Max(slide, typing * tap * 2));
                flex = new(.62f + tap * .33f, .79f, .88f, .8f + change * .11f);
                extend = .19f * Pulse(t, .18f, .23f, .29f, .36f);
                break;
            case "console":
                volume = new(GripShape.Block, new(21.6f, 9.6f, 3.52f));
                thumb = new(s * (17.8f + tap), .45f + tap * 2, -5.55f + tap * 2.05f);
                flex = new(.64f + tap * .6f, .92f, 1, .87f);
                break;
            case "tea":
                volume = new(GripShape.Round, new(10.23f, 11, 0));
                axis = new(-s * .23f, .1f + .1f * change, 1);
                thumb = new(s * 5.6f, p.Y + 3.5f + change, -8.65f);
                back = new(0, .75f, -.85f);
                flex = new(.53f + .35f * lift, .73f + .25f * lift, .89f, .64f + .24f * lift);
                extend = .23f * Pulse(t, .64f, .71f, .76f, .84f);
                break;
            case "gpu":
                volume = new(GripShape.Block, new(21, 10, 5.4f));
                axis = new(-s * .39f, .1f, 1);
                thumb = new(s * 17, p.Y + 2 + change, -3.65f);
                flex = new(.66f, .84f, .96f, .8f);
                extend = .4f * Pulse(t, .15f, .22f, .27f, .39f);
                break;
            case "melon":
                volume = new(GripShape.Slice, default);
                axis = new(-s * .78f, .48f, 1);
                thumb = new(s * (left ? 17.5f : 19.5f), -6 + lift, -4.3f);
                back = new(s * .7f, .24f, -1.45f);
                flex = new(.58f + lift * .26f, .8f, .88f, .94f);
                if (!left) release = MotionDynamics.Smooth(wipe * 2);
                if (!left && wipe > 0)
                {
                    thumb = p + new Vector3(4.3f, 5 + lift, -10.3f);
                    axis = axis.Lerp(new(1, .15f, .25f), wipe);
                    normal = normal.Lerp(Vector3.Forward, wipe);
                    flex = flex.Lerp(new(.08f, .34f, .61f, .82f), wipe);
                    spread += .12f * wipe;
                }
                break;
            case "rice" when left:
                volume = new(GripShape.Rim, new(13.6f, 8.3f, .43f));
                axis = new(-.9f, -.36f, .76f);
                normal = new(-.5f, 1, -.25f);
                thumb = new(17, 7.6f + .35f * change, -2);
                flex = new(.76f, .92f, 1, .88f);
                break;
            case "rice":
                volume = new(GripShape.Sticks, new(.92f, 0, 2.1f));
                axis = new(.24f, .7f, .88f);
                normal = new(.1f, 1, -.84f);
                thumb = new(-1.6f - .32f * pinch, 3.55f + .43f * pinch, -2.7f);
                back = new(-.3f, .55f, -1);
                flex = new(.54f + .5f * pinch, .62f + .35f * pinch, 1.12f, 1.25f);
                extend = .34f * (1 - pinch);
                break;
            case "book":
                volume = new(GripShape.Block, new(11, 14, 2.77f));
                thumb = new(s * (8.3f + (left ? 1.1f * turn : 0)), p.Y + 3.35f + .6f * change, -4.9f - (left ? 1.8f * turn : 0));
                back = new(0, .85f, -1);
                axis = new(-s * .48f, .28f, 1);
                flex = new(.59f + turn * .31f, .83f, .76f, .67f);
                if (!left && turn > 0)
                {
                    // Keep the pad moving with the knuckle as it leaves the
                    // binding. Reaching back to the cover would snap the thumb.
                    thumb = p + new Vector3(4.7f, 3.1f + .7f * change, -7.65f);
                    axis = axis.Lerp(new(.63f, -.76f, .12f), turn);
                    normal = normal.Lerp(new(-.12f, -.35f, -1), turn);
                    release = MotionDynamics.Smooth(turn * 1.7f);
                    flex = flex.Lerp(new(.07f, .41f, .61f, .76f), turn);
                    spread += turn * .11f;
                }
                break;
            case "cone":
                volume = new(GripShape.Rim, new(6.3f, 12, .28f));
                thumb = new(-2, 3 + 1.3f * lift, -7.2f);
                extend = .46f * Pulse(t, .54f, .65f, .7f, .81f);
                flex = new(.82f, .92f, 1.13f, 1.15f);
                break;
            case "biscuit":
            case "donut":
                bool small = id == "biscuit";
                volume = new(GripShape.Disc, new(small ? 9.2f : 14.5f, 0, small ? 4 : 5.8f));
                thumb = new(s * (small ? 5 : 10), p.Y + 2, -(small ? 5.2f : 6.8f));
                axis = new(-s * .6f, .5f, 1);
                flex = new(.56f, .69f, .88f, 1.1f);
                spread = .14f + .1f * Pulse(t, .18f, .36f, .41f, .5f);
                extend = .38f * Pulse(t, .56f, .66f, .72f, .8f);
                break;
            case "mirror" when !left:
                volume = new(GripShape.Block, new(2, 6, 1.6f));
                thumb = new(1, 2, -3);
                flex = new(.78f, 1.04f, 1.19f, 1.24f);
                extend = .43f * Pulse(t, .32f, .44f, .53f, .67f);
                break;
            case "mirror":
                axis = new(-.4f, 1, -.12f);
                normal = new(-1, 0, 0);
                thumb = p + new Vector3(-4, -1, -4);
                flex = new(.14f, .23f, .3f, .39f);
                spread = .21f + .08f * change;
                break;
            default:
                // Open palm for coins, toss and spell.
                release = 1;
                if (id == "coins") volume = new(GripShape.Round, new(6.6f, 2.4f, 0));
                if (id == "gem") volume = new(GripShape.Ball, new(9.25f, 0, 0));
                axis = new(-s * .68f, .02f, .8f);
                normal = Vector3.Up;
                back = side;
                freeThumb = new(.48f + .17f * change, .27f + .1f * change);
                float gather = id switch
                {
                    "gem" => 1 - Pulse(t, .24f, .32f, .57f, .65f),
                    "spell" => 1 - Pulse(t, .18f, .43f, .62f, .83f),
                    _ => .5f + .35f * change
                };
                flex = new Vector4(.13f, .08f, .17f, .22f) + Vector4.One * (gather * .38f);
                spread = .29f - .17f * gather;
                if (id == "coins")
                {
                    float flick = left ? pinch : tap;
                    freeThumb = new(1.19f - .19f * flick, .13f + .29f * flick);
                    spread += .14f * flick;
                    extend = .4f * flick;
                }
                break;
        }
        // Redistribute load instead of freezing all four pads after pickup.
        // Lift the index first, then let the little finger settle around the edge.
        float shift = Pulse(t, .22f, .29f, .32f, .43f);
        float adjust = Pulse(t, .56f, .66f, .7f, .79f);
        float open = left ? adjust : shift;
        float tuck = left ? shift : adjust;
        if (id is "tea" or "melon" or "gpu" or "phone" or "book" or "console")
        {
            spread += .09f * (open - .5f * tuck);
            extend += .47f * open * (1 - turn);
            flex.W *= 1 - .83f * tuck;
            flex.Z *= 1 - .35f * tuck;
            if (id != "phone" && id != "console") thumb.Y += 1.1f * tuck;
        }
        return new(p, axis, normal, thumb, back, flex, spread, volume, extend, release, freeThumb, id == "tea", id is "book" or "melon");
    }
}
