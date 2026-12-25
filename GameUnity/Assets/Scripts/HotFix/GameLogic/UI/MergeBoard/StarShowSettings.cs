using System;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 第 1～4 天演出的动效参数：棋盘进演出的转场、镜头首尾的淡入淡出、花瓣和闪星、主按钮的宽度和呼吸、结算和领取后的停留。初值照策划版。
    /// 画面每帧现读，Play 中在 Inspector 改值立即生效。
    /// </summary>
    [CreateAssetMenu(menuName = "DGame/Tween/StarShow", fileName = nameof(StarShowSettings))]
    public sealed class StarShowSettings : ScriptableObject
    {
        public enum FadeCurve { Smooth, Linear, Square }

        /// <summary>镜头首尾的一次纯色遮罩。颜色的不透明度是最浓时的值，时长为 0 时没有。</summary>
        [Serializable]
        public struct Fade
        {
            public Color Color;
            public float Seconds;
            public FadeCurve Curve;

            /// <summary>离换镜头那一刻 <paramref name="away"/> 秒时的遮罩颜色。</summary>
            public Color At(float away)
            {
                float k = Seconds > 0 ? 1 - Mathf.Clamp01(away / Seconds) : 0;
                var color = Color;
                color.a *= Curve switch { FadeCurve.Smooth => Mathf.SmoothStep(0, 1, k), FadeCurve.Square => k * k, _ => k };
                return color;
            }
        }

        /// <summary>一个镜头的参数。没有配的镜头没有遮罩和漂浮物，主按钮用 Prefab 的大小、不呼吸。</summary>
        [Serializable]
        public sealed class Shot
        {
            public MergeScheduleTemplate Template;
            public MergeShotStage Stage;
            public Fade In, Out;
            [Tooltip("标题和说明淡入的起止时刻，都为 0 时直接出现")]
            public Span Text;
            [Tooltip("点按钮或演满时长以后，再停多久才换镜头")]
            public float Hold;
            [Tooltip("花瓣片数、闪星颗数和范围（设计坐标的上边和高度）、柔光点数")]
            public int Petals, Dust;
            public float DustTop, DustHeight;
            public int Motes;
            [Tooltip("彩带的片数和开始飘落的时刻，可以早于这个镜头")]
            public int Confetti;
            public float ConfettiAt;
            [Tooltip("主按钮宽度（设计像素）和呼吸时放大的比例")]
            public float ButtonWidth, ButtonPulse;
            [Tooltip("顺着演出进来以后，多少秒才能点；0 是立即能点")]
            public float TapAt;
        }

        /// <summary>一天的转场。时刻从点下日程入口算起。</summary>
        [Serializable]
        public sealed class Crossing
        {
            public MergeScheduleTemplate Template;
            [Tooltip("棋盘下滑、顶栏上移和背景放大的起止时刻")]
            public float From, To;
            [Tooltip("背景放大到最后的中心高度和宽度（设计坐标）")]
            public float SceneY, SceneWidth;
            [Tooltip("背景边放大边淡出，露出下一个镜头")]
            public bool SceneFades;
            [Tooltip("棋盘下滑、顶栏上移的距离，至少移出屏幕")]
            public float BoardDrop, BarRise;
        }

        /// <summary>一段从 <see cref="From"/> 秒到 <see cref="To"/> 秒的动作。</summary>
        [Serializable]
        public struct Span
        {
            public float From, To;

            /// <summary>第 <paramref name="t"/> 秒时走完的比例，匀速。</summary>
            public float Linear(float t) => Mathf.Clamp01((t - From) / (To - From));
            /// <summary>第 <paramref name="t"/> 秒时走完的比例，两头慢。</summary>
            public float Smooth(float t) => Mathf.SmoothStep(0, 1, Linear(t));
            /// <summary>第 <paramref name="t"/> 秒时走完的比例，先快后慢。</summary>
            public float Out(float t) => 1 - Mathf.Pow(1 - Linear(t), 3);
        }

        /// <summary>从 0 到 1，中途略微超过 1 再回来，贴纸弹出用。</summary>
        public static float Overshoot(float k) => 1 + 2.55f * Mathf.Pow(k - 1, 3) + 1.55f * Mathf.Pow(k - 1, 2);

        /// <summary>一天的结算。时刻从结算画面出现算起，位置是 1080 × 2400 设计坐标，倾斜是逆时针的弧度。</summary>
        [Serializable]
        public sealed class Settlement
        {
            public MergeScheduleTemplate Template;
            [Tooltip("相纸升起、照片显影、缩小让位（标题、奖励和按钮同时淡入）、印章弹出、扫光")]
            public Span Rise, Develop, Settle, Stamp, Sweep;
            [Tooltip("相纸中心的高度：升起前、升到位，缩小时再上移多少")]
            public float StartY, RiseY, Lift;
            [Tooltip("相纸宽度，和缩小时减掉多少")]
            public float Width, Shrink;
            [Tooltip("相纸倾斜：升起前、升起时转过多少、缩小时再转多少")]
            public float Tilt, RiseTurn, SettleTurn;
            [Tooltip("印章弹出时多放大的比例")]
            public float StampSwell;
            [Tooltip("扫光从左到右的五个颜色")]
            public Color[] SweepTones;
            [Tooltip("彩带的片数和开始飘落的时刻")]
            public int Confetti;
            public float ConfettiAt;
            [Tooltip("入册贴纸淡入弹出")]
            public Span Sticker;
            [Tooltip("贴纸弹出时散开的闪星")]
            public Span Flare;
            [Tooltip("闪光声和领奖声的时刻")]
            public float GlitterAt, RewardAt;
            [Tooltip("点领取后停留多久才提交领取，0 为立即")]
            public float Stay;
            [Tooltip("停留时顶栏淡入、奖励棋子飞进临时奖励仓、画面淡白，时刻从点领取算起")]
            public Span Bar, Fly, White;
            public Color WhiteTone;
        }

        /// <summary>第 1 天首演的舞台。人物的移动依次是向右、向下多少设计像素、宽度增加多少。</summary>
        [Serializable]
        public sealed class Concert
        {
            [Tooltip("后台看台灯、点亮时散开的星光、舞台频谱条和星尘的数量")]
            public int Lamps, Burst, Bars, Dust;
            [Tooltip("合唱时主唱左右轻摇的幅度（设计像素）和快慢（弧度每秒）")]
            public float Sway, SwaySpeed;
            [Tooltip("后台两句台词淡入，从后台镜头开始算起；淡入时上移多少")]
            public Span FirstLine, SecondLine;
            public float LineRise;
            [Tooltip("一盏看台灯换成新颜色，从点下颜色算起；最边上的灯晚多久")]
            public Span Recolor;
            public float RecolorDelay;
            [Tooltip("选色界面淡出、镜头推向星星、星光散开，从点亮算起；推近时放大的比例和画面下移多少")]
            public Span ChooseAway, Push, BurstOut;
            public float PushZoom, PushDrop;
            [Tooltip("一盏看台灯点亮时闪一下，从点亮算起；最边上的灯晚多久")]
            public Span Blink;
            public float BlinkDelay;
            [Tooltip("舞台亮起来、强光一闪、片名淡入、片名淡出，从点亮算起")]
            public Span StageUp, Glare, Title, TitleAway;
            [Tooltip("左、中、右三人入场，从点亮算起；两侧从外面滑进多少，三人上移多少")]
            public Span LeftIn, LeadIn, RightIn;
            public float LeftSlide, RightSlide, EntranceRise;
            [Tooltip("三人入场时缓缓变大，从点亮算起；变大的比例")]
            public Span EntranceGrow;
            public float EntranceSwell;
            [Tooltip("独唱时闪星右移，从独唱镜头开始算起；移动多少")]
            public Span SoloSpark;
            public float SoloSparkMove;
            [Tooltip("后台、独唱、对唱整个镜头里人物的移动")]
            public Vector3 BackstageMove, SoloMove, DuetMove;
            [Tooltip("合唱和取景时人物移到位，从各自镜头开始算起，和移动多少")]
            public Span LiveIn, Settle;
            public Vector3 LiveMove, SettleMove;
            [Tooltip("取景框收缩，从按下快门算起；收缩的比例")]
            public Span Viewfinder;
            public float ViewfinderShrink;
            [Tooltip("远处的欢呼、登台的迸发、合唱的欢呼，分别从点亮、登台、对唱镜头开始算起")]
            public float FarFansAt, BurstAt, FansAt;
        }

        /// <summary>一个奶白圆角框，第 2～4 天的对白、片名和说明用。时刻从镜头开始算起。</summary>
        [Serializable]
        public sealed class Bubble
        {
            public MergeScheduleTemplate Template;
            public MergeShotStage Stage;
            [Tooltip("停好时的中心和大小（设计坐标）")]
            public Vector2 At, Size;
            [Tooltip("策划版字号")]
            public int TextSize;
            [Tooltip("尾巴：-1 在左下，1 在右下，0 没有")]
            public int Tail;
            public Span Appear, Vanish;

            /// <summary>对白第 <paramref name="t"/> 秒时出现的程度。</summary>
            public float Shown(float t) => Appear.Out(t) * (1 - Vanish.Smooth(t));
        }

        /// <summary>第 2 天的对白画面和碰杯。对白和举杯的时刻从各自镜头开始算起，其余从点下碰杯算起。</summary>
        [Serializable]
        public sealed class Picnic
        {
            [Tooltip("对白画面淡入、两杯举起")]
            public Span Talk, Raise;
            [Tooltip("标题、取景框和按钮淡出，相碰处闪光，碰完弹开")]
            public Span Leave, Flash, Recoil;
            [Tooltip("取景框淡出时收缩的比例")]
            public float Shrink;
            [Tooltip("片名的声音，从转场开始算起")]
            public float ChimeAt;
            [Tooltip("咖啡馆的镜头推移，从片名镜头开始算起；画面向右、向下、加宽多少，片名上移多少")]
            public Span Pan;
            public Vector3 PanMove;
            public float TitleRise;
            [Tooltip("对白时人物推近，从对白开始算起；向右、向下、加宽多少")]
            public Span ChatPush;
            public Vector3 ChatMove;
            [Tooltip("两杯各自向中间、向上移动多少：举起、相碰；弹开时向外、向下多少")]
            public Vector2 RaiseMove, ClinkMove, RecoilMove;
        }

        /// <summary>第 3 天的对白、签名和合影。</summary>
        [Serializable]
        public sealed class Autograph
        {
            [Tooltip("对白时昨天的照片淡入、淡出，从对白开始算起")]
            public Span Yesterday, YesterdayAway;
            [Tooltip("进签名页时镜头缩回，从签名页开始算起；一开始多放大的比例")]
            public Span Open;
            public float OpenZoom;
            [Tooltip("进签名页多久以后开始示范签名")]
            public float DemoAt;
            [Tooltip("签好以后口袋附近的闪星颗数")]
            public int Sparkles;
            [Tooltip("镜头推近、标题淡出、按钮淡出，从点下一起合影算起；推近时放大的比例")]
            public Span Push, HeaderAway, ButtonsAway;
            public float PushZoom;
            [Tooltip("合影缩到位，从取景开始算起；一开始多放大的比例")]
            public Span Settle;
            public float SettleZoom;
            [Tooltip("合影放大、取景框收缩，从按下快门算起；放大和收缩的比例")]
            public Span Flash, Viewfinder;
            public float FlashZoom, ViewfinderShrink;
        }

        /// <summary>第 4 天的品牌快闪。时刻从各自镜头开始算起，写明的除外。</summary>
        [Serializable]
        public sealed class Launch
        {
            [Tooltip("快闪店从暗场亮起来；第一盏灯一亮一灭，后面每盏晚多久")]
            public Span Dark, Lamp;
            public float LampStep;
            [Tooltip("对白演到多久收掉跳过按钮")]
            public float SkipUntil;
            [Tooltip("进试色时镜头缩回；一开始多放大的比例")]
            public Span Open;
            public float OpenZoom;
            [Tooltip("选色界面淡出，从点下就用这一色算起")]
            public Span FittingAway;
            [Tooltip("唇色从左往右抹开、闪星划过嘴唇、色球一胀和闪星一亮，从点下颜色算起")]
            public Span Wipe, Stroke, Beat;
            [Tooltip("喷洒后标题和按钮淡出，瓶身按下、弹回；按下的深度（设计像素）")]
            public Span BottleAway, Press, Release;
            public float PressDepth;
            [Tooltip("香雾漫满全屏，星光从喷口散开；雾团、雾点和星光的颗数")]
            public Span Fog, Stars;
            public int PuffCount, DropCount, StarCount;
            [Tooltip("照片缩到位；一开始多放大的比例")]
            public Span Settle;
            public float SettleZoom;
            [Tooltip("照片放大、取景框收缩，从按下快门算起；放大和收缩的比例")]
            public Span Flash;
            public float FlashZoom, ViewfinderShrink;
        }

        [Header("转场")]
        [Tooltip("第 1 天没有准备镜头，在第一个镜头前加的时长")]
        [SerializeField] private float m_openSeconds;
        [Tooltip("棋盘截图叠化的时长")]
        [SerializeField] private float m_stillSeconds;
        [SerializeField] private Color m_veil;
        [SerializeField] private float m_veilFrom, m_veilTo;
        [SerializeField] private Crossing[] m_crossings;
        [Header("主按钮")]
        [SerializeField] private float m_buttonAspect;
        [SerializeField] private float m_pulseSpeed;
        [Header("结算")]
        [SerializeField] private Settlement[] m_settlements;
        [Tooltip("奖励棋子飞行时向右、向上绕出的距离")]
        [SerializeField] private Vector2 m_flyArc;
        [Tooltip("奖励棋子飞到一半时放大的比例，起飞和落进奖励仓时的大小")]
        [SerializeField] private float m_flySwell, m_flySize, m_landSize;
        [Tooltip("贴纸弹出时闪星的颗数")]
        [SerializeField] private int m_sparkles;
        [Header("首演")]
        [SerializeField] private Concert m_concert;
        [Header("第 2 天")]
        [SerializeField] private Picnic m_picnic;
        [Header("第 3 天")]
        [SerializeField] private Autograph m_autograph;
        [Header("气泡")]
        [Tooltip("对白淡入时从多低的位置升上来（设计像素）、从小多少的比例放大到位")]
        [SerializeField] private float m_bubbleDrop, m_bubbleShrink;
        [SerializeField] private Bubble[] m_bubbles;
        [Header("各镜头")]
        [SerializeField] private Shot m_album;
        [SerializeField] private Shot[] m_shots;
        [Header("第 4 天")]
        [SerializeField] private Launch m_launch;

        public float OpenSeconds => m_openSeconds;
        public float ButtonAspect => m_buttonAspect;
        /// <summary>相册页面共用的漂浮物。</summary>
        public Shot Album => m_album;

        public Shot Of(MergeScheduleTemplate template, MergeShotStage stage) =>
            Array.Find(m_shots, shot => shot.Template == template && shot.Stage == stage);

        public Crossing CrossingOf(MergeScheduleTemplate template) => Array.Find(m_crossings, crossing => crossing.Template == template);

        public Settlement SettlementOf(MergeScheduleTemplate template) => Array.Find(m_settlements, settlement => settlement.Template == template);

        public Vector2 FlyArc => m_flyArc;
        public float FlySwell => m_flySwell;
        public float FlySize => m_flySize;
        public float LandSize => m_landSize;
        public int Sparkles => m_sparkles;
        public Concert Debut => m_concert;
        public Picnic Cafe => m_picnic;
        public Autograph Signing => m_autograph;
        public Launch PopUp => m_launch;
        public float BubbleDrop => m_bubbleDrop;
        public float BubbleShrink => m_bubbleShrink;

        /// <summary>一个镜头里的框，按出现的先后。</summary>
        public Bubble[] BubblesOf(MergeScheduleTemplate template, MergeShotStage stage) =>
            Array.FindAll(m_bubbles, bubble => bubble.Template == template && bubble.Stage == stage);

        /// <summary>转场第 <paramref name="t"/> 秒时棋盘截图的不透明度。</summary>
        public float Still(float t) => 1 - Mathf.SmoothStep(0, 1, t / m_stillSeconds);

        /// <summary>转场第 <paramref name="t"/> 秒时尾段的遮罩。</summary>
        public Color Veil(float t)
        {
            var color = m_veil;
            color.a *= Mathf.SmoothStep(0, 1, Mathf.InverseLerp(m_veilFrom, m_veilTo, t));
            return color;
        }

        /// <summary>主按钮第 <paramref name="clock"/> 秒时的缩放。</summary>
        public float Pulse(Shot shot, float clock) => 1 + shot.ButtonPulse * Mathf.Sin(clock * m_pulseSpeed);
    }
}
