using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using GameModule = GameLogic.GameModule;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// 三档特殊产物落地（spec #274 BoardLandingFeedback，票 #279）：在真实棋盘页上，按起飞时的发射器与产物在有效落地处查一次档位，
/// 命中时播 1100029 一次（不震）、落点追加来源高档粒子（1 秒收起）和分档飘字（文字、颜色、底影、皇冠取档位配置），普通落地照常。
/// 受控棋盘用正式发射器 404、405、609、804 与正式特殊落地配置，只把掉落袋收窄到要验的产物：404 袋 [301, 302]（302 为 1 档、301 未命中），
/// 405 袋 [303]（2 档，两次即耗尽），609 袋 [505, 506]（3 档），自动发射器 804 袋 [702]（1 档）。
/// 意图的时点与身份由 GameClientTests 同名用例覆盖，这里核对档位查找、声音、粒子、飘字、锁格与中断。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int SOUND_SPECIAL_LANDING = 1100029;
    private const int LANDING_FILLER_ROW = 3;
    // 受控棋盘第 1 行：404 在左上角、609 在右上角，旁边各一枚填充，产物落到第 2 行的边列（飘字要横向挪进页面）；405 在中间。
    private const int LD_404 = 0, LD_405 = 3, LD_609 = 6;
    private static readonly int[] s_landingRowFillers = { 1, 5 };

    /// <summary>
    /// 正式配置下逐个发射：404 连点两次（两枚同时在飞，一枚 301 未命中、一枚 302 命中 1 档），落地前没有特殊声、字与粒子，
    /// 各自落地后只有 302 的落点播 1100029、粒子和青字蓝影「神奇」；起飞各轻震一次，落地不再震。405 两次即耗尽，两枚 303 都是粉字紫影 2 档。
    /// 609 两枚同时在飞时把 609 换走，505 与 506 仍按原发射器命中 3 档、橙字加皇冠。自动发射器 804 补位 702 命中 1 档、不震。
    /// 合成 313 出 314 的额外掉落不算。粒子 1 秒后收起；装饰在播时棋盘已空闲（不延长锁格）。逐条组合另由 GameClientTests 与掉落袋对照。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLandingFeedbackPlaysEachTierOnce() => Run(OnLandingBoard(BoardLandingFeedbackTierSteps, true));

    private static IEnumerator BoardLandingFeedbackTierSteps(IMergeBoardSession session, FeedbackLog log, LandingLog landings)
    {
        using var commits = new CommitLog(session);
        // 404：一枚未命中、一枚 1 档。
        var mark = log.Mark();
        yield return Tap(LD_404);
        PressCell(LD_404, false).Release();
        PressCell(LD_404, false).Release();
        Assert.That(commits.Commits.Count(commit => commit.Command.Kind == MergeCommandType.TapEmitter), Is.EqualTo(2), "404 连点两次");
        AssertNoSpecialYet(log, mark, landings, "404 落地前");
        yield return WaitFor(() => landings.Records.Count == 2, "404 两枚落地");
        var byPiece = landings.Records.ToDictionary(record => record.Feedback.Piece);
        Assert.That(byPiece.Keys, Is.EquivalentTo(new[] { 301, 302 }), "404 产出 301 与 302");
        Assert.That(byPiece[301].Tier, Is.Zero, "404→301 未命中");
        Assert.That(byPiece[302].Tier, Is.EqualTo(1), "404→302 命中 1 档");
        Assert.That(PlaysHighTier(byPiece[301].Feedback.Cell), Is.False, "未命中的落点没有高档粒子");
        Assert.That(PlaysHighTier(byPiece[302].Feedback.Cell), Is.True, "命中的落点有高档粒子");
        AssertTips(new[] { (1, byPiece[302].Feedback.Cell) }, "404");
        yield return AssertSpecialSounds(log, mark, 1, "404");
        Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(2), "404：起飞各轻震一次，落地不再震");
        yield return WaitForIdle();
        Assert.That(LandingTips().Length, Is.EqualTo(1), "装饰在播时棋盘已空闲（不延长锁格）");
        Assert.That(PlaysHighTier(byPiece[302].Feedback.Cell), Is.True, "空闲时粒子仍在播");
        yield return CaptureSequence("board-landing-feedback-404", 3, 0.25f);
        yield return new WaitForSeconds(1f);
        Assert.That(PlaysHighTier(byPiece[302].Feedback.Cell), Is.False, "粒子 1 秒后收起");
        yield return WaitFor(() => LandingTips().Length == 0, "飘字播完收起", 3);

        // 405：两次即耗尽，两枚 2 档。
        landings.Records.Clear();
        mark = log.Mark();
        yield return Tap(LD_405);
        PressCell(LD_405, false).Release();
        PressCell(LD_405, false).Release();
        Assert.That(commits.Commits.Last().Events.Any(item => item.Kind == MergeEventKind.EmitterDepleted), Is.True, "405 第二次耗尽");
        AssertNoSpecialYet(log, mark, landings, "405 落地前");
        yield return WaitFor(() => landings.Records.Count == 2, "405 两枚落地");
        Assert.That(landings.Records.Select(record => (record.Feedback.EmitterId, record.Feedback.Piece, record.Tier)),
            Is.EqualTo(Enumerable.Repeat((405, 303, 2), 2)), "405→303 耗尽后仍按原发射器命中 2 档");
        AssertTips(landings.Records.Select(record => (2, record.Feedback.Cell)).ToArray(), "405");
        yield return CaptureSequence("board-landing-feedback-405", 3, 0.25f);
        yield return AssertSpecialSounds(log, mark, 2, "405");
        Assert.That(log.HapticsSince(mark), Has.Length.EqualTo(2), "405：落地不震");
        yield return WaitForIdle();
        Assert.That(session.State.Cells[LD_405], Is.Not.EqualTo(405), "405 已耗尽换成别的棋子");
        yield return WaitFor(() => LandingTips().Length == 0, "405 飘字播完收起", 3);

        // 609：两枚同时在飞时把 609 换走。
        landings.Records.Clear();
        mark = log.Mark();
        yield return Tap(LD_609);
        PressCell(LD_609, false).Release();
        PressCell(LD_609, false).Release();
        int filler = LANDING_FILLER_ROW * session.Rules.Width + 3;
        yield return Drag(LD_609, filler);
        Assert.That(session.State.Cells[filler], Is.EqualTo(609), "起飞后 609 被换走");
        yield return WaitFor(() => landings.Records.Count == 2, "609 两枚落地");
        Assert.That(landings.Records.Select(record => (record.Feedback.EmitterId, record.Tier)), Is.EqualTo(Enumerable.Repeat((609, 3), 2)),
            "换位后仍按原发射器命中 3 档");
        Assert.That(landings.Records.Select(record => record.Feedback.Piece), Is.EquivalentTo(new[] { 505, 506 }), "609 产出 505 与 506");
        AssertTips(landings.Records.Select(record => (3, record.Feedback.Cell)).ToArray(), "609");
        yield return CaptureSequence("board-landing-feedback-609", 3, 0.25f);
        yield return AssertSpecialSounds(log, mark, 2, "609");
        yield return WaitForIdle();

        // 804：腾出一个邻格，自动补位 702。
        landings.Records.Clear();
        mark = log.Mark();
        int last = session.State.Cells.Count - 1;
        int empty = Enumerable.Range(0, last).First(cell => session.State.States[cell] == CellState.Empty);
        yield return Drag(last - 1, empty);
        yield return WaitFor(() => landings.Records.Count == 1, "自动补位一枚落地");
        Assert.That(landings.Records.Single().Feedback.Command, Is.EqualTo(MergeCommandType.AutoEmit), "自动补位");
        Assert.That((landings.Records.Single().Feedback.EmitterId, landings.Records.Single().Feedback.Piece, landings.Records.Single().Tier),
            Is.EqualTo((804, 702, 1)), "804→702 命中 1 档");
        yield return AssertSpecialSounds(log, mark, 1, "804");
        Assert.That(log.HapticsSince(mark), Is.Empty, "自动补位与落地都不震");
        yield return WaitForIdle();

        // 合成的额外掉落不算发射。
        landings.Records.Clear();
        mark = log.Mark();
        int p313 = Enumerable.Range(0, session.State.Cells.Count).First(cell => session.State.Cells[cell] == 313);
        MergeRelease(p313, p313 + 1);
        Assert.That(commits.Commits.Last().Events.Any(item => item.Kind == MergeEventKind.PieceSpawned), Is.True, "合成出 314 有额外掉落");
        yield return WaitForIdle();
        yield return Frames(10);
        Assert.That(landings.Records, Is.Empty, "合成额外掉落不查特殊落地");
        Assert.That(log.SoundsSince(mark).Where(item => item.SoundId == SOUND_SPECIAL_LANDING), Is.Empty, "合成没有特殊落地音效");
        AssertBoard(session.State);
        yield return CaptureSettled("board-landing-feedback-after");
    }

    /// <summary>
    /// 三档按中文、英文各连拍一次（Time.timeScale 0.5，每 0.22 秒真实时间一帧 ≈ 游戏 0.11 秒，同来源基准的慢放间隔）：
    /// 起飞前、飞行、落地、飘字放大与粒子、飘字停留与渐隐，命名 board-landing-tier{档}-{语言}-NN，供与 src-47-01/02/03 并排。
    /// 英文为 Magical、So Lucky、Unbelievable，文字不截断。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLandingFeedbackCapturesEachTierInBothLanguages() =>
        Run(OnLandingBoard(BoardLandingFeedbackCaptureSteps, false));

    private static IEnumerator BoardLandingFeedbackCaptureSteps(IMergeBoardSession session, FeedbackLog log, LandingLog landings)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var (locale, name) in new[] { (LocalAreaType.CN, "cn"), (LocalAreaType.EN, "en") })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return null;
                foreach (var (emitter, tier) in new[] { (LD_404, 1), (LD_405, 2), (LD_609, 3) })
                {
                    yield return SelectEmitter(emitter);
                    landings.Records.Clear();
                    Time.timeScale = 0.5f;
                    try
                    {
                        PressCell(emitter, false).Release();
                        yield return CaptureSequence($"board-landing-tier{tier}-{name}", 14, 0.22f);
                    }
                    finally
                    {
                        Time.timeScale = 1f;
                    }
                    yield return WaitFor(() => landings.Records.Count == 1, $"{name} {tier} 档落地");
                    Assert.That(landings.Records.Single().Tier, Is.EqualTo(tier), $"{name}：{tier} 档");
                    var tip = LandingTips().LastOrDefault();
                    if (tip != null)
                    {
                        Assert.That(tip.Text, Is.EqualTo(G.R(TbBoardLandingTierConfig.DataMap[tier].TextId)), $"{name} {tier} 档文字");
                        Assert.That(tip.Text, Is.Not.Empty);
                    }
                    yield return WaitForIdle();
                    yield return WaitFor(() => LandingTips().Length == 0, "飘字播完", 3);
                }
            }
        }
        finally
        {
            Time.timeScale = 1f;
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    /// <summary>
    /// 中断与异常：产物在飞时切后台、快照恢复、关页重开，之后没有特殊声、字、粒子，也不补。落地后 1 秒内把落点的棋子换走，粒子随即收起。
    /// 特殊落地音效换成音效表里没有的 ID（资源缺失）：记加载失败，粒子与飘字照常，棋盘照常空闲。关音效：没有声音请求，粒子与飘字照常。
    /// 每步之后棋盘与逻辑一致，没有重复兑现。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLandingFeedbackNeverReplaysAfterInterrupts() =>
        Run(OnLandingBoard(BoardLandingFeedbackInterruptSteps, false));

    private static IEnumerator BoardLandingFeedbackInterruptSteps(IMergeBoardSession session, FeedbackLog log, LandingLog landings)
    {
        var modes = new[] { "切后台", "快照恢复", "关页" };
        for (int i = 0; i < modes.Length; i++)
        {
            yield return SelectEmitter(LD_609);
            landings.Records.Clear();
            var mark = log.Mark();
            PressCell(LD_609, false).Release();
            Assert.That(EmitterProductFlying(), Is.True, $"{modes[i]}：产物在飞");
            yield return Interrupt(session, i);
            yield return WaitForIdle();
            yield return Frames(30);
            Assert.That(landings.Records, Is.Empty, $"{modes[i]}：没有落地查档");
            Assert.That(log.SoundsSince(mark).Where(item => item.SoundId == SOUND_SPECIAL_LANDING), Is.Empty, $"{modes[i]}：没有特殊落地音效");
            Assert.That(LandingTips(), Is.Empty, $"{modes[i]}：没有飘字");
            Assert.That(Enumerable.Range(0, session.State.Cells.Count).Where(PlaysHighTier), Is.Empty, $"{modes[i]}：没有高档粒子");
            AssertBoard(session.State);
        }

        // 同格换棋子：落地后马上把落点的 3 档棋子换走。
        yield return SelectEmitter(LD_609);
        landings.Records.Clear();
        PressCell(LD_609, false).Release();
        yield return WaitFor(() => landings.Records.Count == 1, "609 落地");
        int cell = landings.Records.Single().Feedback.Cell;
        Assert.That(PlaysHighTier(cell), Is.True, "落点在播高档粒子");
        yield return WaitForIdle();
        int filler = LANDING_FILLER_ROW * session.Rules.Width + 2;
        yield return Drag(cell, filler);
        Assert.That(session.State.Cells[cell], Is.Not.EqualTo(landings.Records.Single().Feedback.Piece), "落点换了棋子");
        Assert.That(PlaysHighTier(cell), Is.False, "换了棋子，粒子随即收起");
        Assert.That(PlaysHighTier(filler), Is.False, "换走的棋子不带走粒子");
        Assert.That(landings.Records, Has.Count.EqualTo(1), "没有重复查档");
        yield return WaitForIdle();
        yield return WaitFor(() => LandingTips().Length == 0, "飘字播完收起", 3);

        // 资源缺失与关音效。
        var production = BoardFeedbackConfigMgr.Instance.Settings.Config;
        foreach (var (what, missing, sound) in new[] { ("音效缺失", true, true), ("关音效", false, false) })
        {
            var config = production.DeepCopy();
            if (missing)
                config.SpecialLandingSound = 1100022;
            config.SoundEnabled = sound;
            MergeFeedbackOutput.OverrideForTests(Feedback(config));
            try
            {
                yield return SelectEmitter(LD_609);
                landings.Records.Clear();
                var mark = log.Mark();
                PressCell(LD_609, false).Release();
                yield return WaitFor(() => landings.Records.Count == 1, $"{what}：落地");
                Assert.That(landings.Records.Single().Tier, Is.EqualTo(3), $"{what}：命中 3 档");
                Assert.That(LandingTips(), Has.Length.EqualTo(1), $"{what}：飘字照常");
                Assert.That(PlaysHighTier(landings.Records.Single().Feedback.Cell), Is.True, $"{what}：粒子照常");
                yield return WaitForIdle();
                yield return Frames(10);
                var special = log.SoundsSince(mark).Where(item => item.SoundId != production.EmitSound).ToArray();
                if (missing)
                    Assert.That(special.Select(item => (item.SoundId, item.Outcome)), Is.EqualTo(new[]
                    {
                        (1100022, MergeSoundOutcome.Requested), (1100022, MergeSoundOutcome.Failed)
                    }), $"{what}：记加载失败");
                else
                    Assert.That(log.SoundsSince(mark), Is.Empty, $"{what}：没有声音请求");
                AssertBoard(session.State);
                yield return CaptureSettled($"board-landing-feedback-{(missing ? "missing-sound" : "mute")}");
            }
            finally
            {
                MergeFeedbackOutput.OverrideForTests(null);
            }
        }
    }

    /// <summary>
    /// 长屏 1220×2656 与短屏 1080×1920：边列落点的飘字（含 3 档皇冠）整条在画面内、横向挪进页面；飘字在播时按下落点格子中心命中的仍是格子
    /// （飘字不挡输入）。取图 board-landing-screen-{宽}x{高}。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLandingFeedbackFitsLongAndShortScreens() => Run(BoardLandingScreenSteps());

    private static IEnumerator BoardLandingScreenSteps()
    {
        yield return LoadLogin();
        foreach (var size in new[] { new Vector2Int(1220, 2656), new Vector2Int(1080, 1920) })
        {
            var target = new RenderTexture(size.x, size.y, 24) { name = $"board-landing-screen-{size.x}x{size.y}" };
            var cameras = Camera.allCameras;
            try
            {
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                yield return OnLandingBoard((session, log, landings) => BoardLandingScreenStep(session, landings, target), false);
            }
            finally
            {
                foreach (var camera in cameras.Where(camera => camera != null))
                    camera.targetTexture = null;
                target.Release();
                Object.Destroy(target);
            }
        }
    }

    private static IEnumerator BoardLandingScreenStep(IMergeBoardSession session, LandingLog landings, RenderTexture target)
    {
        // 飘字横向挪进页面后可以正好贴着画面边缘：放宽 1 像素。
        var viewport = new Rect(-1, -1, target.width + 2, target.height + 2);
        var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
        foreach (var (emitter, tier) in new[] { (LD_404, 1), (LD_609, 3) })
        {
            yield return SelectEmitter(emitter);
            landings.Records.Clear();
            PressCell(emitter, false).Release();
            yield return WaitFor(() => landings.Records.Count == 1, $"{target.name}：{tier} 档落地");
            yield return null;
            int cell = landings.Records.Single().Feedback.Cell;
            Assert.That(cell % session.Rules.Width, Is.EqualTo(emitter == LD_404 ? 0 : session.Rules.Width - 1), $"{target.name}：落在边列");
            var tip = LandingTips().Single();
            var parts = new List<GameObject> { tip.gameObject };
            if (tip.CrownShown)
                parts.AddRange(tip.gameObject.GetComponentsInChildren<Image>().Select(image => image.gameObject));
            yield return new WaitForSeconds(0.25f);
            foreach (var part in parts)
                Assert.That(Contains(viewport, ScreenRect(part, camera)), Is.True,
                    $"{target.name}：{tier} 档 {part.name} {ScreenRect(part, camera)} 在画面内");
            Assert.That(tip.CrownShown, Is.EqualTo(tier == 3), $"{target.name}：{tier} 档皇冠");
            Assert.That(RaycastTop(CellCenter(cell)).transform.IsChildOf(Find($"MergeCell{cell}").transform), Is.True,
                $"{target.name}：飘字不挡落点的输入");
            Debug.Log($"[BoardLandingFeedback] {target.name} tier={tier} cell={cell} tip={ScreenRect(tip.gameObject, camera)} " +
                      $"board={Find("m_rectBoard").transform.localScale.x:0.000}");
            yield return CaptureTarget(target, $"{target.name}-tier{tier}");
            yield return WaitForIdle();
            yield return WaitFor(() => LandingTips().Length == 0, "飘字播完", 3);
        }
    }

    /// <summary>选中发射器（第一下只选中）；已经选中时不再点。</summary>
    private static IEnumerator SelectEmitter(int cell)
    {
        if (Exists("m_tfChoose") && Vector2.Distance(ScreenCenter(Find("m_tfChoose")), CellCenter(cell)) < 1f)
            yield break;
        yield return Tap(cell);
    }

    /// <summary>有发射器产物在飞（飞行层里有借出的棋子节点）。</summary>
    private static bool EmitterProductFlying() => Settling();

    /// <summary>这一格的高档落地粒子在播。</summary>
    private static bool PlaysHighTier(int cell) => CellNode(cell, "m_goHighTierLanding").activeSelf;

    /// <summary>正在播的特殊落地飘字。</summary>
    private static MergeLandingTip[] LandingTips() =>
        ((MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>()).PlayingLandingTips.ToArray();

    /// <summary>落地前：没有特殊落地音效、没有查档、没有飘字。</summary>
    private static void AssertNoSpecialYet(FeedbackLog log, (int Sounds, int Haptics) mark, LandingLog landings, string what)
    {
        Assert.That(landings.Records, Is.Empty, $"{what}：没有落地查档");
        Assert.That(log.SoundsSince(mark).Where(item => item.SoundId == SOUND_SPECIAL_LANDING), Is.Empty, $"{what}：没有特殊落地音效");
        Assert.That(LandingTips(), Is.Empty, $"{what}：没有飘字");
    }

    /// <summary>自 <paramref name="mark"/> 起特殊落地音效发起 <paramref name="count"/> 次，都实际起播（等最多 3 秒）。</summary>
    private static IEnumerator AssertSpecialSounds(FeedbackLog log, (int Sounds, int Haptics) mark, int count, string what)
    {
        MergeSoundRecord[] Special() => log.SoundsSince(mark).Where(item => item.SoundId == SOUND_SPECIAL_LANDING).ToArray();
        yield return WaitFor(() => Special().Count(item => item.Outcome != MergeSoundOutcome.Requested) >= count,
            $"{what}：{count} 条特殊落地音效都有去向", 3);
        Assert.That(Special().Select(item => item.Outcome), Is.EquivalentTo(
            Enumerable.Repeat(MergeSoundOutcome.Requested, count).Concat(Enumerable.Repeat(MergeSoundOutcome.Started, count))),
            $"{what}：1100029 各发起一次并实际起播");
    }

    /// <summary>
    /// 正在播的飘字与 <paramref name="expected"/>（档位、落点）一一对应：文字、颜色、底影、皇冠取档位配置，
    /// 位置在落点上方（横向挪进页面后与落点相差不超过半条飘字宽）。
    /// </summary>
    private static void AssertTips((int Tier, int Cell)[] expected, string what)
    {
        var tips = LandingTips();
        Assert.That(tips, Has.Length.EqualTo(expected.Length), $"{what}：飘字条数");
        foreach (var (tier, cell) in expected)
        {
            var config = TbBoardLandingTierConfig.DataMap[tier];
            var cellRect = (RectTransform)Find($"MergeCell{cell}").transform;
            var tip = tips.OrderBy(item => Vector3.Distance(item.rectTransform.position, cellRect.position)).First();
            Assert.That(tip.Text, Is.EqualTo(G.R(config.TextId)), $"{what}：{tier} 档文字");
            Assert.That((Color32)tip.TextColor, Is.EqualTo(new Color32((byte)config.TextColor.R, (byte)config.TextColor.G,
                (byte)config.TextColor.B, 255)), $"{what}：{tier} 档文字颜色");
            Assert.That((Color32)tip.UnderlayColor, Is.EqualTo(new Color32((byte)config.UnderlayColor.R, (byte)config.UnderlayColor.G,
                (byte)config.UnderlayColor.B, 255)), $"{what}：{tier} 档底影颜色");
            Assert.That(tip.CrownShown, Is.EqualTo(config.ShowCrown), $"{what}：{tier} 档皇冠");
            var local = cellRect.InverseTransformPoint(tip.rectTransform.position);
            Assert.That(Mathf.Abs(local.x), Is.LessThanOrEqualTo(tip.rectTransform.rect.width / 2 + 1), $"{what}：{tier} 档飘字横向在落点附近");
            Assert.That(local.y, Is.GreaterThanOrEqualTo(-1f), $"{what}：{tier} 档飘字在落点上方");
        }
    }

    /// <summary>
    /// 在特殊落地的受控棋盘上执行 <paramref name="steps"/>：开页前接上声震记录端与落地记录端，结束后都恢复。
    /// <paramref name="withMiss"/> 为真时 404 的袋是 [301, 302]（一枚未命中），否则只有 [302]。
    /// </summary>
    private static IEnumerator OnLandingBoard(Func<IMergeBoardSession, FeedbackLog, LandingLog, IEnumerator> steps, bool withMiss)
    {
        yield return LoadLogin();
        var log = new FeedbackLog();
        var landings = new LandingLog();
        try
        {
            yield return OnPointerBoard(session => steps(session, log, landings),
                (production, tables) => ArrangeLandingBoard(production, tables, withMiss));
        }
        finally
        {
            MergeFeedbackOutput.OverrideForTests(null);
            landings.Dispose();
            log.Dispose();
        }
    }

    /// <summary>
    /// 特殊落地的受控棋盘（7 列）：第 1 行 404、填充、空、405、空、填充、609；第 2、3 行空（产物落在这里）；其余铺满填充棋子，
    /// 只在第 4 行放一对 313（合成出 314 必有额外掉落）；右下角是自动发射器 804，邻格都是填充（开页不补位）。
    /// </summary>
    private static void ArrangeLandingBoard(MergeRules production, MergeRuleSources tables, bool withMiss)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        int count = production.Width * production.Height, last = count - 1;
        var filler = production.Pieces.Values.OrderBy(piece => piece.Id)
            .First(piece => piece.Kind == PieceKind.Product && piece.MergeResultId == 0);
        MergeEmitterRule Bag(MergePiece piece, int uses, int depleted, params int[] products) => new(mode: piece.Emitter.Mode,
            dropBag: products.Select(id => new PieceCount(id, 1)).ToArray(), usesPerLayer: uses, layers: 1, chargeSeconds: 600,
            skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: depleted);
        var bags = new Dictionary<int, MergeEmitterRule>
        {
            [404] = Bag(production.Pieces[404], 40, 0, withMiss ? new[] { 301, 302 } : new[] { 302 }),
            [405] = Bag(production.Pieces[405], 2, filler.Id, 303),
            [609] = Bag(production.Pieces[609], 40, 0, 505, 506),
            [804] = Bag(production.Pieces[804], 1, 0, 702)
        };
        Assert.That(production.Pieces[804].Emitter.Mode, Is.EqualTo(EmitMode.Auto), "804 是自动发射器");
        // 合成出 314 必掉一枚 32（掉落按合成结果查表，正式表按权重可能不掉）。
        var drop = new[] { new PieceDrop(production.Pieces[314].AfterMergeDrops.First(entry => entry.PieceId != 0 && entry.PieceId != 314).PieceId, 1, 0) };
        tables.Pieces = production.Pieces.Values.OrderBy(piece => piece.Id)
            .Select(piece => bags.TryGetValue(piece.Id, out var bag) ? WithRules(piece, piece.AfterMergeDrops, bag)
                : piece.Id == 314 ? WithRules(piece, drop, piece.Emitter) : piece).ToArray();
        int pair = LANDING_FILLER_ROW * production.Width;
        ArrangeCells(production, tables, index => index switch
        {
            LD_404 => (404, CellState.Normal),
            LD_405 => (405, CellState.Normal),
            LD_609 => (609, CellState.Normal),
            _ when s_landingRowFillers.Contains(index) => (filler.Id, CellState.Normal),
            _ when index == last => (804, CellState.Normal),
            _ when index == pair || index == pair + 1 => (313, CellState.Normal),
            < 21 => (0, CellState.Empty),
            _ => (filler.Id, CellState.Normal)
        });
    }

    /// <summary>落地记录端：订阅 <see cref="MergeFeedbackOutput.LandingRecorded"/>，Dispose 时退订。</summary>
    internal sealed class LandingLog : IDisposable
    {
        public List<(MergeFeedback Feedback, int Tier)> Records { get; } = new();

        public LandingLog() => MergeFeedbackOutput.LandingRecorded += OnLanding;

        private void OnLanding(MergeFeedback feedback, int tier) => Records.Add((feedback, tier));

        public void Dispose() => MergeFeedbackOutput.LandingRecorded -= OnLanding;
    }
}
