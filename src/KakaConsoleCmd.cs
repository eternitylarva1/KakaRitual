using System;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Entities.Players;
using VoiceCore;

namespace KakaRitual;

/// <summary>调试控制台：kaka probe / kaka state / kaka fake &lt;文本&gt; [final|partial] [peak]。</summary>
public sealed class KakaConsoleCmd : AbstractConsoleCmd
{
    public override string CmdName => "kaka";
    public override string Args => "probe | state | fake <text> [final|partial] [peak] | gate";
    public override string Description => "咔咔仪式调试（测试窗、战斗门槛、模拟识别）";
    public override bool IsNetworked => false;

    public override CmdResult Process(Player? issuingPlayer, string[] args)
    {
        try
        {
            if (args.Length == 0) return new CmdResult(true, "kaka probe | state | gate | fake <text> [final|partial] [peak]");
            switch (args[0].ToLowerInvariant())
            {
                case "probe":
                    KakaMicProbe.Open();
                    return new CmdResult(true, "麦克风测试窗已打开");
                case "state":
                case "gate":
                {
                    var manager = CombatManager.Instance;
                    var st = manager?.DebugOnlyGetState();
                    var gate = KakaService.CanTriggerInCombat(out var why);
                    var line = $"在战斗={manager?.IsInProgress ?? false} 回合={(st?.RoundNumber ?? -1)} 当前方={(st?.CurrentSide.ToString() ?? "-")} 门槛={(gate ? "可触发" : why)}";
                    Log.Info("[Console] " + line);
                    return new CmdResult(true, line);
                }
                case "fake":
                {
                    if (args.Length < 2) return new CmdResult(false, "用法：kaka fake <text> [final|partial] [peak]");
                    var text = args[1];
                    var isFinal = true;
                    var peak = 0.5f;
                    if (args.Length >= 3) isFinal = !args[2].StartsWith("partial", StringComparison.OrdinalIgnoreCase);
                    if (args.Length >= 4) float.TryParse(args[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out peak);
                    VoiceApi.SimulateUtterance(text, isFinal, peak);
                    return new CmdResult(true, $"已模拟{ (isFinal ? "成句" : "半截") }「{text}」 peak={peak:0.00}");
                }
                default:
                    return new CmdResult(false, "未知子命令：" + args[0]);
            }
        }
        catch (Exception ex)
        {
            return new CmdResult(false, "kaka 命令异常：" + ex.Message);
        }
    }
}
