using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 订单卡可交付特效（spec #135 Q4、Q5，照来源 OrdeItem_Logic）：GM 离线棋盘第 1 天只有一单。凑齐时光晕彩带与爆光两个特效激活并在播、
    /// 卡片抖一下、交付按钮循环跳动；卖掉所需棋子后特效隐藏、按钮停跳复位；再凑齐再次播放；
    /// 同一天内读档恢复后特效收起；关闭重开后已可交付的卡不补播特效，交付按钮显示并跳动。
    /// 顾客角色（#316）每次凑齐笑一次，不可交付、恢复和重开后只待机。
    /// 什么时候算“刚变为可交付”由 GameClientTests 的 <c>OrderCardBecomesDeliverableOnce</c>、
    /// <c>DeliverableCardsAreNotReplayedOnOpenOrRestore</c> 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderCardGlowsWhenItBecomesDeliverable() => Run(OrderCardGlowsWhenItBecomesDeliverableSteps());

    private static IEnumerator OrderCardGlowsWhenItBecomesDeliverableSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var (rules, _, order) = OrderRules(production, oneOrderFirstDay: true);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var card = Find("MergeOrder0");
            Assert.That(ReadyEffects(card).Any(effect => effect.activeSelf), Is.False, "不可交付时两个特效都隐藏");
            yield return WaitFor(() => CardRole(card) != null, "订单卡显示角色");
            var role = new RoleWatch(card, RoleOf(order.Id));
            using var log = new FeedbackLog();
            int Chimes() => log.AllSounds.Count(sound => sound.SoundId == 1100398);

            // 凑齐：两个特效从头播一次，卡片抖一下，交付按钮开始跳动，角色笑一次。
            PutOrderPieces(session, order);
            Assert.That((role.Count, Chimes()), Is.EqualTo((1, 1)), "凑齐时角色笑一次、响一声");
            yield return WatchBecomingDeliverable(card);
            Assert.That(role.Count, Is.EqualTo(1), "持续可交付不重播");

            // 卖掉所需棋子：不可交付，特效隐藏，按钮停跳复位。
            int cell = session.State.Cells.ToList().IndexOf(order.Requirements[0].PieceId);
            yield return Tap(cell);
            yield return Click(Find(Exists("m_btnSell") ? "m_btnSell" : "m_btnDelete"));
            yield return WaitForPresentation(session);
            var button = Find(card, "m_btnDeliver");
            Assert.That(button.activeSelf, Is.False, "不可交付后交付按钮隐藏");
            Assert.That(button.transform.localScale, Is.EqualTo(Vector3.one), "交付按钮停跳并复位");
            Assert.That(ReadyEffects(card).Any(effect => effect.activeSelf), Is.False, "不可交付后两个特效隐藏");
            Assert.That(role.Idle && role.Count == 1, Is.True, "不可交付后角色待机");

            // 再凑齐：再播一次；连拍起始到结束的关键帧，再拍静止终态。
            PutOrderPieces(session, order);
            Assert.That((role.Count, Chimes()), Is.EqualTo((2, 2)), "再凑齐再笑一次、再响一声");
            yield return WaitFor(() => ReadyEffects(card).All(effect => effect.activeSelf), "再次凑齐后两个特效激活", 10);
            yield return CaptureSequence("order-ready", 10, 0.1f);
            yield return WaitFor(() => ReadyEffects(card).Sum(Particles) == 0, "一次性特效播完", 10);
            yield return WaitFor(() => role.Idle, "笑完回待机", 5);
            yield return CaptureSettled("order-ready-settled");

            // 同一天内读档恢复：订单卡复用，两个特效收起、不补播，角色待机不笑，交付按钮照常显示。
            yield return Click(Find("m_btnSave"));
            s_sessionType.GetMethod("Load").Invoke(session, null);
            yield return null;
            Assert.That(Find("MergeOrder0"), Is.SameAs(card), "同一天恢复后订单卡复用");
            Assert.That(ReadyEffects(card).Any(effect => effect.activeSelf), Is.False, "恢复后可交付特效收起");
            Assert.That(Find(card, "m_btnDeliver").activeSelf, Is.True, "恢复后交付按钮显示");
            Assert.That(role.Idle && role.Count == 2, Is.True, "恢复后角色待机，不补笑");

            // 关闭重开：已可交付的卡不补播特效，交付按钮显示并跳动。
            yield return Click(Find("m_btnCloseBoard"));
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            s_sessionType.GetMethod("Load").Invoke(session, null);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            card = Find("MergeOrder0");
            button = Find(card, "m_btnDeliver");
            Assert.That(button.activeSelf, Is.True, "重开后已可交付的卡显示交付按钮");
            Assert.That(ReadyEffects(card).Any(effect => effect.activeSelf), Is.False, "重开后不补播可交付特效");
            yield return WaitFor(() => !Mathf.Approximately(button.transform.localScale.y, 1f), "重开后交付按钮在跳动", 3);
            yield return WaitFor(() => CardRole(card) != null, "重开后显示角色");
            role = new RoleWatch(card, RoleOf(order.Id));
            Assert.That(role.Idle, Is.True, "重开后已可交付的卡角色只待机");
            Assert.That(Chimes(), Is.EqualTo(2), "恢复和重开都不补响");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 等订单卡变为可交付，再看 1 秒，每帧记录：两个特效激活后有粒子在播，卡片缩放离开过 1（抖动），交付按钮纵向缩放变化过（跳动）。
    /// </summary>
    private static IEnumerator WatchBecomingDeliverable(GameObject card)
    {
        var effects = ReadyEffects(card);
        var body = Find(card, "m_rectCard").transform;
        var button = Find(card, "m_btnDeliver").transform;
        var played = new bool[effects.Length];
        bool shook = false, jumped = false;
        float shown = float.NaN;
        var deadline = Time.realtimeSinceStartup + 30;
        while (Time.realtimeSinceStartup < deadline && !(Time.realtimeSinceStartup - shown > 1f))
        {
            if (float.IsNaN(shown) && effects.All(effect => effect.activeSelf))
                shown = Time.realtimeSinceStartup;
            for (int i = 0; i < effects.Length; i++)
                played[i] |= effects[i].activeSelf && Particles(effects[i]) > 0;
            shook |= body.localScale != Vector3.one;
            jumped |= button.gameObject.activeSelf && !Mathf.Approximately(button.localScale.y, 1f);
            yield return null;
        }
        Assert.That(float.IsNaN(shown), Is.False, "凑齐后两个特效激活");
        for (int i = 0; i < effects.Length; i++)
            Assert.That(played[i], Is.True, $"{effects[i].name} 激活后粒子在播放");
        Assert.That(shook, Is.True, "凑齐时卡片抖动");
        Assert.That(jumped, Is.True, "交付按钮 1 秒内跳动");
        Assert.That(effects.All(effect => effect.activeSelf), Is.True, "持续可交付时两个特效保持激活");
    }

    // 策划版 board.js 的订单步距和换位时长：最远移动两个卡位。
    private const float ORDER_PITCH = 373f, TWO_SLOTS_SECONDS = 0.44f;

    /// <summary>
    /// 排在第三的订单凑齐，换到最前（策划版 <c>prepareOrders</c>、<c>orderHeader</c>）：0.44 秒滑到，画在最上面、一直不透明；
    /// 被越过的两张离它 0.2 个卡位以内看不见，离开约一个卡位恢复，所以任何时候都没有两张卡叠在一起。
    /// 滑到位才亮、才响、才抖、才笑，各一次。滑到一半切后台，直接就位，全部不透明，不补播。
    /// </summary>
    [UnityTest]
    public IEnumerator ReadyOrderSlidesOverTheOthers() => Run(ReadyOrderSlidesOverTheOthersSteps());

    private static IEnumerator ReadyOrderSlidesOverTheOthersSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var (rules, _, _) = OrderRules(production, extraFirstDayOrder: true);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            int piece = rules.Orders[rules.Days[0].OrderIds[2]].Requirements[0].PieceId;
            var cards = Enumerable.Range(0, 3).Select(i => Find($"MergeOrder{i}")).ToArray();
            var front = cards[2];
            float At(GameObject card) => ((RectTransform)card.transform).anchoredPosition.x;
            float Alpha(GameObject card) => card.GetComponent<CanvasGroup>().alpha;
            float ButtonAlpha() => Find(front, "m_btnDeliver").GetComponent<CanvasGroup>().alpha;
            float first = At(cards[0]);
            // 角色随整张卡淡出：材质支持 CanvasGroup、网格不再预乘，否则半透明时发白。
            yield return WaitFor(() => CardRole(cards[0]) != null, "订单卡显示角色");
            var role = CardRole(cards[0]);
            Assert.That((role.material.IsKeywordEnabled("_CANVAS_GROUP_COMPATIBLE"), role.MeshSettings.pmaVertexColors), Is.EqualTo((true, false)), "角色能淡出");
            using var log = new FeedbackLog();
            int Chimes() => log.AllSounds.Count(sound => sound.SoundId == 1100398);

            Put(session, piece);
            float start = Time.time;
            bool hidden = false;
            int shots = 0;
            while (At(front) > first + 0.5f)
            {
                float age = Time.time - start;
                Assert.That(age, Is.LessThan(TWO_SLOTS_SECONDS + Time.deltaTime + 0.05f), "按时滑到");
                Assert.That(Alpha(front), Is.EqualTo(1f), $"{age:0.000} 秒：前移的卡不透明");
                Assert.That(front.transform.GetSiblingIndex(), Is.GreaterThan(cards.Take(2).Max(card => card.transform.GetSiblingIndex())), "画在最上面");
                foreach (var card in cards.Take(2))
                {
                    float slots = Mathf.Abs(At(card) - At(front)) / ORDER_PITCH;
                    if (slots <= 0.2f)
                    {
                        hidden = true;
                        Assert.That(Alpha(card), Is.EqualTo(0f).Within(1e-3f), $"{age:0.000} 秒：{card.name} 叠着时看不见");
                    }
                    else if (slots >= 0.96f)
                        Assert.That(Alpha(card), Is.EqualTo(1f).Within(1e-3f), $"{age:0.000} 秒：{card.name} 离开后恢复");
                    else
                        Assert.That(Alpha(card), Is.GreaterThan(0f).And.LessThan(1f), $"{age:0.000} 秒：{card.name} 半透明");
                }
                Assert.That(ReadyEffects(front).Any(effect => effect.activeSelf) || Chimes() > 0, Is.False, $"{age:0.000} 秒：没到位不亮、不响");
                Assert.That(Find(front, "m_rectCard").transform.localScale, Is.EqualTo(Vector3.one), $"{age:0.000} 秒：没到位不抖");
                Assert.That(ButtonAlpha(), Is.Zero, $"{age:0.000} 秒：没到位看不见绿勾");
                if (Shooting)
                    yield return Capture($"order-reorder-{++shots:00}");
                else
                    yield return null;
            }
            Assert.That(Shooting || Time.time - start > TWO_SLOTS_SECONDS - Time.deltaTime, Is.True, "没有提前滑到");
            Assert.That(hidden || Shooting, Is.True, "越过时确实叠过");
            yield return WatchBecomingDeliverable(front);
            Assert.That(Chimes(), Is.EqualTo(1), "到位响一声");
            Assert.That(ButtonAlpha(), Is.EqualTo(1f), "绿勾淡入");
            Assert.That(cards.Select(Alpha), Is.All.EqualTo(1f), "全部恢复");
            Assert.That(cards.OrderBy(At), Is.EqualTo(new[] { front, cards[0], cards[1] }), "次序");

            // 拿走再凑齐，滑到一半切后台。
            Remove(session, piece);
            yield return WaitForPlacement();
            Put(session, piece);
            yield return WaitFor(() => cards.Take(2).Any(card => Alpha(card) < 1f), "正在越过", 1);
            SimulatePause(true);
            SimulatePause(false);
            Assert.That(cards.Select(Alpha), Is.All.EqualTo(1f), "切后台后全部不透明");
            Assert.That(At(front), Is.EqualTo(first).Within(1e-3f), "直接就位");
            Assert.That(ButtonAlpha(), Is.EqualTo(1f), "绿勾直接显示");
            yield return WaitRealSeconds(0.6f);
            Assert.That(Chimes(), Is.EqualTo(1), "不补响");
            Assert.That(ReadyEffects(front).Any(effect => effect.activeSelf), Is.False, "不补亮");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    private static GameObject[] ReadyEffects(GameObject card) =>
        new[] { Find(card, "m_goOrderReadyGlow"), Find(card, "m_goOrderReadyBurst") };
}
