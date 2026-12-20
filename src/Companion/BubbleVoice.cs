using System;
using Godot;
using DesktopPet.Core.Ai;

namespace DesktopPet.Companion;

internal sealed class BubbleVoice(Node owner)
{
    const int Rate = 24000;
    AudioStreamPlayer? player;
    public void Stop() => player?.Stop();
    public void Chirp(string glyph, bool rising, AiSettings s)
    {
        if (s.Mute || s.Volume <= 0 || string.IsNullOrWhiteSpace(glyph)) return;
        if (player == null)
        {
            player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = Rate, BufferLength = .18f } };
            owner.AddChild(player);
        }
        if (!player.Playing) player.Play();
        if (player.GetStreamPlayback() is not AudioStreamGeneratorPlayback playback) return;
        int code = char.ConvertToUtf32(glyph, 0);
        int n = rising ? 1920 : 1200 + code % 5 * 60;
        if (!playback.CanPushBuffer(n)) return;
        float f = 423 + code % 12 * 13, phase = 0;
        float gain = .30f * s.Volume / 100;
        var samples = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)n;
            float pitch = 1 + .088f * MathF.Sin(t * MathF.PI) + (rising ? .28f : -.10f) * t;
            phase += MathF.Tau * f * pitch / Rate;
            float voice = .71f * MathF.Sin(phase) + .21f * MathF.Sin(2 * phase) + .08f * MathF.Sin(3 * phase);
            float env = MathF.Sin(MathF.PI * t);
            samples[i] = Vector2.One * (gain * voice * env * env);
        }
        playback.PushBuffer(samples);
    }
}
