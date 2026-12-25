using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 棋盘引导的画面（spec #570，票 #572）：直接把“当前这句”交给棋盘页，核对对话框、高亮、手指在三档屏幕上的位置，
/// 收起与点击穿透，拖动时让开，阿律的动作与释放。该说哪一句由 GameClientTests 的 BoardGuide 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 7 列棋盘：两枚衣架相邻，一枚远；衣箱在第一枚衣架下一行、第二枚的正下方。
    private const int GUIDE_A = 30, GUIDE_B = 31, GUIDE_FAR = 48, GUIDE_SUITCASE = 38;
    private const int GUIDE_HANGER_ID = 401, GUIDE_SUITCASE_ID = 404, GUIDE_BRUSH_ID = 601;

    // 对话框里看得见的部分（左上原点、y 向下，1080 宽设计像素）：头顶、头像圆框、名字条、气泡。
    private static readonly Rect[] s_guideDialogueParts =
        { new(60, 0, 210, 67), new(30, 67, 270, 270), new(365, 35, 400, 84), new(319, 86, 727, 223) };

    /// <summary>
    /// 三档屏幕上的五种目标，外加棋盘四角：对话整体在画面内、不盖任何目标；手指在一次轻点的全程都在画面内，指尖落在目标内，
    /// 不盖目标中心，也不盖对话。相邻两格合成一个框，远的两格各一个。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideFitsEveryScreen() => Run(BoardGuideFitsEveryScreenSteps());

    private static IEnumerator BoardGuideFitsEveryScreenSteps()
    {
        // 先进登录场景再换相机的目标纹理：换场景会销毁旧相机，第一档就画不到纹理上。
        yield return LoadLogin();
        yield return OnEveryScreen("board-guide", target => OnPointerBoard(session => BoardGuideScreen(session, target), ArrangeGuideBoard));
    }

    private static IEnumerator BoardGuideScreen(IMergeBoardSession session, RenderTexture target)
    {
        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(GUIDE_BRUSH_ID), out var stored) && stored == MergeRejection.None, Is.True,
            "临时奖励仓放一把刷子");
        yield return WaitForIdle();
        int order = session.Rules.Days[0].OrderIds[0];
        var cards = OrderCards();
        var card = Find(cards.First(item => item.name == "MergeOrder0").gameObject, "m_rectCard");
        GameObject CellAt(int cell) => Find($"MergeCell{cell}");

        yield return CheckGuide(target, "single", GuideLine("single", 51000520, 51000521, GuideCell(GUIDE_SUITCASE)).WithHand(GuideCell(GUIDE_SUITCASE)),
            1, CellAt(GUIDE_SUITCASE));
        yield return new WaitForEndOfFrame();
        var frame = ReadTarget(target);
        AssertPainted(frame, target.name);
        Object.Destroy(frame);
        yield return CheckGuide(target, "adjacent", GuidePair("adjacent", GUIDE_A, GUIDE_B), 1, CellAt(GUIDE_A), CellAt(GUIDE_B));
        yield return CheckGuide(target, "far", GuidePair("far", GUIDE_A, GUIDE_FAR), 2, CellAt(GUIDE_A), CellAt(GUIDE_FAR));
        var orderTarget = new MergeGuideTarget(MergeGuideTargetKind.Order, order);
        yield return CheckGuide(target, "order", GuideLine("order", 51000511, 51000512, orderTarget).WithHand(orderTarget), 1, card);
        var depotTarget = new MergeGuideTarget(MergeGuideTargetKind.Depot);
        yield return CheckGuide(target, "depot", GuideLine("depot", 51000506, 51000505, depotTarget).WithHand(depotTarget), 1, Find("m_btnDepot"));
        // 四角用句子自带的手指，比等久了才出现的大。
        foreach (int corner in new[] { 0, 6, session.State.Cells.Count - 7, session.State.Cells.Count - 1 })
        {
            var line = GuideLine($"corner{corner}", 51000520, 51000521, GuideCell(corner));
            line.Hand = GuideCell(corner);
            yield return CheckGuide(target, null, line, 1, CellAt(corner));
        }
        IntroBoard().ShowGuide(null);
        yield return null;
        Assert.That(Exists("m_canvasGroupGuide") || Exists("m_imgGuideHand"), Is.False, "没有引导时画面收起");
    }

    /// <summary>显示一句，逐帧核对手指从抬起到按下（半次轻点）；<paramref name="shot"/> 不为空时取图。</summary>
    private static IEnumerator CheckGuide(RenderTexture screen, string shot, MergeGuideLine line, int boxes, params GameObject[] targets)
    {
        string what = $"{screen.name} {line.Key}";
        var board = IntroBoard();
        board.ShowGuide(line);
        yield return WaitFor(() => board.Guide.Actor.Graphic != null, "阿律加载完成");
        yield return new WaitForSecondsRealtime(0.25f);
        var (camera, parts, nodes) = AssertGuideDrawn(screen, what, boxes, targets);
        Assert.That(Exists("m_imgGuideHand"), Is.EqualTo(line.Hand != null), $"{what}：有没有手指");
        Assert.That(board.Guide.HandShown, Is.EqualTo(line.Hand != null), $"{what}：告知手指已画出");
        if (line.Hand != null)
        {
            // 手指消失一帧再出现，轻点从抬起开始。
            board.ShowGuide(new MergeGuideLine { Key = line.Key, Lead = line.Lead, Text = line.Text, Focus = line.Focus });
            yield return null;
            Assert.That(Exists("m_imgGuideHand") || board.Guide.HandShown, Is.False, $"{what}：同一句去掉手指");
            board.ShowGuide(line);
            yield return null;
            yield return WatchHand(screen, what, camera, parts, nodes[0]);
        }
        if (shot != null)
            yield return CaptureTarget(screen, $"{screen.name}-{shot}");
    }

    /// <summary>逐帧核对手指从抬起到按下：整只在画面内，指尖落在目标 <paramref name="node"/> 内，不盖目标中心，也不盖对话。</summary>
    private static IEnumerator WatchHand(RenderTexture screen, string what, Camera camera, Rect[] parts, Rect node)
    {
        var hand = Find("m_imgGuideHand");
        float press = IntroBoard().Guide.Settings.TapSeconds / 2;
        for (float end = Time.realtimeSinceStartup + press + 0.03f; Time.realtimeSinceStartup < end;)
        {
            var rect = ScreenRect(hand, camera);
            Vector2 tip = RectTransformUtility.WorldToScreenPoint(camera, hand.transform.position);
            Assert.That(Contains(new Rect(0, 0, screen.width, screen.height), rect), Is.True, $"{what}：手指 {rect} 在画面内");
            Assert.That(node.Contains(tip), Is.True, $"{what}：指尖 {tip} 在目标 {node} 内");
            Assert.That(rect.Contains(node.center), Is.False, $"{what}：手指 {rect} 不盖目标中心 {node.center}");
            Assert.That(parts.Any(part => part.Overlaps(rect)), Is.False, $"{what}：手指 {rect} 不盖对话");
            yield return null;
        }
    }

    /// <summary>
    /// 现在画着的引导：高亮框数对、都在画面内（箭头画在两框之间，随框在内），对话整体在这一档画面内、不盖任何目标。
    /// 返回界面相机、对话各部分和目标在屏幕上的矩形。
    /// </summary>
    private static (Camera Camera, Rect[] Parts, Rect[] Nodes) AssertGuideDrawn(RenderTexture screen, string what, int boxes,
        params GameObject[] targets)
    {
        var guide = IntroBoard().Guide;
        Assert.That(guide.Boxes.Count, Is.EqualTo(boxes), $"{what}：高亮框数");
        var canvas = guide.rectTransform.rect;
        foreach (var box in guide.Boxes)
        {
            Assert.That(box.Left >= -0.5f && box.Top >= -0.5f && box.Right <= canvas.width + 0.5f && box.Bottom <= canvas.height + 0.5f, Is.True,
                $"{what}：高亮框 左 {box.Left} 上 {box.Top} 右 {box.Right} 下 {box.Bottom} 在画面 {canvas.size} 内");
        }
        var dialogue = Find("m_btnGuideDialogue");
        var camera = dialogue.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(camera.targetTexture, Is.SameAs(screen), $"{what}：界面画在这一档的纹理上");
        var area = ScreenRect(dialogue, camera);
        // 摆在高亮左边的对话整组缩小，从画面左缘排到离高亮 20 设计像素处。
        float scale = guide.Line.DialogueLeft ? (guide.Boxes[0].Left - 20f) / 1080f : 1f;
        Assert.That(area.width, Is.EqualTo(screen.width * scale).Within(1f), $"{what}：对话框的宽");
        float unit = area.width / 1080f;
        var parts = s_guideDialogueParts.Select(part =>
            new Rect(area.x + part.x * unit, area.yMax - part.yMax * unit, part.width * unit, part.height * unit)).ToArray();
        var nodes = targets.Select(node => ScreenRect(node, camera)).ToArray();
        foreach (var part in parts)
        {
            Assert.That(Contains(new Rect(0, 0, screen.width, screen.height), part), Is.True, $"{what}：对话 {part} 在画面内");
            foreach (var node in nodes)
                Assert.That(part.Overlaps(node), Is.False, $"{what}：对话 {part} 不盖目标 {node}");
        }
        return (camera, parts, nodes);
    }

    /// <summary>点气泡只收起对话，高亮还在；同一句再传不恢复，换一句重新出现。点对话框的透明处时下面的棋子被选中。</summary>
    [UnityTest]
    public IEnumerator BoardGuideDialogueFoldsAndLetsTouchesThrough() => Run(OnPointerBoard(BoardGuideFoldSteps, ArrangeGuideBoard));

    private static IEnumerator BoardGuideFoldSteps(IMergeBoardSession session)
    {
        var board = IntroBoard();
        var line = GuideLine("first", 51000520, 51000521, GuideCell(GUIDE_SUITCASE));
        board.ShowGuide(line);
        yield return new WaitForSecondsRealtime(0.4f);

        // 目标正上方的一格压在对话框节点里、气泡下沿以外。
        var dialogue = Find("m_btnGuideDialogue");
        var camera = dialogue.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var through = CellCenter(GUIDE_B);
        Assert.That(ScreenRect(dialogue, camera).Contains(through), Is.True, "这一格的中心在对话框节点里");
        yield return Tap(GUIDE_B);
        Assert.That(Exists("m_tfChoose") && Vector2.Distance(ScreenCenter(Find("m_tfChoose")), through) < 1f, Is.True, "透明处下面的棋子被选中");
        Assert.That(Exists("m_btnGuideDialogue"), Is.True, "对话还在");

        var bubble = ScreenCenter(Find("m_textGuideText"));
        Assert.That(RaycastTop(bubble), Is.SameAs(dialogue), "气泡接到点击");
        var pointer = ScreenPointer.Press(bubble, dialogue);
        pointer.Release();
        yield return null;
        Assert.That(Exists("m_btnGuideDialogue"), Is.False, "点气泡后对话收起");
        Assert.That(Exists("m_rectGuideFocus") && board.Guide.Boxes.Count == 1, Is.True, "高亮还在");
        board.ShowGuide(line);
        yield return null;
        Assert.That(Exists("m_btnGuideDialogue"), Is.False, "同一句不恢复");
        board.ShowGuide(GuidePair("second", GUIDE_A, GUIDE_B));
        yield return null;
        Assert.That(Exists("m_btnGuideDialogue"), Is.True, "换一句重新出现");
    }

    /// <summary>拿起要合的棋子时对话让开、高亮保留，棋子画在引导之上；拿起别的棋子时整层让开。松手后恢复。</summary>
    [UnityTest]
    public IEnumerator BoardGuideDialogueStepsAsideWhileDragging() => Run(OnPointerBoard(BoardGuideDragSteps, ArrangeGuideBoard));

    private static IEnumerator BoardGuideDragSteps(IMergeBoardSession session)
    {
        IntroBoard().ShowGuide(GuidePair("pair", GUIDE_A, GUIDE_B));
        yield return WaitFor(() => Exists("m_btnGuideDialogue"), "对话出现");
        foreach (var (cell, focused) in new[] { (GUIDE_A, true), (GUIDE_FAR, false) })
        {
            var home = CellCenter(cell);
            var pointer = ScreenPointer.Press(home, Find($"MergeCell{cell}"));
            pointer.MoveTo(home + Vector2.down * ScreenSize(Find($"MergeCell{cell}")).y / 2);
            pointer.MoveTo(home + Vector2.down * 2);
            yield return null;
            yield return null;
            Assert.That(Exists("m_btnGuideDialogue"), Is.False, $"拿起第 {cell} 格时没有对话");
            Assert.That(Exists("m_rectGuideFocus"), Is.EqualTo(focused), $"拿起第 {cell} 格时的高亮");
            if (focused)
                Assert.That(IntroBoard().Guide.transform.GetSiblingIndex(), Is.LessThan(Find("m_tfFly").transform.GetSiblingIndex()),
                    "拿起的棋子画在引导之上");
            pointer.Release();
            yield return WaitSettled();
            yield return null;
            Assert.That(Exists("m_btnGuideDialogue") && Exists("m_rectGuideFocus"), Is.True, "松手后恢复");
        }
    }

    /// <summary>
    /// 第一次说话等阿律加载好才出现。普通句播讲解、欢呼句播欢呼，各播完一次后循环等待；说到一半换句立即说新的一句。只有手指的一句不出现对话和高亮。关页后骨骼数据归还。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardGuideDialogueActorSpeaksThenWaits() => Run(BoardGuideActorSteps());

    private static IEnumerator BoardGuideActorSteps()
    {
        yield return LoadLogin();
        int baseline = SkeletonDataRefs(MergeBoardGuideActor.SKELETON);
        yield return OnPointerBoard(_ => BoardGuideActorBoardSteps(baseline), ArrangeGuideBoard);
        yield return WaitFor(() => SkeletonDataRefs(MergeBoardGuideActor.SKELETON) == baseline, "关页后骨骼数据归还");
    }

    private static IEnumerator BoardGuideActorBoardSteps(int baseline)
    {
        var board = IntroBoard();
        board.ShowGuide(new MergeGuideLine { Key = "hand" }.WithHand(GuideCell(GUIDE_SUITCASE)));
        yield return null;
        Assert.That(Exists("m_imgGuideHand"), Is.True, "只有手指");
        Assert.That(Exists("m_canvasGroupGuide"), Is.False, "没有对话和高亮");
        Assert.That(SkeletonDataRefs(MergeBoardGuideActor.SKELETON), Is.EqualTo(baseline), "没有对话时不加载阿律");

        var talk = GuideLine("talk", 51000520, 51000521, GuideCell(GUIDE_SUITCASE));
        board.ShowGuide(talk);
        yield return WaitFor(() => Exists("m_canvasGroupGuide"), "第一次说话");
        Assert.That(board.Guide.Actor.Graphic != null, Is.True, "对话出现时阿律已加载好，头像框不空着");
        Spine.TrackEntry Track() => OrderRoleTrack(board.Guide.Actor.Graphic);
        Assert.That(Track().Animation.Name, Is.EqualTo(MergeBoardGuideActor.TALK));
        Assert.That(DrawnGuideRaycasts(board), Is.Empty, "立绘不接射线");
        yield return new WaitForSeconds(0.5f);

        var cheer = GuideLine("cheer", 51000511, 51000512, GuideCell(GUIDE_SUITCASE));
        cheer.Cheer = true;
        board.ShowGuide(cheer);
        Assert.That(Track().Animation.Name, Is.EqualTo(MergeBoardGuideActor.CHEER), "说到一半换句，立即说新的一句");
        var speaking = Track();
        int completed = 0;
        speaking.Complete += _ => completed++;
        yield return new WaitForSeconds(1f);
        board.ShowGuide(cheer);
        Assert.That(Track(), Is.SameAs(speaking), "同一句再传不重播");
        yield return WaitFor(() => Track().Animation.Name == MergeBoardGuideActor.WAIT, "说完回等待", 3);
        Assert.That(completed, Is.EqualTo(1), "欢呼播完一次");
        Assert.That(Track().Loop, Is.True, "等待循环");

        board.ShowGuide(talk);
        Assert.That(Track().Animation.Name, Is.EqualTo(MergeBoardGuideActor.TALK), "换回普通句播讲解");
        yield return WaitFor(() => Track().Animation.Name == MergeBoardGuideActor.WAIT, "讲解后回等待", 4);
        Assert.That(SkeletonDataRefs(MergeBoardGuideActor.SKELETON), Is.EqualTo(baseline + 1), "只借出一份骨骼数据");
    }

    private static string[] DrawnGuideRaycasts(MergeBoardUI board) => board.Guide.Actor.Graphic.GetComponentsInChildren<Graphic>(true)
        .Where(graphic => graphic.raycastTarget).Select(graphic => graphic.name).ToArray();

    private static MergeGuideTarget GuideCell(int cell) => new(MergeGuideTargetKind.Cell, cell);

    private static MergeGuideLine GuideLine(string key, int lead, int text, params MergeGuideTarget[] focus) =>
        new() { Key = key, Lead = G.R(lead), Text = G.R(text), Focus = focus };

    private static MergeGuideLine GuidePair(string key, int from, int to)
    {
        var line = GuideLine(key, 51000481, 51000482, GuideCell(from), GuideCell(to));
        line.Arrow = true;
        return line;
    }

    /// <summary>正式的初始棋盘、订单和日程，换上本组用例要的几枚棋子。</summary>
    private static void ArrangeGuideBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "引导用例按 7 列摆");
        tables.InitialCells = production.InitialBoard.Select((cell, index) => index switch
        {
            GUIDE_A or GUIDE_B or GUIDE_FAR => new MergeInitialCell(cell.Id, cell.X, cell.Y, GUIDE_HANGER_ID, CellState.Normal, 0, cell.Rewards),
            GUIDE_SUITCASE => new MergeInitialCell(cell.Id, cell.X, cell.Y, GUIDE_SUITCASE_ID, CellState.Normal, 0, cell.Rewards),
            _ => cell
        }).ToArray();
        tables.Schedules = production.Schedules.Values.ToArray();
    }
}
