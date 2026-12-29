using System;
using System.Collections.Generic;
using Godot;
using VoiceCore;

namespace KakaRitual;

/// <summary>
/// 麦克风测试窗（照 VoiceWish 的 MicProbe 搬过来）：
/// 屏幕正中一块大面板——音量条、状态、上一次成句的延迟、正在听（半截）、以及历史识别（新的在上面）。
/// 用来回答三个问题——「麦克风收到声音没有」「说出来被听成了什么」「为什么出字慢」。
/// </summary>
internal sealed partial class KakaMicProbe : CanvasLayer
{
    private const int MaxLines = 6;
    private const float PanelWidth = 560f;

    private static KakaMicProbe? _instance;

    private readonly List<Entry> _recent = new();
    private PanelContainer? _panel;
    private Label? _state;
    private Label? _latency;
    private Label? _partial;
    private Label? _prediction;
    private Label? _gate;
    private Label? _history;
    private ProgressBar? _bar;
    private Label? _percent;
    private CheckBox? _check;
    private CheckBox? _rateAuto;
    private Button? _monitorButton;
    private Button? _backendButton;
    private double _gateAt;
    private bool _built;

    /// <summary>一条识别记录：原话、这一句有几个 ka 音节、够不够触发、预计层数。</summary>
    private readonly record struct Entry(string Raw, int Syllables, bool TriggerHit, string Predicted);

    public KakaMicProbe()
    {
        Layer = 94;
        Name = "KakaRitualMicProbe";
    }

    /// <summary>从配置里点「测试麦克风」时调用：打开面板并让 VoiceCore 即使不在对局也采集。</summary>
    public static void Open()
    {
        var probe = Ensure();
        if (probe == null) return;
        probe._panel!.Visible = true;
        VoiceApi.ProbeActive = true;
        probe.RefreshStatic();
    }

    public static void Close()
    {
        VoiceApi.ProbeActive = false;
        if (_instance != null && GodotObject.IsInstanceValid(_instance)) _instance.QueueFree();
        _instance = null;
    }

    private static KakaMicProbe? Ensure()
    {
        if (_instance != null && GodotObject.IsInstanceValid(_instance)) return _instance;

        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null) return null;

        var probe = new KakaMicProbe();
        tree.Root.AddChild(probe);
        probe.Build();
        _instance = probe;
        return probe;
    }

    private void RefreshStatic()
    {
        if (_rateAuto != null) _rateAuto.ButtonPressed = VoiceApi.MicRateAuto;
        if (_monitorButton != null) _monitorButton.Text = VoiceApi.MonitorMic ? "回放：开" : "回放：关";
        if (_backendButton != null) _backendButton.Text = $"后端：{VoiceApi.CaptureBackendName}";
        if (_check != null) _check.ButtonPressed = KakaConfig.ProbeCheckTrigger;
        RenderHistory();
    }

    private void Build()
    {
        if (_built) return;
        _built = true;

        var viewport = GetViewport().GetVisibleRect().Size;
        var width = Mathf.Min(PanelWidth, viewport.X - 80f);

        _panel = new PanelContainer { Name = "KakaRitualMicProbePanel", MouseFilter = Control.MouseFilterEnum.Stop };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.05f, 0.07f, 0.92f),
            BorderColor = new Color(0.45f, 0.35f, 0.75f, 0.65f),
            ContentMarginLeft = 16,
            ContentMarginRight = 16,
            ContentMarginTop = 12,
            ContentMarginBottom = 16
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(8);
        _panel.AddThemeStyleboxOverride("panel", style);
        _panel.CustomMinimumSize = new Vector2(width, 0f);
        AddChild(_panel);

        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeConstantOverride("separation", 6);
        _panel.AddChild(box);

        // 标题行
        var header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddChild(header);
        var title = MakeLabel("麦克风测试", 18, new Color(0.9f, 0.88f, 1f));
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = new Button
        {
            Text = "×",
            Flat = true,
            TooltipText = "关掉（也可以在配置里再打开）",
            CustomMinimumSize = new Vector2(26f, 26f)
        };
        close.AddThemeFontSizeOverride("font_size", 18);
        close.Pressed += Close;
        header.AddChild(close);

        // 音量
        var barRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        barRow.AddThemeConstantOverride("separation", 8);
        box.AddChild(barRow);
        _bar = new ProgressBar
        {
            MaxValue = 1.0,
            Value = 0.0,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0f, 14f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _bar.AddThemeStyleboxOverride("background", BarStyle(new Color(0.12f, 0.12f, 0.16f, 0.9f)));
        _bar.AddThemeStyleboxOverride("fill", BarStyle(new Color(0.78f, 0.62f, 0.25f, 0.95f)));
        barRow.AddChild(_bar);
        _percent = MakeLabel("0%", 14, new Color(0.85f, 0.82f, 0.7f));
        _percent.CustomMinimumSize = new Vector2(48f, 0f);
        barRow.AddChild(_percent);

        _state = MakeLabel("…", 13, new Color(0.66f, 0.66f, 0.76f));
        box.AddChild(_state);
        _latency = MakeLabel("上次成句：—", 13, new Color(0.66f, 0.66f, 0.76f));
        box.AddChild(_latency);
        _prediction = MakeLabel("预计仪式：—", 16, new Color(0.85f, 0.9f, 1f));
        _prediction.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_prediction);
        _gate = MakeLabel("战斗门槛：—", 12, new Color(0.7f, 0.72f, 0.82f));
        box.AddChild(_gate);

        // 采样率：两套算法可切（旧版照引擎混音率算，新版实测校正）
        var rateRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rateRow.AddThemeConstantOverride("separation", 10);
        box.AddChild(rateRow);

        _rateAuto = new CheckBox
        {
            Text = "自动校正采集率",
            ButtonPressed = VoiceApi.MicRateAuto,
            TooltipText = "开：每秒实量采集流给多少帧，比例不对就改（推荐）。\n" +
                          "关：旧算法，直接照引擎混音率算——设备原生率与混音率不一致时，识别会一个字都出不来。",
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _rateAuto.Toggled += on =>
        {
            VoiceApi.MicRateAuto = on;
        };
        rateRow.AddChild(_rateAuto);

        _monitorButton = new Button { Text = VoiceApi.MonitorMic ? "回放：开" : "回放：关" };
        _monitorButton.Pressed += () =>
        {
            VoiceApi.MonitorMic = !VoiceApi.MonitorMic;
            if (_monitorButton != null)
                _monitorButton.Text = VoiceApi.MonitorMic ? "回放：开" : "回放：关";
        };
        rateRow.AddChild(_monitorButton);

        _backendButton = new Button { Text = $"后端：{VoiceApi.CaptureBackendName}" };
        _backendButton.TooltipText = "切换采集后端（godot / wasapi），重启游戏后生效";
        _backendButton.Pressed += () =>
        {
            var next = VoiceApi.CaptureBackend == "wasapi" ? "godot" : "wasapi";
            VoiceApi.CaptureBackend = next;
            if (_backendButton != null) _backendButton.Text = $"后端：{next}（重启生效）";
        };
        rateRow.AddChild(_backendButton);

        box.AddChild(Divider());

        // 正在听（最新的一笔）
        box.AddChild(MakeLabel("正在听", 12, new Color(0.6f, 0.6f, 0.72f)));
        _partial = MakeLabel("（没在说）", 22, new Color(0.55f, 0.8f, 1f));
        _partial.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_partial);

        box.AddChild(Divider());

        // 历史：新的在最上面
        box.AddChild(MakeLabel("听到过的（新的在上）", 12, new Color(0.6f, 0.6f, 0.72f)));
        _history = MakeLabel("（还没有）", 16, new Color(0.95f, 0.8f, 0.45f));
        _history.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_history);

        // 触发词检验开关：看这句够不够 ka 数
        _check = new CheckBox
        {
            Text = "检验触发词（看这句够不够 ka 数）",
            ButtonPressed = KakaConfig.ProbeCheckTrigger,
            TooltipText = "开着：每条前面标 ✓/✗，看这句的 ka 音节够不够最少咔数。\n关着：只显示听到的原话。"
        };
        _check.AddThemeFontSizeOverride("font_size", 12);
        _check.Toggled += pressed =>
        {
            KakaConfig.ProbeCheckTrigger = pressed;
            KakaConfig.Save();
            RenderHistory();
        };
        box.AddChild(_check);

        box.AddChild(Divider());
        var tip = MakeLabel("喊「咔咔」看这里：条不动＝没拿到麦克风；条动不出字＝太小声或太远。", 11,
            new Color(0.55f, 0.55f, 0.65f));
        tip.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(tip);

        _panel.ResetSize();
        var size = _panel.GetCombinedMinimumSize();
        _panel.Position = new Vector2(
            Mathf.Max(20f, (viewport.X - size.X) * 0.5f),
            Mathf.Max(60f, (viewport.Y - size.Y) * 0.34f));

        // 测试窗独立检测：只订阅自己的结果，不向 KakaService 注入实战触发；
        // 不改变 VoiceCore 的公共监听开关，由 VoiceApi.ProbeActive 单独驱动采集。
        VoiceApi.Utterance += OnUtterance;
        if (Engine.GetMainLoop() is SceneTree tree) tree.ProcessFrame += OnProcessFrame;
    }

    private void OnUtterance(VoiceUtterance utterance)
    {
        if (!_built) return;

        // 测试窗独立检测：只复用纯语音判定（ka 音节、音量归一化、门槛、层数），
        // 不检查战斗门槛、不调用 KakaService 的实战施加路径；测试窗不会给角色加仪式。
        var ok = KakaService.EvaluateVoiceOnly(utterance, out var eval);
        var predicted = ok ? $"预计仪式 +{eval.Amount}（{eval.Unit * 100f:0}% 音量，ka×{eval.Syllables}）" : $"不触发：{eval.Reason}";

        if (!utterance.IsFinal)
        {
            if (_partial != null) _partial.Text = string.IsNullOrEmpty(utterance.Text) ? "（没在说）" : utterance.Text;
            if (_prediction != null) _prediction.Text = "正在听：" + predicted;
            return;
        }

        _recent.Insert(0, new Entry(utterance.Text, eval.Syllables, ok, predicted));
        while (_recent.Count > MaxLines) _recent.RemoveAt(_recent.Count - 1);
        RenderHistory();
        if (_prediction != null) _prediction.Text = "上次：" + predicted;
        if (_partial != null) _partial.Text = "（没在说）";
    }

    private void RenderHistory()
    {
        if (_history == null) return;

        if (_recent.Count == 0)
        {
            _history.Text = "（还没有）";
            return;
        }

        var check = KakaConfig.ProbeCheckTrigger;
        var lines = new List<string>(_recent.Count);
        foreach (var entry in _recent)
        {
            var head = check ? (entry.TriggerHit ? "✓ " : "✗ ") : "";
            lines.Add($"{head}{entry.Raw}　（ka×{entry.Syllables}）　{entry.Predicted}");
        }

        _history.Text = string.Join("\n", lines);
    }

    private void OnProcessFrame()
    {
        if (!_built || _panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        if (!_panel.Visible) return;

        var peak = Mathf.Clamp(VoiceApi.Peak, 0f, 1f);
        if (_bar != null) _bar.Value = peak;
        if (_percent != null) _percent.Text = $"{Mathf.RoundToInt(peak * 100f)}%";
        if (_state != null)
        {
            _state.Text = peak switch
            {
                < 0.01f => "没声音：查输入设备 / 麦克风权限",
                < 0.05f => "很小声，靠近点或把输入音量调大",
                < 0.3f => "音量正常",
                _ => "有点爆音了，调小一点"
            };
        }

        if (_latency != null)
        {
            var ms = (int)Math.Round(VoiceApi.LastLagMs);
            _latency.Text = ms switch
            {
                < 0 => "上次成句：—",
                <= 800 => $"上次成句：{ms}ms（很快）",
                <= 1600 => $"上次成句：{ms}ms（正常）",
                _ => $"上次成句：{ms}ms（偏慢，日志里有「麦克风诊断」）"
            };
        }

        if (_monitorButton != null)
        {
            var want = VoiceApi.MonitorMic ? "回放：开" : "回放：关";
            if (_monitorButton.Text != want) _monitorButton.Text = want;
        }
        if (_rateAuto != null && _rateAuto.ButtonPressed != VoiceApi.MicRateAuto)
            _rateAuto.ButtonPressed = VoiceApi.MicRateAuto;

        var now = Time.GetTicksMsec();
        if (now - _gateAt >= 500)
        {
            _gateAt = now;
            if (_gate != null) _gate.Text = "战斗门槛：" + KakaService.CombatGateText();
            if (_backendButton != null)
            {
                var want = $"后端：{VoiceApi.CaptureBackendName}";
                if (_backendButton.Text != want && !_backendButton.Text.Contains("重启生效")) _backendButton.Text = want;
            }
        }
    }

    private static Control Divider()
    {
        return new ColorRect
        {
            Color = new Color(0.45f, 0.35f, 0.75f, 0.35f),
            CustomMinimumSize = new Vector2(0f, 1f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
    }

    private static Label MakeLabel(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        var font = KakaFeedback.GetBannerFont();
        if (font != null) label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.9f));
        label.AddThemeConstantOverride("shadow_offset_x", 1);
        label.AddThemeConstantOverride("shadow_offset_y", 1);
        return label;
    }

    private static StyleBoxFlat BarStyle(Color color)
    {
        var style = new StyleBoxFlat { BgColor = color };
        style.SetCornerRadiusAll(3);
        return style;
    }

    public override void _ExitTree()
    {
        VoiceApi.Utterance -= OnUtterance;
        VoiceApi.ProbeActive = false;
        if (Engine.GetMainLoop() is SceneTree tree) tree.ProcessFrame -= OnProcessFrame;
        if (_instance == this) _instance = null;
    }
}
