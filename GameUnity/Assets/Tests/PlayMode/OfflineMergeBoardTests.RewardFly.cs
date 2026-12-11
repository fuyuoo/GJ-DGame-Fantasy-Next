using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 奖励飞行（spec #167 Q4、Q5）：来源 RewardAnimationRuntime 的弹出—停顿—弧线—缩小编排与兑现时机，只看界面节点。
/// 数量上限、序列帧与落点见 <see cref="ResourceRewardsFlyToTheirTopBarIcons"/>。用 0.2 倍速播放，停顿与弧线跨足够多帧。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const float REWARD_FLY_TIME_SCALE = 0.2f;

    /// <summary>
    /// 交付订单（受控配置的小订单，金币 3）：3 枚金币序列帧从订单卡上的金币奖励图标处弹出（不是卡片中心），弹出结束停顿时在起点上方；之后飞行途中至少一帧在
    /// 起点与落点连线上方、也在散开点与落点连线上方（上拱弧线）；第一枚到达前顶栏金币未变，第一枚到达后已是交付后的值。
    /// 再交付大订单时用 <see cref="CaptureSequence"/> 连拍金币飞行，与来源 <c>src-order-04-07…09</c> 拼图对照。
    /// </summary>
    [UnityTest]
    public IEnumerator RewardFlightPopsHoldsThenArcs() => Run(RewardFlightPopsHoldsThenArcsSteps());

    private static IEnumerator RewardFlightPopsHoldsThenArcsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            PutOrderPieces(session, config.Small);
            PutOrderPieces(session, config.Big);
            yield return WaitForPresentation(session);

            int reward = config.Small.Rewards.Single().Count;
            string before = Shown("m_textGold"), after = (int.Parse(before) + reward).ToString();
            var shown = new List<(int Frame, string Gold)>();
            var flights = new List<Flight>();
            // 卡片收起前：金币奖励图标（卡片上沿的「+3」角标）与卡片中心。刚变为可交付时卡片抖一下（缩放），等它停了再量。
            var card = Find("MergeOrder1");
            var cardRect = Find(card, "m_rectCard").transform;
            yield return WaitFor(() => !DOTween.IsTweening(cardRect), "订单卡刚变为可交付的抖动结束");
            var rewardIcon = Find(Find(card, "m_itemReward0"), "m_imgIcon").transform.position;
            var cardCenter = cardRect.position;
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            yield return Click(Find(card, "m_btnDeliver"));
            yield return TrackFlights(session, flights, () => shown.Add((Time.frameCount, Shown("m_textGold"))));
            Time.timeScale = 1f;

            var coins = flights.Where(flight => flight.Layer == "m_tfRewardFly").ToArray();
            Assert.That(coins, Has.Length.EqualTo(reward), "金币 3 飞 3 枚");
            Assert.That(coins.Select(coin => coin.Texture), Is.All.EqualTo(RewardFlyTexture(RewardType.Gold)), "都是金币序列帧");
            // 来源金币从订单卡上的奖励图标弹出（#177 第 1 条）：第一次看到时都离奖励图标比离卡片中心近；错峰等在起点的那几枚
            // （第一次看到时还没弹出）贴着奖励图标。第一枚第一次看到时可能已经弹出了一点，所以按最近的一枚量贴近。
            float iconToCenter = Vector3.Distance(rewardIcon, cardCenter);
            Assert.That(coins.All(coin => Vector3.Distance(coin.Start, rewardIcon) < Vector3.Distance(coin.Start, cardCenter)),
                Is.True, "金币起点离奖励图标比离卡片中心近");
            Assert.That(coins.Min(coin => Vector3.Distance(coin.Start, rewardIcon)), Is.LessThan(0.1f * iconToCenter),
                $"金币从订单卡的奖励图标处起飞（图标到卡片中心 {iconToCenter:0.00}）");
            var target = Find("m_tfCoinImg").transform.position;
            var aboveStartLine = new List<bool>();
            foreach (var coin in coins)
            {
                int hold = HoldIndex(coin);
                Assert.That(hold, Is.GreaterThan(0), "弹出后停顿：散开点上连续多帧不动");
                var pop = coin.Path[hold].Position;
                Assert.That(pop.y, Is.GreaterThan(coin.Start.y), "弹出结束时图标在起点上方");
                var flying = coin.Path.Skip(hold + 1).Where(step => step.Position != pop).Select(step => step.Position)
                    .SkipLast(1).ToArray();
                Assert.That(flying, Is.Not.Empty, "停顿后有飞行中的帧");
                aboveStartLine.Add(flying.Any(position => Above(position, coin.Start, target)));
                Assert.That(flying.Any(position => Above(position, pop, target)), Is.True,
                    "飞行途中至少一帧在散开点与落点连线上方（上拱弧线）");
                Assert.That(Vector3.Distance(coin.Last, target), Is.LessThan(0.1f * Vector3.Distance(coin.Start, target)),
                    "金币落在顶栏金币图标");
            }
            // 订单卡到顶栏的连线很陡，朝上的法线几乎水平：多枚按序号左右散开，排在左边的那枚可以整程都在连线下方，
            // 所以起点连线按整条奖励判断，逐枚的上拱由上面的散开点连线判断。
            Assert.That(aboveStartLine, Has.Some.True, "飞行途中至少一帧在起点与落点连线上方");

            // 第一枚到达的那一帧里落地与销毁同时发生（销毁在帧末），那一帧不作判断。
            int firstArrival = coins.Min(coin => coin.LastFrame);
            var early = shown.Where(item => item.Frame < firstArrival).Select(item => item.Gold).ToArray();
            var late = shown.Where(item => item.Frame > firstArrival).Select(item => item.Gold).ToArray();
            Assert.That(early, Is.Not.Empty.And.All.EqualTo(before), "第一枚到达前顶栏金币不变");
            Assert.That(late, Is.Not.Empty.And.All.EqualTo(after), "第一枚到达后顶栏金币已是交付后的值");

            // 连拍附件：大订单的金币飞行（第一枚出现起，0.2 倍速每 0.4 秒一张）。
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            yield return Click(Find(Find("MergeOrder0"), "m_btnDeliver"));
            yield return WaitFor(() => FlyingIcons().Any(icon => icon.parent.name == "m_tfRewardFly"), "大订单的奖励开始飞行", 30);
            yield return CaptureSequence("reward-fly-order-coin", 15, 0.4f);
            Time.timeScale = 1f;
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1f;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 交付带奖励棋子的订单（受控配置的大订单：金币 7、棋子 1 件）：棋子图标在奖励飞行层、按 clamp(件数, 1, 4) 枚，
    /// 起始倾斜按来源 20°–36°（断言放宽到 15°–36.5°，见断言处），弹出后停顿时已回正；
    /// 第一枚到达前临时奖励仓角标不变，到达后加上件数；落在仓入口的栈顶棋子图标。
    /// 仓初始为空：第一枚到达前 0.2 秒以外仓入口不显示，最后 0.2 秒内入口以空仓外观（栈顶图标与数量隐藏）提前出现（#177 第 3 条），
    /// 落地后显示图标与数量；同时连拍附件。
    /// </summary>
    [UnityTest]
    public IEnumerator PieceRewardFliesToTheDepot() => Run(PieceRewardFliesToTheDepotSteps());

    private static IEnumerator PieceRewardFliesToTheDepotSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            PutOrderPieces(session, config.Big);
            yield return WaitForPresentation(session);

            var rewardPiece = config.Big.Rewards.Single(entry => entry.Type == RewardType.Piece);
            string icon = TbMergePieceConfig.DataMap[rewardPiece.PieceId].Icon;
            // 逐帧记下仓入口：是否显示、栈顶图标与数量是否显示、显示的数量（数量隐藏时记 0）。
            var depots = new List<DepotFrame>();
            DepotFrame Depot()
            {
                if (!Exists("MergeRewardDepot"))
                    return new DepotFrame(Time.frameCount, Time.time, false, false, false, 0);
                var entry = Find("MergeRewardDepot");
                var top = Find(entry, "m_imgDepotTop");
                var count = Find(entry, "m_textDepotCount");
                return new DepotFrame(Time.frameCount, Time.time, true, top.activeInHierarchy, count.activeInHierarchy,
                    count.activeInHierarchy ? int.Parse(count.GetComponent<Text>().text) : 0);
            }
            int before = Depot().Count;
            Assert.That(before, Is.EqualTo(0), "仓初始为空（“将到”只在空仓时可见）");
            var flights = new List<Flight>();
            Time.timeScale = REWARD_FLY_TIME_SCALE;
            yield return Click(Find(Find("MergeOrder0"), "m_btnDeliver"));
            // 逐帧记录的同时，奖励棋子图标出现后连拍“将到”前后（0.2 倍速，每 0.3 秒一张，盖过到达）。
            var track = TrackFlights(session, flights, () => depots.Add(Depot()));
            IEnumerator shots = null;
            bool tracking = true, shooting = true;
            while (tracking || shooting)
            {
                if (tracking)
                    tracking = track.MoveNext();
                shots ??= FlyingIcons().Any(flying => flying.parent.name == "m_tfRewardFly" &&
                                                      flying.GetComponent<Image>().sprite.name == icon)
                    ? CaptureSequence("reward-fly-depot-incoming", 16, 0.3f)
                    : null;
                if (shots != null && shooting && (shooting = shots.MoveNext()))
                    yield return shots.Current;
                else if (tracking)
                    yield return null;
                else
                    shooting = false;
            }
            Time.timeScale = 1f;

            var pieces = flights.Where(flight => flight.Layer == "m_tfRewardFly" && flight.Icon == icon).ToArray();
            Assert.That(pieces, Has.Length.EqualTo(Mathf.Clamp(rewardPiece.Count, 1, 4)),
                $"奖励棋子×{rewardPiece.Count} 飞 clamp(数量, 1, 4) 枚图标");
            var depot = Find(Find("MergeRewardDepot"), "m_imgDepotTop").transform.position;
            foreach (var piece in pieces)
            {
                // 来源起始倾斜 28°±8°（20°–36°）；第一次看到时回正可能已经走了一帧，下限放宽到 15°，上限留 0.5° 余量。
                Assert.That(Mathf.Abs(piece.Path[0].Tilt), Is.InRange(15f, 36.5f), "起飞时带来源的起始倾斜");
                int hold = HoldIndex(piece);
                Assert.That(hold, Is.GreaterThan(0), "弹出后停顿");
                Assert.That(piece.Path[hold].Tilt, Is.EqualTo(0f).Within(1f), "弹出后已回正");
                Assert.That(Vector3.Distance(piece.Last, depot), Is.LessThan(0.1f * Vector3.Distance(piece.Start, depot)),
                    "棋子落在临时奖励仓入口");
            }

            // 第一枚到达时兑现整条（spec #167 Q5）。
            int arrival = pieces.Min(piece => piece.LastFrame);
            var early = depots.Where(item => item.Frame < arrival).ToArray();
            var late = depots.Where(item => item.Frame > arrival).ToArray();
            Assert.That(early.Select(item => item.Count), Is.Not.Empty.And.All.EqualTo(before), "第一枚到达前仓角标不变");
            Assert.That(late.Select(item => item.Count), Is.Not.Empty.And.All.EqualTo(before + rewardPiece.Count),
                "第一枚到达后仓角标加上件数");
            Assert.That(late.All(item => item.Visible && item.Icon && item.CountShown), Is.True, "落地后仓入口显示栈顶图标与数量");

            // “将到”（来源 RewardDepot ShowIncoming，第一枚到达前 0.2 秒）：之前空仓入口不显示；最后 0.2 秒内入口显示、
            // 栈顶图标与数量隐藏。按到达那一帧的游戏时间分段，分界两侧各留两帧的余量（补间在帧内推进）。
            float arrivedAt = depots.Single(item => item.Frame == arrival).Time;
            float margin = 2 * depots.Zip(depots.Skip(1), (a, b) => b.Time - a.Time).Max();
            var beforeIncoming = early.Where(item => item.Time < arrivedAt - DEPOT_INCOMING_LEAD - margin).ToArray();
            var incoming = early.Where(item => item.Time > arrivedAt - DEPOT_INCOMING_LEAD + margin).ToArray();
            Assert.That(beforeIncoming.Select(item => item.Visible), Is.Not.Empty.And.All.False,
                "到达前 0.2 秒以外空仓入口不显示");
            Assert.That(incoming, Is.Not.Empty, $"最后 0.2 秒内有记录（余量 {margin:0.000} 秒）");
            Assert.That(incoming.All(item => item.Visible && !item.Icon && !item.CountShown), Is.True,
                "最后 0.2 秒内仓入口以空仓外观提前出现：入口显示，栈顶图标与数量隐藏");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = 1f;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    // 来源 RewardAnimationRuntime.cs:1092：第一枚奖励图标飞行序列结束前 0.2 秒调 ShowIncoming。
    private const float DEPOT_INCOMING_LEAD = 0.2f;

    /// <summary>一帧里的临时奖励仓入口：是否显示、栈顶图标与数量是否显示、显示的数量（数量隐藏时为 0）。</summary>
    private readonly struct DepotFrame
    {
        public readonly int Frame;
        public readonly float Time;
        public readonly bool Visible;
        public readonly bool Icon;
        public readonly bool CountShown;
        public readonly int Count;

        public DepotFrame(int frame, float time, bool visible, bool icon, bool countShown, int count)
        {
            Frame = frame;
            Time = time;
            Visible = visible;
            Icon = icon;
            CountShown = countShown;
            Count = count;
        }
    }

    /// <summary>
    /// 弹出结束后停顿的那一帧在路径里的下标：离开起点后位置完全不变的最长一段（停顿期间补间不动它，至少连续 3 帧）的第二帧；
    /// 没有时为 -1。弹出的回弹顶点前后两帧也可能几乎不动，所以取最长的一段而不是第一段。
    /// </summary>
    private static int HoldIndex(Flight flight)
    {
        int best = -1, bestLength = 0;
        for (int i = 1; i < flight.Path.Count;)
        {
            var position = flight.Path[i - 1].Position;
            int end = i;
            while (end < flight.Path.Count && flight.Path[end].Position.Equals(position))
                end++;
            int length = end - i + 1;
            if (length > bestLength && !position.Equals(flight.Start))
            {
                best = i;
                bestLength = length;
            }
            i = end + 1;
        }
        return bestLength >= 3 ? best : -1;
    }

    /// <summary><paramref name="point"/> 在 <paramref name="from"/> 到 <paramref name="to"/> 的连线上方（沿朝上的法线一侧）。</summary>
    private static bool Above(Vector3 point, Vector3 from, Vector3 to)
    {
        Vector2 direction = to - from;
        var normal = new Vector2(-direction.y, direction.x);
        if (normal.y < 0f)
            normal = -normal;
        return Vector2.Dot((Vector2)(point - from), normal) > 0f;
    }
}
