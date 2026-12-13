using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 棋盘声震反馈配置（#276）：生产配置引用的 21 条音效经音效表与资源模块真实加载；装配后的开关、预设、合成音效封顶和特殊落地
/// 组合随两组受控输入切换；掉落袋外、非发射器、错档和重复组合按表、行、字段报出。生产值的逐项对照在 EditMode 同名用例。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>生产配置引用的每条音效都能按地址加载成非空 AudioClip；77 组组合装配通过，三档飘字文本可读。</summary>
    [UnityTest]
    public IEnumerator BoardFeedbackConfigLoadsEveryClip() => Run(BoardFeedbackConfigLoadsEveryClipSteps());

    private static IEnumerator BoardFeedbackConfigLoadsEveryClipSteps()
    {
        yield return LoadLogin();
        var settings = BoardFeedbackConfigMgr.Instance.Settings;
        var config = settings.Config;
        var sounds = config.MergeSounds.Concat(new[]
        {
            config.EmitSound, config.SpecialLandingSound, config.ChargingRejectSound, config.BoardFullRejectSound,
            config.BagFullRejectSound, config.ChargeRecoveredSound, config.ChargeSkippedSound
        }).Distinct().ToArray();
        Assert.That(sounds, Has.Length.EqualTo(21), "配置引用 21 条音效");
        foreach (int id in sounds)
        {
            Assert.That(SoundConfigMgr.Instance.TryGetValue(id, out var sound), Is.True, $"音效表有 {id}");
            var clip = GameModule.ResourceModule.LoadAsset<AudioClip>(sound.Location);
            Assert.That(clip, Is.Not.Null, $"{id} 的音频 {sound.Location} 能加载");
            Assert.That(clip.length, Is.GreaterThan(0f), $"{id} 有时长");
            Debug.Log($"[BoardFeedbackConfig] {id} {sound.Location} {clip.length:0.000}s");
            GameModule.ResourceModule.UnloadAsset(clip);
        }

        Assert.That(settings.LandingCount, Is.EqualTo(77), "特殊落地 77 组");
        Assert.That(settings.TryGetLanding(404, 302, out var first) && first.Tier == 1, Is.True, "404→302 一档");
        Assert.That(settings.TryGetLanding(404, 301, out _), Is.False, "404→301 未命中");
        Assert.That(settings.TryGetLanding(609, 505, out var top) && top.Tier == 3, Is.True, "609→505 三档");
        foreach (var tier in TbBoardLandingTierConfig.DataList)
            Assert.That(G.R(tier.TextId), Is.Not.Empty, $"{tier.Tier} 档飘字 {tier.TextId}");
    }

    /// <summary>两组受控输入：使能、预设、合成音效（含第 15 档 1100022 与封顶）、飘字文本和棋子对都跟着输入变。</summary>
    [Test]
    public void BoardFeedbackConfigFollowsControlledInputs()
    {
        var pieces = FeedbackPieces((40, new[] { 41, 42 }), (50, new[] { 51, 52 }));
        var a = BoardFeedbackSettings.Assemble(
            FeedbackConfig(true, false, (20, 40), (40, 120), Enumerable.Range(1100008, 15)),
            FeedbackTiers((1, 91), (2, 92), (3, 93)), new[] { Landing(40, 41, 1), Landing(50, 52, 3) }, pieces);
        var b = BoardFeedbackSettings.Assemble(
            FeedbackConfig(false, true, (5, 255), (300, 1), new[] { 1100202, 1100203 }),
            FeedbackTiers((1, 81), (2, 82), (3, 83)), new[] { Landing(40, 42, 2) }, pieces);

        Assert.That((a.Config.SoundEnabled, a.Config.HapticsEnabled), Is.EqualTo((true, false)), "A 使能");
        Assert.That((b.Config.SoundEnabled, b.Config.HapticsEnabled), Is.EqualTo((false, true)), "B 使能");
        Assert.That(a.Haptic(BoardHapticLevel.Off), Is.Null, "关不震");
        Assert.That(Preset(a.Haptic(BoardHapticLevel.Light)), Is.EqualTo((20, 40)), "A 轻震");
        Assert.That(Preset(a.Haptic(BoardHapticLevel.Medium)), Is.EqualTo((40, 120)), "A 中震");
        Assert.That(Preset(b.Haptic(BoardHapticLevel.Light)), Is.EqualTo((5, 255)), "B 轻震");
        Assert.That(Preset(b.Haptic(BoardHapticLevel.Medium)), Is.EqualTo((300, 1)), "B 中震");

        Assert.That(new[] { 1, 14, 15, 16, 99 }.Select(a.MergeSound), Is.EqualTo(new[] { 1100008, 1100021, 1100022, 1100022, 1100022 }),
            "A 合成音效按源等级取，第 15 档 1100022，更高封顶");
        Assert.That(new[] { 1, 2, 3 }.Select(b.MergeSound), Is.EqualTo(new[] { 1100202, 1100203, 1100203 }), "B 两档后封顶");

        Assert.That(a.TryGetLanding(40, 41, out var a1) ? (a1.Tier, a1.TextId) : default, Is.EqualTo((1, 91)), "A 40→41 一档");
        Assert.That(a.TryGetLanding(50, 52, out var a3) ? (a3.Tier, a3.TextId) : default, Is.EqualTo((3, 93)), "A 50→52 三档");
        Assert.That(a.TryGetLanding(40, 42, out _), Is.False, "A 40→42 未登记");
        Assert.That(b.TryGetLanding(40, 42, out var b2) ? (b2.Tier, b2.TextId) : default, Is.EqualTo((2, 82)), "B 40→42 二档");
        Assert.That(b.TryGetLanding(40, 41, out _) || b.TryGetLanding(50, 52, out _), Is.False, "B 不含 A 的组合");
    }

    /// <summary>掉落袋外、非发射器、错档和重复组合一次全部报出，带表名、行号、棋子对和字段；不返回部分装配的结果。</summary>
    [Test]
    public void BoardFeedbackConfigReportsBadLandings()
    {
        var pieces = FeedbackPieces((40, new[] { 41 }));
        var error = Assert.Throws<InvalidOperationException>(() => BoardFeedbackSettings.Assemble(
            FeedbackConfig(true, true, (20, 40), (40, 120), new[] { 1100008 }), FeedbackTiers((1, 91)),
            new[] { Landing(40, 41, 1), Landing(40, 43, 1), Landing(41, 41, 1), Landing(40, 41, 4), Landing(40, 41, 1) }, pieces));
        Assert.That(error.Message, Does.Contain("TbBoardLandingFeedbackConfig 第 2 行（EmitterId=40, PieceId=43） PieceId 不在发射器 40 的掉落袋"));
        Assert.That(error.Message, Does.Contain("TbBoardLandingFeedbackConfig 第 3 行（EmitterId=41, PieceId=41） EmitterId 不是发射器"));
        Assert.That(error.Message, Does.Contain("TbBoardLandingFeedbackConfig 第 4 行（EmitterId=40, PieceId=41） Tier=4 不在 TbBoardLandingTierConfig"));
        Assert.That(error.Message, Does.Contain("TbBoardLandingFeedbackConfig 第 5 行（EmitterId=40, PieceId=41） 组合重复"));
        Assert.That(error.Message, Does.Not.Contain("第 1 行"), "合法行不报");
    }

    private static BoardFeedbackConfig FeedbackConfig(bool sound, bool haptics, (int, int) light, (int, int) medium,
        IEnumerable<int> mergeSounds) => new BoardFeedbackConfig
    {
        SoundEnabled = sound,
        HapticsEnabled = haptics,
        LightHaptic = new BoardHapticPreset { DurationMs = light.Item1, Amplitude = light.Item2 },
        MediumHaptic = new BoardHapticPreset { DurationMs = medium.Item1, Amplitude = medium.Item2 },
        MergeSounds = mergeSounds.ToList()
    };

    private static Dictionary<int, BoardLandingTierConfig> FeedbackTiers(params (int Tier, int TextId)[] tiers)
        => tiers.ToDictionary(tier => tier.Tier, tier => new BoardLandingTierConfig { Tier = tier.Tier, TextId = tier.TextId });

    private static BoardLandingFeedbackConfig Landing(int emitter, int piece, int tier)
        => new BoardLandingFeedbackConfig { EmitterId = emitter, PieceId = piece, Tier = tier };

    /// <summary>受控棋子：给出的发射器带掉落袋，掉落袋里的产物是普通产品。</summary>
    private static Func<int, MergePieceConfig> FeedbackPieces(params (int Emitter, int[] Bag)[] emitters)
    {
        var pieces = new Dictionary<int, MergePieceConfig>();
        foreach (var (emitter, bag) in emitters)
        {
            pieces[emitter] = new MergePieceConfig
            {
                Id = emitter, Kind = MergePieceKind.Emitter,
                DropBag = bag.Select(piece => new MergeBagEntry { PieceId = piece, Count = 1 }).ToList()
            };
            foreach (int piece in bag)
                pieces[piece] = new MergePieceConfig { Id = piece, Kind = MergePieceKind.Product, DropBag = new List<MergeBagEntry>() };
        }
        return id => pieces.TryGetValue(id, out var piece) ? piece : null;
    }

    private static (int, int) Preset(BoardHapticPreset preset) => (preset.DurationMs, preset.Amplitude);
}
