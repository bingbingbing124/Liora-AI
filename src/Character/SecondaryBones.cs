using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DesktopPet.Core;
using Godot;
using V = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace DesktopPet.Character;

internal sealed partial class SecondaryBones
{
    sealed record Chain(string Role, int[] Bones, V[] Axes, V[] Rest, V[] Guide, float[] Lengths,
        float[] Radii, Capsule[] Contacts, SpringChain Solver)
    {
        public readonly Q[] Rotations = new Q[Bones.Length];
        public float Flare;
    }
    readonly Skeleton3D rig;
    readonly List<Chain> chains = [];
    readonly TailBrain brain;
    internal void StopHappyTail() => brain.StopHappy();
    internal void HappyTail() => brain.Happy();
    readonly SkirtDynamics skirt = new();
    readonly Basis character;
    readonly int hips;
    readonly int[] upperBody;
    readonly int handL, handR;
    readonly Capsule[] shields;
    readonly (int A, int B, float Radius)[] limbs;
    readonly Func<float, float> tailFloor, clothFloor;
    PetMotion body = null!;
    V center, lastCenter, velocity;
    float size, hang, cloth, sit, relaxed, seatDrop, rollMargin;
    bool started;
    static V Num(Vector3 v) => new(v.X, v.Y, v.Z);
    static Q Num(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    static Vector3 God(V v) => new(v.X, v.Y, v.Z);

    public SecondaryBones(Skeleton3D rig, RigProfile profile, Dictionary<string, int> ids, float height, int? seed)
    {
        brain = new(seed);
        this.rig = rig;
        character = new Basis(Vector3.Up, -Mathf.DegToRad(profile.YawDegrees));
        hips = ids.GetValueOrDefault("hips", -1);
        upperBody = new[] { "chest", "handL0", "handR0", "head" }.Select(k => ids.GetValueOrDefault(k, -1)).ToArray();
        handL = ids.GetValueOrDefault("handL2", -1);
        handR = ids.GetValueOrDefault("handR2", -1);
        shields = new Capsule[upperBody.Length];
        float pixels = rig.GlobalBasis.Scale.Y;
        tailFloor = x => -float.Lerp(body.SurfaceBelow(x), body.Lip, body.Curl) + size * float.Lerp(.052f, .054f, body.Curl);
        // Seated cloth drapes down the edge alongside the legs; the contact
        // plane at the pelvis is not a floor underneath the long train.
        clothFloor = x => MathF.Max(-body.SurfaceBelow(x) - seatDrop * (1 - body.Curl) + size * .025f, center.Y - body.ViewportHalf + size * .055f);
        var radiiConfig = profile.Cloth ?? new ClothSettings();
        float thighRadius = radiiConfig.ThighRadius * height, pelvisRadius = radiiConfig.PelvisRadius * height;
        if (thighRadius < 0 || pelvisRadius < 0) throw new InvalidOperationException("Invalid cloth collision radii");
        limbs = ids.TryGetValue("footL0", out int l) && ids.TryGetValue("footL1", out int lk) &&
            ids.TryGetValue("footR0", out int r) && ids.TryGetValue("footR1", out int rk)
            ? [(l, lk, thighRadius), (r, rk, thighRadius), (l, r, pelvisRadius)] : [];
        // Leaf joints have no child offset. Liora's measured local length axis
        // is stored explicitly; the actual rest basis supplies its world tilt.
        var leaf = profile.TipAxis is [var x, var y, var z] ? new Vector3(x,y,z).Normalized() : Vector3.Up;
        foreach (string role in new[] { "tail", "skirtFrontL", "skirtFrontR", "skirtSideL", "skirtSideR", "skirtBack" })
        {
            if (!profile.Chains.TryGetValue(role, out var links) || links.Length == 0) continue;
            var bones = links.Select(rig.FindBone).ToArray();
            if (bones.Any(i => i < 0) || bones.Skip(1).Where((id, i) => rig.GetBoneParent(id) != bones[i]).Any())
                throw new InvalidOperationException($"Invalid parent chain in rig_profile.json: {role}");
            int n = bones.Length;
            var axes = new V[n];
            var rest = new V[n];
            var lengths = new float[n];
            var radii = new float[role == "tail" ? 0 : n * limbs.Length];
            float tip = profile.TipLengths?.GetValueOrDefault(role) ?? 0;
            if (tip <= 0) tip = n > 1 ? rig.GetBoneRest(bones[^1]).Origin.Length() : height * .24f;
            for (int i = 0; i < n; i++)
            {
                var delta = i + 1 < n ? rig.GetBoneRest(bones[i + 1]).Origin : leaf * tip;
                if (delta.LengthSquared() < 1e-9f) throw new InvalidOperationException($"Zero length: {links[i]}");
                axes[i] = Num(delta.Normalized());
                lengths[i] = delta.Length() * pixels;
                var bind = rig.GetBoneGlobalRest(bones[i]);
                rest[i] = Num(character.Transposed() * (bind.Basis * delta).Normalized());
                if (radii.Length == 0) continue;
                var log = new StringBuilder($"Skirt {links[i]} restPitch={Mathf.RadToDeg(SkirtSkinGuard.Pitch(rest[i])):F3} deg; d/r (m):");
                for (int j = 0; j < limbs.Length; j++)
                {
                    var (a,b,radius) = limbs[j];
                    var limb = new Capsule(Num(rig.GetBoneGlobalRest(a).Origin), Num(rig.GetBoneGlobalRest(b).Origin), radius);
                    float distance = SkirtSkinGuard.RestDistance(Num(bind.Origin), Num(bind * delta), limb);
                    float effective = SkirtSkinGuard.EffectiveRadius(radius, distance);
                    radii[i * limbs.Length + j] = effective * pixels;
                    log.Append($" {distance:F6}/{effective:F6}");
                }
                GD.Print(log.ToString());
            }
            chains.Add(new(role, bones, axes, rest, new V[n], lengths, radii, new Capsule[radii.Length], new(lengths, role == "tail")));
        }
        GD.Print($"Spring bones: {string.Join(", ", chains.Select(c => $"{c.Role}:{c.Bones.Length}"))}");
        InitHair(profile, ids, pixels);
    }

    public void Rescale(float ratio)
    {
        foreach (var chain in chains)
        {
            for (int i = 0; i < chain.Lengths.Length; i++) chain.Lengths[i] *= ratio;
            for (int i = 0; i < chain.Radii.Length; i++) chain.Radii[i] *= ratio;
            chain.Solver.Reset();
        }
        RescaleHair(ratio);
        started = false;
    }
    public void Solve(float dt, Vector3 origin, PetMotion frame, float run, bool seated, float seatOffset, float sprint, float heading,
        float delight, float wary, float desk = 0)
    {
        if (hips < 0 || chains.Count == 0) return;
        body = frame;
        center = Num(origin);
        seatDrop = seatOffset;
        size = 2 * body.HalfHeight;
        bool reset = !started || !body.Dragging && V.DistanceSquared(center, lastCenter) > size * size;
        if (dt > 0)
        {
            var v = reset ? V.Zero : (center - lastCenter) / dt;
            velocity = reset ? V.Zero : V.Lerp(velocity, v, 1 - MathF.Exp(-dt * 15));
            lastCenter = center;
            started = true;
        }
        bool quiet = body.Grounded && body.TravelSpeed < 1 && body.Recovery <= 0 && velocity.LengthSquared() < 1;
        brain.Advance(dt, quiet && body.Curl == 0);
        float Ease(float old, bool active, float rate) => float.Lerp(old, active ? 1 : 0, 1 - MathF.Exp(-dt * rate));
        relaxed = reset ? (quiet ? 1 : 0) : Ease(relaxed, quiet, 5);
        hang = Ease(hang, body.Dragging && !body.Grounded || body.Play == PlayPhase.Hang, 7);
        sit = seated ? Ease(sit, true, 12) : body.Grounded && !body.Moving ? Ease(sit,false,18) : 0;
        bool rest = body.Grounded && !body.Moving && body.Recovery <= 0 && !seated && seatOffset < .02f;
        cloth = rest ? 0 : Ease(cloth, true, 14);
        var world = rig.GlobalTransform;
        var basis = world.Basis.Orthonormalized();
        var parentFrame = basis * rig.GetBoneGlobalPose(hips).Basis.Orthonormalized() * rig.GetBoneGlobalRest(hips).Basis.Orthonormalized().Transposed();
        var pelvis = parentFrame * character;
        // Remove locomotion yaw, preserving world roll for the hanging panels.
        var hangingFrame = new Basis(Vector3.Up, -heading) * basis;
        var forward = Num(pelvis.Z);
        var right = Num(pelvis.X);
        V Point(int id) => center + Num(world * rig.GetBoneGlobalPose(id).Origin);
        skirt.Advance(dt, Point(hips), Num(pelvis.GetRotationQuaternion()), size, reset);
        float inverted = 1 - skirt.LocalWeight;
        // Reserve room for the embroidered hem through the release swing.
        rollMargin = MathF.Max(inverted, rollMargin - dt * 3);
        for (int i = 0; i < upperBody.Length; i++)
        {
            int id = upperBody[i];
            var p = id >= 0 ? Point(id) : center;
            float r = i switch { 0 => .085f, 3 => .12f, _ => .051f };
            shields[i] = new(p, p, id >= 0 ? r * size : 0);
        }
        // Hung by a leg she holds the skirt (LimbIkController.GuardSkirt): each
        // side panel is gathered by its own hand and hangs on from there.
        float guard = body.HangingInverted ? MotionDynamics.Smooth((body.Inversion - .35f) / .5f) : 0;
        float wind = MathF.Tanh(MathF.Max(0, -velocity.Y) / (size * 2));
        float speed = MathF.Tanh(velocity.X / (size * 1.6f));
        foreach (var chain in chains)
        {
            bool tail = chain.Role == "tail";
            bool front = chain.Role.StartsWith("skirtFront", StringComparison.Ordinal);
            bool back = chain.Role == "skirtBack";
            float drape = tail || front ? 0 : inverted;
            int side = chain.Role.EndsWith('L') ? 1 : -1;
            var outward = front ? forward : back ? -forward : V.Normalize(side * right - .37f * forward);
            var root = Point(chain.Bones[0]);
            if (!tail && (rest || reset))
            {
                Array.Clear(chain.Rotations);
                chain.Flare = 0;
            }
            if (!tail && rest)
            {
                // Explicit bind + identity: even a lingering Seated/Walk fade
                // or an authored Breathe key must not lift a stationary hem.
                foreach (var id in chain.Bones)
                {
                    var bind = rig.GetBoneRest(id);
                    rig.SetBonePoseRotation(id, bind.Basis.Orthonormalized().GetRotationQuaternion());
                    rig.SetBonePosePosition(id, bind.Origin);
                }
                chain.Solver.Reset();
                continue;
            }
            for (int k = 0; k < chain.Contacts.Length; k++)
            {
                var (a,b,_) = limbs[k % limbs.Length];
                chain.Contacts[k] = new(Point(a), Point(b), chain.Radii[k]);
            }
            float thigh = 0;
            if (front && limbs.Length > 0)
            {
                var leg = chain.Contacts[side > 0 ? 0 : 1];
                thigh = SkirtSkinGuard.Pitch(Num(pelvis.Transposed() * God(leg.B - leg.A)));
            }
            for (int i = 0; i < chain.Bones.Length; i++)
            {
                float u = (float)i / Math.Max(1, chain.Bones.Length - 1);
                var direction = chain.Rest[i];
                if (tail)
                {
                    // Neither the authored side curl nor the animated tail
                    // rotations are part of the neutral target.
                    direction = brain.Direction(u, relaxed, hang, delight, wary);
                    // The side view also projects the rearward length onto screen X.
                    direction.X *= 1 - .65f * desk;
                    if (body.TailCurl > 0 && seated && !body.Dragging)
                    {
                        // Curl around the outside of the right hip, through the existing spring.
                        float turn = 3.7f * u;
                        var aim = new V(-MathF.Sin(turn), -.22f + .62f * u, -MathF.Cos(turn));
                        direction = V.Lerp(direction, V.Normalize(aim), body.TailCurl);
                    }
                    if (body.Curl > 0) direction = V.Lerp(direction, TailBrain.Neutral(u), body.Curl);
                    direction.Y += .11f * run + .29f * sprint;
                }
                if (front)
                {
                    float neutral = SkirtSkinGuard.Pitch(direction);
                    float follow = Math.Clamp(thigh - .04f, 0, .65f) * .38f;
                    float target = float.Lerp(neutral + follow, MathF.Max(neutral, thigh - .09f), sit);
                    direction = SkirtSkinGuard.AtPitch(direction, target);
                }
                V axis = Num(pelvis * God(direction));
                if (tail) axis = V.Lerp(axis, -V.UnitY, hang * (.15f + .45f * u));
                else if (!front)
                {
                    axis += outward * (.12f * wind) - forward * (.14f * run);
                    if (back) axis += (.3f * V.UnitY - .48f * forward) * sprint;
                    if (seated) axis = V.Lerp(axis, -V.UnitY + outward * .30f, sit * .43f);
                    var down = -V.UnitY + outward * (back ? .32f : .36f) - forward * .16f;
                    axis = V.Lerp(axis, down, drape);
                }
                if (body.Curl > 0)
                {
                    float arc = -1.2f + u * 4.2f;
                    float twitch = MathF.Pow(MathF.Max(0, MathF.Cos(body.HabitTime * .54f)), 18) * .047f * u;
                    var tucked = tail ? new V(MathF.Cos(arc), -.45f * (1 - u) + twitch, MathF.Sin(arc)) :
                        new V(.76f, -.26f, front ? .52f : back ? -.74f : -.38f);
                    axis = V.Lerp(axis, tucked, body.Curl);
                }
                if (!front && body.PeekSide != 0 && body.Peeking)
                {
                    // Gather the train and tail toward the hidden hip.
                    var inward = new V(-body.PeekSide * .16f, tail ? -.24f : -.91f, tail ? -.94f : -.42f);
                    axis = V.Lerp(axis, inward, .92f * body.PeekBlend);
                }
                chain.Guide[i] = axis.LengthSquared() > 1e-8f ? V.Normalize(axis) : -V.UnitY;
            }
            V force = tail ? new V(-speed * 2.3f, -3.4f - 8.2f * hang + 2.7f * wind, 0)
                : new V(-speed * 2.5f, -1.8f + 3.6f * wind, 0) + outward * (wind * 1.5f) - forward * (run * 1.2f);
            force = V.Lerp(force, new V(-speed * 1.8f, -9.8f, 0), tail ? 0 : MathF.Max(drape, body.Curl));
            float allowance = !tail && !front ? .092f * rollMargin : 0;
            if (allowance > 0) force -= forward * (allowance * 17);
            var acceleration = force * size - (tail ? V.Zero : skirt.Acceleration);
            int held = tail && body.Grip.Part == GrabPart.Tail ? body.Grip.Link : -1;
            float pad = body.ViewportHalf - size * .09f;
            V targetPoint = default;
            float reach = 0;
            if ((uint)held < chain.Bones.Length)
            {
                targetPoint = new V(Math.Clamp(body.GripTarget.X, center.X - pad, center.X + pad),
                    Math.Clamp(-body.GripTarget.Y, center.Y - pad, center.Y + pad), root.Z);
                for (int i = 0; i <= held; i++) reach += chain.Lengths[i];
                targetPoint.Z -= MathF.Sqrt(MathF.Max(0, reach * reach * (held == 0 ? 1 : .81f) - V.DistanceSquared(root, targetPoint)));
            }
            chain.Solver.Step(dt, root, chain.Guide, acceleration, size, tail ? hang : 0, outward,
                chain.Contacts, tail ? tailFloor : clothFloor, reset, center.X,
                body.ViewportHalf - size * (.082f + allowance), tail ? 0 : limbs.Length,
                center.Y - body.ViewportHalf + size * (tail ? .07f : .055f + allowance), center.Y + body.ViewportHalf - size * (.08f + allowance),
                skirt.AngularVelocity * (1 - drape), 1 - drape, held, targetPoint);
            if ((uint)held < chain.Bones.Length)
            {
                Span<V> points = chain.Guide;
                chain.Solver.Points.CopyTo(points);
                // Guide the taut section through depth, bowing behind the legs.
                // The reversing load bends the two ends in opposite directions.
                float tension = MotionDynamics.Smooth(body.Inversion);
                float along = 0;
                var across = new V(MathF.Cos(body.Swing), -MathF.Sin(body.Swing), 0);
                for (int i = 0; i < held; i++)
                {
                    along += chain.Lengths[i];
                    float u = along / reach;
                    float arc = MathF.Sin(MathF.PI * u);
                    float wave = MathF.Sin(MathF.Tau * u) * body.TorsoLag;
                    var guide = V.Lerp(root, targetPoint, u) + reach *
                        (across * (.16f * arc + .21f * wave) - V.UnitZ * (.065f * arc));
                    points[i] = V.Lerp(points[i], guide, tension);
                }
                TwoBone.PullTail(root, points, chain.Lengths, held, targetPoint);
                var prev = root;
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    p.X = Math.Clamp(p.X, center.X - pad, center.X + pad);
                    p.Y = Math.Clamp(p.Y, center.Y - pad, center.Y + pad);
                    float dx = p.X - prev.X, dy = p.Y - prev.Y;
                    float dz = MathF.Sqrt(MathF.Max(0, chain.Lengths[i] * chain.Lengths[i] - dx * dx - dy * dy));
                    p.Z = prev.Z + MathF.CopySign(dz, p.Z - prev.Z);
                    chain.Solver.Correct(i, p);
                    prev = p;
                }
            }
            var previous = root;
            for (int i = 0; i < chain.Bones.Length; i++)
            {
                int id = chain.Bones[i];
                var point = chain.Solver.Points[i];
                var desired = (point - previous) / chain.Lengths[i];
                if (!tail)
                {
                    var local = Num(pelvis.Transposed() * God(desired));
                    local = V.Normalize(V.Lerp(chain.Rest[i], local, cloth));
                    if (front)
                    {
                        local = SkirtSkinGuard.Front(chain.Rest[i], local, sit, thigh);
                        // If a knee still touches the short hem, flare sideways,
                        // never lift the waistband or increase the clamped pitch.
                        var worldAim = Num(pelvis * God(local));
                        // Give a rapidly rising knee one frame of clearance
                        // before contact, so the damped flare can follow it.
                        float padding = size * .009f;
                        var target = SkirtSkinGuard.Flare(previous, worldAim, chain.Lengths[i], side * right, chain.Contacts, padding);
                        float extra = V.Dot(target - worldAim, side * right);
                        chain.Flare = float.Lerp(chain.Flare, extra, 1 - MathF.Exp(-dt * 32));
                        desired = V.Normalize(worldAim + side * right * chain.Flare);
                    }
                    else
                    {
                        // Keep a turned side seam on its own hip even when
                        // a quick reversal carries the knee past the train.
                        if (!back)
                        {
                            float tuck = body.Peeking && body.PeekSide != 0 ? body.PeekBlend : 0;
                            float lateral = MathF.Max(0, .09f - side * local.X);
                            local.X += side * lateral * (1 - drape) * (1 - tuck);
                            local = V.Normalize(local);
                        }
                        desired = Num(pelvis * God(local));
                        var safe = SkirtSkinGuard.Drape(previous, desired, chain.Lengths[i], outward, shields);
                        desired = V.Normalize(V.Lerp(desired, safe, drape));
                        int hand = side > 0 ? handL : handR;
                        if (!back && guard > 0 && hand >= 0)
                        {
                            var gathered = Point(hand) - V.UnitY * (chain.Lengths[i] * .7f) - previous;
                            if (gathered.LengthSquared() > 1e-6f) desired = V.Normalize(V.Lerp(desired, V.Normalize(gathered), .85f * guard));
                            // This runs after the solver's viewport bounds: keep the
                            // straightened hem inside the host window as well.
                            float floor = center.Y - body.ViewportHalf + size * .085f;
                            float lowest = (floor - previous.Y) / chain.Lengths[i];
                            if (desired.Y < lowest && lowest > -1)
                            {
                                var flat = new V(desired.X, 0, desired.Z);
                                flat = flat.LengthSquared() > 1e-8f ? V.Normalize(flat) : outward;
                                desired = flat * MathF.Sqrt(1 - lowest * lowest) + V.UnitY * lowest;
                            }
                        }
                    }
                }
                if (tail && body.Curl > 0)
                {
                    float clearance = size * (i < 2 ? .116f : i < 6 ? .063f : .049f);
                    float y = (-body.Lip + clearance - previous.Y) / chain.Lengths[i];
                    if (desired.Y < y)
                    {
                        var bounded = SpringChain.OnSphere(previous, desired, chain.Lengths[i], -body.Lip + clearance, -V.UnitZ);
                        point = V.Lerp(point, bounded, body.Curl);
                        desired = V.Normalize(point - previous);
                        point = previous + chain.Lengths[i] * desired;
                        chain.Solver.Correct(i, point);
                    }
                }
                float lying = MotionDynamics.Smooth((body.Curl - .23f) / .66f) * MotionDynamics.Smooth((.96f - skirt.FilteredUprightDot) / .54f);
                if (!tail && lying > 0)
                {
                    // Contact is one-sided. Gravity pulls the upper skirt down,
                    // while the lower panels spread across the support plane.
                    float clearance = (front ? .068f : back ? .098f : side > 0 ? .099f : .048f) * size;
                    float low = Math.Clamp((-body.Lip + clearance - previous.Y) / chain.Lengths[i], -.88f, .15f);
                    var along = front ? new V(.68f, 0, .73f) : back ? new V(.68f, 0, -.73f) :
                        new V(.78f, 0, side > 0 ? -.42f : -.55f);
                    var flat = V.Normalize(along);
                    float fall = MathF.Max(low, MathF.Min(-.05f, desired.Y - .19f));
                    var settled = flat * MathF.Sqrt(1 - fall * fall) + V.UnitY * fall;
                    desired = V.Normalize(V.Lerp(desired, settled, lying));
                }
                var aim = basis.Transposed() * God(desired);
                var reference = basis.Transposed() * parentFrame * rig.GetBoneGlobalRest(id).Basis.Orthonormalized();
                var swing = new Quaternion((reference * God(chain.Axes[i])).Normalized(), aim.Normalized());
                var result = new Basis(swing) * reference;
                if (!tail && lying > 0)
                {
                    // Lay the width of a broad panel along the floor as well.
                    // Merely constraining its centreline leaves a vertical fin.
                    // The front panels follow the pelvis, whose sideways axis
                    // points at the sky when she lies on her side, so they need
                    // it too; being symmetric, they take the shorter turn.
                    var axis = God(desired).Normalized();
                    var across = (basis * result.X).Slide(axis).Normalized();
                    var flat = Vector3.Up.Cross(axis).Normalized();
                    if (back || side > 0) flat = -flat;
                    if (!across.IsZeroApprox() && !flat.IsZeroApprox())
                    {
                        float twist = across.SignedAngleTo(flat, axis);
                        if (front && MathF.Abs(twist) > MathF.PI / 2) twist -= MathF.CopySign(MathF.PI, twist);
                        result = new Basis(aim.Normalized(), twist * lying) * result;
                    }
                }
                if (!tail)
                {
                    // Rate-limit the final rotation, including post-solve
                    // collision corrections. The short front panels are sewn
                    // to the pelvis, while the long train hangs in world space.
                    var frameBasis = front ? parentFrame.Transposed() * basis : hangingFrame;
                    var goal = Num((frameBasis * result).Orthonormalized().GetRotationQuaternion());
                    var q = SkirtDynamics.LimitRotation(chain.Rotations[i], goal, dt);
                    chain.Rotations[i] = q;
                    result = frameBasis.Transposed() * new Basis(new Quaternion(q.X, q.Y, q.Z, q.W));
                    desired = Num(basis * result * God(chain.Axes[i]));
                    point = previous + desired * chain.Lengths[i];
                    chain.Solver.Correct(i, point);
                }
                int parent = rig.GetBoneParent(id);
                if (parent >= 0) result = rig.GetBoneGlobalPose(parent).Basis.Orthonormalized().Transposed() * result;
                rig.SetBonePoseRotation(id, result.Orthonormalized().GetRotationQuaternion().Normalized());
                previous = point;
            }
        }
        SolveHair(dt, reset, basis, world);
    }
}
