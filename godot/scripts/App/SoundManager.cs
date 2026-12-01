using System;
using System.Collections.Generic;
using Godot;

namespace AnimeCardsGame.App;

public enum SfxId
{
    UiClick,
    CardSelect,
    MinionSummon,
    TrapSet,
    SpellCast,
    TrapTrigger,
    AttackHit,
    ShieldPop,
    Freeze,
    Buff,
    TurnStart,
    Victory,
    Defeat,
}

/// <summary>
/// 程序化波普模玩音效合成器（零外部音频资产依赖，内存实时合成 44.1kHz 16-bit PCM AudioStreamWav）。
/// 兼具亚克力清脆敲击感与街机波普合成器音色，Windows 与 Android 表现完全一致。
/// </summary>
public static class SoundManager
{
    private const int SampleRate = 44100;
    private static readonly Dictionary<SfxId, AudioStreamWav> Clips = new();
    private static readonly List<AudioStreamPlayer> Pool = new();
    private static Node? _hostNode;

    public static void Play(Node caller, SfxId id, float volumeDb = 0f, float pitchScale = 1f)
    {
        if (GameApp.Save.SfxMuted) return;
        // 自动化无头/快速截图模式下跳过音频设备输出
        if (!string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("BATTLE_CAPTURE"))) return;

        EnsureHost(caller.GetTree().Root);
        if (!_hostNode!.IsInsideTree())
        {
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(caller) && caller.IsInsideTree())
                    Play(caller, id, volumeDb, pitchScale);
            }).CallDeferred();
            return;
        }

        if (!Clips.TryGetValue(id, out var stream))
        {
            stream = Synthesize(id);
            Clips[id] = stream;
        }

        AudioStreamPlayer? player = null;
        for (int i = 0; i < Pool.Count; i++)
        {
            if (!Pool[i].Playing) { player = Pool[i]; break; }
        }
        if (player == null)
        {
            player = new AudioStreamPlayer { MaxPolyphony = 2 };
            _hostNode!.AddChild(player);
            Pool.Add(player);
        }

        player.Stream = stream;
        player.VolumeDb = volumeDb;
        player.PitchScale = pitchScale;
        player.Play();
    }

    private static void EnsureHost(Window root)
    {
        if (_hostNode != null && GodotObject.IsInstanceValid(_hostNode)) return;
        Pool.Clear();
        _hostNode = new Node { Name = "SoundManagerHost" };
        root.CallDeferred(Node.MethodName.AddChild, _hostNode);
    }

    private static AudioStreamWav Synthesize(SfxId id) => id switch
    {
        // 清脆亚克力微动开关声
        SfxId.UiClick => Render(0.045f, (t, p) =>
        {
            float env = MathF.Exp(-p * 14f);
            float f = Lerp(1950f, 880f, p);
            return Sin(t * f) * env * 0.42f;
        }),

        // 拿起/选中亚克力卡砖的轻巧滑擦音
        SfxId.CardSelect => Render(0.065f, (t, p) =>
        {
            float env = MathF.Sin(p * MathF.PI) * MathF.Exp(-p * 3.5f);
            float f = Lerp(540f, 1180f, p);
            return (Sin(t * f) * 0.7f + Sin(t * f * 2f) * 0.3f) * env * 0.36f;
        }),

        // 随从立牌咔哒落座：低频底座落桌 + 高频亚克力清脆双连音
        SfxId.MinionSummon => Render(0.18f, (t, p) =>
        {
            float thud = Sin(t * Lerp(175f, 58f, MathF.Min(1f, p * 2.5f))) * MathF.Exp(-p * 11f) * 0.65f;
            float click1 = Sin(t * 2350f) * MathF.Exp(-p * 38f) * 0.45f;
            float p2 = MathF.Max(0f, p - 0.22f);
            float click2 = p > 0.22f ? Sin(t * 2850f) * MathF.Exp(-p2 * 45f) * 0.35f : 0f;
            return (thud + click1 + click2) * 0.65f;
        }),

        // 陷阱翻转盖伏：俯冲呼啸 + 暗扣锁死音
        SfxId.TrapSet => Render(0.20f, (t, p) =>
        {
            float sweep = Sin(t * Lerp(920f, 260f, p)) * MathF.Exp(-p * 6f) * 0.45f;
            float snap = p > 0.52f ? Sin(t * 1650f) * MathF.Exp(-(p - 0.52f) * 36f) * 0.55f : 0f;
            return (sweep + snap) * 0.60f;
        }),

        // 法术施放：明快波普大七和弦琶音泛音
        SfxId.SpellCast => Render(0.34f, (t, p) =>
        {
            float[] notes = { 523.25f, 659.25f, 783.99f, 987.77f };
            int idx = Math.Clamp((int)(p * notes.Length), 0, notes.Length - 1);
            float localP = (p * notes.Length) - idx;
            float f = notes[idx];
            float tone = (Sin(t * f) * 0.65f + Sin(t * f * 2f) * 0.25f + Tri(t * f * 0.5f) * 0.2f);
            float env = MathF.Exp(-localP * 3.2f) * (1f - p * 0.35f);
            return tone * env * 0.45f;
        }),

        // 陷阱触发翻开：高辨识度双音阶警示锋鸣
        SfxId.TrapTrigger => Render(0.32f, (t, p) =>
        {
            float f = p < 0.42f ? 880f : 1318.5f;
            float local = p < 0.42f ? p / 0.42f : (p - 0.42f) / 0.58f;
            float fm = Sin(t * f + Sin(t * f * 2f) * 1.4f);
            return fm * MathF.Exp(-local * 4.2f) * 0.48f;
        }),

        // 攻击撞击：厚重冲击 + 亚克力脆响
        SfxId.AttackHit => Render(0.19f, (t, p) =>
        {
            float punch = Sin(t * Lerp(150f, 42f, MathF.Sqrt(p))) * MathF.Exp(-p * 9.5f) * 0.75f;
            float crack = HashNoise(t) * MathF.Exp(-p * 26f) * 0.42f;
            return (punch + crack) * 0.72f;
        }),

        // 屏障破碎：高频晶莹清脆散落声
        SfxId.ShieldPop => Render(0.28f, (t, p) =>
        {
            float c1 = Sin(t * 2093f) * MathF.Exp(-p * 9f);
            float c2 = Sin(t * 2637f) * MathF.Exp(-p * 12f);
            float c3 = Sin(t * 3520f) * MathF.Exp(-p * 16f);
            float shimmer = HashNoise(t) * MathF.Exp(-p * 22f) * 0.25f;
            return (c1 * 0.4f + c2 * 0.35f + c3 * 0.3f + shimmer) * 0.52f;
        }),

        // 冰封结霜：清冷高频结晶泛音
        SfxId.Freeze => Render(0.28f, (t, p) =>
        {
            float f = Lerp(1480f, 2960f, p);
            float crystal = (Tri(t * f) * 0.6f + Sin(t * f * 1.5f) * 0.4f) * MathF.Exp(-p * 6.5f);
            float frost = HashNoise(t) * MathF.Exp(-p * 11f) * 0.22f;
            return (crystal + frost) * 0.46f;
        }),

        // 强化/回血：上扬双音能量提示
        SfxId.Buff => Render(0.22f, (t, p) =>
        {
            float f = p < 0.45f ? 587.33f : 880f;
            float env = MathF.Exp(-(p < 0.45f ? p : p - 0.45f) * 8f);
            return (Sin(t * f) * 0.7f + Tri(t * f * 2f) * 0.3f) * env * 0.42f;
        }),

        // 回合开始清脆双铃
        SfxId.TurnStart => Render(0.26f, (t, p) =>
        {
            float f = p < 0.4f ? 659.25f : 987.77f;
            float local = p < 0.4f ? p / 0.4f : (p - 0.4f) / 0.6f;
            return Sin(t * f) * MathF.Exp(-local * 5.5f) * 0.40f;
        }),

        // 胜利欢快四音号角
        SfxId.Victory => Render(0.56f, (t, p) =>
        {
            float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
            int idx = Math.Clamp((int)(p * 4f), 0, 3);
            float local = (p * 4f) - idx;
            float f = notes[idx];
            return (Sin(t * f) * 0.65f + Tri(t * f * 2f) * 0.35f) * MathF.Exp(-local * (idx == 3 ? 2.2f : 5.5f)) * 0.48f;
        }),

        // 落败下行低音
        SfxId.Defeat => Render(0.52f, (t, p) =>
        {
            float[] notes = { 440f, 392f, 349.23f, 293.66f };
            int idx = Math.Clamp((int)(p * 4f), 0, 3);
            float local = (p * 4f) - idx;
            float f = notes[idx];
            return (Sin(t * f) * 0.7f + Tri(t * f * 0.5f) * 0.3f) * MathF.Exp(-local * 3.8f) * 0.45f;
        }),

        _ => Render(0.04f, (t, p) => Sin(t * 880f) * (1f - p) * 0.3f),
    };

    private static AudioStreamWav Render(float durationSec, Func<float, float, float> generator)
    {
        int samples = Math.Max(1, (int)(SampleRate * durationSec));
        byte[] pcm = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float progress = (float)i / samples;
            // 首尾 3ms 微淡入淡出，彻底消除爆音杂音
            float fade = Math.Min(1f, Math.Min(i / 132f, (samples - 1 - i) / 132f));
            float val = Math.Clamp(generator(t, progress) * fade, -0.98f, 0.98f);
            short s16 = (short)(val * 32767f);
            pcm[i * 2] = (byte)(s16 & 0xFF);
            pcm[i * 2 + 1] = (byte)((s16 >> 8) & 0xFF);
        }

        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            Stereo = false,
            Data = pcm,
        };
    }

    private static float Sin(float phaseHz) => MathF.Sin(phaseHz * MathF.Tau);
    private static float Tri(float phaseHz) => 2f * MathF.Abs(2f * (phaseHz - MathF.Floor(phaseHz + 0.5f))) - 1f;
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
    private static float HashNoise(float t)
    {
        uint x = (uint)(t * 88200f) * 747796405u + 2891336453u;
        x = ((x >> ((int)(x >> 28) + 4)) ^ x) * 277803737u;
        x ^= x >> 22;
        return (x / (float)uint.MaxValue) * 2f - 1f;
    }
}
