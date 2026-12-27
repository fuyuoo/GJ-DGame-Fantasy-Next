using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>日程窗口各模板共用的部分（spec #562，票 #563）：返回按钮的显隐、结算的奖励位与奖励起飞点。</summary>
public sealed partial class OfflineMergeBoardTests
{
    private const string MISSING_ART = "StarScheduleMissingArt";

    /// <summary>
    /// 前六天经界面走完互动、取景和结算，逐帧核对窗口里没有返回按钮；相册网格与单张照片用自己的返回按钮，也没有。
    /// 素材缺失时的返回按钮见 <see cref="StarScheduleWarnsAboutMissingArt"/>。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleShowsNoExitDuringTheShow() => Run(NoExitSteps());

    private static IEnumerator NoExitSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), NoExitTour);
    }

    private static IEnumerator NoExitTour(IMergeBoardSession session)
    {
        yield return PlayShows(session, day =>
            Assert.That(Exists("m_btnStarExit"), Is.False, $"第 {day} 天演出和结算里没有返回按钮"), _ => { });

        yield return PressStar("m_btnStarAlt");
        yield return WaitFor(() => Exists("m_goStarGrid"), "从结算进相册网格");
        Assert.That(Exists("m_btnStarExit"), Is.False, "相册网格没有“×”");
        yield return PressAlbum(1);
        Assert.That(Exists("m_btnStarExit"), Is.False, "单张照片没有“×”");
        yield return PressStar("m_btnAlbumBack");
        yield return PressStar("m_btnStarAction");
        yield return WaitForSettlement();
        Assert.That(Exists("m_btnStarExit"), Is.False, "回到结算也没有返回按钮");
        AssertSettlement(session);
    }

    /// <summary>前六天依次经界面走完演出，窗口开着的每一帧调 <paramref name="check"/>，停在结算时调 <paramref name="settled"/>。</summary>
    private static IEnumerator PlayShows(IMergeBoardSession session, Action<int> check, Action<int> settled)
    {
        for (int day = 1; day <= 6; day++)
        {
            if (day > 1)
            {
                Submit(session, MergeCommand.ClaimDayReward(), $"领取第 {day - 1} 天日奖励");
                yield return SkipForwardedPresentation();
                FastForwardTo(session, day, ForwardStop.AllOrders);
                yield return SkipForwardedPresentation();
            }
            var schedule = session.Rules.Schedules[day];
            int frames = 0;
            void Frame()
            {
                if (!Exists(nameof(StarScheduleUI)))
                    return;
                frames++;
                check(day);
            }
            yield return ObserveFrames(PlayStep(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0],
                PhotoInk(schedule))), Frame);
            yield return ObserveFrames(WaitForSettlement(), Frame);
            Assert.That(frames, Is.GreaterThan(10), $"第 {day} 天逐帧核对过窗口");
            settled(day);
        }
    }

    // 各天标题的描边色（策划版 index.html 里前四天的演出脚本、performance.js 的 header）：演出途中经过的、结算的。
    private static readonly int[][] ShowTitleEdges =
        { new[] { 0x361448, 0x542c92 }, new[] { 0x71412e, 0x71432c }, new[] { 0x6e314c, 0x6f3553 }, new[] { 0x154652, 0x17515f, 0x103941 },
            new[] { 0x482043 }, new[] { 0x482043 } };
    private static readonly int[] ResultTitleEdges = { 0x361448, 0x3e503c, 0x70234e, 0x123942, 0x482043, 0x482043 };

    /// <summary>
    /// 六天的跳过按钮都是策划版的深色圆角底框加双箭头，点击范围比原来大（#563）；标题的描边、渐变和投影照各天策划版：
    /// 第 5、6 天是白到浅橙渐变加投影，前四天是各自的底色描边，只有首演片名和第 2 天结算带渐变。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSkipAndTitlesFollowThePlanner() => Run(SkipAndTitleSteps());

    private static IEnumerator SkipAndTitleSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), session =>
        {
            var missing = new HashSet<int>();
            var places = new List<(float Y, int Size)>();
            int today = 0;
            bool skip = false;
            return PlayShows(session, day =>
            {
                if (today != day)
                {
                    today = day;
                    skip = false;
                    missing.UnionWith(ShowTitleEdges[day - 1]);
                    places.AddRange(ShowTitlePlaces[day - 1]);
                }
                missing.ExceptWith(TitleColors().Select(Hex));
                places.RemoveAll(place => TitleAt(place.Y, place.Size));
                AssertLabelSeats(false, $"第 {day} 天");
                if (Exists("m_btnStarSkip"))
                    foreach (var text in new[] { "m_textSceneTitle", "m_textSceneCaption" })
                        Assert.That(FrameBox(text).Overlaps(FrameBox("m_rectSkipPlate")), Is.False, $"第 {day} 天 {text}“{Shown(text)}”不压跳过按钮");
                // 转场演完才露出跳过，那一帧还没画出底框。
                if (skip || FrameBox("m_rectSkipPlate") == default)
                    return;
                skip = true;
                AssertSkipButton($"第 {day} 天");
            }, day =>
            {
                Assert.That(missing.Select(edge => edge.ToString("X6")), Is.Empty, $"第 {day} 天演出标题没用上的描边色");
                Assert.That(skip, Is.True, $"第 {day} 天有跳过按钮");
                AssertResultTitle(day);
                Assert.That(places, Is.Empty, $"第 {day} 天演出标题没到过的位置和字号");
                var (y, size) = ResultTitlePlaces[day - 1];
                Assert.That(TitleAt(y, size), Is.True, $"第 {day} 天结算标题中心高 {y}、字号 {size}");
                float caption = FrameBox("m_textSceneCaption").yMax;
                Assert.That(FrameBox("m_textSceneTitle").yMax, Is.LessThan(FrameBox("m_textSceneCaption").yMin), $"第 {day} 天结算标题不压副标题");
                var card = (RectTransform)Find("m_imgPrint").transform;
                var corners = new Vector3[4];
                card.GetWorldCorners(corners);
                var frame = Find("m_rectStarFrame").transform;
                Assert.That(caption, Is.LessThan(corners.Min(corner => 1200 - frame.InverseTransformPoint(corner).y)), $"第 {day} 天结算文字不压相纸");
            });
        });
    }

    // 各天标题的中心高度和字号，来源同描边色。第 2 天片名随镜头从 619 上移，第 5、6 天的标题区是固定的。
    private static readonly (float Y, int Size)[][] ShowTitlePlaces =
    {
        new[] { (309f, 80), (121f, 69), (239f, 111), (213f, 57) }, new[] { (424f, 65) }, new[] { (193f, 92), (270f, 72) },
        new[] { (166f, 67), (337f, 108), (217f, 97) }, new[] { (229f, 82) }, new[] { (229f, 82) }
    };
    private static readonly (float Y, int Size)[] ResultTitlePlaces =
        { (235, 106), (246, 90), (236, 88), (238, 84), (229, 82), (229, 82) };

    /// <summary>主按钮和印章的文字离各自底板中心多高：演出和结算用 Prefab 上的 3 和 0，相册里都放低（#625 评审 R1）。</summary>
    private static void AssertLabelSeats(bool album, string at)
    {
        foreach (var (name, show, low) in new[] { ("m_textStarAction", 3, -6.5f), ("m_textStamp", 0, -5) })
            if (Exists(name))
                Assert.That(((RectTransform)Find(name).transform).anchoredPosition.y, Is.EqualTo(album ? low : show).Within(1e-3f), $"{at}：{name} 的高度");
    }

    private static bool TitleAt(float y, int size)
    {
        if (!Exists("m_textSceneTitle"))
            return false;
        var title = Find("m_textSceneTitle");
        // 工程字体的汉字宽度只占字号的 85%，字号照此放大。
        return title.GetComponent<Text>().resizeTextMaxSize == Mathf.RoundToInt(size / .85f) &&
               Mathf.Abs(1200 - Find("m_rectStarFrame").transform.InverseTransformPoint(title.transform.position).y - y) < .5f;
    }

    // 各天结算的文字在策划版里的字号：标题、奖励标题、奖励数量、片名、编号、印章（第 5、6 天没有印章）。
    private static readonly (int Title, int Prize, int Count, int Photo, int Number, int Stamp)[] ResultTextSizes =
        { (106, 48, 55, 61, 55, 43), (90, 46, 52, 57, 55, 45), (88, 49, 62, 58, 54, 44), (84, 48, 51, 59, 55, 44), (82, 48, 52, 62, 57, 0), (82, 48, 52, 62, 57, 0) };

    // 画出来的一行字的宽度，设计坐标，按自适应以后的字号。文字刚换上时控件里还是上一行的排版，所以自己排一遍。
    private static float DrawnWidth(Text label)
    {
        var glyphs = new TextGenerator();
        glyphs.Populate(label.text, label.GetGenerationSettings(label.rectTransform.rect.size));
        return glyphs.characters.Take(glyphs.characterCountVisible).Sum(glyph => glyph.charWidth) / label.pixelsPerUnit;
    }

    /// <summary>
    /// 六天演出和结算的文字，画出来的宽度与策划版一致，误差 3% 内：策划版的微软雅黑一个汉字宽度等于字号，工程字体窄 15%（#629）。
    /// 上下位置误差 3 像素内：策划版的字比摆放的中心高 9% 字号（#631，量自策划版画面）。
    /// 演出途中的每一行都没有因为放不下而缩小；中文、英文都没有超出屏幕。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleTextMatchesThePlanner() => Run(TextWidthSteps());

    private static IEnumerator TextWidthSteps()
    {
        yield return LoadLogin();
        var report = new List<string>();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders),
            session => PlayShows(session, day => AssertLinesFit(day, true), day => AssertResultWidths(day, report)));
        if (Shooting)
            File.WriteAllLines($"{SCREENSHOT_DIRECTORY}/star-text-widths.txt", report);
        // 英文走一遍，结算里的奖励名称等文字都取得到。
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            GameModule.LocalizationModule.SetLanguage(LocalAreaType.EN);
            yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders),
                session => PlayShows(session, day => AssertLinesFit(day, false), day => AssertLinesFit(day, false)));
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    private static void AssertLinesFit(int day, bool full)
    {
        foreach (var label in Find(nameof(StarScheduleUI)).GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(label.text))
                continue;
            string at = $"第 {day} 天 {label.name}“{label.text}”";
            Assert.That(DrawnWidth(label), Is.LessThan(1080), $"{at}：不超出屏幕");
            if (full && label.resizeTextForBestFit && Regex.IsMatch(label.text, @"^\p{IsCJKUnifiedIdeographs}+$"))
                Assert.That(DrawnWidth(label), Is.EqualTo(.85f * label.text.Length * label.resizeTextMaxSize).Within(3).Percent, $"{at}：没有因为放不下而缩小");
        }
    }

    private static void AssertResultWidths(int day, List<string> report)
    {
        AssertLinesFit(day, true);
        var size = ResultTextSizes[day - 1];
        void Check(string name, float expected)
        {
            var label = Find(name).GetComponent<Text>();
            float width = DrawnWidth(label);
            report.Add($"第 {day} 天\t{label.text}\t策划版 {expected:0}\t工程 {width:0}\t{width / expected - 1:+0.0%;-0.0%}");
            Assert.That(width, Is.EqualTo(expected).Within(.03f * expected), $"第 {day} 天 {name}“{label.text}”的宽度");
        }
        // 只有汉字的行：一个字宽一个字号。
        void Han(string name, int font)
        {
            Check(name, Shown(name).Length * font);
            // 第 5、6 天的标题带向下的投影，量不出字的中心。
            if (day >= 5 && name == "m_textSceneTitle")
                return;
            float up = Find(name).GetComponent<CanvasRenderer>().GetMesh().bounds.center.y;
            Assert.That(up, Is.EqualTo(.09f * font).Within(3), $"第 {day} 天 {name}“{Shown(name)}”画出来比节点中心高多少");
        }
        Han("m_textSceneTitle", size.Title);
        Han("m_textSceneLine", size.Prize);
        Han("m_textPhotoTitle", size.Photo);
        Han("m_textStarAction", 56);
        Han("m_textStarAlt", 44);
        if (size.Stamp > 0)
            Han("m_textStamp", size.Stamp);
        // 微软雅黑粗体的“×10”宽 2 个字号、“×1”和“×2”宽 1.38 个；编号在策划版是 Georgia 粗体，宽 3.88 个。
        for (int i = 0; i < 3 && Exists(STAR_PRIZE_COUNT + i); i++)
            Check(STAR_PRIZE_COUNT + i, size.Count * (Shown(STAR_PRIZE_COUNT + i).Length == 3 ? 2 : 1.38f));
        Check("m_textPhotoNumber", 3.88f * size.Number);
    }

    /// <summary>节点实际画出来的范围，1080×2400 设计坐标、左上原点。没有画东西时为空。</summary>
    private static Rect FrameBox(string name)
    {
        var node = Exists(name) ? Find(name) : null;
        var mesh = node == null ? null : node.GetComponent<CanvasRenderer>().GetMesh();
        if (mesh == null || mesh.vertexCount == 0)
            return default;
        var frame = Find("m_rectStarFrame").transform;
        Vector2 a = frame.InverseTransformPoint(node.transform.TransformPoint(mesh.bounds.min));
        Vector2 b = frame.InverseTransformPoint(node.transform.TransformPoint(mesh.bounds.max));
        return Rect.MinMaxRect(540 + a.x, 1200 - b.y, 540 + b.x, 1200 - a.y);
    }

    private static int Hex(Color32 color) => color.r << 16 | color.g << 8 | color.b;

    private static Color32[] TitleColors()
    {
        var mesh = Exists("m_textSceneTitle") ? Find("m_textSceneTitle").GetComponent<CanvasRenderer>().GetMesh() : null;
        return mesh == null ? Array.Empty<Color32>() : mesh.colors32;
    }

    private static void AssertSkipButton(string at)
    {
        AssertDesignPoint("m_btnStarSkip", new Vector2(915, 116), at);
        var hit = ((RectTransform)Find("m_btnStarSkip").transform).rect.size;
        Assert.That(new[] { hit.x, hit.y }, Is.EqualTo(new[] { 270f, 142f }).Within(1e-3f), $"{at}：跳过的点击范围");
        var plate = Find("m_rectSkipPlate").GetComponent<CanvasRenderer>().GetMesh();
        // 234×104 的底框连同 3 像素描边和外侧渐隐。
        Assert.That(new[] { plate.bounds.size.x, plate.bounds.size.y }, Is.EqualTo(new[] { 238f, 108f }).Within(1.1f), $"{at}：跳过的底框");
        Assert.That(plate.colors32.Select(Hex).Distinct(), Is.EquivalentTo(new[] { 0x211431, 0xfff4dc, 0xffe7aa }), $"{at}：底色、描边和双箭头");
        AssertDesignPoint("m_textStarSkip", new Vector2(888, 116), at);
        Assert.That(Shown("m_textStarSkip"), Is.EqualTo(G.R(51000604)), $"{at}：跳过的文字");
    }

    private static void AssertResultTitle(int day)
    {
        string at = $"第 {day} 天结算标题";
        var mesh = Find("m_textSceneTitle").GetComponent<CanvasRenderer>().GetMesh();
        var colors = mesh.colors32;
        var vertices = mesh.vertices;
        int edge = ResultTitleEdges[day - 1];
        Assert.That(colors.Select(Hex), Has.Member(edge), $"{at}：描边色");
        Assert.That(Find("m_textSceneTitle").GetComponent<Outline>().enabled, Is.False, $"{at}：不再叠原来的描边");
        const int shadow = 0x1d0a33;
        Assert.That(colors.Select(Hex).Contains(shadow), Is.EqualTo(day >= 5), $"{at}：投影");
        var fill = Enumerable.Range(0, colors.Length).Where(i => Hex(colors[i]) != edge && Hex(colors[i]) != shadow).ToArray();
        var top = colors[fill.OrderByDescending(i => vertices[i].y).First()];
        var bottom = colors[fill.OrderBy(i => vertices[i].y).First()];
        if (day is 2 or 5 or 6)
        {
            Assert.That(top.b, Is.GreaterThan(bottom.b + 30), $"{at}：从白到浅橙");
            Assert.That(top.r, Is.EqualTo(255), $"{at}：从白到浅橙");
        }
        else
            Assert.That(fill.Select(i => Hex(colors[i])).Distinct().Count(), Is.EqualTo(1), $"{at}：单色");
    }

    /// <summary>
    /// 图片地址不存在时，演出停在当前画面，记一条带日程编号、阶段和地址的警告（停着、从相册回来再进同一画面都不重复），返回按钮能离开（spec #658 V6）。
    /// 第 1 天缺两处：<paramref name="settling"/> 为假时缺开场背景，为真时缺结算照片的底片（领取按钮点不了）。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleWarnsAboutMissingArt([Values] bool settling) => Run(MissingArtSteps(settling));

    private static IEnumerator MissingArtSteps(bool settling)
    {
        yield return LoadLogin();
        var warnings = new List<string>();
        void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Warning && message.Contains(MISSING_ART))
                warnings.Add(message);
        }
        var row = TbMergeScheduleConfig.DataList.Single(item => item.Day == 1);
        var opening = TbMergeShotConfig.DataList.Where(shot => shot.ScheduleId == row.Id).OrderBy(shot => shot.Id).First();
        string plate = row.Photo, image = opening.Image;
        Application.logMessageReceived += OnLog;
        try
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(MISSING_ART)));
            if (settling)
                row.Photo = MISSING_ART;
            else
                opening.Image = MISSING_ART;
            yield return OnStarBoard(null, session =>
            {
                FastForwardTo(session, 1, ForwardStop.AllOrders);
                if (settling)
                    TakePhoto(session);
            }, session => LeaveMissingArt(settling, () =>
            {
                Assert.That(warnings, Has.Count.EqualTo(1), "同一处缺素材只警告一次");
                Assert.That(warnings[0], Does.Contain($"日程 {row.Id}，").And.Contain($"阶段 {(settling ? MergeShotStage.Result : opening.Stage)}，"));
            }));
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
            row.Photo = plate;
            opening.Image = image;
        }
    }

    private static IEnumerator LeaveMissingArt(bool settling, Action warned)
    {
        if (!settling)
            yield return PressStar("m_btnStarEntry");
        yield return WaitFor(() => Exists("m_btnStarExit"), settling ? "结算底片缺失时有返回按钮" : "开场背景缺失时有返回按钮");
        yield return WaitRealSeconds(.5);
        warned();
        if (settling)
        {
            Assert.That(Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), Is.False, "没有成片时不能领取");
            // 网格里的照片和重进的结算都再取一次底片。
            yield return PressStar("m_btnStarAlt");
            yield return WaitFor(() => Exists("m_goStarGrid"), "从缺底片的结算进相册网格");
            yield return WaitRealSeconds(.5);
            yield return PressStar("m_btnStarAction");
            yield return WaitFor(() => Exists("m_btnStarExit"), "从相册回到缺底片的结算");
            warned();
        }
        yield return PressStar("m_btnStarExit");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "从缺素材的画面离开");
    }

    /// <summary>虚化背景的图片地址不存在时，从棋盘仍能打开相册：网格能返回棋盘，点开的大图能回网格。</summary>
    [UnityTest]
    public IEnumerator StarAlbumOpensWithoutTheBlurBackdrop() => Run(AlbumWithoutBackdropSteps());

    private static IEnumerator AlbumWithoutBackdropSteps()
    {
        yield return LoadLogin();
        // 第 1 天是照片的日子，窗口垫它的背景；第 2 天是今天，相册页面用它的背景。
        var rows = TbMergeScheduleConfig.DataList.Where(row => row.Day <= 2).ToArray();
        var backdrops = rows.Select(row => row.BlurBackdrop).ToArray();
        try
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(MISSING_ART)));
            foreach (var row in rows)
                row.BlurBackdrop = MISSING_ART;
            yield return OnStarBoard(null, session => FastForwardTo(session, 2), _ => AlbumWithoutBackdropTour());
        }
        finally
        {
            for (int i = 0; i < rows.Length; i++)
                rows[i].BlurBackdrop = backdrops[i];
        }
    }

    private static IEnumerator AlbumWithoutBackdropTour()
    {
        yield return OpenAlbum();
        yield return PressAlbum(1);
        yield return WaitFor(() => Exists("m_btnAlbumBack") && Exists("m_rimgPhotograph"), "点开第 1 天的照片");
        Assert.That(Find("m_rimgPhotograph").GetComponent<RawImage>().texture, Is.Not.Null, "大图有成片");
        yield return PressStar("m_btnAlbumBack");
        yield return WaitFor(() => Exists("m_goStarGrid"), "从大图回到网格");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "从相册返回棋盘");
    }

    /// <summary>
    /// 受控日奖励一、二、三项：结算里全部显示并按数量居中，领取时每项从自己的图标起飞。一、二项从待领取的照片直接恢复结算；
    /// 三项在第 2 天经界面碰杯拍照，走显影后才露出奖励的那条路。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleShowsThreeRewards() => Run(ThreeRewardsSteps());

    private static IEnumerator ThreeRewardsSteps()
    {
        yield return LoadLogin();
        for (int count = 1; count <= 3; count++)
        {
            int day = count == 3 ? 2 : 1;
            var rules = ScheduleRewardRules(day, count);
            yield return OnStarBoard(rules, session =>
            {
                FastForwardTo(session, day, ForwardStop.AllOrders);
                if (day == 1)
                    TakePhoto(session);
            }, RewardsSteps);
        }
    }

    private static IEnumerator RewardsSteps(IMergeBoardSession session)
    {
        int day = session.State.Day;
        if (!MergeGame.HasPendingPhoto(session.State))
            yield return PlayStep(session, MergeCommand.RecordSchedulePhoto(day, session.Rules.Schedules[day].Choices[0]));
        yield return WaitForSettlement();

        var rewards = session.Rules.Days[day - 1].Rewards;
        var icons = Enumerable.Range(0, 3).Where(i => Exists(STAR_PRIZE + i)).Select(i => Find(STAR_PRIZE + i)).ToArray();
        var texts = Enumerable.Range(0, 3).Where(i => Exists(STAR_PRIZE_COUNT + i)).Select(i => Find(STAR_PRIZE_COUNT + i)).ToArray();
        Assert.That(icons.Select(icon => icon.GetComponent<Image>().sprite.name), Is.EqualTo(rewards.Select(RewardIcon)),
            $"{rewards.Count} 项奖励的图标全部显示");
        Assert.That(texts.Select(text => text.GetComponent<Text>().text), Is.EqualTo(rewards.Select(reward => $"×{reward.Count}")),
            "每项奖励都有数量");
        var camera = icons[0].GetComponentInParent<GraphicRaycaster>().eventCamera;
        var boxes = icons.Zip(texts, (icon, text) =>
        {
            Rect a = ScreenRect(icon, camera), b = ScreenRect(text, camera);
            return Rect.MinMaxRect(a.xMin, Mathf.Min(a.yMin, b.yMin), b.xMax, Mathf.Max(a.yMax, b.yMax));
        }).ToArray();
        var screen = camera.pixelRect;
        Assert.That((boxes.First().xMin + boxes.Last().xMax) / 2, Is.EqualTo(screen.center.x).Within(.01f * screen.width), "整排居中");
        Assert.That(boxes.All(box => Contains(screen, box)), Is.True, "奖励都在屏幕内");
        for (int i = 1; i < boxes.Length; i++)
            Assert.That(boxes[i].xMin, Is.GreaterThan(boxes[i - 1].xMax), "相邻两项不重叠");
        yield return CaptureSettled($"star-rewards-{rewards.Count}");

        // 第一条点下就起飞，首次看到时可能已弹出一点；它的后几枚还在起点错峰等待，所以按最近的一枚量。
        var origins = icons.Select(icon => icon.transform.position).ToArray();
        float near = .5f * ((RectTransform)icons[0].transform).rect.width * icons[0].transform.lossyScale.x;
        var flights = new List<Flight>();
        TapStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "停留结束后领取");
        yield return TrackFlights(session, flights);
        for (int i = 0; i < rewards.Count; i++)
        {
            var reward = rewards[i];
            var own = flights.Where(flight => flight.Layer == "m_tfRewardFly" && (reward.Type == RewardType.Piece
                ? flight.Icon == RewardIcon(reward) : flight.Texture == RewardFlyTexture(reward.Type))).ToArray();
            Assert.That(own, Is.Not.Empty, $"第 {i} 项奖励 {reward.Type} 有飞行图标");
            Assert.That(own.Min(flight => Vector2.Distance(flight.Start, origins[i])), Is.LessThan(near),
                $"第 {i} 项奖励 {reward.Type} 从自己的图标起飞");
        }
    }

    /// <summary>正式规则，只把第 <paramref name="day"/> 天的日奖励换成钻石、棋子、体力里的前 <paramref name="count"/> 项。</summary>
    private static MergeRules ScheduleRewardRules(int day, int count)
    {
        var production = SessionScope.ProductionRules;
        int piece = production.Pieces.Values.Where(item => item.Kind == PieceKind.Product).Min(item => item.Id);
        var rewards = new[]
        {
            new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, piece, 2),
            new RewardEntry(RewardType.Stamina, 0, 6)
        }.Take(count).ToArray();
        var tables = ControlledTables(production, $"star-rewards-{count}");
        tables.Schedules = production.Schedules.Values.ToArray();
        tables.Days = production.Days.Select(item => item.Day == day ? new MergeDay(item.Day, rewards, item.OrderIds) : item).ToArray();
        return MergeRules.FromTables(tables);
    }

    private static void TakePhoto(IMergeBoardSession session)
    {
        int day = session.State.Day;
        var schedule = session.Rules.Schedules[day];
        Submit(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0], PhotoInk(schedule)), "拍照");
    }

    // 结算自己的音效：闪光声和领奖声，都随结算时间自动响，不是玩家点出来的。
    private const int SOUND_CLAIMED = 1100061;
    private static readonly int[] s_settlementSounds = { 1100283, 1100284 };

    /// <summary>
    /// 六天都从快门走到结算：闪光声和领奖声各响过；等它们播完再点领取，窗口关掉以后棋盘的领取音效仍在播（#562 评审 M1）。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleClaimSoundOutlivesTheWindow() => Run(ClaimSoundSteps());

    private static IEnumerator ClaimSoundSteps()
    {
        yield return LoadLogin();
        yield return OnStarBoard(null, session => FastForwardTo(session, 1, ForwardStop.AllOrders), ClaimSounds);
    }

    private static IEnumerator ClaimSounds(IMergeBoardSession session)
    {
        var cut = new List<int>();
        for (int day = 1; day <= 6; day++)
        {
            if (day > 1)
            {
                yield return SkipForwardedPresentation();
                FastForwardTo(session, day, ForwardStop.AllOrders);
                yield return SkipForwardedPresentation();
            }
            var schedule = session.Rules.Schedules[day];
            var own = s_settlementSounds;
            var heard = new HashSet<int>();
            void Listen() => heard.UnionWith(own.Where(PlayingClip));
            yield return ObserveFrames(PlayStep(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0], PhotoInk(schedule))), Listen);
            yield return ObserveFrames(WaitForSettlement(), Listen);
            yield return ObserveFrames(() => heard.Count == own.Length && !own.Any(PlayingClip), Listen, $"第 {day} 天结算的音效都响过并播完");
            yield return null;
            TapStar("m_btnStarAction");
            yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), $"第 {day} 天领取后日程窗口关闭");
            bool playing = false;
            for (float until = Time.realtimeSinceStartup + 1; !playing && Time.realtimeSinceStartup < until;)
            {
                yield return null;
                playing = PlayingClip(SOUND_CLAIMED);
            }
            if (!playing)
                cut.Add(day);
        }
        Assert.That(cut, Is.Empty, "领取关窗后听不到领取音效的日子");
    }

    /// <summary>
    /// 相册开着时棋盘照常充能恢复、自动补位、凑齐订单，没有棋盘的声音和震动（spec #654 V2）；关窗后不补，再触发时照常出声和震动。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSilencesTheBoard() => Run(SilentBoardSteps());

    private static IEnumerator SilentBoardSteps()
    {
        yield return LoadLogin();
        using var log = new FeedbackLog();
        // 正式配置的自动补位不震，换成轻震才看得出有没有压住。
        var config = BoardFeedbackConfigMgr.Instance.Settings.Config.DeepCopy();
        config.AutoEmitHaptic = BoardHapticLevel.Light;
        using var scope = BoardFeedbackConfigMgr.OverrideForTests(Feedback(config));
        yield return OnStarBoard(SilentBoardRules(), session => FastForwardTo(session, 2), session => SilentBoard(session, log));
    }

    // 两个珠宝盒的八邻格互不相交，也不碰手动发射器 CH_EMITTER。
    private const int SILENT_BOX = 38, HEARD_BOX = 19;

    /// <summary>正式规则，棋盘只留 <see cref="CH_EMITTER"/> 一个手动发射器，点一次就充能。</summary>
    private static MergeRules SilentBoardRules()
    {
        var production = SessionScope.ProductionRules;
        var tables = ControlledTables(production, "star-silent-board");
        ArrangeChargeBoard(production, tables);
        tables.Schedules = production.Schedules.Values.ToArray();
        ArrangeCells(production, tables, index => index == CH_EMITTER
            ? (production.Pieces.Values.Where(piece => piece.Emitter?.Mode == EmitMode.Manual).Min(piece => piece.Id), CellState.Normal)
            : (0, CellState.Empty));
        return MergeRules.FromTables(tables);
    }

    private static IEnumerator SilentBoard(IMergeBoardSession session, FeedbackLog log)
    {
        yield return WaitForIdle();
        long end = 0;
        yield return ChargeEmitter(CH_EMITTER, value => end = value);
        yield return OpenAlbum();
        Assert.That(session.LogicalTime, Is.LessThan(end), "开相册时还在充能");
        var mark = log.Mark();
        int window = log.AllSounds.Count;
        PutOrderPieces(session, CurrentOrder(session, session.Rules.Days[1].OrderIds[0]));
        Submit(session, MergeCommand.GmPutPiece(SILENT_BOX, JEWELRY_BOX, 0), "GM 放珠宝盒");
        yield return WaitFor(() => Filled(SILENT_BOX), "相册开着时自动补位");
        yield return WaitFor(() => session.LogicalTime > end, "相册开着时过了截止秒", CH_CHARGE_SECONDS + 3);
        yield return WaitForIdle();
        yield return NextLogicalSecond(session, "恢复后再走一秒");
        Assert.That(ChargeActive(CH_EMITTER), Is.False, "充能遮罩消失");
        Assert.That(Find(Find("MergeOrder0"), "m_btnDeliver").activeSelf, Is.True, "订单卡变为可交付");
        AssertSilent("相册开着");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "关闭相册");
        yield return NextLogicalSecond(session, "关窗后再走一秒");
        AssertSilent("关窗后不补");

        // 排在最后的订单凑齐后要滑到前面，到位前就关窗。
        yield return OpenAlbum();
        window = log.AllSounds.Count;
        int last = MergeOrders.Active(session.Rules, session.State).Last();
        var card = Find($"MergeOrder{last}");
        PutOrderPieces(session, CurrentOrder(session, session.Rules.Days[1].OrderIds[last]));
        yield return WaitFor(() => Find(card, "m_btnDeliver").activeSelf, "末单变为可交付");
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        Assert.That(ReadyEffects(card).Any(effect => effect.activeSelf), Is.False, "关窗时还没滑到位");
        yield return WaitFor(() => ReadyEffects(card).Any(effect => effect.activeSelf), "关窗后滑到位亮起");
        yield return WaitForPlacement();
        AssertSilent("滑到位前关窗也不补");

        Submit(session, MergeCommand.GmPutPiece(HEARD_BOX, JEWELRY_BOX, 0), "关窗后 GM 放珠宝盒");
        yield return WaitFor(() => Filled(HEARD_BOX), "关窗后自动补位");
        yield return WaitForIdle();
        Assert.That(log.SoundsSince(mark).Any(item => item.Cause == MergeSoundCause.Emit), Is.True, "关窗后补位出声");
        Assert.That(log.HapticsSince(mark), Is.Not.Empty, "关窗后补位震动");
        yield return ChargeEmitter(CH_EMITTER);
        yield return WaitFor(() => Recovered(log, mark).Any(), "关窗后到截止秒出恢复声", CH_CHARGE_SECONDS + 3);

        bool Filled(int box) => NeighboursOf(session.State.Width, box).All(cell => session.State.Cells[cell] != 0);

        void AssertSilent(string at)
        {
            Assert.That(log.AllSounds.Skip(window), Is.Empty, $"{at}：没有棋盘的声音");
            Assert.That(log.HapticsSince(mark), Is.Empty, $"{at}：没有震动");
        }
    }

    /// <summary>
    /// 相册开着时交完当天的订单，进度加一和可领取都不出声，关窗后不补（spec #654 V2）；不开相册再交一遍，两种提示音都照响。
    /// </summary>
    [UnityTest]
    public IEnumerator StarScheduleSilencesTheProgress() => Run(SilentProgressSteps());

    private static IEnumerator SilentProgressSteps()
    {
        yield return LoadLogin();
        using var log = new FeedbackLog();
        // 有日程的日子交完单直接进日程，不会变为可领取；只留第 1 天的日程，它的照片用来开相册。
        var production = SessionScope.ProductionRules;
        var tables = ControlledTables(production, "star-silent-progress");
        tables.Schedules = new[] { production.Schedules[1] };
        foreach (bool album in new[] { true, false })
        {
            yield return OnStarBoard(MergeRules.FromTables(tables), session => FastForwardTo(session, 2, ForwardStop.LastOrder),
                session => DeliverLast(session, log, album));
        }
    }

    private static IEnumerator DeliverLast(IMergeBoardSession session, FeedbackLog log, bool album)
    {
        // 订单栏的进度加一与变为可领取。
        const int progress = 1100057, claimable = 1100058;
        yield return WaitForIdle();
        if (album)
            yield return OpenAlbum();
        int from = log.AllSounds.Count, last = MergeOrders.Active(session.Rules, session.State).Single();
        Submit(session, MergeCommand.DeliverOrder(session.Rules.Days[session.State.Day - 1].OrderIds[last]), "交付最后一单");
        yield return WaitFor(ProgressClaimable, "进度卡变为可领取", 30);
        yield return WaitForIdle();
        if (!album)
        {
            Assert.That(Heard(), Is.EqualTo(new[] { progress, claimable }), "没开相册时两种提示音各响一次");
            yield break;
        }
        Assert.That(Heard(), Is.Empty, "相册开着时交完最后一单");
        yield return PressStar("m_btnStarAction");
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "关闭相册");
        yield return NextLogicalSecond(session, "关窗后再走一秒");
        Assert.That(Heard(), Is.Empty, "关窗后不补");

        int[] Heard() => log.AllSounds.Skip(from).Select(sound => sound.SoundId).Where(id => id is progress or claimable).ToArray();
    }

    /// <summary>第 1～4 天的棋盘都放当天的大厅曲（#626）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleBoardPlaysTheLobbyMusic() => Run(LobbyMusicSteps());

    private static IEnumerator LobbyMusicSteps()
    {
        yield return LoadLogin();
        for (int day = 1; day <= 4; day++)
        {
            int today = day;
            yield return OnStarBoard(null, session => FastForwardTo(session, today, ForwardStop.DayStart), session =>
            {
                int lobby = TbMergeScheduleConfig.GetOrDefault(session.Rules.Schedules[today].Id).LobbyMusic;
                return WaitFor(() => PlayingClip(lobby), $"第 {today} 天棋盘放大厅曲 {lobby}");
            });
        }
    }

    /// <summary>重进待领取的结算、从相册回到结算，都不再响闪光声和领奖声；六天一致（#562 评审 c2）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleReopenedSettlementIsQuiet() => Run(QuietSettlementSteps());

    private static IEnumerator QuietSettlementSteps()
    {
        yield return LoadLogin();
        for (int day = 1; day <= 6; day++)
        {
            int today = day;
            yield return OnStarBoard(null, session =>
            {
                FastForwardTo(session, today, ForwardStop.AllOrders);
                TakePhoto(session);
            }, session => QuietSettlement(session, today));
        }
    }

    private static IEnumerator QuietSettlement(IMergeBoardSession session, int day)
    {
        var own = s_settlementSounds;
        yield return Quiet("重进待领取的结算");
        yield return PressStar("m_btnStarAlt");
        yield return WaitFor(() => Exists("m_goStarGrid"), "从结算进相册");
        yield return PressStar("m_btnStarAction");
        yield return Quiet("从相册回到结算");

        // 领奖声在 1.55 秒，多听一会儿。
        IEnumerator Quiet(string at)
        {
            void Listen() => Assert.That(own.Where(PlayingClip), Is.Empty, $"第 {day} 天{at}：又响了结算的音效");
            yield return WaitFor(() => Exists("m_rimgPhotograph"), at);
            // 直接是完成的样子，不重播升起、显影和淡入。相纸的网格下一帧才有。
            yield return null;
            if (day <= 4)
                AssertSettlement(session);
            AssertLabelSeats(false, $"第 {day} 天{at}");
            Assert.That((Find("m_rimgPhotograph").GetComponent<RawImage>().color.a, RendererAlpha("m_textSceneTitle"), Exists("m_btnStarAlt"), Exists("m_rectSweep")),
                Is.EqualTo((1f, 1f, true, false)), $"第 {day} 天{at}：直接停好");
            yield return ObserveFrames(WaitRealSeconds(1.9f), Listen);
            yield return WaitForSettlement();
        }
    }

    /// <summary>第 5、6 天从结算进相册看大图，保存后的提示不压“返回相册”；回到结算，“星光相册”又是结算的位置（#562 评审 c1）。</summary>
    [UnityTest]
    public IEnumerator StarScheduleSavedNoteClearsTheAlbumButton() => Run(SavedNoteSteps());

    private static IEnumerator SavedNoteSteps()
    {
        yield return LoadLogin();
        for (int day = 5; day <= 6; day++)
        {
            int today = day;
            yield return OnScreen(new Vector2Int(1080, 2400), $"star-saved{today}-1080x2400", target => OnStarRun(null, session =>
            {
                FastForwardTo(session, today, ForwardStop.AllOrders);
                TakePhoto(session);
            }, run => SavedNote(run, today, target)), () => GameModule.UIModule.CloseWindow<StarScheduleUI>());
        }
    }

    private static IEnumerator SavedNote(ScheduleRun run, int day, RenderTexture target)
    {
        string export = run.Scope.Saves + ".photos";
        try
        {
            StarScheduleUI.ExportDirectoryForTests = export;
            yield return WaitForSettlement();
            AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2204), $"第 {day} 天结算");
            yield return PressStar("m_btnStarAlt");
            yield return PressAlbum(day - 1);
            yield return PressStar("m_btnStarAction");
            Assert.That(Directory.GetFiles(export, "*.png"), Has.Length.EqualTo(1), "照片已保存");
            yield return CaptureSettled(target.name, target: target);
            Rect note = FrameBox("m_textSceneNote"), back = FrameBox("m_btnAlbumBack");
            Assert.That(note.height > 0 && back.height > 0, Is.True, "保存提示和返回相册都显示着");
            Assert.That(note.Overlaps(back), Is.False, $"第 {day} 天：保存提示 {note} 不压返回相册 {back}");
            yield return PressStar("m_btnAlbumBack");
            yield return PressStar("m_btnStarAction");
            yield return WaitForSettlement();
            AssertDesignPoint("m_btnStarAlt", new Vector2(540, 2204), $"第 {day} 天回到结算");
        }
        finally
        {
            StarScheduleUI.ExportDirectoryForTests = null;
            if (Directory.Exists(export))
                Directory.Delete(export, true);
        }
    }

    /// <summary>开一局 GM 离线棋盘（<paramref name="rules"/> 为空时用正式规则），开页前先跑 <paramref name="prepare"/>。</summary>
    private static IEnumerator OnStarBoard(MergeRules rules, Action<IMergeBoardSession> prepare,
        Func<IMergeBoardSession, IEnumerator> steps) => OnStarRun(rules, prepare, run => steps(run.Session));

    /// <summary>同 <see cref="OnStarBoard"/>，交给 <paramref name="steps"/> 的一局带会话作用域，可以 <see cref="ReloadSchedule"/>。</summary>
    private static IEnumerator OnStarRun(MergeRules rules, Action<IMergeBoardSession> prepare, Func<ScheduleRun, IEnumerator> steps)
    {
        using var scope = new SessionScope();
        var session = scope.Create(rules);
        try
        {
            prepare(session);
            scope.Use(session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return steps(new ScheduleRun { Session = session, Scope = scope });
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<StarScheduleUI>();
            GameModule.UIModule.CloseWindow<MergeNewDayPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>结算显影完成，可以领取。</summary>
    internal static IEnumerator WaitForSettlement() => WaitFor(() => Exists("m_rimgPhotograph") && Exists("m_btnStarAction") &&
        Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "结算可以领取");

    /// <summary>拍照前切后台关掉日程窗口，回来再点入口：演出里没有返回按钮，中途离开只有这条路。</summary>
    private static IEnumerator ReenterSchedule(string at)
    {
        SimulatePause(true);
        SimulatePause(false);
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), $"{at}切后台关窗");
        yield return PressStar("m_btnStarEntry");
    }

    /// <summary>拍照后直接关窗：切后台会让棋盘页随后自动重开结算，挡住存档按钮。</summary>
    internal static IEnumerator CloseSettlement()
    {
        GameModule.UIModule.CloseWindow<StarScheduleUI>();
        yield return WaitFor(() => !Exists(nameof(StarScheduleUI)), "关闭结算");
    }
}
