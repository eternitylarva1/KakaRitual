using System;
using BaseLib.Config;
using VoiceCore;

namespace KakaRitual;

/// <summary>
/// 出现在 BaseLib「模组配置」面板（设置里）的选项页。
/// 每个属性直接读写 KakaConfig，改完立刻写回 config.ini；反馈/音量弧每帧读 KakaConfig，所以改完立刻生效。
/// </summary>
[ConfigHoverTipsByDefault]
public sealed class KakaModConfig : SimpleModConfig
{
    [ConfigSection("反馈显示")]
    public static bool 启用咔咔仪式
    {
        get => KakaConfig.Enabled;
        set => Store(KakaConfig.Enabled, value, v => KakaConfig.Enabled = v);
    }

    public static bool 显示玩家对话气泡
    {
        get => KakaConfig.ShowBubble;
        set => Store(KakaConfig.ShowBubble, value, v => KakaConfig.ShowBubble = v);
    }

    public static bool 显示音量弧
    {
        get => KakaConfig.ShowRing;
        set => Store(KakaConfig.ShowRing, value, v => KakaConfig.ShowRing = v);
    }

    public static bool 显示出场法阵
    {
        get => KakaConfig.ShowVfx;
        set => Store(KakaConfig.ShowVfx, value, v => KakaConfig.ShowVfx = v);
    }

    [ConfigSection("音量弧（方向：0右 90上 180左 270下）")]
    [ConfigSlider(120, 700, 10, Format = "{0:0}")]
    public static double 音量弧大小
    {
        get => KakaConfig.RingSizePx;
        set => Store((double)KakaConfig.RingSizePx, value, v => KakaConfig.RingSizePx = (int)Math.Round(v));
    }

    [ConfigSlider(0, 355, 5, Format = "{0:0}")]
    public static double 音量弧方向
    {
        get => KakaConfig.RingDirectionDeg;
        set => Store((double)KakaConfig.RingDirectionDeg, value, v =>
        {
            var d = (int)Math.Round(v) % 360;
            KakaConfig.RingDirectionDeg = d < 0 ? d + 360 : d;
        });
    }

    [ConfigSlider(15, 180, 5, Format = "{0:0}")]
    public static double 音量弧张角
    {
        get => KakaConfig.RingArcDeg;
        set => Store((double)KakaConfig.RingArcDeg, value, v => KakaConfig.RingArcDeg = (int)Math.Round(v));
    }

    [ConfigSlider(4, 6, 1, Format = "{0:0}")]
    public static double 音量弧分段
    {
        get => KakaConfig.RingSegments;
        set => Store((double)KakaConfig.RingSegments, value, v => KakaConfig.RingSegments = (int)Math.Round(v));
    }

    [ConfigSlider(0, 5000, 100, Format = "{0:0}")]
    public static double 无声保持毫秒
    {
        get => KakaConfig.RingHoldMs;
        set => Store((double)KakaConfig.RingHoldMs, value, v => KakaConfig.RingHoldMs = (int)Math.Round(v));
    }

    [ConfigSlider(50, 3000, 50, Format = "{0:0}")]
    public static double 淡出毫秒
    {
        get => KakaConfig.RingFadeMs;
        set => Store((double)KakaConfig.RingFadeMs, value, v => KakaConfig.RingFadeMs = (int)Math.Round(v));
    }

    [ConfigSection("麦克风与延迟")]
    public static bool 使用WASAPI采集
    {
        get => VoiceApi.CaptureBackend == "wasapi";
        set
        {
            var want = value ? "wasapi" : "godot";
            if (VoiceApi.CaptureBackend == want) return;
            VoiceApi.CaptureBackend = want;
            Log.Info(value ? "采集后端改为 WASAPI（重启游戏生效，打不开会自动回落 Godot）" : "采集后端改为 Godot（重启游戏生效）");
        }
    }

    public static bool 回放麦克风听自己
    {
        get => VoiceApi.MonitorMic;
        set
        {
            if (VoiceApi.MonitorMic == value) return;
            VoiceApi.MonitorMic = value;
            Log.Info(value ? "回放麦克风已打开（戴耳机再开，扬声器容易啸叫）" : "回放麦克风已关闭");
        }
    }

    [ConfigSlider(150, 1500, 25, Format = "{0:0}")]
    public static double 断句静音毫秒
    {
        get => VoiceApi.SilenceFinalMs;
        set
        {
            var v = (int)Math.Round(value);
            if (VoiceApi.SilenceFinalMs == v) return;
            VoiceApi.SilenceFinalMs = v;
            Log.Info($"断句静音改为 {VoiceApi.SilenceFinalMs}ms（越小越快，越容易被切成两截）");
        }
    }

    [ConfigSlider(2, 20, 0.5, Format = "{0:0.#}")]
    public static double 最长一句秒
    {
        get => VoiceApi.MaxUtteranceSeconds;
        set
        {
            if (Math.Abs(VoiceApi.MaxUtteranceSeconds - value) < 0.001) return;
            VoiceApi.MaxUtteranceSeconds = value;
        }
    }

    public static bool 半截就生效
    {
        get => KakaConfig.FastTrigger;
        set => Store(KakaConfig.FastTrigger, value, v => KakaConfig.FastTrigger = v);
    }

    [ConfigSection("调试")]
    [ConfigButton("测试麦克风")]
    public static void 打开麦克风测试()
    {
        KakaMicProbe.Open();
    }

    [ConfigSection("羽毛")]
    [ConfigSlider(0, 1, 0.05, Format = "{0:0.##}")]
    public static double 羽毛触发音量
    {
        get => KakaConfig.FeatherThreshold;
        set => Store((double)KakaConfig.FeatherThreshold, value, v => KakaConfig.FeatherThreshold = (float)v);
    }

    [ConfigSection("判定与层数")]
    [ConfigSlider(0, 0.95, 0.05, Format = "{0:0.##}")]
    public static double 触发门槛
    {
        get => KakaConfig.TriggerThreshold;
        set => Store((double)KakaConfig.TriggerThreshold, value, v => KakaConfig.TriggerThreshold = (float)v);
    }

    [ConfigSlider(2, 8, 1, Format = "{0:0}")]
    public static double 最少咔数
    {
        get => KakaConfig.MinSyllables;
        set => Store((double)KakaConfig.MinSyllables, value, v => KakaConfig.MinSyllables = (int)Math.Round(v));
    }

    [ConfigSlider(1, 20, 1, Format = "{0:0}")]
    public static double 最少层数
    {
        get => KakaConfig.MinAmount;
        set => Store((double)KakaConfig.MinAmount, value, v =>
        {
            KakaConfig.MinAmount = (int)Math.Round(v);
            if (KakaConfig.MaxAmount < KakaConfig.MinAmount) KakaConfig.MaxAmount = KakaConfig.MinAmount;
        });
    }

    [ConfigSlider(1, 20, 1, Format = "{0:0}")]
    public static double 最多层数
    {
        get => KakaConfig.MaxAmount;
        set => Store((double)KakaConfig.MaxAmount, value, v =>
        {
            KakaConfig.MaxAmount = (int)Math.Round(v);
            if (KakaConfig.MinAmount > KakaConfig.MaxAmount) KakaConfig.MinAmount = KakaConfig.MaxAmount;
        });
    }

    [ConfigSlider(0.001, 0.9, 0.005, Format = "{0:0.000}")]
    public static double 音量门槛
    {
        get => KakaConfig.MinPeak;
        set => Store((double)KakaConfig.MinPeak, value, v =>
        {
            KakaConfig.MinPeak = (float)v;
            if (KakaConfig.FullPeak <= KakaConfig.MinPeak) KakaConfig.FullPeak = KakaConfig.MinPeak + 0.05f;
        });
    }

    [ConfigSlider(0.01, 1, 0.005, Format = "{0:0.000}")]
    public static double 满格音量
    {
        get => KakaConfig.FullPeak;
        set => Store((double)KakaConfig.FullPeak, value, v =>
        {
            KakaConfig.FullPeak = (float)v;
            if (KakaConfig.FullPeak <= KakaConfig.MinPeak) KakaConfig.FullPeak = KakaConfig.MinPeak + 0.05f;
        });
    }

    [ConfigSlider(0, 10000, 100, Format = "{0:0}")]
    public static double 冷却毫秒
    {
        get => KakaConfig.CooldownMs;
        set => Store((double)KakaConfig.CooldownMs, value, v => KakaConfig.CooldownMs = (int)Math.Round(v));
    }

    public static bool 连喊加成
    {
        get => KakaConfig.RepeatBonus;
        set => Store(KakaConfig.RepeatBonus, value, v => KakaConfig.RepeatBonus = v);
    }

    [ConfigSlider(0, 10, 1, Format = "{0:0}")]
    public static double 连喊加成上限
    {
        get => KakaConfig.MaxRepeatBonus;
        set => Store((double)KakaConfig.MaxRepeatBonus, value, v => KakaConfig.MaxRepeatBonus = (int)Math.Round(v));
    }

    public static bool 多人局生效
    {
        get => KakaConfig.AllowMultiplayer;
        set => Store(KakaConfig.AllowMultiplayer, value, v => KakaConfig.AllowMultiplayer = v);
    }

    private static void Store<T>(T current, T next, Action<T> apply)
    {
        if (Equals(current, next)) return;
        apply(next);
        KakaConfig.Save();
    }
}
