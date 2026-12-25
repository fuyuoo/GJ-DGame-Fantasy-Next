using DGame.SharedGameplay;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 拿着道具瞄准时的画面，盖在棋盘格上面：造型机的作用范围框，以及两个模板：
    /// 格子高亮底（垫在棋子下面）、合为一体的另一台造型机，各格从它们克隆。
    /// 节点引用来自 <c>MergeToolPreview_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeToolPreview
    {
        private const float CELL = MergeToolWindPlan.CELL;

        private MergeToolPaint m_area;

        /// <summary>格子高亮底的模板。</summary>
        internal GameObject Tile => m_goToolTile;

        /// <summary>两台造型机合为一体时右边那台的模板。</summary>
        internal Image TwinPiece => m_imgTwinPiece;

        protected override void OnCreate()
        {
            m_area = m_rectToolArea.GetComponent<MergeToolPaint>();
            m_goToolTile.SetActive(false);
            m_imgTwinPiece.gameObject.SetActive(false);
            Show(null);
        }

        /// <summary>显示造型机的作用范围，为空时收起。瞄准时每帧调一次：虚线沿边滚动（不受时间缩放影响）。</summary>
        internal void Show(MergeToolArea? shown)
        {
            m_rectToolArea.gameObject.SetActive(shown != null);
            if (shown is not { } area)
                return;
            m_area.Begin();
            m_area.WindArea(area.Left * CELL, area.Top * CELL, (area.Right - area.Left + 1) * CELL, (area.Bottom - area.Top + 1) * CELL,
                Time.unscaledTime);
            m_area.End();
        }
    }
}
