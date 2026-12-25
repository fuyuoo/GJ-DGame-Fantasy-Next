using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 蝶加造型机（蝶舞旋风，#613）的完整表现：离线棋盘页摆成策划版 GM“蝴蝶＋吹风机”试用档的局面，提交真实指令。
/// 排期由 GameClientTests 的 ToolShowButterflyWind* 覆盖；录制与帧耗同 <c>OfflineMergeBoardTests.ToolSample.cs</c>。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // spec #607 的时长表：补上第一件、之后每件隔、一件和三件的全长，从指令提交起算；旋风 2.12 秒出现，1.63/1.2 秒后没被扣的回到原格。
    private const float CYCLONE_BEGIN = 2.12f;
    private const float CYCLONE_BACK = 3.48f;
    private const float CYCLONE_FIRST = 3.43f;
    private const float CYCLONE_EACH = 0.142f;
    // 第一次看到要等下一帧，按两帧算。
    private const float CYCLONE_SLACK = 2f / TOOL_SAMPLE_FPS;

    /// <summary>规则在样片局面上卷入、扣掉和补上的件与策划版一致；播完后整盘解锁、没有残留，棋盘停在最终状态。</summary>
    [UnityTest]
    public IEnumerator ToolPlaySampleButterflyWindOne() => Run(ToolSample("butterfly-wind-one", CycloneOneRules,
        session => UseSampleCyclone(session, MergeToolSampleData.ButterflyWindOneEvents)));

    /// <inheritdoc cref="ToolPlaySampleButterflyWindOne"/>
    [UnityTest]
    public IEnumerator ToolPlaySampleButterflyWindThree() => Run(ToolSample("butterfly-wind-three", CycloneThreeRules,
        session => UseSampleCyclone(session, MergeToolSampleData.ButterflyWindThreeEvents)));

    /// <summary>
    /// 补一件、补三件和有一件入仓：造型机在选中的 3×3 区域里绕行；旋风出现前卷入的棋子还在格子里，出现后格子一直空着；
    /// 没被扣的飞回原格，产物逐件落在各自的格子上，第一件与每件之间的间隔、全长都与时长表一致；入仓的飞到临时奖励仓入口，
    /// 之后件数才加一。信息栏按步换说明；目标订单已经齐了的那件，星光到达后才从勾换成底。播完后与逻辑状态一致，没有残留。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayCarriesTheStylerToTheArea() => Run(CycloneSteps());

    private static IEnumerator CycloneSteps()
    {
        yield return LoadLogin();
        yield return OnToolSampleBoard("cyclone-one", CycloneOneRules,
            (session, _) => WatchCyclone(session, MergeToolSampleData.ButterflyWindOneEvents, 4.45f, "补一件"));
        yield return OnToolSampleBoard("cyclone-three", CycloneThreeRules,
            (session, _) => WatchCyclone(session, MergeToolSampleData.ButterflyWindThreeEvents, 4.74f, "补三件", (43, 4f), (58, 4.145f)));
        // 四件比三件多一个间隔。
        yield return OnToolSampleBoard("cyclone-depot", CycloneDepotRules,
            (session, _) => WatchCyclone(session, MergeToolSampleData.ButterflyWindDepotEvents, 4.88f, "有一件入仓"));
    }

    /// <param name="ticks">目标订单已经齐了的那件在哪一格，和补给这张订单的星光何时到达。</param>
    private static IEnumerator WatchCyclone(IMergeBoardSession session, MergeEvent[] events, float seconds, string what,
        params (int Cell, float Star)[] ticks)
    {
        var board = IntroBoard();
        var before = session.State.Cells.ToArray();
        var swept = events.Where(item => item.Kind == MergeEventKind.PieceSwept).ToArray();
        var fills = events.Where(item => item.Kind == MergeEventKind.ButterflyFilled).ToArray();
        var area = new Vector2(MergeToolSampleData.ButterflyWindCenter % MergeToolSampleData.Columns + 0.5f,
            MergeToolSampleData.ButterflyWindCenter / MergeToolSampleData.Columns + 0.5f);
        var landed = new float[fills.Length];
        bool carried = false, returned = false;
        // 分步说明按 spec #607 的时刻表：锁定一件写棋子名，多件写件数；最后一件命中后 0.56/1.2 秒写补齐几件。
        var notes = new (float Time, string Text)[]
        {
            (0, G.R(51000872)),
            (1.22f, fills.Length == 1 ? G.R(51000874, G.R(TbMergePieceConfig.DataMap[fills[0].Piece].NameTextId)) : G.R(51000875, fills.Length)),
            (CYCLONE_BEGIN, G.R(51000876, swept.Length, swept.Count(item => item.SweptAway))),
            (CYCLONE_FIRST + (fills.Length - 1) * CYCLONE_EACH + 0.467f, G.R(51000879, G.R(51000881), fills.Length))
        };
        // 每帧固定推进六十分之一秒，量到的时刻不受机器快慢影响。
        Time.captureFramerate = TOOL_SAMPLE_FPS;
        try
        {
            float start = Time.time, age = 0;
            UseSampleCyclone(session, events);
            for (; !board.Idle; age = Time.time - start)
            {
                Assert.That(age, Is.LessThan(seconds + 1), $"{what}：在期限内播完");
                foreach (var item in swept)
                {
                    if (age < CYCLONE_BEGIN - CYCLONE_SLACK)
                        Assert.That(IconName(item.Source), Is.EqualTo(PieceIcon(before[item.Source])), $"{what}：第 {age:0.00} 秒第 {item.Source} 格还没卷走");
                    else if (age > CYCLONE_BEGIN + CYCLONE_SLACK && age < seconds - CYCLONE_SLACK)
                        Assert.That(IconName(item.Source), Is.Null, $"{what}：第 {age:0.00} 秒第 {item.Source} 格空着");
                }
                foreach (var fill in fills.Where(fill => fill.Target >= 0 && age < seconds - CYCLONE_SLACK))
                    Assert.That(IconName(fill.Target), Is.Not.EqualTo(PieceIcon(fill.Piece)), $"{what}：第 {age:0.00} 秒没有提前露出产物");

                // 合体后到起飞，造型机画在蝴蝶前面，其余时候在后面。
                if (Mathf.Min(Mathf.Abs(age - 0.43f), Mathf.Abs(age - 0.72f)) > CYCLONE_SLACK)
                {
                    Assert.That(Find("m_rectToolMovers").transform.GetSiblingIndex() > Find("m_rectToolWings").transform.GetSiblingIndex(),
                        Is.EqualTo(age is > 0.43f and < 0.72f), $"{what}：第 {age:0.00} 秒造型机与蝴蝶的先后");
                }
                if (notes.All(note => Mathf.Abs(age - note.Time) > CYCLONE_SLACK) && age > 0)
                    Assert.That(Shown("m_textGuideNote"), Is.EqualTo(notes.Last(note => note.Time < age).Text), $"{what}：第 {age:0.00} 秒信息栏");
                foreach (var (cell, star) in ticks)
                {
                    if (Mathf.Abs(age - star) > CYCLONE_SLACK && age < seconds - CYCLONE_SLACK)
                        Assert.That(OrderTick(cell).activeInHierarchy, Is.EqualTo(age < star), $"{what}：第 {age:0.00} 秒第 {cell} 格的勾等星光到达才换底");
                }

                if (age is > 2.3f and < 2.9f)
                {
                    var styler = OnToolLayer("m_rectToolMovers").Single(item => item.Icon == PieceIcon(MergeToolSampleData.Dryer));
                    Assert.That(Mathf.Max(Mathf.Abs(styler.At.x - area.x), Mathf.Abs(styler.At.y - area.y)), Is.LessThan(1.5f), $"{what}：造型机在选中的区域里");
                    carried = true;
                }
                if (age > CYCLONE_BACK + CYCLONE_SLACK && age < seconds - CYCLONE_SLACK)
                {
                    var home = OnToolLayer("m_rectToolPieces").Select(item => (Cell: CellAt(item.At), item.Icon)).OrderBy(item => item.Cell);
                    Assert.That(home, Is.EqualTo(swept.Where(item => !item.SweptAway).Select(item => (item.Source, PieceIcon(before[item.Source])))),
                        $"{what}：第 {age:0.00} 秒没被扣的都在原格");
                    returned = true;
                }
                var finish = OnToolLayer("m_rectToolFinish").ToArray();
                for (int i = 0; i < fills.Length; i++)
                {
                    var goal = fills[i].Target >= 0 ? new Vector2(fills[i].Target % MergeToolSampleData.Columns + 0.5f, fills[i].Target / MergeToolSampleData.Columns + 0.5f)
                        : OnToolStage(board.OrderBar.Depot.position);
                    if (landed[i] == 0 && finish.Any(item => item.Icon == PieceIcon(fills[i].Piece) && (item.At - goal).magnitude < 1e-3f))
                        landed[i] = age;
                }
                if (landed[^1] == 0)
                    Assert.That(CycloneDepot(), Is.Zero, $"{what}：第 {age:0.00} 秒没有提前入仓");
                yield return null;
            }
            Assert.That(age, Is.EqualTo(seconds).Within(CYCLONE_SLACK), $"{what}：全长");
        }
        finally
        {
            Time.captureFramerate = 0;
        }
        Assert.That(carried, Is.True, $"{what}：看到造型机绕行");
        Assert.That(returned, Is.True, $"{what}：看到飞回之后");
        for (int i = 0; i < fills.Length; i++)
            Assert.That(landed[i], Is.EqualTo(CYCLONE_FIRST + i * CYCLONE_EACH).Within(CYCLONE_SLACK), $"{what}：第 {i + 1} 件落下");
        AssertBoard(session.State);
        Assert.That(CycloneDepot(), Is.EqualTo(session.State.RewardDepot.Count), $"{what}：临时奖励仓件数");
        AssertButterflyUnfocused(what);
        AssertNothingFloats(what);
        yield return WaitFor(() => !WindSounds().Any(), $"{what}：声音放完", 2);
        AssertNoWindLeft(what);
    }

    /// <summary>
    /// 临时奖励仓从空开始、旋风补的一件放不下，最前面的卡开局就能交、第二张起才是目标：仓入口起播就以空仓的样子出现，
    /// 订单栏按右移后的位置滑，第二张从滑完到播完一直完整露出；播完件数是一。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayKeepsTheFocusedOrderInView()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("cyclone-focus", production => CycloneRules(production, MergeToolSampleData.ButterflyDepotBoard,
                new[] { (30056, new[] { 902 }), (30052, new[] { 304, 504 }), (30055, new[] { 1003, 903 }) }.Select(order => new MergeOrder(order.Item1,
                    order.Item2.Select(piece => new PieceCount(piece, 1)).ToArray(), Array.Empty<RewardEntry>())).ToArray()), (session, _) => Watch(session));
        }

        static IEnumerator Watch(IMergeBoardSession session)
        {
            var board = IntroBoard();
            var view = Find("m_rectOrderScroll").GetComponent<ScrollRect>().viewport.gameObject;
            var target = Find("MergeOrder1");
            Assert.That(session.State.RewardDepot, Is.Empty, "仓从空开始");
            Assert.That(Whole(target), Is.True, "第二张本来就完整露出");
            Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "蝴蝶叠造型机");
            Assert.That(session.State.RewardDepot, Has.Count.EqualTo(1), "有一件入仓");
            Assert.That(target.GetComponent<Canvas>() != null && Find("MergeOrder0").GetComponent<Canvas>() == null, Is.True, "目标从第二张起");
            for (float start = Time.time; !board.Idle;)
            {
                float age = Time.time - start;
                // 订单栏滑动 0.26 秒。
                if (age > 0.5f)
                    Assert.That(Whole(target), Is.True, $"第 {age:0.00} 秒：第二张 {Screen(target)} 完整露出在 {Screen(view)}");
                yield return null;
            }
            Assert.That(CycloneDepot(), Is.EqualTo(1), "件数是一");
            yield return WaitForIdle();
            AssertBoard(session.State);

            bool Whole(GameObject card)
            {
                Rect outer = Screen(view), rect = Screen(card);
                return rect.xMin >= outer.xMin - 1 && rect.xMax <= outer.xMax + 1;
            }

            static Rect Screen(GameObject node) => ScreenRect(node, node.GetComponentInParent<GraphicRaycaster>().eventCamera);
        }
    }

    private enum CycloneMoment
    {
        Sweeping,
        Storing,
        Returning
    }

    /// <summary>
    /// 补三件卷入时切后台、有一件入仓的最后一件飞出后恢复快照、没被扣的正飞回原格时恢复快照：当场解锁、显示结果和仓里件数，
    /// 旋风声一起停，没有残留。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyWindReleasesWhenInterrupted() => Run(CycloneInterruptSteps());

    private static IEnumerator CycloneInterruptSteps()
    {
        yield return LoadLogin();
        foreach (var item in new[] { CycloneMoment.Sweeping, CycloneMoment.Storing, CycloneMoment.Returning })
        {
            var moment = item;
            yield return OnToolSampleBoard("cyclone-stop", moment == CycloneMoment.Storing ? CycloneDepotRules : CycloneThreeRules,
                (session, _) => InterruptCyclone(session, moment));
        }
    }

    private static IEnumerator InterruptCyclone(IMergeBoardSession session, CycloneMoment moment)
    {
        const string spin = "MergeTool_ButterflyWind";
        var board = IntroBoard();
        var (way, interrupt) = Interruptions(session)[moment == CycloneMoment.Sweeping ? 0 : 1];
        string what = $"{moment} {way}";
        UseSampleCyclone(session, moment == CycloneMoment.Storing ? MergeToolSampleData.ButterflyWindDepotEvents : MergeToolSampleData.ButterflyWindThreeEvents);
        yield return WaitFor(() => WindSounds().Contains(spin), $"{what}：旋风声响起", 5);
        if (moment == CycloneMoment.Returning)
        {
            // 卷完后表现层上一件棋子也没有，再出现的就是没被扣的。
            yield return WaitFor(() => !OnToolLayer("m_rectToolPieces").Any(), $"{what}：全部卷入", 3);
            yield return WaitFor(() => OnToolLayer("m_rectToolPieces").Any(), $"{what}：棋子重新出现", 3);
            Assert.That(OnToolLayer("m_rectToolPieces").All(item => (item.At - Vector2.one / 2 - new Vector2(Mathf.Floor(item.At.x), Mathf.Floor(item.At.y))).magnitude > 1e-3f),
                Is.True, $"{what}：正在飞回，还没到格子中央");
        }
        else
        {
            // 旋风声 1.18 秒；入仓的那件在旋风出现后 1.35 秒飞出。
            yield return new WaitForSeconds(moment == CycloneMoment.Sweeping ? 0.4f : 1.5f);
        }
        Assert.That(board.ToolShow.Playing, Is.True, $"{what}：还在播");
        if (moment == CycloneMoment.Sweeping)
            Assert.That(WindSounds(), Has.Some.EqualTo(spin), $"{what}：旋风声还在响");
        interrupt();
        Assert.That(board.Idle, Is.True, $"{what}：当场解锁");
        Assert.That(WindSounds(), Has.None.EqualTo(spin), $"{what}：旋风声停了");
        AssertBoard(session.State);
        Assert.That(CycloneDepot(), Is.EqualTo(session.State.RewardDepot.Count), $"{what}：仓里件数");
        AssertButterflyUnfocused(what);
        AssertNothingFloats(what);
        yield return WaitFor(() => !WindSounds().Any(), $"{what}：短促的声音放完", 2);
        AssertNoWindLeft(what);
    }

    // 用掉道具，走正式的整段表现，并核对事件。
    private static void UseSampleCyclone(IMergeBoardSession session, MergeEvent[] expected)
    {
        var board = IntroBoard();
        MergeEvent[] events = null;
        board.StageSource = commit =>
        {
            events = commit.Events;
            return null;
        };
        Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "蝴蝶叠造型机");
        Assert.That(events, Is.EqualTo(expected), "事件与策划版相同");
    }

    private static MergeRules CycloneOneRules(MergeRules production) => CycloneRules(production, MergeToolSampleData.ButterflyBoard, 30053, 30056, 30057);

    private static MergeRules CycloneThreeRules(MergeRules production) =>
        CycloneRules(production, MergeToolSampleData.ButterflyBoard, 30052, 30053, 30054, 30055, 30056);

    private static MergeRules CycloneDepotRules(MergeRules production) => CycloneRules(production, MergeToolSampleData.ButterflyDepotBoard, 30051, 30052, 30054, 30055);

    private static MergeRules CycloneRules(MergeRules production, int[] pieces, params int[] orders)
    {
        // 交掉前面的订单后补进来的两张：第一张开局就能交，第二张补不起，都不影响补哪几件。
        var later = new[] { (30056, 902), (30057, 308) }
            .Select(order => new MergeOrder(order.Item1, new[] { new PieceCount(order.Item2, 1) }, Array.Empty<RewardEntry>()));
        return CycloneRules(production, pieces, MergeToolSampleData.ButterflyOrders.Concat(later).Where(order => orders.Contains(order.Id)).ToArray());
    }

    private static MergeRules CycloneRules(MergeRules production, int[] pieces, MergeOrder[] orders)
    {
        var tables = ControlledTables(production, "butterfly-wind");
        ArrangeCells(production, tables, index =>
        {
            int piece = index switch
            {
                MergeToolSampleData.Source => MergeToolSampleData.Dryer,
                MergeToolSampleData.Target => MergeToolSampleData.Butterfly,
                _ => pieces[index]
            };
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        ArrangeSampleDay(tables, orders);
        return MergeRules.FromTables(tables);
    }

    // 表现层的一层上正画着的棋子和位置（格）。
    private static IEnumerable<(string Icon, Vector2 At)> OnToolLayer(string layer) =>
        Find(IntroBoard().ToolShow.gameObject, layer).GetComponentsInChildren<Image>()
            .Select(image => (image.sprite.name, Vector2.Scale(image.rectTransform.anchoredPosition, new Vector2(1, -1)) / MergeToolWindPlan.CELL));

    private static Vector2 OnToolStage(Vector3 world) =>
        Vector2.Scale(Find("m_rectToolStage").transform.InverseTransformPoint(world), new Vector2(1, -1)) / MergeToolWindPlan.CELL;

    private static int CellAt(Vector2 at) => Mathf.FloorToInt(at.y) * MergeToolSampleData.Columns + Mathf.FloorToInt(at.x);

    // 入口只是提前出现、还没有棋子时，件数是收起的。
    private static int CycloneDepot()
    {
        var count = Exists("MergeRewardDepot") ? Find(Find("MergeRewardDepot"), "m_textDepotCount") : null;
        return count != null && count.activeInHierarchy ? int.Parse(count.GetComponent<Text>().text) : 0;
    }
}
