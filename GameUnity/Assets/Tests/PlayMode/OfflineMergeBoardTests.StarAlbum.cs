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
/// 相册分帧合成（spec #530「日程窗口」，票 #545）：快进到第 5 天，第一页有四张照片，每次打开相册窗口都要重新合成。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const int ALBUM_PHOTOS = 4;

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
            for (int slot = 0; slot < ALBUM_PHOTOS; slot++)
            {
                Assert.That(Shown($"m_textAlbumDay{slot}"), Is.EqualTo($"NO.{slot + 1:000}"), "相框一开始就写编号");
                Assert.That(Exists($"m_imgStarLock{slot}"), Is.False, "空相框不上锁");
                if (!Exists($"m_rimgThumb{slot}"))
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

    /// <summary>合成中翻页、点开没合成的照片、关窗、重开：都不报错，已合成的不重复合成，关窗后没有遗留的成片。</summary>
    [UnityTest]
    public IEnumerator StarAlbumComposingIsInterruptible() => Run(OnAlbumBoard(InterruptSteps));

    private static IEnumerator InterruptSteps(RenderTexture target)
    {
        yield return AlbumEntry();
        var prints = new PrintWatch();
        yield return OpenUntilFirstThumb(prints);

        TapStar("m_btnStarNext");
        for (int i = 0; i < 5; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(Exists("m_imgStarLock0"), Is.True, "第二页还没有照片");
        Assert.That(Shown("m_textAlbumDay0"), Is.EqualTo(G.R(StarScheduleUI.TEXT_DAY, StarScheduleUI.PageSize + 1)), "没有日程的日子写第几天");
        Assert.That(prints.Total, Is.EqualTo(1), "翻走后不再合成上一页");

        TapStar("m_btnStarPrev");
        Assert.That(Exists("m_rimgThumb0"), Is.True, "翻回来时已合成的直接显示");
        Assert.That(ShownThumbs(), Is.EqualTo(1));
        TapStar($"m_btnAlbumSlot{ALBUM_PHOTOS - 1}");
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo($"NO.{ALBUM_PHOTOS:000}"));
        var large = SignedImage();
        for (int i = 0; i < 5; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(prints.Total, Is.EqualTo(2), "点开空相框当场合成这一张，看大图时不合成别的");

        TapStar("m_btnStarAlt");
        yield return FillAlbum(prints);
        Assert.That(SignedImage($"m_rimgThumb{ALBUM_PHOTOS - 1}"), Is.EqualTo(large), "缩略图与大图是同一张");
        Assert.That(prints.Total, Is.EqualTo(ALBUM_PHOTOS), "每张只合成一次");
        Assert.That(prints.MostPerFrame, Is.EqualTo(1), "中断前后每帧都不超过一张");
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
        Assert.That(SignedImage($"m_rimgThumb{ALBUM_PHOTOS - 1}"), Is.EqualTo(large), "重开后照片不变");
        yield return CloseAlbum(prints);
    }

    /// <summary>
    /// 六天收齐后的相册照策划版 game.css 的 .album-*（#600）：相纸比例和圆角、停放角度、印章位置和文字、编号颜色；
    /// 当天照片才带入册贴纸、往另一侧歪，编号处待领取时写预览。最后一天领取后经营日不变，这张照片仍带贴纸，只把预览换成编号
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
        yield return AssertAlbumGrid(session, true);
        yield return Linger(1);
        yield return CaptureSettled($"{target.name}-grid", target: target);
        bool full = target.width == 1080 && target.height == 2400;
        for (int day = full ? 1 : 5; day <= 6; day++)
        {
            yield return PressStar($"m_btnAlbumSlot{day - 1}");
            yield return AssertLargeCard(day, day == 6);
            yield return Linger(.3f);
            yield return CaptureSettled($"{target.name}-day{day}", target: target);
            yield return PressStar("m_btnStarAlt");
        }
        if (!full)
            yield break;

        yield return PressStar("m_btnStarAction");
        yield return WaitForSettlement();
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "领取后日程窗口关闭");
        yield return SkipForwardedPresentation();
        yield return OpenAlbum();
        yield return AssertAlbumGrid(session, false);
        yield return PressStar("m_btnAlbumSlot5");
        yield return AssertLargeCard(6, true);
    }

    /// <summary>
    /// 第 6 天的网格：六张照片都合成出来，再逐张核对外观和已收录数；<paramref name="pending"/> 为第 6 天的照片还没领取。
    /// </summary>
    private static IEnumerator AssertAlbumGrid(IMergeBoardSession session, bool pending)
    {
        const int today = 6;
        yield return WaitFor(() => Enumerable.Range(0, 6).All(slot => Exists($"m_rimgThumb{slot}")), "六张照片都合成出来");
        Assert.That(Shown("m_textSceneCaption"), Does.EndWith($"   {(pending ? 5 : 6)} / 6"), "已收录数不含待领取的");
        for (int slot = 0; slot < 6; slot++)
        {
            int day = slot + 1;
            string at = $"网格第 {day} 天";
            var row = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[day].Id];
            var card = Find($"m_btnAlbumSlot{slot}").transform;
            AssertTilt(card, day == today ? -.054f : .044f, at);
            AssertPaper($"m_rectAlbumSheet{slot}", at);
            AssertStamp($"m_textAlbumStamp{slot}", card, 375f / 900, day, row, at, s_albumStamp);
            Assert.That(Shown($"m_textAlbumTitle{slot}"), Is.EqualTo(G.R(row.PhotoTitleTextId)), $"{at}：片名");
            Assert.That(Shown($"m_textAlbumDay{slot}"), Is.EqualTo(pending && day == today ? G.R(51000641) : $"NO.{day:000}"), $"{at}：编号");
            Assert.That(Hex(Find($"m_textAlbumDay{slot}").GetComponent<Text>().color), Is.EqualTo(0x255860), $"{at}：编号颜色");
            Assert.That(Exists($"m_imgAlbumSticker{slot}"), Is.EqualTo(day == today), $"{at}：只有当天带贴纸");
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
        AssertPaper("m_rectSheet", at);
        AssertStamp("m_textStamp", card, 1, day, row, at, s_albumStamp);
        Assert.That(Shown("m_textPhotoTitle"), Is.EqualTo(G.R(row.PhotoTitleTextId)), $"{at}：片名");
        Assert.That(Shown("m_textPhotoNumber"), Is.EqualTo($"NO.{day:000}"), $"{at}：编号");
        Assert.That(Hex(Find("m_textPhotoNumber").GetComponent<Text>().color), Is.EqualTo(0x255860), $"{at}：编号颜色");
        Assert.That(Exists("m_imgDiaryCollected"), Is.EqualTo(today), $"{at}：只有当天带贴纸");
    }

    private static void AssertTilt(Transform card, float radians, string at) =>
        Assert.That(Mathf.DeltaAngle(radians * Mathf.Rad2Deg, card.localEulerAngles.z), Is.EqualTo(0).Within(.05f), $"{at}：相纸倾斜");

    /// <summary>底纸是 900×1042 的圆角：不透明的部分够到四边，够不到四角。</summary>
    private static void AssertPaper(string sheet, string at)
    {
        var mesh = Find(sheet).GetComponent<CanvasRenderer>().GetMesh();
        var solid = mesh.vertices.Zip(mesh.colors32, (point, color) => (point, color)).Where(v => v.color.a == 255).Select(v => v.point).ToArray();
        Assert.That(solid.Max(p => p.x), Is.EqualTo(450).Within(3), $"{at}：相纸宽 900");
        Assert.That(solid.Max(p => p.y), Is.EqualTo(521).Within(3), $"{at}：相纸高 1042");
        Assert.That(solid.Min(p => Vector2.Distance(p, new Vector2(450, 521))), Is.InRange(7, 12), $"{at}：圆角半径 22");
    }

    // 印章底色和边框：相册里各天统一，前四天的结算各有一套。
    private static readonly int[] s_albumStamp = { 0x0f323c, 0xffefc9 };
    private static readonly int[][] s_resultStamps =
        { new[] { 0x311034, 0xffebc1 }, new[] { 0x3e3428, 0xffebb8 }, new[] { 0x491637, 0xffefb8 }, s_albumStamp };

    /// <summary>印章：第 2、3 天在左下，其余在右下，往左抬；<paramref name="scale"/> 为卡片与 900×1042 相纸的比。</summary>
    private static void AssertStamp(string label, Transform card, float scale, int day, MergeScheduleConfig row, string at, int[] tones)
    {
        Assert.That(Shown(label), Is.EqualTo(G.R(row.StampTextId)), $"{at}：印章文字");
        var text = Find(label);
        Vector2 center = card.InverseTransformPoint(text.transform.position) / scale;
        Assert.That(new[] { center.x, center.y }, Is.EqualTo(new[] { day is 2 or 3 ? -275.4f : 289, -265 }).Within(1), $"{at}：印章位置");
        float angle = Mathf.DeltaAngle(card.eulerAngles.z, text.transform.eulerAngles.z);
        Assert.That(angle, Is.EqualTo(.19f * Mathf.Rad2Deg).Within(.05f), $"{at}：印章倾斜");
        Assert.That(Hex(text.GetComponent<Text>().color), Is.EqualTo(0xfff1c6), $"{at}：印章字色");
        var plate = text.transform.parent.GetComponent<CanvasRenderer>().GetMesh();
        Assert.That(plate.colors32.Select(Hex).Distinct(), Is.EquivalentTo(tones), $"{at}：印章底色和边框");
    }

    /// <summary>1080×2400 一档屏幕上，前四天照片都已收藏的 GM 离线棋盘。</summary>
    private static IEnumerator OnAlbumBoard(Func<RenderTexture, IEnumerator> steps)
    {
        yield return LoadLogin();
        yield return OnEveryScreen("star-album", target => target.width == 1080 && target.height == 2400 ? AlbumBoard(target, steps) : null,
            () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
    }

    private static IEnumerator AlbumBoard(RenderTexture target, Func<RenderTexture, IEnumerator> steps)
    {
        var previous = s_sessionField.GetValue(null);
        string saves = Path.Combine(Application.temporaryCachePath, $"album-{Guid.NewGuid():N}");
        // 正式配置的天数一页就装得下，受控天数补满两页，才有第二页可翻；两页都满，翻回来时格子一直激活，同一帧就能点。
        var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, null)).Rules;
        var tables = ControlledTables(production, "album-test");
        tables.Schedules = production.Schedules.Values.ToArray();
        tables.Days = Enumerable.Range(1, StarScheduleUI.PageSize * 2).Select(day => day <= production.Days.Count
            ? production.Days[day - 1]
            : new MergeDay(day, Array.Empty<RewardEntry>(), production.Days[0].OrderIds)).ToArray();
        var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, saves, MergeRules.FromTables(tables));
        try
        {
            FastForwardTo(session, ALBUM_PHOTOS + 1);
            Assert.That(session.State.Photos.Select(photo => photo.Day), Is.EqualTo(Enumerable.Range(1, ALBUM_PHOTOS)));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(target);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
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

    private static int ShownThumbs() => Enumerable.Range(0, ALBUM_PHOTOS).Count(slot => Exists($"m_rimgThumb{slot}"));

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
        TapStar("m_btnStarExit");
        for (int i = 0; i < 3; i++)
        {
            yield return null;
            prints.Sample();
        }
        Assert.That(Exists(nameof(StarScheduleUI)), Is.False, "相册已关闭");
        Assert.That(prints.Left, Is.Zero, "关窗后成片都已释放");
    }

    /// <summary>逐帧数新出现的成片：合成出来的纹理没有名字、边长 1254，底片是带名字的资源。</summary>
    private sealed class PrintWatch
    {
        private readonly HashSet<Texture2D> m_before = Alive();
        private readonly HashSet<Texture2D> m_seen = new();

        public int Total => m_seen.Count;
        public int MostPerFrame { get; private set; }
        public int Left => Alive().Count(print => !m_before.Contains(print));

        public void Sample()
        {
            int before = m_seen.Count;
            m_seen.UnionWith(Alive().Where(print => !m_before.Contains(print)));
            MostPerFrame = Mathf.Max(MostPerFrame, m_seen.Count - before);
        }

        private static HashSet<Texture2D> Alive() => new(Resources.FindObjectsOfTypeAll<Texture2D>()
            .Where(texture => texture.width == 1254 && texture.height == 1254 && texture.name.Length == 0));
    }
}
