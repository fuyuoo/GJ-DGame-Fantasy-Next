using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 日程窗口的文字大小。字号一律写策划版的数字，这里换算成工程字体的字号，让画出来的字宽与策划版一致：
    /// 工程字体的汉字宽度只占字号的 85%，策划版的微软雅黑占满。上下位置由 <see cref="StarBaseline"/> 校正。
    /// </summary>
    internal static class StarFont
    {
        // 同一字号下工程字体与策划版的字宽比：汉字，“×1”，“×10”。
        const float HAN = .85f, ONE_DIGIT = .975f, MORE_DIGITS = .92f;

        /// <summary><paramref name="size"/> 是策划版字号。</summary>
        internal static void Size(Text label, float size)
        {
            if (!label.TryGetComponent<StarBaseline>(out _)) label.gameObject.AddComponent<StarBaseline>();
            label.fontSize = label.resizeTextMaxSize = Convert(size);
        }

        /// <summary>“×10”这类奖励数量，写好文字以后再调。</summary>
        internal static void Count(Text label, float size) =>
            label.fontSize = label.resizeTextMaxSize = Mathf.RoundToInt(size / (label.text.Length > 2 ? MORE_DIGITS : ONE_DIGIT));

        /// <summary>奖励数量比策划版的坐标多上移多少，画出来才与策划版同高：数字比汉字偏低。</summary>
        internal static int CountRise(float size) => Mathf.RoundToInt(.06f * size);

        internal static int Convert(float size) => Mathf.RoundToInt(size / HAN);

        /// <summary>描边粗细按它算的字号：<see cref="Size"/> 调过的文字是策划版字号，别的文字（如升级派对的横幅）是自己的字号。</summary>
        internal static float Planned(Text label) =>
            label.resizeTextMaxSize * (label.TryGetComponent<StarBaseline>(out _) ? HAN : 1);
    }
}
