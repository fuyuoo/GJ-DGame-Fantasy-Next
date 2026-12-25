using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 领取应援礼盒后的开盒与发奖飞行（spec #588，票 #593）：画面上什么时候开盒、归位、起飞、落地，期间锁定，中断后直接是结果。
/// 排期的计算、订单跟着落地更新由 GameClientTests 的 AssistCases 验证。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 取图的时刻（领取后的秒数），与策划版取图脚本相同。
    private static readonly float[] s_giftShots =
    {
        0.05f, 0.1f, 0.2f, 0.3f, 0.5f, 0.7f, 0.9f, 1.1f, 1.3f, 1.4f, 1.5f, 1.7f, 2f, 2.1f, 2.2f, 2.3f, 2.4f, 2.53f, 2.7f, 2.8f, 2.95f, 3.1f, 3.3f,
        3.35f, 3.4f, 3.5f, 3.6f, 3.8f, 4f, 4.1f, 4.2f, 4.3f
    };

    /// <summary>
    /// 三档屏幕各领一盒：三件落到棋盘、其余进临时奖励仓。每帧核对：落地前目标格是空的，落地后格子和仓角标逐件更新；礼盒在中央打开、
    /// 按配置的时刻回到入口；起飞时刻与间隔取配置。期间背包、商城、订单和礼盒都点不动。播完与逻辑状态一致并提示入仓件数。
    /// 第一档接着换一组时刻再领一盒，之后没有残留的画面和声音。最后一档开播前仓是空的，第一件入仓时入口才出现。
    /// 三档各播完整一段（约 4.5 秒）加开局，单条超过 20 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator AssistGiftFliesToTheBoardAndDepot() => Run(AssistOnEveryScreen("assist-gift", ForwardStop.DayStart, AssistGiftSteps));

    private static IEnumerator AssistGiftSteps(IMergeBoardSession session, RenderTexture target)
    {
        if (target.name.EndsWith($"{s_boardScreens[^1].x}x{s_boardScreens[^1].y}"))
        {
            LeaveEmpty(session, session.State.RewardDepot.Count);
            while (session.State.RewardDepot.Count > 0)
                Submit(session, MergeCommand.ClaimReward(session.State.RewardDepot[^1]), "取空临时奖励仓");
            // 领取的件落地后会被选中，落地前不能处置掉。
            yield return WaitForIdle();
        }
        else
            Submit(session, MergeCommand.GmStoreReward(session.Rules.Assist.FixedTools[0]), "临时奖励仓放一件");
        LeaveEmpty(session, 3);
        yield return ReadyGift(session);
        yield return PlayGift(session, target);
        if (target.width != s_boardScreens[0].x)
            yield break;

        LeaveEmpty(session, 2);
        yield return ReadyGift(session);
        var config = TbMergeAssistConfig.Instance.Data;
        var formal = (config.OpenSeconds, config.DockSeconds, config.LaunchSeconds, config.LaunchIntervalSeconds);
        try
        {
            (config.OpenSeconds, config.DockSeconds, config.LaunchSeconds, config.LaunchIntervalSeconds) = (0.4f, 1f, 1.5f, 0.3f);
            yield return PlayGift(session, null);
        }
        finally
        {
            (config.OpenSeconds, config.DockSeconds, config.LaunchSeconds, config.LaunchIntervalSeconds) = formal;
        }
        yield return WaitFor(() => GiftSounds().Length == 0, "声音都播完", 5);
        Assert.That(GiftGraphics(), Is.Empty, "没有残留的画面");
        Assert.That(FlyingIcons(), Is.Empty, "没有残留的飞行图标");
    }

    /// <summary>切后台、快照恢复时直接显示结果，不再重播；播到一半关掉棋盘，画面和声音一起停。</summary>
    [UnityTest]
    public IEnumerator AssistGiftSkipsToTheResult()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Interrupted(session));
        }

        static IEnumerator Interrupted(IMergeBoardSession session)
        {
            // 中断的时刻从排期算：礼盒打开之前；中间一件还在飞的时候。
            var exits = new (string What, Func<MergeAssistGiftPlan, float> At, Action Exit)[]
            {
                ("开盒时切后台", plan => plan.Times.Open / 2, () =>
                {
                    SimulatePause(true);
                    SimulatePause(false);
                }),
                ("发到一半恢复快照", plan => (plan.Gifts[plan.Gifts.Count / 2].Launch + plan.Gifts[plan.Gifts.Count / 2].Land) / 2,
                    () => DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session))
            };
            foreach (var (what, at, exit) in exits)
            {
                LeaveEmpty(session, 3);
                yield return ReadyGift(session);
                ClaimGift(session);
                var show = GiftBoard().AssistGift;
                float time = at(show.Plan);
                yield return WaitFor(() => show.Age >= time, what);
                exit();
                Assert.That(GiftGraphics(), Is.Empty, $"{what}：画面当场收起");
                Assert.That(GiftSounds(), Is.Empty, $"{what}：声音停下");
                Assert.That(GiftBoard().Idle, Is.True, $"{what}：解锁");
                Assert.That(Exists("m_imgAssistGift"), Is.True, $"{what}：礼盒回到入口");
                Assert.That(DepotShown(), Is.EqualTo(session.State.RewardDepot.Count), $"{what}：临时奖励仓");
                AssertBoard(session.State);
                using var log = new FeedbackLog();
                for (float until = Time.time + 1; Time.time < until;)
                {
                    yield return null;
                    Assert.That(GiftGraphics(), Is.Empty, $"{what}：不再重播");
                }
                Assert.That(log.AllSounds, Is.Empty, $"{what}：没有补播的声音");
                AssertBoard(session.State);
            }

            LeaveEmpty(session, 3);
            yield return ReadyGift(session);
            ClaimGift(session);
            float open = TbMergeAssistConfig.Instance.Data.OpenSeconds;
            yield return WaitFor(() => GiftBoard().AssistGift.Age >= open, "再开一盒");
            yield return null;
            Assert.That(GiftSounds(), Is.Not.Empty, "关棋盘时开盒的声音还在播");
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            Assert.That(GiftSounds(), Is.Empty, "棋盘关掉，声音停下");
            yield return null;
            yield return null;
            Assert.That(GiftGraphics(), Is.Empty, "棋盘关掉，画面一起收走");
            Assert.That(GiftSounds(), Is.Empty, "棋盘关掉，没有残留的声音");
        }
    }

    /// <summary>粉丝欢呼声只在“必须有缺件”那天起播，整段播完时播一次，之前不播。</summary>
    [UnityTest]
    public IEnumerator AssistGiftEndsWithCheersOnLateDays()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Cheers(session, 0));
            // 等上一局的棋盘页销毁。
            yield return null;
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Cheers(session, 1),
                session => FastForwardTo(session, session.Rules.Assist.NeedMissingFromDay));
        }

        static IEnumerator Cheers(IMergeBoardSession session, int expected)
        {
            yield return ReadyGift(session);
            using var log = new FeedbackLog();
            int Count() => log.AllSounds.Count(sound => sound.SoundId == 1100204);
            ClaimGift(session);
            var board = GiftBoard();
            while (!board.Idle)
            {
                Assert.That(Count(), Is.Zero, "播完之前没有欢呼声");
                yield return null;
            }
            Assert.That(Count(), Is.EqualTo(expected), $"第 {session.State.Day} 天的欢呼声");
        }
    }

    /// <summary>
    /// 从临时奖励仓连取一件道具和一件普通棋子：各从仓的位置起飞、按配置的时长落地，落地前格子是空的；图标落地后放大一下再复原。
    /// 起飞各一声，只有道具落地有提示音。名称写到道具的闪光播完，画面随后收起，期间棋盘空闲。各件在飞和在闪光时切后台都当场收起，
    /// 画面已经收起、提示音还在响时切后台，声音也停。
    /// 排期与引导让开由 GameClientTests 的同名用例验证。
    /// </summary>
    [UnityTest]
    public IEnumerator DepotTakeFliesLikeAGift()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Claims(session), DayStartWithRoom(4));
        }

        static IEnumerator Claims(IMergeBoardSession session)
        {
            int tool = session.Rules.Assist.FixedTools[0];
            var times = GiftBoard().Assist.TakeTimes;
            string Name(int piece) => new MergeBoardTexts().PieceName(piece);
            int Take()
            {
                int piece = session.State.RewardDepot[^1];
                var cells = session.State.Cells.ToArray();
                Submit(session, MergeCommand.ClaimReward(piece), "取出");
                return Enumerable.Range(0, cells.Length).Single(cell => cells[cell] != session.State.Cells[cell]);
            }

            yield return Store();
            using var log = new FeedbackLog();
            int Sounds(int id) => log.AllSounds.Count(sound => sound.SoundId == id);
            // 订单栏滑开一点再取：从滑开时仓的位置起飞，订单栏立即回到最前。
            var content = (RectTransform)Find("m_rectOrderContent").transform;
            content.anchoredPosition = new Vector2(-40f, content.anchoredPosition.y);
            var depot = ScreenCenter(Find(Find("MergeRewardDepot"), "m_imgDepotTop"));
            float start = Time.time;
            var takes = new List<(int Cell, int Piece, float Launch)> { (Take(), tool, start) };
            Assert.That(content.anchoredPosition.x, Is.Zero, "取出后订单栏回到最前");
            bool first = true, grown = false;
            while (true)
            {
                yield return null;
                if (Time.time - start > times.Flight + times.ToolSettle - 1e-3f)
                    break;
                if (first)
                {
                    first = false;
                    var icon = Flying().Single();
                    var target = CellCenter(takes[0].Cell);
                    float progress = (Time.time - start) / times.Flight;
                    // 横向匀速：从取出那一刻仓的位置出发。
                    Assert.That(ScreenCenter(icon).x, Is.EqualTo(Mathf.Lerp(depot.x, target.x, progress)).Within(2f), "从仓的位置起飞");
                    Assert.That(Shown("m_textGuideNote"), Is.EqualTo(Name(tool)), "从起飞起写名称");
                    yield return Capture("depot-take-fly");
                    takes.Add((Take(), SPARE_ID, Time.time));
                    continue;
                }
                int landed = 0;
                foreach (var (cell, piece, launch) in takes)
                {
                    float own = Time.time - launch;
                    landed += own >= times.Flight ? 1 : 0;
                    if (Mathf.Abs(own - times.Flight) > 1e-3f)
                        Assert.That(IconName(cell), Is.EqualTo(own > times.Flight ? TbMergePieceConfig.DataMap[piece].Icon : null), $"{own:0.000} 秒：落点格");
                }
                grown |= landed > 0 && CellNode(takes[0].Cell, "m_imgPiece").transform.localScale.x > 1.05f;
                Assert.That(Shown("m_textGuideNote"), Is.EqualTo(Name(SPARE_ID)), "写最近取出的，直到道具的闪光播完");
                if (landed == takes.Count)
                    Assert.That(GiftBoard().Idle, Is.True, "落地效果不锁棋盘");
            }
            Assert.That(grown, Is.True, "道具落地放大");
            Assert.That((Sounds(1100025), Sounds(1100029)), Is.EqualTo((2, 1)), "起飞两声，只有道具有提示音");
            yield return WaitFor(() => GiftGraphics().Length == 0, "播完收起", 1);
            Assert.That(CellNode(takes[0].Cell, "m_imgPiece").transform.localScale.x, Is.EqualTo(1f).Within(1e-3f), "复原");
            Assert.That(Exists("m_textGuideNote") && Shown("m_textGuideNote") == Name(SPARE_ID), Is.False, "名称收起");

            // 一件在闪光、一件在飞时切后台。
            yield return Store();
            Take();
            yield return WaitForIdle();
            yield return null;
            yield return Capture("depot-take-flash");
            int last = Take();
            yield return null;
            SimulatePause(true);
            SimulatePause(false);
            Assert.That(GiftGraphics(), Is.Empty, "切后台当场收起");
            Assert.That(GiftSounds(), Is.Empty, "声音停下");
            Assert.That(IconName(last), Is.EqualTo(TbMergePieceConfig.DataMap[SPARE_ID].Icon), "直接显示结果");
            for (float until = Time.time + 1; Time.time < until;)
            {
                yield return null;
                Assert.That(GiftGraphics(), Is.Empty, "不再重播");
            }
            AssertBoard(session.State);

            // 画面已经收起、提示音还没放完时切后台，声音也停。
            LeaveEmpty(session, 1);
            yield return Store();
            Take();
            yield return WaitFor(() => GiftSounds().Length > 0 && GiftGraphics().Length == 0, "闪光收起，提示音还在播", 3);
            SimulatePause(true);
            SimulatePause(false);
            Assert.That(GiftSounds(), Is.Empty, "画面收起后切后台，声音停下");

            IEnumerator Store()
            {
                Submit(session, MergeCommand.GmStoreReward(SPARE_ID), "临时奖励仓放一件普通棋子");
                Submit(session, MergeCommand.GmStoreReward(tool), "再放一件道具");
                yield return WaitForIdle();
                yield return WaitFor(() => GiftBoard().AssistGift is { Prepared: true }, "仓里有棋子时画面备好");
            }
        }
    }

    // 正在飞的棋子图。
    private static GameObject[] Flying() => UnityEngine.Object.FindObjectsOfType<Image>().Where(image => image.name.StartsWith("m_imgGiftFly"))
        .Select(image => image.gameObject).ToArray();

    // 取图的时刻（第一次点仓后的秒数），与策划版取图脚本相同。
    private static readonly float[] s_takeShots = { 0.05f, 0.1f, 0.15f, 0.2f, 0.25f, 0.3f, 0.35f, 0.4f, 0.45f, 0.5f, 0.55f, 0.65f, 0.8f, 1f };

    /// <summary>
    /// 三档屏幕：订单栏滑开一点，连点临时奖励仓三次（隔 0.1 秒），先是道具，再是两件普通棋子。三件同时在飞，各在自己点击之后
    /// 0.36 秒落地，点的是真实按钮。滑开时仓从滑开的位置让第一件起飞由 <see cref="DepotTakeFliesLikeAGift"/> 核对。
    /// </summary>
    [UnityTest]
    public IEnumerator DepotTakesFlyTogether()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnEveryScreen("depot-take", target => AssistScreen(target, ForwardStop.DayStart, Taps, DayStartWithRoom(3)), () => { });
        }

        static IEnumerator Taps(IMergeBoardSession session, RenderTexture target)
        {
            foreach (int piece in new[] { SPARE_ID, SPARE_ID, session.Rules.Assist.FixedTools[0] })
                Submit(session, MergeCommand.GmStoreReward(piece), "临时奖励仓放一件");
            yield return WaitForIdle();
            yield return WaitFor(() => GiftBoard().AssistGift is { Prepared: true }, "仓里有棋子时画面备好");
            var content = (RectTransform)Find("m_rectOrderContent").transform;
            content.anchoredPosition = new Vector2(-40f, content.anchoredPosition.y);
            var empties = Enumerable.Range(0, session.State.Cells.Count).Where(cell => session.State.States[cell] == CellState.Empty).ToArray();
            Assert.That(empties, Has.Length.EqualTo(3), $"{target.name}：正好三个空格");
            if (Shooting)
                File.WriteAllText($"{SCREENSHOT_DIRECTORY}/{target.name}.json", $"{{\"day\":{session.State.Day},\"cells\":[{string.Join(",", session.State.Cells)}]," +
                    $"\"states\":[{string.Join(",", session.State.States.Select(item => (int)item))}],\"depot\":[{string.Join(",", session.State.RewardDepot)}]}}");
            using var record = AssistRecord.Begin(target, "take");
            if (record != null)
                yield return new WaitForSecondsRealtime(0.5f);
            try
            {
                // 录像要和声音对得上，按真实时间走。
                Time.captureDeltaTime = record == null ? 1f / 60 : 0f;
                float start = Time.time, flight = GiftBoard().Assist.TakeTimes.Flight;
                var launched = new List<float>();
                int most = 0, shot = 0;
                while (Time.time - start < 1.3f)
                {
                    float age = Time.time - start;
                    if (launched.Count < 3 && age >= launched.Count * 0.1f - 1e-3f)
                    {
                        var depot = Find("m_btnDepot");
                        ScreenPointer.Press(ScreenCenter(depot), depot).Release();
                        launched.Add(Time.time);
                        record?.Mark("take", lastFrame: false);
                    }
                    for (int i = 0; i < launched.Count; i++)
                    {
                        if (Mathf.Abs(Time.time - launched[i] - flight) > 1e-3f)
                            Assert.That(IconName(empties[i]) != null, Is.EqualTo(Time.time - launched[i] > flight), $"{target.name}，{age:0.000} 秒：第 {i + 1} 件");
                    }
                    most = Mathf.Max(most, Flying().Length);
                    if (Shooting && shot < s_takeShots.Length && age >= s_takeShots[shot] - 1e-3f)
                        yield return CaptureTarget(target, $"{target.name}-{s_takeShots[shot++]:0.00}");
                    else
                        yield return null;
                }
                Assert.That(most, Is.EqualTo(3), $"{target.name}：三件同时在飞");
                Assert.That(GiftGraphics(), Is.Empty, $"{target.name}：播完收起");
            }
            finally
            {
                Time.captureDeltaTime = 0;
            }
            AssertBoard(session.State);
        }
    }

    /// <summary>领取时订单栏自动滑回最前，露出临时奖励仓；整盘锁定不挡它。</summary>
    [UnityTest]
    public IEnumerator AssistGiftSlidesTheOrderBarBack()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Slides(session));
        }

        static IEnumerator Slides(IMergeBoardSession session)
        {
            yield return ReadyGift(session);
            var content = (RectTransform)Find("m_rectOrderContent").transform;
            var from = ScreenCenter(Find("m_rectOrderScroll"));
            var step = Vector2.left * (Screen.width * 0.1f);
            var finger = ScreenPointer.Press(from);
            finger.MoveTo(from + step);
            finger.MoveTo(from + step * 2);
            Assert.That(content.anchoredPosition.x, Is.LessThan(-1f), "先滑开");
            ClaimGift(session);
            var show = GiftBoard().AssistGift;
            float dock = show.Plan.Times.Dock;
            yield return WaitFor(() => show.Age >= dock, "礼盒归位");
            Assert.That(content.anchoredPosition.x, Is.EqualTo(0f).Within(1f), "滑回最前");
            finger.Release();
        }
    }

    // 打开着的棋盘页，联机或 GM 离线。
    private static MergeBoardUI GiftBoard() =>
        (MergeBoardUI)(GameModule.UIModule.GetWindow<MergeBoardUI>() ?? GameModule.UIModule.GetWindow<GmMergeBoardUI>());

    /// <summary>用订单不要的可出售棋子填到只剩 <paramref name="count"/> 个空格；空格不够时从后往前处置产品，没有可处置的就照常玩一步。</summary>
    internal static void LeaveEmpty(IMergeBoardSession session, int count)
    {
        var rules = session.Rules;
        var needed = rules.Orders.Values.SelectMany(order => order.Requirements).Select(need => need.PieceId).ToHashSet();
        int filler = rules.Pieces.Values.First(piece => piece.Kind == PieceKind.Product && piece.Disposal == PieceDisposal.Sell && !needed.Contains(piece.Id)).Id;
        int Empty() => session.State.States.Count(state => state == CellState.Empty);
        while (Empty() > count)
            Submit(session, MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, filler, 0), "填格子");
        for (int i = 0; Empty() < count; i++)
        {
            Assert.That(i, Is.LessThan(100), "腾不出空格");
            var state = session.State;
            int cell = Enumerable.Range(0, state.Cells.Count).LastOrDefault(at => state.States[at] == CellState.Normal &&
                rules.Pieces[state.Cells[at]] is { Kind: PieceKind.Product, Disposal: not PieceDisposal.None });
            bool sells = rules.Pieces.TryGetValue(state.Cells[cell], out var found) && found.Disposal == PieceDisposal.Sell;
            Submit(session, cell == 0 ? ProductionStepPicker.Next(rules, session.Project()).Value
                : sells ? MergeCommand.Sell(cell) : MergeCommand.Delete(cell), "腾空格");
        }
    }

    // 开棋盘前快进到应援解锁那天、腾出 count 格：一步接一步，不等表现，所以不能在棋盘开着时做。
    private static Action<IMergeBoardSession> DayStartWithRoom(int count) => session =>
    {
        FastForwardTo(session, session.Rules.Assist.UnlockDay, ForwardStop.DayStart);
        LeaveEmpty(session, count);
    };

    // 待领时画面和声音已经备好，再领取。
    internal static IEnumerator ReadyGift(IMergeBoardSession session)
    {
        yield return WaitForIdle();
        yield return CloseAssistPopup();
        if (!MergeAssistPopupView.IsFull(session.Rules, session.State))
            Submit(session, MergeCommand.GmAddAssistStars(session.Rules.Assist.LaterTarget), "加到满星");
        yield return WaitFor(() => Exists("m_btnAssistReady") && GiftBoard().AssistGift is { Prepared: true }, "待领，画面备好");
        yield return WaitForIdle();
        yield return WaitFor(() => TipText() == null, "之前的提示消失");
    }

    private static void ClaimGift(IMergeBoardSession session)
    {
        int boxes = session.State.AssistBoxes;
        var ready = Find("m_btnAssistReady");
        ScreenPointer.Press(ScreenCenter(ready), ready).Release();
        Assert.That(session.State.AssistBoxes, Is.EqualTo(boxes + 1), "领到一盒");
    }

    /// <summary>点礼盒领取，逐帧核对整段发奖直到播完。领取前要能落到棋盘和入仓的各不止一件。</summary>
    internal static IEnumerator PlayGift(IMergeBoardSession session, RenderTexture target)
    {
        var board = GiftBoard();
        var show = board.AssistGift;
        var config = TbMergeAssistConfig.Instance.Data;
        var cellsBefore = session.State.Cells.ToArray();
        int depotBefore = session.State.RewardDepot.Count;
        bool shooting = Shooting && target != null;
        int shot = 0;
        using var log = new FeedbackLog();
        if (shooting)
            Time.captureDeltaTime = 1f / 60;
        try
        {
            float start = Time.time;
            ClaimGift(session);
            if (shooting)
                File.WriteAllText($"{SCREENSHOT_DIRECTORY}/{target.name}.json", GiftSceneJson(session, cellsBefore, depotBefore));
            Assert.That(show.Age, Is.Zero, "领取当帧起播");
            var plan = show.Plan;
            var given = plan.Gifts;
            Assert.That(given.Count(gift => gift.Cell >= 0), Is.GreaterThan(1), "有落到棋盘的件");
            Assert.That(plan.Stored, Is.GreaterThan(1), "有入仓的件");
            Assert.That(given.Count(gift => gift.Tool), Is.EqualTo(1), "有一件道具落到棋盘");
            AssertGiftLocksTheBoard(session);

            float opened = -1, docked = -1;
            while (!board.Idle)
            {
                Assert.That(Time.time - start, Is.LessThan(plan.End + 1), "按时结束");
                float age = show.Age;
                Assert.That(age, Is.EqualTo(Time.time - start).Within(1e-3f), "时刻从领取那一帧算");
                Assert.That(show.Launched, Is.EqualTo(given.Count(gift => age >= gift.Launch)), $"{age:0.000} 秒：起飞件数");
                for (int i = 0; i < given.Count; i++)
                {
                    var gift = given[i];
                    string what = $"{age:0.000} 秒，第 {i + 1} 件";
                    Assert.That(age >= gift.Land, Is.EqualTo(i < show.Landed), what + "按排期落地");
                    if (gift.Cell >= 0)
                        Assert.That(IconName(gift.Cell), Is.EqualTo(i < show.Landed ? TbMergePieceConfig.DataMap[gift.Piece].Icon : null), what + "的目标格");
                }
                int stored = depotBefore + given.Take(show.Landed).Count(gift => gift.Cell < 0);
                Assert.That(DepotShown(), Is.EqualTo(stored), $"{age:0.000} 秒：仓角标");
                Assert.That(Exists("MergeRewardDepot"), Is.EqualTo(stored > 0), $"{age:0.000} 秒：仓里有东西才有入口");
                if (opened < 0 && log.AllSounds.Any(sound => sound.SoundId == 1100207))
                    opened = age;
                if (docked < 0 && Exists("m_textAssistCount"))
                {
                    docked = age;
                    Assert.That(Exists("m_imgAssistGift"), Is.False, "归位后礼盒仍由发奖画面画");
                    Vector2 home = show.ToStage(board.Assist.Gift.position);
                    Assert.That(Vector2.Distance(show.GiftCenter, home), Is.LessThan(1), "礼盒停在入口的位置");
                }
                if (age < plan.Times.Dock - plan.Times.Return)
                    Assert.That(Vector2.Distance(show.GiftCenter, new Vector2(540, 1150)), Is.LessThan(1), "礼盒在中央打开");
                if (shooting && shot < s_giftShots.Length && age >= s_giftShots[shot] - 1e-4f)
                    yield return CaptureTarget(target, $"{target.name}-{s_giftShots[shot++]:0.00}");
                else
                    yield return null;
            }

            float slack = Time.maximumDeltaTime;
            Assert.That(opened, Is.InRange(config.OpenSeconds, config.OpenSeconds + slack), "打开时刻取配置");
            Assert.That(docked, Is.InRange(config.DockSeconds, config.DockSeconds + slack), "归位时刻取配置");
            for (int i = 0; i < given.Count; i++)
                Assert.That(given[i].Launch, Is.EqualTo(config.LaunchSeconds + i * config.LaunchIntervalSeconds).Within(1e-3f), $"第 {i + 1} 件的起飞时刻取配置");
            foreach (var (sound, count) in new[] { (1100061, 1), (1100207, 1), (1100025, given.Count), (1100029, 1) })
                Assert.That(log.AllSounds.Count(record => record.SoundId == sound), Is.EqualTo(count), $"声音 {sound} 的次数");
            AssertBoard(session.State);
            Assert.That(DepotShown(), Is.EqualTo(session.State.RewardDepot.Count), "临时奖励仓与逻辑一致");
            Assert.That(session.State.RewardDepot.Count, Is.EqualTo(depotBefore + plan.Stored));
            Assert.That(Exists("m_imgAssistGift"), Is.True, "礼盒回到入口");
            Assert.That(GiftGraphics(), Is.Empty, "画面收起");
            yield return WaitFor(() => TipText() == G.R(51000836, plan.Stored), "提示入仓件数", 2);
            if (target != null)
                yield return CaptureTarget(target, $"{target.name}-end");
        }
        finally
        {
            Time.captureDeltaTime = 0;
        }
    }

    // 发奖期间点背包、商城、订单按钮、进度条都没有反应，逻辑状态不变。
    private static void AssertGiftLocksTheBoard(IMergeBoardSession session)
    {
        var state = session.State;
        var cells = state.Cells.ToArray();
        int depot = state.RewardDepot.Count;
        Assert.That(GiftBoard().Idle, Is.False, "整盘锁定");
        foreach (string button in new[] { "m_btnBag", "m_btnShop", "m_btnStaminaAdd", "m_btnDay" })
            Find(button).GetComponent<Button>().onClick.Invoke();
        foreach (var button in UnityEngine.Object.FindObjectsOfType<Button>().Where(item => item.name is "m_btnDeliver" or "m_btnDepot"))
            button.onClick.Invoke();
        Assert.That(GameModule.UIModule.GetWindow<MergeBackpackUI>(), Is.Null, "背包打不开");
        Assert.That(GameModule.UIModule.GetWindow<MergeShopUI>(), Is.Null, "商城打不开");
        int piece = Array.FindIndex(state.States.ToArray(), item => item == CellState.Normal);
        ScreenPointer.Press(CellCenter(piece), Find($"MergeCell{piece}")).Release();
        Assert.That(session.State.Cells, Is.EqualTo(cells), "棋盘没有动");
        Assert.That(session.State.RewardDepot.Count, Is.EqualTo(depot), "临时奖励仓没有动");
        Assert.That(Exists("m_btnAssistIdle"), Is.False, "礼盒在中央，入口收起");
    }

    private static int DepotShown() => Exists("MergeRewardDepot")
        ? int.Parse(Find(Find("MergeRewardDepot"), "m_textDepotCount").GetComponent<Text>().text)
        : 0;

    private static string[] GiftGraphics() => UnityEngine.Object.FindObjectsOfType<Graphic>()
        .Where(graphic => graphic.GetComponentsInParent<RectTransform>().Any(node => node.name.StartsWith(nameof(MergeAssistGiftShow))))
        .Select(graphic => graphic.name).ToArray();

    // 还在播的发奖声音。
    private static string[] GiftSounds() => PlayingSounds(1100061, 1100207, 1100025, 1100029);

    private static string[] PlayingSounds(params int[] ids)
    {
        var clips = ids.Select(id => TbSoundConfig.GetOrDefault(id).Location.Split('.')[0]).ToArray();
        return UnityEngine.Object.FindObjectsOfType<AudioSource>().Where(source => source.isPlaying && source.clip != null && clips.Contains(source.clip.name))
            .Select(source => source.clip.name).ToArray();
    }

    // 取图用：领取前的棋盘和发了什么，策划版按它摆同一个局面。
    private static string GiftSceneJson(IMergeBoardSession session, int[] cells, int depot)
    {
        var gifts = GiftBoard().AssistGift.Plan.Gifts.Select(gift => $"[{gift.Cell},{gift.Piece}]");
        var state = session.State;
        return $"{{\"day\":{state.Day},\"cells\":[{string.Join(",", cells)}],\"states\":[{string.Join(",", state.States.Select(item => (int)item))}]," +
            $"\"depot\":[{string.Join(",", state.RewardDepot.Take(depot))}],\"gifts\":[{string.Join(",", gifts)}]}}";
    }
}
