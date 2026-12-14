using System;
using System.IO;
using System.Text;

namespace KakaRitual;

/// <summary>极简文件日志：写入 %AppData%\SlayTheSpire2\logs\KakaRitual.log。</summary>
internal static class Log
{
    private static readonly object Lock = new();

    /// <summary>探针（没有 Godot 运行时）里关掉控制台输出，避免 GD.Print 的 AV 崩溃。</summary>
    private static readonly bool Console =
        Environment.GetEnvironmentVariable("VOICECORE_NO_GODOT") != "1";

    private static string? _path;

    public static void Init()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SlayTheSpire2", "logs");
            Directory.CreateDirectory(dir);
            _path = Path.Combine(dir, "KakaRitual.log");
            File.WriteAllText(_path, $"=== KakaRitual {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===\r\n", new UTF8Encoding(false));
        }
        catch
        {
            _path = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}";
        if (Console)
        {
            try { Godot.GD.Print("[KakaRitual] " + line); } catch { /* 无 Godot 环境时忽略 */ }
        }

        if (_path == null) return;
        lock (Lock)
        {
            try { File.AppendAllText(_path, line + "\r\n", new UTF8Encoding(false)); }
            catch { /* 日志失败不影响主流程 */ }
        }
    }
}
