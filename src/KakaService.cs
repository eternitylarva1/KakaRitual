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

    private static bool _attached, _probe, _listening, _syncFailed;
    internal static bool IsCombatListening => _listening && !_syncFailed;
    /// <summary>一次判定的结果（测试窗与实战共用）。</summary>
    public readonly record struct VoiceEval(bool Accepted, int Amount, float Unit, int Syllables, string Reason, bool IsPartial);


    public static void Attach()
    {
        if (_attached) return;
        if (Godot.Engine.GetMainLoop() is not Godot.SceneTree tree)
            throw new InvalidOperationException("语音订阅需要游戏场景树");
        // Register once: altering shared grammar at every turn boundary can
        // rebuild VoiceCore's recognizer while another mod is using it.
        VoiceApi.RegisterWords(Owner, Words());
        tree.ProcessFrame += Sync;
        _attached = true;
        Sync();
    }

    internal static void SetProbe(bool active)
    {
        _probe = active;
        Sync();
    }

    private static void Sync()
    {
        try
        {
            var manager = CombatManager.Instance;
            var state = manager is { IsInProgress: true, IsOverOrEnding: false } ? manager.DebugOnlyGetState() : null;
            if (!ReferenceEquals(state, _trackedCombat))
            {
                _combatGen++;
                _trackedCombat = state;
                _firstTurnStartMs = -1;
                _applying = _firedThisCombat = false;
                _lastAppliedMs = -100000;
            }
            bool live = !_probe && KakaConfig.Enabled && state != null && !_firedThisCombat &&
                (state.Players.Count == 1 || KakaConfig.AllowMultiplayer) &&
                state.RoundNumber == 1 && state.CurrentSide == CombatSide.Player &&
                (LocalContext.GetMe(state) ?? (state.Players.Count == 1 ? state.Players[0] : null))?.PlayerCombatState
                    is { TurnNumber: 1, Phase: PlayerTurnPhase.Play };
            if (!live) _firstTurnStartMs = -1;
            else if (_firstTurnStartMs < 0) _firstTurnStartMs = System.Environment.TickCount64;
            if (live != _listening)
            {
                if (live) VoiceApi.Utterance += OnUtterance;
                else VoiceApi.Utterance -= OnUtterance;
                _listening = live;
                Log.Info($"实战语音订阅={live} 代际={_combatGen} 回合={state?.RoundNumber} 阵营={state?.CurrentSide}");
            }
            _syncFailed = false;
        }
        catch (Exception ex)
        {
            if (!_syncFailed) Log.Warn("同步检测窗口失败：" + ex);
            _syncFailed = true;
        }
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
        Sync();
        if (_syncFailed || !_listening || _probe || _applying || !CanTriggerInCombat(out _)) return;
        if (utterance.SpeakStartMs < _firstTurnStartMs || utterance.SpeakStartMs <= 0) return;

        if (!EvaluateVoice(utterance, out var eval))
        {
            Log.Info($"听到「{utterance.Text}」但不触发：{eval.Reason}");
            // 只有成句且音量确实低于门槛时才回一句「咔…」，半截不打扰。
            if (utterance.IsFinal && eval.Reason.StartsWith("音量", StringComparison.Ordinal))
                KakaFeedback.SayLocal("咔…", 1.2, VfxColor.White);
            return;
        }

        _applying = true;
        _ = ApplyAndReportAsync(utterance, eval, _trackedCombat!, _combatGen);
    }

    private static async Task ApplyAndReportAsync(VoiceUtterance utterance, VoiceEval eval, CombatState state, int generation)
    {
        try
        {
            var player = LocalContext.GetMe(state) ?? (state.Players.Count == 1 ? state.Players[0] : null);
            if (player?.Creature is not { IsAlive: true } creature) return;
            int before = creature.Powers.OfType<RitualPower>().Sum(p => p.Amount);
            var applied = await PowerCmd.Apply<RitualPower>(new BlockingPlayerChoiceContext(), creature, eval.Amount, creature, null);
            var manager = CombatManager.Instance;
            if (generation != _combatGen || !ReferenceEquals(state, _trackedCombat) ||
                manager is not { IsInProgress: true, IsOverOrEnding: false } || !ReferenceEquals(state, manager.DebugOnlyGetState()) ||
                !ReferenceEquals(player.Creature, creature)) return;
            int added = creature.Powers.OfType<RitualPower>().Sum(p => p.Amount) - before;
            if (applied == null || added <= 0)
            {
                Log.Warn("仪式没有实际增加，首回合内可重试");
                return;
            }
            _firedThisCombat = true;
            _lastAppliedMs = System.Environment.TickCount64;
            _appliedCount++;
            _totalRitual += added;
            Sync();
            Log.Info($"仪式实际 +{added}，请求 +{eval.Amount}，识别延迟 {utterance.LagMs}ms");
            if (!_probe) KakaFeedback.OnRitualApplied(creature, eval.Unit, added);
        }
        catch (Exception ex) { Log.Error("仪式处理异常：" + ex); }
        finally { if (generation == _combatGen) _applying = false; }
    }

    public static bool EvaluateVoiceOnly(VoiceUtterance utterance, out VoiceEval eval) => Evaluate(utterance, out eval, true);
    public static bool EvaluateVoice(VoiceUtterance utterance, out VoiceEval eval) => Evaluate(utterance, out eval, false);
    private static bool Evaluate(VoiceUtterance utterance, out VoiceEval eval, bool preview)
    {
        eval = new VoiceEval(false, 0, 0, 0, "", !utterance.IsFinal);
        if (!preview && !KakaConfig.Enabled)
        {
            eval = eval with { Reason = "已关闭" };
            return false;
        }

        // 明确登记的三种字形不依赖多音字表的首选读音；其余同音字仍用原词典。
        var heard = (utterance.Text ?? "").Replace("咔", "ka").Replace("卡", "ka").Replace("咖", "ka");
        var count = Phrases.CountSyllable(heard, "ka");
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
        if (!preview && since < KakaConfig.CooldownMs)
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

        if (_probe) { reason = "测试中，不施加仪式"; return false; }
        if (!KakaConfig.Enabled || manager.IsOverOrEnding || !ReferenceEquals(state, _trackedCombat))
        { reason = "实战监听未开启"; return false; }
        if (state.Players.Count > 1 && !KakaConfig.AllowMultiplayer) { reason = "多人局未开启"; return false; }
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
