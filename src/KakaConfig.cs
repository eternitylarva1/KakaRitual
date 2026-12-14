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

    /// <summary>两次生效之间的最小间隔（毫秒）。</summary>
    public static int CooldownMs { get; set; } = 1200;

    /// <summary>多喊几声（咔咔咔…）额外加成。</summary>
    public static bool RepeatBonus { get; set; } = true;

    /// <summary>重复加成上限（层）。</summary>
    public static int MaxRepeatBonus { get; set; } = 3;

    /// <summary>多人局也生效（默认关：只在本地加，容易和其它端不同步）。</summary>
    public static bool AllowMultiplayer { get; set; }

    /// <summary>屏幕上给一句反馈。</summary>
    public static bool ShowToast { get; set; } = true;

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
            CooldownMs = Int("cooldownMs", 1200, 0, 10000);
            RepeatBonus = Bool("repeatBonus", true);
            MaxRepeatBonus = Int("maxRepeatBonus", 3, 0, 10);
            AllowMultiplayer = Bool("allowMultiplayer", false);
            ShowToast = Bool("showToast", true);

            Log.Info($"配置：{(Enabled ? "开" : "关")} 层数 {MinAmount}~{MaxAmount} " +
                     $"音量门槛 {MinPeak:0.000}~满格 {FullPeak:0.000} 冷却 {CooldownMs}ms 重复加成 {(RepeatBonus ? "开" : "关")}");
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
            sb.AppendLine("cooldownMs=" + CooldownMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("repeatBonus=" + (RepeatBonus ? "true" : "false"));
            sb.AppendLine("maxRepeatBonus=" + MaxRepeatBonus.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("allowMultiplayer=" + (AllowMultiplayer ? "true" : "false"));
            sb.AppendLine("showToast=" + (ShowToast ? "true" : "false"));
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
        CooldownMs = 1200;
        RepeatBonus = true;
        MaxRepeatBonus = 3;
        AllowMultiplayer = false;
        ShowToast = true;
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
