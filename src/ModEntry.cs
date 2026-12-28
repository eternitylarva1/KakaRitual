using System;
using System.IO;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Modding;

namespace KakaRitual;

/// <summary>模组入口：读配置，然后把自己挂到语音前置的接口上。</summary>
[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string Id = "KakaRitual";

    public static string ModDirectory { get; private set; } = AppContext.BaseDirectory;

    public static void Initialize()
    {
        Log.Init();
        Log.Info("咔咔仪式 初始化…");

        ModDirectory = ResolveModDirectory();
        Log.Info($"模组目录：{ModDirectory}");

        KakaConfig.Load();

        // 延迟到首帧再注册 BaseLib 配置页：确保 BaseLib（若有）已经加载完，不依赖 mod 加载顺序。
        try
        {
            Godot.Callable.From(KakaConfigBootstrap.TryRegister).CallDeferred();
        }
        catch (Exception ex)
        {
            Log.Warn($"配置面板注册延迟调用失败（不影响功能）：{ex.Message}");
        }

        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Log.Error("未处理异常：" + e.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (_, e) =>
                Log.Error("未观察的任务异常：" + e.Exception);
        }
        catch
        {
            // 钩子挂不上不影响主流程
        }

        try
        {
            KakaService.Attach();
            KakaFeedback.Install();
        }
        catch (Exception ex)
        {
            Log.Error($"挂到语音前置失败（VoiceCore 没装或版本太旧？）：{ex}");
        }
    }

    private static string ResolveModDirectory()
    {
        var assemblyDir = Path.GetDirectoryName(typeof(ModEntry).Assembly.Location);
        if (!string.IsNullOrEmpty(assemblyDir) && Directory.Exists(assemblyDir)) return assemblyDir;

        var processDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(processDir))
        {
            var candidate = Path.Combine(processDir, "mods", Id);
            if (Directory.Exists(candidate)) return candidate;
        }

        return AppContext.BaseDirectory;
    }
}
