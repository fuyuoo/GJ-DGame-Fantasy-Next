using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 明星日程（spec #434「PlayMode 用例」，票 #439）：每个模板一条用例。三档屏幕各开一局 GM 离线棋盘，经会话快进到模板所在的经营日：
/// 1080×2400 这一档停在只差最后一单，经界面交付后走完全程（操作、拍照、领取、新一天预告、次日订单底图），模板特有的重放与重载断言也在这一档；
/// 另两档订单已交完，走到结算为止。每档在日程入口与选择、拍照、结算画面核对按钮整体在安全区内并取图（<c>star-day{N}-{宽}x{高}-…</c>），
/// 在对白与操作镜头核对演出画面铺满整屏（<see cref="CoversScreen"/>）。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>快进停在目标日的哪一步。</summary>
    internal enum ForwardStop
    {
        /// <summary>目标日刚开始，一单未交。</summary>
        DayStart,
        /// <summary>只差最后一单，它要的棋子已摆在棋盘上。</summary>
        LastOrder,
        /// <summary>订单全部交完，日程就绪。</summary>
        AllOrders
    }

    /// <summary>
    /// 快进到第 <paramref name="day"/> 天：经会话直接提交 GM 放棋子、交付、拍照与领取，不走界面，离线与联机共用（联机夹具以 Develop 启动，接受 GM）。
    /// 日程日拍第一个选项，签名日附一键签名。棋盘页打开着时，表现按提交顺序排队，调用方用 <see cref="SkipForwardedPresentation"/> 跳到终态。
    /// </summary>
    internal static void FastForwardTo(IMergeBoardSession session, int day, ForwardStop stop = ForwardStop.DayStart)
    {
        var rules = session.Rules;
        Assert.That(day, Is.InRange(session.State.Day, rules.Days.Count), "快进只往后、不越过最后一个配置日");
        while (session.State.Day < day)
        {
            int today = session.State.Day;
            DeliverOrders(session, rules.Days[today - 1].OrderIds.Count);
            if (rules.Schedules.TryGetValue(today, out var schedule))
                Submit(session, MergeCommand.RecordSchedulePhoto(today, schedule.Choices[0], PhotoInk(schedule)), $"第 {today} 天拍照");
            Submit(session, MergeCommand.ClaimDayReward(), $"领取第 {today} 天日奖励");
        }
        var orders = rules.Days[day - 1].OrderIds;
        if (stop == ForwardStop.DayStart)
            return;
        DeliverOrders(session, stop == ForwardStop.LastOrder ? orders.Count - 1 : orders.Count);
        if (stop != ForwardStop.LastOrder)
            return;
        var last = CurrentOrder(session, orders[orders.Count - 1]);
        MakeRoom(session, last);
        Assert.That(session.State.OrderDone[orders.Count - 1], Is.False, "腾空格时没有交掉最后一单");
        PutOrderPieces(session, last);
    }

    /// <summary>用 GM 摆出当天前 <paramref name="count"/> 单要的棋子并交付；已交的跳过。</summary>
    private static void DeliverOrders(IMergeBoardSession session, int count)
    {
        var ids = session.Rules.Days[session.State.Day - 1].OrderIds;
        for (int i = 0; i < count; i++)
        {
            var order = CurrentOrder(session, ids[i]);
            if (!session.State.OrderDone[i])
                MakeRoom(session, order);
            if (session.State.OrderDone[i])
                continue;
            PutOrderPieces(session, order);
            Submit(session, MergeCommand.DeliverOrder(ids[i]), $"交付订单 {ids[i]}");
        }
    }

    /// <summary>
    /// 空格不够摆 <paramref name="order"/> 要的棋子时，按纯生产选步腾地方（开局时只有发射器在普通格，其余都盖着遮罩）：
    /// 选步可能顺手交掉凑得齐的订单，这一单已交就不必再摆。
    /// </summary>
    private static void MakeRoom(IMergeBoardSession session, MergeOrder order)
    {
        int needed = order.Requirements.Sum(need => need.Count);
        int index = session.Rules.Days[session.State.Day - 1].OrderIds.ToList().IndexOf(order.Id);
        for (int i = 0; !session.State.OrderDone[index] && session.State.States.Count(state => state == CellState.Empty) < needed; i++)
        {
            Assert.That(i, Is.LessThan(100), "腾不出空格");
            var step = ProductionStepPicker.Next(session.Rules, session.Project());
            Assert.That(step.HasValue, Is.True, "没有能腾出空格的操作");
            Submit(session, step.Value, $"腾空格：{step.Value.Kind} {step.Value.A}");
        }
    }

    private static void Submit(IMergeBoardSession session, MergeCommand command, string what) =>
        Assert.That(session.TrySubmit(command, out var rejection) && rejection == MergeRejection.None, Is.True, $"{what}（{rejection}）");

    /// <summary>棋盘页打开时快进后：模拟切后台再回来，排队的表现跳到终态、按完整状态重建（与真机切后台同一路径），再等棋盘空闲。</summary>
    internal static IEnumerator SkipForwardedPresentation()
    {
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitForIdle();
    }

    /// <summary>
    /// 按日程窗口按钮的屏幕中心按下再抬起；按下点须命中它。刚激活的按钮在画布首帧重建前还没有可射线命中的绘制深度，先等一帧。
    /// </summary>
    internal static IEnumerator PressStar(string name)
    {
        yield return WaitFor(() => Exists(name), name);
        yield return null;
        var node = Find(name);
        Assert.That(node.GetComponent<Button>().IsInteractable(), Is.True, $"{name} 可点");
        ScreenPointer.Press(ScreenCenter(node), node).Release();
        yield return null;
    }

    /// <summary>有截图目录时等动画演到可看的一帧再取图；不取图时不等真实时间。</summary>
    private static IEnumerator Linger(float seconds)
    {
        if (Shooting)
            yield return new WaitForSecondsRealtime(seconds);
    }

    /// <summary>一档屏幕上的一局：会话（重载后换新）、目标纹理、日程行与导出目录。</summary>
    private sealed class ScheduleRun
    {
        public IMergeBoardSession Session;
        public RenderTexture Target;
        public bool Full;
        public int Day;
        public MergeScheduleConfig Row;
        /// <summary>GM 离线存档目录（每局独立）。</summary>
        public string SaveDirectory;
        public string Export;
        /// <summary>拍照时的成片（取景预览或结算图），整局那档领取后与相册、导出比对。</summary>
        public byte[] Print;

        public int Choice(int index) => Row.Choices[index];

        /// <summary>这些按钮整体在安全区内，等镜头淡入完再取图。</summary>
        public IEnumerator Shot(string what, params string[] buttons)
        {
            if (Shooting && Exists(nameof(StarScheduleUI)))
                yield return WaitFor(() => FadeColor().a == 0, $"{what}：镜头淡入完", 2);
            foreach (var name in buttons)
                AssertInSafeArea(Target, name);
            yield return CaptureSettled($"{Target.name}-{what}", target: Target);
        }
    }

    /// <summary>节点整体在安全区内。目标纹理上的安全区按 <see cref="Screen.safeArea"/> 占屏幕的比例换算。</summary>
    private static void AssertInSafeArea(RenderTexture target, string name)
    {
        var node = Find(name);
        var camera = node.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var safe = Screen.safeArea;
        float x = (float)target.width / Screen.width, y = (float)target.height / Screen.height;
        var area = Rect.MinMaxRect(safe.xMin * x, safe.yMin * y, safe.xMax * x, safe.yMax * y);
        var rect = ScreenRect(node, camera);
        Assert.That(rect.xMin >= area.xMin - .5f && rect.yMin >= area.yMin - .5f &&
                    rect.xMax <= area.xMax + .5f && rect.yMax <= area.yMax + .5f, Is.True,
            $"{target.name}：{name} {rect} 在安全区 {area} 内");
    }

    /// <summary>
    /// 演出画面铺满整屏（外部 PR #469 的铺屏修复）：背景图和 <paramref name="opaque"/> 节点盖住目标纹理四边；
    /// <paramref name="shade"/> 时遮光渐变实际绘制的网格也延到左右屏边（看顶点，不用背景图的大小替代）。人物入场有位移，先等它铺满。
    /// </summary>
    private static IEnumerator CoversScreen(ScheduleRun run, string view, bool shade, string opaque = null)
    {
        string name = $"{run.Target.name} {view}";
        int width = run.Target.width, height = run.Target.height;
        var screen = Rect.MinMaxRect(.5f, .5f, width - .5f, height - .5f);
        yield return null;
        var camera = Find("m_imgScene").GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(new Vector2(camera.pixelWidth, camera.pixelHeight), Is.EqualTo(new Vector2(width, height)), $"{name}：相机画到目标纹理");
        bool Full(string node) => Contains(ScreenRect(Find(node), camera), screen);
        if (opaque != null)
            yield return WaitFor(() => Full(opaque), $"{name}：{opaque} 铺满整屏");
        Assert.That(Full("m_imgScene"), Is.True, $"{name}：背景 {ScreenRect(Find("m_imgScene"), camera)} 铺满整屏");
        if (!shade)
            yield break;
        var layer = Find("m_goAudience").GetComponent<Graphic>();
        var vertices = layer.canvasRenderer.GetMesh().vertices;
        bool Covers(float x)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(layer.rectTransform, new Vector2(x, height - .5f), camera, out var p);
            return vertices.Any(v => v.y >= p.y && (x < 1 ? v.x <= p.x : v.x >= p.x));
        }
        Assert.That(Covers(.5f) && Covers(width - .5f), Is.True, $"{name}：顶部渐变覆盖左右屏边");
    }

    /// <summary>对白镜头：等到 <paramref name="stage"/> 的原画出现（取自镜头表），再核对铺屏。</summary>
    private static IEnumerator TalkCoversScreen(ScheduleRun run, MergeShotStage stage, bool shade, string opaque)
    {
        string image = TbMergeShotConfig.DataList.Single(shot => shot.ScheduleId == run.Row.Id && shot.Stage == stage).Image;
        yield return WaitFor(() => Find("m_imgScene").GetComponent<Image>().sprite?.name == image ||
                                   opaque != null && Exists(opaque) && Find(opaque).GetComponent<Image>().sprite?.name == image,
            $"{run.Target.name}：对白镜头 {stage}");
        yield return CoversScreen(run, "talk", shade, opaque);
        yield return Linger(1);
        yield return run.Shot("talk", "m_btnStarSkip");
    }

    /// <summary>
    /// 一个模板一条用例：三档屏幕各跑 <see cref="ScheduleScreen"/>。<paramref name="operate"/> 从点日程入口之后走到拍下当天照片、停在结算；
    /// <paramref name="afterClaim"/> 只在整局那档领取、换天之后运行。
    /// </summary>
    private static IEnumerator ScheduleDay(int day, Func<ScheduleRun, IEnumerator> operate, Func<ScheduleRun, IEnumerator> afterClaim)
    {
        yield return LoadLogin();
        yield return OnEveryScreen($"star-day{day}", target => ScheduleScreen(day, target, operate, afterClaim), () =>
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
        });
    }

    private static IEnumerator ScheduleScreen(int day, RenderTexture target, Func<ScheduleRun, IEnumerator> operate,
        Func<ScheduleRun, IEnumerator> afterClaim)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"star-{Guid.NewGuid():N}");
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null);
        var run = new ScheduleRun
        {
            Session = session, Target = target, Full = target.width == 1080 && target.height == 2400, Day = day,
            Row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[day].Id], SaveDirectory = saves, Export = saves + ".photos"
        };
        try
        {
            StarScheduleUI.ExportDirectoryForTests = run.Export;
            FastForwardTo(session, day, run.Full ? ForwardStop.LastOrder : ForwardStop.AllOrders);
            Assert.That(session.State.Photos.Select(photo => photo.Day), Is.EqualTo(Enumerable.Range(1, day - 1)), "快进留下此前每个日程日的照片");
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            if (run.Full)
            {
                Assert.That(Exists("m_btnStarEntry"), Is.False, "还差一单时没有日程入口");
                var ids = session.Rules.Days[day - 1].OrderIds;
                yield return PlayStep(session, MergeCommand.DeliverOrder(ids[ids.Count - 1]));
            }
            yield return WaitFor(() => Exists("m_btnStarEntry"), "订单交完后出现日程入口");
            Assert.That(session.State.DayRewardReady, Is.False, "拍照前日奖励不可领");
            AssertPortrait(run);
            yield return run.Shot("entry", "m_btnStarEntry");

            var before = session.State.Photos.ToArray();
            int diamonds = session.State.Diamond;
            var depot = session.State.RewardDepot.ToList();
            yield return PressStar("m_btnStarEntry");
            yield return operate(run);

            // 拍下当天照片：停在结算，日奖励可领但还没发，此前的照片不变。
            var state = run.Session.State;
            Assert.That(state.Day, Is.EqualTo(day));
            Assert.That(MergeGame.HasPendingPhoto(state) && state.DayRewardReady, Is.True, "拍照后日奖励可领");
            Assert.That(state.Photos.Take(day - 1), Is.EqualTo(before), "此前的照片不变");
            Assert.That(state.Photos.Last().Day, Is.EqualTo(day));
            Assert.That(state.Diamond, Is.EqualTo(diamonds), "领取前不发钻石");
            yield return WaitFor(() => Exists("m_btnStarAction") && Find("m_btnStarAction").GetComponent<Button>().IsInteractable(),
                "显影完成后可以领取");
            yield return WaitFor(() => Find("m_textSceneTitle").GetComponent<CanvasRenderer>().GetAlpha() == 1, "标题和奖励完全显示");
            AssertSettlement(run.Session);
            yield return run.Shot("result", "m_btnStarAction", "m_btnStarAlt");
            if (!run.Full)
                yield break;

            var photos = state.Photos.ToArray();
            var rewards = run.Session.Rules.Days[day - 1].Rewards;
            depot.AddRange(rewards.Where(reward => reward.Type == RewardType.Piece)
                .SelectMany(reward => Enumerable.Repeat(reward.PieceId, reward.Count)));
            yield return ClaimSchedule(run);
            state = run.Session.State;
            bool final = day == run.Session.Rules.Days.Count;
            Assert.That((state.Day, state.AllDaysCompleted), Is.EqualTo((final ? day : day + 1, final)), "领取后换天，最后一天为全部完成");
            Assert.That(state.Diamond, Is.EqualTo(diamonds + rewards.Where(reward => reward.Type == RewardType.Diamond)
                .Sum(reward => reward.Count)), "领取后发日奖励的钻石");
            Assert.That(state.RewardDepot, Is.EqualTo(depot), "日奖励的棋子进临时奖励仓");
            Assert.That(state.Photos, Is.EqualTo(photos), "领取后照片转为收藏，内容不变");
            Assert.That(MergeGame.HasPendingPhoto(state), Is.False);
            AssertTopBar(state);
            AssertOrderBar(run.Session);
            yield return afterClaim(run);
        }
        finally
        {
            Time.timeScale = 1;
            StarScheduleUI.ExportDirectoryForTests = null;
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            if (Directory.Exists(run.Export))
                Directory.Delete(run.Export, true);
        }
    }

    /// <summary>
    /// 日程入口的头像不变形。前五天取原画的整幅宽度；第 6 天取四格排练图左上格的三人（用户 2026-12-24 定，#566），
    /// 三张脸都在裁切里，也不带进相邻格。
    /// </summary>
    private static void AssertPortrait(ScheduleRun run)
    {
        var picture = Find("m_rimgDiaryPortrait").GetComponent<RawImage>();
        var crop = picture.uvRect;
        var box = picture.rectTransform.rect;
        float ratio = crop.width * picture.texture.width / (crop.height * picture.texture.height);
        Assert.That(ratio, Is.EqualTo(box.width / box.height).Within(1e-3f), $"第 {run.Day} 天头像不变形");
        if (run.Day != 6)
        {
            Assert.That(new[] { crop.xMin, crop.xMax }, Is.EqualTo(new[] { 0f, 1f }).Within(1e-3f), $"第 {run.Day} 天头像取整幅宽度");
            return;
        }
        Assert.That(picture.texture.name, Is.EqualTo("StarEncore_dance"), "第 6 天头像取四格排练图");
        // 原图 1254 见方、四边补到 1256，左上格是像素 1～628。三张脸从左边的发髻到右边的头发、下到下巴，量自原图。
        var source = new Rect(crop.xMin * 1256, (1 - crop.yMax) * 1256, crop.width * 1256, crop.height * 1256);
        Assert.That(Contains(Rect.MinMaxRect(1, 1, 628, 628), source), Is.True, $"头像 {source} 不带进相邻格");
        Assert.That(Contains(source, Rect.MinMaxRect(118, 22, 504, 155)), Is.True, $"头像 {source} 里有三张脸");
    }

    // 各天结算的相纸停好时的中心高度、宽度、倾斜（弧度）和编号颜色：策划版 index.html 里前四天脚本与 performance.js 的 result。
    private static readonly (float Y, float Width, float Tilt, int Ink)[] s_settledCards =
    {
        (930, 812, .04f, 0x614977), (938, 820, .055f, 0x386856), (957, 831, .058f, 0x834566), (932, 810, .05f, 0x255860),
        (929, 819, .05f, 0x953f63), (929, 819, .05f, 0x953f63)
    };

    // 前四天奖励数量摆放的高度，这样画出来的数字与策划版画面同高（#640 实测）。
    private static readonly int[] s_countHeights = { 1658, 1662, 1658, 1660 };

    /// <summary>
    /// 结算画面，相纸的停放和编号颜色照策划版各天的 result。前四天的相纸带印章、贴纸，印章与相册一致，奖励不带名称（#600）；
    /// 第 5、6 天没有印章和贴纸，奖励下面有名称（用户 2026-12-24 定，#565、#566）。
    /// </summary>
    private static void AssertSettlement(IMergeBoardSession session)
    {
        int day = session.State.Day;
        bool polaroid = day >= 5;
        string at = $"第 {day} 天结算";
        Assert.That(Exists("m_imgDiaryCollected"), Is.EqualTo(!polaroid), $"{at}：入册贴纸");
        Assert.That(Exists("m_textStamp"), Is.EqualTo(!polaroid), $"{at}：印章");
        var (y, width, tilt, ink) = s_settledCards[day - 1];
        Assert.That(Hex(Find("m_textPhotoNumber").GetComponent<Text>().color), Is.EqualTo(ink), $"{at}：编号颜色");

        var card = Find("m_imgPrint").transform;
        AssertDesignPoint("m_imgPrint", new Vector2(540, y), at);
        Assert.That(card.localScale.x, Is.EqualTo(width / 900).Within(1e-3f), $"{at}：相纸宽度");
        AssertTilt(card, tilt, at);
        AssertPaper("m_rectSheet", at);
        if (!polaroid)
            AssertStamp("m_textStamp", card, 1, day, TbMergeScheduleConfig.DataList.Single(row => row.Day == day), at, s_resultStamps[day - 1]);
        var rewards = session.Rules.Days[day - 1].Rewards;
        for (int i = 0; i < 3; i++)
        {
            Assert.That(Exists("m_textPrizeName" + i), Is.EqualTo(polaroid && i < rewards.Count), $"{at}：第 {i} 项奖励的名称");
            if (i >= rewards.Count)
                continue;
            float x = 540 + (i - (rewards.Count - 1) / 2f) * (polaroid ? 320 : 295);
            AssertDesignPoint("m_imgPrize" + i, polaroid ? new Vector2(x - 48, 1621) : new Vector2(x - 71, 1655), at);
            AssertDesignPoint("m_textPrize" + i, polaroid ? new Vector2(x + 79, 1624) : new Vector2(x + 71, s_countHeights[day - 1]), at);
            if (!polaroid)
                continue;
            AssertDesignPoint("m_textPrizeName" + i, new Vector2(x, 1734), at);
            Assert.That(Shown("m_textPrizeName" + i), Is.EqualTo(G.R(rewards[i].Type == RewardType.Piece
                ? TbMergePieceConfig.DataMap[rewards[i].PieceId].NameTextId
                : TbMergeResourceConfig.DataMap[(MergeRewardType)rewards[i].Type].NameTextId)), $"{at}：奖励名称");
        }
    }

    /// <summary>节点中心在日程窗口 1080×2400 设计坐标里的位置，左上原点。</summary>
    private static void AssertDesignPoint(string name, Vector2 expected, string at)
    {
        var p = Find("m_rectStarFrame").transform.InverseTransformPoint(Find(name).transform.position);
        Assert.That(new[] { 540 + p.x, 1200 - p.y }, Is.EqualTo(new[] { expected.x, expected.y }).Within(.5f), $"{at}：{name} 的位置");
    }

    /// <summary>
    /// 在结算点领取：窗口关闭，领取表现按倍速走；新一天弹窗写次日的日程预告（次日没有日程时写订单数），跳过后订单区换成次日的底图。
    /// 最后一天领取后没有新一天弹窗，自动打开的相册在这里关掉。
    /// </summary>
    private static IEnumerator ClaimSchedule(ScheduleRun run)
    {
        var rules = run.Session.Rules;
        int next = run.Day + 1;
        var schedule = rules.Schedules.TryGetValue(next, out var rule) ? TbMergeScheduleConfig.DataMap[rule.Id] : null;
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后日程窗口关闭");
        if (run.Day == rules.Days.Count)
        {
            yield return AtChainSpeed(LeaveFinalAlbum());
            yield return WaitForIdle();
            yield break;
        }
        yield return AtChainSpeed(WaitFor(() => Exists(nameof(MergeNewDayPopupUI)) && Exists("m_textAgendaTitle"),
            "领取表现播完后新一天弹窗写日程预告", 30));
        Assert.That(Shown("m_textAgendaTitle"), Is.EqualTo(G.R(MergeNewDayPopupUI.TEXT_AGENDA_TITLE, next,
            G.R(schedule?.TitleTextId ?? MergeNewDayPopupUI.TEXT_ORDERS))), "预告标题写次日的日程");
        Assert.That(Shown("m_textAgendaNote"), Is.EqualTo(schedule != null ? G.R(schedule.PreviewLineTextId)
            : G.R(MergeNewDayPopupUI.TEXT_ORDER_COUNT, rules.Days[next - 1].OrderIds.Count)), "预告说明");
        yield return Linger(1.45f);
        yield return CaptureSettled($"{run.Target.name}-agenda", target: run.Target);
        yield return SkipNewDay();
        yield return WaitForIdle();
        if (schedule != null)
        {
            yield return WaitFor(() => Exists("m_rimgOrderBackdrop") &&
                Find("m_rimgOrderBackdrop").GetComponent<RawImage>().texture.name == schedule.OrderBackdrop, "订单区换成次日的底图");
        }
        else
            Assert.That(Exists("m_rimgOrderBackdrop"), Is.False, "次日没有日程，露出主干底图");
        // 外部 PR #458：订单栏不再显示日程标题底板，进度留在礼盒。
        Assert.That(Exists("m_imgOrderTheme"), Is.False, "订单栏不显示日程标题底板");
        yield return CaptureSettled($"{run.Target.name}-next-day", target: run.Target);
    }

    /// <summary>最后一天的奖励飞完后，不弹新一天弹窗，自动打开相册；点返回棋盘离开。</summary>
    internal static IEnumerator LeaveFinalAlbum()
    {
        yield return WaitFor(() => Exists("m_btnAlbumSlot0"), "最后一天的奖励飞完后自动打开相册", 30);
        Assert.That(Exists(nameof(MergeNewDayPopupUI)), Is.False, "最后一天领取后没有新一天弹窗");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "从相册返回棋盘");
    }

    /// <summary>存档、关掉棋盘页，用同一存档新建会话读档再打开（真实读档路径）。</summary>
    private static IEnumerator ReloadSchedule(ScheduleRun run)
    {
        yield return Click(Find("m_btnSave"));
        yield return WaitFor(() => File.Exists(GmSlot(run.SaveDirectory, run.Session.Rules)), "写入独立存档");
        GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        run.Session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, run.SaveDirectory, null);
        s_sessionField.SetValue(null, run.Session);
        s_sessionType.GetMethod("Load").Invoke(run.Session, null);
        GameModule.UIModule.ShowWindow<GmMergeBoardUI>(run.Session);
        yield return OpenBoard(run.Session, "读档后重新打开棋盘页");
    }

    /// <summary>从棋盘页的天数打开进度弹窗，再点相册。</summary>
    private static IEnumerator OpenAlbum()
    {
        yield return PressStar("m_btnDay");
        yield return PressStar("m_btnStarAlbum");
        yield return WaitFor(() => Exists("m_btnAlbumSlot0"), "相册网格");
    }

    private static string[] Tones(ScheduleRun run) =>
        Enumerable.Range(0, run.Row.Choices.Count).Select(i => "m_btnTone" + i).ToArray();

    /// <summary>首演应援色（第 1 天）：后台 → 选色 → 点燃演出 → 跳过 → 取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleConcertCheerColor() => Run(ScheduleDay(1, ConcertSteps, ConcertAlbum));

    // 策划版第 1 天成片里星棒上几处 16 见方的平均颜色，三种应援色各一个（#640）。坐标以照片左上角为原点。
    private static readonly (int X, int Y, string[] Tones)[] s_crystalTones =
    {
        (590, 1030, new[] { "FF93C9", "69E4FC", "FFCD69" }), (648, 800, new[] { "FF9ACE", "6CEAFE", "FFD876" }),
        (700, 900, new[] { "FFC2E2", "A6F2FE", "FFE5A0" })
    };

    // 整局那档另核对：快门前退出再进恢复取景，从取景回选色改色；成片退出后存档重载，从未领取的照片恢复同一张。
    private static IEnumerator ConcertSteps(ScheduleRun run)
    {
        yield return WaitFor(() => Exists("m_btnStarSkip"), "后台可跳过");
        yield return Linger(1);
        yield return run.Shot("talk", "m_btnStarSkip");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnTone0"), "跳过后台进入选色");
        yield return CoversScreen(run, "choose", false);
        // 三种颜色各选一次，停在最后一种。
        int color = 0;
        for (; ; color++)
        {
            yield return PressStar("m_btnTone" + color);
            if (color == run.Row.Choices.Count - 1)
                break;
        }
        yield return run.Shot("choose", Tones(run).Concat(new[] { "m_btnCrystal", "m_btnStarAction" }).ToArray());
        yield return PressStar("m_btnCrystal");
        yield return WaitFor(() => Exists("m_btnStarSkip"), "点燃后演出可跳过");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnShutter"), "跳过演出进入取景");
        if (run.Full)
        {
            yield return ReenterSchedule("快门前");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开恢复取景");
            yield return PressStar("m_btnStarAlt");
            yield return WaitFor(() => Exists("m_btnTone0"), "从取景回到选色");
            color = 0;
            yield return PressStar("m_btnTone0");
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnStarSkip"), "改色后再次点燃");
            yield return PressStar("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_btnShutter"), "再次取景");
        }
        yield return Linger(.8f);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAlt");
        yield return PressStar("m_btnShutter");
        Assert.That(run.Session.State.Photos.Last().Choice, Is.EqualTo(run.Choice(color)), "照片记下所选的应援色");
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "成片");
        run.Print = SignedImage();
        var photo = (Texture2D)Find("m_rimgPhotograph").GetComponent<RawImage>().texture;
        foreach (var (x, y, tones) in s_crystalTones)
        {
            var block = photo.GetPixels(x - 8, 1254 - y - 8, 16, 16);
            var seen = block.Aggregate(Color.clear, (sum, pixel) => sum + pixel) / block.Length;
            ColorUtility.TryParseHtmlString("#" + tones[color], out var expected);
            Assert.That(Vector4.Distance(seen, expected), Is.LessThan(.03f), $"照片里的星棒是第 {color} 种颜色，({x}, {y})：{seen}");
        }
        if (!run.Full)
            yield break;
        yield return CloseSettlement();
        yield return ReloadSchedule(run);
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "读档后从未领取的照片回到结算");
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "读档前后成片一致");
    }

    // 相册：已领的第 1 天是同一张成片；未到的日子写明星日程表的标题。
    private static IEnumerator ConcertAlbum(ScheduleRun run)
    {
        var rules = run.Session.Rules;
        yield return OpenAlbum();
        AssertInSafeArea(run.Target, "m_btnStarExit");
        for (int day = 2; day <= rules.Days.Count; day++)
        {
            Assert.That(Exists($"m_imgStarLock{day - 1}"), Is.True, $"第 {day} 天未到");
            Assert.That(Shown($"m_textAlbumDay{day - 1}"),
                Is.EqualTo(G.R(TbMergeScheduleConfig.DataMap[rules.Schedules[day].Id].TitleTextId)), $"第 {day} 天的预告");
        }
        // 翻页和没有日程的日子在 StarAlbumComposingIsInterruptible 用多于一页的受控天数核对。
        Assert.That(Exists("m_btnStarNext"), Is.EqualTo(rules.Days.Count > StarScheduleUI.PageSize), "天数超过一页才能翻页");
        yield return WaitFor(() => Exists("m_rimgThumb0"), "第 1 张照片");
        Assert.That(SignedImage("m_rimgThumb0"), Is.EqualTo(run.Print), "缩略图是同一张成片");
        yield return PressStar("m_btnAlbumSlot0");
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "相册里第 1 天是同一张成片");
        yield return CaptureSettled($"{run.Target.name}-album", target: run.Target);
        yield return PressStar("m_btnStarAction");
        Assert.That(File.ReadAllBytes(Directory.GetFiles(run.Export, "*.png").Single()), Is.EqualTo(run.Print), "导出的图是同一张成片");
    }

    /// <summary>咖啡厅碰杯（第 2 天）：衣帽间 → 跳过直达碰杯 → 碰杯后自动快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleCafeToast() => Run(ScheduleDay(2, ToastSteps, ToastClaimed));

    // 整局那档另核对：退出再进停在碰杯；结算退出后存档重载，从未领取的照片恢复同一张；网格里当天是预览。
    private static IEnumerator ToastSteps(ScheduleRun run)
    {
        yield return TalkCoversScreen(run, MergeShotStage.Chat, true, "m_imgCast");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnGlasses"), "跳过直达碰杯");
        // 碰杯顶部不压暗，见 StarScheduleCafeFollowsThePlanner。
        yield return CoversScreen(run, "toast", false);
        if (run.Full)
        {
            yield return ReenterSchedule("碰杯前");
            yield return WaitFor(() => Exists("m_btnGlasses"), "重开停在碰杯");
        }
        yield return Linger(1.25f);
        yield return run.Shot("choose", "m_btnGlasses", "m_btnStarAction");
        var other = Find("m_btnStarAction");
        yield return PressStar("m_btnGlasses");
        Assert.That(Exists("m_btnGlasses"), Is.False, "碰杯后杯子点不了");
        // 按钮淡出要 0.27 秒，期间连点不重来，也不多拍。
        float start = Time.unscaledTime, frame = 0;
        int taps = 0;
        while (!MergeGame.HasPendingPhoto(run.Session.State))
        {
            if (other.activeInHierarchy)
            {
                other.GetComponent<Button>().onClick.Invoke();
                taps++;
            }
            yield return null;
            frame = Mathf.Max(frame, Time.unscaledDeltaTime);
            Assert.That(Time.unscaledTime - start, Is.LessThan(.74f + 2 * frame), "杯响后快门，连点没有让碰杯重来");
        }
        Assert.That(taps, Is.GreaterThan(1), "按钮淡出时连点");
        Assert.That(other.activeInHierarchy, Is.False, "快门前按钮已经淡出");
        Assert.That(run.Session.State.Photos.Count, Is.EqualTo(run.Day), "两个入口只拍一张");
        Assert.That(run.Session.State.Photos.Last().Choice, Is.EqualTo(run.Row.Choices.Single()));
        yield return WaitFor(() => Exists("m_btnStarAction") && Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "显影完成");
        run.Print = SignedImage();
        if (!run.Full)
            yield break;
        yield return PressStar("m_btnStarAlt");
        yield return WaitFor(() => Exists($"m_rimgThumb{run.Day - 1}"), "网格里当天是预览");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "从网格回到结算");
        yield return CloseSettlement();
        yield return ReloadSchedule(run);
        yield return WaitFor(() => Exists("m_rimgPhotograph"), "读档后回到待领结算");
        Assert.That(SignedImage(), Is.EqualTo(run.Print), "读档前后成片一致");
    }

    // 读档后再领被拒：日奖励只领一次。
    private static IEnumerator ToastClaimed(ScheduleRun run)
    {
        var state = run.Session.State;
        yield return ReloadSchedule(run);
        yield return WaitForIdle();
        Assert.That(run.Session.State.Photos, Is.EqualTo(state.Photos), "读档后照片不变");
        Assert.That(run.Session.TrySubmit(MergeCommand.ClaimDayReward(), out var rejection), Is.True);
        Assert.That(rejection, Is.EqualTo(MergeRejection.DayRewardNotReady), "同一天不能再领");
    }

    /// <summary>
    /// 明星成长日记（外部 PR #469）：有日程的经营日，进度卡换成相机，点相机或星标打开拍摄预告（三档屏幕都核对，关闭按钮在安全区内）。
    /// 1080×2400 这一档快进到第 1 天只差两单，经界面交付：爱心飞进镜头前进度不变、落地后 +1；最后一单相机出纸后才露出日程入口；
    /// 拍照后成片盖入册贴纸，读档回到待领结算时直接显示；领取后星标在第 2 天打开同一预告并能进相册回看，换天后不再带贴纸。
    /// </summary>
    [UnityTest]
    public IEnumerator StarDiaryCameraThroughRealBoard() => Run(DiaryDay());

    private static IEnumerator DiaryDay()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-diary", DiaryScreen, () =>
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
        });
    }

    private static IEnumerator DiaryScreen(RenderTexture target)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"diary-{Guid.NewGuid():N}");
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null);
        var run = new ScheduleRun
        {
            Session = session, Target = target, Full = target.width == 1080 && target.height == 2400, Day = 1,
            Row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[1].Id], SaveDirectory = saves, Export = saves + ".photos"
        };
        var ids = session.Rules.Days[0].OrderIds;
        try
        {
            StarScheduleUI.ExportDirectoryForTests = run.Export;
            Assert.That(ids.Count, Is.GreaterThan(1), "首日至少两单：一单看爱心 +1，一单看相机出纸");
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(Exists("m_btnProgressGift"), Is.False, "有日程的经营日进度卡显示相机");
            Assert.That(Exists("m_textOrderTheme"), Is.False, "订单区不恢复每日常驻标题");
            yield return PressStar("m_btnDiaryCamera");
            yield return DiaryPreview(1, 0, ids.Count, false);
            Assert.That(Find("DiaryPreviewTicket").GetComponent<Image>().sprite.name, Is.EqualTo("StarDiaryPreview_Ticket"));
            AssertInSafeArea(target, "m_btnDiaryPreviewClose");
            yield return CaptureSettled($"{target.name}-preview", target: target);
            yield return PressStar("m_btnDiaryPreviewClose");
            Assert.That(Exists("m_goDiaryPreview"), Is.False);
            if (!run.Full)
                yield break;

            DeliverOrders(session, ids.Count - 2);
            yield return SkipForwardedPresentation();
            for (int index = ids.Count - 2; index < ids.Count; index++)
            {
                var order = session.Rules.Orders[ids[index]];
                MakeRoom(session, order);
                Assert.That(session.State.OrderDone[index], Is.False, "腾空格时没有交掉要经界面交付的这一单");
                PutOrderPieces(session, order);
                yield return SkipForwardedPresentation();
                yield return DeliverForDiary(session, index);
            }
            yield return WaitFor(() => Exists("m_btnStarEntry"), "相机出纸后露出日程入口");
            yield return CaptureSettled($"{target.name}-entry", target: target);

            yield return PressStar("m_btnStarEntry");
            yield return PressStar("m_btnStarSkip");
            yield return PressStar("m_btnCrystal");
            yield return PressStar("m_btnStarSkip");
            yield return PressStar("m_btnShutter");
            yield return WaitFor(() => Exists("m_imgDiaryCollected"), "成片盖上入册贴纸");
            yield return CloseSettlement();
            yield return ReloadSchedule(run);
            yield return WaitFor(() => Exists("m_rimgPhotograph"), "读档后回到待领结算");
            Assert.That(Exists("m_imgDiaryCollected"), Is.True, "恢复待领奖照片时直接显示贴纸");
            yield return WaitFor(() => Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "可以领取");
            yield return ClaimSchedule(run);

            yield return PressStar("m_btnDay");
            yield return DiaryPreview(2, 0, run.Session.Rules.Days[1].OrderIds.Count, true);
            yield return CaptureSettled($"{target.name}-preview-day2", target: target);
            yield return PressStar("m_btnStarAlbum");
            yield return PressStar("m_btnAlbumSlot0");
            yield return AssertLargeCard(1, false);
        }
        finally
        {
            StarScheduleUI.ExportDirectoryForTests = null;
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
            if (Directory.Exists(run.Export))
                Directory.Delete(run.Export, true);
        }
    }

    /// <summary>拍摄预告弹窗：经营日、已交 / 总数、进度条与剩余单数，有已入册的照片时才有相册入口。</summary>
    private static IEnumerator DiaryPreview(int day, int done, int total, bool album)
    {
        yield return WaitFor(() => Exists("m_goDiaryPreview"), "拍摄预告");
        Assert.That(Shown("m_textDiaryPreviewDay"), Is.EqualTo(day.ToString()));
        Assert.That(Shown("m_textDiaryPreviewProgress"), Is.EqualTo($"{done}/{total}"));
        Assert.That(Find("m_imgDiaryPreviewFill").GetComponent<Image>().fillAmount, Is.EqualTo((float)done / total).Within(.01f));
        Assert.That(Shown("m_textDiaryPreviewLine"), Is.EqualTo(G.R(MergeBoardUI.TEXT_DIARY_REMAINING, total - done)));
        Assert.That(Exists("m_btnStarAlbum"), Is.EqualTo(album), album ? "已入册时显示相册" : "无收藏时隐藏相册入口");
    }

    /// <summary>经界面交付第 <paramref name="index"/> 单：爱心飞进镜头，落地前进度与入口不变；非末单落地后 +1 并打开预告核对，末单触发相机出纸。</summary>
    private static IEnumerator DeliverForDiary(IMergeBoardSession session, int index)
    {
        int total = session.State.OrderDone.Count;
        int before = session.State.OrderDone.Count(done => done);
        bool last = before + 1 == total;
        yield return Click(Find(Find($"MergeOrder{index}"), "m_btnDeliver"));
        yield return WaitFor(() => Exists("StarDiaryHeartFlight"), "顾客爱心飞向相机");
        Assert.That(Shown("m_textProgress"), Is.EqualTo($"{before}/{total}"), "爱心在空中时保留上一次进度");
        Assert.That(Exists("m_btnStarEntry"), Is.False, "爱心未到达时没有日程入口");
        if (last)
        {
            yield return WaitFor(() => Exists("m_imgDiaryPrintCamera"), "最后一单触发相机出纸");
            Assert.That(Exists("m_btnStarEntry"), Is.False, "相纸显影前没有日程入口");
        }
        else
        {
            yield return WaitFor(() => Shown("m_textProgress") == $"{before + 1}/{total}", "爱心抵达后进度加一");
            Assert.That(Exists("m_textDiaryPlus"), Is.True, "镜头显示 +1");
        }
        yield return WaitForPresentation(session);
        yield return WaitForIdle();
        if (last)
            yield break;
        yield return PressStar("m_btnDay");
        yield return DiaryPreview(1, before + 1, total, false);
        yield return PressStar("m_btnDiaryPreviewClose");
    }
}
