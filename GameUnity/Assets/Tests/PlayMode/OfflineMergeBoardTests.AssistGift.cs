using System;
using System.Collections;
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

    /// <summary>从临时奖励仓取出的道具落地后闪光、播一次提示音，飞行期间信息栏写它的名称；普通棋子只写名称。闪光播完画面收起，切后台当场收起。</summary>
    [UnityTest]
    public IEnumerator DepotToolFlashesWhenItLands()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return AssistScreen(null, ForwardStop.DayStart, (session, _) => Claims(session));
        }

        static IEnumerator Claims(IMergeBoardSession session)
        {
            LeaveEmpty(session, 4);
            int tool = session.Rules.Assist.FixedTools[0];
            foreach (var (piece, flashes, pauses) in new[] { (tool, true, false), (SPARE_ID, false, false), (tool, true, true) })
            {
                Submit(session, MergeCommand.GmStoreReward(piece), "临时奖励仓放一件");
                yield return WaitForIdle();
                yield return WaitFor(() => GiftBoard().AssistGift is { Prepared: true }, "仓顶是道具时画面备好");
                using var log = new FeedbackLog();
                int Sounds() => log.AllSounds.Count(sound => sound.SoundId == 1100029);
                Submit(session, MergeCommand.ClaimReward(piece), "取出");
                yield return null;
                Assert.That(Shown("m_textGuideNote"), Is.EqualTo(new MergeBoardTexts().PieceName(piece)), "飞行期间写名称");
                Assert.That(Sounds(), Is.Zero, "落地前没有提示音");
                yield return WaitForIdle();
                yield return null;
                Assert.That(GiftBoard().AssistGift.Flashing, Is.EqualTo(flashes), "只有道具闪光");
                Assert.That(Sounds(), Is.EqualTo(flashes ? 1 : 0), "只有道具有提示音");
                if (flashes)
                    yield return Capture($"depot-tool-{(pauses ? "pause" : "flash")}");
                if (pauses)
                {
                    SimulatePause(true);
                    SimulatePause(false);
                    Assert.That(GiftGraphics(), Is.Empty, "切后台当场收起");
                }
                yield return WaitFor(() => GiftGraphics().Length == 0, "闪光播完收起", 3);
            }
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
    private static string[] GiftSounds()
    {
        var clips = new[] { 1100061, 1100207, 1100025, 1100029 }.Select(id => TbSoundConfig.GetOrDefault(id).Location.Split('.')[0]).ToArray();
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
