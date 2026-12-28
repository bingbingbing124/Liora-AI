using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DesktopPet.Character;
using DesktopPet.MotionLab;
using Godot;

namespace DesktopPet;

public partial class MotionPreview : Node3D
{
    PreviewTimeline? timeline;
    Skeleton3D? rig;
    readonly Dictionary<string, int> bones = [];
    bool playing = true;
    float elapsed;
    string? id;
    bool smoke;
    Lab? lab;
    Report? report;

    public override void _Ready()
    {
        try
        {
            string root = ProjectSettings.GlobalizePath("res://");
            id = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--motion-preview=", StringComparison.Ordinal))?.Split('=', 2)[1];
            if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("Use --motion-preview=<id>");
            smoke = OS.GetCmdlineUserArgs().Contains("--motion-preview-smoke");
            var target = TargetRig.Load(root);
            lab = new Lab(Path.Combine(root, ".motion-lab"), target);
            report = lab.Open();
            var row = report.Clips.Single(c => c.Id == id && c.Error == null);
            timeline = new PreviewTimeline(lab.Read(row));
            var profile = JsonSerializer.Deserialize<RigProfile>(
                File.ReadAllBytes(Path.Combine(root, "config/rig_profile.json")), RigInspector.Json)!;
            foreach (var (role, name) in profile.Bones)
                if (name != null) AddBone(role, name, target);
            foreach (var (chain, links) in profile.Chains)
                for (int i = 0; i < links.Length; i++) AddBone(chain + i, links[i], target);
            var model = GD.Load<PackedScene>("res://" + profile.Asset)?.Instantiate<Node3D>()
                ?? throw new InvalidDataException("Cannot load target model");
            AddChild(model);
            rig = model.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().First();
            var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.2f, Position = new(0, .9f, 4), Current = true };
            AddChild(camera);
            AddChild(new DirectionalLight3D { RotationDegrees = new(-25, 25, 0), LightEnergy = 1.1f });
            GD.Print($"MOTION PREVIEW {row.File} #{row.Index} {row.Name} {timeline.Duration:F3}s");
            GD.Print("Space 暂停/继续, R 重播, S 停止, 1 待修, 2 淘汰, 3 核准");
        }
        catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }

    void AddBone(string role, string name, TargetRig target)
    {
        if (target.Joints.TryGetValue(role, out var joint) && joint.Name == name) bones[role] = joint.Node;
    }

    public override void _Process(double delta)
    {
        if (rig == null || timeline == null || !playing) return;
        elapsed += (float)delta;
        if (elapsed > timeline.Duration)
            elapsed = timeline.Loop ? elapsed % timeline.Duration : timeline.Duration;
        if (smoke && elapsed >= timeline.Duration) { GD.Print("MOTION PREVIEW passed"); GetTree().Quit(); return; }
        foreach (var role in timeline.Roles)
        {
            if (!bones.TryGetValue(role, out var id)) continue;
            var q = timeline.Sample(role, elapsed);
            rig.SetBonePoseRotation(id, new Quaternion(q.X, q.Y, q.Z, q.W));
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo) return;
        switch (key.Keycode)
        {
            case Key.Space: playing = !playing; break;
            case Key.R: elapsed = 0; playing = true; break;
            case Key.S: playing = false; break;
            case Key.Key1: Decide("repair"); break;
            case Key.Key2: Decide("reject"); break;
            case Key.Key3: Decide("approved"); break;
        }
        GetViewport().SetInputAsHandled();
    }

    void Decide(string status)
    {
        if (lab == null || report == null || id == null) return;
        lab.Mark(report, id, status);
        GD.Print($"MOTION PREVIEW {id} {status}");
    }
}
