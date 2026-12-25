using System;

namespace GameLogic
{
    /// <summary>应援解锁演出的时刻（秒，都从点“看看吧”算起）和应援教学的音量，初值照策划版 <c>fan-guide.js</c>；界面从 <c>MergeAssistTweenSettings</c> 取值传入。</summary>
    internal sealed class MergeAssistRevealTimes
    {
        /// <summary>第一颗星落到第一张订单卡；之后每隔 <see cref="StarInterval"/> 落到下一张。</summary>
        public float FirstStar = 1.16f;
        public float StarInterval = 0.19f;
        /// <summary>一颗星飞多久，落下后的光圈和星点散开多久。</summary>
        public float StarFlight = 0.55f;
        public float StarBurst = 0.61f;
        /// <summary>大星和礼盒从交叠转成礼盒在正中。</summary>
        public float TurnFrom = 1.93f;
        public float TurnTo = 2.5f;
        /// <summary>字幕换成第二句。</summary>
        public float CaptionSwap = 2.2f;
        /// <summary>遮罩、光束和字幕淡出。</summary>
        public float FadeFrom = 3.25f;
        public float FadeTo = 3.7f;
        /// <summary>礼盒飞向右上角入口。</summary>
        public float DockFrom = 3.35f;
        public float DockTo = 3.98f;
        /// <summary>右上角入口重新出现，与飞到的礼盒接上。</summary>
        public float EntryShown = 3.94f;
        /// <summary>星星出发、转成礼盒时的两处声音；另一处在开始时。</summary>
        public float StarSound = 1.1f;
        public float GiftSound = 2.33f;
        /// <summary>五处声音的绝对音量：演出开始、星星出发、转成礼盒，以及之后的第二句和第三句。</summary>
        public float GlitterVolume = 0.42f;
        public float StarVolume = 0.4f;
        public float GiftVolume = 0.35f;
        public float OrderVolume = 0.38f;
        public float ChimeVolume = 0.4f;
    }

    /// <summary>
    /// 应援解锁演出的排期：星星什么时候落到第几张订单卡、字幕和入口什么时候换、三处声音。只算不画，不引用 Unity。
    /// </summary>
    internal sealed class MergeAssistRevealPlan
    {
        public const int SOUND_GLITTER = 1100207;
        public const int SOUND_STAR = 1100057;
        public const int SOUND_GIFT = 1100061;
        /// <summary>演出之后第三句的声音。</summary>
        public const int SOUND_CHIME = 1100209;

        // 星标在画面外多远以内仍飞（设计像素），策划版 drawFanReveal。
        private const float OFFSCREEN = 20f;

        private int m_played;

        public MergeAssistRevealPlan(MergeAssistRevealTimes times)
        {
            Times = times;
            Sounds = new[]
            {
                (0f, SOUND_GLITTER, times.GlitterVolume), (times.StarSound, SOUND_STAR, times.StarVolume),
                (times.GiftSound, SOUND_GIFT, times.GiftVolume)
            };
        }

        public MergeAssistRevealTimes Times { get; }

        /// <summary>按时刻先后的声音；音量是策划版的绝对音量，界面播放时按音效表的音量折算。</summary>
        public (float At, int Sound, float Volume)[] Sounds { get; }

        /// <summary>第 <paramref name="index"/> 张订单卡（从左数）的星星落到的时刻。离屏的卡没有星星飞过去，星标也在这时出现。</summary>
        public float Lands(int index) => Times.FirstStar + index * Times.StarInterval;

        /// <summary><paramref name="age"/> 时已经落下的星标数。</summary>
        public int Landed(float age) => age < Times.FirstStar ? 0
            : (int)Math.Floor((age - Times.FirstStar) / Times.StarInterval + 1e-4f) + 1;

        /// <summary>星标横坐标在 <paramref name="x"/>（设计像素，0～<paramref name="width"/> 为画面内）的卡有没有星星飞过去。</summary>
        public static bool Flies(float x, float width) => x >= -OFFSCREEN && x <= width + OFFSCREEN;

        /// <summary>到 <paramref name="age"/> 为止还没播的下一处声音，没有时为空；每处只给一次。</summary>
        public (int Sound, float Volume)? NextSound(float age)
        {
            if (m_played == Sounds.Length || age < Sounds[m_played].At)
                return null;
            var (_, sound, volume) = Sounds[m_played++];
            return (sound, volume);
        }
    }
}
