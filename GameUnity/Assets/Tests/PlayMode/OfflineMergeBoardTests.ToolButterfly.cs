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
/// 蝴蝶发夹的完整表现（#612）：材料何时换新、订单卡何时加数量和亮起、订单栏怎么滑、信息栏分步说明、关页后的残留。
/// 时刻取自 spec #607 的时长表，排期由 GameClientTests 的 ToolShow* 覆盖；画面与策划版的对照看录像。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 命中后多久星光到达订单卡。
    private const float BUTTERFLY_RECEIPT = 0.52f;
    // 补间不会比时钟快；慢一帧加这么多余量后，应该发生的都已发生。
    private const float BUTTERFLY_SLACK = 0.15f;
    // 露在最前面的订单要两件 304，屏幕外的那张要一件 305；中间两张盘上没有材料。
    private const int BUTTERFLY_NEAR = 30052, BUTTERFLY_FAR = 30053;

    /// <summary>
    /// 双蝶补三件，一件给屏幕外的订单、两件给露在最前面的订单。每件命中前格子上还是原来的材料，命中后换新；星光到达后订单卡才加 1，
    /// 全部到达才亮起。途中亮起的卡不放大、按钮不跳，没露出来的不播光效；整段结束后两张都滑到最前，抖一下、角色再笑一次，不重播光效。
    /// 提示音跟着光效走，各响一声。信息栏按步换说明，播完恢复。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayLightsTheOrderWhenTheStarArrives()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-orders", ButterflyOrderRules, (session, _) => LightOrders(session));
        }
    }

    private static MergeRules ButterflyOrderRules(MergeRules production)
    {
        var tables = ControlledTables(production, "butterfly-orders");
        ArrangeCells(production, tables, index =>
        {
            int piece = index is MergeToolSampleData.Source or MergeToolSampleData.Target ? MergeToolSampleData.Butterfly
                : MergeToolSampleData.ButterflyBoard[index];
            return (piece, piece == 0 ? CellState.Empty : CellState.Normal);
        });
        ArrangeSampleDay(tables, new[] { (BUTTERFLY_NEAR, 304, 2), (30051, 1203, 1), (30054, 1204, 1), (BUTTERFLY_FAR, 305, 1) }
            .Select(order => new MergeOrder(order.Item1, new[] { new PieceCount(order.Item2, order.Item3) }, Array.Empty<RewardEntry>())).ToArray());
        return MergeRules.FromTables(tables);
    }

    /// <summary>双蝶刚播完、屏幕外的订单还没滑到最前就切后台：没到点的提示音取消，不多响。</summary>
    [UnityTest]
    public IEnumerator ToolPlayPausingCancelsTheLateOrderChime()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-orders", ButterflyOrderRules, (session, _) => PauseBeforeTheChime(session));
        }
    }

    private static IEnumerator PauseBeforeTheChime(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForWarm();
        using var log = new FeedbackLog();
        var far = Find(Find("MergeOrder3"), "m_rectCard").transform;
        Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "双蝶");
        yield return WaitFor(() => board.Idle && DG.Tweening.DOTween.IsTweening(far), "双蝶播完，屏幕外的订单等着到位");
        Assert.That(OrderChimes(log), Is.EqualTo(1), "只有露出来的那张响过");
        SimulatePause(true);
        SimulatePause(false);
        yield return Linger(1);
        Assert.That(OrderChimes(log), Is.EqualTo(1), "切后台不多响");
    }

    private static int OrderChimes(FeedbackLog log) => log.AllSounds.Count(sound => sound.SoundId == 1100398);

    private static IEnumerator LightOrders(IMergeBoardSession session)
    {
        var board = IntroBoard();
        yield return WaitForWarm();
        using var log = new FeedbackLog();
        var before = session.State.Cells.ToArray();
        GameObject near = Find("MergeOrder0"), far = Find("MergeOrder3");
        Assert.That(OrderCardVisible(near) && !OrderCardVisible(far), Is.True, "一张露在最前面，一张在屏幕外");
        MergeEvent[] events = null;
        board.StageSource = commit =>
        {
            events = commit.Events;
            return null;
        };
        Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "双蝶");
        var fills = events.Where(item => item.Kind == MergeEventKind.ButterflyFilled).ToArray();
        Assert.That(fills.Select(fill => (fill.FilledOrderId, fill.Piece)),
            Is.EqualTo(new[] { (BUTTERFLY_FAR, 305), (BUTTERFLY_NEAR, 304), (BUTTERFLY_NEAR, 304) }), "补的三件");
        var hits = new[] { 2.12f, 2.345f, 2.57f };
        var notes = new[] { (0f, G.R(51000871, 3)), (1.22f, G.R(51000875, 3)), (3.13f, G.R(51000879, G.R(51000880), 3)) };

        float start = Time.time;
        var nearLight = new LightWatch(near);
        var farLight = new LightWatch(far);
        var nearRole = new RoleWatch(near, RoleOf(BUTTERFLY_NEAR));
        while (!board.Idle)
        {
            float age = Time.time - start;
            Assert.That(age, Is.LessThan(3.8f + 3), "在期限内播完");
            string when = $"第 {age:0.00} 秒";
            for (int i = 0; i < fills.Length; i++)
            {
                int cell = fills[i].Source;
                if (Before(hits[i]))
                    Assert.That(DrawnAt(cell), Is.EqualTo(PieceIcon(before[cell])), $"{when}：第 {i + 1} 件命中前是原来的材料");
                else if (After(hits[i]) && age < 3.6f)
                    Assert.That(DrawnAt(cell), Is.EqualTo(PieceIcon(fills[i].Piece)), $"{when}：第 {i + 1} 件命中后换新");
            }
            float[] stars = hits.Select(hit => hit + BUTTERFLY_RECEIPT).ToArray();
            string count = EnabledGraphic<Text>(Find(OrderSlots(near, "m_itemRequirement")[0], "m_textCount")).text;
            if (Before(stars[1]))
                Assert.That(count, Is.EqualTo("0/2"), $"{when}：星光到达前不加数量");
            else if (After(stars[1]) && Before(stars[2]))
                Assert.That(count, Is.EqualTo("1/2"), $"{when}：到一颗加一件");
            else if (After(stars[2]))
                Assert.That(count, Is.EqualTo("2/2"), $"{when}：两颗都到");
            Lights(near, stars[2]);
            Lights(far, stars[0]);
            nearLight.Look();
            farLight.Look();
            Assert.That(farLight.Count, Is.Zero, $"{when}：没露出来的卡不播光效");
            Assert.That(OrderChimes(log), Is.EqualTo(nearLight.Count), $"{when}：提示音和露出来那张的光效一起");
            foreach (var (from, text) in notes.Reverse())
            {
                // 补间逐帧累加时间，和时钟相减有舍入误差，正好落在切换点的那一帧可能先换字。
                if (Before(from - Time.deltaTime))
                    continue;
                if (!After(from))
                    break;
                Assert.That(Shown("m_textGuideNote"), Is.EqualTo(text), $"{when}：信息栏");
                break;
            }
            yield return null;

            bool Before(float time) => age < time;
            bool After(float time) => age > time + BUTTERFLY_SLACK + Time.deltaTime;

            void Lights(GameObject card, float at)
            {
                var button = Find(card, "m_btnDeliver");
                if (Before(at))
                    Assert.That(button.activeSelf, Is.False, $"{when}：{card.name} 星光到齐前不亮");
                else if (After(at))
                    Assert.That(button.activeSelf, Is.True, $"{when}：{card.name} 亮起");
                Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one), $"{when}：{card.name} 的按钮不跳");
                Assert.That(Find(card, "m_rectCard").transform.localScale, Is.EqualTo(Vector3.one), $"{when}：{card.name} 不放大");
            }
        }
        Assert.That(nearLight.Count, Is.EqualTo(1), "露出来的卡亮起时播一次光效");
        Assert.That(nearRole.Count, Is.EqualTo(1), "露出来的卡亮起时笑一次");
        Assert.That(Exists("m_textGuideNote"), Is.False, "信息栏恢复");

        // 滑到最前之后才抖、才笑，没播过光效的才补上。
        var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
        var shaken = new HashSet<GameObject>();
        bool farSmiled = false;
        for (float end = Time.time + 2; Time.time < end || !farSmiled && Time.time < end + 5;)
        {
            nearLight.Look();
            farLight.Look();
            Assert.That(OrderChimes(log), Is.EqualTo(1 + farLight.Count), "屏幕外那张补播光效时才响第二声");
            bool arrived = Mathf.Abs(scroll.content.anchoredPosition.x) <= 1;
            foreach (var card in new[] { near, far })
            {
                if (Find(card, "m_rectCard").transform.localScale.y > 1.05f && shaken.Add(card))
                    Assert.That(arrived, Is.True, $"{card.name} 滑到位后才抖");
            }
            if (nearRole.Count > 1 || farLight.Count > 0)
                Assert.That(arrived, Is.True, "滑到位后才笑、才补光效");
            // 屏幕外的那张这时才加载角色，加载完就笑。
            var role = CardRole(far);
            farSmiled |= role != null && OrderRoleTrack(role).Animation.Name == RoleOf(BUTTERFLY_FAR).FeedbackAnimation;
            yield return null;
        }
        Assert.That(shaken, Is.EquivalentTo(new[] { near, far }), "途中亮起的卡都抖一下");
        Assert.That(nearRole.Count == 2 && farSmiled, Is.True, "角色都再笑一次");
        Assert.That((nearLight.Count, farLight.Count), Is.EqualTo((1, 1)), "没播过光效的补一次，播过的不重播");
        yield return WaitForIdle();
        AssertOrderBar(session);
    }

    /// <summary>数一张订单卡的可交付光效从头播了几次：每帧看粒子的播放时间，刚露出来或往回跳就是重新起播。</summary>
    private sealed class LightWatch
    {
        private readonly ParticleSystem m_glow;
        private float m_time = float.PositiveInfinity;

        public LightWatch(GameObject card) => m_glow = Find(card, "m_goOrderReadyGlow").GetComponentInChildren<ParticleSystem>(true);

        public int Count { get; private set; }

        public void Look()
        {
            float time = m_glow.gameObject.activeInHierarchy ? m_glow.time : float.PositiveInfinity;
            if (time < m_time)
                Count++;
            m_time = time;
        }
    }

    /// <summary>
    /// 途中亮起的卡刚滑回最前就点交付：抖动、微笑和补播的光效都不落到正在交付的卡上，照常交付。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayDeliversRightAfterTheShow()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-deliver", ButterflyOrderRules, (session, _) => Deliver(session));
        }

        static IEnumerator Deliver(IMergeBoardSession session)
        {
            var board = IntroBoard();
            var far = Find("MergeOrder3");
            var light = new LightWatch(far);
            Submit(session, MergeCommand.UseButterfly(MergeToolSampleData.Source, MergeToolSampleData.Target), "双蝶");
            yield return WaitFor(() => board.Idle, "播完解锁", 10);
            Submit(session, MergeCommand.DeliverOrder(BUTTERFLY_FAR), "交付");
            while (Exists("MergeOrder3"))
            {
                light.Look();
                Assert.That(light.Count, Is.Zero, "不补光效");
                yield return null;
            }
            yield return WaitForIdle();
        }
    }

    // 道具表现在这一格画的棋子，没有为空。
    private static string DrawnAt(int cell)
    {
        var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
        float reach = ScreenRect(Find($"MergeCell{cell}"), camera).width / 4;
        return IntroBoard().ToolShow.gameObject.GetComponentsInChildren<Image>()
            .Where(image => image.name.StartsWith("m_imgToolPiece") &&
                            Vector2.Distance(RectTransformUtility.WorldToScreenPoint(camera, image.transform.position), CellCenter(cell)) < reach)
            .Select(image => image.sprite.name).SingleOrDefault();
    }

    private static string PieceIcon(int piece) => TbMergePieceConfig.DataMap[piece].Icon;

    /// <summary>
    /// 双蝶要补的三张订单都没完整露出时，订单栏滑到最近的一张、让它完整露出；其中一张已经完整露出时，整段期间订单栏停在原处。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayShowsTheWholeTargetOrder()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-reveal", production => ButterflySampleRules(production, false), (session, _) => Reveal(session, false));
            yield return OnToolSampleBoard("butterfly-still", production => ButterflySampleRules(production, false), (session, _) => Reveal(session, true));
        }

        static IEnumerator Reveal(IMergeBoardSession session, bool shown)
        {
            var board = IntroBoard();
            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            // 样片里要补的是第 2、3、5 张（从 1 数）。
            var targets = new[] { 1, 2, 4 }.Select(index => Find($"MergeOrder{index}")).ToArray();
            if (shown)
            {
                // 第三、五张完整露出，第二张只露一截。
                var view = Screen(scroll.viewport.gameObject);
                float step = Screen(targets[1]).xMin - Screen(targets[0]).xMin;
                float shift = (Screen(targets[1]).xMin - view.xMin - step * 0.6f) / view.width * scroll.viewport.rect.width;
                scroll.content.anchoredPosition += Vector2.left * shift;
                yield return null;
            }
            Assert.That(targets.Count(Whole), Is.EqualTo(shown ? 2 : 0), "起播前完整露出的张数");
            float home = scroll.content.anchoredPosition.x;
            UseSampleButterfly(session, MergeToolSampleData.TwinButterflyEvents);
            for (float start = Time.time; !board.Idle; )
            {
                float age = Time.time - start;
                Assert.That(age, Is.LessThan(3.8f + 3), "在期限内播完");
                if (shown)
                    Assert.That(scroll.content.anchoredPosition.x, Is.EqualTo(home).Within(1e-3f), $"第 {age:0.00} 秒：订单栏停在原处");
                else if (age > 0.26f + BUTTERFLY_SLACK + Time.deltaTime)
                    Assert.That(Whole(targets[0]), Is.True,
                        $"第 {age:0.00} 秒：最近的一张 {Screen(targets[0])} 完整露出在 {Screen(scroll.viewport.gameObject)}");
                yield return null;
            }
            yield return WaitForIdle();
            AssertButterflyOrders(session, "播完后");

            bool Whole(GameObject card)
            {
                Rect view = Screen(scroll.viewport.gameObject), rect = Screen(card);
                return rect.xMin >= view.xMin - 1 && rect.xMax <= view.xMax + 1;
            }

            // 订单卡按托盘算，奖励条伸出托盘的一小截不算，与策划版相同。
            static Rect Screen(GameObject node) => ScreenRect(node, node.GetComponentInParent<GraphicRaycaster>().eventCamera);
        }
    }

    /// <summary>三档屏幕各播一次双蝶：压暗从屏幕顶铺到棋盘上沿、左右到边，目标订单卡完整露出；播完照常。</summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyFillsEveryScreen()
    {
        return Run(Screens());

        static IEnumerator Screens()
        {
            yield return LoadLogin();
            yield return OnEveryScreen("tool-butterfly-play", target =>
                OnPointerBoard(session => Play(session, target), (production, tables) => ArrangeButterflySample(production, tables, false)));
        }

        static IEnumerator Play(IMergeBoardSession session, RenderTexture target)
        {
            yield return WaitForWarm();
            UseSampleButterfly(session, MergeToolSampleData.TwinButterflyEvents);
            var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
            float start = Time.time;
            foreach (float at in new[] { 0.3f, 1.4f, 2.2f, 2.9f, 3.2f })
            {
                while (Time.time - start < at)
                    yield return null;
                Rect veil = ScreenRect(Find("m_imgToolVeil"), camera), board = ScreenRect(Find("m_gridBoard"), camera);
                Assert.That(veil.xMin <= 0 && veil.xMax >= target.width && veil.yMax >= target.height, Is.True, $"{target.name}：压暗 {veil} 铺到屏幕边");
                Assert.That(veil.yMin, Is.LessThan(board.yMax + board.width / 7), $"{target.name}：压暗 {veil} 接到棋盘 {board} 上沿");
                if (at > 1)
                {
                    var card = ScreenRect(Find("MergeOrder1"), camera);
                    Assert.That(card.xMin >= -1 && card.xMax <= target.width + 1, Is.True, $"{target.name}：订单卡 {card} 完整露出");
                }
                yield return CaptureTarget(target, FormattableString.Invariant($"{target.name}-{at:0.0}"));
            }
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return new WaitForSeconds(0.8f);
            yield return CaptureTarget(target, $"{target.name}-after");
        }
    }

    /// <summary>蝶加磁铁：合体后到起飞前，磁铁画在蝴蝶前面；飞起来以后在后面，播完还原。</summary>
    [UnityTest]
    public IEnumerator ToolPlayCarriesTheMagnetInFrontUntilTakeOff()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-carry", production => ButterflySampleRules(production, true), (session, _) => Carry(session));
        }

        static IEnumerator Carry(IMergeBoardSession session)
        {
            const float joined = 0.43f, takeOff = 0.72f;
            var board = IntroBoard();
            yield return WaitForWarm();
            UseSampleButterfly(session, MergeToolSampleData.ButterflyMagnetEvents);
            Transform tool = Find("m_rectToolMovers").transform, wings = Find("m_rectToolWings").transform;
            bool InFront() => tool.GetSiblingIndex() > wings.GetSiblingIndex();
            for (float start = Time.time; !board.Idle;)
            {
                float age = Time.time - start;
                if (age < joined || age > takeOff + BUTTERFLY_SLACK + Time.deltaTime)
                    Assert.That(InFront(), Is.False, $"第 {age:0.00} 秒：磁铁在蝴蝶后面");
                else if (age > joined + BUTTERFLY_SLACK + Time.deltaTime && age < takeOff)
                    Assert.That(InFront(), Is.True, $"第 {age:0.00} 秒：磁铁在蝴蝶前面");
                yield return null;
            }
            Assert.That(InFront(), Is.False, "播完还原");
        }
    }

    /// <summary>
    /// 蝶加磁铁的四件材料：每合一次，合进的格子就显示该步的结果、合掉的格子空着，下一步之前不变；第二轮合完和蝴蝶升级后整盘都对得上，
    /// 播完与逻辑状态一致。
    /// </summary>
    [UnityTest]
    public IEnumerator ToolPlayMergesFourThenLiftsOne()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            yield return OnToolSampleBoard("butterfly-four", production => ButterflySampleRules(production, true), (session, _) => Merge(session));
        }

        static IEnumerator Merge(IMergeBoardSession session)
        {
            // 照策划版：三次合成在 2.69、2.83、3.47 秒命中，第二轮 2.98 秒起飞；蝴蝶在 4.04 秒升级（spec #607 时长表）。
            var hits = new[] { 2.69f, 2.83f, 3.47f, 4.04f };
            const float second = 2.98f, slack = 2f / TOOL_SAMPLE_FPS;
            var board = IntroBoard();
            var steps = MergeToolSampleData.ButterflyMagnetEvents.Where(item => item.Kind is MergeEventKind.ToolMerged or MergeEventKind.ButterflyFilled).ToArray();
            // 每一步之后的整盘棋子，道具用掉后为空。
            var after = new List<int[]>();
            var cells = session.State.Cells.ToArray();
            cells[MergeToolSampleData.Source] = cells[MergeToolSampleData.Target] = 0;
            foreach (var step in steps)
            {
                cells = cells.ToArray();
                cells[step.Source] = 0;
                cells[step.Target] = step.Piece;
                after.Add(cells);
            }
            var seen = new HashSet<int>();
            // 每帧固定推进六十分之一秒，量到的时刻不受机器快慢影响。
            Time.captureFramerate = TOOL_SAMPLE_FPS;
            try
            {
                UseSampleButterfly(session, MergeToolSampleData.ButterflyMagnetEvents);
                for (float start = Time.time; !board.Idle;)
                {
                    float age = Time.time - start;
                    Assert.That(age, Is.LessThan(8), "在期限内播完");
                    string when = $"第 {age:0.00} 秒";
                    if (Within(hits[0], hits[1]))
                    {
                        seen.Add(0);
                        Assert.That(DrawnAt(steps[0].Target), Is.EqualTo(PieceIcon(steps[0].Piece)), $"{when}：第一对合成的结果");
                        Assert.That(DrawnAt(steps[0].Source) ?? IconName(steps[0].Source), Is.Null, $"{when}：第一对合掉的格子空着");
                    }
                    if (Within(hits[1], second))
                        Whole(1, when);
                    if (Within(hits[2], hits[3]))
                        Whole(2, when);
                    if (Within(hits[3], hits[3] + 0.9f))
                        Whole(3, when);
                    yield return null;

                    bool Within(float from, float to) => age > from + slack && age < to - slack;
                }
            }
            finally
            {
                Time.captureFramerate = 0;
            }
            Assert.That(seen, Is.EquivalentTo(new[] { 0, 1, 2, 3 }), "每一步都看到了");
            Assert.That(session.State.Cells, Is.EqualTo(after[^1]), "最后一步就是逻辑状态");
            AssertBoard(session.State);

            void Whole(int step, string when)
            {
                seen.Add(step);
                AssertSeen(after[step], $"{when}：第 {step + 1} 步之后", PieceIcon(MergeToolSampleData.Magnet));
            }
        }
    }

    /// <summary>双蝶、蝶加磁铁播到一半关页：表现节点、补间和声音一起释放，不报错；重开后照常。</summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyReleasesWhenClosed()
    {
        return Run(Steps());

        static IEnumerator Steps()
        {
            yield return LoadLogin();
            foreach (bool magnet in new[] { false, true })
                yield return OnToolSampleBoard("butterfly-close", production => ButterflySampleRules(production, magnet), (session, _) => Close(session, magnet));
        }

        static IEnumerator Close(IMergeBoardSession session, bool magnet)
        {
            UseSampleButterfly(session, magnet ? MergeToolSampleData.ButterflyMagnetEvents : MergeToolSampleData.TwinButterflyEvents);
            var show = IntroBoard().ToolShow;
            yield return new WaitForSeconds(2.5f);
            Assert.That(show.Playing, Is.True, "还在播");
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            Assert.That(DG.Tweening.DOTween.IsTweening(show), Is.False, "补间已停");
            yield return WaitFor(() => !WindSounds().Any(), "短促的声音放完", 2);
            Assert.That(Exists("m_rectToolStage"), Is.False, "表现节点已销毁");
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            yield return WaitForWarm();
            AssertButterflyUnfocused("重开后");
        }
    }

    /// <summary>三档屏幕、中英文：四种用法的每一句分步说明都在信息栏里一行放得下、不截断。</summary>
    [UnityTest]
    public IEnumerator ToolPlayButterflyNotesFitOneLine() => Run(ButterflyNoteScreens());

    private static IEnumerator ButterflyNoteScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("tool-butterfly-note", target => OnPointerBoard(_ => Notes(target), ArrangeButterflyBoard));

        static IEnumerator Notes(RenderTexture target)
        {
            var board = IntroBoard();
            var language = GameModule.LocalizationModule.CurrentLanguage;
            try
            {
                foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
                {
                    GameModule.LocalizationModule.SetLanguage(locale);
                    string longest = TbMergePieceConfig.DataList.Select(piece => G.R(piece.NameTextId)).OrderByDescending(name => name.Length).First();
                    var lines = new[] { 51000870, 51000872, 51000873, 51000877, 51000878 }.Select(id => G.R(id))
                        .Concat(new[] { G.R(51000871, 3), G.R(51000874, longest), G.R(51000875, 3), G.R(51000876, 9, 9) })
                        .Concat(new[] { PieceName(BUTTERFLY_PIECE), G.R(51000880), G.R(51000881), G.R(51000882) }.Select(title => G.R(51000879, title, 3)));
                    int index = 0;
                    foreach (string line in lines)
                    {
                        board.ShowToolNote(line);
                        yield return null;
                        var text = Find("m_textGuideNote").GetComponent<Text>();
                        string what = $"{target.name} {locale}「{line}」";
                        Assert.That(text.cachedTextGenerator.lineCount, Is.EqualTo(1), $"{what}：一行");
                        Assert.That(text.cachedTextGenerator.characterCountVisible, Is.GreaterThanOrEqualTo(line.Length), $"{what}：不截断");
                        yield return CaptureTarget(target, $"{target.name}-{locale}-{index++}");
                    }
                }
            }
            finally
            {
                board.ShowToolNote(null);
                GameModule.LocalizationModule.SetLanguage(language);
            }
        }
    }
}
