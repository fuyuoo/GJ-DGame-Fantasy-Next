namespace GameLogic
{
    /// <summary>
    /// 一件道具棋子待机的样子：底下的光环或方底、图标、上面的星光三层，画面来自 <see cref="MergeToolIdleMotion"/>，同一种道具共用。
    /// 挂在格子的图标节点下面，拿起、入场、点按这些改图标或棋子节点的动画照常带着它走。节点引用来自 <c>MergeToolIdle_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeToolIdle
    {
        private MergeToolIdleLayer m_back;
        private MergeToolIdleLayer m_icon;
        private MergeToolIdleLayer m_front;
        private MergeToolIdleMotion m_motion;
        private MergeToolIdleKind m_kind;

        protected override void OnCreate()
        {
            m_back = m_rectIdleBack.GetComponent<MergeToolIdleLayer>();
            m_icon = m_rectIdleIcon.GetComponent<MergeToolIdleLayer>();
            m_front = m_rectIdleFront.GetComponent<MergeToolIdleLayer>();
        }

        /// <summary>换成 <paramref name="kind"/> 的样子；<see cref="MergeToolIdleKind.None"/> 收起，不再占每帧的开销。</summary>
        internal void Show(MergeToolIdleMotion motion, MergeToolIdleKind kind)
        {
            if (kind == m_kind)
                return;
            m_motion = motion;
            motion.Remove(this, m_kind);
            m_kind = kind;
            gameObject.SetActive(kind != MergeToolIdleKind.None);
            if (kind != MergeToolIdleKind.None)
                motion.Add(this, kind, m_back, m_icon, m_front);
        }

        /// <summary>这一帧的画面已经重画。</summary>
        /// <param name="back">底下那层也变了。</param>
        /// <param name="front">上面有星光。</param>
        internal void Refresh(bool back, bool front)
        {
            if (back)
                m_back.Refresh();
            m_icon.Refresh();
            if (front)
                m_front.Refresh();
        }

        protected override void OnDestroy() => m_motion?.Remove(this, m_kind);
    }
}
