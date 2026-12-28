using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace KakaRitual;

/// <summary>咔咔仪式的配置（%APPDATA%\SlayTheSpire2\KakaRitual\config.ini）。</summary>
internal static class KakaConfig
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase);

    public static string Directory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SlayTheSpire2", "KakaRitual");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string FilePath => Path.Combine(Directory, "config.ini");

    public static bool Enabled { get; set; } = true;

    /// <summary>念到几次「ka」才算喊了咔咔（2 = 咔咔）。</summary>
    public static int MinSyllables { get; set; } = 2;

    /// <summary>最小 / 最大仪式层数（音量从门槛到满格之间线性映射）。</summary>
    public static int MinAmount { get; set; } = 1;
    public static int MaxAmount { get; set; } = 6;

    /// <summary>低于这个峰值当作没喊（底噪）。</summary>
    public static float MinPeak { get; set; } = 0.03f;

    /// <summary>到这个峰值算「全力喊」，对应 MaxAmount。</summary>
    public static float FullPeak { get; set; } = 0.45f;

    /// <summary>触发门槛（归一化音量 0~1）：低于它不触发，从它到 100% 线性递增到 MaxAmount。</summary>
    public static float TriggerThreshold { get; set; } = 0.30f;

    /// <summary>两次生效之间的最小间隔（毫秒）。</summary>
    public static int CooldownMs { get; set; } = 1200;

    /// <summary>多喊几声（咔咔咔…）额外加成。</summary>
    public static bool RepeatBonus { get; set; } = true;

    /// <summary>重复加成上限（层）。</summary>
    public static int MaxRepeatBonus { get; set; } = 3;

    /// <summary>多人局也生效（默认关：只在本地加，容易和其它端不同步）。</summary>
    public static bool AllowMultiplayer { get; set; }

    /// <summary>成功/太小声时用玩家对话气泡反馈（替代原来的屏幕顶部文字）。</summary>
    public static bool ShowBubble { get; set; } = true;

    /// <summary>战斗里本地玩家脚下的常驻音量环（平时几乎透明，听到声音变实）。</summary>
    public static bool ShowRing { get; set; } = true;

    /// <summary>仪式到账时在角色脚下播 1 秒法阵特效。</summary>
    public static bool ShowVfx { get; set; } = true;

    /// <summary>归一化音量达到这个值（0~1）就飘永恒羽毛；设 0 关闭羽毛。</summary>
    public static float FeatherThreshold { get; set; } = 0.75f;

    /// <summary>音量弧所在圆的直径（像素）。</summary>
    public static int RingSizePx { get; set; } = 300;

    /// <summary>音量弧中心方向（度）：0=右 90=上 180=左 270=下。</summary>
    public static int RingDirectionDeg { get; set; } = 180;

    /// <summary>音量弧张角（度）。</summary>
    public static int RingArcDeg { get; set; } = 60;

    /// <summary>音量弧分段数（4~6，每段一种颜色）。</summary>
    public static int RingSegments { get; set; } = 5;

    /// <summary>
    /// 半截识别结果也直接生效（不等成句）。关掉就是原来的「等静音结句」行为。
    /// 开着延迟低一大截，代价是同一句偶尔会先被半截结算一次（冷却会挡住）。
    /// </summary>
    public static bool FastTrigger { get; set; } = true;

    /// <summary>听不到声音后保持不淡出的时间（毫秒），默认 1500。</summary>
    public static int RingHoldMs { get; set; } = 1500;

    /// <summary>麦克风测试窗里「检验触发词」开关：开着时每条识别结果前标 ✓/✗。</summary>
    public static bool ProbeCheckTrigger { get; set; } = true;

    /// <summary>保持结束后淡出到几乎透明的时间（毫秒），默认 500。</summary>
    public static int RingFadeMs { get; set; } = 500;

    public static void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                ApplyDefaults();
                Save();
                Log.Info($"首次运行，已生成配置：{FilePath}");
                return;
            }

            foreach (var raw in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                Values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
            }

            Enabled = Bool("enabled", true);
            MinSyllables = Int("minSyllables", 2, 2, 8);
            MinAmount = Int("minAmount", 1, 1, 20);
            MaxAmount = Int("maxAmount", 6, 1, 20);
            if (MaxAmount < MinAmount) MaxAmount = MinAmount;
            MinPeak = (float)Num("minPeak", 0.03, 0.001, 0.9);
            FullPeak = (float)Num("fullPeak", 0.45, 0.01, 1.0);
            if (FullPeak <= MinPeak) FullPeak = MinPeak + 0.05f;
            TriggerThreshold = (float)Num("triggerThreshold", 0.30, 0.0, 0.95);
            CooldownMs = Int("cooldownMs", 1200, 0, 10000);
            RepeatBonus = Bool("repeatBonus", true);
            MaxRepeatBonus = Int("maxRepeatBonus", 3, 0, 10);
            AllowMultiplayer = Bool("allowMultiplayer", false);
            ShowBubble = Bool("showBubble", true);
            ShowRing = Bool("showRing", true);
            ShowVfx = Bool("showVfx", true);
            FeatherThreshold = (float)Num("featherThreshold", 0.75, 0.0, 1.0);
            RingSizePx = Int("ringSize", 300, 120, 700);
            RingDirectionDeg = Int("ringDirection", 180, 0, 359);
            RingArcDeg = Int("ringArc", 60, 15, 180);
            RingSegments = Int("ringSegments", 5, 4, 6);
            RingHoldMs = Int("ringHoldMs", 1500, 0, 5000);
            RingFadeMs = Int("ringFadeMs", 500, 50, 3000);
            FastTrigger = Bool("fastTrigger", true);
            ProbeCheckTrigger = Bool("probeCheckTrigger", true);

            Log.Info($"配置：{(Enabled ? "开" : "关")} 层数 {MinAmount}~{MaxAmount} " +
                     $"音量门槛 {MinPeak:0.000}~满格 {FullPeak:0.000} 触发门槛 {TriggerThreshold * 100f:0}% 冷却 {CooldownMs}ms 重复加成 {(RepeatBonus ? "开" : "关")} " +
                     $"气泡 {(ShowBubble ? "开" : "关")} 环 {(ShowRing ? "开" : "关")} 特效 {(ShowVfx ? "开" : "关")} 羽毛阈值 {FeatherThreshold:0.00} " +
                     $"弧 {RingSizePx}px {RingDirectionDeg}° 张角 {RingArcDeg}° {RingSegments}段 保持 {RingHoldMs}ms 淡出 {RingFadeMs}ms 半截生效 {(FastTrigger ? "开" : "关")}");
        }
        catch (Exception ex)
        {
            Log.Warn($"读配置失败，按默认值跑：{ex.Message}");
            ApplyDefaults();
        }
    }

    public static void Save()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 咔咔仪式 配置。改完重启游戏生效。");
            sb.AppendLine("enabled=" + (Enabled ? "true" : "false"));
            sb.AppendLine("minSyllables=" + MinSyllables.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("minAmount=" + MinAmount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("maxAmount=" + MaxAmount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("minPeak=" + MinPeak.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("fullPeak=" + FullPeak.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("triggerThreshold=" + TriggerThreshold.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("cooldownMs=" + CooldownMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("repeatBonus=" + (RepeatBonus ? "true" : "false"));
            sb.AppendLine("maxRepeatBonus=" + MaxRepeatBonus.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("allowMultiplayer=" + (AllowMultiplayer ? "true" : "false"));
            sb.AppendLine("showBubble=" + (ShowBubble ? "true" : "false"));
            sb.AppendLine("showRing=" + (ShowRing ? "true" : "false"));
            sb.AppendLine("showVfx=" + (ShowVfx ? "true" : "false"));
            sb.AppendLine("featherThreshold=" + FeatherThreshold.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("ringSize=" + RingSizePx.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ringDirection=" + RingDirectionDeg.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ringArc=" + RingArcDeg.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ringSegments=" + RingSegments.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ringHoldMs=" + RingHoldMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ringFadeMs=" + RingFadeMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("fastTrigger=" + (FastTrigger ? "true" : "false"));
            sb.AppendLine("probeCheckTrigger=" + (ProbeCheckTrigger ? "true" : "false"));
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Log.Warn($"写配置失败：{ex.Message}");
        }
    }

    private static void ApplyDefaults()
    {
        Enabled = true;
        MinSyllables = 2;
        MinAmount = 1;
        MaxAmount = 6;
        MinPeak = 0.03f;
        FullPeak = 0.45f;
        TriggerThreshold = 0.30f;
        CooldownMs = 1200;
        RepeatBonus = true;
        MaxRepeatBonus = 3;
        AllowMultiplayer = false;
        ShowBubble = true;
        ShowRing = true;
        ShowVfx = true;
        FeatherThreshold = 0.75f;
        RingSizePx = 300;
        RingDirectionDeg = 180;
        RingArcDeg = 60;
        RingSegments = 5;
        RingHoldMs = 1500;
        RingFadeMs = 500;
        FastTrigger = true;
        ProbeCheckTrigger = true;
    }

    private static bool Bool(string key, bool fallback) =>
        Values.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;

    private static int Int(string key, int fallback, int min, int max) =>
        Values.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, min, max)
            : fallback;

    private static double Num(string key, double fallback, double min, double max) =>
        Values.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? Math.Clamp(n, min, max)
            : fallback;
}
