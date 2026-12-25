using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 拿着道具瞄准时的画面，盖在棋盘格上面：造型机的作用范围框，以及格子高亮底的模板（各格从它克隆，垫在棋子下面）。
    /// 节点引用来自 <c>MergeToolPreview_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeToolPreview
    {
        private const float CELL = MergeToolWindPlan.CELL;

        private MergeToolPaint m_area;
        private MergeToolArea? m_shown;

        /// <summary>格子高亮底的模板。</summary>
        internal GameObject Tile => m_goToolTile;

        protected override void OnCreate()
        {
            m_area = m_rectToolArea.GetComponent<MergeToolPaint>();
            m_goToolTile.SetActive(false);
            Show(null);
        }

        /// <summary>显示造型机的作用范围，为空时收起。</summary>
        internal void Show(MergeToolArea? area)
        {
            m_shown = area;
            m_rectToolArea.gameObject.SetActive(area != null);
            Tick();
        }

        /// <summary>每帧重画，虚线沿边滚动（不受时间缩放影响）。</summary>
        internal void Tick()
        {
            if (m_shown is not { } area)
                return;
            m_area.Begin();
            m_area.WindArea(area.Left * CELL, area.Top * CELL, (area.Right - area.Left + 1) * CELL, (area.Bottom - area.Top + 1) * CELL,
                Time.unscaledTime);
            m_area.End();
        }
    }
}
