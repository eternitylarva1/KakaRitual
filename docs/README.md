# 咔咔仪式 KakaRitual

对着麦克风**大声喊「咔咔」**，获得仪式。喊得越响，仪式层数越多。

- 「咔咔 / 卡卡 / 咖咖 / kaka」都算，**声调随意**（按拼音认，不看字形）。
- 层数：归一化音量（`minPeak`→0%，`fullPeak`→100%）低于 `triggerThreshold`（默认 30%）不触发；从 30% 到 100% 线性递增到 `maxAmount`（默认 6 层）。
- 连喊多声有加成：每多两声 +1 层，最多 +3（可关）。
- 仪式（`RitualPower`）每回合结束给你等量力量 —— 喊得越响，滚得越快。
- 只在战斗中生效；多人局默认不生效（各端不同步）。
- 反馈（均可在配置或 BaseLib「模组配置」面板里调）：
  - 环绕玩家身体的一段音量弧（默认在正左方、竖向 60°）：分 4~6 段，每段按位置取不同颜色（靛紫→苍蓝→青→翠→金→绯红），当前音量从左端把弧点亮到对应位置；弧上有一个亮色菱形/刻度标出触发门槛的位置；平时透明度高几乎看不见，听到声音才变实，听不到后先保持约 1.5 秒再淡出（都可在设置里调）；弧外侧显示「62%」这样的实时音量百分比。
  - 方向、大小（直径 120~700px）、张角、分段数都能在设置面板/配置里改，改完立刻生效。
  - 设置面板里有「测试麦克风」按钮（照 VoiceWish 的测试窗搬来）：屏幕正中一块大面板，实时音量条/百分比/状态、上次成句延迟、正在听（半截）、听到过的（新的在上、标 ka 音节数与 ✓/✗）、自动校正采集率开关、回放麦克风开关、检验触发词开关；主菜单也能用。
  - 喊成功时用原版样式的玩家对话气泡说话（「咔咔！仪式 +N」），不再用屏幕顶部大字；太小声时气泡回「咔…」。
  - 到账时在角色脚下播 1 秒的「苍紫秘仪」法阵特效（冲击波 + 双圈刻度 + 六芒印 + 余烬/晶屑，纯着色器，无贴图）；小音量时自动压暗。
  - 音量达到 `featherThreshold`（默认 75%）时再飘一簇永恒羽毛（借原版遗物 eternal_feather 的贴图，上升、旋转、淡出）。

## 依赖

必须先装**语音前置 VoiceCore**（同目录 `..\VoiceCore`）。manifest 里已声明依赖，缺前置时游戏不会加载本 mod。

## 装法

```
mods\VoiceCore\      ← 前置（dll + models + 原生库 + pinyin.tsv）
mods\KakaRitual\     ← 本 mod（KakaRitual.dll + KakaRitual.json + shaders\kaka_ritual_sigil.gdshader + shaders\kaka_ritual_ring.gdshader）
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
| `triggerThreshold` | 0.30 | 触发门槛（归一化音量 0~1）：低于它不触发 |
| `cooldownMs` | 1200 | 两次生效的最小间隔 |
| `repeatBonus` | true | 连喊加成 |
| `maxRepeatBonus` | 3 | 连喊加成上限 |
| `allowMultiplayer` | false | 多人局也生效 |
| `showBubble` | true | 用玩家对话气泡反馈（替代顶部文字） |
| `showRing` | true | 战斗里脚下的常驻音量环（默认几乎透明） |
| `showVfx` | true | 仪式到账时播脚下法阵特效 |
| `featherThreshold` | 0.75 | 归一化音量达到这个值飘永恒羽毛；0 = 关闭羽毛 |
| `ringSize` | 300 | 音量弧所在圆的直径（像素，120~700） |
| `ringDirection` | 180 | 弧中心方向（度）：0=右 90=上 180=左 270=下 |
| `ringArc` | 60 | 弧张角（度，15~180） |
| `ringSegments` | 5 | 弧分段数（4~6，每段一种颜色） |
| `ringHoldMs` | 1500 | 听不到声音后保持不淡出的时间（毫秒） |
| `ringFadeMs` | 500 | 保持结束后淡出的时间（毫秒） |

直接改 config.ini 要重启游戏生效；装了 BaseLib 的话，游戏「模组配置」面板里有 KakaRitual 的选项页（反馈开关、音量弧大小/方向/张角/分段、羽毛阈值、层数、音量门槛、冷却等，带滑条），在面板里改完立即生效并写回 config.ini。没装 BaseLib 时只用 config.ini 即可。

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
