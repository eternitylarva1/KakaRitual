using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using VoiceCore;

namespace KakaRitual;

/// <summary>
/// 主功能：听到「咔咔」（同音、任意声调、连喊也算）就给本地玩家加仪式。
/// 层数由这一句的音量决定：越大声越多，喊多几声再给点加成。
/// </summary>
internal static class KakaService
{
    private const string Owner = "KakaRitual";

    private static double _lastAppliedMs = -100000;
    private static int _appliedCount;
    private static int _totalRitual;

    public static void Attach()
    {
        // 这些词进识别语法：小词表让 Vosk 又快又准，不会把「咔咔」听成别的。
        VoiceApi.RegisterWords(Owner, Words());
        VoiceApi.Utterance += OnUtterance;

        Log.Info($"已挂到语音前置 {VoiceApi.Version}；听到「咔咔」就给仪式（前置就绪={VoiceApi.Ready}）");
    }

    private static IEnumerable<string> Words()
    {
        // 单字也登记：连喊「咔咔咔」时 Vosk 更容易逐字吐出来。
        yield return "咔咔";
        yield return "卡卡";
        yield return "咔";
        yield return "卡";
    }

    private static void OnUtterance(VoiceUtterance utterance)
    {
        if (!KakaConfig.Enabled) return;

        var count = Phrases.CountSyllable(utterance.Text, "ka");
        if (count < KakaConfig.MinSyllables) return;

        // 半截结果默认也动手（FastTrigger）：成句要等静音 650ms，半截结果往往 200~400ms 就来了，
        // 差别就是「喊完立刻有反应」和「喊完等一下才有反应」。
        // 风险是同一句可能先被半截处理、成句再来一次 —— 现成的冷却（默认 1200ms）已经把它挡住。
        var isPartial = !utterance.IsFinal;
        if (isPartial && !KakaConfig.FastTrigger) return;
        // 半截结果不判「太小声」：这时音量还没测满，弹「咔…」只会让人以为阈值坏了。
        if (isPartial && utterance.Peak < KakaConfig.MinPeak) return;

        // 用 Environment 的时钟而不是 Godot.Time：冷却只需要单调毫秒，这样静态探针也能跑这条逻辑。
        var now = (double)Environment.TickCount64;
        var since = now - _lastAppliedMs;
        if (since < KakaConfig.CooldownMs)
        {
            Log.Info($"咔咔（冷却中，还差 {KakaConfig.CooldownMs - since:0}ms）");
            return;
        }

        // 音量统一成 0~100% 的归一化值（MinPeak 为 0%，FullPeak 为 100%）。
        var unit = VolumeScale.Normalize(utterance.Peak, KakaConfig.MinPeak, KakaConfig.FullPeak);

        if (!TryComputeAmount(unit, count, out var amount))
        {
            Log.Info($"听到「{utterance.Text}」但音量 {unit * 100f:0}% 低于触发门槛 {KakaConfig.TriggerThreshold * 100f:0}%（峰值 {utterance.Peak:0.000}），不触发");
            KakaFeedback.SayLocal("咔…", 1.2, VfxColor.White);
            return;
        }

        if (!TryApply(amount, unit, out var why))
        {
            Log.Warn($"咔咔！但仪式没加上：{why}");
            return;
        }

        _lastAppliedMs = now;
        _appliedCount++;
        _totalRitual += amount;

        Log.Info($"咔咔！{(isPartial ? "半截" : "成句")}音量 {unit * 100:0}%（峰值 {utterance.Peak:0.000}，本句 {utterance.Seconds:0.00}s）" +
                 (utterance.LagMs >= 0 ? $"，说完到成句 {utterance.LagMs:0}ms" : "") +
                 $"，ka×{count} → 仪式 +{amount}（本局第 {_appliedCount} 次，累计 +{_totalRitual}）");

        // 注意：反馈改为玩家对话气泡 + 脚下法阵 + 大音量羽毛，不再用屏幕顶部大字。
    }

    /// <summary>
    /// 按归一化音量（0~1）与「ka」次数算这一声的仪式层数。
    /// 低于 TriggerThreshold 不触发；从门槛到 100% 线性递增到 MaxAmount；
    /// 连喊加成计入后，硬上限 = MaxAmount +（开启重复加成时）MaxRepeatBonus。
    /// </summary>
    public static bool TryComputeAmount(float unit, int kaCount, out int amount)
    {
        amount = 0;

        var threshold = Math.Clamp(KakaConfig.TriggerThreshold, 0.0f, 0.95f);
        if (unit < threshold) return false;

        var span = Math.Max(0.0001f, 1.0f - threshold);
        var t = Math.Clamp((unit - threshold) / span, 0.0f, 1.0f);
        var baseAmount = KakaConfig.MinAmount +
                         (int)Math.Round(t * (KakaConfig.MaxAmount - KakaConfig.MinAmount));

        var bonus = 0;
        if (KakaConfig.RepeatBonus)
            bonus = Math.Clamp((kaCount - KakaConfig.MinSyllables) / 2, 0, KakaConfig.MaxRepeatBonus);

        var max = KakaConfig.MaxAmount + (KakaConfig.RepeatBonus ? KakaConfig.MaxRepeatBonus : 0);
        amount = Math.Clamp(Math.Max(1, baseAmount + bonus), 1, max);
        return true;
    }

    /// <summary>把仪式加到本地玩家的角色身上。返回 false 时 <paramref name="why"/> 是给玩家看的原因。</summary>
    private static bool TryApply(int amount, double volumeUnit, out string why)
    {
        why = "";

        var manager = CombatManager.Instance;
        if (manager == null || !manager.IsInProgress)
        {
            why = "不在战斗里";
            return false;
        }

        var state = manager.DebugOnlyGetState();
        if (state == null)
        {
            why = "拿不到战斗状态";
            return false;
        }

        if (!KakaConfig.AllowMultiplayer && state.Players.Count > 1)
        {
            why = "多人局暂不生效";
            return false;
        }

        Player? player = null;
        try
        {
            player = LocalContext.GetMe(state);
        }
        catch (Exception ex)
        {
            Log.Warn($"取本地玩家失败：{ex.Message}");
        }

        player ??= state.Players.Count == 1 ? state.Players[0] : null;

        var creature = player?.Creature;
        if (creature == null || !creature.IsAlive)
        {
            why = "没有可加的角色";
            return false;
        }

        // 到账反馈：玩家气泡 + 脚下法阵 + 大音量羽毛（失败只记日志，不影响加层）。
        KakaFeedback.OnRitualApplied(creature, (float)volumeUnit, amount);

        // 施加要 await（会播动画），这里丢出去跑，异常在方法里自己接住。
        _ = ApplyAsync(creature, amount);
        return true;
    }

    private static async Task ApplyAsync(Creature creature, int amount)
    {
        try
        {
            await PowerCmd.Apply<RitualPower>(new BlockingPlayerChoiceContext(), creature, amount, creature, null);

            var total = creature.Powers.OfType<RitualPower>().FirstOrDefault()?.Amount ?? 0;
            Log.Info($"仪式 +{amount} 已施加（角色当前仪式 {total}）");
        }
        catch (Exception ex)
        {
            Log.Error($"施加仪式失败：{ex}");
        }
    }
}
