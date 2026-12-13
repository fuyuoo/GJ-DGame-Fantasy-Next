using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #276 棋盘声震反馈配置：生产 Binary 对照 spec #274 的 21 条音效、3 条双语文本与 77 组特殊落地组合；
    /// 生成代码逐字段读回两组受控输入（含 15 档合成音效）。装配与掉落袋核对在 PlayMode 的同名用例。
    /// </summary>
    public class BoardFeedbackConfigTests
    {
        // spec #274：来源 SoundSFX 的完整无扩展名地址，名称中重复的点分段保留。
        private static readonly Dictionary<int, string> Sounds = new Dictionary<int, string>
        {
            [1100008] = "au_sfx_merge01.au_sfx_merge01", [1100009] = "au_sfx_merge02.au_sfx_merge02",
            [1100010] = "au_sfx_merge03.au_sfx_merge03", [1100011] = "au_sfx_merge04.au_sfx_merge04",
            [1100012] = "au_sfx_merge05.au_sfx_merge05", [1100013] = "au_sfx_merge06.au_sfx_merge06",
            [1100014] = "au_sfx_merge07.au_sfx_merge07", [1100015] = "au_sfx_merge08.au_sfx_merge08",
            [1100016] = "au_sfx_merge09.au_sfx_merge09", [1100017] = "au_sfx_merge10.au_sfx_merge10",
            [1100018] = "au_sfx_merge11.au_sfx_merge11", [1100019] = "au_sfx_merge12.au_sfx_merge12",
            [1100020] = "au_sfx_merge13.au_sfx_merge13", [1100021] = "au_sfx_merge14.au_sfx_merge14",
            [1100025] = "au_sfx_spawn.au_sfx_spawn", [1100029] = "an_orderbonus_up.an_orderbonus_up",
            [1100030] = "an_pachinko_hit_stock.an_pachinko_hit_stock", [1100088] = "an_sfx_uidisabled.an_sfx_uidisabled",
            [1100089] = "an_sfx_boardfull.an_sfx_boardfull", [1100090] = "au_sfx_speed_up.au_sfx_speed_up",
            [1100095] = "au_sfx_cooldown.au_sfx_cooldown",
        };

        // 档位 → (文本 ID, 中文, 英文)，来源 1901006、1901005、1901007。
        private static readonly Dictionary<int, (int Id, string Chinese, string English)> TierTexts =
            new Dictionary<int, (int, string, string)>
            {
                [1] = (51000250, "神奇", "Magical"), [2] = (51000251, "真幸运", "So Lucky"), [3] = (51000252, "难以置信", "Unbelievable"),
            };

        [Test]
        public void BoardFeedbackConfigProductionSoundsAndTextsMatchSpec()
        {
            var sounds = new TbSoundConfig(Binary("tbsoundconfig")).dataMap;
            foreach (var (id, location) in Sounds)
            {
                Assert.That(sounds.TryGetValue(id, out var sound), Is.True, $"音效表有 {id}");
                Assert.That(sound.Location, Is.EqualTo(location), $"{id}.Location");
                Assert.That(File.Exists(Path.Combine(Application.dataPath, "BundleAssets/Audios", location + ".wav")), Is.True,
                    $"{id} 的音频 {location}.wav 在收集目录");
            }
            Assert.That(sounds.ContainsKey(1100022), Is.False, "第 15 档 1100022 不可达，不入正式表");

            var config = new TbBoardFeedbackConfig(Binary("tbboardfeedbackconfig")).Data;
            Assert.That(config.SoundEnabled && config.HapticsEnabled, Is.True, "声震默认都开");
            Assert.That((config.LightHaptic.DurationMs, config.LightHaptic.Amplitude), Is.EqualTo((20, 40)), "轻震");
            Assert.That((config.MediumHaptic.DurationMs, config.MediumHaptic.Amplitude), Is.EqualTo((40, 120)), "中震");
            Assert.That((config.TapEmitHaptic, config.AutoEmitHaptic, config.MergeHaptic),
                Is.EqualTo((BoardHapticLevel.Light, BoardHapticLevel.Off, BoardHapticLevel.Medium)), "点击发射轻、自动补位不震、合成中");
            Assert.That(config.MergeSounds, Is.EqualTo(Enumerable.Range(1100008, 14)), "合成音效按源等级 1–14");
            var actions = new[]
            {
                config.EmitSound, config.SpecialLandingSound, config.ChargingRejectSound, config.BoardFullRejectSound,
                config.BagFullRejectSound, config.ChargeRecoveredSound, config.ChargeSkippedSound
            };
            Assert.That(actions, Is.EqualTo(new[] { 1100025, 1100029, 1100030, 1100089, 1100088, 1100095, 1100090 }), "各操作音效");
            Assert.That(config.MergeSounds.Concat(actions).OrderBy(id => id), Is.EqualTo(Sounds.Keys.OrderBy(id => id)),
                "配置引用的恰好是这 21 条音效");

            var texts = new TbTextConfig(Binary("tbtextconfig")).dataMap;
            var tiers = new TbBoardLandingTierConfig(Binary("tbboardlandingtierconfig")).dataMap;
            Assert.That(tiers.Keys.OrderBy(tier => tier), Is.EqualTo(new[] { 1, 2, 3 }), "三档");
            foreach (var (tier, text) in TierTexts)
            {
                Assert.That(tiers[tier].TextId, Is.EqualTo(text.Id), $"{tier} 档文本");
                Assert.That(texts[text.Id].Content.Take(2), Is.EqualTo(new[] { text.Chinese, text.English }), $"{text.Id} 中英文");
            }
        }

        /// <summary>生产组合：42、33、2 组，都在发射器掉落袋里；404→302 一档、404→301 未命中，三档只有 609→505、609→506。</summary>
        [Test]
        public void BoardFeedbackConfigProductionLandingsAreReachable()
        {
            var pieces = new TbMergePieceConfig(Binary("tbmergepiececonfig")).dataMap;
            var landings = new TbBoardLandingFeedbackConfig(Binary("tbboardlandingfeedbackconfig")).dataList;
            var tiers = landings.ToDictionary(row => (row.EmitterId, row.PieceId), row => row.Tier);

            Assert.That(landings.GroupBy(row => row.Tier).OrderBy(group => group.Key).Select(group => (group.Key, group.Count())),
                Is.EqualTo(new[] { (1, 42), (2, 33), (3, 2) }), "各档组数");
            foreach (var row in landings)
            {
                var emitter = pieces[row.EmitterId];
                Assert.That(emitter.Kind, Is.EqualTo(MergePieceKind.Emitter), $"{row.EmitterId} 是发射器");
                Assert.That(emitter.DropBag.Select(entry => entry.PieceId), Does.Contain(row.PieceId),
                    $"{row.EmitterId}→{row.PieceId} 在掉落袋里");
            }
            Assert.That(tiers[(404, 302)], Is.EqualTo(1), "404→302 一档");
            Assert.That(pieces[404].DropBag.Select(entry => entry.PieceId), Does.Contain(301), "301 在 404 的掉落袋");
            Assert.That(tiers.ContainsKey((404, 301)), Is.False, "404→301 未命中");
            Assert.That(tiers.Where(pair => pair.Value == 3).Select(pair => pair.Key).OrderBy(key => key),
                Is.EqualTo(new[] { (609, 505), (609, 506) }), "三档只有 609→505、609→506");
        }

        /// <summary>两组受控输入每项都不同；A 组带第 15 档 1100022，生成代码逐字段读回并读完缓冲区。</summary>
        [Test]
        public void BoardFeedbackConfigReadsControlledInputs()
        {
            var a = new Controlled(true, false, (15, 1), (60, 255), 1100101, BoardHapticLevel.Medium, BoardHapticLevel.Light,
                Enumerable.Range(1100008, 15).ToArray(), BoardHapticLevel.Off, new[] { 1100102, 1100103, 1100104, 1100105, 1100106, 1100107 });
            var b = new Controlled(false, true, (1, 200), (999, 2), 1100201, BoardHapticLevel.Off, BoardHapticLevel.Medium,
                new[] { 1100202, 1100203 }, BoardHapticLevel.Light, new[] { 1100204, 1100205, 1100206, 1100207, 1100208, 1100209 });
            foreach (var expected in new[] { a, b })
            {
                var buf = expected.Write();
                var config = new TbBoardFeedbackConfig(buf).Data;
                Assert.That(buf.Remaining, Is.Zero, "生成代码读完受控输入");
                expected.AssertSame(config);
            }
            Assert.That(a.MergeSounds.Last(), Is.EqualTo(1100022), "A 组第 15 档是 1100022");
        }

        private static ByteBuf Binary(string table)
            => new ByteBuf(File.ReadAllBytes(Path.Combine(Application.dataPath, $"BundleAssets/Configs/Binary/{table}.bytes")));

        private sealed class Controlled
        {
            private readonly bool m_sound, m_haptics;
            private readonly (int Duration, int Amplitude) m_light, m_medium;
            private readonly int m_emit;
            private readonly BoardHapticLevel m_tap, m_auto, m_merge;
            private readonly int[] m_others;
            public readonly int[] MergeSounds;

            public Controlled(bool sound, bool haptics, (int, int) light, (int, int) medium, int emit, BoardHapticLevel tap,
                BoardHapticLevel auto, int[] mergeSounds, BoardHapticLevel merge, int[] others)
            {
                (m_sound, m_haptics, m_light, m_medium, m_emit, m_tap, m_auto, MergeSounds, m_merge, m_others) =
                    (sound, haptics, light, medium, emit, tap, auto, mergeSounds, merge, others);
            }

            public ByteBuf Write()
            {
                var buf = new ByteBuf();
                buf.WriteSize(1);
                buf.WriteBool(m_sound);
                buf.WriteBool(m_haptics);
                buf.WriteInt(m_light.Duration);
                buf.WriteInt(m_light.Amplitude);
                buf.WriteInt(m_medium.Duration);
                buf.WriteInt(m_medium.Amplitude);
                buf.WriteInt(m_emit);
                buf.WriteInt((int)m_tap);
                buf.WriteInt((int)m_auto);
                buf.WriteSize(MergeSounds.Length);
                foreach (int sound in MergeSounds)
                    buf.WriteInt(sound);
                buf.WriteInt((int)m_merge);
                foreach (int sound in m_others)
                    buf.WriteInt(sound);
                return buf;
            }

            public void AssertSame(BoardFeedbackConfig config)
            {
                Assert.That((config.SoundEnabled, config.HapticsEnabled), Is.EqualTo((m_sound, m_haptics)), "使能");
                Assert.That((config.LightHaptic.DurationMs, config.LightHaptic.Amplitude), Is.EqualTo(m_light), "轻震");
                Assert.That((config.MediumHaptic.DurationMs, config.MediumHaptic.Amplitude), Is.EqualTo(m_medium), "中震");
                Assert.That(config.EmitSound, Is.EqualTo(m_emit), "EmitSound");
                Assert.That((config.TapEmitHaptic, config.AutoEmitHaptic, config.MergeHaptic), Is.EqualTo((m_tap, m_auto, m_merge)), "触感档位");
                Assert.That(config.MergeSounds, Is.EqualTo(MergeSounds), "MergeSounds");
                Assert.That(new[]
                {
                    config.SpecialLandingSound, config.ChargingRejectSound, config.BoardFullRejectSound, config.BagFullRejectSound,
                    config.ChargeRecoveredSound, config.ChargeSkippedSound
                }, Is.EqualTo(m_others), "其余操作音效");
            }
        }
    }
}
