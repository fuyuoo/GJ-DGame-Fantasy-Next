using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 进度弹窗（#222，来源 UI_PopTodayProgress）：入口、来源布局、奖励区开关、棋子奖励的详情入口、最后一个配置日与重建。
/// 弹窗显示参数（今日进度、是否显示奖励）与点击去向由 GameClientTests 的进度卡一组覆盖。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string PROGRESS_POPUP_OPEN = "Recorded_2";
    private const string PROGRESS_POPUP_CLOSE = "Recorded_3";
    private const string PROGRESS_REWARDS_OPEN = "Recorded_5";
    private const string PROGRESS_REWARDS_CLOSE = "Recorded_6";

    /// <summary>
    /// 来源 <c>dump-day-01-progress-2-rewards.txt</c>（第 1 天、0/3、奖励 2 条）里的屏幕矩形（左下原点），按本工程节点名（见节点改名对照）。
    /// </summary>
    private static readonly (string Node, Rect Source)[] s_sourceProgressPopupRects =
    {
        ("BigBg_screen2", Rect.MinMaxRect(61, 527, 1160, 1945)),
        ("BigBg_screen", Rect.MinMaxRect(95, 1011, 1125, 1769)),
        ("BigBg_frame2", Rect.MinMaxRect(0, 1003, 1220, 1781)),
        ("BigBg_frame", Rect.MinMaxRect(0, 527, 1200, 2159)),
        ("BigBg_calendar", Rect.MinMaxRect(379, 1995, 829, 2451)),
        ("m_tmpProgressDay", Rect.MinMaxRect(443, 2061, 771, 2281)),
        ("topdes_txt", Rect.MinMaxRect(489, 1805, 734, 1878)),
        ("m_btnCloseProgressPopup", Rect.MinMaxRect(1057, 1816, 1122, 1879)),
        ("m_sliderProgressPopup", Rect.MinMaxRect(180, 801, 1040, 931)),
        ("m_textProgressPopup", Rect.MinMaxRect(235, 835, 926, 907)),
        ("m_btnProgressPopupGift", Rect.MinMaxRect(926, 780, 1133, 991)),
        ("Img_player", Rect.MinMaxRect(128, 790, 252, 968)),
        ("m_textProgressGoal", Rect.MinMaxRect(360, 676, 850, 725)),
    };

    /// <summary>奖励区 <c>BigBg_page</c> 与各奖励项的来源矩形：1 条（dump-day-02）、2 条（dump-day-01）、4 条（dump-day-03）。</summary>
    private static readonly Dictionary<int, (Rect Panel, Rect[] Items)> s_sourceProgressRewards = new()
    {
        [1] = (Rect.MinMaxRect(942, 987, 1138, 1249), new[] { Rect.MinMaxRect(959, 1094, 1128, 1262) }),
        [2] = (Rect.MinMaxRect(785, 987, 1138, 1249), new[]
        {
            Rect.MinMaxRect(802, 1094, 970, 1262), Rect.MinMaxRect(959, 1094, 1128, 1262)
        }),
        [4] = (Rect.MinMaxRect(785, 978, 1138, 1419), new[]
        {
            Rect.MinMaxRect(802, 1264, 970, 1432), Rect.MinMaxRect(959, 1264, 1128, 1432),
            Rect.MinMaxRect(802, 1091, 970, 1260), Rect.MinMaxRect(959, 1091, 1128, 1260)
        }),
    };

    /// <summary>点头像星标打开进度弹窗，关闭按钮播完关闭片段后移除；再点进行中的进度卡同样打开。</summary>
    [UnityTest]
    public IEnumerator TopBarDayOpensTheProgressPopup() =>
        Run(OnProgressPopupBoard(production => production.Days, TopBarDayOpensTheProgressPopupSteps));

    private static IEnumerator TopBarDayOpensTheProgressPopupSteps(IMergeBoardSession session)
    {
        yield return WaitForPresentation(session);
        var day = Find("m_btnDay");
        Assert.That(day.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyDayAvatar"));
        Assert.That(Exists("LevelPart"), Is.False, "不显示虚构等级");
        var point = RectTransformUtility.WorldToScreenPoint(day.GetComponentInParent<GraphicRaycaster>().eventCamera,
            Find("m_textDay").transform.position);
        Assert.That(Screen.safeArea.Contains(point), Is.True, "经营日位于安全区");
        var hit = RaycastTop(point);
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit), Is.EqualTo(day), "星标可点");
        ExecuteEvents.ExecuteHierarchy(hit, new PointerEventData(EventSystem.current) { position = point },
            ExecuteEvents.pointerClickHandler);
        yield return WaitForProgressPopup();
        Assert.That(ProgressPopupText("m_tmpProgressDay"), Is.EqualTo(session.State.Day.ToString()), "天数");

        var popup = Find(nameof(MergeProgressPopupUI));
        yield return Click(Find("m_btnCloseProgressPopup"));
        var root = Find(popup, "m_goProgressPopupRoot").GetComponent<Animation>();
        Assert.That(root.IsPlaying(PROGRESS_POPUP_CLOSE) && popup.GetComponent<Animation>().IsPlaying("fx_ani_yjcl_close"), Is.True,
            "关闭时 Root 关闭片段与整页淡出同时播");
        Assert.That(Exists(nameof(MergeProgressPopupUI)), Is.True, "关闭片段播完之前弹窗还在");
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)), "关闭片段播完后移除", 2);

        AssertProgressCard($"0/{session.Rules.Days[0].OrderIds.Count}", "进行中");
        yield return Click(Find(Find("MergeProgressCard"), "m_btnProgressGift"));
        yield return WaitForProgressPopup();
    }

    /// <summary>
    /// 弹窗按来源 1080 宽适配：奖励 2 条、1 条、4 条三种面板下，打开片段播完后关键节点与各奖励项的屏幕矩形换算到来源屏幕尺寸，
    /// 各边与来源 dump 相差不超过 <see cref="SOURCE_LAYOUT_TOLERANCE"/>；天数、x/y、奖励条数与配置一致；压暗盖满屏幕。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressPopupMatchesTheSourceLayout() => Run(ProgressPopupMatchesTheSourceLayoutSteps());

    private static IEnumerator ProgressPopupMatchesTheSourceLayoutSteps()
    {
        foreach (int count in new[] { 2, 1, 4 })
            yield return OnProgressPopupBoard(production => WithFirstDayRewards(production, count),
                session => AssertProgressPopupLayout(session, count));
    }

    private static IEnumerator AssertProgressPopupLayout(IMergeBoardSession session, int count)
    {
        yield return WaitForPresentation(session);
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        yield return CaptureSettled($"progress-popup-{count}-rewards");

        var day = session.Rules.Days[0];
        Assert.That(ProgressPopupText("m_tmpProgressDay"), Is.EqualTo("1"), "天数");
        Assert.That(Shown("m_textProgressPopup"), Is.EqualTo($"0/{day.OrderIds.Count}"), "x/y");
        Assert.That(Find("m_sliderProgressPopup").GetComponent<Slider>().normalizedValue, Is.EqualTo(0), "进度条");
        // 文本 ID 依据 spec #216「配置」文本行（取图说明 7.6 静态文本清单）。
        Assert.That(Shown("topdes_txt"), Is.EqualTo(G.R(51000150)), "今日目标");
        Assert.That(Shown("m_textProgressGoal"), Is.EqualTo(G.R(51000151)), "目标说明");
        var popup = Find(nameof(MergeProgressPopupUI));
        var items = ProgressRewardItems();
        Assert.That(items.Length, Is.EqualTo(count), "奖励条数与日奖励配置一致");
        for (int i = 0; i < count; i++)
            Assert.That(Find(items[i], "m_textCount").GetComponent<Text>().text, Is.EqualTo(day.Rewards[i].Count.ToString()),
                $"第 {i + 1} 条奖励数量");

        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var source = s_sourceProgressRewards[count];
        var compared = s_sourceProgressPopupRects.Select(item => (Name: item.Node, Node: Find(popup, item.Node), item.Source))
            .Append((Name: "m_rectProgressRewards", Node: Find(popup, "m_rectProgressRewards"), Source: source.Panel))
            .Concat(items.Select((item, index) => (Name: $"奖励项 {index + 1}", Node: item, Source: source.Items[index])));
        var offsets = compared.Select(item =>
        {
            var shown = SourceScreenRect(item.Node, camera);
            float offset = new[] { shown.xMin - item.Source.xMin, shown.yMin - item.Source.yMin,
                shown.xMax - item.Source.xMax, shown.yMax - item.Source.yMax }.Max(value => Mathf.Abs(value));
            return (Text: $"{item.Name} {RectText(shown)}，来源 {RectText(item.Source)}，最大偏差 {offset:0.0}", Offset: offset);
        }).ToArray();
        Assert.That(offsets.Where(item => item.Offset > SOURCE_LAYOUT_TOLERANCE).Select(item => item.Text), Is.Empty,
            $"奖励 {count} 条：与来源屏幕矩形的偏差不超过 {SOURCE_LAYOUT_TOLERANCE} 像素（{Screen.width}×{Screen.height} 换算到 1220×2656）");
        var dim = SourceScreenRect(Find(popup, "Bigbg_cover"), camera);
        Assert.That(dim.xMin <= 0 && dim.yMin <= 0 && dim.xMax >= s_sourceScreen.x && dim.yMax >= s_sourceScreen.y, Is.True,
            $"全屏压暗 {RectText(dim)} 盖满屏幕");
    }

    /// <summary>礼包按钮切换奖励区：默认展开；点一次播收起片段，播完隐藏；再点显示并播展开片段到原大小。</summary>
    [UnityTest]
    public IEnumerator ProgressPopupTogglesTheRewards() =>
        Run(OnProgressPopupBoard(production => production.Days, ProgressPopupTogglesTheRewardsSteps));

    private static IEnumerator ProgressPopupTogglesTheRewardsSteps(IMergeBoardSession session)
    {
        yield return WaitForPresentation(session);
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        var panel = Find("m_rectProgressRewards");
        var animation = panel.GetComponent<Animation>();
        Assert.That(ProgressRewardItems(), Has.Length.EqualTo(session.Rules.Days[0].Rewards.Count), "默认展开");

        yield return Click(Find("m_btnProgressPopupGift"));
        Assert.That(animation.IsPlaying(PROGRESS_REWARDS_CLOSE), Is.True, "点礼包播收起片段");
        yield return WaitFor(() => !panel.activeSelf, "收起片段播完后奖励区隐藏", 1);
        yield return CaptureSettled("progress-popup-rewards-collapsed");

        yield return Click(Find("m_btnProgressPopupGift"));
        Assert.That(panel.activeSelf && animation.IsPlaying(PROGRESS_REWARDS_OPEN), Is.True, "再点显示并播展开片段");
        yield return WaitFor(() => Ended(animation, PROGRESS_REWARDS_OPEN), "展开片段播完", 1);
        Assert.That(panel.transform.localScale.x, Is.EqualTo(1).Within(0.01f), "展开到原大小");
    }

    /// <summary>来源 dump-day-01（奖励 2 条）里第 2 条（棋子奖励）详情小按钮 <c>Img_detail_4</c> 的屏幕矩形。</summary>
    private static readonly Rect s_sourceRewardDetail = Rect.MinMaxRect(1075, 1195, 1116, 1240);

    /// <summary>
    /// 第 1 天奖励钻石 + 1 个棋子：钻石项没有详情小按钮，棋子项右上角有（位置与来源一致、点得到）；
    /// 点它打开这颗棋子的详情页，叠在弹窗之上；关掉详情页回到弹窗。截图：带详情按钮的弹窗、打开的详情页。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressPopupRewardOpensTheDetail() =>
        Run(OnProgressPopupBoard(production => WithFirstDayRewards(production, 2), ProgressPopupRewardOpensTheDetailSteps));

    private static IEnumerator ProgressPopupRewardOpensTheDetailSteps(IMergeBoardSession session)
    {
        var rewards = session.Rules.Days[0].Rewards;
        yield return WaitForPresentation(session);
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        var items = ProgressRewardItems();
        Assert.That(rewards[0].Type, Is.EqualTo(RewardType.Diamond));
        Assert.That(Find(items[0], "m_btnRewardDetail").activeSelf, Is.False, "资源奖励没有详情按钮");
        var button = Find(items[1], "m_btnRewardDetail");
        Assert.That(button.activeInHierarchy, Is.True, "棋子奖励有详情按钮");

        var popup = Find(nameof(MergeProgressPopupUI));
        var camera = popup.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var shown = SourceScreenRect(button, camera);
        // 进度弹窗按屏宽等比缩放、垂直居中。把相对屏幕中心的高度也按宽度换算到来源坐标。
        float mid = s_sourceScreen.y * 0.5f;
        float scale = Screen.height * s_sourceScreen.x / (Screen.width * s_sourceScreen.y);
        shown = Rect.MinMaxRect(shown.xMin, mid + (shown.yMin - mid) * scale, shown.xMax, mid + (shown.yMax - mid) * scale);
        float offset = new[] { shown.xMin - s_sourceRewardDetail.xMin, shown.yMin - s_sourceRewardDetail.yMin,
            shown.xMax - s_sourceRewardDetail.xMax, shown.yMax - s_sourceRewardDetail.yMax }.Max(Mathf.Abs);
        Assert.That(offset, Is.LessThanOrEqualTo(SOURCE_LAYOUT_TOLERANCE),
            $"详情按钮 {RectText(shown)} 与来源 {RectText(s_sourceRewardDetail)} 的偏差");
        yield return CaptureSettled("progress-popup-reward-detail-button");

        yield return ClickDetailButton(button);
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "点详情按钮打开详情页、开窗动画播完");
        AssertDetailSafeArea();
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(rewards[1].PieceId)), "打开的是这颗奖励棋子");
        Assert.That(Find(nameof(MergePieceDetailUI)).GetComponent<Canvas>().sortingOrder,
            Is.GreaterThan(popup.GetComponent<Canvas>().sortingOrder), "详情页叠在进度弹窗之上");
        yield return CaptureSettled("progress-popup-reward-detail");

        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关掉详情页");
        Assert.That(Exists(nameof(MergeProgressPopupUI)), Is.True, "回到进度弹窗");
    }

    /// <summary>
    /// 货架第 1 天解锁，第 1 天奖励换成钻石 + 当天订单的全部可售需求棋子；货架第 0 格必是其中之一（spec #200 第 3 步）。
    /// 从这颗棋子的奖励项打开详情页，有“在商城中查看”；点它后详情页与进度弹窗一起关掉，商城打开。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressPopupClosesWhenTheDetailGoesToTheShop() =>
        Run(OnProgressPopupBoard(WithOrderPieceRewards, ProgressPopupClosesWhenTheDetailGoesToTheShopSteps,
            shop => ShelfShop(shop, 1, fallbackPool: NonOrderPool())));

    private static IEnumerator ProgressPopupClosesWhenTheDetailGoesToTheShopSteps(IMergeBoardSession session)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "进入棋盘页后空闲时提交商城结算，货架生成");
        yield return WaitForPresentation(session);
        int piece = session.State.ShelfPieces[0];
        int index = session.Rules.Days[0].Rewards.ToList().FindIndex(reward => reward.PieceId == piece);
        Assert.That(index, Is.GreaterThan(0), $"货架第 0 格的棋子 {piece} 在第 1 天奖励里");

        yield return ClickDetailButton(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        yield return ClickDetailButton(Find(ProgressRewardItems()[index], "m_btnRewardDetail"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "点详情按钮打开详情页、开窗动画播完");
        yield return CaptureSettled("shop-round-progress-detail");
        yield return VisitShopFromDetail(session, piece, "progress");
    }

    /// <summary>第 1 天奖励换成钻石 10 加当天订单里每种可售的成品需求棋子各 1 个（按首次出现）。</summary>
    private static IReadOnlyList<MergeDay> WithOrderPieceRewards(MergeRules production)
    {
        var first = production.Days[0];
        var pieces = first.OrderIds.SelectMany(id => production.Orders[id].Requirements).Select(need => need.PieceId)
            .Distinct().Where(id => production.Pieces[id].ShelfSellable && production.Pieces[id].Kind == PieceKind.Product)
            .Select(id => new RewardEntry(RewardType.Piece, id, 1));
        var rewards = new[] { new RewardEntry(RewardType.Diamond, 0, 10) }.Concat(pieces).ToArray();
        return new[] { new MergeDay(first.Day, rewards, first.OrderIds) }.Concat(production.Days.Skip(1)).ToArray();
    }

    /// <summary>
    /// 最后一个配置日（规则只有 1 天）：领取前弹窗照常显示目标说明、奖励区和礼包按钮；在奖励弹窗领取、表现播完后不弹新一天弹窗，
    /// 进度弹窗的天数与进度照常，这三处隐藏。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressPopupHidesRewardsAfterTheFinalClaim() =>
        Run(OnProgressPopupBoard(production => production.Days.Take(1).ToArray(), ProgressPopupHidesRewardsAfterTheFinalClaimSteps));

    private static IEnumerator ProgressPopupHidesRewardsAfterTheFinalClaimSteps(IMergeBoardSession session)
    {
        var rewardNodes = new[] { "m_textProgressGoal", "m_rectProgressRewards", "m_btnProgressPopupGift" };
        Assert.That(session.Rules.Days, Has.Count.EqualTo(1), "第 1 天就是最后一个配置日");
        yield return WaitForPresentation(session);
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        foreach (var node in rewardNodes)
            Assert.That(Exists(node), Is.True, $"领取前显示 {node}");
        yield return Click(Find("m_btnCloseProgressPopup"));
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)), "进度弹窗关闭", 2);

        yield return OpenClaimableRewardPopup(session);
        yield return Click(Find("m_btnClaimReward"));
        yield return WaitForIdle();
        Assert.That(GameModule.UIModule.GetWindow<MergeNewDayPopupUI>(), Is.Null, "没有新一天弹窗");
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        int total = session.Rules.Days[0].OrderIds.Count;
        Assert.That(ProgressPopupText("m_tmpProgressDay"), Is.EqualTo("1"), "天数");
        Assert.That(Shown("m_textProgressPopup"), Is.EqualTo($"{total}/{total}"), "x/y");
        Assert.That(Exists("topdes_txt"), Is.True, "今日目标照常显示");
        foreach (var node in rewardNodes)
            Assert.That(Exists(node), Is.False, $"全部完成后隐藏 {node}");
        yield return CaptureSettled("progress-popup-last-day");
    }

    /// <summary>
    /// 打开期间交付一单：落地后弹窗的 x/y 与进度条跟着前进，弹窗不关；切后台再回来弹窗仍在；
    /// 快照恢复（棋盘页收到恢复事件）后弹窗关闭；再打开后关掉棋盘页，弹窗不留下。
    /// </summary>
    [UnityTest]
    public IEnumerator ProgressPopupSurvivesPauseAndClosesOnRestore() =>
        Run(OnProgressPopupBoard(production => production.Days, ProgressPopupSurvivesPauseAndClosesOnRestoreSteps));

    private static IEnumerator ProgressPopupSurvivesPauseAndClosesOnRestoreSteps(IMergeBoardSession session)
    {
        var orderIds = session.Rules.Days[0].OrderIds;
        yield return WaitForPresentation(session);
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        DeliverAll(session, orderIds.Take(1));
        yield return WaitForPresentation(session);
        Assert.That(Shown("m_textProgressPopup"), Is.EqualTo($"1/{orderIds.Count}"), "落地后弹窗跟着刷新");
        Assert.That(Find("m_sliderProgressPopup").GetComponent<Slider>().value, Is.EqualTo(1), "进度条前进一格");

        SimulatePause(true);
        yield return null;
        SimulatePause(false);
        yield return null;
        Assert.That(Exists(nameof(MergeProgressPopupUI)), Is.True, "切后台再回来弹窗仍在");
        Assert.That(Shown("m_textProgressPopup"), Is.EqualTo($"1/{orderIds.Count}"), "回前台内容是最新的");

        DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)), "快照恢复后弹窗关闭", 2);

        yield return WaitForIdle();
        yield return Click(Find("m_btnDay"));
        yield return WaitForProgressPopup();
        yield return Click(Find("m_btnCloseBoard"));
        yield return WaitFor(() => !Exists(nameof(MergeProgressPopupUI)) && !Exists("MergeCell0"), "关棋盘页后弹窗不留下", 2);
    }

    /// <summary>等进度弹窗打开、Root 打开片段播完。</summary>
    private static IEnumerator WaitForProgressPopup()
    {
        yield return WaitFor(() => Exists(nameof(MergeProgressPopupUI)) && Exists("m_btnCloseProgressPopup"), "弹出进度弹窗", 5);
        var root = Find("m_goProgressPopupRoot").GetComponent<Animation>();
        yield return WaitFor(() => Ended(root, PROGRESS_POPUP_OPEN), "打开片段播完", 2);
    }

    private static bool Ended(Animation animation, string clip) => animation[clip].time >= animation[clip].length;

    private static string ProgressPopupText(string node) => Find(node).GetComponent<TextMeshProUGUI>().text;

    /// <summary>弹窗里显示中的奖励项，按网格顺序。</summary>
    private static GameObject[] ProgressRewardItems() => Find("m_gridProgressReward").transform.Cast<Transform>()
        .Where(item => item.gameObject.activeSelf).Select(item => item.gameObject).ToArray();

    /// <summary>正式日奖励表换掉第 1 天的奖励：钻石 10 加 <paramref name="count"/> - 1 个棋子奖励（来源第 1、3、6 天的条数）。</summary>
    private static IReadOnlyList<MergeDay> WithFirstDayRewards(MergeRules production, int count)
    {
        var pieces = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).Take(count - 1)
            .Select(piece => new RewardEntry(RewardType.Piece, piece.Id, 1));
        var rewards = new[] { new RewardEntry(RewardType.Diamond, 0, 10) }.Concat(pieces).ToArray();
        var first = production.Days[0];
        return new[] { new MergeDay(first.Day, rewards, first.OrderIds) }.Concat(production.Days.Skip(1)).ToArray();
    }

    /// <summary>
    /// 用正式棋盘与订单、<paramref name="days"/> 给的经营日打开 GM 离线棋盘页（清空 4 个普通遮罩格，留出摆订单棋子的空格），
    /// 跑完 <paramref name="steps"/> 后关窗、清存档。<paramref name="shop"/> 不为空时换掉商城配置。
    /// </summary>
    private static IEnumerator OnProgressPopupBoard(Func<MergeRules, IReadOnlyList<MergeDay>> days,
        Func<IMergeBoardSession, IEnumerator> steps, Func<MergeShopSettings, MergeShopSettings> shop = null)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var cells = production.InitialBoard;
            var emptied = Enumerable.Range(0, cells.Count).Where(index => cells[index].State == CellState.NormalMask).Take(4).ToArray();
            Assert.That(emptied, Has.Length.EqualTo(4), "初始棋盘上有 4 个普通遮罩格可以清空");
            var tables = ControlledTables(production, "progress-popup-test");
            tables.InitialCells = cells.Select((cell, index) => emptied.Contains(index)
                ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
                : cell).ToArray();
            tables.Days = days(production);
            if (shop != null)
                tables.Shop = shop(production.Shop);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(session);
            if (Exists("m_btnCloseBoard"))
                yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeProgressPopupUI>();
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<MergePieceDetailUI>();
            GameModule.UIModule.CloseWindow<MergeShopUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }
}
