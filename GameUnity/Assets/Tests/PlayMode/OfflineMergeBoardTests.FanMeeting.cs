using System.Collections;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    /// <summary>粉丝见面会（第 5 天）：递卡 → 跳过到纪念卡 → 签名 → 取景 → 快门。</summary>
    [UnityTest]
    public IEnumerator StarScheduleFanMeetingSigning() => Run(ScheduleDay(5, FanMeetingSteps, SigningClaimed));

    // 公用步骤直接提交照片时用：左右两袋的模板给花签，只有一个签名区的给左区那几笔。
    private static ScheduleInk PhotoInk(MergeSchedule schedule) => !schedule.RequiresInk ? null :
        TbMergeScheduleConfig.DataMap[schedule.Id].InkAreas.Count > 1 ? ScheduleInk.Flower : StarSigningPrint.Signature;

    // 整局那档：对白按时出现；空签名拍照被拒、轻点和卡片外不算落笔；手写、重写、一键签名描到一半接着写；
    // 签名页和取景各切后台再进一次；两段笔迹各合成一张，笔迹都在卡片内。另两档一键签名。
    private static IEnumerator FanMeetingSteps(ScheduleRun run)
    {
        var session = run.Session;
        yield return WaitFor(() => Exists("m_imgCast"), "递卡镜头");
        yield return CoversScreen(run, "welcome", true);
        SpansScreen(run, "m_imgCast");
        if (!run.Full)
        {
            yield return Linger(3.4f);
            yield return run.Shot("welcome", "m_btnStarSkip");
        }
        if (run.Full)
        {
            var line = TbMergeShotConfig.DataList.Single(shot => shot.ScheduleId == run.Row.Id && shot.Stage == MergeShotStage.Welcome).LineTextId;
            Assert.That(Shown("m_textSceneLine"), Is.Empty, "递卡还没到，没有对白");
            float start = Time.unscaledTime;
            yield return WaitFor(() => Shown("m_textSceneLine") == G.R(line), "粉丝开口");
            Assert.That(Time.unscaledTime - start, Is.GreaterThan(2f), "递卡之后才开口");
            Assert.That(Exists("m_btnStarSkip"), Is.True, "还在递卡镜头");
            yield return Linger(.7f);
            yield return run.Shot("welcome", "m_btnStarSkip");
        }
        yield return PressStar("m_btnStarSkip");
        yield return WaitFor(() => Exists("m_rectSigning"), "跳过到纪念卡");
        yield return CoversScreen(run, "sign", true);
        AssertUnsigned("进入签名页");
        yield return Linger(1.1f);
        yield return run.Shot("sign-empty", "m_btnStarAction");

        byte[] first = null;
        if (run.Full)
        {
            Assert.That(session.TrySubmit(MergeCommand.RecordSchedulePhoto(run.Day, run.Choice(0)), out var blank), Is.True);
            Assert.That(blank, Is.EqualTo(MergeRejection.InvalidPhotoChoice), "签名日不带笔迹拍照被拒");
            ScreenPointer.Press(InkScreenPoint(540, 1070)).Release();
            AssertUnsigned("轻点");
            yield return DrawStroke(new(300, 1500), new(700, 1500));
            AssertUnsigned("在卡片外写");

            yield return DrawStroke(new(220, 980), new(330, 1190), new(440, 960), new(560, 1180), new(700, 970), new(860, 1120));
            AssertSigned("手写一笔");
            AssertCardInk();
            yield return run.Shot("sign-hand", "m_btnStarAction", "m_btnStarPreset", "m_btnStarAlt");
            yield return ReenterSchedule("签名后");
            yield return WaitFor(() => Exists("m_rectSigning"), "重开回到签名页");
            AssertSigned("切后台再进");
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnShutter"), "带手写签名取景");
            first = SignedImage("m_rimgSelfie");
            AssertInkOnCard(run);
            yield return PressStar("m_btnStarAlt");
            AssertSigned("取景点重新签名，原笔迹还在");
            yield return PressStar("m_btnStarAlt");
            AssertUnsigned("重写");
        }

        yield return PressStar("m_btnStarAction");
        AssertSigned("一键签名刚开始描");
        if (run.Full)
            yield return DrawStroke(new(700, 1250), new(900, 1250));
        yield return Linger(2);
        yield return run.Shot("choose", "m_btnStarAction", "m_btnStarPreset", "m_btnStarAlt");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => Exists("m_btnShutter"), "带签名取景");
        yield return CoversScreen(run, "camera", true);
        var preview = SignedImage("m_rimgSelfie");
        if (run.Full)
        {
            Assert.That(preview, Is.Not.EqualTo(first), "不同的笔迹得到不同的照片");
            AssertInkOnCard(run);
            yield return ReenterSchedule("取景时");
            yield return WaitFor(() => Exists("m_btnShutter"), "重开回到取景");
            Assert.That(SignedImage("m_rimgSelfie"), Is.EqualTo(preview), "重开后合影不变");
        }
        yield return Linger(.9f);
        yield return run.Shot("photo", "m_btnShutter", "m_btnStarAction", "m_btnStarAlt");
        yield return PressStar("m_btnShutter");
        Assert.That(Exists("m_btnStarAction") || Exists(STAR_PRIZE_NAME + 0), Is.False, "相纸升起时还没有奖励和按钮");

        var ink = session.State.Photos.Last().Ink;
        Assert.That(ink.Copy().Length, Is.LessThanOrEqualTo(ScheduleInk.MaxBytes), "笔迹不超过单条指令的上限");
        Assert.That(ScheduleInk.TryRead(ink.Copy(), out _), Is.True, "笔迹格式接受");
        var strokes = ink.Unpack();
        Assert.That(strokes.All(stroke => stroke.Side == 0), Is.True, "只有一个签名区");
        Assert.That(strokes.Count, Is.EqualTo(run.Full ? 5 : 4), "一键签名四笔，整局那档又接着写了一笔");
        Assert.That(SignedImage(), Is.EqualTo(preview), "成片就是取景时的合影");
        Assert.That(Shown("m_textPhotoTitle"), Is.EqualTo(G.R(run.Row.PhotoTitleTextId)), "照片标题取日程表的照片标题");
        run.Print = preview;
    }

    private static void AssertUnsigned(string at)
    {
        Assert.That(Exists("m_btnStarPreset") || Exists("m_btnStarAlt") || Exists("m_btnShutter"), Is.False, $"{at}：没有签名，不能合影也不用重写");
        Assert.That(Find("m_btnStarAction").GetComponentInChildren<Text>().text, Is.EqualTo(FanShotText(MergeShotStage.Sign)), $"{at}：只有一键签名");
    }

    private static void AssertSigned(string at)
    {
        foreach (var name in new[] { "m_btnStarAction", "m_btnStarPreset", "m_btnStarAlt" })
            Assert.That(Exists(name) && Find(name).GetComponent<Button>().IsInteractable(), Is.True, $"{at}：{name} 可用");
        Assert.That(Find("m_btnStarAction").GetComponentInChildren<Text>().text, Is.EqualTo(FanShotText(MergeShotStage.Pen)), $"{at}：可以合影");
    }

    private static string FanShotText(MergeShotStage stage) => G.R(TbMergeShotConfig.DataList
        .Single(shot => shot.Stage == stage && TbMergeScheduleConfig.DataMap[shot.ScheduleId].Template == MergeScheduleTemplate.FanMeeting).ActionTextId);

    // 第 5 天签名由外到内的三层颜色，用户 2026-12-24 定为与策划版 performance.js 相同（#565）。
    private static readonly Color32[] CardInk = { new(0x98, 0x43, 0x18, 255), new(0xEC, 0x9A, 0x15, 255), new(0xFF, 0xE7, 0x8C, 255) };

    /// <summary>描完的签名在签名页上只用这三层颜色，和照片一致；每层的边缘渐隐到透明，不起台阶。</summary>
    private static void AssertCardInk()
    {
        var colors = Find("m_rectSigning").GetComponent<CanvasRenderer>().GetMesh().colors32.Distinct().ToArray();
        Assert.That(colors.Where(color => color.a == 255), Is.EquivalentTo(CardInk), "签名页的笔迹颜色");
        Assert.That(colors.Where(color => color.a == 0).Select(Hex), Is.EquivalentTo(CardInk.Select(Hex)), "每层笔迹的边缘平滑");
        Assert.That(colors.Length, Is.EqualTo(2 * CardInk.Length), "只有实色和透明边");
    }

    /// <summary>取景的合影与没签名的底片逐像素比：不同的地方都在卡片落点内，且确实有笔迹。</summary>
    private static void AssertInkOnCard(ScheduleRun run)
    {
        var plate = GameModule.ResourceModule.LoadAsset<Sprite>(run.Row.Photo);
        var target = RenderTexture.GetTemporary(1254, 1254, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(plate.texture, target);
        Texture2D blank = ReadTarget(target), photo = ReadTarget(PaintedImage(Find("m_rimgSelfie")));
        Color32[] clean = blank.GetPixels32(), signed = photo.GetPixels32();
        Object.Destroy(blank);
        Object.Destroy(photo);
        RenderTexture.ReleaseTemporary(target);
        GameModule.ResourceModule.UnloadAsset(plate);
        var card = run.Row.InkPrintAreas.Single();
        int inked = 0, blended = 0, outside = 0;
        var tones = new int[CardInk.Length];
        for (int i = 0; i < signed.Length; i++)
        {
            if (signed[i].Equals(clean[i])) continue;
            inked++;
            int tone = System.Array.FindIndex(CardInk, color => color.Equals(signed[i]));
            if (tone < 0) blended++;
            else tones[tone]++;
            int x = i % 1254, y = 1253 - i / 1254;
            if (x < card.x || x >= card.x + card.z || y < card.y || y >= card.y + card.w) outside++;
        }
        Assert.That(inked, Is.GreaterThan(1000), "照片上有笔迹");
        // 各层只有边上一圈像素是过渡色，其余仍是表里的三色。
        Assert.That(blended, Is.GreaterThan(inked / 10), "笔迹边缘平滑，有过渡色");
        Assert.That(tones[0], Is.GreaterThan(inked / 10), "浅色卡片上的笔迹带深褐外沿，看得清");
        Assert.That(tones[1], Is.GreaterThan(tones[2]), "金色比高光宽");
        Assert.That(tones[2], Is.Positive, "有高光");
        Assert.That(outside, Is.Zero, "笔迹都在卡片范围内");
    }

    /// <summary>写出卡片就断笔，没抬手回到框内也不接着写，要重新按下（策划版 performance.js，#562 评审 c4）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleCardPenLiftsOutside() => Run(OnSignPage(PenLiftSteps));

    private static IEnumerator PenLiftSteps(IMergeBoardSession session)
    {
        // 从中间写到右边界外（卡片右沿 945），在外面往下，再回到框内。
        yield return DrawStroke(new(500, 900), new(1010, 900), new(1010, 1250), new(500, 1250));
        AssertSigned("写出卡片");
        yield return DrawStroke(new(300, 1250), new(500, 1250));
        yield return TakeSigned();
        var strokes = session.State.Photos.Last().Ink.Unpack();
        Assert.That(strokes, Has.Count.EqualTo(2), "回到框内没抬手不算新的一笔，重新按下才算");
        Assert.That(strokes[0].Points.Select(point => point.Y).Distinct().Count(), Is.EqualTo(1), "出框后的移动没有留下痕迹");
    }

    /// <summary>写满笔迹上限时留下已写的部分再提示，照样能合影（#562 评审 c5）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleCardKeepsInkWhenFull() => Run(OnSignPage(FullInkSteps));

    private static IEnumerator FullInkSteps(IMergeBoardSession session)
    {
        // 来回横扫，取样点比上限多。
        yield return DrawStroke(Enumerable.Range(0, 48).Select(i => new Vector2((i + 1) / 2 % 2 == 0 ? 200 : 880, 860 + i / 2 * 18)).ToArray());
        Assert.That(Shown("m_textSceneCaption"), Is.EqualTo(G.R(51000679)), "提示写满了");
        AssertSigned("写满");
        yield return TakeSigned();
        var stroke = session.State.Photos.Last().Ink.Unpack().Single();
        Assert.That(stroke.Points, Has.Count.EqualTo(ScheduleInk.MaxPoints), "已写的部分都在");
    }

    private static IEnumerator TakeSigned()
    {
        yield return PressStar("m_btnStarAction");
        yield return PressStar("m_btnShutter");
    }

    /// <summary>签名日的 GM 离线棋盘，已跳过开头的演出停在签名页；默认第 5 天。</summary>
    private static IEnumerator OnSignPage(System.Func<IMergeBoardSession, IEnumerator> steps, int day = 5)
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, day, ForwardStop.AllOrders), Sign);

        IEnumerator Sign(IMergeBoardSession session)
        {
            yield return PressStar("m_btnStarEntry");
            yield return PressStar("m_btnStarSkip");
            yield return WaitFor(() => Exists("m_rectSigning"), "跳过到签名页");
            yield return null;
            yield return steps(session);
        }
    }

    /// <summary>在签名板上按设计坐标写一笔。</summary>
    internal static IEnumerator DrawStroke(params Vector2[] mark)
    {
        yield return WaitForStarTap("m_rectSigning");
        var pointer = ScreenPointer.Press(InkScreenPoint(mark[0].x, mark[0].y), Find("m_rectSigning"), 21);
        for (int i = 1; i < mark.Length; i++)
        {
            int segments = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(mark[i - 1], mark[i]) / 15));
            for (int j = 1; j <= segments; j++)
            {
                var p = Vector2.Lerp(mark[i - 1], mark[i], j / (float)segments);
                pointer.MoveTo(InkScreenPoint(p.x, p.y));
            }
        }
        pointer.Release();
        yield return null;
    }
}
