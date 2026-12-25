using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// 升级派对的完整表现（spec #595、票 #598）：由真实合成触发，声波到达时换棋子、整盘锁定、推迟可交付反馈、暂停音乐和各种打断。
/// 棋盘与样片（<c>PartySample.cs</c>）相同；时长用受控的一行，另有两条用正式时长。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int TEXT_PARTY_NOTE = 51000850;
    private const string PARTY_SOUND = "MergeParty_stage";

    // 全长刚好盖住最后一件的响应；与正式时长处处不同，证明消费者确实用了配置。
    private static MergePartyShowConfig FastParty() => new()
    {
        StartDelaySeconds = 0.6f, TotalSeconds = 3.6f, WaveStartSeconds = 1.2f, WaveSeconds = 1.2f, SwapDelaySeconds = 0.2f
    };

    /// <summary>
    /// 每一帧核对每个要升级的格子：声波到达前是旧棋子；到达后由派对画面画，过换图延迟才换成新棋子；落回后棋盘格显示新棋子。
    /// 到达时刻按离触发格的距离在这里另算。信息栏与横幅的件数等于已换图的件数，进度卡全程不变。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyUpgradesPiecesAsTheWaveArrives() => Run(OnPartyBoard(FastParty(), PartyWaveSteps));

    private static IEnumerator PartyWaveSteps(IMergeBoardSession session)
    {
        var config = MergePartyShowConfigMgr.Instance.Config;
        var before = session.State.Cells.ToArray();
        string progress = ProgressCardText();
        var board = StartParty(session);
        var after = session.State.Cells.ToArray();
        // 棋盘 7 列 9 行，声波走到最远的棋盘角（格心再往外半格）用完配置的时长。
        int x = PARTY_AT % 7, y = PARTY_AT / 7;
        float radius = Mathf.Sqrt(Mathf.Pow(Mathf.Max(x, 6 - x) + 0.5f, 2) + Mathf.Pow(Mathf.Max(y, 8 - y) + 0.5f, 2));
        var upgrades = Enumerable.Range(0, before.Length).Where(cell => cell is not (PARTY_FROM or PARTY_AT) && before[cell] != after[cell])
            .Select(cell => (Cell: cell, Arrival: config.WaveStartSeconds + config.WaveSeconds *
                new Vector2(cell % 7 - x, cell / 7 - y).magnitude / radius)).OrderBy(item => item.Arrival).ToArray();
        Assert.That(upgrades, Has.Length.EqualTo(PARTY_COUNT), "升级 12 件");

        var counts = new HashSet<int>();
        while (!board.Idle)
        {
            float age = board.Party?.Age ?? -1;
            // 声波到达后，棋子由派对画面跳起换图，这么久之后交还给棋盘格。
            float settle = board.Party?.Settings.SettleSeconds ?? 0;
            var drawn = PartyPieces();
            foreach (var (cell, arrival) in upgrades)
            {
                string old = TbMergePieceIcon(before[cell]), upgraded = TbMergePieceIcon(after[cell]);
                float since = age - arrival;
                // 离边界不到 1 毫秒的帧两种都可能，不判。
                if (Mathf.Abs(since) < 0.001f || Mathf.Abs(since - settle) < 0.001f || Mathf.Abs(since - config.SwapDelaySeconds) < 0.001f)
                    continue;
                bool playing = since > 0 && since < settle;
                Assert.That(IconName(cell), Is.EqualTo(since < 0 ? old : playing ? null : upgraded), $"派对 {age:0.000} 秒，格 {cell} 的棋盘格");
                if (!playing)
                    continue;
                var center = Find($"MergeCell{cell}").transform.position;
                var nearest = drawn.OrderBy(image => (image.transform.parent.position - center).sqrMagnitude).First();
                Assert.That(nearest.sprite.name, Is.EqualTo(since < config.SwapDelaySeconds ? old : upgraded), $"派对 {age:0.000} 秒，格 {cell} 跳起的棋子");
            }
            if (upgrades.All(item => Mathf.Abs(age - item.Arrival - config.SwapDelaySeconds) >= 0.001f))
            {
                int count = upgrades.Count(item => age > item.Arrival + config.SwapDelaySeconds);
                counts.Add(count);
                Assert.That(Shown("m_textGuideNote"), Is.EqualTo(G.R(TEXT_PARTY_NOTE, count)), $"派对 {age:0.000} 秒的信息栏件数");
                if (count > 0)
                    Assert.That(Shown("m_textPartyCount"), Is.EqualTo(count.ToString()), $"派对 {age:0.000} 秒的横幅件数");
            }
            Assert.That(ProgressCardText(), Is.EqualTo(progress), "进度卡不变");
            yield return null;
        }
        Assert.That(counts.Min() == 0 && counts.Max() == PARTY_COUNT && counts.Count > 2, Is.True, "件数随声波从 0 逐步增加到全部");
        AssertPartyGone(session, "播完后");
    }

    /// <summary>派对中整盘不可操作：棋子拖不动，不能交付，打不开背包和商城。</summary>
    [UnityTest]
    public IEnumerator PartyLocksTheBoard() => Run(OnPartyBoard(FastParty(), PartyLockSteps, needs: new[] { 304 }));

    private static IEnumerator PartyLockSteps(IMergeBoardSession session)
    {
        var deliver = Find(Find("MergeOrder0"), "m_btnDeliver").GetComponent<Button>();
        var board = StartParty(session);
        yield return WaitFor(() => board.Party is { Count: > 0 }, "有棋子升级", 5);
        yield return DragAway(session, false, "派对中");
        deliver.onClick.Invoke();
        Assert.That(session.State.OrderDone[0], Is.False, "派对中不能交付");
        Find("m_btnBag").GetComponent<Button>().onClick.Invoke();
        Assert.That(GameModule.UIModule.GetWindow<MergeBackpackUI>(), Is.Null, "派对中打不开背包");
        Find("m_btnShop").GetComponent<Button>().onClick.Invoke();
        Assert.That(GameModule.UIModule.GetWindow<MergeShopUI>(), Is.Null, "派对中打不开商城");
        Assert.That(board.Idle, Is.False, "操作之后派对照常在播");
    }

    /// <summary>界面音效的 4 个声道都被别的音效占着时开派对：顶掉一条，派对的声音照常播，棋盘音乐照常停。</summary>
    [UnityTest]
    public IEnumerator PartyIsHeardWhenEveryChannelIsBusy() => Run(OnPartyBoard(FastParty(), PartyBusySteps));

    private static IEnumerator PartyBusySteps(IMergeBoardSession session)
    {
        const int channels = 4, wind = 1100300;
        string clip = SoundConfigMgr.Instance.GetOrDefault(wind).Location;
        int Busy() => Object.FindObjectsOfType<AudioSource>().Count(source => source.isPlaying && source.clip != null && source.clip.name == clip);
        yield return WaitFor(() => Lobby(session) is { isPlaying: true } lobby &&
            Object.FindObjectsOfType<AudioSource>().All(source => source == lobby || !source.isPlaying), "之前的音效播完");
        // 风声长 6 秒，盖过派对的起播。
        var fillers = Enumerable.Range(0, channels).Select(_ => SoundConfigMgr.Instance.Play(wind, DGame.AudioType.UISound, false)).ToArray();
        try
        {
            Assert.That(SoundConfigMgr.Instance.Play(wind, DGame.AudioType.UISound, false), Is.Null, "声道已占满");
            yield return WaitFor(() => Busy() == channels, "4 条都在播", 1);
            var board = StartParty(session);
            yield return WaitFor(() => board.Party is { Age: >= 0 }, "派对起播", 5);
            yield return WaitFor(PartySounds, "派对的声音在播", 1);
            Assert.That(Busy(), Is.EqualTo(channels - 1), "只顶掉一条");
            Assert.That(Lobby(session).isPlaying, Is.False, "派对中棋盘音乐停着");
        }
        finally
        {
            foreach (var filler in fillers)
                filler?.Stop();
        }
        yield return WaitForIdle();
        AssertPartyGone(session, "播完后");
    }

    /// <summary>派对中切后台：直接显示结果，画面和派对的声音收起，棋盘音乐恢复。</summary>
    [UnityTest]
    public IEnumerator PartySettlesWhenTheAppIsPaused() => Run(OnPartyBoard(FastParty(), session => PartyInterruptSteps(session, "切后台", () =>
    {
        SimulatePause(true);
        SimulatePause(false);
    })));

    /// <summary>派对中读档（与联机快照恢复走同一个恢复事件）：直接显示存档，画面和派对的声音收起，棋盘音乐恢复。</summary>
    [UnityTest]
    public IEnumerator PartySettlesWhenTheStateIsRestored() => Run(OnPartyBoard(FastParty(), session =>
    {
        ClickButton(Find("m_btnSave").GetComponent<Button>());
        return PartyInterruptSteps(session, "读档恢复", () => s_sessionType.GetMethod("Load").Invoke(session, null));
    }));

    /// <summary>派对中关页：画面和派对的声音都收起。</summary>
    [UnityTest]
    public IEnumerator PartyEndsWhenThePageCloses() => Run(OnPartyBoard(FastParty(), PartyClosePageSteps));

    private static IEnumerator PartyInterruptSteps(IMergeBoardSession session, string what, Action exit)
    {
        yield return PlayUntilHalfway(session);
        exit();
        Assert.That(IntroBoard().Idle, Is.True, $"{what}：立即解锁");
        AssertBoard(session.State);
        yield return null;
        yield return null;
        AssertPartyGone(session, what);
        yield return WaitFor(() => Lobby(session) is { isPlaying: true } && !PartySounds(), $"{what}：棋盘音乐恢复，派对的声音停掉", 3);
        yield return DragAway(session, true, what);
    }

    private static IEnumerator PartyClosePageSteps(IMergeBoardSession session)
    {
        yield return PlayUntilHalfway(session);
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        Assert.That(PartyGraphics(), Is.Empty, "关页后没有残留");
        yield return WaitFor(() => !PartySounds(), "关页后派对的声音停掉", 3);
    }

    // 播到有棋子升级、还没升完：棋盘音乐停着，派对的声音在播。
    private static IEnumerator PlayUntilHalfway(IMergeBoardSession session)
    {
        yield return WaitFor(() => Lobby(session) is { isPlaying: true }, "棋盘音乐在响");
        // 上一条用例的派对可能刚播完，它的声音比缩短的画面长。
        yield return WaitFor(() => !PartySounds(), "之前派对的声音播完");
        var board = StartParty(session);
        yield return WaitFor(() => board.Party is { Count: > 0 }, "有棋子升级", 5);
        Assert.That(board.Party.Count, Is.LessThan(PARTY_COUNT), "还没升完");
        Assert.That(Lobby(session).isPlaying, Is.False, "派对中棋盘音乐停着");
        Assert.That(PartySounds(), Is.True, "派对的声音在播");
    }

    // 把 62 格的棋子拖到空着的 61 格。
    private static IEnumerator DragAway(IMergeBoardSession session, bool moves, string what)
    {
        int piece = session.State.Cells[62];
        var pointer = ScreenPointer.Press(CellCenter(62));
        pointer.MoveTo(CellCenter(61));
        pointer.Release();
        Assert.That(session.State.Cells[61], Is.EqualTo(moves ? piece : 0), what + (moves ? "：可以拖动棋子" : "拖不动棋子"));
        yield return null;
    }

    /// <summary>同一页里第一场在几件棋子正跳起时被切后台打断，再开一场只升 1 件的：第二场全程只画它自己的一件。</summary>
    [UnityTest]
    public IEnumerator PartyAfterAnInterruptedOneShowsOnlyItsOwnPieces() => Run(OnPartyBoard(FastParty(), PartyAgainSteps));

    private static IEnumerator PartyAgainSteps(IMergeBoardSession session)
    {
        const int low = 2;
        var board = StartParty(session);
        yield return WaitFor(() => PartyPieces().Length >= 2, "几件棋子同时跳起", 5);
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitForIdle();
        AssertPartyGone(session, "打断后");

        Submit(session, MergeCommand.GmPutPiece(PARTY_FROM, 307, 0), "放一件 307");
        Submit(session, MergeCommand.GmPutPiece(low, 301, 0), "放一件 301");
        yield return WaitForIdle();
        var pointer = ScreenPointer.Press(CellCenter(PARTY_FROM), Find($"MergeCell{PARTY_FROM}"));
        pointer.MoveTo(CellCenter(PARTY_AT));
        pointer.Release();
        Assert.That(session.State.PartyLevels, Is.EqualTo(new[] { 7, 8 }), "合出 8 级，再触发一场");
        Assert.That(session.State.Cells[low], Is.EqualTo(303), "301 升到 3 级");

        int most = 0;
        while (!board.Idle)
        {
            most = Mathf.Max(most, PartyPieces().Length);
            Assert.That(most, Is.LessThanOrEqualTo(1), $"派对 {board.Party.Age:0.000} 秒只画这一场的 1 件");
            yield return null;
        }
        Assert.That(most, Is.EqualTo(1), "这一场的 1 件画过");
        AssertPartyGone(session, "第二场播完后");
    }

    // 派对画面里正在跳起的棋子。
    private static Image[] PartyPieces() => Object.FindObjectsOfType<Image>().Where(image => image.name == "m_imgPartyPiece").ToArray();

    /// <summary>派对途中画面出错：记录一次异常，整盘照样解锁并显示结果，画面、声音收起，音乐恢复。</summary>
    [UnityTest]
    public IEnumerator PartyUnlocksTheBoardWhenItFails() => Run(OnPartyBoard(FastParty(), PartyFailsSteps));

    private static IEnumerator PartyFailsSteps(IMergeBoardSession session)
    {
        yield return WaitFor(() => Lobby(session) is { isPlaying: true }, "棋盘音乐在响");
        var board = StartParty(session);
        yield return WaitFor(() => board.Party is { Count: > 0 }, "有棋子升级", 5);
        try
        {
            LogAssert.Expect(LogType.Exception, new Regex(nameof(MissingReferenceException)));
            Object.Destroy(Find("m_rimgPartySinger"));
            yield return WaitFor(() => board.Idle, "出错后整盘解锁", 1);
            yield return WaitFor(() => Exists("m_textError"), "弹出报错窗口");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<LogUI>();
        }
        yield return null;
        AssertPartyGone(session, "出错后");
        yield return WaitFor(() => Lobby(session).isPlaying && !PartySounds(), "棋盘音乐恢复，派对的声音停掉", 3);
    }

    /// <summary>没有可升级的棋子：派对照样播完全长，件数一直是 0。</summary>
    [UnityTest]
    public IEnumerator PartyPlaysWithNothingToUpgrade() => Run(OnPartyBoard(FastParty(), PartyWithNothingSteps,
        new Dictionary<int, (int, CellState)> { [PARTY_FROM] = (306, CellState.Normal), [PARTY_AT] = (306, CellState.Normal) }));

    private static IEnumerator PartyWithNothingSteps(IMergeBoardSession session)
    {
        var config = MergePartyShowConfigMgr.Instance.Config;
        var board = StartParty(session);
        float start = Time.time, last = -1;
        while (!board.Idle)
        {
            Assert.That(Shown("m_textGuideNote"), Is.EqualTo(G.R(TEXT_PARTY_NOTE, 0)), "信息栏件数为 0");
            if (board.Party is { Age: >= 0 } party)
            {
                last = party.Age;
                Assert.That(party.Count, Is.Zero);
                if (last > config.WaveStartSeconds)
                    Assert.That(Shown("m_textPartyCount"), Is.EqualTo("0"), "声波出发后横幅件数为 0");
            }
            yield return null;
        }
        Assert.That(Time.time - start, Is.GreaterThanOrEqualTo(config.StartDelaySeconds + config.TotalSeconds - 0.001f), "播完全长");
        Assert.That(last, Is.GreaterThan(config.WaveStartSeconds + config.WaveSeconds), "声波走完");
        AssertPartyGone(session, "播完后");
    }

    /// <summary>
    /// 第 0 单要升级出来的 503，第 1 单要合成出来的 307，第 2 单要的 304 开局就有。派对中前两单没有绿勾、特效，也不往前排；
    /// 格子底板在棋子显示出来后就垫上；升级出三件 503，只有留给第 0 单的那件（列在前）垫底，多出来的两件不垫。结束后两单各播一次反馈。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyDelaysDeliverableFeedback() =>
        Run(OnPartyBoard(FastParty(), PartyDeliverableSteps, needs: new[] { 503, 307, 304 }));

    private static IEnumerator PartyDeliverableSteps(IMergeBoardSession session)
    {
        const int upgraded = 15, ready = 3;
        int[] spares = { 5, 46 };
        yield return WaitForPlacement();
        var cards = Enumerable.Range(0, 3).Select(index => Find($"MergeOrder{index}")).ToArray();
        string[] InOrder() => cards.OrderBy(card => ((RectTransform)card.transform).anchoredPosition.x).Select(card => card.name).ToArray();
        var order = InOrder();
        Assert.That(order[0], Is.EqualTo("MergeOrder2"), "能交付的排最前");
        yield return WaitForBadges((ready, BADGE_READY));

        var board = StartParty(session);
        Assert.That(spares.Append(upgraded).Select(cell => session.State.Cells[cell]), Is.All.EqualTo(503), "逻辑已经升级");
        float mergedShown = -1, upgradedShown = -1;
        bool mergedReady = false, upgradedReady = false;
        int shots = 0;
        while (!board.Idle)
        {
            for (int index = 0; index < 2; index++)
            {
                Assert.That(Exists(cards[index], "m_btnDeliver") && Find(cards[index], "m_btnDeliver").activeInHierarchy, Is.False, $"派对中第 {index} 单没有交付按钮");
                Assert.That(ReadyEffects(cards[index]).Any(effect => effect.activeSelf), Is.False, $"派对中第 {index} 单没有特效");
            }
            Assert.That(InOrder(), Is.EqualTo(order), "派对中不重新排序");
            if (mergedShown < 0 && IconName(PARTY_AT) == TbMergePieceIcon(307))
                mergedShown = Time.time;
            if (upgradedShown < 0 && IconName(upgraded) == TbMergePieceIcon(503))
                upgradedShown = Time.time;
            var badges = ShownBadges();
            Assert.That(upgradedShown >= 0 || badges.All(badge => badge.Item1 != upgraded), Is.True, "升级前这一格没有底板");
            Assert.That(badges.Any(badge => spares.Contains(badge.Item1)), Is.False, "多出来的同款不垫底");
            mergedReady |= mergedShown >= 0 && badges.Contains((PARTY_AT, BADGE_READY));
            upgradedReady |= upgradedShown >= 0 && badges.Contains((upgraded, BADGE_READY));
            if (Shooting && shots < (mergedReady ? 1 : 0) + (upgradedReady ? 1 : 0))
                yield return Capture($"order-badge-party-{++shots}");
            yield return null;
        }
        Assert.That(mergedReady && upgradedReady, Is.True, "派对中，合成与升级出来的棋子显示后底板就是已凑齐");

        var plays = new int[2];
        var active = new bool[2];
        for (float until = Time.time + 1.5f; Time.time < until;)
        {
            for (int index = 0; index < 2; index++)
            {
                bool now = Find(cards[index], "m_goOrderReadyBurst").activeSelf;
                if (now && !active[index])
                    plays[index]++;
                active[index] = now;
            }
            yield return null;
        }
        Assert.That(plays, Is.EqualTo(new[] { 1, 1 }), "结束后两单各播一次");
        Assert.That(cards.All(card => Find(card, "m_btnDeliver").activeInHierarchy), Is.True, "结束后都能交付");
        yield return WaitForPlacement();
        Assert.That(InOrder(), Is.Not.EqualTo(order), "结束后重新排序");
        AssertPartyGone(session, "结束后");
    }

    /// <summary>
    /// 正式时长下，合到半遮罩格上，同时解开两个相邻遮罩、又掉落一件低级棋子到腾空的源格。两个遮罩同一帧翻开；派对过了配置的延迟就开始，
    /// 那时掉落还没落地；合成落地后源格先空着，掉落飞到才显示升级前的棋子，声波到达后才换成升级后的；解成半遮罩的两件不升级。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyStartsOnTimeAfterUnmaskAndDrop() => Run(OnPartyBoard(null, PartyWithDropSteps,
        new Dictionary<int, (int, CellState)>
        {
            [PARTY_FROM] = (306, CellState.Normal), [PARTY_AT] = (306, CellState.HalfMask), [38] = (404, CellState.Normal),
            [24] = (701, CellState.NormalMask), [32] = (702, CellState.NormalMask)
        }, drop: 501));

    private static IEnumerator PartyWithDropSteps(IMergeBoardSession session)
    {
        var config = MergePartyShowConfigMgr.Instance.Config;
        var board = StartParty(session);
        float start = Time.time, started = -1, landed = -1;
        bool landedFirst = false;
        var opened = new Dictionary<int, int>();
        Assert.That(new[] { PARTY_FROM, 24, 32 }.Select(cell => session.State.Cells[cell]), Is.EqualTo(new[] { 503, 701, 702 }),
            "掉落的一件升级，半遮罩里的不升级");
        Assert.That(new[] { 24, 32 }.All(cell => MaskActive(cell) && session.State.States[cell] == CellState.HalfMask), Is.True,
            "两格逻辑上已解成半遮罩，遮罩还没翻开");
        var seen = new List<string>();
        while (!board.Idle)
        {
            float age = board.Party?.Age ?? -1;
            string dropped = IconName(PARTY_FROM);
            if (IconName(PARTY_AT) == TbMergePieceIcon(307) && (seen.Count == 0 || seen[^1] != dropped))
                seen.Add(dropped);
            if (landed < 0 && dropped == TbMergePieceIcon(501))
                landed = age;
            if (started < 0 && age >= 0)
            {
                started = Time.time;
                landedFirst = seen.Contains(TbMergePieceIcon(501));
            }
            foreach (int cell in new[] { 24, 32 }.Where(cell => !opened.ContainsKey(cell) && !MaskActive(cell)))
                opened[cell] = Time.frameCount;
            yield return null;
        }
        Assert.That(opened[24], Is.EqualTo(opened[32]), "两个遮罩同一帧翻开");
        Assert.That(started - start, Is.GreaterThanOrEqualTo(config.StartDelaySeconds - 0.001f), "派对不早于配置的延迟");
        Assert.That(landedFirst, Is.False, "派对开始时掉落还没落地：不等前面播完");
        Assert.That(seen, Is.EqualTo(new[] { null, TbMergePieceIcon(501), null, TbMergePieceIcon(503) }), "源格：空着 → 掉落的棋子 → 跳起 → 升级后的棋子");
        Assert.That(landed, Is.LessThan(config.WaveStartSeconds), "掉落在声波出发前落地");
        AssertPartyGone(session, "播完后");
    }

    /// <summary>
    /// 声波先到、掉落还没落地：<paramref name="flying"/> 为真时掉落正在飞，立即停下；为假时前面有奖励遮罩、它的奖励和普通遮罩要依次播，
    /// 掉落还没起飞，之后也不再飞。每一帧源格上最多一件棋子，结束后是升级后的棋子。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyDrawsOnePieceWhenTheDropIsLate([Values] bool flying) => Run(OnPartyBoard(
        new MergePartyShowConfig
        {
            // 声波到达源格的时刻落在掉落飞行中途，或落在掉落本该起飞之前不远。
            StartDelaySeconds = 0.48f, WaveStartSeconds = flying ? 0.2f : 1.3f, WaveSeconds = 0.6f, SwapDelaySeconds = 0.2f,
            TotalSeconds = flying ? 1.9f : 3
        }, session => PartyLateDropSteps(session, flying),
        new Dictionary<int, (int, CellState)>
        {
            [PARTY_FROM] = (306, CellState.Normal), [PARTY_AT] = (306, CellState.Normal), [38] = (404, CellState.Normal),
            [24] = (404, flying ? CellState.Normal : CellState.RewardMask), [32] = (404, flying ? CellState.Normal : CellState.NormalMask)
        }, drop: 501));

    private static IEnumerator PartyLateDropSteps(IMergeBoardSession session, bool flying)
    {
        float scale = Time.timeScale;
        try
        {
            // 放慢游戏时间，载入画面占的真实时间不会把声波推迟到掉落落地之后。
            Time.timeScale = 0.3f;
            var board = StartParty(session);
            Assert.That(session.State.Cells[PARTY_FROM], Is.EqualTo(503), "掉落的一件升级");
            Vector2 center = Find($"MergeCell{PARTY_FROM}").transform.position;
            float half = Vector2.Distance(center, Find($"MergeCell{PARTY_AT}").transform.position) / 2;
            bool flew = false, jumped = false;
            while (!board.Idle)
            {
                var flights = Object.FindObjectsOfType<Image>().Where(image => image.name == "m_imgPiece" &&
                    image.GetComponentsInParent<Transform>().All(node => !node.name.StartsWith("MergeCell"))).ToArray();
                jumped |= PartyPieces().Length > 0;
                flew |= flights.Length > 0;
                if (jumped)
                    Assert.That(flights, Is.Empty, "声波到达后没有掉落在飞");
                // 落回后棋盘格显示升级后的棋子，派对画面里同样的一件叠在上面渐隐，算同一件。
                string shown = IconName(PARTY_FROM);
                var drawn = shown == TbMergePieceIcon(503) ? flights : PartyPieces().Concat(flights);
                int near = drawn.Count(image => Vector2.Distance(image.transform.position, center) < half) + (shown == null ? 0 : 1);
                Assert.That(near, Is.LessThanOrEqualTo(1), $"派对 {board.Party?.Age:0.000} 秒源格上最多一件棋子");
                Assert.That(shown, Is.Not.EqualTo(TbMergePieceIcon(501)), "掉落没有在声波到达前落地");
                yield return null;
            }
            Assert.That(jumped, Is.True, "源格的棋子由派对画面画过");
            Assert.That(flew, Is.EqualTo(flying), "掉落是否起飞过");
            AssertPartyGone(session, "播完后");
        }
        finally
        {
            Time.timeScale = scale;
        }
    }

    /// <summary>
    /// 三档屏幕：横幅停到订单区后，整块在画面内、铺满屏宽、不盖住棋盘格，标题和文字都在画面内。
    /// 截图目录存在时播完全程并按时刻取图，第三档另取一遍英文；否则查完就跳到终态。取图时约 45 秒，不取图约 15 秒。
    /// </summary>
    [UnityTest]
    public IEnumerator PartyBannerFitsEveryScreen()
    {
        return Run(Steps());

        IEnumerator Steps()
        {
            yield return LoadLogin();
            var language = GameModule.LocalizationModule.CurrentLanguage;
            try
            {
                foreach (var size in s_boardScreens)
                    yield return OnScreen(size, "");
                if (Shooting)
                {
                    GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
                    yield return OnScreen(s_boardScreens[^1], "-en");
                }
            }
            finally
            {
                GameModule.LocalizationModule.SetLanguage(language);
            }
        }

        IEnumerator OnScreen(Vector2Int size, string suffix)
        {
            var target = new RenderTexture(size.x, size.y, 24) { name = $"party-{size.x}x{size.y}{suffix}" };
            var cameras = Camera.allCameras;
            try
            {
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                yield return OnPartyBoard(null, session => ScreenSteps(session, target));
            }
            finally
            {
                foreach (var camera in cameras.Where(camera => camera != null))
                    camera.targetTexture = null;
                target.Release();
                Object.Destroy(target);
            }
        }

        IEnumerator ScreenSteps(IMergeBoardSession session, RenderTexture target)
        {
            var camera = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
            var board = StartParty(session);
            foreach (float at in new[] { 0.3f, 1.0f, 1.9f, 3.0f, 4.0f, 6.1f })
            {
                yield return WaitFor(() => board.Party != null && board.Party.Age >= at, $"派对 {at} 秒", 5);
                yield return CaptureTarget(target, $"{target.name}-{at:0.0}");
                if (at < 1.9f)
                    continue;
                if (at < 5)
                    AssertBannerFits(target, camera);
                if (!Shooting)
                    break;
            }
            if (!Shooting)
            {
                SimulatePause(true);
                SimulatePause(false);
            }
            yield return WaitForIdle();
            yield return null;
            yield return CaptureTarget(target, $"{target.name}-end");
        }

        void AssertBannerFits(RenderTexture target, Camera camera)
        {
            // 容一个像素的取整。
            var screen = new Rect(-1, -1, target.width + 2, target.height + 2);
            var banner = ScreenRect(Find("m_rectPartyWindow"), camera);
            Assert.That(banner.yMax, Is.LessThanOrEqualTo(screen.yMax), $"{target.name}：横幅上缘在画面内");
            Assert.That(banner.xMin <= 1 && banner.xMax >= target.width - 1, Is.True, $"{target.name}：横幅 {banner} 铺满屏宽");
            Assert.That(banner.yMin, Is.GreaterThanOrEqualTo(ScreenRect(Find("MergeCell0"), camera).yMax), $"{target.name}：横幅不盖住棋盘格");
            foreach (string text in new[] { "m_textPartyRibbon", "m_textPartyTitle", "m_textPartyFirst" })
                Assert.That(Contains(screen, ScreenRect(Find(text), camera)), Is.True, $"{target.name}：{text} {ScreenRect(Find(text), camera)} 在画面内");
        }
    }

    /// <summary>
    /// 打开样片棋盘，音乐开着，派对时长换成 <paramref name="times"/>（为空用正式的）。<paramref name="cells"/> 换掉整个棋盘，
    /// 其中奖励遮罩各给 4 金币；<paramref name="needs"/> 换成几张各要一件的订单，<paramref name="drop"/> 让合出的 307 必定掉落这件。
    /// </summary>
    private static IEnumerator OnPartyBoard(MergePartyShowConfig times, Func<IMergeBoardSession, IEnumerator> steps,
        Dictionary<int, (int Piece, CellState State)> cells = null, int[] needs = null, int drop = 0)
    {
        using var scope = times == null ? null : MergePartyShowConfigMgr.OverrideForTests(times);
        yield return LoadLogin();
        bool music = GameModule.AudioModule.MusicEnable;
        try
        {
            GameModule.AudioModule.MusicEnable = true;
            yield return OnPointerBoard(steps, Arrange);
        }
        finally
        {
            GameModule.AudioModule.MusicEnable = music;
        }

        void Arrange(MergeRules production, MergeRuleSources tables)
        {
            ArrangePartyBoard(production, tables);
            if (cells != null)
            {
                ArrangeCells(production, tables, index => cells.TryGetValue(index, out var cell) ? cell : (0, CellState.Empty));
                tables.InitialCells = tables.InitialCells.Select(cell => cell.State == CellState.RewardMask
                    ? new MergeInitialCell(cell.Id, cell.X, cell.Y, cell.PieceId, cell.State, 0, new[] { new RewardEntry(RewardType.Gold, 0, 4) })
                    : cell).ToArray();
            }
            if (needs != null)
            {
                int first = production.Orders.Keys.Max() + 1;
                tables.Orders = needs.Select((piece, index) =>
                    new MergeOrder(first + index, new[] { new PieceCount(piece, 1) }, Array.Empty<RewardEntry>())).ToArray();
                tables.Days = new[] { new MergeDay(1, Array.Empty<RewardEntry>(), tables.Orders.Select(order => order.Id).ToArray()) };
            }
            if (drop != 0)
                tables.Pieces = tables.Pieces.Select(piece => piece.Id == 307
                    ? WithRules(piece, new[] { new PieceDrop(drop, 1, false) }, piece.Emitter)
                    : piece).ToArray();
        }
    }

    /// <summary>拖出 307，触发派对。</summary>
    private static MergeBoardUI StartParty(IMergeBoardSession session)
    {
        var board = IntroBoard();
        var pointer = ScreenPointer.Press(CellCenter(PARTY_FROM), Find($"MergeCell{PARTY_FROM}"));
        pointer.MoveTo(CellCenter(PARTY_AT));
        pointer.Release();
        Assert.That(session.State.Cells[PARTY_AT], Is.EqualTo(307), "合出 7 级");
        Assert.That(session.State.PartyLevels, Is.EqualTo(new[] { 7 }), "触发派对");
        Assert.That(board.Idle, Is.False, "派对期间整盘锁定");
        return board;
    }

    // 派对结束或被打断之后：空闲、棋盘与逻辑一致、信息栏不再显示件数、画面没有残留。
    internal static void AssertPartyGone(IMergeBoardSession session, string when, MergeBoardUI board = null)
    {
        Assert.That((board ?? IntroBoard()).Idle, Is.True, $"{when}：整盘解锁");
        AssertBoard(session.State);
        Assert.That(PartyGraphics(), Is.Empty, $"{when}：没有残留画面");
        Assert.That(Find("m_textGuideNote", active: false).GetComponent<Text>().text ?? "",
            Does.Not.StartWith(G.R(TEXT_PARTY_NOTE, 0).Split('·')[0]), $"{when}：信息栏恢复");
    }

    private static string ProgressCardText() => Find(Find("MergeProgressCard"), "m_textProgress").GetComponent<Text>().text;

    internal static bool PartySounds() => Object.FindObjectsOfType<AudioSource>()
        .Any(source => source.isPlaying && source.clip != null && source.clip.name == PARTY_SOUND);
}
