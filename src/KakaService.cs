using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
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
/// 每场战斗仅首回合可触发一次；以真实战斗/回合生命周期为准，迟到结果（含半截）作废。
/// </summary>
internal static class KakaService
{
    private const string Owner = "KakaRitual";

    private static double _lastAppliedMs = -100000;
    private static int _appliedCount;
    private static int _totalRitual;

    // ── 真实战斗/回合生命周期 ──────────────────────────────
    // 每场战斗一个代际号；首回合开始时记下「首回合起始时刻」，成句/半截结果都带语音时间戳，
    // 语音结束早于首回合开始（或代际不匹配）就作废，不再依赖「第一次查询门槛」时补写时间。
    private static CombatState? _trackedCombat;
    private static int _combatGen;
    private static long _firstTurnStartMs = -1;      // 本场首回合开始（真实时钟）
    private static bool _firedThisCombat;
    private static bool _applying;
    private static long _applyStartedMs;

    /// <summary>一次判定的结果（测试窗与实战共用）。</summary>
    public readonly record struct VoiceEval(bool Accepted, int Amount, float Unit, int Syllables, string Reason, bool IsPartial);

    public static void Attach()
    {
        // 这些词进识别语法：小词表让 Vosk 又快又准，不会把「咔咔」听成别的。
        VoiceApi.RegisterWords(Owner, Words());
        VoiceApi.Utterance += OnUtterance;

        // 战斗/回合生命周期钩子：真实开始时间用于迟到判断。
        try
        {
            var harmony = new Harmony("KakaRitual");
            harmony.PatchAll(System.Reflection.Assembly.GetExecutingAssembly());
            Log.Info("战斗/回合生命周期补丁已安装（KakaService）");
        }
        catch (Exception ex)
        {
            Log.Warn("安装战斗生命周期补丁失败（将使用兜底状态同步）：" + ex.Message);
        }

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

    // ── 战斗生命周期钩子 ────────────────────────────────────

    [HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetUpCombat))]
    private static class CombatBeganPatch
    {
        private static void Prefix() => OnCombatBegan();
    }

    [HarmonyPatch(typeof(CombatManager), "StartTurn")]
    private static class TurnStartedPatch
    {
        private static void Prefix(object? turnState) => OnTurnStarted(turnState);
    }

    private static void OnCombatBegan()
    {
        _combatGen++;
        _trackedCombat = null;
        _firstTurnStartMs = -1;
        _firedThisCombat = false;
        _applying = false;
        Log.Info($"战斗开始（代际 {_combatGen}）：重置本场仪式状态");
    }

    private static void OnTurnStarted(object? turnState)
    {
        if (turnState == null) return;
        try
        {
            // CombatTurnState 是 internal：用反射取 State，避免直接依赖它的可见性。
            var prop = turnState.GetType().GetProperty("State",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var state = prop?.GetValue(turnState) as CombatState;
            if (state == null) return;
            if (!ReferenceEquals(state, _trackedCombat))
            {
                _trackedCombat = state;
                _firstTurnStartMs = -1;
                _firedThisCombat = false;
                _applying = false;
            }
            if (state.RoundNumber == 1 && state.CurrentSide == CombatSide.Player && _firstTurnStartMs < 0)
            {
                _firstTurnStartMs = System.Environment.TickCount64;
                Log.Info($"首回合开始（代际 {_combatGen}）：记录起始时刻 {_firstTurnStartMs}");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("OnTurnStarted 反射失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 语音结果是否属于「本场首回合」：成句与半截都带语音结束时间（SpeakEndMs，由 VoiceCore 在
    /// 说话结束/发句时打的时间戳）。若语音结束早于首回合开始，说明是跨回合/跨战斗迟到结果，作废。
    /// </summary>
    private static bool IsStaleForCurrentCombat(VoiceUtterance utterance, out string why)
    {
        why = "";
        if (_trackedCombat == null) return false;
        if (_firstTurnStartMs < 0) return false;
        var speakEnd = utterance.SpeakEndMs;
        if (speakEnd <= 0) return false;
        if (speakEnd < _firstTurnStartMs - 200)
        {
            why = $"迟到结果作废：语音结束于 {speakEnd}，本场首回合开始于 {_firstTurnStartMs}（早 {(double)(_firstTurnStartMs - speakEnd) / 1000.0:0.0}s）";
            return true;
        }
        return false;
    }

    private static void OnUtterance(VoiceUtterance utterance)
    {
        if (!KakaConfig.Enabled) return;

        // 先同步战斗状态（第一次见到这场战斗时建立代际/首回合时间），再做迟到判断。
        SyncCombatState();

        if (IsStaleForCurrentCombat(utterance, out var staleWhy))
        {
            Log.Info(staleWhy);
            return;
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

        // 并发保护：同一时刻只允许一个施加流程；进行中的再喊直接忽略。
        if (_applying)
        {
            Log.Info($"听到「{utterance.Text}」但仪式正在施加中，忽略重复触发");
            return;
        }
        _applying = true;
        _applyStartedMs = System.Environment.TickCount64;

        // 以实际施加结果为准：先 await 真正把仪式加到角色身上，成功后再记成功次数与反馈。
        _ = ApplyAndReportAsync(utterance, eval);
    }

    private static async Task ApplyAndReportAsync(VoiceUtterance utterance, VoiceEval eval)
    {
        var ok = false;
        string why = "";
        try
        {
            var manager = CombatManager.Instance;
            var state = manager?.DebugOnlyGetState();
            if (manager == null || !manager.IsInProgress || state == null)
            {
                why = "战斗已结束";
            }
            else if (!ReferenceEquals(state, _trackedCombat))
            {
                why = "战斗已切换（代际不匹配）";
            }
            else if (state.RoundNumber != 1 || state.CurrentSide != CombatSide.Player)
            {
                why = $"已不在首回合（当前第 {state.RoundNumber} 回合）";
            }
            else
            {
                var player = LocalContext.GetMe(state) ?? (state.Players.Count == 1 ? state.Players[0] : null);
                var creature = player?.Creature;
                if (creature == null || !creature.IsAlive)
                {
                    why = "没有可加的角色";
                }
                else
                {
                    await PowerCmd.Apply<RitualPower>(new BlockingPlayerChoiceContext(), creature, eval.Amount, creature, null);
                    var hasPower = creature.Powers.OfType<RitualPower>().Any();
                    if (hasPower)
                    {
                        ok = true;
                        var total = creature.Powers.OfType<RitualPower>().FirstOrDefault()?.Amount ?? 0;
                        Log.Info($"仪式 +{eval.Amount} 已实际施加（角色当前仪式 {total}）");
                    }
                    else
                    {
                        why = "施加后未检测到仪式能力";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            why = "施加异常：" + ex.Message;
            Log.Error($"施加仪式失败：{ex}");
        }
        finally
        {
            _applying = false;
        }

        if (!ok)
        {
            // 失败：允许在有效首回合内重试（本场标记保持 false）。
            Log.Warn($"咔咔！但仪式没加上：{why}（本场首回合仍可重试）");
            return;
        }

        _firedThisCombat = true;
        _lastAppliedMs = System.Environment.TickCount64;
        _appliedCount++;
        _totalRitual += eval.Amount;

        // 到账反馈：玩家气泡 + 脚下法阵 + 大音量羽毛。
        try
        {
            var state = CombatManager.Instance?.DebugOnlyGetState();
            var player = state != null ? (LocalContext.GetMe(state) ?? (state.Players.Count == 1 ? state.Players[0] : null)) : null;
            if (player?.Creature != null)
                KakaFeedback.OnRitualApplied(player.Creature, eval.Unit, eval.Amount);
        }
        catch (Exception ex)
        {
            Log.Warn("仪式反馈失败（不影响已加层数）：" + ex.Message);
        }

        Log.Info($"咔咔！{(eval.IsPartial ? "半截" : "成句")}音量 {eval.Unit * 100:0}%（本句 {utterance.Seconds:0.00}s）" +
                 (utterance.LagMs >= 0 ? $"，说完到成句 {utterance.LagMs:0}ms" : "") +
                 $"，ka×{eval.Syllables} → 仪式 +{eval.Amount}（本场第 1 次，本局第 {_appliedCount} 次，累计 +{_totalRitual}）");
    }

    /// <summary>用真实战斗状态同步代际与首回合起始时间（作为生命周期钩子的兜底）。</summary>
    private static void SyncCombatState()
    {
        try
        {
            var manager = CombatManager.Instance;
            if (manager == null || !manager.IsInProgress)
            {
                if (_trackedCombat != null)
                {
                    _trackedCombat = null;
                    _firstTurnStartMs = -1;
                    _firedThisCombat = false;
                }
                return;
            }
            var state = manager.DebugOnlyGetState();
            if (state == null) return;
            if (!ReferenceEquals(state, _trackedCombat))
            {
                _trackedCombat = state;
                _firstTurnStartMs = -1;
                _firedThisCombat = false;
                _combatGen++;
                Log.Info($"检测到新战斗状态（兜底代际 {_combatGen}）");
            }
            if (state.RoundNumber == 1 && state.CurrentSide == CombatSide.Player && _firstTurnStartMs < 0)
            {
                _firstTurnStartMs = System.Environment.TickCount64;
                Log.Info($"首回合开始（兜底记录）：{_firstTurnStartMs}");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("同步战斗状态失败：" + ex.Message);
        }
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

        var now = (double)System.Environment.TickCount64;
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

    /// <summary>测试窗专用：与实战相同的纯语音判定，但不碰实战冷却/触发状态，也不施加效果。</summary>
    public static bool EvaluateVoiceOnly(VoiceUtterance utterance, out VoiceEval eval)
    {
        var saved = _lastAppliedMs;
        _lastAppliedMs = -100000; // 测试窗不计入实战冷却，也不被实战冷却挡住
        try
        {
            return EvaluateVoice(utterance, out eval);
        }
        finally
        {
            _lastAppliedMs = saved;
        }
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
            _combatGen++;
        }

        if (_firedThisCombat)
        {
            reason = "本场已触发过";
            return false;
        }
        if (_applying)
        {
            reason = "仪式正在施加中";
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

        if (_firstTurnStartMs < 0) _firstTurnStartMs = System.Environment.TickCount64;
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

    /// <summary>调试用：当前代际/是否已触发/首回合起始时刻。</summary>
    public static string DebugState()
        => $"代际={_combatGen} 已触发={_firedThisCombat} 施加中={_applying} 首回合起始={_firstTurnStartMs} 本局次数={_appliedCount} 累计={_totalRitual}";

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
}
