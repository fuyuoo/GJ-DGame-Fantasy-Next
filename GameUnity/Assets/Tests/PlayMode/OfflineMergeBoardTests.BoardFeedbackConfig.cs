using System.Collections;
using System.Linq;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 棋盘声震反馈配置（#276）：生产配置引用的音效经音效表与资源模块真实加载，正式特殊落地组合在运行时装配后逐行可查。
/// 生产值的逐项对照、受控输入的装配与报错在 EditMode 的 BoardFeedbackConfigTests。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>生产配置引用的每条音效都能按地址加载成非空 AudioClip；正式组合装配通过、逐行按原档位命中，各档飘字文本可读。</summary>
    [UnityTest]
    public IEnumerator BoardFeedbackConfigLoadsEveryClip() => Run(BoardFeedbackConfigLoadsEveryClipSteps());

    private static IEnumerator BoardFeedbackConfigLoadsEveryClipSteps()
    {
        yield return LoadLogin();
        var settings = BoardFeedbackConfigMgr.Instance.Settings;
        Assert.That(settings, Is.Not.Null, "正式配置装配通过");
        var config = settings.Config;
        var sounds = config.MergeSounds.Concat(new[]
        {
            config.EmitSound, config.SpecialLandingSound, config.ChargingRejectSound, config.BoardFullRejectSound,
            config.BagFullRejectSound, config.ChargeRecoveredSound, config.ChargeSkippedSound
        }).Distinct().ToArray();
        foreach (int id in sounds)
        {
            Assert.That(SoundConfigMgr.Instance.TryGetValue(id, out var sound), Is.True, $"音效表有 {id}");
            var clip = GameModule.ResourceModule.LoadAsset<AudioClip>(sound.Location);
            Assert.That(clip, Is.Not.Null, $"{id} 的音频 {sound.Location} 能加载");
            Assert.That(clip.length, Is.GreaterThan(0f), $"{id} 有时长");
            Debug.Log($"[BoardFeedbackConfig] {id} {sound.Location} {clip.length:0.000}s");
            GameModule.ResourceModule.UnloadAsset(clip);
        }

        var landings = TbBoardLandingFeedbackConfig.DataList;
        Assert.That(settings.LandingCount, Is.EqualTo(landings.Count), "每行一组");
        foreach (var row in landings)
            Assert.That(settings.TryGetLanding(row.EmitterId, row.PieceId, out var tier) ? tier.Tier : 0, Is.EqualTo(row.Tier),
                $"{row.EmitterId}→{row.PieceId}");
        foreach (var tier in TbBoardLandingTierConfig.DataList)
            Assert.That(G.R(tier.TextId), Is.Not.Empty, $"{tier.Tier} 档飘字 {tier.TextId}");
    }
}
