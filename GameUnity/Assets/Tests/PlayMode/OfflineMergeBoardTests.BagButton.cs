using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// 背包按钮的柜门与光效（spec #382 A3–A7，票 #385）：拖着棋子悬停在背包上时开门、悬停光效在播；移开、松手、中断后关门、光效收起；
/// 存入成功播一次存入光效，满包被拒只有原提示。手势经实际输入模块（<see cref="VirtualTouch"/>）分发；
/// 三档屏幕连拍走 <see cref="ScreenPointer"/>（相机画到 RenderTexture，与 BoardScreens 相同）。
/// “在播”= 光效节点激活且粒子存活（UIParticle 下 <c>isPlaying</c> 恒为 false，见 #382 编排者修订 1）。
/// 背包打开时压暗层上的入口替身（A8–A11，票 #386）：与真实按钮重合、开门、计数同源，点它或任一关闭路径关闭背包后真实按钮关门。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string BAG_DOOR_CLOSED = "i_s_bag01", BAG_DOOR_OPEN = "i_s_bag02";
    private const string BAG_HOVER_FX = "m_goBagDropReady", BAG_STORE_FX = "m_goBagStore";
    // 受控棋盘（7 列）：第 4 行前五格是同种产品，第 30 格留给气泡，其余为空格；背包 3 格、不能扩容。
    private static readonly int[] s_bagFxPieces = { 21, 22, 23, 24, 25 };
    private const int BAG_FX_BUBBLE = 30;

    /// <summary>
    /// A3：拖到背包上开门、悬停光效在播；在背包内连续移动数帧，光效 <c>time</c> 单调增加（没有重播）；
    /// 移开后关门、光效未激活；再移入只有一个悬停实例在播；移开松手后关门。
    /// </summary>
    [UnityTest]
    public IEnumerator BagButtonOpensAndGlowsWhileAPieceHoversOverIt() =>
        Run(OnPointerBoard(BagHoverSteps, ArrangeBagFxBoard));

    private static IEnumerator BagHoverSteps(IMergeBoardSession session)
    {
        var bag = Find("m_btnBag");
        var center = ScreenCenter(bag);
        var size = ScreenSize(bag);
        int piece = s_bagFxPieces[0];
        AssertBagIdle("打开棋盘");
        using var touch = new VirtualTouch();

        yield return LiftPiece(touch, piece, "拖到背包前");
        AssertBagIdle("拿起后还在棋盘上");

        // 移入与采样期间每帧固定推进 1/CAPTURE_FPS 秒游戏时间（与 A4、A7 同一口径），采样窗口不受 Editor 负载影响。
        const float frame = 1f / CAPTURE_FPS;
        Time.captureDeltaTime = frame;
        try
        {
            yield return touch.Move(1, center);
            AssertBagHover("拖到背包上");
            var loop = LongestParticle(BAG_HOVER_FX);
            var times = new List<float>();
            int start = Time.frameCount;
            for (int i = 0; i < 6; i++)
            {
                yield return touch.Move(1, center + new Vector2((i % 3 - 1) * size.x * 0.2f, (i % 2 * 2 - 1) * size.y * 0.2f));
                AssertBagHover($"背包内第 {i + 1} 次移动");
                times.Add(loop.time);
            }
            float elapsed = (Time.frameCount - start) * frame;
            Debug.Log($"[BagHover] {loop.name} time {string.Join(" ", times.Select(time => time.ToString("0.000")))}，游戏时间 {elapsed:0.000}s");
            Assert.That(elapsed, Is.LessThan(loop.main.duration), "采样在一个循环周期内");
            for (int i = 1; i < times.Count; i++)
                Assert.That(times[i], Is.GreaterThan(times[i - 1]), $"悬停光效 time 单调增加（第 {i + 1} 帧没有重播）");
        }
        finally
        {
            Time.captureDeltaTime = 0;
        }

        yield return touch.Move(1, CellCenter(piece));
        AssertBagIdle("移开背包");

        yield return touch.Move(1, center);
        AssertBagHover("再移入");
        var alive = bag.GetComponentsInChildren<ParticleSystem>().Where(Alive).ToArray();
        Assert.That(alive.All(particle => particle.transform.IsChildOf(Find(BAG_HOVER_FX).transform)), Is.True,
            "再移入：在播的粒子都属于唯一的悬停实例");
        yield return CaptureSettled("bag-fx-hover");

        yield return touch.Move(1, CellCenter(piece));
        yield return touch.Release(1);
        AssertBagIdle("移开后松手");
        yield return WaitSettled();
        Assert.That(session.State.Backpack, Is.Empty, "移开后松手不入包");
    }

    /// <summary>
    /// A4：松手入包后首次观察：悬停光效未激活、存入光效在播且最长的粒子系统（起播延迟 + 时长）从头播放，计数加一，关门；
    /// 紧接着第二次存入（上一次的存入光效还在播、该系统 time 已过一帧）同样满足，且 time 回落到一帧以内（重播）。
    /// 两次存入期间每帧固定推进 1/<see cref="CAPTURE_FPS"/> 秒游戏时间，判据不受实际帧长影响。入包照旧没有音效和触感（A2）。
    /// </summary>
    [UnityTest]
    public IEnumerator BagStoreGlowPlaysOnceAfterASuccessfulStore() =>
        Run(OnLoggedBoard(ArrangeBagFxBoard, BagStoreSteps));

    private static IEnumerator BagStoreSteps(IMergeBoardSession session, FeedbackLog log)
    {
        int capacity = session.State.BackpackCapacity;
        var mark = log.Mark();
        using var touch = new VirtualTouch();
        const float frame = 1f / CAPTURE_FPS;
        Time.captureDeltaTime = frame;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                string what = $"第 {i + 1} 次存入";
                int cell = s_bagFxPieces[i];
                int piece = session.State.Cells[cell];
                yield return HoverBag(touch, cell, what);
                var store = LongestParticle(BAG_STORE_FX);
                float previous = store.time;
                if (i > 0)
                {
                    // 悬停片刻，让上一次的存入光效越过最长系统的起播延迟与时长：没有重播时 time 停在一帧以上。
                    yield return Frames(CAPTURE_FPS / 6);
                    previous = store.time;
                    Assert.That(BagEffectPlaying(BAG_STORE_FX), Is.True, $"{what}前：上一次的存入光效还在播");
                    Assert.That(previous, Is.GreaterThan(frame), $"{what}前：{store.name} time 已过一帧");
                }
                yield return touch.Release(1);
                Debug.Log($"[BagStore] {what}：松手前 {store.name} time {previous:0.000}，松手后 {store.time:0.0000}");
                Assert.That(Exists(BAG_HOVER_FX), Is.False, $"{what}：悬停光效未激活");
                Assert.That(BagEffectPlaying(BAG_STORE_FX), Is.True, $"{what}：存入光效在播");
                Assert.That(store.time, Is.LessThanOrEqualTo(frame + 1e-4f), $"{what}：存入光效从头播放（time 不超过一帧）");
                Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_CLOSED), $"{what}：关门");
                Assert.That(session.State.Backpack.Last(), Is.EqualTo(piece), $"{what}：棋子入包");
                Assert.That(Shown("m_textBagCount"), Is.EqualTo($"{i + 1}/{capacity}"), $"{what}：计数加一");
            }
        }
        finally
        {
            Time.captureDeltaTime = 0;
        }
        yield return WaitFor(() => !Exists(BAG_STORE_FX), "存入光效播完收起", 3);
        yield return WaitSettled();
        yield return Frames(10);
        Assert.That(log.CountSince(mark), Is.Zero, "入包照旧没有音效和触感");
    }

    /// <summary>A5：背包满时松手：原有满包提示与满包拒绝声，存入光效未激活，关门，棋子回原格。</summary>
    [UnityTest]
    public IEnumerator BagFullDropShowsNoStoreGlow() =>
        Run(OnLoggedBoard(ArrangeFullBagBoard, BagFullSteps));

    private static IEnumerator BagFullSteps(IMergeBoardSession session, FeedbackLog log)
    {
        var start = session.State;
        using var touch = new VirtualTouch();
        yield return HoverBag(touch, POINTER_A, "第一枚");
        yield return touch.Release(1);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { start.Cells[POINTER_A] }), "第一枚入包，背包满");
        yield return WaitSettled();
        yield return WaitFor(() => !Exists(BAG_STORE_FX), "第一枚的存入光效播完收起", 3);

        var mark = log.Mark();
        yield return HoverBag(touch, POINTER_B, "满包");
        yield return touch.Release(1);
        AssertBagIdle("满包松手");
        Assert.That(Exists(BAG_STORE_FX), Is.False, "满包：存入光效未激活");
        yield return WaitForTip(TEXT_BAG_FULL, "背包已满的原提示");
        yield return WaitSettled();
        Assert.That(session.State.Cells[POINTER_B], Is.EqualTo(start.Cells[POINTER_B]), "满包：棋子留在原格");
        Assert.That(Exists(Find($"MergeCell{POINTER_B}"), "m_rectItem"), Is.True, "满包：棋子收拢回原格");
        Assert.That(session.State.Backpack, Has.Count.EqualTo(1), "满包：背包不变");
        Assert.That(Exists(BAG_STORE_FX), Is.False, "满包：之后也没有存入光效");
        yield return AssertCueSounds(log, mark, MergeSoundCause.BagFullRejected, SOUND_BAG_FULL_REJECT, 1, "拖入满包");
        yield return CaptureSettled("bag-fx-full");
    }

    /// <summary>
    /// A6：悬停中切后台、服务器纠正（恢复事件）、打开戳破确认：每次都关门，两个光效都不在播（前两种中断前先存入一枚，存入光效在播）；
    /// 旧指针之后抬手不入包。悬停中关闭棋盘、背包打开时关闭棋盘，再打开都是关门、没有光效，也没有背包窗口。
    /// </summary>
    [UnityTest]
    public IEnumerator BagHoverClearsWhenTheDragIsInterrupted() =>
        Run(OnPointerBoard(BagInterruptSteps, ArrangeBagFxBoard));

    private static IEnumerator BagInterruptSteps(IMergeBoardSession session)
    {
        using var touch = new VirtualTouch();
        yield return PutBubble(session, BAG_FX_BUBBLE);
        int next = 0;

        IEnumerator Background()
        {
            SimulatePause(true);
            SimulatePause(false);
            yield break;
        }

        IEnumerator ServerCorrection()
        {
            DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
            yield break;
        }

        // 弹窗打开时检查，关掉弹窗后旧指针才抬手。
        IEnumerator PopConfirm()
        {
            yield return touch.Tap(3, ScreenCenter(Find("m_btnPopBubble")));
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.True, "打开戳破确认");
            yield return null;
            AssertBagIdle("戳破确认");
            yield return ClickDetailButton(Find("m_btnCancelBubble"));
        }

        var interrupts = new (string Name, bool Store, Func<IEnumerator> Run)[]
        {
            ("切后台", true, Background),
            ("服务器纠正", true, ServerCorrection),
            ("戳破确认", false, PopConfirm),
        };
        foreach (var (interrupt, storing, run) in interrupts)
        {
            yield return WaitForIdle();
            if (storing)
            {
                yield return HoverBag(touch, s_bagFxPieces[next], $"{interrupt}前存入");
                yield return touch.Release(1);
                next++;
            }
            else
            {
                yield return WaitFor(() => !Exists(BAG_STORE_FX), "上次存入光效播完收起", 3);
                // 纠正清掉了选中，打开戳破确认前重新选中气泡。
                yield return Tap(BAG_FX_BUBBLE);
            }
            yield return HoverBag(touch, s_bagFxPieces[next], interrupt);
            if (storing)
                Assert.That(BagEffectPlaying(BAG_STORE_FX), Is.True, $"{interrupt}前存入光效在播");
            int stored = session.State.Backpack.Count;
            yield return run();
            yield return null;
            AssertBagIdle(interrupt);
            yield return touch.Release(1);
            AssertBagIdle($"{interrupt}后旧指针抬手");
            Assert.That(session.State.Backpack, Has.Count.EqualTo(stored), $"{interrupt}：旧指针抬手不入包");
            yield return WaitSettled();
        }

        // 悬停中、存入光效在播时关闭棋盘，再打开。
        yield return HoverBag(touch, s_bagFxPieces[next], "关闭棋盘前存入");
        yield return touch.Release(1);
        yield return HoverBag(touch, s_bagFxPieces[next + 1], "关闭棋盘");
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return null;
        yield return touch.Release(1);
        yield return ReopenBoard(session, "悬停中关闭棋盘再打开");

        // 背包打开时关闭棋盘，再打开。
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists(nameof(MergeBackpackUI)), "打开背包");
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return null;
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, "关闭棋盘一并关掉背包");
        yield return ReopenBoard(session, "背包打开时关闭棋盘再打开");
    }

    private static IEnumerator ReopenBoard(IMergeBoardSession session, string what)
    {
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
        yield return OpenBoard(session);
        yield return WaitForIdle();
        AssertBagIdle(what);
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, $"{what}：没有背包窗口");
    }

    /// <summary>
    /// A7：三档屏幕上取悬停（进入后 0、0.25、0.5、1 秒）与存入（松手后 0、0.05、0.1、0.2、0.4 秒）连拍；
    /// 两个光效的父节点链上没有遮罩或裁切。图存为 <c>bag-fx-{宽}x{高}-hover|store-{秒}</c>，与 bag-btn-02/03 并排比较。
    /// </summary>
    [UnityTest]
    public IEnumerator BagGlowSequencesOnEveryScreen() => Run(BagGlowScreens());

    private static IEnumerator BagGlowScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("bag-fx", target => OnPointerBoard(_ => BagGlowScreenSteps(target), ArrangeBagFxBoard));
    }

    /// <summary>
    /// 依次在每档屏幕上把全部相机画到 RenderTexture（名为 <c>{prefix}-{宽}x{高}</c>）并执行 <paramref name="steps"/>；
    /// 每档结束先执行 <paramref name="cleanup"/>，再还原相机、释放纹理。
    /// </summary>
    private static IEnumerator OnEveryScreen(string prefix, Func<RenderTexture, IEnumerator> steps, Action cleanup = null)
    {
        foreach (var size in s_boardScreens)
        {
            var target = new RenderTexture(size.x, size.y, 24) { name = $"{prefix}-{size.x}x{size.y}" };
            var cameras = Camera.allCameras;
            try
            {
                foreach (var camera in cameras)
                    camera.targetTexture = target;
                yield return null;
                yield return steps(target);
            }
            finally
            {
                cleanup?.Invoke();
                foreach (var camera in cameras.Where(camera => camera != null))
                    camera.targetTexture = null;
                target.Release();
                Object.Destroy(target);
            }
        }
    }

    private static IEnumerator BagGlowScreenSteps(RenderTexture target)
    {
        string name = target.name;
        var bag = Find("m_btnBag");
        var camera = bag.GetComponentInParent<GraphicRaycaster>().eventCamera;
        foreach (string effect in new[] { BAG_HOVER_FX, BAG_STORE_FX })
        {
            var node = Find(effect, active: false);
            Assert.That(node.GetComponentsInParent<RectMask2D>(true), Is.Empty, $"{name}：{effect} 不在 RectMask2D 下");
            Assert.That(node.GetComponentsInParent<Mask>(true), Is.Empty, $"{name}：{effect} 不在 Mask 下");
        }
        Debug.Log($"[BagGlow] {name} bag={ScreenRect(bag, camera)}");

        // 读回整张纹理一次约 0.1 秒，按真实时间连拍取不到 0.05 秒的间隔：连拍期间每帧固定推进 1/60 秒游戏时间（粒子与补间都按它走）。
        Time.captureDeltaTime = 1f / CAPTURE_FPS;
        try
        {
            yield return null;
            int cell = s_bagFxPieces[0];
            var pointer = ScreenPointer.Press(CellCenter(cell), Find($"MergeCell{cell}"));
            pointer.MoveTo(CellCenter(cell) + Vector2.down * ScreenSize(Find($"MergeCell{cell}")).y / 2);
            pointer.MoveTo(ScreenCenter(bag));
            AssertBagHover($"{name}：拖到背包上");
            yield return CaptureTargetFrames(target, $"{name}-hover", 0f, 0.25f, 0.5f, 1f);
            pointer.Release();
            Assert.That(BagEffectPlaying(BAG_STORE_FX), Is.True, $"{name}：存入光效在播");
            yield return CaptureTargetFrames(target, $"{name}-store", 0f, 0.05f, 0.1f, 0.2f, 0.4f);
        }
        finally
        {
            Time.captureDeltaTime = 0;
        }
        yield return WaitSettled();
    }

    /// <summary>
    /// A8（含 A11 取图）：三档屏幕打开背包，替身根节点与 <c>m_btnBag</c> 的屏幕矩形四边偏差不超过 1 像素；按钮中心射线命中替身；
    /// 替身和真实按钮都是开门图，计数一致；图存为 <c>bag-entry-{宽}x{高}-mask</c>，与 bag-btn-04 并排比较。
    /// 柜体不挡替身，见 <see cref="AssertCabinetClearsEntry"/>。点替身关闭背包，真实按钮关门。
    /// </summary>
    [UnityTest]
    public IEnumerator BackpackHighlightsTheBagButtonAboveTheMask() => Run(BagEntryScreens());

    private static IEnumerator BagEntryScreens()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("bag-entry", target => OnPointerBoard(_ => BagEntryScreenSteps(target), ArrangeBagFxBoard),
            () => GameModule.UIModule.CloseWindow<MergeBackpackUI>());
    }

    private static IEnumerator BagEntryScreenSteps(RenderTexture target)
    {
        string name = target.name;
        yield return DragToBag(s_bagFxPieces[0]);
        yield return WaitFor(() => !Exists(BAG_STORE_FX), "存入光效播完收起", 3);
        yield return OpenBackpack(name);
        var bag = Find("m_btnBag");
        var entry = Find("m_btnBagEntry");
        var camera = bag.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Rect real = ScreenRect(bag, camera), shown = ScreenRect(entry, camera);
        var cabinet = ScreenRect(Find("m_rectBagCabinet"), camera);
        Debug.Log($"[BagEntry] {name} bag={real} entry={shown} cabinet={cabinet}");
        Assert.That(shown.xMin, Is.EqualTo(real.xMin).Within(1), $"{name}：替身左沿");
        Assert.That(shown.xMax, Is.EqualTo(real.xMax).Within(1), $"{name}：替身右沿");
        Assert.That(shown.yMin, Is.EqualTo(real.yMin).Within(1), $"{name}：替身下沿");
        Assert.That(shown.yMax, Is.EqualTo(real.yMax).Within(1), $"{name}：替身上沿");
        Assert.That(ExecuteEvents.GetEventHandler<IPointerClickHandler>(RaycastTop(ScreenCenter(bag))), Is.EqualTo(entry),
            $"{name}：按钮中心命中替身");
        Assert.That(Shown("m_textBagEntryCount"), Is.EqualTo(Shown("m_textBagCount")), $"{name}：替身计数与按钮一致");
        AssertCabinetClearsEntry(target, cabinet, shown);
        yield return CaptureSettled($"{name}-mask", target: target);

        yield return ClickDetailButton(entry);
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, $"{name}：点替身关闭背包");
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_CLOSED), $"{name}：关闭背包后关门");
    }

    /// <summary>
    /// 短屏背包（spec #513 V9、V10）：1080×1920 下柜体底边高出替身至少 16、顶边距安全区上沿至少 40（该档 1 设计像素 = 1 像素）；
    /// 两档长屏本来就不挡，柜体矩形与改动前实测（#517）相差不超过 1 像素。
    /// </summary>
    private static void AssertCabinetClearsEntry(RenderTexture target, Rect cabinet, Rect entry)
    {
        const float rounding = .1f;
        if (target.height == 1920)
        {
            float safeTop = Screen.safeArea.yMax * target.height / Screen.height;
            Assert.That(cabinet.yMin - entry.yMax, Is.GreaterThanOrEqualTo(16 - rounding), $"{target.name}：柜体底边与替身的间距");
            Assert.That(safeTop - cabinet.yMax, Is.GreaterThanOrEqualTo(40 - rounding), $"{target.name}：柜体顶部留白");
            return;
        }
        var before = target.height == 2400 ? new Rect(46, 356, 987, 1688) : new Rect(51.96f, 374.59f, 1114.94f, 1906.82f);
        Assert.That(Vector2.Distance(cabinet.min, before.min), Is.LessThanOrEqualTo(1), $"{target.name}：柜体左下角不变");
        Assert.That(Vector2.Distance(cabinet.max, before.max), Is.LessThanOrEqualTo(1), $"{target.name}：柜体右上角不变");
    }

    /// <summary>
    /// A9：背包内取出、扩容后替身计数与棋盘页按钮一致；背包打开期间服务器纠正（读回取出前的存档，走同一恢复事件）后，
    /// 替身仍在、开门，计数等于纠正后的状态，真实按钮仍为开门图。
    /// </summary>
    [UnityTest]
    public IEnumerator BackpackHighlightCountFollowsTakesAndExpands() =>
        Run(OnPointerBoard(BagEntryCountSteps, ArrangeExpandableBag));

    private static IEnumerator BagEntryCountSteps(IMergeBoardSession session)
    {
        yield return DragToBag(s_bagFxPieces[0]);
        yield return DragToBag(s_bagFxPieces[1]);
        yield return OpenBackpack("存入两枚后打开");
        AssertEntryCount(session, "2/3", "打开");
        s_sessionType.GetMethod("Save").Invoke(session, null);

        yield return ClickDetailButton(BagSlot(0, "m_btnPiece"));
        yield return WaitForPresentation(session);
        AssertEntryCount(session, "1/3", "取出");
        yield return ClickDetailButton(BagSlot(3, "m_btnExpand"));
        AssertEntryCount(session, "1/4", "扩容");

        s_sessionType.GetMethod("Load").Invoke(session, null);
        yield return null;
        yield return WaitForIdle();
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.True, "纠正后背包仍在");
        AssertEntryOpen("纠正后");
        AssertEntryCount(session, "2/3", "纠正后");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
    }

    private static void AssertEntryCount(IMergeBoardSession session, string expected, string what)
    {
        var state = session.State;
        Assert.That($"{state.Backpack.Count}/{state.BackpackCapacity}", Is.EqualTo(expected), $"{what}：逻辑状态");
        Assert.That(Shown("m_textBagEntryCount"), Is.EqualTo(expected), $"{what}：替身计数");
        Assert.That(Shown("m_textBagCount"), Is.EqualTo(expected), $"{what}：棋盘页按钮计数");
    }

    /// <summary>A9 的受控棋盘：A3–A7 的棋盘改为背包 3 格、可扩容到 5 格，钻石够扩容。</summary>
    private static void ArrangeExpandableBag(MergeRules production, MergeRuleSources tables)
    {
        ArrangeBagFxBoard(production, tables);
        tables.Settings = BagSettings(production.Settings, 3, 5, 100);
        tables.BackpackExpansions = new[] { new MergeBackpackExpansion(4, 5), new MergeBackpackExpansion(5, 5) };
    }

    /// <summary>
    /// A10：关闭键、Esc、详情页“前往商城”关闭背包后，真实按钮都是关门图；从背包打开合成链详情时，替身位置的射线命中详情而不是替身。
    /// </summary>
    [UnityTest]
    public IEnumerator BagButtonClosesOnEveryBackpackExit() =>
        Run(OnPointerBoard(BagExitSteps, ArrangeBackpackJourney));

    private static IEnumerator BagExitSteps(IMergeBoardSession session)
    {
        yield return WaitFor(() => session.State.ShelfRevision > 0, "首批货架已生成");
        yield return DragToBag(29);
        Assert.That(session.State.Backpack, Is.EqualTo(new[] { 901 }));

        yield return OpenBackpack("关闭键");
        yield return ClickDetailButton(Find("m_btnCloseBag"));
        AssertBackpackExited("关闭键");

        yield return OpenBackpack("Esc");
        yield return PressBoardEscape();
        AssertBackpackExited("Esc");

        yield return OpenBackpack("前往商城");
        var center = ScreenCenter(Find("m_btnBagEntry"));
        yield return WaitForIcons(session);
        yield return OpenBagDetail(0, 901);
        Assert.That(RaycastTop(center).transform.IsChildOf(Find(nameof(MergePieceDetailUI)).transform), Is.True,
            "详情盖住替身，射线命中详情");
        AssertEntryOpen("详情打开时");
        yield return ClickDetailButton(Find("m_btnDetailGoShop"));
        yield return WaitFor(() => !DetailShown() && Exists(nameof(MergeShopUI)), "详情退场并打开商城");
        AssertBackpackExited("前往商城");
        yield return CloseShop();
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_CLOSED), "关商城回到棋盘：关门");
    }

    private static void AssertBackpackExited(string what)
    {
        Assert.That(Exists(nameof(MergeBackpackUI)), Is.False, $"{what}：背包关闭");
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_CLOSED), $"{what}：真实按钮关门");
    }

    /// <summary>点棋盘页背包按钮打开背包，替身与真实按钮都是开门图。</summary>
    private static IEnumerator OpenBackpack(string what)
    {
        yield return ClickDetailButton(Find("m_btnBag"));
        yield return WaitFor(() => Exists("MergeBagSlot0"), $"{what}：打开背包");
        AssertEntryOpen(what);
    }

    private static void AssertEntryOpen(string what)
    {
        Assert.That(Find("m_imgBagEntryDoor").GetComponent<Image>().sprite.name, Is.EqualTo(BAG_DOOR_OPEN),
            $"{what}：替身开门图");
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_OPEN), $"{what}：真实按钮开门图");
    }

    private const int CAPTURE_FPS = 60;

    /// <summary>
    /// 在 <see cref="Time.captureDeltaTime"/> 固定为 1/<see cref="CAPTURE_FPS"/> 秒时，按游戏时间在 <paramref name="seconds"/> 各时刻取
    /// <paramref name="target"/>，存为 <c>{prefix}-{秒}</c>；0 秒是当前帧（显示后的第一帧）。
    /// </summary>
    private static IEnumerator CaptureTargetFrames(RenderTexture target, string prefix, params float[] seconds)
    {
        int frame = 0;
        foreach (float at in seconds)
        {
            int due = Mathf.RoundToInt(at * CAPTURE_FPS);
            for (; frame < due; frame++)
                yield return null;
            Debug.Log($"[CaptureSequence] {prefix}-{at:0.00} frame={frame}");
            yield return CaptureTarget(target, $"{prefix}-{at:0.00}");
            frame++;
        }
    }

    /// <summary>按下第 <paramref name="cell"/> 格的棋子，下移半格越过阈值拿起。</summary>
    private static IEnumerator LiftPiece(VirtualTouch touch, int cell, string what)
    {
        yield return touch.Press(1, CellCenter(cell));
        yield return touch.Move(1, CellCenter(cell) + Vector2.down * ScreenSize(Find($"MergeCell{cell}")).y / 2);
        Assert.That(Settling(), Is.True, $"{what}：拿起棋子");
    }

    /// <summary>拿起第 <paramref name="cell"/> 格的棋子，再移到背包按钮中心：开门、悬停光效在播。</summary>
    private static IEnumerator HoverBag(VirtualTouch touch, int cell, string what)
    {
        yield return LiftPiece(touch, cell, what);
        yield return touch.Move(1, ScreenCenter(Find("m_btnBag")));
        AssertBagHover($"{what}：拖到背包上");
    }

    private static void AssertBagHover(string what)
    {
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_OPEN), $"{what}：开门图");
        Assert.That(BagEffectPlaying(BAG_HOVER_FX), Is.True, $"{what}：悬停光效在播");
    }

    private static void AssertBagIdle(string what)
    {
        Assert.That(BagDoor(), Is.EqualTo(BAG_DOOR_CLOSED), $"{what}：关门图");
        Assert.That(BagEffectPlaying(BAG_HOVER_FX), Is.False, $"{what}：悬停光效不在播");
        Assert.That(BagEffectPlaying(BAG_STORE_FX), Is.False, $"{what}：存入光效不在播");
    }

    private static string BagDoor() => Find("m_imgBagDoor").GetComponent<Image>().sprite.name;

    /// <summary>光效在播：节点激活且有粒子系统存活。</summary>
    private static bool BagEffectPlaying(string effect) =>
        Exists(effect) && Find(effect).GetComponentsInChildren<ParticleSystem>().Any(Alive);

    private static bool Alive(ParticleSystem particle) => particle.IsAlive(false) || particle.particleCount > 0;

    /// <summary>光效里起播延迟加时长最长的粒子系统（连同未激活的节点找）。</summary>
    private static ParticleSystem LongestParticle(string effect) =>
        Find(effect, active: false).GetComponentsInChildren<ParticleSystem>(true)
            .OrderByDescending(particle => particle.main.startDelay.constantMax + particle.main.duration).First();

    /// <summary>A3–A7 的受控棋盘，见 <see cref="s_bagFxPieces"/> 处的说明。</summary>
    private static void ArrangeBagFxBoard(MergeRules production, MergeRuleSources tables)
    {
        tables.Settings = BagSettings(production.Settings, 3, 3, production.Settings.InitialDiamond);
        tables.BackpackExpansions = Array.Empty<MergeBackpackExpansion>();
        int product = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product).Min(piece => piece.Id);
        ArrangeCells(production, tables, index => s_bagFxPieces.Contains(index) ? (product, CellState.Normal) : (0, CellState.Empty));
    }
}
