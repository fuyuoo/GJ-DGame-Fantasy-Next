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

    private static GameObject[] ReadyEffects(GameObject card) =>
        new[] { Find(card, "m_goOrderReadyGlow"), Find(card, "m_goOrderReadyBurst") };
}
