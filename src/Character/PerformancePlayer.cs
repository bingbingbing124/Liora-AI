using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DesktopPet.Core;
using Godot;
using Performance = DesktopPet.Core.Performance;
using FileAccess = Godot.FileAccess;

namespace DesktopPet.Character;

// Only approved rotations are sampled over the AnimationTree pose. No shared
// LoopMode changes, translation, scale, methods, facial or secondary tracks.
internal sealed class PerformancePlayer
{
    readonly record struct Rotation(int Track, int Bone);
    readonly Dictionary<string, (Animation Clip, Rotation[] Mask)> clips = new();
    const string BowPath = "res://config/gestures/bow.json";

    public PerformancePlayer(AnimationPlayer player, Skeleton3D rig, RigProfile profile,
        Dictionary<string, int> joints, float yaw)
    {
        foreach (var spec in ActionCatalog.Clips)
        {
            try
            {
                if (spec.Daily is { } motion)
                {
                    var clip = new Animation { Length = motion.Seconds };
                    List<Rotation> bindings = [];
                    if (motion.Tracks != null)
                    {
                        using var file = FileAccess.Open($"res://config/gestures/{spec.Id}.json", FileAccess.ModeFlags.Read);
                        if (file == null || file.GetLength() > 32768) continue;
                        var tracks = JsonSerializer.Deserialize<Dictionary<string, float[][]>>(file.GetAsText());
                        motion.Validate(tracks);
                        foreach (string role in motion.Tracks)
                        {
                            if (!joints.TryGetValue(role, out int id)) throw new InvalidDataException();
                            int track = clip.AddTrack(Animation.TrackType.Rotation3D);
                            var keys = tracks![role];
                            for (int i = 0; i < keys.Length; i++)
                            {
                                var v = keys[i];
                                clip.RotationTrackInsertKey(track, motion.Seconds * i / (keys.Length - 1),
                                    new Quaternion(v[0], v[1], v[2], v[3]).Normalized());
                            }
                            bindings.Add(new(track, id));
                        }
                    }
                    clips[spec.Id] = (clip, bindings.ToArray());
                    continue;
                }
                if (spec.Region == PoseRegion.Neck)
                {
                    if (!FileAccess.FileExists(BowPath)) continue;
                    using var file = FileAccess.Open(BowPath, FileAccess.ModeFlags.Read);
                    if (file == null || file.GetLength() > 65536) continue;
                    var bow = JsonSerializer.Deserialize<BowMotion>(file.GetAsText()) ?? throw new InvalidDataException();
                    bow.Validate();
                    if (!joints.TryGetValue("neck", out int neck) || !joints.TryGetValue("head", out int head) ||
                        rig.GetBoneParent(head) != neck) continue;
                    var clip = new Animation { Length = (bow.Head.Length - 1) * bow.Step };
                    Rotation Bind(int id, float[][] values)
                    {
                        var axes = rig.GetBoneGlobalRest(id).Basis.Orthonormalized().Transposed() * new Basis(Vector3.Up, -yaw);
                        var rest = rig.GetBoneRest(id).Basis.Orthonormalized();
                        int track = clip.AddTrack(Animation.TrackType.Rotation3D);
                        for (int i = 0; i < values.Length; i++)
                        {
                            var v = values[i];
                            var delta = new Basis(new Quaternion(v[0], v[1], v[2], v[3]).Normalized());
                            var local = rest * axes * delta * axes.Transposed();
                            clip.RotationTrackInsertKey(track, i * bow.Step, local.Orthonormalized().GetRotationQuaternion());
                        }
                        return new(track, id);
                    }
                    clips[spec.Id] = (clip, [Bind(neck, bow.Neck), Bind(head, bow.Head)]);
                    continue;
                }
                if (!profile.Clips.TryGetValue(spec.Clip, out var name) || name == profile.Clips["Idle"] ||
                    !player.HasAnimation(name)) continue;
                var source = player.GetAnimation(name);
                var allowed = new HashSet<int>();
                foreach (var (role, id) in joints)
                {
                    if (role is "spine" or "chest" or "head" or "neck") allowed.Add(id);
                    if (spec.Region == PoseRegion.UpperBody && (role is "clavicleL" or "clavicleR" ||
                        role.StartsWith("hand", StringComparison.Ordinal) || role.StartsWith("thumb", StringComparison.Ordinal) ||
                        role.StartsWith("index", StringComparison.Ordinal) || role.StartsWith("middle", StringComparison.Ordinal) ||
                        role.StartsWith("ring", StringComparison.Ordinal) || role.StartsWith("little", StringComparison.Ordinal)))
                        allowed.Add(id);
                }
                List<Rotation> mask = [];
                for (int i = 0; i < source.GetTrackCount(); i++)
                {
                    if (source.TrackGetType(i) != Animation.TrackType.Rotation3D || source.TrackGetKeyCount(i) == 0 ||
                        !source.TrackIsEnabled(i)) continue;
                    int bone = rig.FindBone(source.TrackGetPath(i).ToString().Split(':')[^1]);
                    if (allowed.Contains(bone)) mask.Add(new(i, bone));
                }
                if (mask.Count == 0 || spec.Region == PoseRegion.UpperBody &&
                    !mask.Any(m => m.Bone == joints.GetValueOrDefault("handL0", -1) || m.Bone == joints.GetValueOrDefault("handR0", -1))) continue;
                clips[spec.Id] = (source, mask.ToArray());
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or IOException)
            {
                GD.PushWarning($"Unavailable gesture {spec.Id}: {e.GetType().Name}");
            }
        }
    }

    public float Length(Performance item) => clips.TryGetValue(item.Id, out var data) ? (float)data.Clip.Length : 0;
    public void Apply(Skeleton3D rig, PoseSample sample)
    {
        var (clip, mask) = clips[sample.Clip.Id];
        foreach (var (track, bone) in mask)
        {
            var q = clip.RotationTrackInterpolate(track, sample.Position).Normalized();
            var basis = rig.GetBonePoseRotation(bone).Normalized();
            if (sample.Clip.Daily != null) q = (basis * q).Normalized();
            rig.SetBonePoseRotation(bone, basis.Slerp(q, sample.Weight));
        }
    }
}
