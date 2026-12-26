using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 订单卡上的顾客角色（#315）：按订单 ID 显示来源角色并循环待机，只为进入视口的卡加载，移位与刷新不重建，
/// 配置切换生效，坏配置不挡交互，关页时晚到的加载结果归还。凑齐与交付的反馈见 #316。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int PERF_WARMUP_FRAMES = 60;
    private const int PERF_SAMPLE_FRAMES = 300;
    private const int PERF_REOPEN_ROUNDS = 3;

    // 受控订单的角色映射（夹具级 SetUp / TearDown）在 OfflineMergeBoardTests.cs。

    [UnityTest]
    public IEnumerator OrderHeartRewardShowsOnlyOnScheduleDays() => Run(OrderHeartRewardSteps());

    private static IEnumerator OrderHeartRewardSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"order-heart-{Guid.NewGuid():N}");
        try
        {
            var scheduled = new OfflineMergeBoardSession(slot);
            var ordinary = new OfflineMergeBoardSession(slot,
                MergeRules.FromTables(ControlledTables(scheduled.Rules, "order-heart-ordinary")));
            yield return CheckDay(scheduled, true);
            yield return CheckDay(ordinary, false);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }

        static IEnumerator CheckDay(IMergeBoardSession session, bool showHeart)
        {
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            var cards = OrderCards();
            Assert.That(cards, Is.Not.Empty);
            foreach (var card in cards)
            {
                var badge = Find(card.gameObject, "m_goOrderHeartReward");
                Assert.That(badge.activeInHierarchy, Is.EqualTo(showHeart), card.name);
                if (!showHeart)
                    continue;
                Assert.That(Find(badge, "OrderHeartAmount").GetComponent<Text>().text, Is.EqualTo("+1"));
                Assert.That(Find(badge, "OrderHeartIcon").GetComponent<Image>().sprite.name, Is.EqualTo("StarDiary_Heart"));
                Assert.That(badge.GetComponentsInChildren<Graphic>().Any(graphic => graphic.raycastTarget), Is.False);
                // 心形条与金币条同款，排在奖励列表最后，屏幕位置在金币条下方。
                Assert.That(badge.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyOrderRewardBar"), "心形条底是奖励条");
                var coin = OrderBounds(Find(card.gameObject, "m_itemReward0"));
                var heart = OrderBounds(badge);
                Assert.That(Find(card.gameObject, "m_itemReward0").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyOrderRewardBar"), "金币条底是奖励条");
                Assert.That(heart.center.y, Is.LessThan(coin.center.y - coin.height / 2), $"心形条 {RectText(heart)} 在金币条 {RectText(coin)} 下方");
                Assert.That(heart.center.x, Is.EqualTo(coin.center.x).Within(2f), "心形条与金币条左右对齐");
            }
            if (showHeart && Shooting)
                yield return CaptureSettled("star-diary-order-heart-badge");
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭当前经营日棋盘");
        }
    }

    /// <summary>
    /// 首日认单：正式配置开局，1001、1002、1003 显示来源角色 01、02、03 的待机循环。只有进入视口的订单卡加载角色，
    /// 模板、仓入口和进度卡没有角色，资源借出份数等于可见卡数（不预载 13 套）；滚到末单后末单才加载。
    /// 仓入口出现使卡片移位、订单栏重算时角色节点和待机轨道不变，待机继续推进。角色不接射线，按住角色仍能横滑。
    /// 关页后引用回到开页前。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderCardsShowTheirSourceRolesOnDayOne() => Run(OrderCardsShowTheirSourceRolesOnDayOneSteps());

    private static IEnumerator OrderCardsShowTheirSourceRolesOnDayOneSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var baseline = OrderRoleRefs();
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            var orderIds = session.Rules.Days[0].OrderIds;
            // spec #312「投放基准」：首日 1001、1002、1003 对应角色 1、2、3。
            Assert.That(orderIds, Is.EqualTo(new[] { 1001, 1002, 1003 }), "首日三单");
            Assert.That(orderIds.Select(id => TbMergeOrderConfig.DataMap[id].SpineResId), Is.EqualTo(new[] { 1, 2, 3 }),
                "首日三单的来源角色");
            var expected = orderIds.Select(RoleOf).ToArray();
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();

            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            var cards = orderIds.Select((_, i) => Find($"MergeOrder{i}")).ToArray();
            var visible = cards.Select(OrderCardVisible).ToArray();
            Assert.That(visible[0], Is.True, "首单在视口内");
            // 短屏（1080×1920）订单栏等比缩小，首日三单都露出一部分；其余尺寸末单在视口外，用来核对按视口加载。
            bool lastHidden = !visible.Last();
            Debug.Log($"[OrderRoleCard] screen={Screen.width}x{Screen.height} visible={string.Join(",", visible)}");
            yield return WaitFor(() => cards.Where((_, i) => visible[i]).All(card => CardRole(card) != null), "视口内的订单卡显示角色");
            for (int i = 0; i < cards.Length; i++)
            {
                if (visible[i])
                    AssertIdleRole(cards[i], expected[i], $"订单 {orderIds[i]}");
                else
                    Assert.That(CardRole(cards[i]), Is.Null, $"订单 {orderIds[i]} 未进入视口，不加载角色");
            }
            Assert.That(CardRolesIn(Find("MergeProgressCard")), Is.Empty, "进度卡没有角色");
            Assert.That(CardRolesIn(Find("m_itemOrderBarCell", active: false)), Is.Empty, "订单栏单元模板没有角色");
            Assert.That(SceneOrderRoles(), Has.Length.EqualTo(visible.Count(shown => shown)), "场景里只有视口内订单卡的角色");
            AssertOrderRoleRefs(baseline, visible.Count(shown => shown), "只借出视口内订单卡的骨骼数据，不预载");
            if (lastHidden)
                Assert.That(SkeletonDataRefs(expected.Last().SkeletonData), Is.EqualTo(baseline[expected.Last().SkeletonData]),
                    "末单角色未加载");
            yield return CaptureSettled("order-role-day1-first");

            // 英文界面下角色与卡片关系不变。
            var first = CardRole(cards[0]);
            var language = GameModule.LocalizationModule.CurrentLanguage;
            try
            {
                GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
                yield return null;
                Assert.That(CardRole(cards[0]), Is.SameAs(first), "切换语言不重建角色");
                yield return CaptureSettled("order-role-day1-en");
            }
            finally
            {
                GameModule.LocalizationModule.SetLanguage(language);
            }

            // 角色所有绘制节点不接射线；按在角色身上命中的仍是订单栏的横滑。
            Assert.That(Find(cards[0], "m_imgRole").GetComponentsInChildren<Graphic>(true).Where(graphic => graphic.raycastTarget),
                Is.Empty, "角色挂点下的绘制节点都不接射线");
            var camera = first.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var body = RectTransformUtility.WorldToScreenPoint(camera, first.rectTransform.TransformPoint(new Vector3(0, 150)));
            var hit = RaycastTop(body);
            Assert.That(hit.transform.IsChildOf(Find(cards[0], "m_imgRole").transform), Is.False, "角色不挡射线");
            Assert.That(ExecuteEvents.GetEventHandler<IDragHandler>(hit), Is.SameAs(scroll.gameObject), "按在角色上可以横滑订单栏");

            // 仓入口出现：订单卡右移、订单栏重算，已加载的角色原样保留，待机不重启。
            var track = OrderRoleTrack(first);
            float time = track.TrackTime;
            Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(session.Rules.Orders[orderIds[0]].Requirements[0].PieceId),
                out var stored) && stored == MergeRejection.None, Is.True, "GM 往临时奖励仓放一枚棋子");
            yield return WaitForPresentation(session);
            yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
            yield return WaitForIdle();
            Assert.That(CardRole(cards[0]), Is.SameAs(first), "卡片移位后仍是同一个角色节点");
            Assert.That(OrderRoleTrack(first), Is.SameAs(track), "订单栏重算不重启待机");
            Assert.That(track.TrackTime, Is.GreaterThan(time), "待机继续推进");

            // 滚到末端：末单进入视口后才加载自己的角色。
            scroll.horizontalNormalizedPosition = 1;
            yield return WaitFor(() => CardRole(cards.Last()) != null, "滚入视口的末单显示角色");
            AssertIdleRole(cards.Last(), expected.Last(), $"订单 {orderIds.Last()}");
            yield return CaptureSettled("order-role-day1-last");

            int shown = SceneOrderRoles().Length;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            Assert.That(shown, Is.EqualTo(cards.Length), "关页前三单都显示了角色");
            Assert.That(SceneOrderRoles(), Is.Empty, "关页后角色节点全部销毁");
            AssertOrderRoleRefs(baseline, 0, "关页后骨骼数据引用回到开页前");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 同一受控订单先后用两套合法配置：第二套换成角色 02 的骨骼并互换待机与反馈动作。重开棋盘页后，订单卡用的骨骼、
    /// 第 0 轨动作和循环标志都随配置变化；正式订单表与角色表不变。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderCardRoleFollowsItsConfiguration() => Run(OnOrderRulesBoard(OrderCardRoleFollowsItsConfigurationSteps));

    private static IEnumerator OrderCardRoleFollowsItsConfigurationSteps(IMergeBoardSession session)
    {
        string Production() => string.Join(";", TbMergeOrderRoleConfig.DataList.Select(role =>
            $"{role.Id},{role.SkeletonData},{role.IdleAnimation},{role.FeedbackAnimation}"));
        string production = Production();
        var configurations = new[]
        {
            new MergeOrderRoleConfig { Id = 9001, SkeletonData = "ani_role_1_SkeletonData", IdleAnimation = "daiji", FeedbackAnimation = "xiao" },
            new MergeOrderRoleConfig { Id = 9002, SkeletonData = "ani_role_2_SkeletonData", IdleAnimation = "xiao", FeedbackAnimation = "daiji" }
        };
        foreach (var role in configurations)
        {
            using var scope = MergeOrderRoleConfigMgr.OverrideForTests(id => TbMergeOrderConfig.ContainsKey(id) ? null : role);
            yield return ReopenBoard(session);
            var card = Find("MergeOrder0");
            yield return WaitFor(() => CardRole(card) != null, $"订单卡显示配置 {role.Id} 的角色");
            AssertIdleRole(card, role, $"配置 {role.Id}");
            Assert.That(CardRole(card).name, Is.EqualTo($"OrderRole{role.Id}"));
            yield return CaptureSettled($"order-role-config-{role.Id}");
        }
        Assert.That(Production(), Is.EqualTo(production), "正式角色表不变");
    }

    /// <summary>
    /// 坏配置：受控订单 Big 的角色缺待机动作，Small 查不到任何角色。两张卡都不显示角色、不占骨骼数据引用，
    /// 日志写明订单、角色与失败字段；Big 的需求仍能打开详情，凑齐后仍能交付。
    /// </summary>
    [UnityTest]
    public IEnumerator BrokenOrderRolesLeaveTheCardsUsable() =>
        Run(OnOrderRulesBoard((session, config) => BrokenOrderRolesLeaveTheCardsUsableSteps(session, config.Big, config.Small)));

    private static IEnumerator BrokenOrderRolesLeaveTheCardsUsableSteps(IMergeBoardSession session, MergeOrder big, MergeOrder small)
    {
        var broken = new MergeOrderRoleConfig
        {
            Id = 9003, SkeletonData = "ani_role_1_SkeletonData", IdleAnimation = "idle_missing", FeedbackAnimation = "xiao"
        };
        using var scope = MergeOrderRoleConfigMgr.OverrideForTests(id => id == big.Id ? broken : null);
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        var baseline = OrderRoleRefs();
        // 每张卡一条错误，写明订单、角色与失败项。
        LogAssert.Expect(LogType.Error, new Regex($"订单 {small.Id} 不在订单表（TbMergeOrderConfig）"));
        LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(
            $"订单 {big.Id}：订单角色 9003 的 IdleAnimation=\"idle_missing\"：ani_role_1_SkeletonData 没有这个动作")));
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
        yield return WaitForIdle();
        yield return WaitRealSeconds(1);
        var card = Find("MergeOrder0");
        Assert.That(CardRole(card), Is.Null, "缺动作的角色不显示");
        Assert.That(CardRole(Find("MergeOrder1")), Is.Null, "查不到角色的订单不显示角色");
        AssertOrderRoleRefs(baseline, 0, "失败的加载归还骨骼数据");

        yield return ClickDetailButton(Find(OrderSlots(card, "m_itemRequirement")[0], "m_btnIcon"));
        yield return WaitFor(() => DetailShown() && !DetailAnimating(), "点需求打开详情");
        Assert.That(Shown("m_textDetailName"), Is.EqualTo(PieceName(big.Requirements[0].PieceId)));
        yield return CloseDetailOnce();
        yield return WaitDetailClosed("关闭需求详情");

        PutOrderPieces(session, big);
        yield return WaitForPresentation(session);
        yield return WaitForIdle();
        yield return ClickDetailButton(Find(card, "m_btnDeliver"));
        Assert.That(session.State.OrderDone[0], Is.True, "没有角色的订单卡照常交付");
        yield return WaitForPresentation(session);
    }

    /// <summary>
    /// 旧请求晚到：订单卡刚建好、角色还在加载时关页，晚到的结果不挂到任何节点并归还引用；随后重开，新卡只显示自己的角色。
    /// </summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardWhileRolesLoadReturnsThem() => Run(ClosingTheBoardWhileRolesLoadReturnsThemSteps());

    private static IEnumerator ClosingTheBoardWhileRolesLoadReturnsThemSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var baseline = OrderRoleRefs();
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return WaitFor(() => Exists("MergeOrder0"), "订单卡建好");
            Assert.That(CardRole(Find("MergeOrder0")), Is.Null, "关页时角色还在加载");
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            yield return WaitRealSeconds(1);
            Assert.That(SceneOrderRoles(), Is.Empty, "晚到的角色不挂到任何节点");
            AssertOrderRoleRefs(baseline, 0, "晚到的加载结果归还引用");

            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            var card = Find("MergeOrder0");
            yield return WaitFor(() => CardRole(card) != null, "重开后首单显示角色");
            var role = RoleOf(session.Rules.Days[0].OrderIds[0]);
            AssertIdleRole(card, role, "重开后的首单");
            Assert.That(SceneOrderRoles().Count(graphic => graphic.skeletonDataAsset.name == role.SkeletonData), Is.EqualTo(1),
                "首单角色只有一份");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 骨骼数据还在读时切后台、恢复快照、关页、换天：晚到的结果只给还在的卡用，其余归还；从订单卡出现到角色出现，
    /// 每一帧要么没有角色，要么是自己的角色，出现后不再变空。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderCardsWaitForTheirOwnRoles() => Run(OnOrderRulesBoard(OrderCardsWaitForTheirOwnRolesSteps));

    private static IEnumerator OrderCardsWaitForTheirOwnRolesSteps(IMergeBoardSession session)
    {
        yield return WaitForVisibleOrderRoles("开局");
        yield return CloseBoard();
        using var fallbacks = new RoleFallbacks();
        var baseline = OrderRoleRefs();
        foreach (var (what, interrupt) in Interruptions(session).Append(("关页", null)))
        {
            ForgetOrderRoles();
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return WaitFor(() => Exists("MergeOrder0"), $"{what}：订单卡建好");
            // 资源两三帧就到，之后在读骨骼数据。
            yield return WatchOrderRoles(session, what, 4);
            Assert.That(OrderCards().Any(card => OrderCardVisible(card.gameObject) && CardRole(card.gameObject) == null), Is.True, $"{what}：还有角色没读完");
            if (interrupt != null)
            {
                interrupt();
                yield return WatchOrderRoles(session, what);
            }
            yield return CloseBoard();
            yield return WaitFor(() => baseline.Keys.Sum(SkeletonDataRefs) == baseline.Values.Sum(), $"{what}：引用都归还");
            Assert.That(SceneOrderRoles(), Is.Empty, $"{what}：关页后没有角色");
        }

        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
        yield return FastClaimAndOpenNewDay(session);
        Assert.That(SceneOrderRoles(), Is.Empty, "前一天的角色都收走了");
        ForgetOrderRoles();
        yield return WaitFor(() => OrderCards().Length > 0, "新一天的订单卡建好", 10);
        yield return WatchOrderRoles(session, "换天");
        yield return WaitForIdle();
        yield return AssertNewDayRoles(session, "换天后");
        Assert.That(fallbacks.Count, Is.Zero, "都在工作线程解析，没有退回主线程");

        static IEnumerator CloseBoard()
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        }
    }

    // 逐帧看到视口内的订单卡都有角色为止，最多看 frames 帧。
    private static IEnumerator WatchOrderRoles(IMergeBoardSession session, string what, int frames = int.MaxValue)
    {
        var orderIds = session.Rules.Days[session.State.Day - 1].OrderIds;
        var seen = new HashSet<string>();
        for (float deadline = Time.realtimeSinceStartup + 10; frames > 0; frames--)
        {
            Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), $"{what}：角色出现");
            var cards = OrderCards();
            foreach (var card in cards)
            {
                var graphic = CardRole(card.gameObject);
                int orderId = orderIds[int.Parse(card.name.Substring("MergeOrder".Length))];
                if (graphic == null)
                    Assert.That(seen, Has.No.Member(card.name), $"{what}：订单 {orderId} 的角色出现后不变空");
                else
                    Assert.That(graphic.skeletonDataAsset.name, Is.EqualTo(RoleOf(orderId).SkeletonData), $"{what}：订单 {orderId} 只露出自己的角色");
                if (graphic != null)
                    seen.Add(card.name);
            }
            if (cards.Length > 0 && cards.Where(card => OrderCardVisible(card.gameObject)).All(card => seen.Contains(card.name)))
                yield break;
            yield return null;
        }
    }

    /// <summary>让订单角色的骨骼数据回到没读过的样子；场景里不能有角色在用。</summary>
    private static void ForgetOrderRoles()
    {
        foreach (var asset in Resources.FindObjectsOfTypeAll<SkeletonDataAsset>().Where(asset => asset.name.StartsWith("ani_role_")))
            asset.Clear();
    }

    /// <summary>
    /// 帧耗与内存取样（不做断言，供前后对比）：正式配置首日开局，打开 GM 离线棋盘页、等空闲后取 300 帧，
    /// 再关开 3 次后同样取样。结果写进截图目录的 <c>order-role-perf-*.txt</c>，并附同一局面的截图。
    /// </summary>
    [UnityTest, Explicit("取帧耗与内存样本，手动运行")]
    public IEnumerator OrderBarFrameCostOnDayOne() => Run(OrderBarFrameCostOnDayOneSteps());

    private static IEnumerator OrderBarFrameCostOnDayOneSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var report = PerfReport();
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            for (int round = 0; round <= PERF_REOPEN_ROUNDS; round++)
            {
                GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                yield return OpenBoard(session);
                yield return WaitForIdle();
                if (round == 0 || round == PERF_REOPEN_ROUNDS)
                {
                    if (round == 0)
                        yield return CaptureSettled("order-role-perf-day1");
                    yield return SampleFrames(round == 0 ? "first-open" : $"after-{PERF_REOPEN_ROUNDS}-reopens", report);
                }
                GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
                yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            WritePerfReport("order-role-perf", report);
        }
    }

    /// <summary>预热后按真实时间取帧耗（平均、P95、最大），再取内存（全部已分配、Mono 已用）与场景里的角色节点数。</summary>
    private static IEnumerator SampleFrames(string label, List<string> report)
    {
        for (int i = 0; i < PERF_WARMUP_FRAMES; i++)
            yield return null;
        var frames = new float[PERF_SAMPLE_FRAMES];
        for (int i = 0; i < frames.Length; i++)
        {
            yield return null;
            frames[i] = Time.unscaledDeltaTime * 1000f;
        }
        var sorted = frames.OrderBy(ms => ms).ToArray();
        GC.Collect();
        yield return null;
        report.Add($"{label}: frames={frames.Length} avgMs={frames.Average():0.00} p95Ms={sorted[(int)(sorted.Length * 0.95f)]:0.00} " +
            $"maxMs={sorted[^1]:0.00} allocatedMB={Profiler.GetTotalAllocatedMemoryLong() / 1048576f:0.0} " +
            $"reservedMB={Profiler.GetTotalReservedMemoryLong() / 1048576f:0.0} monoUsedMB={Profiler.GetMonoUsedSizeLong() / 1048576f:0.0} " +
            $"orderRoles={SceneOrderRoles().Length}");
    }

    private static IEnumerator ReopenBoard(IMergeBoardSession session)
    {
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session, "重新打开棋盘页");
    }

    /// <summary>订单卡角色挂点下的角色节点；还没加载或没有角色时为空。</summary>
    internal static SkeletonGraphic CardRole(GameObject card) => CardRolesIn(Find(card, "m_imgRole")).SingleOrDefault();

    private static SkeletonGraphic[] CardRolesIn(GameObject root) => root.GetComponentsInChildren<SkeletonGraphic>(true);

    /// <summary>场景里所有订单角色节点（骨骼数据名以 ani_role_ 开头）。</summary>
    internal static SkeletonGraphic[] SceneOrderRoles() => UnityEngine.Object.FindObjectsByType<SkeletonGraphic>(FindObjectsSortMode.None)
        .Where(graphic => graphic.skeletonDataAsset != null && graphic.skeletonDataAsset.name.StartsWith("ani_role_")).ToArray();

    private static Dictionary<string, int> OrderRoleRefs() =>
        TbMergeOrderRoleConfig.DataList.Select(role => role.SkeletonData).Distinct().ToDictionary(location => location, SkeletonDataRefs);

    /// <summary>全部角色骨骼数据的借出份数合计比 <paramref name="baseline"/> 多 <paramref name="extra"/>。</summary>
    private static void AssertOrderRoleRefs(Dictionary<string, int> baseline, int extra, string message) =>
        Assert.That(baseline.Keys.Sum(SkeletonDataRefs), Is.EqualTo(baseline.Values.Sum() + extra), message);

    /// <summary>订单卡显示 <paramref name="role"/> 的骨骼，第 0 轨循环播待机动作。</summary>
    private static void AssertIdleRole(GameObject card, MergeOrderRoleConfig role, string what)
    {
        var graphic = CardRole(card);
        Assert.That(graphic, Is.Not.Null, $"{what} 显示角色");
        Assert.That(graphic.skeletonDataAsset.name, Is.EqualTo(role.SkeletonData), $"{what} 的骨骼数据");
        Assert.That(graphic.raycastTarget, Is.False, $"{what} 的角色不接射线");
        var track = OrderRoleTrack(graphic);
        Assert.That(track.Animation.Name, Is.EqualTo(role.IdleAnimation), $"{what} 第 0 轨是待机");
        Assert.That(track.Loop, Is.True, $"{what} 待机循环");
    }
}
