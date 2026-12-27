using System;
using System.IO;
using GameProto;
using UnityEngine;
using Stage = GameProto.MergeShotStage;
using Style = GameLogic.StarTitle.Style;

namespace GameLogic
{
    /// <summary>
    /// 一个日程模板的外观：各模板共用的步骤里不同的样子在这里填，加模板时加一份，并登记到 <see cref="Of"/>。
    /// 各镜头里节点怎么摆、怎么动不在这里，写在各天文件的 <see cref="Prepare"/>、<see cref="Draw"/> 里；碰杯的背景位置在 StarScheduleUI.FitScene。
    /// 坐标是 1080 × 2400 设计坐标，字号是策划版字号。时刻、位移和数量在 <see cref="StarShowSettings"/>。
    /// </summary>
    internal sealed class StarTemplate
    {
        /// <summary>棋盘入口卡片上的头像：取哪个镜头的原画，怎么裁，底色。</summary>
        internal readonly struct Portrait
        {
            public readonly Stage Stage;
            /// <summary>裁切的上边、横向起点和宽度，都是占原画的比例。</summary>
            public readonly float Top, Left, Span;
            public readonly float Size;
            public readonly Color32 Tint;

            public Portrait(Stage stage, float top, float size, Color32 tint, float left = 0, float span = 1) =>
                (Stage, Top, Size, Tint, Left, Span) = (stage, top, size, tint, left, span);
        }

        /// <summary>第 1～4 天结算的摆法和相纸墨色。</summary>
        internal sealed class ResultStyle
        {
            /// <summary>照片显影前露出的底色，奖励标题的颜色。</summary>
            public readonly int Plate, PrizeTone;
            public readonly int CaptionY, CaptionSize, PrizeY, PrizeSize, CountY, CountSize, ActionY, LinkY;
            /// <summary>标题两侧的星星离标题中心的位置。</summary>
            public readonly Vector2 LeftStar, RightStar;
            public readonly StarLights.StampFace Stamp;
            /// <summary>相纸上片名、编号的颜色和字号，印章的字号。</summary>
            public readonly int TitleTone, TitleSize, NumberTone, NumberSize, StampSize;

            public ResultStyle(int plate, (int Y, int Size) caption, (int Y, int Size, int Tone) prize, (int Y, int Size) count, int actionY, int linkY,
                float left, (float X, float Drop) right, in StarLights.StampFace stamp, (int Tone, int Size) title, (int Tone, int Size) number, int stampSize)
            {
                Plate = plate;
                (CaptionY, CaptionSize) = caption;
                (PrizeY, PrizeSize, PrizeTone) = prize;
                (CountY, CountSize, ActionY, LinkY) = (count.Y, count.Size, actionY, linkY);
                (LeftStar, RightStar) = (new Vector2(left, 0), new Vector2(right.X, right.Drop));
                Stamp = stamp;
                (TitleTone, TitleSize) = title;
                (NumberTone, NumberSize) = number;
                StampSize = stampSize;
            }
        }

        /// <summary>没有另写的镜头和相册页面，标题的中心高度和字号。</summary>
        internal static readonly (float Y, int Size) DefaultTitle = (275, 79);

        public Portrait Entry { get; private set; }
        /// <summary>每帧自己铺背景、标题区和遮罩，结算用拍立得；不走前四天的布局、淡入淡出和转场。</summary>
        public bool OwnsFrame { get; private set; }

        /// <summary>重进时停在哪个镜头。第二个参数是上次有没有到取景。</summary>
        public Func<StarScheduleDraft, bool, Stage> Resume { get; private set; }

        /// <summary>背景用哪个镜头的图，空为当天的虚化背景。</summary>
        public Func<Stage, Stage?> Scene { get; private set; }
        /// <summary>人物用哪个镜头的图，空为不出人物。</summary>
        public Func<Stage, Stage?> Cast { get; private set; } = _ => null;
        /// <summary>放大铺满屏幕时不动的那一点（离画面中心），和上下另留的晃动余量；空为按画面中心铺满。</summary>
        public Func<Stage, (Vector2 At, float Shake)?> Focus { get; private set; } = _ => null;

        /// <summary>标题的中心高度和字号。对白和第 5、6 天由各自的 Prepare 摆。</summary>
        public Func<Stage, (float Y, int Size)> Title { get; private set; } = _ => DefaultTitle;
        public Func<Stage, Style> TitleStyle { get; private set; }
        /// <summary>第二行照标题描边时的样式，空为不描。</summary>
        public Func<Stage, Style?> CaptionStyle { get; private set; } = _ => null;
        /// <summary>奶白圆角框里的字色，没有框的模板不填。</summary>
        public int BubbleInk { get; private set; }

        /// <summary>第 1～4 天的结算，第 5、6 天为空。</summary>
        public ResultStyle Result { get; private set; }
        /// <summary>右下角有背包，印章放左下。</summary>
        public bool StampLeft { get; private set; }
        public StarPhotoComposer.Painter Photo { get; private set; }

        /// <summary>进镜头时摆这一天的节点，逻辑在各天的文件里。</summary>
        public Action<StarScheduleUI> Prepare { get; private set; }
        /// <summary>每帧画这一天的镜头，参数是镜头秒数和进度。</summary>
        public Action<StarScheduleUI, float, float> Draw { get; private set; }
        /// <summary>结算也由 <see cref="Draw"/> 画灯光。</summary>
        public bool DrawsResult { get; private set; }

        public static StarTemplate Of(MergeScheduleTemplate template) => template switch
        {
            MergeScheduleTemplate.Concert => s_concert,
            MergeScheduleTemplate.Toast => s_toast,
            MergeScheduleTemplate.Signing => s_signing,
            MergeScheduleTemplate.Campaign => s_campaign,
            MergeScheduleTemplate.FanMeeting => s_fanMeeting,
            MergeScheduleTemplate.EncoreConcert => s_encore,
            _ => throw new InvalidDataException("Unknown schedule template " + template)
        };

        // 标题的颜色和描边粗细取自策划版：前四天在 index.html 里各天的演出脚本，第 5、6 天在 performance.js 的 header。
        static readonly Style s_header = new(0xffffff, 0xfff6e6, 0xffd5a6, 0x482043, 8 / 82f, true);

        static readonly StarTemplate s_concert = new()
        {
            Entry = new Portrait(Stage.Huddle, .215f, 629, new Color32(239, 229, 255, 255)),
            Resume = (_, camera) => camera ? Stage.Camera : Stage.Choose,
            Scene = stage => stage switch
            {
                Stage.Backstage or Stage.Result => null,
                Stage.Choose or Stage.Ignite => Stage.Choose,
                _ => Stage.Stage
            },
            Cast = stage => stage switch
            {
                Stage.Backstage => Stage.Huddle,
                Stage.Choose or Stage.Ignite or Stage.Result => null,
                _ => stage
            },
            Focus = stage => stage is Stage.Choose or Stage.Ignite ? (new Vector2(0, 647), 0) : null,
            Title = stage => stage switch
            {
                Stage.Backstage => (309, 80),
                Stage.Choose or Stage.Ignite => (121, 69),
                Stage.Intro => (239, 111),
                Stage.Camera => (213, 57),
                Stage.Result => (235, 106),
                _ => DefaultTitle
            },
            TitleStyle = stage => stage == Stage.Intro ? new Style(0xffffff, 0xffedcf, 0xffc4fd, 0x542c92, 14 / 132f) : new Style(0xfff7df, 0x361448, .122f),
            Result = new ResultStyle(0x342043, caption: (358, 43), prize: (1518, 48, 0xffebce), count: (1661, 55), actionY: 1892, linkY: 2116,
                left: -284, right: (284, 9), new StarLights.StampFace(232, 84, 12, 4, StarLights.Rgb(0x311034, .635f), StarLights.Rgb(0xffebc1)),
                title: (0x513058, 61), number: (0x614977, 55), stampSize: 43),
            Photo = StarPhotoComposer.PaintDebut,
            Prepare = ui => ui.PrepareConcert(),
            Draw = (ui, t, q) => ui.DrawConcert(t, q),
            DrawsResult = true
        };

        static readonly StarTemplate s_toast = new()
        {
            Entry = new Portrait(Stage.Chat, .308f, 629, new Color32(255, 240, 223, 255)),
            Resume = (_, _) => Stage.Toast,
            Scene = stage => stage == Stage.Result ? null : Stage.Cafe,
            Cast = stage => stage == Stage.Chat ? stage : null,
            Title = stage => stage switch
            {
                Stage.Cafe or Stage.Chat => (619, 119),
                Stage.Toast or Stage.Clink => (424, 65),
                Stage.Result => (246, 90),
                _ => DefaultTitle
            },
            TitleStyle = stage => stage switch
            {
                Stage.Result => new Style(0xffffff, 0xfff5dc, 0xffeab8, 0x3e503c, 11 / 90f),
                Stage.Toast or Stage.Clink or Stage.Cheers => new Style(0xfff9e4, 0x71432c, 10 / 65f),
                _ => new Style(0xfff9da, 0x71412e, 14 / 119f)
            },
            // “干杯！”
            CaptionStyle = stage => stage is Stage.Toast or Stage.Clink or Stage.Cheers ? new Style(0xfff5cc, 0x744129, 12 / 112f) : null,
            BubbleInk = 0x355747,
            Result = new ResultStyle(0x302346, caption: (364, 46), prize: (1520, 46, 0xffeba9), count: (1665, 52), actionY: 1894, linkY: 2118,
                left: -291, right: (291, -11), new StarLights.StampFace(248, 88, 13, 5, StarLights.Rgb(0x3e3428, .44f), StarLights.Rgb(0xffebb8)),
                title: (0x433530, 57), number: (0x386856, 55), stampSize: 45),
            StampLeft = true,
            Photo = StarPhotoComposer.PaintPlain,
            Prepare = ui => ui.PreparePicnic(),
            Draw = (ui, t, q) => ui.DrawPicnic(t, q)
        };

        static readonly StarTemplate s_signing = new()
        {
            Entry = new Portrait(Stage.Fan, .251f, 550, new Color32(255, 231, 241, 255)),
            Resume = PosesOnceSigned,
            Scene = stage => stage switch
            {
                Stage.Sign or Stage.Flower => stage,
                Stage.Selfie or Stage.Result => null,
                _ => Stage.Terrace
            },
            Cast = stage => stage == Stage.Fan ? stage : null,
            Focus = stage => stage is Stage.Sign or Stage.Flower ? (Vector2.zero, 0) : null,
            Title = stage => stage switch
            {
                Stage.Sign or Stage.Flower => (193, 92),
                Stage.Selfie => (270, 72),
                Stage.Result => (236, 88),
                _ => DefaultTitle
            },
            TitleStyle = stage => stage switch
            {
                Stage.Result => new Style(0xfff4ce, 0x70234e, 11 / 88f),
                Stage.Selfie => new Style(0xfff9da, 0x6f3553, 11 / 72f),
                _ => new Style(0xfff8d5, 0x6e314c, 12 / 92f)
            },
            // 合影的台词。
            CaptionStyle = stage => stage == Stage.Selfie ? new Style(0xfff8e6, 0x532740, 6 / 52f) : null,
            BubbleInk = 0x673351,
            Result = new ResultStyle(0x362334, caption: (360, 47), prize: (1530, 49, 0xffeaa9), count: (1662, 62), actionY: 1893, linkY: 2118,
                left: -318, right: (318, 9), new StarLights.StampFace(232, 88, 12, 5, StarLights.Rgb(0x491637, .525f), StarLights.Rgb(0xffefb8)),
                title: (0x492c40, 58), number: (0x834566, 54), stampSize: 44),
            StampLeft = true,
            Photo = StarPhotoComposer.PaintPocket,
            Prepare = ui => ui.PrepareSigning(),
            Draw = (ui, t, q) => ui.DrawSigning(t, q)
        };

        static readonly StarTemplate s_campaign = new()
        {
            Entry = new Portrait(Stage.Reveal, .208f, 550, new Color32(231, 247, 255, 255)),
            Resume = (draft, camera) => camera ? Stage.Campaign : draft.AtBottle ? Stage.Bottle : Stage.Fitting,
            Scene = stage => stage switch
            {
                Stage.Bottle or Stage.Mist or Stage.Reveal => stage,
                Stage.Campaign or Stage.Result => null,
                _ => Stage.Shop
            },
            // 喷头。按下时瓶身下沉，上下多留 6。
            Focus = stage => stage is Stage.Bottle or Stage.Mist ? (new Vector2(-42, 213), 6) : null,
            Title = stage => stage switch
            {
                Stage.Reveal => (232, 117),
                Stage.Fitting => (166, 67),
                Stage.Bottle or Stage.Mist => (337, 108),
                Stage.Campaign => (217, 97),
                Stage.Result => (238, 84),
                _ => DefaultTitle
            },
            TitleStyle = stage => stage switch
            {
                Stage.Result => new Style(0xfff6d8, 0x123942, 10 / 84f),
                Stage.Bottle or Stage.Mist => new Style(0xfff7dc, 0x17515f, 9 / 108f),
                Stage.Campaign => new Style(0xfff4d3, 0x103941, 9 / 97f),
                _ => new Style(0xfff8de, 0x154652, .125f)
            },
            // 试香的说明。
            CaptionStyle = stage => stage is Stage.Bottle or Stage.Mist ? new Style(0xffffff, 0x174c53, 6 / 48f) : null,
            BubbleInk = 0x15464c,
            Result = new ResultStyle(0x103d49, caption: (359, 45), prize: (1529, 48, 0xffeec9), count: (1663, 51), actionY: 1892, linkY: 2112,
                left: -310, right: (311, 8), StarLights.StampFace.Album,
                title: (0x43344a, 59), number: (0x255860, 55), stampSize: 44),
            Photo = StarPhotoComposer.PaintLips,
            Prepare = ui => ui.PrepareCampaign(),
            Draw = (ui, t, _) => ui.DrawCampaign(t)
        };

        static readonly StarTemplate s_fanMeeting = new()
        {
            Entry = new Portrait(Stage.Welcome, .13f, 629, new Color32(255, 231, 241, 255)),
            OwnsFrame = true,
            Resume = PosesOnceSigned,
            Scene = stage => stage == Stage.Sign ? stage : Stage.Stage,
            Cast = stage => stage == Stage.Welcome ? stage : null,
            TitleStyle = _ => s_header,
            Photo = StarPhotoComposer.PaintCard,
            Prepare = ui => ui.PrepareFanMeeting(),
            Draw = (ui, t, _) => ui.DrawFanMeeting(t),
            DrawsResult = true
        };

        static readonly StarTemplate s_encore = new()
        {
            // 四格排练图左上格的三张脸，图片 1256 见方。
            Entry = new Portrait(Stage.Huddle, 8 / 1256f, 629, new Color32(239, 229, 255, 255), 70 / 1256f, 520 / 1256f),
            OwnsFrame = true,
            Resume = (_, camera) => camera ? Stage.Selfie : Stage.SideStage,
            Scene = stage => stage == Stage.Training ? stage : Stage.Stage,
            Cast = stage => stage is Stage.SideStage or Stage.LightUp ? stage : null,
            TitleStyle = _ => s_header,
            Photo = StarPhotoComposer.PaintEncore,
            Prepare = ui => ui.PrepareEncore(),
            Draw = (ui, t, _) => ui.DrawEncore(t),
            DrawsResult = true
        };

        // 签名没读出来时回签名页。
        static Stage PosesOnceSigned(StarScheduleDraft draft, bool camera) => camera && draft.Ink != null ? Stage.Selfie : Stage.Sign;
    }
}
