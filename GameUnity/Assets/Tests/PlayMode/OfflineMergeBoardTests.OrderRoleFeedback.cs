using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 订单角色的两次反馈（#316）：订单刚变为可交付时笑一次，有效交付在本地接受、卡片锁定时从头再笑一次，照原节奏收卡；
/// 失去可交付回待机，加载中只兑现仍有效的最新一次，本次自动排位途中进不了视口的不笑；恢复、换天、开关后没有旧反馈，引用不累积。
/// 什么时候算“刚变为可交付”“交付刚被接受”由 GameClientTests 的 <c>OrderCardBecomesDeliverableOnce</c>、
/// <c>OrderDeliveryIsAcceptedOncePerValidDelivery</c> 覆盖，这里看角色的动作轨道和次数。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int ROLE_ROUNDS = 3;

    /// <summary>
    /// 受控规则第 1 天 Big（A×2、B×1）与 Small（A×1）：只摆 B（单项已够）不笑；一帧内摆两枚 A，两单同时凑齐各笑一次；
    /// 刷新、横滑、仓入口出现使卡片重排都不重播。卖掉一枚 A，Big 失去可交付，没笑完的立即回待机，Small 照常笑完；
    /// 再摆 A，Big 再笑一次，笑到一半点交付：本地接受即从头再笑一次，卡片锁定、Small 仍可交付；需求逐件飞向 Big 不再笑，
    /// Big 在笑完之前就随卡缩小离场（角色跟着缩小；为看出收卡不等微笑，Big 的角色放慢到四分之一），Small 补位，金币只到账一次。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRolesSmileWhenOrdersCompleteAndAgainWhenDelivered() =>
        Run(OnOrderRulesBoard((session, config) => OrderRolesSmileSteps(session, config.Big, config.Small)));

    private static IEnumerator OrderRolesSmileSteps(IMergeBoardSession session, MergeOrder big, MergeOrder small)
    {
        yield return WaitForIdle();
        var bigCard = Find("MergeOrder0");
        var smallCard = Find("MergeOrder1");
        yield return WaitFor(() => CardRole(bigCard) != null && CardRole(smallCard) != null, "两单显示角色");
        var bigRole = new RoleWatch(bigCard, RoleOf(big.Id));
        var smallRole = new RoleWatch(smallCard, RoleOf(small.Id));
        int a = small.Requirements[0].PieceId, b = big.Requirements[1].PieceId;

        Put(session, b);
        yield return WaitForPresentation(session);
        Assert.That((bigRole.Count, smallRole.Count), Is.EqualTo((0, 0)), "单项已够而整单未齐不笑");
        Assert.That(bigRole.Idle, Is.True, "Big 待机");

        // 一帧内两单同时凑齐：还是原来的次序，不用换位，各笑一次；连拍取两张卡同时微笑。
        Put(session, a);
        Put(session, a);
        yield return WaitFor(() => bigRole.Count > 0 && smallRole.Count > 0, "两单同时凑齐，都笑", 0.2f);
        Assert.That((bigRole.Count, smallRole.Count), Is.EqualTo((1, 1)), "两单同时凑齐，各笑一次");
        Assert.That(bigRole.Smiling && smallRole.Smiling, Is.True, "两张卡都在笑");
        yield return CaptureSequence("order-role-smile-ready", 6, 0.3f);

        // 刷新、横滑、重排不重播。
        var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
        yield return Tap(session.State.Cells.ToList().IndexOf(b));
        yield return Tap(session.State.Cells.ToList().IndexOf(a));
        scroll.horizontalNormalizedPosition = 1;
        yield return null;
        scroll.horizontalNormalizedPosition = 0;
        yield return null;
        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(a), out var stored) && stored == MergeRejection.None, Is.True,
            "GM 往临时奖励仓放一枚棋子");
        yield return WaitForPresentation(session);
        yield return WaitFor(() => Exists("MergeRewardDepot"), "仓入口出现，订单卡右移");
        yield return WaitForIdle();
        Assert.That((bigRole.Count, smallRole.Count), Is.EqualTo((1, 1)), "刷新、横滑、重排不重播");
        yield return WaitFor(() => bigRole.Idle && smallRole.Idle, "笑完回待机", 5);

        // 失去满足回待机，再满足再笑一次。
        Remove(session, a);
        Assert.That(Find(bigCard, "m_btnDeliver").activeSelf, Is.False, "拿走一枚 A，Big 不可交付");
        Assert.That(bigRole.Count, Is.EqualTo(1), "失去可交付不笑");
        // Small 换到前面之后 Big 才又凑齐：滑回最前才笑。
        yield return WaitForPlacement();
        Put(session, a);
        Assert.That(bigRole.Count, Is.EqualTo(1), "还没滑到位不笑");
        yield return WaitFor(() => bigRole.Count == 2, "Big 再次凑齐，滑到位再笑一次", 3);
        Assert.That(((RectTransform)bigCard.transform).anchoredPosition.x,
            Is.LessThan(((RectTransform)smallCard.transform).anchoredPosition.x), "Big 在前面");
        Assert.That(smallRole.Count, Is.EqualTo(1), "Small 一直可交付，不重播");
        yield return null;
        Remove(session, a);
        Assert.That(bigRole.Idle, Is.True, "Big 中途失去可交付，没笑完的立即回待机");
        Assert.That(smallRole.Count, Is.EqualTo(1), "Small 不受影响");
        // 卖出的金币先落地，交付时只看到订单的金币。
        yield return WaitForPresentation(session);
        Put(session, a);
        yield return WaitFor(() => bigRole.Count == 3, "再满足再笑一次", 3);
        // 再摆一枚 A：Big 交付扣掉两枚后 Small 仍够。
        Put(session, a);
        Assert.That((bigRole.Count, smallRole.Count), Is.EqualTo((3, 1)), "多出的棋子不触发微笑");
        var ready = bigRole.Smiles.Last();
        // Big 的角色放慢到四分之一：一段微笑远长于收卡，收卡若等微笑就会看得出来。
        OrderRoleState(bigRole.Graphic).TimeScale = 0.25f;
        for (int frame = 0; frame < 10; frame++)
            yield return null;
        Assert.That(ready.TrackTime, Is.GreaterThan(0f).And.LessThan(ready.Animation.Duration), "第一段微笑还没播完");

        // 快速交付：本地接受即从头再笑一次，卡片锁定，Small 照常可交付。
        var body = Find(bigCard, "m_rectCard").transform;
        var role = bigRole.Graphic.transform;
        float roleScale = role.lossyScale.x;
        string gold = Shown("m_textGold");
        var golds = new List<string> { gold };
        // Small 的起点在交付之前取：Big 离场与 Small 开始补位在同一次排布里。
        float from = ((RectTransform)smallCard.transform).anchoredPosition.x;
        yield return Click(Find(bigCard, "m_btnDeliver"));
        Assert.That(session.State.OrderDone[0], Is.True, "交付被接受");
        Assert.That(bigRole.Count, Is.EqualTo(4), "本地接受时从头再笑一次");
        var delivered = bigRole.Smiles.Last();
        Assert.That(delivered, Is.Not.SameAs(ready), "交付的微笑是新的一段");
        Assert.That(Find(bigCard, "m_btnDeliver").activeSelf, Is.False, "Big 锁定");
        Assert.That(Find(smallCard, "m_btnDeliver").activeSelf, Is.True, "Small 仍可交付");

        // 逐帧看到 Big 离场：需求飞行不再笑；卡片缩小时角色跟着缩小，这时交付的微笑还没播完（收卡不等微笑）。
        float start = Time.time, shrunkAt = float.NaN, smileTimeAtShrink = float.NaN;
        int shots = 0;
        while (bigCard != null && Time.time - start < 10)
        {
            if (float.IsNaN(shrunkAt) && body.localScale.x < 0.5f)
            {
                shrunkAt = Time.time - start;
                smileTimeAtShrink = delivered.TrackTime;
                Assert.That(role.lossyScale.x, Is.LessThan(roleScale * 0.6f), "角色随卡缩小");
                Assert.That(bigRole.Smiling && OrderRoleTrack(bigRole.Graphic) == delivered, Is.True, "缩小时仍在播交付的微笑");
            }
            if (Shown("m_textGold") != golds[^1])
                golds.Add(Shown("m_textGold"));
            if (Time.time - start >= shots * 0.15f && shots < 20)
                yield return Capture($"order-role-deliver-{++shots:00}");
            else
                yield return null;
        }
        Debug.Log($"[OrderRoleFeedback] 交付后 {shrunkAt:0.000}s 卡片缩到一半，此时微笑播到 {smileTimeAtShrink:0.000}/" +
                  $"{delivered.Animation.Duration:0.000}s；离场用时 {Time.time - start:0.000}s");
        Assert.That(bigCard == null, Is.True, "Big 随完成动画离场");
        Assert.That(shrunkAt, Is.Not.NaN, "看到 Big 缩小");
        Assert.That(smileTimeAtShrink, Is.LessThan(delivered.Animation.Duration), "收卡没有等微笑播完");
        Assert.That(bigRole.Count, Is.EqualTo(4), "需求逐件飞行不再笑");
        yield return WaitForPresentation(session);
        yield return WaitForPlacement();
        AssertTraced(((RectTransform)smallCard.transform).anchoredPosition.x, Is.LessThan(from), "Small 补位");
        golds.Add(Shown("m_textGold"));
        int earned = MergeOrders.Gold(session.Rules, session.State, big.Id);
        Assert.That(golds.Distinct(), Is.EqualTo(new[] { gold, (int.Parse(gold) + earned).ToString() }),
            "金币只到账一次");
        Assert.That(smallRole.Count, Is.EqualTo(1), "Small 不受 Big 交付影响");
        AssertOrderBar(session);
        AssertNoRoleFeedbackLeft("交付后");
    }

    /// <summary>
    /// 角色还在加载时：刚凑齐的反馈记下，加载完成时补这一次；加载中失去可交付就作废，加载完成后只待机；
    /// 重开时已可交付的单只待机。受控规则第 1 天只有 Small；“加载中”由换天后读回第 1 天存档构造（见 <see cref="RestoreDayOneWhileItsRoleLoads"/>）。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleSmileWaitsForItsRoleToLoad() => Run(OrderRoleSmileWaitsForItsRoleToLoadSteps());

    private static IEnumerator OrderRoleSmileWaitsForItsRoleToLoadSteps()
    {
        yield return LoadLogin();
        using var scope = new SessionScope();
        try
        {
            var production = SessionScope.ProductionRules;
            var (rules, _, small) = OrderRules(production, oneOrderFirstDay: true);
            var session = scope.Open(rules);
            var role = RoleOf(small.Id);
            int a = small.Requirements[0].PieceId;

            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return Click(Find("m_btnSave"));

            // 加载中失去：凑齐又拿走，加载完成后只待机。
            yield return RestoreDayOneWhileItsRoleLoads(session, () =>
            {
                Put(session, a);
                Remove(session, a);
            });
            var card = Find("MergeOrder0");
            yield return WaitFor(() => CardRole(card) != null, "角色加载完成");
            var watch = new RoleWatch(card, role);
            Assert.That(watch.Idle, Is.True, "加载中失去可交付的反馈作废，加载完成后待机");
            yield return WaitForPresentation(session);
            Assert.That(watch.Count, Is.EqualTo(0), "之后也不补播");

            // 加载中凑齐：加载完成时补这一次，之后回待机不重播。
            yield return RestoreDayOneWhileItsRoleLoads(session, () => Put(session, a));
            card = Find("MergeOrder0");
            yield return WaitFor(() => CardRole(card) != null, "角色加载完成");
            var smile = OrderRoleTrack(CardRole(card));
            Assert.That(smile.Animation.Name, Is.EqualTo(role.FeedbackAnimation), "加载完成时补播这一次微笑");
            watch = new RoleWatch(card, role);
            yield return WaitFor(() => watch.Idle, "笑完回待机", 5);
            Assert.That(watch.Count, Is.EqualTo(0), "只补一次");

            // 重开：已可交付的单只待机。
            yield return ReopenBoard(session);
            card = Find("MergeOrder0");
            yield return WaitFor(() => CardRole(card) != null, "重开后显示角色");
            watch = new RoleWatch(card, role);
            Assert.That(watch.Idle, Is.True, "重开后已可交付的单不笑");
            yield return WaitForIdle();
            Assert.That(watch.Count, Is.EqualTo(0), "首屏重建不补播");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>
    /// 角色加载中收到的反馈只记一次：订单卡连收两次，加载完成那一帧笑一次，笑完不再笑；收到后又停下，加载完成后只待机。
    /// 角色部件：收到后清空或加载失败，下次加载完成后只待机；换了新请求，之后收到的反馈记给新请求，旧请求不影响它。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleRemembersOneFeedbackWhileLoading() =>
        Run(OnOrderRulesBoard((_, config) => OrderRoleRemembersOneFeedbackWhileLoadingSteps(config.Small.Id)));

    private static IEnumerator OrderRoleRemembersOneFeedbackWhileLoadingSteps(int orderId)
    {
        var board = (MergeBoardUI)GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        var stage = OrderRoleStage(3);
        var spine = new MergeOrderRoleSpine(stage.Mounts[2], OrderRoleMaterial());
        var cards = Array.ConvertAll(stage.Mounts[..2], mount =>
        {
            var card = board.CreateWidgetByPrefab<MergeOrderBarCell>(Find("m_itemOrderBarCell", false), mount);
            card.OpenCard(() => { }, _ => { }, false);
            return card;
        });
        try
        {
            foreach (var card in cards)
            {
                card.ShowRole(orderId);
                card.PlayRoleFeedback();
                card.PlayRoleFeedback();
            }
            cards[1].StopRoleFeedback();
            var role = RoleOf(orderId);
            yield return WaitFor(() => CardRole(cards[0].gameObject) != null, "角色加载完成");
            Assert.That(OrderRoleTrack(CardRole(cards[0].gameObject)).Animation.Name, Is.EqualTo(role.FeedbackAnimation), "加载完成时补播");
            var smiling = new RoleWatch(cards[0].gameObject, role);
            yield return WaitFor(() => CardRole(cards[1].gameObject) != null, "另一张卡的角色加载完成");
            var stopped = new RoleWatch(cards[1].gameObject, role);
            Assert.That(stopped.Idle, Is.True, "停下后不补播");
            yield return WaitFor(() => smiling.Idle, "笑完回待机", 5);
            yield return WaitRealSeconds(0.5f);
            Assert.That((smiling.Count, stopped.Count), Is.EqualTo((0, 0)), "只补一次");

            string Playing() => OrderRoleTrack(spine.Graphic).Animation.Name;
            spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).Forget();
            spine.PlayFeedback();
            spine.Clear();
            yield return spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            Assert.That(Playing(), Is.EqualTo(role.IdleAnimation), "清空后不补播");

            var broken = new MergeOrderRoleConfig
            {
                Id = 901, SkeletonData = role.SkeletonData, IdleAnimation = "idle_missing", FeedbackAnimation = role.FeedbackAnimation
            };
            LogAssert.Expect(LogType.Error, new Regex("idle_missing"));
            var failing = spine.LoadAsync(broken, ORDER_ROLE_CONTEXT, default);
            spine.PlayFeedback();
            yield return failing.ToCoroutine();
            spine.PlayFeedback();
            yield return spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            Assert.That(Playing(), Is.EqualTo(role.IdleAnimation), "加载失败后不补播");

            // 同一帧先后要两个角色，立刻记反馈：旧请求不生效，新请求完成时补播一次。
            var other = TbMergeOrderRoleConfig.DataList.First(item => item.SkeletonData != role.SkeletonData);
            bool staleLoaded = true, latestLoaded = false;
            var stale = spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default);
            var latest = spine.LoadAsync(other, ORDER_ROLE_CONTEXT, default);
            spine.PlayFeedback();
            yield return stale.ToCoroutine(result => staleLoaded = result);
            Assert.That(staleLoaded, Is.False, "旧请求不生效");
            yield return latest.ToCoroutine(result => latestLoaded = result);
            Assert.That(latestLoaded, Is.True, "新请求加载完成");
            Assert.That(Playing(), Is.EqualTo(other.FeedbackAnimation), "旧请求不影响新请求，加载完成时补播");
            int again = 0;
            OrderRoleState(spine.Graphic).Start += entry => again += entry.Animation.Name == other.FeedbackAnimation ? 1 : 0;
            yield return WaitFor(() => Playing() == other.IdleAnimation, "补播完回待机", 5);
            yield return WaitRealSeconds(0.5f);
            Assert.That((again, Playing()), Is.EqualTo((0, other.IdleAnimation)), "只补一次");
        }
        finally
        {
            spine.Clear();
            foreach (var card in cards)
                card.Destroy();
            UnityEngine.Object.Destroy(stage.Root);
        }
    }

    /// <summary>
    /// 受控规则第 1 天三单 Big、Small、Extra（B×1）。先只摆 B：Extra 单独凑齐、排到最前，滑入视口时笑一次，其余不笑。
    /// 读档回到开局后摆 A、A、B：Small 先笑，Big 与 Extra 同时凑齐；排位结束 Extra 仍在视口外时不笑，手动滑到末端只待机
    /// （短屏三单都可见时 Extra 照常笑一次）。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRolesSmileOnlyWhenTheAutoPlacementShowsThem() => Run(OrderRolesSmileOnlyWhenShownSteps());

    private static IEnumerator OrderRolesSmileOnlyWhenShownSteps()
    {
        yield return LoadLogin();
        using var scope = new SessionScope();
        try
        {
            var production = SessionScope.ProductionRules;
            var (rules, big, small) = OrderRules(production, extraFirstDayOrder: true);
            var session = scope.Open(rules);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return Click(Find("m_btnSave"));
            var orderIds = rules.Days[0].OrderIds;
            var extra = rules.Orders[orderIds[2]];
            int a = small.Requirements[0].PieceId, b = extra.Requirements[0].PieceId;
            var cards = orderIds.Select((_, i) => Find($"MergeOrder{i}")).ToArray();
            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();

            // 读档前：Big、Small、Extra 依次排开。先做同时凑齐，Extra 若在视口外就从没加载过角色。
            yield return WaitForVisibleOrderRoles("读档前");
            var watches = cards.Select((card, i) => CardRole(card) != null ? new RoleWatch(card, RoleOf(orderIds[i])) : null).ToArray();
            Put(session, a);
            Put(session, a);
            Put(session, b);
            yield return WaitForPlacement();
            Assert.That((watches[0].Count, watches[1].Count), Is.EqualTo((1, 1)), "Small 先凑齐，Big 和 Extra 随后，Big、Small 各笑一次");
            Assert.That(OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).Select(card => card.name),
                Is.EqualTo(new[] { "MergeOrder0", "MergeOrder1", "MergeOrder2" }), "三单都可交付，按当天顺序");
            bool extraShown = OrderCardVisible(cards[2]);
            Debug.Log($"[OrderRoleFeedback] screen={Screen.width}x{Screen.height} 排位结束 Extra 可见={extraShown}");
            if (extraShown)
            {
                Assert.That(watches[2]?.Count, Is.EqualTo(1), "Extra 在视口内，同时凑齐也笑一次");
            }
            else
            {
                Assert.That(CardRole(cards[2]), Is.Null, "排位结束 Extra 仍在视口外，不加载角色、不笑");
                yield return CaptureSettled("order-role-extra-offscreen");
                scroll.horizontalNormalizedPosition = 1;
                yield return WaitFor(() => CardRole(cards[2]) != null, "手动滑到末端，Extra 加载角色");
                watches[2] = new RoleWatch(cards[2], RoleOf(extra.Id));
                Assert.That(watches[2].Idle, Is.True, "手动滑入只待机");
                yield return WaitRealSeconds(1);
                Assert.That(watches[2].Count, Is.EqualTo(0), "之后也不补笑");
                yield return CaptureSettled("order-role-extra-swiped-in");
                scroll.horizontalNormalizedPosition = 0;
                yield return null;
            }
            Assert.That(watches[0].Count + watches[1].Count, Is.EqualTo(2), "Big、Small 各笑一次");

            // 读档回到开局：三单都不可交付，角色都回待机。只摆 B：Extra 单独凑齐，排到最前并笑一次。
            session.Load();
            yield return null;
            AssertNoRoleFeedbackLeft("读档后");
            int[] before = watches.Select(watch => watch.Count).ToArray();
            Put(session, b);
            yield return WaitForPlacement();
            Assert.That(OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).First().name, Is.EqualTo("MergeOrder2"),
                "Extra 排到最前");
            Assert.That(watches.Select(watch => watch.Count), Is.EqualTo(new[] { before[0], before[1], before[2] + 1 }),
                "只有 Extra 笑一次");
            yield return CaptureSettled("order-role-extra-front");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>
    /// 资源释放：受控规则下同一 Editor、尺寸与局面重复横滑到末端再回来、换天（第 1 天到第 2 天）和关开 3 轮。
    /// 每一步后角色骨骼数据的借出份数 = 开页前 + 场景里的角色节点数，旧卡的引用不随轮次累积；关页后回到开页前。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRolesAreReturnedAcrossSwipesNewDaysAndReopens() => Run(OrderRolesAcrossRoundsSteps(false));

    /// <summary>同上，另在第一轮横滑后与最后一轮取帧耗和内存样本（写进截图目录的 <c>order-role-rounds-perf-*.txt</c>）。</summary>
    [UnityTest, Explicit("取帧耗与内存样本，手动运行")]
    public IEnumerator OrderBarFrameCostAcrossSwipesNewDaysAndReopens() => Run(OrderRolesAcrossRoundsSteps(true));

    private static IEnumerator OrderRolesAcrossRoundsSteps(bool sample)
    {
        yield return LoadLogin();
        using var scope = new SessionScope();
        var report = PerfReport();
        var baseline = OrderRoleRefs();
        try
        {
            var production = SessionScope.ProductionRules;
            var session = scope.Open(OrderRules(production).Rules);
            for (int round = 0; round < ROLE_ROUNDS; round++)
            {
                GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                yield return OpenBoard(session, $"第 {round + 1} 轮打开棋盘页");
                yield return WaitForIdle();
                yield return SwipeOrdersThereAndBack($"第 {round + 1} 轮", baseline);
                if (sample && round == 0)
                    yield return SampleFrames("round-1-after-swipe", report);
                if (round == 0)
                {
                    // 换天：第 1 天两单交付、领取，第 2 天的新单接替；旧卡连同角色销毁、引用归还。
                    yield return CompleteDayAndClaim(session, "order-role-rounds");
                    yield return WaitForIdle();
                    Assert.That(session.State.Day, Is.EqualTo(2), "进入第 2 天");
                    yield return WaitForVisibleOrderRoles("第 2 天");
                    AssertOrderRoleIdentity(session, "换天后");
                    AssertOrderRoleRefs(baseline, SceneOrderRoles().Length, "换天后旧卡的引用全部归还");
                    AssertNoRoleFeedbackLeft("换天后");
                    yield return SwipeOrdersThereAndBack("换天后", baseline);
                }
                if (sample && round == ROLE_ROUNDS - 1)
                    yield return SampleFrames($"round-{ROLE_ROUNDS}-after-swipe", report);
                GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
                Assert.That(SceneOrderRoles(), Is.Empty, $"第 {round + 1} 轮关页后角色节点全部销毁");
                AssertOrderRoleRefs(baseline, 0, $"第 {round + 1} 轮关页后引用回到开页前");
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            if (sample)
                WritePerfReport("order-role-rounds-perf", report);
        }
    }

    /// <summary>横滑到末端再回到最前，每一步后借出份数 = 基线 + 场景里的角色节点数。</summary>
    private static IEnumerator SwipeOrdersThereAndBack(string what, Dictionary<string, int> baseline)
    {
        var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
        foreach (float position in new[] { 1f, 0f })
        {
            scroll.horizontalNormalizedPosition = position;
            for (int frame = 0; frame < 10; frame++)
                yield return null;
            yield return WaitForIdle();
            var cards = OrderCards();
            // 角色异步加载：借出骨骼数据和建节点不一定在同一帧。
            yield return WaitFor(() => baseline.Keys.Sum(SkeletonDataRefs) == baseline.Values.Sum() + SceneOrderRoles().Length,
                $"{what}：横滑到 {position} 后引用 = 角色节点数", 5);
            Assert.That(SceneOrderRoles().Length, Is.LessThanOrEqualTo(cards.Length), $"{what}：角色节点不多于订单卡");
        }
    }

    /// <summary>
    /// 视口里至少有一张订单卡，且都显示了角色；每张显示了角色的订单卡（含滚出视口后保留的），角色都是当天这一单在订单表里的
    /// 角色（受控订单按测试映射）。角色异步加载，刚重建的卡先用 <see cref="WaitForVisibleOrderRoles"/> 等。
    /// </summary>
    internal static void AssertOrderRoleIdentity(IMergeBoardSession session, string what)
    {
        var visible = OrderCards().Where(card => OrderCardVisible(card.gameObject)).ToArray();
        Assert.That(visible, Is.Not.Empty, $"{what}视口里有订单卡");
        Assert.That(visible.Where(card => CardRole(card.gameObject) == null).Select(card => card.name), Is.Empty,
            $"{what}视口内的订单卡都显示角色");
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        foreach (var card in OrderCards())
        {
            var graphic = CardRole(card.gameObject);
            if (graphic == null)
                continue;
            int orderId = orderIds[int.Parse(card.name.Substring("MergeOrder".Length))];
            Assert.That(graphic.skeletonDataAsset.name, Is.EqualTo(RoleOf(orderId).SkeletonData), $"{what}订单 {orderId} 的角色");
        }
    }

    /// <summary>场景里有订单角色，且都在循环待机，没有残留的反馈。</summary>
    internal static void AssertNoRoleFeedbackLeft(string what)
    {
        var roles = SceneOrderRoles();
        Assert.That(roles, Is.Not.Empty, $"{what}场景里有订单角色");
        foreach (var graphic in roles)
            Assert.That(OrderRoleTrack(graphic).Loop, Is.True, $"{what}角色 {graphic.name} 在循环待机，没有残留的反馈");
    }

    /// <summary>等视口内的订单卡（至少一张）都显示角色。</summary>
    internal static IEnumerator WaitForVisibleOrderRoles(string what) => WaitFor(() =>
    {
        var visible = OrderCards().Where(card => OrderCardVisible(card.gameObject)).ToArray();
        return visible.Length > 0 && visible.All(card => CardRole(card.gameObject) != null);
    }, $"{what}视口内的订单卡显示角色");

    /// <summary>订单卡的卡面与订单栏视口在屏幕上有重叠。</summary>
    internal static bool OrderCardVisible(GameObject card) =>
        OrderBounds(Find(card, "m_rectCard")).Overlaps(OrderBounds(Find("m_rectOrderScroll").GetComponent<ScrollRect>().viewport.gameObject));

    /// <summary>帧耗与内存取样报告，首行记下运行环境。</summary>
    private static List<string> PerfReport() => new()
    {
        $"time={DateTime.Now:yyyy-MM-dd HH:mm:ss} unity={Application.unityVersion} screen={Screen.width}x{Screen.height} " +
        $"targetFrameRate={Application.targetFrameRate} vSync={QualitySettings.vSyncCount} runInBackground={Application.runInBackground}"
    };

    /// <summary>取样报告逐行写日志；截图目录存在时另存为 <c>{name}-时分秒.txt</c>。</summary>
    private static void WritePerfReport(string name, List<string> report)
    {
        foreach (string line in report)
            Debug.Log($"[OrderRolePerf] {line}");
        if (Directory.Exists(SCREENSHOT_DIRECTORY))
            File.WriteAllLines($"{SCREENSHOT_DIRECTORY}/{name}-{DateTime.Now:HHmmss}.txt", report);
    }

    /// <summary>订单 ID 的角色配置：受控订单按测试映射，正式订单查订单表的 SpineResId。</summary>
    private static MergeOrderRoleConfig RoleOf(int orderId) =>
        ControlledOrderRole(orderId) ?? TbMergeOrderRoleConfig.DataMap[TbMergeOrderConfig.DataMap[orderId].SpineResId];

    /// <summary>
    /// 换到第 2 天后读回第 1 天的存档：订单栏按天整批重建，第 1 天订单卡在读档的这次重算里同步建好并请求角色，
    /// 资源模块至少下一帧才交回骨骼数据。<paramref name="whileLoading"/> 紧接着在同一帧里执行，这时角色一定还在加载。
    /// </summary>
    private static IEnumerator RestoreDayOneWhileItsRoleLoads(IMergeBoardSession session, Action whileLoading)
    {
        yield return CompleteDayAndClaim(session, "order-role-load");
        yield return WaitForIdle();
        Assert.That(session.State.Day, Is.EqualTo(2), "进入第 2 天");
        ((OfflineMergeBoardSession)session).Load();
        Assert.That(session.State.Day, Is.EqualTo(1), "读回第 1 天");
        whileLoading();
        yield return null;
    }

    private static void Put(IMergeBoardSession session, int pieceId) =>
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, pieceId, 0), out var put) &&
            put == MergeRejection.None, Is.True, $"GM 摆一枚 {pieceId}");

    /// <summary>卖掉（不能卖就删掉）棋盘上一枚 <paramref name="pieceId"/>。</summary>
    private static void Remove(IMergeBoardSession session, int pieceId)
    {
        int cell = session.State.Cells.ToList().IndexOf(pieceId);
        Assert.That(cell, Is.GreaterThanOrEqualTo(0), $"棋盘上有 {pieceId}");
        bool removed = session.TrySubmit(MergeCommand.Sell(cell), out var sold) && sold == MergeRejection.None ||
            session.TrySubmit(MergeCommand.Delete(cell), out var deleted) && deleted == MergeRejection.None;
        Assert.That(removed, Is.True, $"拿走格 {cell} 的 {pieceId}");
    }

    /// <summary>盯住一张订单卡的角色：记下之后开始的每一段反馈（微笑），看当前第 0 轨是不是待机或反馈。</summary>
    private sealed class RoleWatch
    {
        public readonly SkeletonGraphic Graphic;
        public readonly MergeOrderRoleConfig Role;
        public readonly List<Spine.TrackEntry> Smiles = new();

        public RoleWatch(GameObject card, MergeOrderRoleConfig role)
        {
            Graphic = CardRole(card);
            Role = role;
            Assert.That(Graphic.skeletonDataAsset.name, Is.EqualTo(role.SkeletonData), $"{card.name} 的角色");
            OrderRoleState(Graphic).Start += entry =>
            {
                if (entry.Animation.Name == role.FeedbackAnimation)
                    Smiles.Add(entry);
            };
        }

        public int Count => Smiles.Count;
        public bool Smiling => OrderRoleTrack(Graphic).Animation.Name == Role.FeedbackAnimation;
        public bool Idle => OrderRoleTrack(Graphic) is { Loop: true } track && track.Animation.Name == Role.IdleAnimation;
    }
}
