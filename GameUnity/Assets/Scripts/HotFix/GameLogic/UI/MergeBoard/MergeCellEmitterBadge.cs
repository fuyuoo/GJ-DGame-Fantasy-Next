namespace GameLogic
{
    /// <summary>发射器右下角的角标粒子：星星（来源名 lizi）常在，手动发射器再加体力闪电。节点引用来自 <c>MergeCellEmitterBadge_Gen.g.cs</c>。</summary>
    public partial class MergeCellEmitterBadge
    {
        /// <summary>按界面逻辑给的三态显隐，充能中为无。</summary>
        internal void Show(MergeEmitterBadge badge)
        {
            m_goEmitterStamina.SetActive(badge == MergeEmitterBadge.StarAndStamina);
            Show(badge != MergeEmitterBadge.None);
        }
    }
}
