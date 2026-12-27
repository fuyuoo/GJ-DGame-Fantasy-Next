using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 合成链详情页（#234，音乐主题）：只看窗口、信息栏入口、布局、跳转与提示表现。
/// 链、数量、订单三态、来源与返回栈的计算由 GameClientTests 的 DetailCases 覆盖；这里用正式表验来源链与说明列。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_DETAIL_LEVEL = 51000100;

    /// <summary>受控棋盘上放好的格子：普通产品 504（4 级冰淇淋）、发射器 404 与 405、资源 13（2 级钻石）、两颗 901（1 级海鲜）、长链 301 和 609、遮罩格。</summary>
    private sealed class DetailCells
    {
        public int Product, Emitter, Source, Resource, Seafood, Seafood2, Juice, Truck, Masked;
    }

    /// <summary>在正式规则上摆出 <see cref="DetailCells"/> 的受控棋盘，打开棋盘页后执行 <paramref name="steps"/>，最后关棋盘页并清理。</summary>
    private static IEnumerator OnDetailBoard(Func<IMergeBoardSession, DetailCells, IEnumerator> steps, bool juiceOrder = false,
        int? juicePrice = null, bool scrollableBag = false)
    {
        yield return LoadLogin();
        using var scope = new SessionScope();
        try
        {
            var production = SessionScope.ProductionRules;
            var initial = production.InitialBoard;
            juiceOrder |= juicePrice.HasValue;
            // 正式开局只有 3 个普通格：再借几个普通遮罩格揭开，看得见的格子全部清空后只摆这几颗，数量角标与提示只看它们。
            var free = Enumerable.Range(0, initial.Count)
                .Where(index => initial[index].State is CellState.Empty or CellState.Normal)
                .Concat(Enumerable.Range(0, initial.Count).Where(index => initial[index].State == CellState.NormalMask))
                .Take(juiceOrder ? 9 : 8).ToArray();
            var cells = new DetailCells
            {
                Product = free[0], Emitter = free[1], Source = free[2], Resource = free[3], Seafood = free[4], Seafood2 = free[5],
                Juice = free[6], Truck = free[7],
                Masked = Enumerable.Range(0, initial.Count).First(index => !free.Contains(index) &&
                    initial[index].State is CellState.NormalMask or CellState.DayMask && initial[index].PieceId != 0)
            };
            var pieces = new Dictionary<int, int>
            {
                [cells.Product] = 504, [cells.Emitter] = 404, [cells.Source] = 405, [cells.Resource] = 13,
                [cells.Seafood] = 901, [cells.Seafood2] = 901, [cells.Juice] = 301, [cells.Truck] = 609
            };
            var tables = ControlledTables(production, "detail-test");
            if (scrollableBag)
                ArrangeScrollableBag(production, tables);
            if (juiceOrder)
            {
                var order = new MergeOrder(1, new[] { new PieceCount(301, 1), new PieceCount(302, 1) },
                    Array.Empty<RewardEntry>());
                tables.Orders = new[] { order };
                tables.Days = new[] { new MergeDay(1, Array.Empty<RewardEntry>(), new[] { order.Id }) };
            }
            if (juicePrice.HasValue)
            {
                // 唯一缺口 302 必定上架，关闭首购折扣。下一行同列的 306 有可点的数量角标。
                tables.Shop = ShelfShop(production.Shop, 1, discountSlotWeights: new[] { 1, 0, 0 });
                tables.Pieces = tables.Pieces.Select(piece => piece.Id == 302
                    ? WithRules(piece, piece.AfterMergeDrops, piece.Emitter, juicePrice) : piece).ToArray();
                pieces[free[8]] = 306;
            }
            tables.InitialCells = initial.Select((cell, index) => pieces.TryGetValue(index, out int piece)
                ? new MergeInitialCell(cell.Id, cell.X, cell.Y, piece, CellState.Normal, 0, cell.Rewards)
                : free.Contains(index) ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
                : cell).ToArray();
            var session = scope.Open(MergeRules.FromTables(tables));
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
        }
    }

    private static bool DetailShown() => Exists(nameof(MergePieceDetailUI)) && Exists("m_textDetailName");

    private static bool DetailAnimating() => Exists("m_goDetailPage") && Find("m_goDetailPage").GetComponent<Animation>().isPlaying;

    /// <summary>选中格子后点信息栏的详情按钮，等开窗动画播完。</summary>
    internal static IEnumerator OpenDetailFromInfoBar(int cell)
    {
        yield return Tap(cell);
        yield return WaitFor(() => Exists("m_btnPieceDetail"), "选中后信息栏显示详情按钮");
        yield return ClickDetailButton(Find("m_btnPieceDetail"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "打开详情页、开窗动画播完");
    }

    /// <summary>点击与拖放射线使用当前屏幕像素坐标。</summary>
    internal static Vector2 ScreenCenter(GameObject target)
    {
        var rect = (RectTransform)target.transform;
        var camera = target.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var center = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
        Assert.That(Screen.safeArea.Contains(center), Is.True, $"{target.name} 中心 {center} 位于安全区 {Screen.safeArea}");
        return center;
    }

    /// <summary>从屏幕命中对象派发点击，避免直接调用按钮绕过遮挡、滚动裁切或安全区。</summary>
    internal static IEnumerator ClickDetailButton(GameObject target)
    {
        // 第一次显示的那一帧画布还没重建，图形深度都是 -1，射线点不到；只为这一种情况等，最多 3 帧。点空或命中别的界面照旧当帧失败。
        var graphics = target.GetComponentsInChildren<Graphic>();
        for (int i = 0; i < 3 && graphics.Length > 0 && graphics.All(graphic => graphic.depth == -1); i++)
            yield return null;
        var center = ScreenCenter(target);
        var hit = RaycastTop(center);
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit), Is.EqualTo(target),
            $"点 {target.name} 中心 {center} 命中 {hit.name}");
        var pointer = new PointerEventData(EventSystem.current) { position = center, button = PointerEventData.InputButton.Left };
        ExecuteEvents.ExecuteHierarchy(hit, pointer, ExecuteEvents.pointerClickHandler);
        yield return null;
    }

    /// <summary>共用点击：按钮第一次显示的当帧就点也能点中。</summary>
    [UnityTest]
    public IEnumerator ClickingWaitsForTheFirstCanvasBuild() => Run(OnDetailBoard(ClickingWaitsForTheFirstCanvasBuildSteps));

    private static IEnumerator ClickingWaitsForTheFirstCanvasBuildSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return Tap(cells.Product);
        yield return WaitFor(() => Exists("m_btnPieceDetail"), "选中后信息栏显示详情按钮");
        var original = Find("m_btnPieceDetail");
        // 隐藏后再显示会沿用上次的深度，只有从没画过的按钮才是 -1，所以现建一个。
        var fresh = UnityEngine.Object.Instantiate(original, original.transform.parent);
        try
        {
            int clicks = 0;
            fresh.GetComponent<Button>().onClick.AddListener(() => clicks++);
            Assert.That(fresh.GetComponent<Button>().targetGraphic.depth, Is.EqualTo(-1), "刚显示，画布还没重建");
            yield return ClickDetailButton(fresh);
            Assert.That(clicks, Is.EqualTo(1));
        }
        finally
        {
            UnityEngine.Object.Destroy(fresh);
        }
    }

    /// <summary>共用点击：已经画过的按钮被别的界面盖住时当帧就失败，不等。</summary>
    [UnityTest]
    public IEnumerator ClickingACoveredButtonFailsAtOnce() => Run(OnDetailBoard(ClickingACoveredButtonFailsAtOnceSteps));

    private static IEnumerator ClickingACoveredButtonFailsAtOnceSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Product);
        var covered = ClickDetailButton(Find("m_btnPieceDetail"));
        Assert.Throws<AssertionException>(() => covered.MoveNext(), "被详情页盖住");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭按钮关回棋盘");
    }

    internal static IEnumerator CloseDetailOnce() => ClickDetailButton(Find("m_btnCloseDetail"));

    private static void AssertDetailSafeArea()
    {
        var detail = Find(nameof(MergePieceDetailUI));
        var camera = detail.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var corners = new Vector3[4];
        foreach (string name in new[] { "Title_Group", "m_imgDetailPanel", "m_btnCloseDetail" })
        {
            var node = Find(detail, name);
            Assert.That(node.activeInHierarchy, Is.True, name);
            ((RectTransform)node.transform).GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
                Assert.That(Screen.safeArea.Contains(point), Is.True, $"{name} 角点 {point} 位于安全区 {Screen.safeArea}");
            }
        }
    }

    internal static IEnumerator WaitDetailClosed(string expected) =>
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
        Assert.That(Shown("DetailTitle"), Is.EqualTo(G.R(51000200)), "固定标题读取二合界面文本");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(504)), "打开的是选中棋子的详情");
        yield return CaptureSettled("detail-open-product");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭按钮关回棋盘");

        yield return Tap(cells.Masked);
        yield return null;
        Assert.That(Exists("m_btnPieceDetail"), Is.False, "选中遮罩格时不显示详情按钮");
    }

    /// <summary>#234 A3：对照音乐主题详情，检查真实可见内容及滚动范围，不依赖旧窗口的固定屏幕矩形。</summary>
    [UnityTest]
    public IEnumerator DetailMatchesTheSourceLayout() => Run(OnDetailBoard(DetailMatchesTheSourceLayoutSteps));

    private static IEnumerator DetailMatchesTheSourceLayoutSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Product);
        AssertDetailLayout(504, products: false, source: true);
        Assert.That(Find("m_btnDetailSource").GetComponent<Image>().sprite.name,
            Is.EqualTo(TbMergePieceConfig.DataMap[604].Icon), "来源是最低可产出级的冰淇淋车");
        yield return CaptureSettled("detail-layout-product");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");

        yield return OpenDetailFromInfoBar(cells.Emitter);
        AssertDetailLayout(404, products: true, source: false);
        Assert.That(DetailCards("m_gridDetailProducts").Length, Is.EqualTo(2), "404 的掉落袋有两种棋子");
        Assert.That(Exists("m_rectDetailBottom"), Is.False, "没有来源或说明时底部收起");
        yield return CaptureSettled("detail-layout-emitter");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");

        yield return OpenDetailFromInfoBar(cells.Resource);
        AssertDetailLayout(13, products: false, source: false);
        Assert.That(Shown("m_textDetailExplanation"), Is.EqualTo(G.R(TbMergePieceConfig.DataMap[13].DetailTextId)),
            "资源棋子底部区显示详情说明");
        yield return CaptureSettled("detail-layout-resource");
        yield return Click(Find(DetailCards("m_gridDetailChain").Last(), "m_btnDetailCard"));
        yield return null;
        Assert.That(Exists("m_imgDetailMax"), Is.True, "链顶显示满级标");
        yield return CaptureSettled("detail-layout-resource-top");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关回棋盘");
    }

    private static void AssertDetailLayout(int piece, bool products, bool source)
    {
        var rules = TbMergePieceConfig.DataMap[piece];
        var camera = Find(nameof(MergePieceDetailUI)).GetComponentInParent<GraphicRaycaster>().eventCamera;
        Rect Bounds(string name) => SourceScreenRect(Find(name), camera);
        Assert.That(Shown("DetailTitle"), Is.EqualTo(G.R(51000200)), "固定标题");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(piece)), "名称");
        Assert.That(Shown("m_textDetailLevel"), Is.EqualTo(G.R(TEXT_DETAIL_LEVEL, rules.Level)), "等级 n");
        Assert.That(Find("m_imgDetailIcon").GetComponent<Image>().sprite.name, Is.EqualTo(rules.Icon), "当前棋子主图");
        Assert.That(Find("m_imgDetailPanel").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyPopupPanel"));
        AssertDetailSafeArea();
        var stack = new[] { "DetailTitle", "m_imgDetailIcon", "m_textDetailName", "m_textDetailLevel", "m_rectDetailMid" };
        for (int i = 1; i < stack.Length; i++)
            Assert.That(Bounds(stack[i]).yMax, Is.LessThanOrEqualTo(Bounds(stack[i - 1]).yMin + 0.5f), stack[i] + " 不盖住上一项");
        Assert.That(Exists("m_imgDetailMax"), Is.EqualTo(rules.MergeResultId == 0), "满级标");
        Assert.That(Exists("m_rectDetailProducts"), Is.EqualTo(products), "产物块");
        Assert.That(Exists("m_btnDetailSource"), Is.EqualTo(source), "来源按钮");
        Assert.That(Exists("m_imgDetailFrom"), Is.EqualTo(source), "生产自");
        Assert.That(Exists("m_btnDetailGoShop"), Is.False, "货架未解锁，没有商城入口");
        var chain = DetailCards("m_gridDetailChain");
        var pieces = TbMergePieceConfig.DataList.Where(row => row.ChainId == rules.ChainId).OrderBy(row => row.Level).ToArray();
        Assert.That(chain.Select(card => Find(card, "m_btnDetailCard").GetComponent<Image>().sprite.name),
            Is.EqualTo(pieces.Select(row => row.Icon)), "全链实图按等级排列");
        Assert.That(chain.Select(card => Find(card, "m_imgDetailCardSelected").activeSelf),
            Is.EqualTo(pieces.Select(row => row.Id == piece)), "只有当前棋子有选中框");
        Assert.That(chain.Select(card => Find(card, "m_imgDetailCardArrow").activeSelf),
            Is.EqualTo(chain.Select((_, i) => i < chain.Length - 1 && i % 4 != 3)), "同行相邻等级之间显示箭头");
        Assert.That(chain.All(card => !Find(card, "m_btnDetailCardBuy").activeSelf), Is.True, "货架未解锁，没有购买按钮");
    }

    /// <summary>#234 A3 指定的 15 级果汁链与 9 种产物的冰淇淋车。切成英文后再打开，覆盖本地化组件首次启用。</summary>
    [UnityTest]
    public IEnumerator DetailReachesTheLastLevelAndProduct() => Run(OnDetailBoard(DetailReachesTheLastLevelAndProductSteps));

    private static IEnumerator DetailReachesTheLastLevelAndProductSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Juice);
        AssertDetailLayout(301, products: false, source: true);
        var chain = DetailCards("m_gridDetailChain");
        Assert.That(chain.Length, Is.EqualTo(15));
        Assert.That(chain.GroupBy(card => card.transform.position.y).Select(row => row.Count()),
            Is.EqualTo(new[] { 4, 4, 4, 3 }), "每行四项，末行三项");
        Assert.That(Find(chain.Last(), "m_btnDetailCardCount").activeSelf, Is.False, "零库存没有角标");
        yield return CaptureSettled("detail-301");
        var scroll = Find("m_scrollDetail").GetComponent<ScrollRect>();
        if (scroll.content.rect.height > scroll.viewport.rect.height)
            yield return DragDetailToBottom(scroll);
        var last = Find(chain.Last(), "m_btnDetailCard");
        AssertDetailCardVisible(scroll, last, 315);
        yield return ClickDetailButton(last);
        AssertDetailLayout(315, products: false, source: true);
        yield return CaptureSettled("detail-315");
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("点链顶没有加层");

        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
            yield return OpenDetailFromInfoBar(cells.Truck);
            AssertDetailLayout(609, products: true, source: false);
            Assert.That(Shown("ProductsTitle"), Is.EqualTo(G.R(51000102)), "产物标题");
            Assert.That(DetailCards("m_gridDetailChain").Length, Is.EqualTo(9));
            var products = DetailCards("m_gridDetailProducts");
            Assert.That(products.Length, Is.EqualTo(9));
            scroll = Find("m_scrollDetail").GetComponent<ScrollRect>();
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height), "长内容开启滚动");
            AssertDetailCardVisible(scroll, Find(DetailCards("m_gridDetailChain").First(), "m_btnDetailCard"), 601);
            yield return CaptureSettled("detail-609-top-en");
            yield return DragDetailToBottom(scroll);
            AssertDetailCardVisible(scroll, Find(products.Last(), "m_btnDetailCard"), 1003);
            yield return CaptureSettled("detail-609-bottom-en");
            yield return CloseDetailOnce();
            yield return WaitDetailClosed("关闭英文详情");
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    private static IEnumerator DragDetailToBottom(ScrollRect scroll)
    {
        Assert.That(scroll.isActiveAndEnabled && scroll.vertical, Is.True, "开场结束后允许纵向拖动");
        var viewport = scroll.viewport;
        var raycaster = scroll.GetComponentInParent<GraphicRaycaster>();
        Vector2 ScreenPoint(float y) => RectTransformUtility.WorldToScreenPoint(raycaster.eventCamera,
            viewport.TransformPoint(viewport.rect.center + Vector2.up * (viewport.rect.height * y)));
        // 每次从视口下方向上拖动八成高度，短屏可能需要多次。
        float overflow = scroll.content.rect.height - viewport.rect.height;
        int swipes = Mathf.CeilToInt(overflow / (viewport.rect.height * 0.8f));
        for (int i = 0; i < swipes; i++)
        {
            float before = scroll.verticalNormalizedPosition;
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = ScreenPoint(-0.4f), button = PointerEventData.InputButton.Left,
                pointerPressRaycast = new RaycastResult { module = raycaster }
            };
            var handler = ExecuteEvents.GetEventHandler<IDragHandler>(RaycastTop(pointer.position));
            Assert.That(handler, Is.EqualTo(scroll.gameObject), "视口命中的拖动事件交给详情滚动区");
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.beginDragHandler);
            pointer.position = ScreenPoint(0.4f);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(handler, pointer, ExecuteEvents.endDragHandler);
            yield return null;
            Assert.That(scroll.verticalNormalizedPosition, Is.LessThan(before), "上拖后内容确实移动");
        }
    }

    private static void AssertDetailCardVisible(ScrollRect scroll, GameObject icon, int piece)
    {
        Assert.That(icon.GetComponent<Image>().sprite.name, Is.EqualTo(TbMergePieceConfig.DataMap[piece].Icon));
        var camera = scroll.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var viewport = SourceScreenRect(scroll.viewport.gameObject, camera);
        var bounds = SourceScreenRect(icon, camera);
        Assert.That(viewport.Contains(bounds.min) && viewport.Contains(bounds.max), Is.True, $"{piece} 在滚动区内完整显示");
        var center = RectTransformUtility.WorldToScreenPoint(camera, icon.transform.position);
        Assert.That(RaycastTop(center).transform.IsChildOf(icon.transform), Is.True, $"{piece} 没有被遮住");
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

    /// <summary>
    /// <paramref name="hinted"/> 的棋子在抖动、提示粒子在播，<paramref name="quiet"/> 没有；连拍留证。
    /// 点击后紧接着调用：从点击后的第一帧起逐帧记录缩放偏差（连拍期间也记），“抖动过”取整个窗口的最大值，
    /// 截图写盘造成的长帧不会让采样错过抖动。
    /// </summary>
    private static IEnumerator AssertHinted(int[] hinted, int[] quiet, string capture)
    {
        float start = Time.realtimeSinceStartup;
        var scales = hinted.ToDictionary(cell => cell, _ => (Max: 0f, At: 0f));
        void Sample()
        {
            foreach (int cell in hinted)
            {
                float offset = Mathf.Abs(CellNode(cell, "m_imgPiece").transform.localScale.x - 1f);
                if (offset > scales[cell].Max)
                    scales[cell] = (offset, Time.realtimeSinceStartup - start);
            }
        }
        Sample();
        yield return null;
        Sample();
        yield return null;
        Sample();
        foreach (int cell in hinted)
        {
            Assert.That(CellNode(cell, "m_goOriginHint").activeInHierarchy, Is.True, $"格 {cell} 播提示粒子");
            Assert.That(Particles(CellNode(cell, "m_goOriginHint")), Is.GreaterThan(0), $"格 {cell} 的提示粒子有粒子");
        }
        foreach (int cell in quiet)
            Assert.That(CellEffect(cell, "m_goOriginHint") is { activeInHierarchy: true }, Is.False, $"格 {cell} 不提示");
        // 取图时先连拍（提示刚开始，粒子最亮），再看抖动；连拍期间照样逐帧采样。
        yield return ObserveFrames(() => true, Sample, capture, burst: new Burst(capture, 3, 0.1f));
        float watched = Time.realtimeSinceStartup;
        yield return ObserveFrames(() => Time.realtimeSinceStartup >= watched + 0.5f, Sample, "看够 0.5 秒抖动");
        // 偶发失败（#408）看最大偏差出现的时刻与采样窗口：失败消息里带上，通过时不输出。
        string window = $"连拍结束于点击后 {watched - start:0.000}s（不取图时没有连拍），采样结束于点击后 {Time.realtimeSinceStartup - start:0.000}s";
        foreach (int cell in hinted)
            AssertTraced(scales[cell].Max, Is.GreaterThan(0.05f),
                $"格 {cell} 的棋子在抖动（最大偏差出现在点击后 {scales[cell].At:0.000}s；{window}）");
        yield return WaitFor(() => hinted.All(cell => CellNode(cell, "m_imgPiece").transform.localScale == Vector3.one),
            "抖动结束复原");
    }

    /// <summary>订单缺少 302，只有 301 单项已够。打开详情时补齐，数量与底色一起刷新。</summary>
    [UnityTest]
    public IEnumerator DetailReflectsOrderReadiness() => Run(OnDetailBoard(DetailReflectsOrderReadinessSteps, juiceOrder: true));

    private static IEnumerator DetailReflectsOrderReadinessSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromOrder(session, 301);
        void AssertCard(int piece, string background, bool owned)
        {
            var card = ChainCard(piece);
            var image = Find(card, "m_imgDetailCardBg").GetComponent<Image>();
            Assert.That(image.isActiveAndEnabled, Is.True, $"{piece} 底图显示");
            Assert.That(image.sprite.name, Is.EqualTo(background), $"{piece} 订单底色");
            var badge = Find(card, "m_btnDetailCardCount");
            Assert.That(badge.activeInHierarchy, Is.EqualTo(owned), $"{piece} 数量角标");
            if (owned)
                Assert.That(Find(badge, "m_textDetailCardCount").GetComponent<Text>().text, Is.EqualTo("1"));
        }
        AssertCard(301, "p_s_game_order_undone", true);
        AssertCard(302, "MelodyDetailSlot", false);
        yield return CaptureSettled("detail-order-partial");
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, 302, 0), out var put) &&
            put == MergeRejection.None, Is.True, "补齐 302");
        yield return WaitForPresentation(session);
        AssertCard(301, "p_s_game_order_finish", true);
        AssertCard(302, "p_s_game_order_finish", true);
        yield return CaptureSettled("detail-order-ready");
    }

    /// <summary>切后台再回来详情页仍在；快照恢复后详情页关闭且不发提示。</summary>
    [UnityTest]
    public IEnumerator DetailSurvivesPauseAndClosesOnRestore() => Run(OnDetailBoard(DetailSurvivesPauseAndClosesOnRestoreSteps));

    private static IEnumerator DetailSurvivesPauseAndClosesOnRestoreSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Seafood);
        yield return Click(Find("m_btnDetailSource"));
        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(DetailShown() && Shown("m_textDetailName") == PieceName(405), Is.True, "切后台再回来仍在来源层");
        yield return CloseDetailOnce();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(901)), "保留返回栈");
        yield return Click(Find("m_btnDetailSource"));

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)), "快照恢复后详情页关闭", 2);
        yield return null;
        Assert.That(new[] { cells.Emitter, cells.Source }.Any(cell => CellEffect(cell, "m_goOriginHint") is { activeInHierarchy: true }),
            Is.False, "恢复关闭不发来源提示");
    }

    /// <summary>详情页开着时关棋盘页：详情页与棋盘页都不留下。</summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardWithTheDetailOpenLeavesNothing() =>
        Run(OnDetailBoard(ClosingTheBoardWithTheDetailOpenLeavesNothingSteps));

    private static IEnumerator ClosingTheBoardWithTheDetailOpenLeavesNothingSteps(IMergeBoardSession session, DetailCells cells)
    {
        yield return OpenDetailFromInfoBar(cells.Product);
        yield return Click(Find("m_btnDetailSource"));
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(604)), "来源层已打开");
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergePieceDetailUI)) && !Exists("MergeCell0"), "关棋盘页后详情页不留下", 2);
    }
}
