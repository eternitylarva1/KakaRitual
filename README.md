# KakaRitual（咔咔仪式）

《杀戮尖塔 2》语音 mod：对着麦克风**大声喊「咔咔」**获得仪式，喊得越响层数越多。

依赖语音前置 **VoiceCore**（`dependencies` 已声明，缺前置不加载）。

- 详细说明与配置：`docs/README.md`
- 配置：`%APPDATA%\SlayTheSpire2\KakaRitual\config.ini`
- 日志：`%APPDATA%\SlayTheSpire2\logs\KakaRitual.log`

## 编译与安装

```powershell
.\build.ps1              # 先编 ..\VoiceCore，再编自己，然后装进 mods\
.\build.ps1 -NoInstall   # 只编译
.\build.ps1 -SkipVoiceCore  # 前置已经编好了，跳过它
```

工程用 `-p:VoiceCoreDll=...` 指定前置 dll 的位置（默认 `..\VoiceCore\src\bin\Release\VoiceCore.dll`）。

## 玩法参数

| 键 | 默认 | 说明 |
|---|---|---|
| `minAmount` / `maxAmount` | 1 / 6 | 音量门槛→满格 映射到的仪式层数 |
| `minPeak` / `fullPeak` | 0.03 / 0.45 | 音量门槛与满格的峰值（跟麦克风增益强相关，需要按自己的麦调） |
| `cooldownMs` | 1200 | 两次生效的最小间隔 |
| `repeatBonus` / `maxRepeatBonus` | true / 3 | 连喊多声的额外加成 |

匹配走 `Phrases.CountSyllable(text, "ka")`：按拼音数「ka」出现几次，声调、字形都不管
（咔咔 / 卡卡 / 咖咖 / kaka 都算），少于 `minSyllables`（默认 2）不算。
