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

/// <summary>日程窗口按数量生成的选项、造型和奖励（spec #658 V4，票 #661）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 受控配置下，选项、奖励各 1～5 项，当天订单 1～6 张：数目正确、等距、整排居中，三档屏幕都不越界、互不重叠，跟着画的色球和底框对得上。
    /// 选项走第 1、4、6 天三种画法，奖励走前四天和第 5、6 天两种摆法。每条 20 秒左右，时间花在反复开窗和换屏幕上。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSlotsFollowTheConfig([Values("选项", "奖励", "订单")] string what) =>
        Run(what == "选项" ? OptionSlots() : what == "奖励" ? RewardSlots() : LookSlots());

    private static IEnumerator OptionSlots()
    {
        yield return LoadLogin();
        foreach (int day in new[] { 1, 4, 6 })
            yield return OnStarBoard(null, session => FastForwardTo(session, day, ForwardStop.AllOrders), OptionSteps);
    }

    private static IEnumerator OptionSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        var row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[day].Id];
        using var restore = new ChoiceOverride(row);
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        for (int count = 1; count <= 5; count++)
        {
            // 走到过选色，重开窗口直接回到那里。
            yield return WaitFor(() => Exists(STAR_OPTION + 0), "选色");
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            yield return null;
            restore.Use(count);
            string at = $"第 {day} 天 {count} 个选项";
            yield return PressStar("m_btnStarEntry");
            yield return WaitFor(() => Exists(STAR_OPTION + 0), at);
            var drawn = day == 4 ? row.SwatchGradients.Select(shade => shade.Middle).ToArray() : row.Tones.ToArray();
            yield return OnSlotScreens(at, (camera, screen, name) =>
            {
                AssertRow(camera, screen, name, count, STAR_OPTION, STAR_OPTION, STAR_OPTION_NAME);
                Assert.That(Enumerable.Range(0, count).Select(i => Shown(STAR_OPTION_NAME + i)), Is.EqualTo(row.NameTextIds.Select(id => G.R(id))), $"{name}：名称");
                for (int i = 0; i < count; i++)
                {
                    var ball = PaintedBox("m_goAudience", Convert.ToInt32(drawn[i].Substring(0, 6), 16), camera);
                    Assert.That(ball.center.x, Is.EqualTo(ScreenRect(Find(STAR_OPTION + i), camera).center.x).Within(1), $"{name}：第 {i} 个色球画在点击范围正中");
                }
            });
        }

        (int, Color) Look(int i) => (Find(STAR_OPTION_NAME + i).GetComponent<Text>().fontSize, Find(STAR_OPTION_NAME + i).GetComponent<Text>().color);
        yield return PressStar(STAR_OPTION + 4);
        Assert.That(Look(4), Is.Not.EqualTo(Look(3)), $"第 {day} 天点第五个能选中");
    }

    private static IEnumerator RewardSlots()
    {
        yield return LoadLogin();
        foreach (int day in new[] { 1, 6 })
        {
            var production = SessionScope.ProductionRules;
            var pieces = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).Select(piece => piece.Id).OrderBy(id => id).ToArray();
            var all = new[]
            {
                new RewardEntry(RewardType.Piece, pieces[0], 1), new RewardEntry(RewardType.Diamond, 0, 10), new RewardEntry(RewardType.Piece, pieces[1], 2),
                new RewardEntry(RewardType.Stamina, 0, 25), new RewardEntry(RewardType.Piece, pieces[2], 1)
            };
            // 同一局里改这份列表，重开窗口就换一种项数。
            var rewards = new List<RewardEntry>(all);
            var tables = ControlledTables(production, $"star-slots-{day}");
            tables.Schedules = production.Schedules.Values.ToArray();
            tables.Days = production.Days.Select(item => item.Day == day ? new MergeDay(day, rewards, item.OrderIds) : item).ToArray();
            yield return OnStarBoard(MergeRules.FromTables(tables), session =>
            {
                FastForwardTo(session, day, ForwardStop.AllOrders);
                TakePhoto(session);
            }, session => RewardSteps(session, day, all, rewards));
        }
    }

    private static IEnumerator RewardSteps(IMergeBoardSession session, int day, RewardEntry[] all, List<RewardEntry> rewards)
    {
        yield return WaitForSettlement();
        for (int count = 1; count <= 5; count++)
        {
            yield return CloseSettlement();
            rewards.Clear();
            rewards.AddRange(all.Take(count));
            string at = $"第 {day} 天 {count} 项奖励";
            yield return PressStar("m_btnStarEntry");
            yield return WaitForSettlement();
            yield return OnSlotScreens(at, (camera, screen, name) =>
            {
                // 前四天一项是左边的图标加右边的数量，第 5、6 天的名称在正中、最宽。
                if (day == 6)
                    AssertRow(camera, screen, name, count, STAR_PRIZE_NAME, STAR_PRIZE_NAME, STAR_PRIZE, STAR_PRIZE_COUNT);
                else
                    AssertRow(camera, screen, name, count, null, STAR_PRIZE, STAR_PRIZE_COUNT);
                Assert.That(Enumerable.Range(0, count).Select(i => Find(STAR_PRIZE + i).GetComponent<Image>().sprite.name), Is.EqualTo(rewards.Select(RewardIcon)), $"{name}：图标");
                Assert.That(Enumerable.Range(0, count).Select(i => Shown(STAR_PRIZE_COUNT + i)), Is.EqualTo(rewards.Select(reward => $"×{reward.Count}")), $"{name}：数量");
            });
        }
        if (day == 6)
            yield break;

        // 五项里的三种棋子各飞一枚，从自己的图标起飞，一路不出屏幕。
        var eye = Find("m_imgScene").GetComponentInParent<GraphicRaycaster>().eventCamera;
        var starts = Enumerable.Range(0, 5).Select(i => ScreenRect(Find(STAR_PRIZE + i), eye)).ToArray();
        TapStar("m_btnStarAction");
        yield return WaitFor(() => Exists(STAR_FLYER + 0), "奖励起飞");
        for (int i = 0; i < 5; i++)
        {
            Assert.That(Exists(STAR_FLYER + i), Is.EqualTo(rewards[i].Type == RewardType.Piece), $"第 {i} 项只有棋子才飞");
            if (Exists(STAR_FLYER + i))
                Assert.That(starts[i].Contains(ScreenRect(Find(STAR_FLYER + i), eye).center), Is.True, $"第 {i} 项从自己的图标起飞");
        }
        yield return ObserveFrames(() => !Exists(nameof(StarScheduleUI)), () =>
        {
            foreach (int i in new[] { 0, 2, 4 }.Where(i => Exists(STAR_FLYER + i)))
                Assert.That(Contains(eye.pixelRect, ScreenRect(Find(STAR_FLYER + i), eye)), Is.True, $"第 {i} 项飞行中不出屏幕");
        }, "停留结束后领取");
    }

    private static IEnumerator LookSlots()
    {
        yield return LoadLogin();
        for (int count = 1; count <= 6; count++)
        {
            var production = SessionScope.ProductionRules;
            var tables = ControlledTables(production, $"star-looks-{count}");
            var pieces = VariablePieces(production);
            int first = production.Orders.Keys.Max() + 1;
            tables.Orders = Enumerable.Range(0, count).Select(i =>
                new MergeOrder(first + i, new[] { new PieceCount(pieces[i], 1) }, Array.Empty<RewardEntry>())).ToArray();
            tables.Days = new[] { new MergeDay(1, new[] { new RewardEntry(RewardType.Diamond, 0, 1) }, tables.Orders.Select(order => order.Id).ToArray()) };
            tables.Schedules = new[] { production.Schedules[1] };
            ArrangeCells(production, tables, _ => (0, CellState.Empty));
            string at = $"{count} 张订单";
            // 第一单排在最后。
            var icons = Enumerable.Range(0, count).Select(i => TbMergePieceConfig.DataMap[pieces[(i + 1) % count]].Icon).ToArray();
            yield return OnStarBoard(MergeRules.FromTables(tables), session => FastForwardTo(session, 1, ForwardStop.AllOrders), _ => LookSteps(at, icons));
        }
    }

    private static IEnumerator LookSteps(string at, string[] icons)
    {
        yield return WaitForIdle();
        yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists(STAR_LOOK + 0) && Find(STAR_LOOK + 0).GetComponent<Image>().color.a > .9f, at);
        yield return OnSlotScreens(at, (camera, screen, name) =>
        {
            AssertRow(camera, screen, name, icons.Length, STAR_LOOK, STAR_LOOK);
            Assert.That(Enumerable.Range(0, icons.Length).Select(i => Find(STAR_LOOK + i).GetComponent<Image>().sprite.name), Is.EqualTo(icons), $"{name}：图标");
            var frames = PaintedBox("m_goAudience", 0xfff7ed, camera);
            Assert.That(Contains(screen, frames), Is.True, $"{name}：底框 {frames} 在屏幕内");
            Rect first = ScreenRect(Find(STAR_LOOK + 0), camera), last = ScreenRect(Find(STAR_LOOK + (icons.Length - 1)), camera);
            Assert.That(frames.xMin < first.xMin && frames.xMax > last.xMax, Is.True, $"{name}：每个图标都有底框");
            Assert.That(frames.xMin + frames.xMax, Is.EqualTo(first.xMin + last.xMax).Within(2), $"{name}：底框和图标同心");
        });
    }

    /// <summary>窗口开着，依次换成三档屏幕，各等画面按新尺寸重排后核对一次。</summary>
    private static IEnumerator OnSlotScreens(string at, Action<Camera, Rect, string> check) => OnEveryScreen("star-slots", target => SlotScreen(target, at, check));

    private static IEnumerator SlotScreen(RenderTexture target, string at, Action<Camera, Rect, string> check)
    {
        // 窗口在 Update 里发现尺寸变了才重排，画布随后重建网格。
        for (int frame = 0; frame < 3; frame++)
            yield return null;
        var camera = Find("m_imgScene").GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(new Vector2(camera.pixelWidth, camera.pixelHeight), Is.EqualTo(new Vector2(target.width, target.height)), "相机画到目标纹理");
        check(camera, camera.pixelRect, $"{at} {target.width}×{target.height}");
        yield return CaptureSettled($"star-slots-{at}-{target.width}x{target.height}", target: target);
    }

    /// <summary>
    /// 正好 <paramref name="count"/> 块，等距、整排居中；每块由 <paramref name="parts"/> 几个节点组成，都在屏幕内，相邻两块不重叠。
    /// </summary>
    /// <param name="center">代表一块中心的节点，为空时取整块的范围。</param>
    private static void AssertRow(Camera camera, Rect screen, string at, int count, string center, params string[] parts)
    {
        foreach (var part in parts)
            Assert.That(Enumerable.Range(0, 8).Count(i => Exists(part + i)), Is.EqualTo(count), $"{at}：{part} 的个数");
        var boxes = Enumerable.Range(0, count).Select(i => parts.Select(part => ScreenRect(Find(part + i), camera)).Aggregate((a, b) =>
            Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax)))).ToArray();
        var middles = Enumerable.Range(0, count).Select(i => center == null ? boxes[i].center.x : ScreenRect(Find(center + i), camera).center.x).ToArray();
        for (int i = 0; i < count; i++)
        {
            Assert.That(Contains(screen, boxes[i]), Is.True, $"{at}：第 {i} 块 {boxes[i]} 在屏幕 {screen} 内");
            if (i == 0)
                continue;
            Assert.That(boxes[i].xMin, Is.GreaterThan(boxes[i - 1].xMax - .5f), $"{at}：第 {i} 块不压住前一块");
            Assert.That(middles[i] - middles[i - 1], Is.EqualTo(middles[1] - middles[0]).Within(.5f), $"{at}：间距相等");
        }
        // 图标和数量一左一右不完全对称，差 1.25 个设计单位。
        Assert.That((middles[0] + middles[^1]) / 2, Is.EqualTo(screen.center.x).Within(center == null ? 2 : .5f), $"{at}：整排居中");
    }

    /// <summary><paramref name="layer"/> 上画成 <paramref name="hue"/> 这种颜色的部分在屏幕上的范围。</summary>
    private static Rect PaintedBox(string layer, int hue, Camera camera)
    {
        var node = Find(layer);
        var mesh = node.GetComponent<CanvasRenderer>().GetMesh();
        var (vertices, colors) = (mesh.vertices, mesh.colors32);
        var points = Enumerable.Range(0, vertices.Length).Where(i => colors[i].a > 0 && Hex(colors[i]) == hue)
            .Select(i => RectTransformUtility.WorldToScreenPoint(camera, node.transform.TransformPoint(vertices[i]))).ToArray();
        Assert.That(points, Is.Not.Empty, $"{layer} 上画了 {hue:x6}");
        return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y), points.Max(p => p.x), points.Max(p => p.y));
    }

    /// <summary>把日程行的选项换成受控的前几项，每项颜色各不相同，释放时还原。不改配置表。</summary>
    private sealed class ChoiceOverride : IDisposable
    {
        private static readonly string[] s_tones = { "E03A6B", "2A9BE0", "E0A32A", "3FC56C", "8455F0" };

        private readonly MergeScheduleConfig m_row, m_entered;

        public ChoiceOverride(MergeScheduleConfig row)
        {
            m_row = row;
            m_entered = new MergeScheduleConfig();
            Copy(row, m_entered);
        }

        public void Use(int count)
        {
            List<T> Take<T>(List<T> source) => source.Count == 0 ? source : Enumerable.Range(0, count).Select(i => source[i % source.Count]).ToList();
            m_row.Choices = Enumerable.Range(1, count).ToList();
            m_row.Tones = s_tones.Take(count).ToList();
            m_row.Lights = Take(m_entered.Lights);
            m_row.Deeps = Take(m_entered.Deeps);
            m_row.NameTextIds = Take(m_entered.NameTextIds);
            m_row.Tunes = Take(m_entered.Tunes);
            m_row.SwatchGradients = m_entered.SwatchGradients.Count == 0 ? m_entered.SwatchGradients : s_tones.Take(count)
                .Select(tone => new MergeGradient { Top = "FFFFFF", Middle = tone, Bottom = "400020" }).ToList();
        }

        public void Dispose() => Copy(m_entered, m_row);

        private static void Copy(MergeScheduleConfig from, MergeScheduleConfig to) =>
            (to.Choices, to.Tones, to.Lights, to.Deeps, to.NameTextIds, to.Tunes, to.SwatchGradients) =
            (from.Choices, from.Tones, from.Lights, from.Deeps, from.NameTextIds, from.Tunes, from.SwatchGradients);
    }
}
