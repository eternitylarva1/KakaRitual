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
    [ConfigSection("首回合出牌时喊「咔咔」")]
    public static bool 启用咔咔仪式
    {
        get => KakaConfig.Enabled;
        set => Store(KakaConfig.Enabled, value, v => KakaConfig.Enabled = v);
    }

    [ConfigButton("测试麦克风")]
    public static void 打开麦克风测试()
    {
        KakaMicProbe.Open();
    }

    public static bool 多人局生效
    {
        get => KakaConfig.AllowMultiplayer;
        set => Store(KakaConfig.AllowMultiplayer, value, v => KakaConfig.AllowMultiplayer = v);
    }

    [ConfigSection("仪式层数")]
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

    public static bool 连喊加成
    {
        get => KakaConfig.RepeatBonus;
        set => Store(KakaConfig.RepeatBonus, value, v => KakaConfig.RepeatBonus = v);
    }

    [ConfigSection("效果显示")]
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

    private static void Store<T>(T current, T next, Action<T> apply)
    {
        if (Equals(current, next)) return;
        apply(next);
        KakaConfig.Save();
    }
}
