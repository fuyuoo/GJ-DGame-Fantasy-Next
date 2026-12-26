using System;
using System.Collections;
using System.Collections.Generic;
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
/// 相册（spec #625「相册」，票 #633）：两列上下滚动的 18 格、空位、统一背景、已收录数，以及按天缓存的分帧合成（spec #530，票 #545）。
/// 别的用例经 <see cref="AlbumShows"/>、<see cref="PressAlbum"/>、<see cref="AlbumImage"/> 用相册，不直接找格子里的节点。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int ALBUM_PHOTOS = 4;
    // 网格视口的设计高度，和开大图的翻页声。
    private const float ALBUM_VIEW = 1598.4f;
    private const int SOUND_PAGE = 1100399;

    /// <summary>第 <paramref name="day"/> 天那一格里的节点。</summary>
    private static GameObject AlbumNode(int day, string name) => Find(Find($"AlbumSlot{day}"), name);

    /// <summary>相册网格开着，而且这些日子的照片都合成出来了。</summary>
    internal static bool AlbumShows(params int[] days) =>
        Exists("m_goStarGrid") && days.All(day => AlbumNode(day, "m_rimgSlotThumb").activeInHierarchy);

    /// <summary>第 <paramref name="day"/> 天缩略图用的成片。</summary>
    internal static byte[] AlbumImage(int day) => ImageBytes(AlbumNode(day, "m_rimgSlotThumb"));

    /// <summary>点第 <paramref name="day"/> 天那一格的中心，格子要在视口里。空位也能点，点了没有反应。</summary>
    internal static IEnumerator PressAlbum(int day)
    {
        yield return WaitFor(() => Exists("m_goStarGrid"), "相册网格");
        yield return null;
        TapAlbum(day);
        yield return null;
    }

    private static void TapAlbum(int day)
    {
        Canvas.ForceUpdateCanvases();
        var slot = AlbumNode(day, "m_btnSlot");
        ScreenPointer.Press(ScreenCenter(slot), slot).Release();
    }

    /// <summary>当前滚动位置，设计像素，顶部为 0。</summary>
    private static float AlbumScroll() => Find("m_gridAlbum").GetComponent<RectTransform>().anchoredPosition.y;

    /// <summary>手指按在左列格子上拖动，让网格滚过 <paramref name="distance"/>（向下为正），到头停住；整段在一帧里完成，没有惯性。</summary>
    private static void SwipeAlbum(float distance)
    {
        var view = Find("m_rectAlbumView");
        float scale = ScreenSize(view).y / ALBUM_VIEW, way = Mathf.Sign(distance), left = Mathf.Abs(distance);
        var center = ScreenCenter(view) + Vector2.left * 234 * scale;
        while (left > 0)
        {
            float step = Mathf.Min(left, 1300);
            var from = center - Vector2.up * way * 700 * scale;
            var pointer = ScreenPointer.Press(from);
            // 过了拖动阈值才开始滚，滚动量从那一刻算起。
            var begin = from + Vector2.up * way * 24;
            pointer.MoveTo(begin);
            pointer.MoveTo(begin + Vector2.up * way * step * scale);
            pointer.Release();
            left -= step;
        }
    }

    /// <summary>
    /// 从顶部打开，拖动能滑到第 18 格，到头停住；没有照片的格子写“第 N 天”、点了没有反应也没有声音；
    /// 打开大图再返回停在原位，关掉再开回到顶部。拖动时按在照片上也不会打开照片。
    /// </summary>
    [UnityTest]
    public IEnumerator StarAlbumScrollsThroughEighteen() => Run(OnAlbumBoard(ScrollSteps));

    private static IEnumerator ScrollSteps(RenderTexture target)
    {
        yield return OpenAlbum();
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4), "四张照片");
        int capacity = TbGameConfig.AlbumCapacity;
        Assert.That(capacity, Is.EqualTo(18), "spec #625：18 格");
        Assert.That(AlbumScroll(), Is.EqualTo(0).Within(1e-3f), "从顶部打开");
        Assert.That(Shown("m_textAlbumCount"), Does.EndWith($"{ALBUM_PHOTOS} / {capacity}"));
        Assert.That(Exists("m_btnStarExit"), Is.False, "相册没有“×”");
        var seen = new HashSet<int>();
        while (true)
        {
            float at = AlbumScroll();
            foreach (int day in Enumerable.Range(1, capacity).Where(InView))
            {
                if (!seen.Add(day) || day <= ALBUM_PHOTOS)
                    continue;
                Assert.That(AlbumNode(day, "m_imgSlotLock").activeInHierarchy, Is.True, $"第 {day} 天是空位");
                Assert.That(AlbumNode(day, "m_textSlotDay").GetComponent<Text>().text, Is.EqualTo(G.R(StarScheduleUI.TEXT_DAY, day)), "空位写第几天");
                yield return PressAlbum(day);
                Assert.That(Exists("m_goStarGrid") && !Exists("m_imgPrint"), Is.True, $"点第 {day} 天的空位没有反应");
                Assert.That(PlayingClip(SOUND_PAGE), Is.False, "点空位没有声音");
            }
            SwipeAlbum(400);
            yield return null;
            Assert.That(Exists("m_goStarGrid"), Is.True, "拖动不打开照片");
            if (AlbumScroll() - at < .5f)
                break;
        }
        Assert.That(seen, Is.EquivalentTo(Enumerable.Range(1, capacity)), "每一格都能滑到");
        yield return CaptureSettled("star-album-bottom", target: target);
        yield return AlbumReturnsInPlace(target);

        // 整格都在视口里。
        static bool InView(int day)
        {
            var view = (RectTransform)Find("m_rectAlbumView").transform;
            var slot = (RectTransform)AlbumNode(day, "m_btnSlot").transform;
            float y = view.InverseTransformPoint(slot.position).y, half = slot.rect.height * .5f;
            return y + half < view.rect.yMax && y - half > view.rect.yMin;
        }
    }

    private static IEnumerator AlbumReturnsInPlace(RenderTexture target)
    {
        SwipeAlbum(-5000);
        yield return null;
        Assert.That(AlbumScroll(), Is.EqualTo(0).Within(1e-3f), "滑回顶部也停住");
        SwipeAlbum(260);
        yield return null;
        float offset = AlbumScroll();
        Assert.That(offset, Is.EqualTo(260).Within(2), "跟手滚动");
        yield return PressAlbum(3);
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo("NO.003"));
        Assert.That(PlayingClip(SOUND_PAGE), Is.True, "点开照片响翻页声");
        AssertDesignPoint("m_btnAlbumBack", new Vector2(540, 2086), "大图");
        Assert.That(Shown("m_textAlbumBack"), Is.EqualTo(G.R(StarScheduleUI.TEXT_BACK_TO_ALBUM)));
        yield return CaptureSettled("star-album-large", target: target);
        yield return PressStar("m_btnAlbumBack");
        Assert.That(AlbumScroll(), Is.EqualTo(offset).Within(1e-3f), "从大图返回停在原位");
        for (int i = 0; i < 5; i++)
            yield return null;
        Assert.That(AlbumScroll(), Is.EqualTo(offset).Within(1e-3f), "返回后不再滑动");
        yield return CaptureSettled("star-album-back", target: target);

        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "返回棋盘");
        yield return OpenAlbum();
        Assert.That(AlbumScroll(), Is.EqualTo(0).Within(1e-3f), "再打开又从顶部看起");
    }

    /// <summary>总数和格数取配置，换成别的数跟着变；待领取的照片计入已收录、照常写编号。</summary>
    [UnityTest]
    public IEnumerator StarAlbumCountsFollowTheConfig() => Run(CountSteps());

    private static IEnumerator CountSteps()
    {
        yield return LoadLogin();
        var config = TbGameConfig.Instance.Data;
        int production = config.AlbumCapacity;
        try
        {
            foreach (int capacity in new[] { 7, 24 })
            {
                config.AlbumCapacity = capacity;
                yield return OnStarBoard(null, session =>
                {
                    FastForwardTo(session, 3, ForwardStop.AllOrders);
                    TakePhoto(session);
                }, session => CountIs(session, capacity));
            }
        }
        finally
        {
            config.AlbumCapacity = production;
        }
    }

    private static IEnumerator CountIs(IMergeBoardSession session, int capacity)
    {
        yield return WaitForSettlement();
        Assert.That(MergeGame.HasPendingPhoto(session.State), Is.True);
        yield return PressStar("m_btnStarAlt");
        yield return WaitFor(() => AlbumShows(1, 2, 3), "三张照片");
        Assert.That(Shown("m_textAlbumCount"), Does.EndWith($"3 / {capacity}"), "待领取的照片计入已收录，总数取配置");
        Assert.That(AlbumNode(3, "m_textSlotNumber").GetComponent<Text>().text, Is.EqualTo("NO.003"), "待领取的照片照常写编号");
        Assert.That(Exists($"AlbumSlot{capacity}") && !Exists($"AlbumSlot{capacity + 1}"), Is.True, $"正好 {capacity} 格");
        SwipeAlbum(10000);
        yield return null;
        yield return PressAlbum(capacity);
        Assert.That(AlbumNode(capacity, "m_textSlotDay").activeInHierarchy, Is.True, "滑到底，最后一格是空位");
    }

    /// <summary>网格和大图都用当前经营日的底色，看别的天的照片不变；全部完成后用最后一天的。</summary>
    [UnityTest]
    public IEnumerator StarAlbumBackdropFollowsToday() => Run(BackdropSteps());

    private static IEnumerator BackdropSteps()
    {
        yield return LoadLogin();
        foreach (int day in new[] { 2, 6 })
            yield return OnStarBoard(null, session =>
            {
                FastForwardTo(session, day, ForwardStop.AllOrders);
                TakePhoto(session);
            }, session => BackdropIs(session, day));
    }

    private static IEnumerator BackdropIs(IMergeBoardSession session, int day)
    {
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAlt");
        yield return SameBackdrop("网格");
        foreach (int other in Enumerable.Range(1, day))
        {
            yield return PressAlbum(other);
            yield return SameBackdrop($"看第 {other} 天的照片");
            yield return PressStar("m_btnAlbumBack");
        }
        if (day != session.Rules.Days.Count)
            yield break;
        yield return PressStar("m_btnStarAction");
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后日程窗口关闭");
        yield return SkipForwardedPresentation();
        Assert.That(session.State.AllDaysCompleted, Is.True);
        yield return OpenAlbum();
        yield return SameBackdrop("全部完成后");

        IEnumerator SameBackdrop(string at)
        {
            yield return null;
            var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == day);
            Assert.That(Find("m_imgAlbumScene").GetComponent<Image>().sprite.name, Is.EqualTo(row.BlurBackdrop), $"第 {day} 天{at}：背景图");
            var tones = Find("m_rectSky").GetComponent<CanvasRenderer>().GetMesh().colors32.Select(tone => ColorUtility.ToHtmlStringRGBA(tone)).ToHashSet();
            Assert.That(new[] { row.BackdropGradient.Top, row.BackdropGradient.Middle, row.BackdropGradient.Bottom, row.AlbumTint }
                .Where(tone => !tones.Contains(tone)), Is.Empty, $"第 {day} 天{at}：渐变和淡色罩");
            Assert.That(Exists("m_imgScene") || Exists("m_goAudience"), Is.False, $"第 {day} 天{at}：演出的画面不再画");
        }
    }

    /// <summary>
    /// 受控配置里有 8 天的照片：上下滚动后每格仍是自己那天的，不会互相顶掉；每帧最多合成一张；
    /// 离视口超过一屏的释放，滚回来再合成；关窗后全部释放。
    /// </summary>
    [UnityTest]
    public IEnumerator StarAlbumKeepsEachDaysPrint() => Run(OnScreen1080(target => EightPhotos(target)));

    private static IEnumerator EightPhotos(RenderTexture target)
    {
        // 第 7、8 天借用第 1 天的日程，各选一种应援色，八张照片都不一样。
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 1);
        var shots = new List<MergeShotConfig>();
        var extra = new List<MergeSchedule>();
        try
        {
            for (int i = 1; i <= 2; i++)
            {
                int id = 9000 + i;
                extra.Add(new MergeSchedule(id, 6 + i, new[] { row.Choices[i] }));
                TbMergeScheduleConfig.DataMap[id] = row.DeepCopy();
                foreach (var shot in TbMergeShotConfig.DataList.Where(item => item.ScheduleId == row.Id))
                {
                    var copy = shot.DeepCopy();
                    copy.ScheduleId = id;
                    shots.Add(copy);
                }
            }
            TbMergeShotConfig.DataList.AddRange(shots);
            yield return AlbumBoard(8, extra, () => EightPhotoSteps(target));
        }
        finally
        {
            foreach (var schedule in extra)
                TbMergeScheduleConfig.DataMap.Remove(schedule.Id);
            foreach (var copy in shots)
                TbMergeShotConfig.DataList.Remove(copy);
        }
    }

    private static IEnumerator EightPhotoSteps(RenderTexture target)
    {
        int[] all = Enumerable.Range(1, 8).ToArray();
        yield return AlbumEntry();
        var prints = new PrintWatch();
        TapStar("m_btnStarAlbum");
        yield return Until(() => AlbumShows(all));
        var images = all.ToDictionary(day => day, AlbumImage);
        Assert.That(all.SelectMany(a => all.Where(b => b < a && images[a].SequenceEqual(images[b]))), Is.Empty, "八张照片各不相同");
        Assert.That(prints.Total, Is.EqualTo(8), "每张只合成一次");

        SwipeAlbum(10000);
        yield return null;
        yield return null;
        Assert.That(all.Where(day => AlbumShows(day)), Is.EqualTo(new[] { 5, 6, 7, 8 }), "离视口超过一屏的成片不留");
        Assert.That(prints.Left, Is.EqualTo(4), "释放了四张");
        yield return Until(() => true);
        Assert.That(prints.Total, Is.EqualTo(8), "看不到的不合成");

        SwipeAlbum(-10000);
        yield return Until(() => AlbumShows(all));
        foreach (int day in all)
            Assert.That(AlbumImage(day), Is.EqualTo(images[day]), $"滚回来后第 {day} 格仍是自己那天的");
        Assert.That(prints.MostPerFrame, Is.EqualTo(1), "每帧最多合成一张");
        SwipeAlbum(500);
        yield return PressAlbum(7);
        Assert.That(SignedImage(), Is.EqualTo(images[7]), "第 7 天的大图");
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo("NO.007"));
        yield return PressStar("m_btnAlbumBack");
        yield return CloseAlbum(prints);

        IEnumerator Until(Func<bool> done)
        {
            int frame = 0;
            do
            {
                Assert.That(frame++, Is.LessThan(120), "成片都合成出来");
                yield return null;
                prints.Sample();
            } while (!done() || frame < 3);
        }
    }

    /// <summary>四张未合成的照片：每帧最多多出一张成片，没轮到的位置是写着编号的空相框；合成完不再合成，关窗后全部释放。</summary>
    [UnityTest]
    public IEnumerator StarAlbumComposesOnePhotoPerFrame() => Run(OnAlbumBoard(ComposePerFrameSteps));

    private static IEnumerator ComposePerFrameSteps(RenderTexture target)
    {
        yield return AlbumEntry();
        var prints = new PrintWatch();
        TapStar("m_btnStarAlbum");
        int blank = 0;
        for (int frame = 0; ShownThumbs() < ALBUM_PHOTOS; frame++)
        {
            Assert.That(frame, Is.LessThan(120), "四张照片都合成出来");
            yield return null;
            prints.Sample();
            if (!Exists("m_goStarGrid"))
                continue;
            for (int day = 1; day <= ALBUM_PHOTOS; day++)
            {
                Assert.That(AlbumNode(day, "m_textSlotNumber").GetComponent<Text>().text, Is.EqualTo($"NO.{day:000}"), "相框一开始就写编号");
                Assert.That(AlbumNode(day, "m_imgSlotLock").activeInHierarchy, Is.False, "空相框不上锁");
                if (!AlbumShows(day))
                    blank++;
            }
        }
        for (int i = 0; i < 5; i++)
        {
            yield return null;
            prints.Sample();
        }
        yield return Linger(.8f);
        yield return CaptureSettled("star-album-grid", target: target);
        Assert.That(prints.MostPerFrame, Is.EqualTo(1), "每帧最多合成一张");
        Assert.That(prints.Total, Is.EqualTo(ALBUM_PHOTOS), "每张只合成一次");
        Assert.That(blank, Is.GreaterThan(0), "没轮到的位置先显示空相框");

        yield return CloseAlbum(prints);
    }

    /// <summary>合成中滑走、点开没合成的照片：都不报错，已合成的不重复合成，关窗后没有遗留的成片。</summary>
    [UnityTest]
    public IEnumerator StarAlbumComposingIsInterruptible() => Run(OnAlbumBoard(InterruptSteps));

    private static IEnumerator InterruptSteps(RenderTexture target)
    {
        yield return AlbumEntry();
        var prints = new PrintWatch();
        yield return OpenUntilFirstThumb(prints);

        // 四张照片都滑出视口，但离得不到一屏。
        SwipeAlbum(1100);
        for (int i = 0; i < 5; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(prints.Total, Is.EqualTo(1), "滑走后不再合成看不到的照片");

        SwipeAlbum(-1100);
        Assert.That(AlbumShows(1), Is.True, "滑回来时已合成的直接显示");
        Assert.That(ShownThumbs(), Is.EqualTo(1));
        TapAlbum(ALBUM_PHOTOS);
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo($"NO.{ALBUM_PHOTOS:000}"));
        var large = SignedImage();
        for (int i = 0; i < 5; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(prints.Total, Is.EqualTo(2), "点开空相框当场合成这一张，看大图时不合成别的");

        TapStar("m_btnAlbumBack");
        yield return FillAlbum(prints);
        Assert.That(AlbumImage(ALBUM_PHOTOS), Is.EqualTo(large), "缩略图与大图是同一张");
        Assert.That(prints.Total, Is.EqualTo(ALBUM_PHOTOS), "每张只合成一次");
        Assert.That(prints.MostPerFrame, Is.EqualTo(1), "中断前后每帧都不超过一张");
        yield return CloseAlbum(prints);
    }

    /// <summary>只合成了一张就关窗：不再合成，也没有遗留的成片；重开后从头合成，照片和完整看过的那次一样。</summary>
    [UnityTest]
    public IEnumerator StarAlbumComposingStopsWhenClosedAndRestarts() => Run(OnAlbumBoard(CloseAndReopenSteps));

    private static IEnumerator CloseAndReopenSteps(RenderTexture target)
    {
        // 先不打断地看一遍，留一张照片作对照。
        yield return AlbumEntry();
        var prints = new PrintWatch();
        TapStar("m_btnStarAlbum");
        yield return FillAlbum(prints);
        var whole = AlbumImage(ALBUM_PHOTOS);
        yield return CloseAlbum(prints);

        yield return AlbumEntry();
        prints = new PrintWatch();
        yield return OpenUntilFirstThumb(prints);
        yield return CloseAlbum(prints);
        Assert.That(prints.Total, Is.EqualTo(1), "关窗后不再合成");

        yield return AlbumEntry();
        prints = new PrintWatch();
        TapStar("m_btnStarAlbum");
        yield return FillAlbum(prints);
        Assert.That(prints.Total, Is.EqualTo(ALBUM_PHOTOS), "重开后从头合成");
        Assert.That(AlbumImage(ALBUM_PHOTOS), Is.EqualTo(whole), "重开后照片不变");
        yield return CloseAlbum(prints);
    }

    /// <summary>
    /// 六天收齐后的相册照策划版 game.css 的 .album-*（#600）：相纸比例和圆角、停放角度、印章位置和文字、编号颜色；
    /// 当天照片才带入册贴纸、往另一侧歪，没领取时也写编号。最后一天领取后经营日不变，这张照片仍带贴纸
    /// （策划版“六日相册实机预览.png”）。三档屏幕各开一局，1080×2400 那档逐张看大图并领取。
    /// </summary>
    [UnityTest]
    public IEnumerator StarAlbumCardsFollowThePlanner() => Run(AlbumCards());

    private static IEnumerator AlbumCards()
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-cards", target => OnStarBoard(null, session =>
        {
            FastForwardTo(session, 6, ForwardStop.AllOrders);
            TakePhoto(session);
        }, session => AlbumCardSteps(session, target)), () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator AlbumCardSteps(IMergeBoardSession session, RenderTexture target)
    {
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAlt");
        yield return AssertAlbumGrid(session);
        AssertInSafeArea(target, "m_btnStarAction");
        yield return Linger(1);
        yield return CaptureSettled($"{target.name}-grid", target: target);
        if (Shooting)
        {
            SwipeAlbum(1380);
            yield return CaptureSettled($"{target.name}-middle", target: target);
            SwipeAlbum(5000);
            yield return CaptureSettled($"{target.name}-bottom", target: target);
            SwipeAlbum(-5000);
            yield return null;
        }
        bool full = target.width == 1080 && target.height == 2400;
        for (int day = full ? 1 : 5; day <= 6; day++)
        {
            yield return PressAlbum(day);
            yield return AssertLargeCard(day, day == 6);
            AssertInSafeArea(target, "m_btnAlbumBack");
            yield return Linger(.3f);
            yield return CaptureSettled($"{target.name}-day{day}", target: target);
            yield return PressStar("m_btnAlbumBack");
        }
        if (!full)
            yield break;

        yield return PressStar("m_btnStarAction");
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后日程窗口关闭");
        yield return SkipForwardedPresentation();
        yield return OpenAlbum();
        yield return AssertAlbumGrid(session);
        yield return PressAlbum(6);
        yield return AssertLargeCard(6, true);
    }

    /// <summary>第 6 天的网格：六张照片都合成出来，再逐张核对外观和已收录数，领取前后一样。</summary>
    private static IEnumerator AssertAlbumGrid(IMergeBoardSession session)
    {
        const int today = 6;
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4, 5, 6), "六张照片都合成出来");
        Assert.That(Shown("m_textAlbumCount"), Does.EndWith("6 / 18"), "已收录数包含待领取的");
        for (int day = 1; day <= today; day++)
        {
            string at = $"网格第 {day} 天";
            var row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[day].Id];
            var card = AlbumNode(day, "m_btnSlot").transform;
            AssertTilt(card, day == today ? -.054f : .044f, at);
            AssertPaper(AlbumNode(day, "m_rectSlotSheet"), at);
            AssertStamp(AlbumNode(day, "m_textSlotStamp"), card, 375f / 900, day, row, at, s_albumStamp);
            Assert.That(AlbumNode(day, "m_textSlotTitle").GetComponent<Text>().text, Is.EqualTo(G.R(row.PhotoTitleTextId)), $"{at}：片名");
            var number = AlbumNode(day, "m_textSlotNumber").GetComponent<Text>();
            Assert.That(number.text, Is.EqualTo($"NO.{day:000}"), $"{at}：编号");
            Assert.That(Hex(number.color), Is.EqualTo(0x255860), $"{at}：编号颜色");
            Assert.That(AlbumNode(day, "m_imgSlotSticker").activeInHierarchy, Is.EqualTo(day == today), $"{at}：只有当天带贴纸");
        }
    }

    /// <summary>等相册大图停好再核对外观。</summary>
    private static IEnumerator AssertLargeCard(int day, bool today)
    {
        string at = $"第 {day} 天大图";
        yield return WaitFor(() => Mathf.Abs(Find("m_imgPrint").transform.localScale.x - 937f / 900) < 1e-3f, $"{at}停好，宽 937");
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == day);
        var card = Find("m_imgPrint").transform;
        AssertDesignPoint("m_imgPrint", new Vector2(540, 1086), at);
        AssertTilt(card, .019f, at);
        AssertPaper(Find("m_rectSheet"), at);
        AssertStamp(Find("m_textStamp"), card, 1, day, row, at, s_albumStamp);
        AssertLabelSeats(true, at);
        Assert.That(Shown("m_textPhotoTitle"), Is.EqualTo(G.R(row.PhotoTitleTextId)), $"{at}：片名");
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo($"NO.{day:000}"), $"{at}：编号");
        Assert.That(Hex(Find("m_textPhotoNumber").GetComponent<Text>().color), Is.EqualTo(0x255860), $"{at}：编号颜色");
        Assert.That(Exists("m_imgDiaryCollected"), Is.EqualTo(today), $"{at}：只有当天带贴纸");
        Assert.That(Shown("m_textSceneCaption"), Is.Empty, $"{at}：不写选项名");
    }

    private static void AssertTilt(Transform card, float radians, string at) =>
        Assert.That(Mathf.DeltaAngle(radians * Mathf.Rad2Deg, card.localEulerAngles.z), Is.EqualTo(0).Within(.05f), $"{at}：相纸倾斜");

    private static void AssertPaper(string sheet, string at) => AssertPaper(Find(sheet), at);

    /// <summary>底纸是 900×1042 的圆角：不透明的部分够到四边，够不到四角。</summary>
    private static void AssertPaper(GameObject sheet, string at)
    {
        var mesh = sheet.GetComponent<CanvasRenderer>().GetMesh();
        var solid = mesh.vertices.Zip(mesh.colors32, (point, color) => (point, color)).Where(v => v.color.a == 255).Select(v => v.point).ToArray();
        Assert.That(solid.Max(p => p.x), Is.EqualTo(450).Within(3), $"{at}：相纸宽 900");
        Assert.That(solid.Max(p => p.y), Is.EqualTo(521).Within(3), $"{at}：相纸高 1042");
        Assert.That(solid.Min(p => Vector2.Distance(p, new Vector2(450, 521))), Is.InRange(7, 12), $"{at}：圆角半径 22");
    }

    // 印章底色和边框：相册里各天统一，前四天的结算各有一套。
    private static readonly int[] s_albumStamp = { 0x0f323c, 0xffefc9 };
    private static readonly int[][] s_resultStamps =
        { new[] { 0x311034, 0xffebc1 }, new[] { 0x3e3428, 0xffebb8 }, new[] { 0x491637, 0xffefb8 }, s_albumStamp };

    private static void AssertStamp(string label, Transform card, float scale, int day, MergeScheduleConfig row, string at, int[] tones) =>
        AssertStamp(Find(label), card, scale, day, row, at, tones);

    /// <summary>印章：第 2、3 天在左下，其余在右下，往左抬；<paramref name="scale"/> 为卡片与 900×1042 相纸的比。</summary>
    private static void AssertStamp(GameObject text, Transform card, float scale, int day, MergeScheduleConfig row, string at, int[] tones)
    {
        Assert.That(text.GetComponent<Text>().text, Is.EqualTo(G.R(row.StampTextId)), $"{at}：印章文字");
        Vector2 center = card.InverseTransformPoint(text.transform.parent.position) / scale;
        Assert.That(new[] { center.x, center.y }, Is.EqualTo(new[] { day is 2 or 3 ? -275.4f : 289, -265 }).Within(1), $"{at}：印章位置");
        float angle = Mathf.DeltaAngle(card.eulerAngles.z, text.transform.eulerAngles.z);
        Assert.That(angle, Is.EqualTo(.19f * Mathf.Rad2Deg).Within(.05f), $"{at}：印章倾斜");
        Assert.That(Hex(text.GetComponent<Text>().color), Is.EqualTo(0xfff1c6), $"{at}：印章字色");
        var plate = text.transform.parent.GetComponent<CanvasRenderer>().GetMesh();
        Assert.That(plate.colors32.Select(Hex).Distinct(), Is.EquivalentTo(tones), $"{at}：印章底色和边框");
    }

    /// <summary>1080×2400 一档屏幕上，前四天照片都已收藏的 GM 离线棋盘。</summary>
    private static IEnumerator OnAlbumBoard(Func<RenderTexture, IEnumerator> steps) =>
        OnScreen1080(target => AlbumBoard(ALBUM_PHOTOS, Array.Empty<MergeSchedule>(), () => steps(target)));

    private static IEnumerator OnScreen1080(Func<RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnScreen(new Vector2Int(1080, 2400), "star-album-1080x2400", steps,
            () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    /// <summary>前 <paramref name="photos"/> 天照片都已收藏的棋盘；超过正式天数的日子由 <paramref name="extra"/> 给日程。</summary>
    private static IEnumerator AlbumBoard(int photos, IReadOnlyList<MergeSchedule> extra, Func<IEnumerator> steps)
    {
        using var scope = new SessionScope();
        var production = SessionScope.ProductionRules;
        var tables = ControlledTables(production, "album-test");
        tables.Schedules = production.Schedules.Values.Concat(extra).ToArray();
        tables.Days = Enumerable.Range(1, 12).Select(day => day <= production.Days.Count
            ? production.Days[day - 1]
            : new MergeDay(day, Array.Empty<RewardEntry>(), production.Days[0].OrderIds)).ToArray();
        var session = scope.Create(MergeRules.FromTables(tables));
        try
        {
            FastForwardTo(session, photos + 1);
            Assert.That(session.State.Photos.Select(photo => photo.Day), Is.EqualTo(Enumerable.Range(1, photos)));
            scope.Use(session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps();
        }
        finally
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>打开带相册入口的进度弹窗，入口可点。</summary>
    private static IEnumerator AlbumEntry()
    {
        yield return PressStar("m_btnDay");
        yield return WaitFor(() => Exists("m_btnStarAlbum"), "相册入口");
        yield return null;
    }

    /// <summary>与 <see cref="PressStar"/> 相同，但不让出帧：按下的这一帧起由调用方逐帧观察。</summary>
    private static void TapStar(string name)
    {
        var node = Find(name);
        Assert.That(node.GetComponent<Button>().IsInteractable(), Is.True, $"{name} 可点");
        Canvas.ForceUpdateCanvases();
        ScreenPointer.Press(ScreenCenter(node), node).Release();
    }

    private static int ShownThumbs() => Enumerable.Range(1, ALBUM_PHOTOS).Count(day => AlbumShows(day));

    private static IEnumerator OpenUntilFirstThumb(PrintWatch prints)
    {
        TapStar("m_btnStarAlbum");
        for (int frame = 0; ShownThumbs() == 0; frame++)
        {
            Assert.That(frame, Is.LessThan(120), "第一张照片合成出来");
            yield return null;
            prints.Sample();
        }
        Assert.That(ShownThumbs(), Is.EqualTo(1), "停在只合成了一张的时候");
    }

    private static IEnumerator FillAlbum(PrintWatch prints)
    {
        for (int frame = 0; ShownThumbs() < ALBUM_PHOTOS; frame++)
        {
            Assert.That(frame, Is.LessThan(120), "四张照片都合成出来");
            yield return null;
            prints.Sample();
        }
    }

    private static IEnumerator CloseAlbum(PrintWatch prints)
    {
        TapStar("m_btnStarAction");
        for (int i = 0; i < 3; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(Exists(nameof(StarScheduleUI)), Is.False, "相册已关闭");
        Assert.That(prints.Left, Is.Zero, "关窗后成片都已释放");
    }

    /// <summary>
    /// 显存里的图可能被系统收走（#642）：第 1 天的水晶星和结算相纸、第 4 天的试妆镜和取景、相册的缩略图和大图，
    /// 显示着的时候释放，下一帧都照原样画回来；切后台再回来，结算还是那张照片；关窗后没有遗留。
    /// </summary>
    [UnityTest]
    public IEnumerator StarPhotosComeBackWhenLost() => Run(OnScreen1080(LostSteps));

    private static IEnumerator LostSteps(RenderTexture target)
    {
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), _ => LostInConcert(target));
        yield return OnStarBoard(null, session => FastForwardTo(session, 4, ForwardStop.AllOrders), _ => LostInCampaign(target));
        yield return WaitRealSeconds(.2f);
        yield return AlbumBoard(ALBUM_PHOTOS, Array.Empty<MergeSchedule>(), () => LostInAlbum(target));
    }

    private static IEnumerator LostInConcert(RenderTexture target)
    {
        yield return WaitForIdle();
        var prints = new PrintWatch();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists(STAR_OPTION + 1), "选色");
        yield return PressStar(STAR_OPTION + 1);
        yield return ComesBack(target, "jewel", Find("m_rimgJewel"));
        yield return PressStar("m_btnStarAction");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_btnShutter"), "取景");
        yield return PressStar("m_btnShutter");
        yield return WaitForSettlement();
        yield return ComesBack(target, "result", Find("m_rimgPhotograph"));

        // 真切后台时棋盘页会关掉日程窗口，回来后重开到结算、重新合成。
        var photo = SignedImage();
        var released = PaintedImage(Find("m_rimgPhotograph"));
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitFor(() => released == null, "切后台时释放成片");
        yield return WaitForSettlement();
        Assert.That(SignedImage(), Is.EqualTo(photo), "回到前台，结算还是那张照片");
        yield return CaptureTarget(target, "lost-result-4-resumed");
        yield return NothingLeft("第 1 天", prints);
    }

    private static IEnumerator LostInCampaign(RenderTexture target)
    {
        yield return WaitForIdle();
        var prints = new PrintWatch();
        yield return PressStar("m_btnStarEntry");
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists(STAR_OPTION + 2), "试色");
        yield return PressStar(STAR_OPTION + 2);
        yield return ComesBack(target, "mirror", Find("m_rimgLip"));
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnPump"), "试香台");
        yield return PressStar("m_btnPump");
        yield return WaitFor(() => Exists("m_btnShutter"), "取景");
        yield return ComesBack(target, "selfie", Find("m_rimgSelfie"));
        yield return NothingLeft("第 4 天", prints);
    }

    private static IEnumerator LostInAlbum(RenderTexture target)
    {
        yield return AlbumEntry();
        var prints = new PrintWatch();
        TapStar("m_btnStarAlbum");
        yield return WaitFor(() => AlbumShows(1, 2, 3, 4), "四张照片");
        yield return ComesBack(target, "album", Enumerable.Range(1, ALBUM_PHOTOS).Select(day => AlbumNode(day, "m_rimgSlotThumb")).ToArray());
        yield return PressAlbum(3);
        yield return ComesBack(target, "large", Find("m_rimgPhotograph"));
        yield return NothingLeft("相册", prints);
    }

    /// <summary><paramref name="prints"/> 在打开日程窗口前建好；关窗前先确认它认得到画出来的图，关窗后一张不留。</summary>
    private static IEnumerator NothingLeft(string where, PrintWatch prints)
    {
        Assert.That(prints.Left, Is.GreaterThan(0), $"{where}：关窗前有画出来的图");
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return null;
        yield return null;
        Assert.That(prints.Left, Is.Zero, $"{where}：关窗后不留");
    }

    // 取图时存丢失前、丢失时、恢复后的画面，和恢复后的图本身。
    private static IEnumerator ComesBack(RenderTexture target, string what, params GameObject[] nodes)
    {
        yield return Linger(1);
        yield return CaptureTarget(target, $"lost-{what}-1-before");
        var images = nodes.Select(PaintedImage).ToArray();
        var before = nodes.Select(ImageBytes).ToArray();
        if (Shooting)
        {
            foreach (var image in images)
                image.Release();
            foreach (var camera in Camera.allCameras.OrderBy(camera => camera.depth))
                camera.Render();
            var lost = ReadTarget(target);
            File.WriteAllBytes($"{SCREENSHOT_DIRECTORY}/lost-{what}-2-lost.png", lost.EncodeToPNG());
            UnityEngine.Object.Destroy(lost);
        }
        foreach (var image in images)
            image.Release();
        Assert.That(images.Select(image => image.IsCreated()), Has.All.False, $"{what}：已释放");
        yield return null;
        Assert.That(images.Select(image => image.IsCreated()), Has.All.True, $"{what}：重新画过");
        Assert.That(nodes.Select(PaintedImage), Is.EqualTo(images), $"{what}：还是原来的图");
        for (int i = 0; i < nodes.Length; i++)
        {
            var after = ImageBytes(nodes[i]);
            Assert.That(after, Is.EqualTo(before[i]), $"{what} 第 {i + 1} 张：照原样画回来");
            if (Shooting)
                File.WriteAllBytes($"{SCREENSHOT_DIRECTORY}/lost-{what}-image{i + 1}.png", after);
        }
        yield return CaptureTarget(target, $"lost-{what}-3-after");
    }

    /// <summary>
    /// 数新出现的渲染纹理：建它时没有、之后多出来的，在打开日程窗口前建。相册里只有合成照片会新建，逐帧数的就是成片；
    /// 演出里另有水晶星和试妆镜。
    /// </summary>
    private sealed class PrintWatch
    {
        private readonly HashSet<RenderTexture> m_before = Alive();
        private readonly HashSet<RenderTexture> m_seen = new();

        public int Total => m_seen.Count;
        public int MostPerFrame { get; private set; }
        public int Left => Alive().Count(print => !m_before.Contains(print));

        public void Sample()
        {
            int before = m_seen.Count;
            m_seen.UnionWith(Alive().Where(print => !m_before.Contains(print)));
            MostPerFrame = Mathf.Max(MostPerFrame, m_seen.Count - before);
        }

        // 引擎的临时纹理（合成签名照时借用）带隐藏标志，不算。
        private static HashSet<RenderTexture> Alive() => new(Resources.FindObjectsOfTypeAll<RenderTexture>()
            .Where(texture => texture.hideFlags == HideFlags.None));
    }
}
