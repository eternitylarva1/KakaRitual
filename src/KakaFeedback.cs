using System;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using VoiceCore;

namespace KakaRitual;

/// <summary>
/// 咔咔仪式的整套反馈：
///  - 战斗里本地玩家脚下常驻一圈法阵环：平时透明度高几乎看不见，听到声音才变实；
///  - 环外沿的弧线随实时音量扫过，环下方用百分比显示音量（0%~100%）；
///  - 成句成功时用玩家对话气泡说话（不再用屏幕顶部大字），并播 1 秒到账法阵；
///  - 音量超过阈值（默认 75%）时额外飘出一簇永恒羽毛（借原版遗物贴图）。
/// </summary>
internal static class KakaFeedback
{
    private const string RingShaderRelativePath = "shaders/kaka_ritual_ring.gdshader";
    private const string FeatherTexturePath = "res://images/relics/eternal_feather.png";

    private static bool _installed;
    private static bool _frameErrorLogged;

    private static Node2D? _ringRoot;
    private static ColorRect? _ringRect;
    private static ShaderMaterial? _ringMaterial;
    private static Label? _ringLabel;
    private static Shader? _ringShader;
    private static bool _ringShaderFailed;

    private static int _appliedRingSize = -1;
    private static int _appliedDirection = -1;
    private static int _appliedArc = -1;
    private static int _appliedSegments = -1;

    private static ulong _lastNoiseMs;
    private static float _activity;
    private static float _shownVolume;
    private static float _labelAlpha;
    private static int _shownPercent = -1;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        if (Engine.GetMainLoop() is SceneTree tree)
        {
            tree.ProcessFrame += OnProcessFrame;
            Log.Info("反馈已启用：常驻音量弧 + 百分比 + 玩家对话气泡" +
                     (KakaConfig.FeatherThreshold > 0f ? $"，音量≥{KakaConfig.FeatherThreshold * 100f:0}% 飘羽毛" : ""));
        }
    }

    private static void OnProcessFrame()
    {
        try
        {
            // 到账法阵的进度由这里手动推进（不用 Tween）。
            KakaVfx.Tick();
            UpdateRing();
        }
        catch (Exception ex)
        {
            if (_frameErrorLogged) return;
            _frameErrorLogged = true;
            Log.Error($"反馈更新失败（只记一次）：{ex}");
        }
    }

    private static void UpdateRing()
    {
        var nowMs = Time.GetTicksMsec();
        // The shared microphone can remain active for other mods. Do not react to it
        // outside this mod's own first-turn listening window.
        var audible = KakaService.IsCombatListening && VoiceApi.Ready && VoiceApi.Listening;
        if (!audible)
        {
            _lastNoiseMs = 0;
            _activity = _shownVolume = _labelAlpha = 0f;
            TeardownRing();
            return;
        }

        float unit = 0f;
        if (audible && KakaConfig.Enabled)
        {
            var peak = VoiceApi.Peak;
            unit = (float)VolumeScale.Normalize(peak, KakaConfig.MinPeak, KakaConfig.FullPeak);
            if (unit > 0.02f || peak > KakaConfig.MinPeak * 0.6f) _lastNoiseMs = nowMs;
        }

        // 听到声音 → 活动度拉到 1；听不到后先保持 RingHoldMs（默认 1.5 秒）不降，
        // 再在 RingFadeMs 内慢慢淡回 0，避免一闪就没了看不清。
        var sinceNoise = (double)(nowMs >= _lastNoiseMs ? nowMs - _lastNoiseMs : 0UL);
        var holdMs = (double)Math.Max(0, KakaConfig.RingHoldMs);
        var fadeMs = (double)Math.Max(50, KakaConfig.RingFadeMs);
        var overHold = sinceNoise - holdMs;
        var targetActivity = overHold <= 0.0
            ? 1.0f
            : (float)Math.Clamp(1.0 - overHold / fadeMs, 0.0, 1.0);
        _activity = Mathf.Lerp(_activity, targetActivity, 0.30f);
        _shownVolume = Mathf.Lerp(_shownVolume, unit, 0.4f);

        var labelTarget = _shownVolume > 0.03f || _activity > 0.05f ? 1f : 0f;
        _labelAlpha = Mathf.Lerp(_labelAlpha, labelTarget, 0.25f);

        NCreature? creatureNode = null;
        NCombatRoom? room = null;
        var wantRing = KakaConfig.Enabled && KakaConfig.ShowRing && audible &&
                       TryGetLocalCreature(out _, out creatureNode, out room);

        if (!wantRing || creatureNode == null || room == null)
        {
            TeardownRing();
            return;
        }

        if (_ringRoot == null || !GodotObject.IsInstanceValid(_ringRoot) || !_ringRoot.IsInsideTree())
        {
            CreateRing(room, creatureNode);
        }
        if (_ringRoot == null || _ringMaterial == null || !GodotObject.IsInstanceValid(_ringRoot)) return;

        // 弧环绕的是玩家身体：中心取角色特效挂点（身体中心），不是脚下。
        _ringRoot.GlobalPosition = creatureNode.VfxSpawnPosition;
        if (!_ringRoot.Visible) _ringRoot.Visible = true;

        var size = KakaConfig.RingSizePx;
        var dirDeg = KakaConfig.RingDirectionDeg;
        var arcDeg = KakaConfig.RingArcDeg;
        var segs = KakaConfig.RingSegments;

        if (size != _appliedRingSize && _ringRect != null && GodotObject.IsInstanceValid(_ringRect))
        {
            _ringRect.Size = new Vector2(size, size);
            _ringRect.Position = new Vector2(-size * 0.5f, -size * 0.5f);
        }
        if (size != _appliedRingSize || dirDeg != _appliedDirection ||
            arcDeg != _appliedArc || segs != _appliedSegments)
        {
            _appliedRingSize = size;
            _appliedDirection = dirDeg;
            _appliedArc = arcDeg;
            _appliedSegments = segs;
            _ringMaterial.SetShaderParameter("u_arc_center", Mathf.DegToRad(dirDeg));
            _ringMaterial.SetShaderParameter("u_arc_span", Mathf.DegToRad(arcDeg));
            _ringMaterial.SetShaderParameter("u_segments", (float)segs);
            UpdateLabelPosition(size, dirDeg);
        }

        _ringMaterial.SetShaderParameter("u_time", (float)((nowMs % 3600000UL) / 1000.0));
        _ringMaterial.SetShaderParameter("u_activity", _activity);
        _ringMaterial.SetShaderParameter("u_volume", _shownVolume);
        _ringMaterial.SetShaderParameter("u_threshold", KakaConfig.TriggerThreshold);

        if (_ringLabel != null && GodotObject.IsInstanceValid(_ringLabel))
        {
            var percent = (int)Mathf.Round(_shownVolume * 100f);
            if (percent != _shownPercent)
            {
                _shownPercent = percent;
                _ringLabel.Text = percent.ToString() + "%";
                _ringLabel.AddThemeColorOverride("font_color",
                    new Color(1f, 0.92f, 0.72f).Lerp(new Color(1f, 0.82f, 0.35f), _shownVolume));
            }

            var mod = _ringLabel.Modulate;
            mod.A = _labelAlpha;
            _ringLabel.Modulate = mod;
        }
    }

    private static void CreateRing(NCombatRoom room, NCreature creatureNode)
    {
        var shader = GetRingShader();
        if (shader == null) return;

        var container = room.CombatVfxContainer;
        if (container == null) return;

        var size = KakaConfig.RingSizePx;
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("u_time", 0.0f);
        material.SetShaderParameter("u_activity", 0.0f);
        material.SetShaderParameter("u_volume", 0.0f);
        material.SetShaderParameter("u_arc_center", Mathf.DegToRad(KakaConfig.RingDirectionDeg));
        material.SetShaderParameter("u_arc_span", Mathf.DegToRad(KakaConfig.RingArcDeg));
        material.SetShaderParameter("u_segments", (float)KakaConfig.RingSegments);
        material.SetShaderParameter("u_threshold", KakaConfig.TriggerThreshold);

        var root = new Node2D { Name = "KakaRitualRing" };
        var rect = new ColorRect
        {
            Name = "Ring",
            Position = new Vector2(-size * 0.5f, -size * 0.5f),
            Size = new Vector2(size, size),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = material,
            Color = Colors.White
        };
        root.AddChild(rect);

        var label = new Label
        {
            Name = "VolumePercent",
            Text = "0%",
            Position = Vector2.Zero,
            Size = new Vector2(160f, 36f),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1f, 1f, 1f, 0f)
        };
        var font = GetBannerFont();
        if (font != null) label.AddThemeFontOverride("font", font);
        label.AddThemeFontSizeOverride("font_size", 24);
        label.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.72f));
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.75f));
        label.AddThemeConstantOverride("outline_size", 6);
        root.AddChild(label);

        container.AddChild(root);
        root.GlobalPosition = creatureNode.VfxSpawnPosition;

        _ringRoot = root;
        _ringRect = rect;
        _ringMaterial = material;
        _ringLabel = label;
        _appliedRingSize = -1;
        _appliedDirection = -1;
        _appliedArc = -1;
        _appliedSegments = -1;
        _shownPercent = -1;
        UpdateLabelPosition(size, KakaConfig.RingDirectionDeg);
        Log.Info("常驻音量弧已挂到本地玩家身上");
    }

    private static void UpdateLabelPosition(int size, int directionDeg)
    {
        if (_ringLabel == null || !GodotObject.IsInstanceValid(_ringLabel)) return;

        // 屏幕坐标 y 朝下，shader 里角度是 y 朝上（0=右 90=上 180=左 270=下）。
        var rad = Mathf.DegToRad(directionDeg);
        var dir = new Vector2(Mathf.Cos(rad), -Mathf.Sin(rad));
        var distance = size * 0.5f * 0.86f + 92f;
        _ringLabel.Position = dir * distance - _ringLabel.Size * 0.5f;
    }

    private static void TeardownRing()
    {
        if (_ringRoot != null && GodotObject.IsInstanceValid(_ringRoot)) _ringRoot.QueueFree();
        _ringRoot = null;
        _ringRect = null;
        _ringMaterial = null;
        _ringLabel = null;
        _shownPercent = -1;
        _appliedRingSize = -1;
        _appliedDirection = -1;
        _appliedArc = -1;
        _appliedSegments = -1;
    }

    internal static Shader? GetRingShader()
    {
        if (_ringShader != null) return _ringShader;
        if (_ringShaderFailed) return null;

        try
        {
            var path = System.IO.Path.Combine(ModEntry.ModDirectory, RingShaderRelativePath);
            if (!System.IO.File.Exists(path))
            {
                _ringShaderFailed = true;
                Log.Warn($"找不到音量环着色器：{path}");
                return null;
            }

            _ringShader = new Shader { Code = System.IO.File.ReadAllText(path) };
            return _ringShader;
        }
        catch (Exception ex)
        {
            _ringShaderFailed = true;
            Log.Error($"加载音量环着色器失败：{ex}");
            return null;
        }
    }

    internal static Font? GetBannerFont()
    {
        try
        {
            var language = LocManager.Instance?.Language;
            if (!string.IsNullOrEmpty(language) && FontManager.NeedsFontSubstitution(language))
            {
                var substitute = FontManager.GetSubstituteFont(language, FontType.Bold);
                if (substitute != null) return substitute;
            }
            return FontManager.GetSubstituteFont("zhs", FontType.Bold);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetLocalCreature(out Creature? creature, out NCreature? creatureNode, out NCombatRoom? room)
    {
        creature = null;
        creatureNode = null;
        room = null;

        try
        {
            var combat = CombatManager.Instance;
            if (combat == null || !combat.IsInProgress) return false;

            var state = combat.DebugOnlyGetState();
            if (state == null) return false;

            var player = LocalContext.GetMe(state);
            if (player?.Creature == null || !player.Creature.IsAlive) return false;

            var combatRoom = NCombatRoom.Instance;
            if (combatRoom == null) return false;

            var node = combatRoom.GetCreatureNode(player.Creature);
            if (node == null) return false;

            creature = player.Creature;
            creatureNode = node;
            room = combatRoom;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>成功加上仪式时调用：气泡 + 到账法阵 + （很大声时）永恒羽毛。</summary>
    public static void OnRitualApplied(Creature creature, float volumeUnit, int amount)
    {
        var unit = Mathf.Clamp(volumeUnit, 0f, 1f);
        var loud = KakaConfig.FeatherThreshold > 0f && unit >= KakaConfig.FeatherThreshold;

        string words;
        if (unit < 0.34f) words = "咔咔！";
        else if (unit < 0.67f) words = "咔咔咔！";
        else words = "[jitter]咔咔咔咔——！！[/jitter]";

        Say(creature, $"{words} [gold]仪式 +{amount}[/gold]", 1.6, loud ? VfxColor.Gold : VfxColor.Purple);

        KakaVfx.PlayBurst(creature, unit, amount);

        if (loud) SpawnFeathers(creature, unit);

        Log.Info($"到账反馈：{(loud ? "大声（羽毛）" : "普通")}，音量 {unit * 100f:0}%");
    }

    /// <summary>在角色头顶弹一个原版样式的对话气泡。</summary>
    public static void Say(Creature? creature, string text, double seconds, VfxColor color)
    {
        if (!KakaConfig.ShowBubble || creature == null) return;

        try
        {
            var bubble = NSpeechBubbleVfx.Create(text, creature, seconds, color);
            if (bubble == null) return;
            creature.GetVfxContainer()?.AddChildSafely(bubble);
        }
        catch (Exception ex)
        {
            Log.Error($"对话气泡失败：{ex}");
        }
    }

    /// <summary>给本地玩家弹气泡（找不到战斗中的玩家就安静跳过）。</summary>
    public static void SayLocal(string text, double seconds, VfxColor color)
    {
        if (TryGetLocalCreature(out var creature, out _, out _)) Say(creature, text, seconds, color);
    }

    /// <summary>大音量时飘一簇永恒羽毛（贴图借原版遗物 res://images/relics/eternal_feather.png）。</summary>
    private static void SpawnFeathers(Creature creature, float unit)
    {
        try
        {
            var room = NCombatRoom.Instance;
            if (room == null) return;
            var creatureNode = room.GetCreatureNode(creature);
            var container = room.CombatVfxContainer;
            if (creatureNode == null || container == null) return;

            var texture = ResourceLoader.Load<Texture2D>(FeatherTexturePath);
            if (texture == null)
            {
                Log.Warn($"找不到永恒羽毛贴图：{FeatherTexturePath}");
                return;
            }

            var root = new Node2D { Name = "KakaEternalFeathers" };
            container.AddChild(root);
            root.GlobalPosition = creatureNode.VfxSpawnPosition;

            var rng = new RandomNumberGenerator();
            rng.Randomize();

            var count = Mathf.Clamp(6 + Mathf.RoundToInt(unit * 8f), 6, 16);
            var maxLife = 0f;

            for (var i = 0; i < count; i++)
            {
                var start = new Vector2(rng.RandfRange(-46f, 46f), rng.RandfRange(-40f, 46f));
                var baseScale = rng.RandfRange(0.16f, 0.26f);
                var tint = new Color(1f, 1f - 0.05f * rng.Randf(), 1f - 0.12f * rng.Randf(), 1f);

                var sprite = new Sprite2D
                {
                    Texture = texture,
                    Position = start,
                    Rotation = rng.RandfRange(-0.7f, 0.7f),
                    Scale = Vector2.Zero,
                    Modulate = tint
                };
                root.AddChild(sprite);

                var delay = rng.RandfRange(0.0f, 0.22f);
                var duration = rng.RandfRange(0.9f, 1.4f);
                var fadeStart = delay + duration - 0.35f;
                maxLife = Mathf.Max(maxLife, delay + duration);

                var drift = new Vector2(rng.RandfRange(-90f, 90f), rng.RandfRange(-230f, -150f));
                var endRot = rng.RandfRange(-1.8f, 1.8f);
                var endScale = Vector2.One * (baseScale * 1.12f);

                // 上升 + 左右飘 + 旋转 + 弹出
                var move = sprite.CreateTween();
                move.SetParallel(true);
                move.TweenProperty(sprite, "position", start + drift, duration)
                    .SetDelay(delay).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Sine);
                move.TweenProperty(sprite, "rotation", endRot, duration)
                    .SetDelay(delay).SetEase(Tween.EaseType.InOut).SetTrans(Tween.TransitionType.Sine);
                move.TweenProperty(sprite, "scale", endScale, 0.18)
                    .SetDelay(delay).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Expo);

                // 淡出
                var fade = sprite.CreateTween();
                fade.TweenInterval(fadeStart);
                fade.TweenProperty(sprite, "modulate:a", 0.0, 0.35);
                fade.TweenCallback(Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(sprite)) sprite.QueueFree();
                }));
            }

            var cleanup = root.CreateTween();
            cleanup.TweenInterval(maxLife + 0.45);
            cleanup.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(root)) root.QueueFree();
            }));

            Log.Info($"永恒羽毛：{count} 根（音量 {unit * 100f:0}%）");
        }
        catch (Exception ex)
        {
            Log.Error($"羽毛特效失败：{ex}");
        }
    }
}
