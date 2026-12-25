using System;
using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 发射器与临时奖励仓的手指提示、引导期间的信息栏短句，以及只滑一次的订单栏（spec #570，票 #575），都在真实棋盘页上看。
/// 等待用受控短值；挑哪一台、哪些情形不出现的细节由 GameClientTests 的 BoardGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 第 3 天没有对白，只有手指：发射器在 HAND_EMITTER，另有两件普通棋子。
    private const int HAND_DAY = 3, HAND_EMITTER = 38, HAND_PIECE = 30, HAND_OTHER = 32;
    // 不看的那种手指等这么久，用例里等不到。
    private const float NEVER = 3600f;
    private const int NOTE_DEFAULT = 51000534, NOTE_SCHEDULE = 51000535, NOTE_DEPOT = 51000536, NOTE_FULL = 51000537,
        NOTE_NEW_BAG = 51000538, NOTE_BRUSH_PAIR = 51000539, NOTE_POUCH = 51000540, NOTE_READY = 51000541, NOTE_UPGRADE = 51000542;

    /// <summary>换掉两种手指的等待，并让它们开放到 <see cref="HAND_DAY"/>，其余照正式配置；棋盘页打开时读一次。</summary>
    private static IDisposable HandSeconds(float depot, params float[] emitter) => HandSeconds(HAND_DAY, depot, emitter);

    /// <summary>同上，开放到第 <paramref name="lastDay"/> 天。</summary>
    private static IDisposable HandSeconds(int lastDay, float depot, float[] emitter)
    {
        var real = BoardGuideConfigMgr.Instance.Config;
        return BoardGuideConfigMgr.OverrideForTests(new BoardGuideConfig
        {
            HandLastDay = lastDay,EmitterHandWaitSeconds = emitter.ToList(), DepotHandIdleSeconds = depot,
            BoardFullIdleSeconds = real.BoardFullIdleSeconds, FirstOrderTipSeconds = real.FirstOrderTipSeconds,
            NewBagTipSeconds = real.NewBagTipSeconds, OpeningPieceIds = real.OpeningPieceIds, SuitcaseId = real.SuitcaseId,
            DoubleSuitcaseId = real.DoubleSuitcaseId, FirstBagId = real.FirstBagId, HatPieceIds = real.HatPieceIds,
            BrushPieceIds = real.BrushPieceIds, MakeupPouchId = real.MakeupPouchId, ToolNoticeSeconds = real.ToolNoticeSeconds,
            ToolDemoSeconds = real.ToolDemoSeconds, MagnetDemoDistance = real.MagnetDemoDistance,
            StylerDemoReadyWeight = real.StylerDemoReadyWeight, StylerDemoValueWeight = real.StylerDemoValueWeight,
            StylerDemoDistanceCap = real.StylerDemoDistanceCap, AssistRevealSeconds = real.AssistRevealSeconds,
            AssistTapDelaySeconds = real.AssistTapDelaySeconds
        });
    }

    /// <summary>能造当天第一张订单第一项需求的手动发射器。</summary>
    private static int EmitterForFirstOrder(IMergeBoardSession session)
    {
        var rules = session.Rules;
        int need = rules.Orders[rules.Days[session.State.Day - 1].OrderIds[0]].Requirements[0].PieceId;
        return rules.Pieces.Values.First(piece => piece.Emitter is { Mode: EmitMode.Manual } emitter &&
            emitter.DropBag.Any(drop => rules.Pieces[drop.PieceId].ChainId == rules.Pieces[need].ChainId)).Id;
    }

    /// <summary>这些秒里手指一直没有出现。</summary>
    private static IEnumerator NoHandFor(float seconds, string what)
    {
        for (float end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end;)
        {
            Assert.That(Exists("m_imgGuideHand"), Is.False, $"{what}：没有手指");
            yield return null;
        }
    }

    /// <summary>手指的指尖落在 <paramref name="node"/> 里，没有对话和高亮。</summary>
    private static void AssertHandOn(GameObject node, string what)
    {
        Assert.That(Exists("m_imgGuideHand"), Is.True, $"{what}：有手指");
        Assert.That(HandOn(node), Is.True, $"{what}：指尖在 {node.name} 里");
        Assert.That(Exists("m_canvasGroupGuide"), Is.False, $"{what}：只有手指");
    }

    /// <summary>
    /// 点发射器后按次等待更久，第四次循环回第一档；每次真的画出来才算一次。按下别的棋子立刻藏起，抬起或触摸取消后回来、不多算；
    /// 按着切到后台再回来，抬起后照样能出现。从 GM 面板关掉引导后不再出现。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideEmitterHandWaitsLongerEachTime() => Run(OnPointerBoard(EmitterHandSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator EmitterHandSteps(IMergeBoardSession session)
    {
        float[] waits = { 0.6f, 1.2f, 1.8f };
        using var scope = HandSeconds(NEVER, waits);
        yield return OpenOnDay(session, HAND_DAY);
        PutGuidePiece(session, HAND_EMITTER, EmitterForFirstOrder(session));
        PutGuidePiece(session, HAND_PIECE, SPARE_ID);
        PutGuidePiece(session, HAND_OTHER, SPARE_ID);
        yield return WaitForIdle();
        GuideOn();
        int Count() => MergeGuideRecords.Offline(BoardGuideSaveData.Get).HandCount(HAND_DAY);
        var emitter = Find($"MergeCell{HAND_EMITTER}");

        for (int time = 0; time < 4; time++)
        {
            string what = $"第 {time + 1} 次";
            float wait = waits[time % waits.Length];
            yield return Tap(HAND_PIECE);
            float start = Time.realtimeSinceStartup;
            yield return Tap(HAND_EMITTER);
            Assert.That(Exists("m_imgGuideHand"), Is.False, $"{what}：点了发射器就藏起");
            yield return WaitFor(() => Exists("m_imgGuideHand"), $"{what}：手指出现", 5);
            Assert.That(Time.realtimeSinceStartup - start, Is.InRange(wait - 0.05f, wait + 0.4f), $"{what}：等了 {wait} 秒");
            AssertHandOn(emitter, what);
            yield return null;
            Assert.That(Count(), Is.EqualTo(time + 1), $"{what}：记了一次");
        }

        using (var touch = new VirtualTouch())
        {
            foreach (string end in new[] { "抬起", "触摸取消" })
            {
                yield return touch.Press(1, CellCenter(HAND_OTHER));
                yield return null;
                yield return NoHandFor(0.3f, $"{end}之前按着");
                yield return end == "抬起" ? touch.Release(1) : touch.Cancel(1);
                yield return WaitFor(() => Exists("m_imgGuideHand"), $"{end}后马上回来", 0.5f);
            }
            Assert.That(Count(), Is.EqualTo(4), "只是暂时藏起，不多算");

            yield return touch.Press(1, CellCenter(HAND_OTHER));
            SimulatePause(true);
            SimulatePause(false);
            yield return touch.Release(1);
            yield return WaitFor(() => Exists("m_imgGuideHand"), "按着切到后台，回来抬起后从头等", 4);
        }

        yield return SwitchGuide(TIP_GUIDE_OFF);
        yield return NoHandFor(waits.Max() + 0.5f, "从 GM 面板关掉");
    }

    /// <summary>
    /// 停手够久才指向临时奖励仓，按下后重新等。订单栏被玩家滑走、入口没有完整露出时不出现，滑回来后出现；仓空、满盘、关掉引导时不出现。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideDepotHandWaitsForIdle() => Run(OnPointerBoard(DepotHandSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator DepotHandSteps(IMergeBoardSession session)
    {
        const float idle = 1f, longer = idle + 0.6f;
        using var scope = HandSeconds(idle, NEVER);
        yield return OpenOnDay(session, HAND_DAY);
        Assert.That(session.State.RewardDepot, Is.Not.Empty, "前两天的奖励在临时奖励仓里");
        GuideOn();
        IEnumerator Appears(string what)
        {
            yield return WaitFor(() => Exists("m_imgGuideHand"), $"{what}：手指出现", 4);
            AssertHandOn(Find("m_btnDepot"), what);
        }
        yield return Appears("一开始");

        using (var touch = new VirtualTouch())
        {
            yield return touch.Press(1, CellCenter(0));
            yield return null;
            yield return NoHandFor(longer, "按着");
            yield return touch.Release(1);
            float start = Time.realtimeSinceStartup;
            yield return Appears("抬起后");
            Assert.That(Time.realtimeSinceStartup - start, Is.InRange(idle - 0.1f, idle + 0.4f), "抬起后重新等");

            yield return SlideOrderBar(touch, -1.2f);
            yield return NoHandFor(longer, "入口没有完整露出");
            yield return SlideOrderBar(touch, 1.4f);
            yield return Appears("滑回来");
        }

        // 满盘放回空位后恢复，说明不是别的原因不出现。
        for (int cell = 0; cell < session.State.Cells.Count; cell++)
        {
            if (session.State.States[cell] == CellState.Empty)
                PutGuidePiece(session, cell, SPARE_ID);
        }
        yield return WaitForIdle();
        yield return NoHandFor(longer, "满盘");
        Submit(session, MergeCommand.Drag(0, 1), "合成腾出空位");
        yield return WaitForIdle();
        yield return Appears("有空位");

        BoardGuideSaveData.Get.GuideOn = false;
        yield return null;
        yield return NoHandFor(longer, "关掉引导");
        BoardGuideSaveData.Get.GuideOn = true;
        while (session.State.RewardDepot.Count > 0)
        {
            Submit(session, MergeCommand.ClaimReward(session.State.RewardDepot[^1]), "取出奖励");
            yield return WaitForIdle();
            int taken = session.State.States.ToList().IndexOf(CellState.Empty);
            if (taken < 0)
            {
                int spare = session.State.Cells.ToList().IndexOf(SPARE_ID);
                int other = session.State.Cells.ToList().IndexOf(SPARE_ID, spare + 1);
                Submit(session, MergeCommand.Drag(spare, other), "再合成腾出空位");
                yield return WaitForIdle();
            }
        }
        yield return NoHandFor(longer, "仓空了");
    }

    /// <summary>手指横拖订单栏，<paramref name="screens"/> 是占订单栏宽度的几分之几，正数把前面的拖出来；停一下再松手，不带惯性。</summary>
    private static IEnumerator SlideOrderBar(VirtualTouch touch, float screens)
    {
        var bar = Find("m_rectOrderScroll");
        var from = ScreenCenter(bar) - Vector2.right * Mathf.Sign(screens) * ScreenSize(bar).x * 0.4f;
        float width = ScreenSize(bar).x * 0.8f;
        for (float left = Mathf.Abs(screens); left > 1e-3f; left -= 0.8f)
        {
            float part = Mathf.Min(left / 0.8f, 1f);
            yield return touch.Press(1, from);
            for (int step = 1; step <= 10; step++)
                yield return touch.Move(1, from + Vector2.right * Mathf.Sign(screens) * width * part * step / 10);
            yield return new WaitForSecondsRealtime(0.2f);
            yield return touch.Release(1);
        }
        yield return null;
    }

    /// <summary>
    /// 临时奖励仓手指和合成吸引轮流出现，棋子在动时没有手指；发射器手指出现后吸引停播。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideHandsTakeTurnsWithAttracts() => Run(OnPointerBoard(HandTurnSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator HandTurnSteps(IMergeBoardSession session)
    {
        const float emitterWait = 4f;
        using var hands = HandSeconds(0.5f, emitterWait);
        // 每轮动 0.4 秒、尾停 0.25 秒：满一个检查间隔时在尾停里。
        using var attract = BoardAttractConfigMgr.OverrideForTests(new BoardAttractConfig
        {
            CheckIntervalSeconds = 0.5f, MoveCellRatio = 0.1f, PeakScale = 1.2f, PullSeconds = 0.1f, ReturnSeconds = 0.1f,
            PulseGapSeconds = 0f, TailSeconds = 0.25f, StopSeconds = 0.05f
        });
        yield return OpenOnDay(session, HAND_DAY);
        PutGuidePiece(session, HAND_PIECE, SPARE_ID);
        PutGuidePiece(session, HAND_OTHER, SPARE_ID);
        // 吸引播起来后棋子移到飞行层，先取好。
        var item = CellItem(HAND_PIECE);
        yield return WaitForIdle();
        GuideOn();
        bool Moving() => item.localScale.x > 1.01f;
        int turns = 0;
        bool handBefore = false;
        for (float end = Time.realtimeSinceStartup + 3.2f; Time.realtimeSinceStartup < end;)
        {
            bool hand = Exists("m_imgGuideHand");
            Assert.That(hand && Moving(), Is.False, "手指和合成吸引不同时动");
            if (Moving() && handBefore || hand && !handBefore)
                turns++;
            handBefore = hand || handBefore && !Moving();
            yield return null;
        }
        Assert.That(turns, Is.GreaterThanOrEqualTo(4), "手指和合成吸引轮流");

        PutGuidePiece(session, HAND_EMITTER, EmitterForFirstOrder(session));
        var emitter = Find($"MergeCell{HAND_EMITTER}");
        yield return WaitFor(() => !Moving() && HandOn(emitter), "发射器手指", emitterWait + 2);
        yield return new WaitForSecondsRealtime(0.2f);
        for (float end = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < end;)
        {
            Assert.That(Moving(), Is.False, "发射器手指显示时合成吸引停播");
            Assert.That(HandOn(emitter), Is.True, "发射器手指一直在");
            yield return null;
        }
    }

    /// <summary>有手指，并且指尖落在 <paramref name="node"/> 里。</summary>
    private static bool HandOn(GameObject node)
    {
        if (!Exists("m_imgGuideHand"))
            return false;
        var hand = Find("m_imgGuideHand");
        var camera = hand.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera;
        return ScreenRect(node, camera).Contains(RectTransformUtility.WorldToScreenPoint(camera, hand.transform.position));
    }

    /// <summary>三档屏幕上只有手指的两种提示：整只手在画面内，指尖在目标里，不盖目标中心。</summary>
    [UnityTest]
    public IEnumerator BoardGuideHandsFitEveryScreen() => Run(GuideDayScreens("board-guide-hand", HandScreen));

    private static IEnumerator HandScreen(IMergeBoardSession session, RenderTexture target)
    {
        using var scope = HandSeconds(0.5f, 0.5f);
        yield return OpenOnDay(session, HAND_DAY);
        GuideOn();
        var camera = Find("m_rectOrderScroll").GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera;
        Assert.That(camera.targetTexture, Is.SameAs(target), "界面画在这一档的纹理上");
        foreach (var (shot, node) in new[] { ("1-depot", "m_btnDepot"), ("2-emitter", $"MergeCell{HAND_EMITTER}") })
        {
            string what = $"{target.name} {shot}";
            if (shot == "2-emitter")
                PutGuidePiece(session, HAND_EMITTER, EmitterForFirstOrder(session));
            yield return WaitFor(() => HandOn(Find(node)), what, 4);
            AssertHandOn(Find(node), what);
            yield return CaptureTarget(target, $"{target.name}-{shot}");
            yield return WatchHand(target, what, camera, Array.Empty<Rect>(), ScreenRect(Find(node), camera));
        }
    }

    /// <summary>底部信息栏现在只有引导的短句：没有标题和按钮。</summary>
    private static void AssertNote(string note, string what)
    {
        Assert.That(Exists("m_textGuideNote"), Is.True, $"{what}：信息栏有短句");
        Assert.That(Shown("m_textGuideNote"), Is.EqualTo(note), $"{what}：信息栏短句");
        Assert.That(Exists("m_goInfoTitle") || Exists("m_goActions") || Exists("m_textFeedback"), Is.False, $"{what}：没有标题、说明和按钮");
    }

    /// <summary>没有短句，信息栏照旧写着 <paramref name="description"/>。</summary>
    private static void AssertNoNote(string description, string what)
    {
        Assert.That(Exists("m_textGuideNote"), Is.False, $"{what}：没有短句");
        Assert.That(Shown("m_textFeedback"), Is.EqualTo(description), $"{what}：信息栏照旧");
    }

    private static string NoteOf(int text, params int[] pieces) =>
        G.R(text, pieces.Select(piece => (object)new MergeBoardTexts().PieceName(piece)).ToArray());

    /// <summary>引导显示时信息栏是短句；选中棋子换成它的说明，取消选中换回短句；弹窗盖住时换成常驻提示，关掉引导时照旧是空的。</summary>
    [UnityTest]
    public IEnumerator BoardGuideInfoBarFollowsTheLine() => Run(OnPointerBoard(InfoBarSteps, ArrangeOpeningBoard));

    private static IEnumerator InfoBarSteps(IMergeBoardSession session)
    {
        yield return null;
        AssertNoNote("", "没有引导");
        GuideOn();
        yield return WaitSays(SAY_HANGERS, "开局");
        AssertNote(G.R(NOTE_DEFAULT), "开局教学");
        yield return Tap(TEACH_FIRST);
        Assert.That(Says(SAY_HANGERS), Is.True, "引导还在");
        AssertNoNote(new MergeBoardTexts().PieceDescription(GUIDE_HANGER_ID), "选中棋子");
        Assert.That(Exists("m_goInfoTitle"), Is.True, "标题照旧");
        yield return Tap(SPARE_EMPTY);
        AssertNote(G.R(NOTE_DEFAULT), "取消选中");

        yield return Click(Find("m_btnShop"));
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MergeShopUI>() != null, "商城打开");
        yield return null;
        AssertNote(G.R(TIP_DEFAULT), "引导收起，换成常驻提示");
        GameModule.UIModule.CloseWindow<MergeShopUI>();
        yield return WaitSays(SAY_HANGERS, "商城关闭后");
        AssertNote(G.R(NOTE_DEFAULT), "商城关闭后");
        BoardGuideSaveData.Get.GuideOn = false;
        yield return null;
        yield return null;
        AssertNoNote("", "关掉引导");
    }

    /// <summary>第 2 天教取临时奖励仓：刚出现时订单栏自己滑回最前，之后玩家滑走就不再滑回来，弹窗打断过也一样。约 9 秒，都是停手时间。</summary>
    [UnityTest]
    public IEnumerator BoardGuideSlidesOnlyOnceToTheDepot() => Run(OnPointerBoard(SlideOnceSteps, ArrangeEmptyGuideBoard));

    private static IEnumerator SlideOnceSteps(IMergeBoardSession session)
    {
        yield return OpenOnDay(session, 2);
        var content = (RectTransform)Find("m_rectOrderContent").transform;
        using var touch = new VirtualTouch();
        IEnumerator SlideAway()
        {
            yield return SlideOrderBar(touch, -0.7f);
            // 拖过头时列表自己弹回尽头。
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(content.anchoredPosition.x, Is.LessThan(-100f), "玩家把订单栏滑走了");
        }
        IEnumerator Stays(string what)
        {
            // 比会滑回来的句子的停手时间再久一点。
            float rest = IntroBoard().Guide.Settings.RailReturnSeconds + 0.8f;
            float held = content.anchoredPosition.x;
            for (float end = Time.realtimeSinceStartup + rest; Time.realtimeSinceStartup < end;)
            {
                Assert.That(content.anchoredPosition.x, Is.EqualTo(held).Within(1f), $"{what}：不滑回来");
                yield return null;
            }
        }

        yield return SlideAway();
        GuideOn();
        yield return WaitSays(SAY_DEPOT, "刚出现");
        Assert.That(content.anchoredPosition.x, Is.Zero.Within(1.5f), "自己滑回最前");
        yield return SlideAway();
        yield return Stays("滑走后停手");
        yield return Click(Find("m_btnShop"));
        yield return WaitFor(() => GameModule.UIModule.GetWindow<MergeShopUI>() != null, "商城打开");
        yield return null;
        GameModule.UIModule.CloseWindow<MergeShopUI>();
        yield return Stays("弹窗打断后");
        yield return SlideOrderBar(touch, 0.9f);
        yield return WaitSays(SAY_DEPOT, "玩家自己滑回来");
    }
}
