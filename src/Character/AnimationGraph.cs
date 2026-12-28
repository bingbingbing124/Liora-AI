using System;
using System.Collections.Generic;
using System.Linq;
using DesktopPet.Core;
using Godot;

namespace DesktopPet.Character;

// Prefer a native run, otherwise seek the adapted reference by distance.
// With neither, fade Walk to a neutral base under the same boot constraints.
internal sealed class AnimationGraph
{
    readonly AnimationTree tree;
    readonly Dictionary<string, string> clips;
    readonly bool hasStride;
    string current = "";
    public string Playing => tree.Get("parameters/Choose/current_state").AsString();
    public string WalkClip => clips.GetValueOrDefault("Walk", clips["Idle"]);
    public string SeatClip => clips.GetValueOrDefault("SitRest", clips["Idle"]);
    public PerformancePlayer Performances { get; }
    public bool NativeRun => clips.ContainsKey("Run");
    public bool NativeClimb { get; private set; }
    public bool NativeFlight { get; private set; }
    public bool NativeLanding => clips.ContainsKey("Land");

    public MotionReferenceRetargeter? Reference { get; }
    public AnimationGraph(Node3D model, RigProfile profile, Skeleton3D rig, Dictionary<string,int> joints, float yaw)
    {
        var player = model.FindChildren("*", "AnimationPlayer", true, false).OfType<AnimationPlayer>().First();
        player.Stop();
        var available = player.GetAnimationList();
        GD.Print($"AnimationPlayer {player.GetPath()}: {string.Join(", ", available)}");
        clips = new(profile.Clips);
        foreach (var item in ActionCatalog.Clips)
            if (clips.TryGetValue(item.Clip, out var optional) && !player.HasAnimation(optional)) clips.Remove(item.Clip);
        Performances = new(player, rig, profile, joints, yaw);
        RigInspector.BindMotionClips(clips, available);
        if (!clips.ContainsKey("LieSleep") && available.Contains("Sleep")) clips["LieSleep"] = "Sleep";
        if (!NativeRun)
        {
            string directory = ProjectSettings.GlobalizePath("res://assets/reference_motions");
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() == "headless" && args.Contains("--test-bvh")) directory = ProjectSettings.GlobalizePath("res://tests/motion_fixture");
            if (!args.Contains("--no-reference"))
                Reference = MotionReferenceRetargeter.Load(directory, rig, joints, player.GetNode(player.RootNode).GetPathTo(rig).ToString(), yaw);
            if (Reference != null)
            {
                var library = player.GetAnimationLibrary("");
                if (library.AddAnimation(MotionReferenceRetargeter.Clip, Reference.Animation) != Error.Ok) throw new InvalidOperationException("Cannot register reference animation");
                clips["Jog"] = MotionReferenceRetargeter.Clip;
            }
        }
        foreach (var name in clips.Values.Distinct())
        {
            if (!player.HasAnimation(name)) throw new InvalidOperationException($"Check rig_profile.json clip: {name}");
            bool once = name == clips.GetValueOrDefault("Land") || name == clips.GetValueOrDefault("Mantle") || name == clips.GetValueOrDefault("Jump");
            player.GetAnimation(name).LoopMode = once ? Animation.LoopModeEnum.None : Animation.LoopModeEnum.Linear;
        }
        hasStride = WalkClip != clips["Idle"];
        var names = clips.Values.Distinct().Where(n => !hasStride || n != clips.GetValueOrDefault("Run")).ToArray();
        var blend = new AnimationNodeBlendTree();
        var choose = new AnimationNodeTransition { InputCount = names.Length, XfadeTime = .19 };
        blend.AddNode("Choose", choose);
        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            choose.SetInputName(i, name);
            choose.SetInputReset(i, true);
            var take = new AnimationNodeAnimation { Animation = name };
            if (Reference != null && name == MotionReferenceRetargeter.Clip)
            {
                blend.AddNode("Retargeted", take);
                blend.AddNode("DistanceClock", new AnimationNodeTimeSeek());
                blend.ConnectNode("DistanceClock",0,"Retargeted");
                blend.ConnectNode("Choose",i,"DistanceClock");
            }
            else if (hasStride && name == WalkClip && NativeRun)
            {
                var pace = new AnimationNodeBlendSpace1D { MinSpace = 0, MaxSpace = 1, SyncMode = AnimationNodeBlendSpace1D.SyncModeEnum.CyclicMutable };
                pace.AddBlendPoint(take, 0);
                pace.AddBlendPoint(new AnimationNodeAnimation { Animation = clips["Run"] }, 1);
                blend.AddNode("Pace", pace);
                blend.ConnectNode("Choose", i, "Pace");
            }
            else
            {
                blend.AddNode($"Take{i}", take);
                blend.ConnectNode("Choose", i, $"Take{i}");
            }
        }
        blend.ConnectNode("output", 0, "Choose");
        tree = new AnimationTree { TreeRoot = blend, CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual };
        model.AddChild(tree);
        tree.AnimPlayer = tree.GetPathTo(player);
        tree.RootNode = tree.GetPathTo(player.GetNode(player.RootNode));
        tree.Active = true;
    }
    public void Advance(float dt, BaseState state, PetMotion body, float pace, float stride)
    {
        string action = state switch
        {
            BaseState.LightJog or BaseState.FastRun when Reference != null => "Jog",
            BaseState.LightJog or BaseState.FastRun when hasStride => NativeRun ? "Walk" : "Idle",
            BaseState.ClimbVerticalEdge => "Climb",
            BaseState.LedgeGrab => clips.ContainsKey("Mantle") ? "Mantle" : "Climb",
            BaseState.ParabolicJump => body.Velocity.Y < 0 ? "Jump" : "Fall",
            BaseState.Drowsy => "SitRest",
            BaseState.LieSleep when !clips.ContainsKey("LieSleep") => "SitRest",
            BaseState.WakeStretch when body.HabitTime < .64f => "SitRest",
            BaseState.LandRecovery => "Land",
            _ => state.ToString()
        };
        NativeClimb = action is "Climb" or "Mantle" && clips.ContainsKey(action);
        NativeFlight = state == BaseState.ParabolicJump && clips.ContainsKey(action);
        string next = clips.GetValueOrDefault(action, clips["Idle"]);
        if (next != current)
        {
            tree.Set("parameters/Choose/transition_request", next);
            current = next;
        }
        if (hasStride && NativeRun) tree.Set("parameters/Pace/blend_position", pace);
        if (Reference != null && state is BaseState.LightJog or BaseState.FastRun)
            tree.Set("parameters/DistanceClock/seek_request", stride * Reference.Animation.Length);
        tree.Advance(dt);
    }
}
