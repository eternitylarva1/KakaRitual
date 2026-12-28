using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace KakaRitual;

/// <summary>
/// 咔咔仪式「到账」时的地面法阵特效（源自网页版 AI 的 KakaRitual_AzureSigil.html 改写的着色器）。
/// 不用 Tween：进度由 KakaFeedback 每帧调 Tick() 手动推进，避免 TweenMethod 在游戏里不跑导致看不见。
/// </summary>
internal static class KakaVfx
{
    private const string ShaderRelativePath = "shaders/kaka_ritual_sigil.gdshader";
    private const float DurationSec = 1.0f;
    private const float SizePx = 512f;

    private static Shader? _shader;
    private static bool _loadFailed;

    private sealed class Burst
    {
        public Node2D Root = null!;
        public ShaderMaterial Material = null!;
        public ulong StartMs;
        public float Duration;
        public int Amount;
    }

    private static readonly List<Burst> _bursts = new();

    public static void PlayBurst(Creature creature, float volume01, int amount)
    {
        if (!KakaConfig.ShowVfx) return;

        try
        {
            var room = NCombatRoom.Instance;
            if (room == null) return;

            var creatureNode = room.GetCreatureNode(creature);
            var container = room.CombatVfxContainer;
            if (creatureNode == null || container == null || !GodotObject.IsInstanceValid(container)) return;

            var shader = GetShader();
            if (shader == null) return;

            var volume = Mathf.Clamp(volume01, 0f, 1f);
            // 小层数/小声量时收一点亮度，全力喊才全开。
            var intensity = 0.75f + 0.25f * volume;

            var material = new ShaderMaterial { Shader = shader };
            material.SetShaderParameter("u_progress", 0.0f);
            material.SetShaderParameter("u_intensity", intensity);
            material.SetShaderParameter("u_volume", volume);
            material.SetShaderParameter("u_color", new Color(0.690f, 0.565f, 0.980f, 1.0f));
            material.SetShaderParameter("u_resolution", new Vector2(SizePx, SizePx));

            var root = new Node2D { Name = "KakaRitualSigil", ZIndex = 50 };
            var rect = new ColorRect
            {
                Name = "Sigil",
                Position = new Vector2(-SizePx * 0.5f, -SizePx * 0.5f),
                Size = new Vector2(SizePx, SizePx),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Material = material,
                Color = Colors.White,
                ZIndex = 50
            };
            root.AddChild(rect);
            container.AddChild(root);
            root.GlobalPosition = creatureNode.GetBottomOfHitbox();

            _bursts.Add(new Burst
            {
                Root = root,
                Material = material,
                StartMs = Time.GetTicksMsec(),
                Duration = DurationSec,
                Amount = amount
            });

            Log.Info($"仪式特效已生成（音量 {volume * 100f:0}%，强度 {intensity:0.00}，层数 {amount}，位置 {root.GlobalPosition}）");
        }
        catch (Exception ex)
        {
            Log.Error($"仪式特效播放失败：{ex}");
        }
    }

    /// <summary>每帧调用（由 KakaFeedback.OnProcessFrame 驱动）：推进 u_progress，播完释放。</summary>
    public static void Tick()
    {
        if (_bursts.Count == 0) return;

        var nowMs = Time.GetTicksMsec();
        for (var i = _bursts.Count - 1; i >= 0; i--)
        {
            var burst = _bursts[i];
            if (burst.Root == null || !GodotObject.IsInstanceValid(burst.Root))
            {
                _bursts.RemoveAt(i);
                continue;
            }

            var elapsed = (double)(nowMs >= burst.StartMs ? nowMs - burst.StartMs : 0UL) / 1000.0;
            var progress = Mathf.Clamp((float)(elapsed / Math.Max(0.05, burst.Duration)), 0f, 1f);
            if (GodotObject.IsInstanceValid(burst.Material))
                burst.Material.SetShaderParameter("u_progress", progress);

            if (progress >= 1f)
            {
                burst.Root.QueueFree();
                _bursts.RemoveAt(i);
            }
        }
    }

    private static Shader? GetShader()
    {
        if (_shader != null) return _shader;
        if (_loadFailed) return null;

        try
        {
            var path = Path.Combine(ModEntry.ModDirectory, ShaderRelativePath);
            if (!System.IO.File.Exists(path))
            {
                _loadFailed = true;
                Log.Warn($"找不到特效着色器：{path}");
                return null;
            }

            var shader = new Shader { Code = System.IO.File.ReadAllText(path) };
            _shader = shader;
            return shader;
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            Log.Error($"加载特效着色器失败：{ex}");
            return null;
        }
    }
}
