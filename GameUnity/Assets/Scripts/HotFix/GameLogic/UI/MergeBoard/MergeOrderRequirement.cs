using System.Threading;
using DGame;

namespace GameLogic
{
    /// <summary>订单卡上的一项需求：底板、需求棋子图标和「已有/需要」。</summary>
    public partial class MergeOrderRequirement
    {
        /// <summary>显示一项需求；只要一个的需求不写数量。</summary>
        /// <param name="background">底板图：整单凑齐、这一项够了或还差。</param>
        /// <param name="icon">需求棋子的图标。</param>
        /// <param name="owned">显示的已有数量。</param>
        /// <param name="need">需要的数量。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Set(string background, string icon, int owned, int need, CancellationToken token)
        {
            m_imgBackground.SetSprite(background, cancellationToken: token);
            m_imgIcon.SetSprite(icon, cancellationToken: token);
            m_textCount.gameObject.SetActive(need > 1);
            m_textCount.text = $"{owned}/{need}";
        }
    }
}
