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
/// 合成链详情页（#213，来源 UI_ItemDetail）：只看窗口、信息栏入口、布局、跳转与提示表现。
/// 链、数量、订单三态、来源与返回栈的计算由 GameClientTests 的 DetailCases 覆盖；这里用正式表验来源链与说明列。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_DETAIL_LEVEL = 51000100;

    /// <summary>受控棋盘上放好的格子：普通产品 504（4 级冰淇淋）、发射器 404 与 405、资源 13（2 级钻石）、两颗 901（1 级海鲜）、遮罩格。</summary>
    private sealed class DetailCells
    {
        public int Product, Emitter, Source, Resource, Seafood, Seafood2, Masked;
    }

    /// <summary>
    /// 来源 dump-detail-01（4 级冰淇淋）、03（9 级链 + 一行产物）、04（2 级钻石）里的屏幕矩形（左下原点），按本工程节点名列出。
    /// 01 的来源页显示了“在商城中查看”，受控棋盘第 1 天货架未解锁、不显示它，底部区与底板按来源算法上移按钮占位（170 × 1220/1080 像素）后再比。
    /// </summary>
    private static readonly float s_goShopFootprint = 170f * 1220f / 1080f;

    private static (string Node, Rect Source)[] HeaderRects() => new[]
    {
        ("m_btnCloseDetail", Rect.MinMaxRect(1017, 2079, 1084, 2147)),
        ("m_textDetailName", Rect.MinMaxRect(158, 2000, 1062, 2226)),
        ("m_imgDetailIcon", Rect.MinMaxRect(470, 1709, 759, 1999)),
        ("m_textDetailLevel", Rect.MinMaxRect(154, 1537, 1058, 1763)),
    };

    private static Rect Up(Rect rect, float dy) => Rect.MinMaxRect(rect.xMin, rect.yMin + dy, rect.xMax, rect.yMax + dy);

    /// <summary>链卡下标 → 来源屏幕矩形（每行 4 个，列 x 169/406/643/881，行距 200）。</summary>
    private static Rect CardRect(int index)
    {
        float[] left = { 169, 406, 643, 881 };
        float top = 1492 - index / 4 * 199.7f;
        return Rect.MinMaxRect(left[index % 4], top - 169, left[index % 4] + 169, top);
    }

    /// <summary>在正式规则上摆出 <see cref="DetailCells"/> 的受控棋盘，打开棋盘页后执行 <paramref name="steps"/>，最后关棋盘页并清理。</summary>
    private static IEnumerator OnDetailBoard(Func<IMergeBoardSession, DetailCells, IEnumerator> steps)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var initial = production.InitialBoard;
            // 正式开局只有 3 个普通格：再借几个普通遮罩格揭开，看得见的格子全部清空后只摆这几颗，数量角标与提示只看它们。
            var free = Enumerable.Range(0, initial.Count)
                .Where(index => initial[index].State is CellState.Empty or CellState.Normal)
                .Concat(Enumerable.Range(0, initial.Count).Where(index => initial[index].State == CellState.NormalMask))
                .Take(6).ToArray();
            var cells = new DetailCells
            {
                Product = free[0], Emitter = free[1], Source = free[2], Resource = free[3], Seafood = free[4], Seafood2 = free[5],
                Masked = Enumerable.Range(0, initial.Count).First(index => !free.Contains(index) &&
                    initial[index].State is CellState.NormalMask or CellState.DayMask && initial[index].PieceId != 0)
            };
            // 正式棋子与 #209 来源基准截图同一批（4 级冰淇淋、食品摊、冰淇淋车等，见 docs/design/系统/棋盘与生产/基准/详情页-取图说明.md 第 2 节），
            // 布局矩形按第 4 节对照；依据 spec #208「详情页窗口：按来源 UI_ItemDetail 还原」与 #213 验收。
            var pieces = new Dictionary<int, int>
            {
                [cells.Product] = 504, [cells.Emitter] = 404, [cells.Source] = 405, [cells.Resource] = 13,
                [cells.Seafood] = 901, [cells.Seafood2] = 901
            };
            var tables = ControlledTables(production, "detail-test");
            tables.InitialCells = initial.Select((cell, index) => pieces.TryGetValue(index, out int piece)
                ? new MergeInitialCell(cell.Id, cell.X, cell.Y, piece, CellState.Normal, 0, cell.Rewards)
                : free.Contains(index) ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
                : cell).ToArray();
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session, cells);
            if (Exists("m_btnCloseBoard"))
                yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergePieceDetailUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    private static bool DetailShown() => Exists(nameof(MergePieceDetailUI)) && Exists("m_textDetailName");

    private static bool DetailAnimating() => Exists("m_goDetailPage") && Find("m_goDetailPage").GetComponent<Animation>().isPlaying;

    /// <summary>选中格子后点信息栏的详情按钮，等开窗动画播完。</summary>
    private static IEnumerator OpenDetailFromInfoBar(int cell)
    {
        yield return Tap(cell);
        yield return WaitFor(() => Exists("m_btnPieceDetail"), "选中后信息栏显示详情按钮");
        yield return Click(Find("m_btnPieceDetail"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "打开详情页、开窗动画播完");
    }

    /// <summary>点详情页的关闭按钮一次。</summary>
    private static IEnumerator CloseDetailOnce() => Click(Find("m_btnCloseDetail"));

    private static IEnumerator WaitDetailClosed(string expected) =>
        WaitFor(() => !Exists(nameof(MergePieceDetailUI)), expected, 3);

    /// <summary>当前显示的链卡（或产物卡）根节点，按网格顺序。</summary>
    private static GameObject[] DetailCards(string grid) =>
        Find(grid).GetComponentsInChildren<UIBindComponent>().Select(bind => bind.gameObject).ToArray();

    private static string PieceName(int piece) => G.R(TbMergePieceConfig.DataMap[piece].NameTextId);

    /// <summary>选中普通产品后详情按钮可见，点击打开该棋子的详情页；选中遮罩格时按钮不显示。</summary>
    [UnityTest]
    public IEnumerator DetailOpensFromTheInfoBar() => Run(OnDetailBoard(DetailOpensFromTheInfoBarSteps));

    private static IEnumerator DetailOpensFromTheInfoBarSteps(IMergeBoardSession session, DetailCells cells)
    {
        Assert.That(Exists("m_btnPieceDetail"), Is.False, "没有选中时不显示详情按钮");
        yield return OpenDetailFromInfoBar(cells.Product);
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(504)), "打开的是选中棋子的详情");
        yield return CaptureSettled("detail-open-product");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭按钮关回棋盘");

        yield return Tap(cells.Masked);
        yield return null;
        Assert.That(Exists("m_btnPieceDetail"), Is.False, "选中遮罩格时不显示详情按钮");
    }

    /// <summary>
    /// 普通产品、发射器、资源棋子三种：开窗动画播完后关键节点的屏幕矩形换算到来源屏幕尺寸，各边与来源 dump 相差不超过
    /// <see cref="SOURCE_LAYOUT_TOLERANCE"/> 像素；显隐照来源（满级标、产物块、底部区的来源与说明）。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailMatchesTheSourceLayout() => Run(OnDetailBoard(DetailMatchesTheSourceLayoutSteps));

    private static IEnumerator DetailMatchesTheSourceLayoutSteps(IMergeBoardSession session, DetailCells cells)
    {
        // 普通产品：链 14 格，当前是第 4 格（选中框、数量角标 1）；底部区“生产自”冰淇淋车。
        yield return OpenDetailFromInfoBar(cells.Product);
        AssertDetailLayout("product", 504, products: false, source: true, HeaderRects().Concat(new[]
        {
            ("m_rectDetailMid", Rect.MinMaxRect(107, 640, 1107, 1521)),
            ("m_imgDetailPanel", Up(Rect.MinMaxRect(59, 67, 1161, 2214), s_goShopFootprint).WithYMax(2214)),
            ("bg", Up(Rect.MinMaxRect(99, 107, 1115, 448), s_goShopFootprint)),
            ("m_imgDetailFrom", Up(Rect.MinMaxRect(340, 342, 873, 441), s_goShopFootprint)),
            ("m_btnDetailSource", Up(Rect.MinMaxRect(505, 127, 708, 330), s_goShopFootprint)),
            ("m_textDetailExplanation", Up(Rect.MinMaxRect(134, 150, 1079, 327), s_goShopFootprint)),
        }).ToArray(), 3, Rect.MinMaxRect(849, 1425, 930, 1522));
        Assert.That(Find("m_btnDetailSource").GetComponent<Image>().sprite.name,
            Is.EqualTo(TbMergePieceConfig.DataMap[604].Icon), "来源发射器是最低可产出级的 4 级冰淇淋车（同来源截图）");
        yield return CaptureSettled("detail-layout-product");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");

        // 发射器：链 9 格，一行产物（2 种），没有底部区。
        yield return OpenDetailFromInfoBar(cells.Emitter);
        AssertDetailLayout("emitter", 404, products: true, source: false, HeaderRects().Concat(new[]
        {
            ("m_rectDetailMid", Rect.MinMaxRect(107, 388, 1107, 1521)),
            ("m_imgDetailPanel", Rect.MinMaxRect(59, 348, 1161, 2214)),
            ("ProductsTitle", Rect.MinMaxRect(234, 789, 1025, 1015)),
        }).ToArray(), -1, default);
        var products = DetailCards("m_gridDetailProducts");
        Assert.That(products.Length, Is.EqualTo(2), "404 的掉落袋有两种棋子");
        AssertRects("emitter", Find(nameof(MergePieceDetailUI)), new[]
        {
            (products[0], Rect.MinMaxRect(406, 641, 576, 811)), (products[1], Rect.MinMaxRect(643, 641, 813, 811))
        });
        yield return CaptureSettled("detail-layout-emitter");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");

        // 资源棋子：链 5 格，当前第 2 格；底部区只有说明。
        yield return OpenDetailFromInfoBar(cells.Resource);
        AssertDetailLayout("resource", 13, products: false, source: false, HeaderRects().Concat(new[]
        {
            ("m_rectDetailMid", Rect.MinMaxRect(107, 1039, 1107, 1521)),
            ("m_imgDetailPanel", Rect.MinMaxRect(59, 658, 1161, 2214)),
            ("bg", Rect.MinMaxRect(99, 698, 1115, 1039)),
            ("m_textDetailExplanation", Rect.MinMaxRect(134, 741, 1079, 918)),
        }).ToArray(), 1, Rect.MinMaxRect(375, 1425, 456, 1522));
        Assert.That(Shown("m_textDetailExplanation"), Is.EqualTo(G.R(TbMergePieceConfig.DataMap[13].DetailTextId)),
            "资源棋子底部区显示详情说明");
        yield return CaptureSettled("detail-layout-resource");

        // 链顶：满级标。
        yield return Click(Find(DetailCards("m_gridDetailChain").Last(), "m_btnDetailCard"));
        yield return null;
        Assert.That(Exists("m_imgDetailMax"), Is.True, "链顶显示满级标");
        yield return CaptureSettled("detail-layout-resource-top");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");
    }

    private static void AssertDetailLayout(string state, int piece, bool products, bool source,
        (string Node, Rect Source)[] rects, int countCard, Rect countRect)
    {
        var page = Find(nameof(MergePieceDetailUI));
        var rules = TbMergePieceConfig.DataMap[piece];
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), $"{state}：名称");
        Assert.That(Shown("m_textDetailLevel"), Is.EqualTo(G.R(TEXT_DETAIL_LEVEL, rules.Level)), $"{state}：等级 n");
        Assert.That(Exists("m_imgDetailMax"), Is.EqualTo(rules.MergeResultId == 0), $"{state}：满级标");
        Assert.That(Exists("m_rectDetailProducts"), Is.EqualTo(products), $"{state}：产物块");
        Assert.That(Exists("m_btnDetailSource") && Exists("m_imgDetailFrom"), Is.EqualTo(source), $"{state}：生产自");
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, $"{state}：货架未解锁，不显示“在商城中查看”");
        var chain = DetailCards("m_gridDetailChain");
        Assert.That(chain.Length, Is.EqualTo(TbMergePieceConfig.DataList.Count(row => row.ChainId == rules.ChainId)),
            $"{state}：链上全部等级");
        Assert.That(chain.Select(card => Find(card, "m_imgDetailCardSelected").activeSelf).ToArray(),
            Is.EqualTo(chain.Select((_, i) => i == rules.Level - 1).ToArray()), $"{state}：只有当前棋子有选中框");
        Assert.That(chain.Select(card => Find(card, "m_imgDetailCardArrow").activeSelf).ToArray(),
            Is.EqualTo(chain.Select((_, i) => i < chain.Length - 1).ToArray()), $"{state}：除链顶外都有箭头");
        Assert.That(chain.All(card => !Find(card, "m_btnDetailCardBuy").activeSelf), Is.True, $"{state}：货架未解锁，没有购买按钮");

        var items = rects.Select(item => (Find(page, item.Node), item.Source)).ToList();
        items.AddRange(chain.Select((card, i) => (card, CardRect(i))));
        if (countCard >= 0)
            items.Add((Find(chain[countCard], "m_btnDetailCardCount"), countRect));
        AssertRects(state, page, items.ToArray());
    }

    private static void AssertRects(string state, GameObject page, (GameObject Node, Rect Source)[] items)
    {
        var camera = page.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var offsets = items.Select(item =>
        {
            Assert.That(item.Node.activeInHierarchy, Is.True, $"{state}：{item.Node.name} 显示");
            var shown = SourceScreenRect(item.Node, camera);
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(Mathf.Abs);
            return (Text: $"{item.Node.name} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"{state}：与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");
    }

    /// <summary>
    /// 点链卡切换当前棋子、不加返回层（关一次就回棋盘）；点来源发射器压一层（要关两次）。正式表里链 13 的来源显示 405。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailNavigatesChainAndSources() => Run(OnDetailBoard(DetailNavigatesChainAndSourcesSteps));

    private static IEnumerator DetailNavigatesChainAndSourcesSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Seafood);
        Assert.That(Find("m_btnDetailSource").GetComponent<Image>().sprite.name,
            Is.EqualTo(TbMergePieceConfig.DataMap[405].Icon), "链 13 的来源发射器是 405");

        yield return Click(Find(DetailCards("m_gridDetailChain")[1], "m_btnDetailCard"));
        yield return null;
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(902)), "点链卡切到那颗棋子");
        Assert.That(Find(DetailCards("m_gridDetailChain")[1], "m_imgDetailCardSelected").activeSelf, Is.True, "选中框跟到新棋子");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("点链卡不加层：关一次就回棋盘");

        yield return OpenDetailFromInfoBar(cells.Seafood);
        yield return Click(Find("m_btnDetailSource"));
        yield return null;
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(405)), "点来源发射器进入它的详情");
        Assert.That(Exists("m_rectDetailProducts"), Is.True, "发射器显示产物块");
        yield return CaptureSettled("detail-source-emitter");
        yield return CloseDetailOnce();
        yield return null;
        Assert.That(DetailShown() && Shown("m_textDetailName") == PieceName(901), Is.True, "关一次回到上一颗棋子");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("再关才回棋盘");
    }

    /// <summary>
    /// 点数量角标：详情关闭，棋盘上同种可用棋子抖动并播提示粒子；从信息栏打开后关回棋盘：来源链的发射器同样被提示。
    /// </summary>
    [UnityTest]
    public IEnumerator DetailHintsPiecesAndSourceEmitters() => Run(OnDetailBoard(DetailHintsPiecesAndSourceEmittersSteps));

    private static IEnumerator DetailHintsPiecesAndSourceEmittersSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Seafood);
        var badge = Find(DetailCards("m_gridDetailChain")[0], "m_btnDetailCardCount");
        Assert.That(Find(badge, "m_textDetailCardCount").GetComponent<Text>().text, Is.EqualTo("2"), "两颗 901");
        yield return Click(badge);
        yield return AssertHinted(new[] { cells.Seafood, cells.Seafood2 }, new[] { cells.Emitter, cells.Source }, "detail-hint-badge");
        yield return WaitDetailClosed("点数量角标关回棋盘");

        yield return WaitFor(() => !CellNode(cells.Seafood, "m_goOriginHint").activeSelf, "上一轮提示播完");
        yield return OpenDetailFromInfoBar(cells.Seafood);
        yield return CloseDetailOnce();
        yield return AssertHinted(new[] { cells.Emitter, cells.Source }, new[] { cells.Seafood, cells.Seafood2 }, "detail-hint-source");
    }

    /// <summary><paramref name="hinted"/> 的棋子在抖动、提示粒子在播，<paramref name="quiet"/> 没有；连拍留证。</summary>
    private static IEnumerator AssertHinted(int[] hinted, int[] quiet, string capture)
    {
        yield return null;
        yield return null;
        foreach (int cell in hinted)
        {
            Assert.That(CellNode(cell, "m_goOriginHint").activeInHierarchy, Is.True, $"格 {cell} 播提示粒子");
            Assert.That(Particles(CellNode(cell, "m_goOriginHint")), Is.GreaterThan(0), $"格 {cell} 的提示粒子有粒子");
        }
        foreach (int cell in quiet)
            Assert.That(CellNode(cell, "m_goOriginHint").activeInHierarchy, Is.False, $"格 {cell} 不提示");
        // 先连拍（提示刚开始，粒子最亮），再看抖动。
        yield return CaptureSequence(capture, 3, 0.1f);
        var scales = new Dictionary<int, float>();
        var deadline = Time.realtimeSinceStartup + 0.5f;
        while (Time.realtimeSinceStartup < deadline)
        {
            foreach (int cell in hinted)
                scales[cell] = Mathf.Max(scales.GetValueOrDefault(cell),
                    Mathf.Abs(CellNode(cell, "m_imgPiece").transform.localScale.x - 1f));
            yield return null;
        }
        foreach (int cell in hinted)
            Assert.That(scales[cell], Is.GreaterThan(0.05f), $"格 {cell} 的棋子在抖动");
        yield return WaitFor(() => hinted.All(cell => CellNode(cell, "m_imgPiece").transform.localScale == Vector3.one),
            "抖动结束复原");
    }

    /// <summary>切后台再回来详情页仍在；快照恢复后详情页关闭且不发提示。</summary>
    [UnityTest]
    public IEnumerator DetailSurvivesPauseAndClosesOnRestore() => Run(OnDetailBoard(DetailSurvivesPauseAndClosesOnRestoreSteps));

    private static IEnumerator DetailSurvivesPauseAndClosesOnRestoreSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Seafood);
        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(DetailShown() && Shown("m_textDetailName") == PieceName(901), Is.True, "切后台再回来详情页仍在");

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)), "快照恢复后详情页关闭", 2);
        yield return null;
        Assert.That(new[] { cells.Emitter, cells.Source }.Any(cell => CellNode(cell, "m_goOriginHint").activeInHierarchy),
            Is.False, "恢复关闭不发来源提示");
    }

    /// <summary>详情页开着时关棋盘页：详情页与棋盘页都不留下。</summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardWithTheDetailOpenLeavesNothing() =>
        Run(OnDetailBoard(ClosingTheBoardWithTheDetailOpenLeavesNothingSteps));

    private static IEnumerator ClosingTheBoardWithTheDetailOpenLeavesNothingSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Product);
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)) && !Exists("MergeCell0"), "关棋盘页后详情页不留下", 2);
    }
}

internal static class DetailRectExtensions
{
    public static Rect WithYMax(this Rect rect, float yMax) => Rect.MinMaxRect(rect.xMin, rect.yMin, rect.xMax, yMax);
}
