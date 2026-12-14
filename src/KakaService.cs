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

        // 只在成句时动手：半截结果的音量还没测完，按它算层数会偏低。
        if (!utterance.IsFinal) return;

        var count = Phrases.CountSyllable(utterance.Text, "ka");
        if (count < KakaConfig.MinSyllables) return;

        // 用 Environment 的时钟而不是 Godot.Time：冷却只需要单调毫秒，这样静态探针也能跑这条逻辑。
        var now = (double)Environment.TickCount64;
        var since = now - _lastAppliedMs;
        if (since < KakaConfig.CooldownMs)
        {
            Log.Info($"咔咔（冷却中，还差 {KakaConfig.CooldownMs - since:0}ms）");
            return;
        }

        if (utterance.Peak < KakaConfig.MinPeak)
        {
            Log.Info($"听到「{utterance.Text}」但太小声（峰值 {utterance.Peak:0.000} < 门槛 {KakaConfig.MinPeak:0.000}），不算");
            if (KakaConfig.ShowToast) VoiceApi.Toast("咔…太小声了", 1.2f, ToastColor.Cream);
            return;
        }

        var unit = VolumeScale.Normalize(utterance.Peak, KakaConfig.MinPeak, KakaConfig.FullPeak);
        var amount = KakaConfig.MinAmount +
                     (int)Math.Round(unit * (KakaConfig.MaxAmount - KakaConfig.MinAmount));

        var bonus = 0;
        if (KakaConfig.RepeatBonus)
            bonus = Math.Clamp((count - KakaConfig.MinSyllables) / 2, 0, KakaConfig.MaxRepeatBonus);

        amount = Math.Max(1, amount + bonus);

        if (!TryApply(amount, out var why))
        {
            Log.Warn($"咔咔！但仪式没加上：{why}");
            if (KakaConfig.ShowToast) VoiceApi.Toast($"咔咔！{why}", 1.4f, ToastColor.Red);
            return;
        }

        _lastAppliedMs = now;
        _appliedCount++;
        _totalRitual += amount;

        Log.Info($"咔咔！音量 {unit * 100:0}%（峰值 {utterance.Peak:0.000}，本句 {utterance.Seconds:0.00}s），" +
                 $"ka×{count} → 仪式 +{amount}（本局第 {_appliedCount} 次，累计 +{_totalRitual}）");

        if (KakaConfig.ShowToast)
            VoiceApi.Toast($"咔咔！仪式 +{amount}（音量 {unit * 100:0}%）", 1.6f, ToastColor.Gold);
    }

    /// <summary>把仪式加到本地玩家的角色身上。返回 false 时 <paramref name="why"/> 是给玩家看的原因。</summary>
    private static bool TryApply(int amount, out string why)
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
