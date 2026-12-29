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
/// 每场战斗仅首回合可触发一次；触发成功前识别失败可重试，迟到结果作废。
/// </summary>
internal static class KakaService
{
    private const string Owner = "KakaRitual";

    private static double _lastAppliedMs = -100000;
    private static int _appliedCount;
    private static int _totalRitual;

    // 战斗状态跟踪：每场战斗首回合只能成功一次。
    private static CombatState? _trackedCombat;
    private static bool _firedThisCombat;
    private static double _firstTurnStartMs = -1;

    /// <summary>一次判定的结果（测试窗与实战共用）。</summary>
    public readonly record struct VoiceEval(bool Accepted, int Amount, float Unit, int Syllables, string Reason, bool IsPartial);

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
        yield return "咖咖";
        yield return "咔";
        yield return "卡";
        yield return "咖";
    }

    private static void OnUtterance(VoiceUtterance utterance)
    {
        if (!KakaConfig.Enabled) return;

        // 迟到结果：成句的语音结束时间早于本场首回合开始（属于上一回合/上一场），作废。
        if (utterance.IsFinal && utterance.LagMs >= 0 && _firstTurnStartMs > 0)
        {
            var speechEnd = Environment.TickCount64 - utterance.LagMs;
            if (speechEnd < _firstTurnStartMs - 200)
            {
                Log.Info($"迟到识别结果作废：成句延迟 {utterance.LagMs:0}ms，语音结束于本场首回合之前");
                return;
            }
        }

        if (!EvaluateVoice(utterance, out var eval))
        {
            Log.Info($"听到「{utterance.Text}」但不触发：{eval.Reason}");
            // 只有成句且音量确实低于门槛时才回一句「咔…」，半截不打扰。
            if (utterance.IsFinal && eval.Reason.StartsWith("音量", StringComparison.Ordinal))
                KakaFeedback.SayLocal("咔…", 1.2, VfxColor.White);
            return;
        }

        if (!CanTriggerInCombat(out var why))
        {
            Log.Info($"听到「{utterance.Text}」但本场不触发：{why}");
            return;
        }

        if (!TryApply(eval.Amount, eval.Unit, out var applyWhy))
        {
            Log.Warn($"咔咔！但仪式没加上：{applyWhy}");
            return;
        }

        _firedThisCombat = true;
        _lastAppliedMs = Environment.TickCount64;
        _appliedCount++;
        _totalRitual += eval.Amount;

        Log.Info($"咔咔！{(eval.IsPartial ? "半截" : "成句")}音量 {eval.Unit * 100:0}%（本句 {utterance.Seconds:0.00}s）" +
                 (utterance.LagMs >= 0 ? $"，说完到成句 {utterance.LagMs:0}ms" : "") +
                 $"，ka×{eval.Syllables} → 仪式 +{eval.Amount}（本场第 1 次，本局第 {_appliedCount} 次，累计 +{_totalRitual}）");
    }

    /// <summary>
    /// 纯语音判定（不看战斗状态）：开关、ka 音节数、半截策略、冷却、音量门槛与层数。
    /// 测试窗和实战都走这一份，保证「预计仪式层数」与实战一致。
    /// </summary>
    public static bool EvaluateVoice(VoiceUtterance utterance, out VoiceEval eval)
    {
        eval = new VoiceEval(false, 0, 0, 0, "", !utterance.IsFinal);
        if (!KakaConfig.Enabled)
        {
            eval = eval with { Reason = "已关闭" };
            return false;
        }

        var count = Phrases.CountSyllable(utterance.Text, "ka");
        if (count < KakaConfig.MinSyllables)
        {
            eval = eval with { Syllables = count, Reason = $"ka 音节不足（{count}<{KakaConfig.MinSyllables}）" };
            return false;
        }

        var isPartial = !utterance.IsFinal;
        if (isPartial && !KakaConfig.FastTrigger)
        {
            eval = eval with { Syllables = count, Reason = "半截结果未启用" };
            return false;
        }
        if (isPartial && utterance.Peak < KakaConfig.MinPeak)
        {
            eval = eval with { Syllables = count, Reason = "半截结果音量太小" };
            return false;
        }

        var now = (double)Environment.TickCount64;
        var since = now - _lastAppliedMs;
        if (since < KakaConfig.CooldownMs)
        {
            eval = eval with { Syllables = count, Reason = $"冷却中（还差 {KakaConfig.CooldownMs - since:0}ms）" };
            return false;
        }

        // 音量统一成 0~100% 的归一化值（MinPeak 为 0%，FullPeak 为 100%）。
        var unit = VolumeScale.Normalize(utterance.Peak, KakaConfig.MinPeak, KakaConfig.FullPeak);
        if (!TryComputeAmount(unit, count, out var amount))
        {
            eval = eval with
            {
                Syllables = count,
                Unit = unit,
                Reason = $"音量 {unit * 100f:0}% 低于触发门槛 {KakaConfig.TriggerThreshold * 100f:0}%"
            };
            return false;
        }

        eval = new VoiceEval(true, amount, unit, count, "", isPartial);
        return true;
    }

    /// <summary>战斗门槛：必须在战斗中、玩家第一回合可出牌阶段、本场尚未成功触发。</summary>
    public static bool CanTriggerInCombat(out string reason)
    {
        reason = "";

        var manager = CombatManager.Instance;
        if (manager == null || !manager.IsInProgress)
        {
            reason = "不在战斗里";
            return false;
        }

        var state = manager.DebugOnlyGetState();
        if (state == null)
        {
            reason = "拿不到战斗状态";
            return false;
        }

        if (!ReferenceEquals(state, _trackedCombat))
        {
            _trackedCombat = state;
            _firedThisCombat = false;
            _firstTurnStartMs = -1;
        }

        if (_firedThisCombat)
        {
            reason = "本场已触发过";
            return false;
        }

        if (state.RoundNumber != 1)
        {
            reason = $"仅第一回合可触发（当前第 {state.RoundNumber} 回合）";
            return false;
        }

        if (state.CurrentSide != CombatSide.Player)
        {
            reason = "当前不是玩家回合";
            return false;
        }

        Player? player = null;
        try { player = LocalContext.GetMe(state); }
        catch (Exception ex) { Log.Warn($"取本地玩家失败：{ex.Message}"); }
        player ??= state.Players.Count == 1 ? state.Players[0] : null;

        var pcs = player?.PlayerCombatState;
        if (pcs == null)
        {
            reason = "拿不到玩家战斗状态";
            return false;
        }
        if (pcs.TurnNumber != 1)
        {
            reason = $"不是玩家第一回合（当前第 {pcs.TurnNumber} 回合）";
            return false;
        }
        if (pcs.Phase != PlayerTurnPhase.Play)
        {
            reason = "不是可出牌阶段";
            return false;
        }

        if (_firstTurnStartMs < 0) _firstTurnStartMs = Environment.TickCount64;
        return true;
    }

    /// <summary>只读查询：当前战斗力门槛状态（测试窗用，不建立新状态）。</summary>
    public static string CombatGateText()
    {
        try
        {
            if (CanTriggerInCombat(out var reason)) return "首回合 · 可触发";
            return reason;
        }
        catch (Exception ex)
        {
            return "状态查询失败：" + ex.Message;
        }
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
        _ = ApplyAsync(creature, amount, state);
        return true;
    }

    private static async Task ApplyAsync(Creature creature, int amount, CombatState combatState)
    {
        try
        {
            await PowerCmd.Apply<RitualPower>(new BlockingPlayerChoiceContext(), creature, amount, creature, null);

            var total = creature.Powers.OfType<RitualPower>().FirstOrDefault()?.Amount ?? 0;
            Log.Info($"仪式 +{amount} 已施加（角色当前仪式 {total}）");
        }
        catch (Exception ex)
        {
            // 施加失败：允许本场重试（但同一句的迟到结果仍受回合状态限制）。
            if (ReferenceEquals(_trackedCombat, combatState)) _firedThisCombat = false;
            Log.Error($"施加仪式失败：{ex}");
        }
    }
}
