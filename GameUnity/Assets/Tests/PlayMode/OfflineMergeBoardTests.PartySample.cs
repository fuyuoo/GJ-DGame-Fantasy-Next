using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 升级派对样片（spec #595、票 #597）：固定棋盘上把 30 格拖到 31 格合出 7 级，升级 12 件；棋盘与策划版录制脚本一致。
/// 画面和声音都来自正式部件 <see cref="MergePartyShow"/>，这里只有固定棋盘、录制和临时静音棋盘音乐。
/// 目录 <see cref="PARTY_CAPTURE"/> 存在时按 1080×2400 录画面、声音和逐帧时刻，不存在时只跑断言。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string PARTY_CAPTURE = "Library/DGame.PartyCapture";
    private const int PARTY_FROM = 30, PARTY_AT = 31, PARTY_COUNT = 12;
    // 紧挨触发格的一件和最远的一件。
    private const int PARTY_NEAR = 32, PARTY_FAR = 1;

    private static readonly Dictionary<int, int> s_partyBoard = new()
    {
        [PARTY_FROM] = 306, [PARTY_AT] = 306, [PARTY_FAR] = 301, [5] = 501, [9] = 701, [13] = 302, [15] = 501, [24] = 901,
        [PARTY_NEAR] = 702, [36] = 902, [41] = 301, [46] = 501, [52] = 701, [60] = 302, [3] = 304, [21] = 505, [38] = 404, [44] = 704,
        [58] = 406, [62] = 601
    };

    [UnityTest]
    public IEnumerator PartySamplePlaysOnTheFixedBoard()
    {
        bool capturing = Directory.Exists(PARTY_CAPTURE);
        var target = capturing ? new RenderTexture(1080, 2400, 24) { name = "party-sample" } : null;
        var cameras = Camera.allCameras;
        return Run(Steps());

        IEnumerator Steps()
        {
            yield return LoadLogin();
            float music = GameModule.AudioModule.MusicVolume;
            try
            {
                cameras = Camera.allCameras;
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                yield return OnPointerBoard(session => PartySampleSteps(session, target), ArrangePartyBoard);
            }
            finally
            {
                GameModule.AudioModule.MusicVolume = music;
                foreach (var camera in cameras.Where(camera => camera != null))
                    camera.targetTexture = null;
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
            }
        }
    }

    // 第 1 天就开放派对；订单用第 4 天的，和策划版录像里的订单一致。
    private static void ArrangePartyBoard(MergeRules production, MergeRuleSources tables)
    {
        var defaults = production.Settings;
        tables.Settings = new MergeSettings(defaults.StaminaMax, defaults.StaminaRecoverSeconds, defaults.EmitterStaminaCost,
            defaults.AutoEmitterStaminaCost, defaults.InitialStamina, defaults.InitialGold, defaults.InitialDiamond,
            defaults.SkipChargePrices, defaults.SkipChargeMinPrice, defaults.BackpackInitialSlots, defaults.BackpackMaxSlots,
            defaults.CommandTimeToleranceSeconds, defaults.ActiveOrderLimit, defaults.OrderGoldPerLevelOne, defaults.BubblePopGold,
            Array.Empty<OpeningMerge>(), firstEmission: null, partyUnlockDay: 1, defaults.PartyTriggerLevel, defaults.PartyTargetLevel);
        tables.Days = new[] { new MergeDay(1, Array.Empty<RewardEntry>(), production.Days[3].OrderIds) };
        tables.Schedules = production.Schedules.Where(item => item.Key == 1).Select(item => item.Value).ToArray();
        ArrangeCells(production, tables, index =>
            s_partyBoard.TryGetValue(index, out int piece) ? (piece, CellState.Normal) : (0, CellState.Empty));
    }

    private static IEnumerator PartySampleSteps(IMergeBoardSession session, RenderTexture target)
    {
        var board = IntroBoard();
        board.StageSource = board.PartyStageOf;
        using var log = target == null ? null : new PartyLog(board, target);
        if (log != null)
            yield return log.Wait(1.5f);

        var from = CellCenter(PARTY_FROM);
        var pointer = ScreenPointer.Press(from, Find($"MergeCell{PARTY_FROM}"));
        for (int step = 1; step <= 12; step++)
        {
            pointer.MoveTo(Vector2.Lerp(from, CellCenter(PARTY_AT), step / 12f));
            log?.Frame();
            yield return null;
        }
        pointer.Release();
        log?.Mark("merge");
        float merged = Time.time;
        Assert.That(session.State.Cells[PARTY_AT], Is.EqualTo(307), "合出 7 级");
        Assert.That(board.Idle, Is.False, "派对期间整盘锁定");

        var config = MergePartyShowConfigMgr.Instance.Config;
        float music = GameModule.AudioModule.MusicVolume;
        bool muted = false, swappedNear = false;
        while (!board.Idle)
        {
            Assert.That(Time.time - merged, Is.LessThan(config.StartDelaySeconds + config.TotalSeconds + 1), "派对按时结束");
            var party = board.Party;
            if (!muted && party is { Age: >= 0 })
            {
                muted = true;
                GameModule.AudioModule.MusicVolume = 0;
                Assert.That(Time.time - merged, Is.InRange(config.StartDelaySeconds - 0.01f, config.StartDelaySeconds + 0.1f), "合成后按配置的延迟起播");
            }
            if (!swappedNear && party is { Count: > 0 })
            {
                swappedNear = true;
                Assert.That(party.Count, Is.LessThan(PARTY_COUNT), "近的先升级");
                Assert.That(IconName(PARTY_FAR), Is.EqualTo(TbMergePieceIcon(301)), "声波还没到的棋子不变");
            }
            log?.Frame();
            yield return null;
        }
        GameModule.AudioModule.MusicVolume = music;
        log?.Mark("end");
        Assert.That(swappedNear, Is.True, "有棋子升级");
        Assert.That(session.State.Cells[PARTY_NEAR], Is.EqualTo(703));
        AssertBoard(session.State);
        if (log != null)
            yield return log.Wait(1.5f);
    }

    /// <summary>
    /// 派对画面在起播延迟里就已创建好：从合成到派对开始、以及派对结束之后，它的任何图、网格和文字都不能露出来，订单栏照常显示。
    /// 每帧在画完时核对，刚创建的那一帧也算。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyStaysHiddenBeforeItStartsAndAfterItEnds()
    {
        return Run(Steps());

        IEnumerator Steps()
        {
            // 延迟比正式配置长，画面创建后到开始前有足够多的帧；全长缩到最后一件刚好播完。
            using var scope = MergePartyShowConfigMgr.OverrideForTests(new GameProto.MergePartyShowConfig
            {
                StartDelaySeconds = 1, TotalSeconds = 3.6f, WaveStartSeconds = 1, WaveSeconds = 1, SwapDelaySeconds = 0.2f
            });
            yield return LoadLogin();
            yield return OnPointerBoard(PartyHiddenSteps, ArrangePartyBoard);
        }
    }

    private static IEnumerator PartyHiddenSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        board.StageSource = board.PartyStageOf;
        int cards = OrderCards().Length;
        Assert.That(cards, Is.GreaterThan(0), "有订单卡");
        var frameEnd = new WaitForEndOfFrame();

        var pointer = ScreenPointer.Press(CellCenter(PARTY_FROM), Find($"MergeCell{PARTY_FROM}"));
        pointer.MoveTo(CellCenter(PARTY_AT));
        pointer.Release();
        Assert.That(session.State.Cells[PARTY_AT], Is.EqualTo(307), "合出 7 级");

        int waited = 0, played = 0;
        while (!board.Idle)
        {
            yield return frameEnd;
            if (board.Party is { Age: >= 0 })
            {
                played++;
                Assert.That(PartyGraphics(), Is.Not.Empty, "派对开始后画面显示");
                continue;
            }
            if (played > 0)
                break;
            AssertPartyHidden("派对开始前");
            if (board.Party != null)
                waited++;
        }
        Assert.That(waited, Is.GreaterThan(5), "画面创建后、派对开始前查过多帧");
        Assert.That(played, Is.GreaterThan(5), "派对播过");
        for (float until = Time.time + 0.5f; Time.time < until;)
        {
            yield return frameEnd;
            AssertPartyHidden("派对结束后");
        }

        void AssertPartyHidden(string when)
        {
            Assert.That(PartyGraphics(), Is.Empty, when + "派对画面不露出来");
            Assert.That(OrderCards(), Has.Length.EqualTo(cards), when + "订单栏照常显示");
        }
    }

    // 派对画面里激活着的图、网格和文字。按实例名找，不经 MergeBoardUI.Party：加载完、还没登记到界面的那一刻也要查到。
    private static string[] PartyGraphics() => UnityEngine.Object.FindObjectsOfType<Graphic>()
        .Where(graphic => graphic.GetComponentsInParent<RectTransform>().Any(node => node.name.StartsWith(nameof(MergePartyShow))))
        .Select(graphic => graphic.name).ToArray();

    private static string TbMergePieceIcon(int piece) => GameProto.TbMergePieceConfig.DataMap[piece].Icon;

    /// <summary>录制：画面与声音交给 <see cref="StarCapture"/>，这里按同一时钟逐帧记派对时刻、件数、顶点数和帧耗。</summary>
    private sealed class PartyLog : IDisposable
    {
        private readonly MergeBoardUI m_board;
        private readonly StarCapture m_capture;
        private readonly StreamWriter m_lines = File.CreateText(PARTY_CAPTURE + "/party.csv");
        private readonly double m_start;
        private readonly (int VSync, int FrameRate) m_pace = (QualitySettings.vSyncCount, Application.targetFrameRate);

        public PartyLog(MergeBoardUI board, RenderTexture target)
        {
            m_board = board;
            // 目录里有 perf 文件时只量帧耗，不读回画面，免得把录制的开销算进去。
            if (!File.Exists(PARTY_CAPTURE + "/perf"))
            {
                m_capture = UnityEngine.Object.FindObjectOfType<AudioListener>().gameObject.AddComponent<StarCapture>();
                m_capture.Begin(target, PARTY_CAPTURE);
            }
            else
            {
                // 不等垂直同步，帧间隔才等于一帧的实际开销。
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }
            m_start = Time.realtimeSinceStartupAsDouble;
        }

        public void Frame() => Mark("");

        public void Mark(string name)
        {
            var paints = m_board.Party == null ? Array.Empty<MergePartyPaint>()
                : m_board.Party.gameObject.GetComponentsInChildren<MergePartyPaint>();
            int graphics = m_board.Party == null ? 0 : m_board.Party.gameObject.GetComponentsInChildren<Graphic>().Length;
            int materials = m_board.Party == null ? 0 : m_board.Party.gameObject.GetComponentsInChildren<Graphic>()
                .Select(graphic => graphic.materialForRendering).Distinct().Count();
            m_lines.WriteLine(string.Join(",", new[]
            {
                name, Number(Time.realtimeSinceStartupAsDouble - m_start), Number(m_board.Party?.Age ?? -1),
                Number(m_board.Party?.Count ?? 0), Number(Time.unscaledDeltaTime * 1000), Number(paints.Sum(paint => paint.VertexCount)),
                Number(graphics), Number(materials)
            }));
        }

        public IEnumerator Wait(float seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                Frame();
                yield return null;
            }
        }

        public void Dispose()
        {
            m_lines.Dispose();
            (QualitySettings.vSyncCount, Application.targetFrameRate) = m_pace;
            if (m_capture != null)
                m_capture.Finish();
        }

        private static string Number(double value) => value.ToString("0.#####", CultureInfo.InvariantCulture);
    }
}
