using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 松手与收拢（spec #266 BoardSettle，票 #270），手势经实际输入模块（虚拟触屏）：移动、交换立即兑现，两枚棋子从各自松手前的可见位置
/// 收拢、不闪回，选中框跟目标；交换后仍在收拢就交付，只飞一枚、订单只兑现一次。盘外松手回源，途中按住运动图标再抓，旧收拢不抢新手势。
/// 换配置后按新速度和终止距离收拢；切后台、恢复快照立即清理飞行层、射线与缩放。交换图标经过第三格时，按住运动图标取它提交后的身份，
/// 只按第三格时取该格自己的身份。收拢的数值与玩法侧不变由 GameClientTests 的 BoardSettle 用例覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 受控棋盘（7 列）：A、O 是同种产品 p，X 是订单要的 q（第 1 天唯一一单），D 是另一种产品 w，在 A 与 X 之间的第 3 行上。
    private const int SETTLE_A = 22, SETTLE_X = 26, SETTLE_D = 25, SETTLE_O = 15, SETTLE_EMPTY = 16, SETTLE_FREE = 30,
        SETTLE_FREE2 = 31;

    [UnityTest]
    public IEnumerator BoardSettleMovesSwapsReturnsAndRegrabsFromTheVisiblePosition() =>
        Run(OnPointerBoard(BoardSettleSteps, ArrangeSettleBoard));

    private static IEnumerator BoardSettleSteps(IMergeBoardSession session)
    {
        var config = BoardGestureConfigMgr.Instance.Config;
        float speed = config.SettleSpeed, end = config.SettleEndDistance;
        using var log = new CommitLog(session);
        using var touch = new VirtualTouch();
        int p = session.State.Cells[SETTLE_A], q = session.State.Cells[SETTLE_X];
        // 每格的棋子节点固定属于这一格（收拢中挂在飞行层），开局都在格子里时取好。
        RectTransform itemA = CellItem(SETTLE_A), itemX = CellItem(SETTLE_X), o = CellItem(SETTLE_O), e = CellItem(SETTLE_EMPTY);
        try
        {
            Assert.That(speed, Is.EqualTo(10f), "spec #266：收拢速度 10");
            Assert.That(end, Is.EqualTo(1f), "spec #266：收拢终止距离 1");

            // 交换：逐帧核对两枚棋子都从松手前的可见位置向各自的新格收拢，距离只减不增（不闪回），选中框跟目标。
            yield return touch.Press(1, CellCenter(SETTLE_A));
            yield return touch.Move(1, CellCenter(SETTLE_X));
            yield return null;
            Vector2 visible = ScreenOf(itemA);
            yield return touch.Release(1);
            Assert.That(log.Drags, Is.EqualTo(new[] { (SETTLE_A, SETTLE_X) }), "交换提交一次");
            // 交换后 X 格的棋子节点显示拖过来的 p，A 格的节点显示被换的 q。
            var toX = itemX;
            var toA = itemA;
            Assert.That(toX.parent.name, Is.EqualTo("m_tfFly"), "拖动的棋子在收拢");
            Assert.That(toA.parent.name, Is.EqualTo("m_tfFly"), "被换的棋子在收拢");
            float first = Vector2.Distance(ScreenOf(toX), CellCenter(SETTLE_X));
            Assert.That(first, Is.LessThanOrEqualTo(Vector2.Distance(visible, CellCenter(SETTLE_X)) + 0.5f), "拖动的棋子从松手位置出发");
            float back = Vector2.Distance(ScreenOf(toA), CellCenter(SETTLE_A));
            float span = Vector2.Distance(CellCenter(SETTLE_X), CellCenter(SETTLE_A));
            Assert.That(back, Is.InRange(span * 0.6f, span + 0.5f), "被换的棋子从 X 格出发，没有先闪到 A 格");
            Assert.That(Vector2.Distance(ScreenCenter(Find("m_tfChoose")), CellCenter(SETTLE_X)), Is.LessThan(1f), "选中框跟目标");
            float lastX = first, lastA = back;
            int frames = 0;
            while (Settling())
            {
                yield return null;
                frames++;
                float dx = toX.parent.name == "m_tfFly" ? Vector2.Distance(ScreenOf(toX), CellCenter(SETTLE_X)) : 0;
                float da = toA.parent.name == "m_tfFly" ? Vector2.Distance(ScreenOf(toA), CellCenter(SETTLE_A)) : 0;
                Assert.That(dx, Is.LessThanOrEqualTo(lastX + 0.5f), $"第 {frames} 帧拖动的棋子不回退");
                Assert.That(da, Is.LessThanOrEqualTo(lastA + 0.5f), $"第 {frames} 帧被换的棋子不回退");
                lastX = dx;
                lastA = da;
                Assert.That(frames, Is.LessThan(600), "收拢结束");
            }
            Debug.Log($"[BoardSettle] swap settled in {frames} frames, start {first:0.0}/{back:0.0}px");
            Assert.That(session.State.Cells[SETTLE_A], Is.EqualTo(q));
            Assert.That(session.State.Cells[SETTLE_X], Is.EqualTo(p));

            // 换回来并取图：松手前、首帧、收拢中和终点。
            yield return touch.Press(1, CellCenter(SETTLE_X));
            yield return touch.Move(1, CellCenter(SETTLE_A));
            yield return null;
            yield return Capture("board-settle-swap-before");
            yield return touch.Release(1);
            yield return CaptureSequence("board-settle-swap", 6, 0.06f);
            yield return WaitSettled();
            yield return Capture("board-settle-swap-end");

            // 交换后仍在收拢就点交付：只飞一枚、订单只兑现一次，旧收拢不再把棋子挂回或显示出来。
            yield return touch.Press(1, CellCenter(SETTLE_A));
            yield return touch.Move(1, CellCenter(SETTLE_X));
            yield return touch.Release(1);
            Assert.That(itemA.parent.name, Is.EqualTo("m_tfFly"), "q 仍在收拢");
            var card = OrderCards().Single().gameObject;
            yield return Click(Find(card, "m_btnDeliver"));
            Assert.That(log.Commits.Count(commit => commit.Command.Kind == MergeCommandType.DeliverOrder), Is.EqualTo(1), "交付一次");
            Assert.That(FlyingIcons().Count(icon => icon.parent.name == "m_tfFly"), Is.EqualTo(1), "只飞一枚交付棋子");
            Assert.That(itemA.gameObject.activeSelf, Is.False, "格子里不再显示 q");
            yield return WaitForIdle();
            yield return WaitSettled();
            Assert.That(session.State.OrderDone, Is.All.True, "订单兑现一次");
            yield return new WaitForSeconds(0.8f);
            Assert.That(Settling(), Is.False, "旧收拢不再挂出棋子");
            Assert.That(itemA.gameObject.activeSelf, Is.False, "旧回调不复写已交付的格子");

            // 盘外松手回源，途中按住运动图标再抓：旧收拢停下、不抢新手势，移到空格提交一次。
            yield return touch.Press(1, CellCenter(SETTLE_O));
            yield return touch.Move(1, OffBoard());
            yield return touch.Release(1);
            Assert.That(o.parent.name, Is.EqualTo("m_tfFly"), "盘外松手后收拢");
            var grid = ScreenRectOf((RectTransform)Find("m_gridBoard").transform);
            yield return WaitFor(() => grid.Contains(ScreenOf(o)), "收拢回到棋盘上方", 2);
            Assert.That(o.parent.name, Is.EqualTo("m_tfFly"), "仍在收拢");
            var grab = ScreenOf(o);
            Assert.That(RaycastTop(grab).transform.IsChildOf(o), Is.True, "收拢中的图标在最上层可命中");
            int drags = log.Drags.Count;
            yield return touch.Press(1, grab);
            yield return touch.Move(1, CellCenter(SETTLE_EMPTY));
            yield return new WaitForSeconds(MergeBoardSettleSeconds(o, SETTLE_O, speed, end) + 0.3f);
            Assert.That(o.parent.name, Is.EqualTo("m_tfFly"), "旧收拢的回调不把再抓的棋子挂回");
            Assert.That(o.GetComponent<CanvasGroup>().blocksRaycasts, Is.False, "再抓后不挡射线");
            Assert.That(o.lossyScale.x / Find($"MergeCell{SETTLE_O}").transform.lossyScale.x, Is.EqualTo(config.LiftScale).Within(0.001f),
                "再抓后按拿起倍数");
            yield return touch.Release(1);
            yield return WaitSettled();
            Assert.That(log.Drags.Skip(drags), Is.EqualTo(new[] { (SETTLE_O, SETTLE_EMPTY) }), "再抓后提交一次，身份是原格");
            Assert.That(session.State.Cells[SETTLE_EMPTY], Is.EqualTo(p));

            // 换配置：速度 4、终止距离 10，盘外松手按新参数收拢。
            config.SettleSpeed = 4;
            config.SettleEndDistance = 10;
            yield return touch.Press(1, CellCenter(SETTLE_EMPTY));
            yield return touch.Move(1, OffBoard());
            yield return touch.Release(1);
            float expected = MergeBoardSettleSeconds(e, SETTLE_EMPTY, 4, 10);
            float started = Time.time;
            yield return WaitSettled();
            float took = Time.time - started;
            Debug.Log($"[BoardSettle] config 4/10 expected {expected:0.000}s took {took:0.000}s");
            Assert.That(took, Is.EqualTo(expected).Within(0.1f), "按新速度和终止距离收拢");
            config.SettleSpeed = speed;
            config.SettleEndDistance = end;

            // 切后台、恢复快照：收拢中立即回格，清掉飞行层、射线与缩放。
            foreach (bool restore in new[] { false, true })
            {
                yield return touch.Press(1, CellCenter(SETTLE_EMPTY));
                yield return touch.Move(1, OffBoard());
                yield return touch.Release(1);
                Assert.That(Settling(), Is.True, "收拢中");
                if (restore)
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                else
                {
                    SimulatePause(true);
                    SimulatePause(false);
                }
                Assert.That(Settling(), Is.False, restore ? "恢复快照立即回格" : "切后台立即回格");
                Assert.That(e.localScale, Is.EqualTo(Vector3.one));
                Assert.That(e.GetComponent<CanvasGroup>().blocksRaycasts, Is.True);
                yield return null;
            }

            // 第三格：慢速收拢让交换回来的图标经过 D。按住运动图标取它提交后的身份（A），只按 D 取 D 自己的身份。
            config.SettleSpeed = 2;
            yield return PutPiece(session, SETTLE_A, q);
            yield return touch.Press(1, CellCenter(SETTLE_A));
            yield return touch.Move(1, CellCenter(SETTLE_X));
            yield return touch.Release(1);
            var icon = itemA;
            Assert.That(icon.parent.name, Is.EqualTo("m_tfFly"));
            yield return WaitFor(() => ScreenRect(SETTLE_D).Contains(ScreenOf(icon)), "交换回来的图标经过第三格", 3);
            drags = log.Drags.Count;
            var over = ScreenOf(icon);
            Assert.That(RaycastTop(over).transform.IsChildOf(icon), Is.True, "第三格上方最上层是运动图标");
            yield return touch.Press(1, over);
            yield return touch.Move(1, CellCenter(SETTLE_FREE));
            yield return touch.Release(1);
            yield return WaitSettled();
            Assert.That(log.Drags.Skip(drags), Is.EqualTo(new[] { (SETTLE_A, SETTLE_FREE) }), "按住运动图标：身份是它提交后的 A 格，提交一次");
            Assert.That(session.State.Cells[SETTLE_FREE], Is.EqualTo(p), "移走的是运动图标上的 p");
            Assert.That(session.State.Cells[SETTLE_D], Is.Not.Zero, "第三格的棋子不变");

            int w = session.State.Cells[SETTLE_D];
            yield return PutPiece(session, SETTLE_A, p);
            yield return touch.Press(1, CellCenter(SETTLE_A));
            yield return touch.Move(1, CellCenter(SETTLE_X));
            yield return touch.Release(1);
            yield return WaitFor(() => !ScreenRect(SETTLE_D).Overlaps(ScreenRectOf(icon)), "图标离开第三格", 3);
            Assert.That(Settling(), Is.True, "图标仍在收拢");
            drags = log.Drags.Count;
            Assert.That(RaycastTop(CellCenter(SETTLE_D)).transform.IsChildOf(Find($"MergeCell{SETTLE_D}").transform), Is.True,
                "只按第三格");
            yield return touch.Press(1, CellCenter(SETTLE_D));
            yield return touch.Move(1, CellCenter(SETTLE_FREE2));
            yield return touch.Release(1);
            yield return WaitSettled();
            Assert.That(log.Drags.Skip(drags), Is.EqualTo(new[] { (SETTLE_D, SETTLE_FREE2) }), "只按第三格：身份是第三格，提交一次");
            Assert.That(session.State.Cells[SETTLE_FREE2], Is.EqualTo(w), "移走的是第三格自己的棋子");
            yield return CaptureSettled("board-settle-after");
        }
        finally
        {
            config.SettleSpeed = speed;
            config.SettleEndDistance = end;
        }
    }

    /// <summary>格子 <paramref name="cell"/> 的棋子节点（须在格子里时取）。</summary>
    private static RectTransform CellItem(int cell) => (RectTransform)CellNode(cell, "m_rectItem").transform;

    private static Vector2 ScreenOf(RectTransform item)
    {
        var camera = item.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera;
        return RectTransformUtility.WorldToScreenPoint(camera, item.TransformPoint(item.rect.center));
    }

    private static Rect ScreenRect(int cell)
    {
        var size = ScreenSize(Find($"MergeCell{cell}"));
        return new Rect(CellCenter(cell) - size / 2, size);
    }

    private static Rect ScreenRectOf(RectTransform item)
    {
        var camera = item.GetComponentInParent<UnityEngine.UI.GraphicRaycaster>().eventCamera;
        var min = RectTransformUtility.WorldToScreenPoint(camera, item.TransformPoint(item.rect.min));
        var max = RectTransformUtility.WorldToScreenPoint(camera, item.TransformPoint(item.rect.max));
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    /// <summary>棋子节点从现在的位置收拢回格子 <paramref name="cell"/> 中心要的秒数（距离按格子 ItemRoot 的局部单位）。</summary>
    private static float MergeBoardSettleSeconds(RectTransform item, int cell, float speed, float end)
    {
        var home = Find(Find($"MergeCell{cell}"), "ItemRoot").transform;
        float distance = ((Vector2)home.InverseTransformPoint(item.position)).magnitude;
        return distance <= end ? 0 : Mathf.Log(distance / end) / speed;
    }

    /// <summary>BoardSettle 的受控棋盘与订单：第 1 天唯一一单要 1 个 q，第 2 天一单要 2 个 p。</summary>
    private static void ArrangeSettleBoard(MergeRules production, MergeRuleSources tables)
    {
        Assert.That(production.Width, Is.EqualTo(7), "受控棋盘按 7 列摆");
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).OrderBy(piece => piece.Id).ToArray();
        var p = products.First(piece => piece.MergeResultId != 0);
        var others = products.Where(piece => piece.ChainId != p.ChainId).ToArray();
        int q = others[0].Id, w = others.First(piece => piece.ChainId != others[0].ChainId).Id;
        ArrangeCells(production, tables, index => index switch
        {
            SETTLE_A or SETTLE_O => (p.Id, CellState.Normal),
            SETTLE_X => (q, CellState.Normal),
            SETTLE_D => (w, CellState.Normal),
            _ => (0, CellState.Empty)
        });
        int id = production.Orders.Keys.Max() + 1;
        RewardEntry Gold(int count) => new(RewardType.Gold, 0, count);
        tables.Orders = new[]
        {
            new MergeOrder(id, new[] { new PieceCount(q, 1) }, new[] { Gold(3) }),
            new MergeOrder(id + 1, new[] { new PieceCount(p.Id, 2) }, new[] { Gold(5) })
        };
        tables.Days = new[] { new MergeDay(1, new[] { Gold(1) }, new[] { id }), new MergeDay(2, new[] { Gold(1) }, new[] { id + 1 }) };
    }
}
