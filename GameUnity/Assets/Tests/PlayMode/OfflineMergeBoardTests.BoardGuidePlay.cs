using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 接到真实棋盘页上的棋盘引导（spec #570，票 #573）：开局三步的操作限制与两种新手势、GM 开关、忙碌时收起、本机记录、第 1 天的目标。
/// 该说哪一句的细节由 GameClientTests 的 BoardGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 正式初始棋盘的开局三步：30→31→32→38（半遮罩）。用例另在最后一行摆两件没有订单要的单品和一个空格。
    private const int TEACH_FIRST = 30, TEACH_SECOND = 31, TEACH_THIRD = 32, TEACH_MASKED = 38;
    private const int SPARE_A = 56, SPARE_EMPTY = 57, SPARE_B = 58, SPARE_ID = 101;
    // 各句的下行文本。
    private const int SAY_HANGERS = 51000482, SAY_AGAIN = 51000484, SAY_MASKED = 51000486, SAY_SUITCASE = 51000521,
        SAY_TAP_SUITCASE = 51000522, SAY_HATS = 51000518, SAY_DELIVER = 51000512, SAY_FIRST_ORDER = 51000516, SAY_PHOTO = 51000488,
        SAY_CLAIM = 51000489, SAY_UPGRADE_BOX = 51000528;
    // 点 GM 开关后的提示。
    private const int TIP_GUIDE_ON = 51000532, TIP_GUIDE_OFF = 51000533;

    /// <summary>打开引导并忘掉离线棋盘的记录；棋盘下一帧开始显示。夹具在每条用例开头关上（<see cref="LoadLogin"/>）。</summary>
    private static void GuideOn()
    {
        BoardGuideSaveData.Get.GuideOn = true;
        MergeGuideRecords.Offline(BoardGuideSaveData.Get).Clear();
    }

    internal static bool Says(int text) => Says(G.R(text));

    private static bool Says(string text) => Exists("m_btnGuideDialogue") && Shown("m_textGuideText") == text;

    internal static IEnumerator WaitSays(int text, string what) =>WaitSays(G.R(text), what);

    private static IEnumerator WaitSays(string text, string what) => WaitFor(() => Says(text), $"{what}：{text}", 8);

    /// <summary>等到说出 <paramref name="text"/>，核对高亮框数和对话位置，取一张图。</summary>
    private static IEnumerator CheckSaid(RenderTexture target, string shot, string text, int boxes, params GameObject[] targets)
    {
        string what = $"{target.name} {shot}";
        yield return WaitSays(text, what);
        yield return new WaitForSecondsRealtime(0.3f);
        AssertGuideDrawn(target, what, boxes, targets);
        yield return CaptureTarget(target, $"{target.name}-{shot}");
    }

    private static bool GuideShown() => Exists("m_canvasGroupGuide") || Exists("m_imgGuideHand");

    /// <summary>正式的初始棋盘、订单和日程，最后一行另摆 <see cref="SPARE_A"/> 等三格。</summary>
    private static void ArrangeOpeningBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(new[] { TEACH_FIRST, TEACH_SECOND, TEACH_THIRD, TEACH_MASKED }.Select(cell => production.InitialBoard[cell].PieceId),
            Is.EqualTo(new[] { 401, 401, 402, 403 }), "正式初始棋盘的开局三步");
        tables.InitialCells = production.InitialBoard.Select((cell, index) => index switch
        {
            SPARE_A or SPARE_B => new MergeInitialCell(cell.Id, cell.X, cell.Y, SPARE_ID, CellState.Normal, 0, Array.Empty<RewardEntry>()),
            SPARE_EMPTY => new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, Array.Empty<RewardEntry>()),
            _ => cell
        }).ToArray();
        tables.Schedules = production.Schedules.Values.ToArray();
    }

    /// <summary>一次界面操作不改变玩法状态。</summary>
    private static IEnumerator Unchanged(IMergeBoardSession session, string what, IEnumerator input)
    {
        var state = session.State;
        int[] cells = state.Cells.ToArray(), bag = state.Backpack.ToArray(), depot = state.RewardDepot.ToArray();
        yield return input;
        Assert.That(session.State.Cells, Is.EqualTo(cells), $"{what}：棋盘不变");
        Assert.That(session.State.Backpack, Is.EqualTo(bag), $"{what}：背包不变");
        Assert.That(session.State.RewardDepot, Is.EqualTo(depot), $"{what}：临时奖励仓不变");
    }

    /// <summary>
    /// 第一步里拖别的棋子、入包、点订单需求都不生效，对话收起后、合成表现播放中也一样；做完三步后别的棋子可以移动。
    /// 每一步各挡哪些操作由 GameClientTests 的同名用例覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideOpeningOnlyAcceptsTheTaughtPair() => Run(OnPointerBoard(OpeningOnlySteps, ArrangeOpeningBoard));

    private static IEnumerator OpeningOnlySteps(IMergeBoardSession session)
    {
        GuideOn();
        yield return WaitSays(SAY_HANGERS, "第一步");
        yield return Capture($"board-guide-opening-{TEACH_FIRST}");
        yield return Unchanged(session, "拖别的棋子", Drag(SPARE_A, SPARE_EMPTY));
        yield return WaitFor(() => TipText() == G.R(SAY_HANGERS), "重新强调", 3);
        yield return Unchanged(session, "入包", DragToBag(SPARE_A));
        var need = OrderSlots(OrderCards().First(card => card.name == "MergeOrder0").gameObject, "m_itemRequirement")[0];
        yield return Unchanged(session, "点订单", ClickDetailButton(Find(need, "m_btnIcon")));
        Assert.That(Exists(nameof(MergePieceDetailUI)), Is.False, "点订单不打开详情");

        Assert.That(Says(SAY_HANGERS), Is.True, "对话还在");
        ScreenPointer.Press(ScreenCenter(Find("m_textGuideText")), Find("m_btnGuideDialogue")).Release();
        yield return null;
        Assert.That(Exists("m_btnGuideDialogue"), Is.False, "对话已收起");
        yield return Unchanged(session, "收起后拖别的棋子", Drag(SPARE_A, SPARE_EMPTY));

        // 合成松手的同一帧表现还在播。
        var pointer = ScreenPointer.Press(CellCenter(TEACH_FIRST), Find($"MergeCell{TEACH_FIRST}"));
        pointer.MoveTo(CellCenter(TEACH_SECOND));
        pointer.Release();
        Assert.That(session.State.Cells[TEACH_FIRST], Is.Zero, "教学的一对合成");
        Assert.That(IntroBoard().Idle, Is.False, "合成表现在播");
        yield return Unchanged(session, "表现播放中拖别的棋子", Drag(SPARE_A, SPARE_EMPTY));

        yield return WaitSays(SAY_AGAIN, "第二步");
        yield return Drag(TEACH_SECOND, TEACH_THIRD);
        yield return WaitSays(SAY_MASKED, "第三步");
        yield return Capture($"board-guide-opening-{TEACH_THIRD}");
        yield return Drag(TEACH_THIRD, TEACH_MASKED);
        yield return WaitSays(SAY_TAP_SUITCASE, "三步之后");
        yield return Drag(SPARE_A, SPARE_EMPTY);
        Assert.That(session.State.Cells[SPARE_EMPTY], Is.EqualTo(SPARE_ID), "三步做完后别的棋子可以移动");
    }

    /// <summary>
    /// 先后点选两格即合成（倒着点也一样）；从目标格往源格拖也合成；第三步的半遮罩格能这样拖，棋子留在原位、对话不让开，
    /// 落在别处什么也不发生。三步做完后，先后点选同款只是换选中。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideOpeningAcceptsTapsAndReversedDrags() => Run(OnPointerBoard(OpeningGestureSteps, ArrangeOpeningBoard));

    private static IEnumerator OpeningGestureSteps(IMergeBoardSession session)
    {
        GuideOn();
        var commands = new List<MergeCommand>();
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit) => commands.Add(commit.Command);
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            yield return WaitSays(SAY_HANGERS, "第一步");
            yield return Tap(TEACH_SECOND);
            Assert.That(commands, Is.Empty, "只点一格不合成");
            yield return Tap(TEACH_FIRST);
            Assert.That(commands, Is.EqualTo(new[] { MergeCommand.Drag(TEACH_FIRST, TEACH_SECOND) }), "倒着点选提交正向合成");

            yield return WaitSays(SAY_AGAIN, "第二步");
            yield return Drag(TEACH_THIRD, TEACH_SECOND);
            Assert.That(commands.Last(), Is.EqualTo(MergeCommand.Drag(TEACH_SECOND, TEACH_THIRD)), "反向拖提交正向合成");

            yield return WaitSays(SAY_MASKED, "第三步");
            commands.Clear();
            var item = CellItem(TEACH_MASKED);
            var home = item.position;
            foreach (int drop in new[] { SPARE_EMPTY, TEACH_THIRD })
            {
                var pointer = ScreenPointer.Press(CellCenter(TEACH_MASKED), Find($"MergeCell{TEACH_MASKED}"));
                pointer.MoveTo((CellCenter(TEACH_MASKED) + CellCenter(drop)) / 2);
                yield return null;
                yield return null;
                Assert.That(Settling(), Is.False, "半遮罩的棋子不跟手");
                Assert.That(Vector3.Distance(item.position, home), Is.LessThan(1e-3f), "棋子在原位");
                Assert.That(Says(SAY_MASKED) && Exists("m_rectGuideFocus"), Is.True, "对话和高亮不让开");
                yield return Capture($"board-guide-masked-drag-{drop}");
                pointer.MoveTo(CellCenter(drop));
                pointer.Release();
                yield return null;
                if (drop == SPARE_EMPTY)
                    Assert.That(commands, Is.Empty, "落在别处不提交");
            }
            Assert.That(commands, Is.EqualTo(new[] { MergeCommand.Drag(TEACH_THIRD, TEACH_MASKED) }), "半遮罩格反向拖提交正向合成");
            yield return WaitSays(SAY_TAP_SUITCASE, "三步之后");
            Assert.That(session.State.Cells[TEACH_MASKED], Is.EqualTo(GUIDE_SUITCASE_ID), "得到手提衣箱");
            yield return CaptureSettled("board-guide-after-opening");

            commands.Clear();
            yield return Tap(SPARE_A);
            yield return Tap(SPARE_B);
            Assert.That(commands, Is.Empty, "先后点选同款恢复原样，只是换选中");
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }
    }

    /// <summary>从 GM 面板关掉：对话和限制都不出现，重开棋盘仍关着；再打开后恢复。</summary>
    [UnityTest]
    public IEnumerator BoardGuideGmSwitchTurnsGuidanceOff() => Run(OnPointerBoard(GmSwitchSteps, ArrangeOpeningBoard));

    private static IEnumerator GmSwitchSteps(IMergeBoardSession session)
    {
        GuideOn();
        yield return WaitSays(SAY_HANGERS, "打开着");
        yield return SwitchGuide(TIP_GUIDE_OFF);
        Assert.That(BoardGuideSaveData.Get.GuideOn, Is.False, "存进本机存档");
        yield return Capture("board-guide-off");
        Assert.That(GuideShown(), Is.False, "对话和高亮都不出现");
        yield return Drag(SPARE_A, SPARE_EMPTY);
        Assert.That(session.State.Cells[SPARE_EMPTY], Is.EqualTo(SPARE_ID), "没有限制");

        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists("MergeCell0"), "棋盘已关闭");
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        for (float end = Time.realtimeSinceStartup + 0.5f; Time.realtimeSinceStartup < end;)
        {
            Assert.That(GuideShown(), Is.False, "重开棋盘仍关着");
            yield return null;
        }

        yield return SwitchGuide(TIP_GUIDE_ON);
        yield return WaitSays(SAY_HANGERS, "再打开后恢复");
        yield return Unchanged(session, "恢复后拖别的棋子", Drag(SPARE_EMPTY, SPARE_A));
    }

    /// <summary>开关开着时，性能记录的临时棋盘也不显示引导、不限制操作、不写记录。</summary>
    [UnityTest]
    public IEnumerator BoardGuideLeavesThePerfRecordBoardAlone() => Run(OnPointerBoard(PerfRecordBoardSteps, ArrangeOpeningBoard));

    private static IEnumerator PerfRecordBoardSteps(IMergeBoardSession session)
    {
        GuideOn();
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return null;
        try
        {
            GameModule.UIModule.ShowWindow<PerfRecordBoardUI>(session);
            yield return OpenBoard(session);
            for (float end = Time.realtimeSinceStartup + 0.5f; Time.realtimeSinceStartup < end;)
            {
                Assert.That(GuideShown(), Is.False, "不显示引导");
                yield return null;
            }
            yield return DragToBag(SPARE_A);
            Assert.That(session.State.Backpack.Count, Is.EqualTo(1), "不限制操作");
            Assert.That(MergeGuideRecords.Offline(BoardGuideSaveData.Get).Has(MergeGuideFact.UsedBag), Is.False, "不写记录");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<PerfRecordBoardUI>();
        }
    }

    /// <summary>从棋盘页打开 GM 面板，点“棋盘引导开关”，等提示 <paramref name="tip"/> 出现再关掉它。</summary>
    private static IEnumerator SwitchGuide(int tip)
    {
        yield return ClickGmShortcut("board_guide");
        yield return WaitFor(() => TipText() == G.R(tip), $"提示 {G.R(tip)}", 3);
        GameModule.UIModule.CloseWindow<TipsUI>();
        yield return WaitFor(() => !Exists(nameof(GMPanel)), "点完面板关闭");
        yield return null;
    }

    /// <summary>从棋盘页打开 GM 面板，点命令是 <paramref name="order"/> 的快捷项。</summary>
    private static IEnumerator ClickGmShortcut(string order)
    {
        string label = TbGmConfig.DataList.Single(row => row.GmOrder == order).GmDesc;
        yield return Click(Find("m_btnBoardGm"));
        yield return WaitFor(() => Exists(nameof(GMPanel)), "打开 GM 面板");
        ClickButton(Find(nameof(GMPanel)).GetComponentsInChildren<Button>()
            .Single(button => button.GetComponentInChildren<Text>()?.text == label));
    }

    /// <summary>
    /// 从 GM 面板点“重看棋盘引导”：离线棋盘的记录清空，棋盘和别的账号不变，用过双层衣箱后不再说的那句重新出现；
    /// 开关关着时照样清，手上的道具仍算教完。
    /// </summary>
    [UnityTest]
    public IEnumerator GuideReplayClearsTheRecords() => Run(OnPointerBoard(ReplaySteps, ArrangeEmptyGuideBoard));

    private static IEnumerator ReplaySteps(IMergeBoardSession session)
    {
        const int suitcase = 30, tool = 38;
        const MergeGuideFact used = MergeGuideFact.UsedDoubleSuitcase, taught = MergeGuideFact.TaughtStyler;
        bool Has(MergeGuideFact fact) => MergeGuideRecords.Offline(BoardGuideSaveData.Get).Has(fact);
        IEnumerator Replay()
        {
            yield return ClickGmShortcut("board_guide_replay");
            yield return WaitFor(() => !Exists(nameof(GMPanel)), "点完面板关闭");
        }

        var account = MergeGuideRecords.Online(BoardGuideSaveData.Get, 1, 7);
        account.Mark(used);
        try
        {
            yield return OpenOnDay(session, 2);
            PutGuidePiece(session, suitcase, GUIDE_DOUBLE_ID);
            yield return WaitForIdle();
            BoardGuideSaveData.Get.GuideOn = true;
            yield return WaitSays(SAY_DOUBLE, "没用过双层衣箱");
            Submit(session, MergeCommand.TapEmitter(suitcase), "用双层衣箱");
            yield return WaitForIdle();
            Assert.That(Has(used), Is.True, "记下用过");
            yield return WaitFor(() => !Says(SAY_DOUBLE), "用过之后不再说");

            int[] cells = session.State.Cells.ToArray();
            yield return Replay();
            Assert.That(Has(used) || Has(MergeGuideFact.MadeFirstBag), Is.False, "离线棋盘的记录清空");
            Assert.That(session.State.Cells, Is.EqualTo(cells), "不改棋盘");
            Assert.That(MergeGuideRecords.Online(BoardGuideSaveData.Get, 1, 7).Has(used), Is.True, "别的账号不变");
            yield return WaitSays(SAY_DOUBLE, "重看后重新出现");

            BoardGuideSaveData.Get.GuideOn = false;
            PutGuidePiece(session, tool, session.Rules.Tools.StylerPieceId);
            Submit(session, MergeCommand.TapEmitter(suitcase), "关着时再用双层衣箱");
            yield return WaitForIdle();
            Assert.That(Has(used), Is.True, "关着时照样记");
            yield return Replay();
            Assert.That(Has(used), Is.False, "关着时也清");
            Assert.That(Has(taught) && !Has(MergeGuideFact.TaughtMagnet), Is.True, "手上的造型机仍算教完，没有的磁铁不算");
        }
        finally
        {
            account.Clear();
        }
    }

    /// <summary>弹窗、GM 面板、开场视频、开局入场、表现、换天期间都收起，结束后恢复。</summary>
    [UnityTest]
    public IEnumerator BoardGuideStaysHiddenWhileTheBoardIsBusy() => Run(OnPointerBoard(BusySteps, ArrangeOpeningBoard));

    private static IEnumerator BusySteps(IMergeBoardSession session)
    {
        GuideOn();
        var ui = GameModule.UIModule;
        var board = IntroBoard();
        yield return WaitSays(SAY_HANGERS, "一开始");

        IEnumerator HiddenWhile(string what, Func<bool> busy)
        {
            yield return WaitFor(busy, what + "开始");
            yield return null;
            while (busy())
            {
                Assert.That(GuideShown(), Is.False, what + "期间收起");
                yield return null;
            }
        }

        foreach (var (what, open, window) in new[]
                 {
                     ("商城", Find("m_btnShop"), typeof(MergeShopUI)), ("背包", Find("m_btnBag"), typeof(MergeBackpackUI)),
                     ("GM 面板", Find("m_btnBoardGm"), typeof(GMPanel))
                 })
        {
            yield return Click(open);
            yield return WaitFor(() => ui.GetWindow(window.FullName) != null, what + "打开");
            yield return null;
            Assert.That(GuideShown(), Is.False, what + "开着时收起");
            if (what == "商城")
                yield return CaptureSettled("board-guide-under-shop");
            ui.CloseWindow(ui.GetWindow(window.FullName));
            yield return WaitSays(SAY_HANGERS, what + "关闭后恢复");
        }

        yield return Click(Find("m_btnDay"));
        yield return WaitFor(() => Exists("m_goDiaryPreview"), "拍摄预告打开");
        yield return null;
        Assert.That(GuideShown(), Is.False, "拍摄预告开着时收起");
        yield return Click(Find("m_btnDiaryPreviewClose"));
        yield return WaitSays(SAY_HANGERS, "拍摄预告关闭后恢复");

        LoginSaveData.Get.OpeningVideoPlayed = 0;
        try
        {
            Assert.That(OpeningVideo.PlayIfNeeded(board), Is.True, "开场视频打开");
            yield return null;
            Assert.That(ui.GetWindow<OpeningVideoUI>() != null && !GuideShown(), Is.True, "开场视频期间收起");
        }
        finally
        {
            ui.CloseWindow<OpeningVideoUI>();
            LoginSaveData.Get.OpeningVideoPlayed = 1;
        }
        yield return WaitSays(SAY_HANGERS, "开场视频关闭后恢复");

        board.HideForIntro();
        yield return null;
        Assert.That(GuideShown(), Is.False, "开局入场藏起来时收起");
        board.PlayIntro().Forget();
        yield return HiddenWhile("开局入场", () => !board.Intro.Idle);
        yield return WaitSays(SAY_HANGERS, "入场结束后恢复");

        var pointer = ScreenPointer.Press(CellCenter(TEACH_FIRST), Find($"MergeCell{TEACH_FIRST}"));
        pointer.MoveTo(CellCenter(TEACH_SECOND));
        pointer.Release();
        yield return HiddenWhile("合成表现", () => !board.Idle);
        yield return WaitSays(SAY_AGAIN, "合成播完后是下一句");

        // 做完开局、交完当天订单、拍照、领奖都经会话提交；换天从领奖开始，到新一天弹窗关闭为止。
        Submit(session, MergeCommand.Drag(TEACH_SECOND, TEACH_THIRD), "第二步");
        Submit(session, MergeCommand.Drag(TEACH_THIRD, TEACH_MASKED), "第三步");
        FastForwardTo(session, 1, ForwardStop.AllOrders);
        yield return WaitSays(SAY_PHOTO, "当天集满");
        Submit(session, MergeCommand.RecordSchedulePhoto(1, session.Rules.Schedules[1].Choices[0], null), "拍照");
        yield return WaitSays(SAY_CLAIM, "照片待领奖");
        Submit(session, MergeCommand.ClaimDayReward(), "领奖");
        yield return HiddenWhile("领奖表现", () => !Exists(nameof(MergeNewDayPopupUI)));
        Assert.That(GuideShown(), Is.False, "新一天弹窗开着时收起");
        yield return SkipNewDay();
        yield return WaitForIdle();
        Assert.That(session.State.Day, Is.EqualTo(2));
        Assert.That(Says(SAY_CLAIM), Is.False, "第 2 天不再说第 1 天的话");
    }

    /// <summary>
    /// 离线棋盘入过包就记进本机存档的离线记录，清空离线存档时一起清掉、从头教起。
    /// 按账号隔离、已过的天不补教由 GameClientTests 的 BoardGuideRecordsStayWithTheAccount 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideRecordsAreClearedWithTheSave() => Run(OnPointerBoard(RecordSteps, ArrangeOpeningBoard));

    private static IEnumerator RecordSteps(IMergeBoardSession session)
    {
        bool UsedBag() => MergeGuideRecords.Offline(BoardGuideSaveData.Get).Has(MergeGuideFact.UsedBag);
        MergeGuideRecords.Offline(BoardGuideSaveData.Get).Clear();
        // 引导关着时入包，照样记。
        yield return DragToBag(SPARE_A);
        Assert.That(session.State.Backpack.Count, Is.EqualTo(1), "已入包");
        Assert.That(UsedBag(), Is.True, "离线棋盘记下用过背包");

        BoardGuideSaveData.Get.GuideOn = true;
        yield return Click(Find("m_btnClear"));
        yield return Click(Find("m_btnClear"));
        yield return WaitSays(SAY_HANGERS, "清空后从头教");
        Assert.That(UsedBag(), Is.False, "离线记录一起清掉");
    }

    /// <summary>
    /// 三档屏幕上用正式配置从开局走到当天集满：每一句真的画出来，对话在画面内、不盖目标。
    /// 目标依次是两格、单格、交付绿勾、进度卡和日程入口。棋子由会话直接摆好；三档共约 40 秒，都是合成、交付与日程入场的真实时间。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideFirstDayFitsEveryScreen() => Run(FirstDayScreens());

    private static IEnumerator FirstDayScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("board-guide-day1", target => OnPointerBoard(session => FirstDayScreen(session, target),
            (production, tables) => tables.Schedules = production.Schedules.Values.ToArray()));
    }

    private static IEnumerator FirstDayScreen(IMergeBoardSession session, RenderTexture target)
    {
        GuideOn();
        IEnumerator Check(string shot, int text, int boxes, params GameObject[] targets) =>
            CheckSaid(target, shot, G.R(text), boxes, targets);
        void Merge(int from, int to) => Submit(session, MergeCommand.Drag(from, to), $"格 {from} 合到格 {to}");
        GameObject CellAt(int cell) => Find($"MergeCell{cell}");

        yield return Check("1-hangers", SAY_HANGERS, 1, CellAt(TEACH_FIRST), CellAt(TEACH_SECOND));
        AssertNote(NoteOf(NOTE_DEFAULT), "开局教学");
        Merge(TEACH_FIRST, TEACH_SECOND);
        yield return WaitSays(SAY_AGAIN, "第二步");
        Merge(TEACH_SECOND, TEACH_THIRD);
        yield return Check("2-masked", SAY_MASKED, 2, CellAt(TEACH_THIRD), CellAt(TEACH_MASKED));
        Merge(TEACH_THIRD, TEACH_MASKED);
        yield return Check("3-suitcase", SAY_TAP_SUITCASE, 1, CellAt(TEACH_MASKED));
        yield return Tap(TEACH_FIRST);
        yield return WaitSays(SAY_SUITCASE, "衣箱没选中");

        var orders = session.Rules.Days[0].OrderIds;
        PutOrderPieces(session, session.Rules.Orders[orders[0]]);
        yield return Check("4-deliver", SAY_DELIVER, 1,
            Find(OrderCards().First(card => card.name == "MergeOrder0").gameObject, "m_btnDeliver"));
        // 遮罩下面也有同一种棋子，取摆在普通格上的那件。
        int need = session.Rules.Orders[orders[0]].Requirements[0].PieceId;
        int wanted = Enumerable.Range(0, session.State.Cells.Count)
            .First(cell => session.State.Cells[cell] == need && session.State.States[cell] == CellState.Normal);
        yield return Tap(wanted);
        AssertNoNote(G.R(NOTE_READY), "选中订单要的棋子");
        yield return CaptureTarget(target, $"{target.name}-4-ready");
        yield return Tap(TEACH_FIRST);
        Submit(session, MergeCommand.DeliverOrder(orders[0]), "交第一单");
        yield return Check("5-first-order", SAY_FIRST_ORDER, 1, Find("m_goProgressCard"));
        FastForwardTo(session, 1, ForwardStop.AllOrders);
        yield return WaitFor(() => Exists("m_btnStarEntry"), "日程入口出现");
        yield return Check("6-photo", SAY_PHOTO, 1, Find("m_btnStarEntry"));
    }
}
