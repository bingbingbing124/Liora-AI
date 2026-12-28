using System;
using Godot;
using DesktopPet.Core;
using static DesktopPet.Core.DeskSession;

namespace DesktopPet.Character;

public sealed partial class CharacterAnimator
{
    DeskSession? desk;
    internal DeskFurniture? Furniture { get; private set; }
    internal bool CanUseDesk => ik.HandsMapped && joints.ContainsKey("hips") && headId >= 0 &&
        joints.ContainsKey("footL2") && joints.ContainsKey("footR2");
    internal float DeskHandError { get; private set; }
    internal float DeskFootError { get; private set; }

    internal void SetDesk(DeskSession? session)
    {
        if (desk == session) return;
        desk = session;
        if (session != null)
        {
            if (Furniture == null)
            {
                Furniture = new(model.GetParent().GetParent());
                dailyProps.AddDeskBounds(Furniture.Bounds);
            }
        }
        else
        {
            if (Furniture != null) Furniture.Root.Visible = false;
            dailyProps.ClearDesk();
            DeskHandError = DeskFootError = 0;
        }
    }

    void DeskTorso(DeskSession d)
    {
        float rest = d.Rest;
        float think = d.Beat == DeskBeat.Think ? d.Accent : 0;
        float chin = d.Beat == DeskBeat.Chin ? d.Accent : 0;
        float paper = d.Beat is DeskBeat.Write or DeskBeat.Draw ? d.Accent : 0;
        pose.Add("spine", .31f * rest + .13f * paper - .12f * think);
        pose.Add("chest", .29f * rest + .08f * paper, 0, .10f * chin);
        pose.Add("neck", .14f * rest, -.18f * rest);
        pose.Add("head", -.16f * think + .07f * rest, -.39f * rest, -.12f * d.Work + .18f * chin);
        if (d.Caught) pose.Add("head", -.24f * MathF.Sin(MathF.PI * d.PhoneHide));
    }

    void DeskHands(DeskSession d, Transform3D frame)
    {
        var props = Furniture!;
        props.Update(d, frame);
        var face = frame.AffineInverse() * skeleton.ToGlobal(skeleton.GetBoneGlobalPose(headId).Origin);
        float t = d.Time;
        float typing = d.Beat == DeskBeat.Type ? d.Accent : d.Beat == DeskBeat.Nap ? 1 - MotionDynamics.Smooth(d.Phase * 6) : 0;
        float beat = t * (d.Beat == DeskBeat.Nap ? 19 - 5 * t : 20);
        float Place(bool left)
        {
            float s = left ? 1 : -1;
            float press = .5f + .5f * MathF.Sin(beat) * s;
            var p = new Vector3(s * (14 + typing * 3 * MathF.Sin(5 * t + s)),
                Top + 12 + typing * (2 - 3 * press), 69 + typing * 3 * MathF.Cos(6 * t + s));
            var axis = new Vector3(-s * .25f, -.15f, 1);
            var normal = Vector3.Down;
            float flex = .19f + .12f * typing * press;
            float mix = d.Accent;
            // All four pads use the same contact limiter as handheld objects.
            float surface = d.Theme == DeskTheme.Office ? Top + 5 : Top + 4.5f;
            switch (d.Beat)
            {
                case DeskBeat.Mouse when !left:
                    p = p.Lerp(props.Mouse + new Vector3(0, 13, -5), mix) + Vector3.Up * (25 * mix * (1 - mix));
                    surface += 3 * mix;
                    flex += .2f * mix;
                    break;
                case DeskBeat.Think:
                    p += new Vector3(7 * s, 1, -6) * mix;
                    break;
                case DeskBeat.Chin when left:
                    p = p.Lerp(face + new Vector3(14, -7, 15), mix);
                    axis = axis.Lerp(new(-.5f, 1, .1f), mix);
                    normal = normal.Lerp(Vector3.Left, mix);
                    flex += .52f * mix;
                    break;
                case DeskBeat.Nap:
                    p = p.Lerp(new(-s * 6, Top + (left ? 12 : 19), left ? 66 : 83), d.Rest);
                    axis = axis.Lerp(new(-s, 0, .35f), d.Rest);
                    break;
                case DeskBeat.Write or DeskBeat.Draw:
                    float draw = DailyMotion.Pulse(d.Phase, .01f, .07f, .59f, .66f);
                    if (!left)
                    {
                        p = p.Lerp(props.Nib + new Vector3(-6, 11, -4), draw);
                        flex += .58f * draw;
                        normal = normal.Lerp(Vector3.Right, draw);
                    }
                    else p.X += 8;
                    p = p.Lerp(props.PageEdge(s), props.Display);
                    normal = normal.Lerp(Vector3.Left * s, props.Display);
                    break;
            }
            var grip = PropGrip.At("desk", left, p, .5f, 0, 0, 0, 0, 0) with
            {
                Axis = axis, Normal = normal, Release = 1,
                Body = new(GripShape.Block, new(65, surface, 110)),
                Flex = new(flex, flex * .9f, .2f, .26f), Spread = .11f,
                IndexLift = typing * .19f * (1 - press)
            };
            return ik.Hold(left, frame, grip, .5f, d.Work, 0, out _);
        }
        DeskHandError = Math.Max(Place(true), Place(false));
    }
}

internal sealed partial class LimbIkController
{
    public float DeskFeet(Transform3D frame, float weight)
    {
        float worst = 0;
        foreach (var leg in limbs)
        {
            if (!leg.Leg) continue;
            float sole = (rig.GetBoneGlobalRest(leg.End).Origin.Y - meshFloor) * pixels;
            var goal = frame * new Vector3(leg.Sign * 16, 0, 89) + Vector3.Up * sole;
            Plant(leg, goal, weight);
            worst = Math.Max(worst, World(leg.End).DistanceTo(goal) / frame.Basis.Scale.Y);
        }
        return worst;
    }
}
