using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 格子特效的模板：棋盘页建一份、始终隐藏，格子第一次显示某个特效时从这里克隆（<see cref="MergeCellEffect"/>）。
    /// 模板随棋盘页同步取好，首次触发当帧就能显示。节点引用来自 <c>MergeCellEffects_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeCellEffects
    {
        // 棋子后层，从下到上。
        internal GameObject LandingRing => m_goLandingRing;
        internal GameObject MergeHalo => m_goMergeHalo;
        internal GameObject HighTierLanding => m_goHighTierLanding;
        internal GameObject MaxResourceRear => m_goMaxResourceRear;
        // 棋子前层，从下到上。
        internal GameObject MaxResourceFront => m_goMaxResourceFront;
        internal GameObject OriginHint => m_goOriginHint;
        internal GameObject CanMerge => m_goCanMerge;
        internal GameObject MergeBurst => m_goMergeBurst;
        /// <summary>发射器角标（Widget <see cref="MergeCellEmitterBadge"/> 的模板）。</summary>
        internal GameObject EmitterBadge => m_itemEmitterBadge;
        /// <summary>道具棋子的待机画面（Widget <see cref="MergeToolIdle"/> 的模板）。</summary>
        internal GameObject ToolIdle => m_itemToolIdle;
        /// <summary>画待机网格的两种画笔（<see cref="MergeToolIdleMotion"/>），自己不显示。</summary>
        internal MergeToolPaint IdlePaint { get; private set; }
        internal MergeToolWings IdleWings { get; private set; }

        /// <summary>落地光环一次播完的秒数。</summary>
        internal float LandingRingSeconds { get; private set; }

        protected override void OnCreate()
        {
            LandingRingSeconds = MergeCellEffect.OnceSeconds(m_goLandingRing);
            IdlePaint = m_rectIdlePaint.GetComponent<MergeToolPaint>();
            IdleWings = m_rectIdleWings.GetComponent<MergeToolWings>();
        }
    }
}
