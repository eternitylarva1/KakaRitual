# 咔咔仪式 KakaRitual

对着麦克风**大声喊「咔咔」**，获得仪式。喊得越响，仪式层数越多。

- 「咔咔 / 卡卡 / 咖咖 / kaka」都算，**声调随意**（按拼音认，不看字形）。
- 层数：音量从门槛到满格线性映射到 `minAmount ~ maxAmount`（默认 1~6 层）。
- 连喊多声有加成：每多两声 +1 层，最多 +3（可关）。
- 仪式（`RitualPower`）每回合结束给你等量力量 —— 喊得越响，滚得越快。
- 只在战斗中生效；多人局默认不生效（各端不同步）。

## 依赖

必须先装**语音前置 VoiceCore**（同目录 `..\VoiceCore`）。manifest 里已声明依赖，缺前置时游戏不会加载本 mod。

## 装法

```
mods\VoiceCore\      ← 前置（dll + models + 原生库 + pinyin.tsv）
mods\KakaRitual\     ← 本 mod（KakaRitual.dll + KakaRitual.json）
```

## 配置（%APPDATA%\SlayTheSpire2\KakaRitual\config.ini）

| 键 | 默认 | 说明 |
|---|---|---|
| `enabled` | true | 总开关 |
| `minSyllables` | 2 | 念到几次「ka」才算（2 = 咔咔） |
| `minAmount` | 1 | 最小层数（刚过门槛） |
| `maxAmount` | 6 | 最大层数（全力喊） |
| `minPeak` | 0.03 | 低于这个峰值算太小声，不生效 |
| `fullPeak` | 0.45 | 到这个峰值算满格 |
| `cooldownMs` | 1200 | 两次生效的最小间隔 |
| `repeatBonus` | true | 连喊加成 |
| `maxRepeatBonus` | 3 | 连喊加成上限 |
| `allowMultiplayer` | false | 多人局也生效 |
| `showToast` | true | 屏幕上给反馈 |

改完重启游戏生效。

## 日志

`%APPDATA%\SlayTheSpire2\logs\KakaRitual.log`，关键行：

```
咔咔！音量 62%（峰值 0.280，本句 0.85s），ka×2 → 仪式 +4（本局第 1 次，累计 +4）
仪式 +4 已施加（角色当前仪式 4）
```

## 调音量门槛

第一次用先看 `VoiceCore.log` 里的 `麦克风诊断：… 峰值 0.xxx 底噪 0.xxx 阈值 0.xxx`：

- 正常说话峰值大概 0.05~0.2，喊起来 0.3~0.8（跟麦克风增益强相关）。
- 如果喊破嗓子也只有 0.1，把 `fullPeak` 调到 0.12；如果轻轻一哼就 0.5，把 `minPeak` 提到 0.15。
