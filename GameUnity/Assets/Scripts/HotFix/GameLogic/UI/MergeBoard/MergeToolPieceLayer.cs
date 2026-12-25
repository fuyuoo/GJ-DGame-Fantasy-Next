using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 道具表现里画棋子的一层：每件棋子按编号固定用一个从模板克隆的节点，这一帧没画到的收起。
    /// 坐标是棋盘像素，向下为正；大小 1 是一格宽，与棋盘上的棋子一样大。
    /// </summary>
    internal sealed class MergeToolPieceLayer
    {
        private sealed class Node
        {
            public Image Image;
            public int Piece;
            public bool Used;
        }

        private readonly RectTransform m_root;
        private readonly Image m_template;
        private readonly MergeIconCache m_icons;
        private readonly Dictionary<int, Node> m_nodes = new();

        /// <param name="root">这一层的节点，克隆挂在它下面。</param>
        /// <param name="template">棋子模板，pivot 居中、锚点在左上角、宽高一格。</param>
        public MergeToolPieceLayer(RectTransform root, Image template, MergeIconCache icons)
        {
            m_root = root;
            m_template = template;
            m_icons = icons;
        }

        public void Begin()
        {
            foreach (var node in m_nodes.Values)
                node.Used = false;
        }

        /// <param name="key">这件棋子在本层的编号，同一次播放里不变。</param>
        /// <param name="angle">顺时针弧度。</param>
        /// <param name="squash">纵向再乘的比例。</param>
        public void Draw(int key, int piece, float x, float y, float size, float angle = 0, float alpha = 1, float squash = 1)
        {
            if (size <= 0 || alpha <= 0)
                return;
            if (!m_nodes.TryGetValue(key, out var node))
                m_nodes[key] = node = new Node { Image = Object.Instantiate(m_template, m_root, false) };
            if (node.Piece != piece)
            {
                node.Piece = piece;
                node.Image.sprite = m_icons.Get(MergeIcons.Piece(piece));
            }
            if (!node.Image.gameObject.activeSelf)
                node.Image.gameObject.SetActive(true);
            node.Used = true;
            var rect = node.Image.rectTransform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.localScale = new Vector3(size, size * squash, 1);
            rect.localRotation = Quaternion.Euler(0, 0, -angle * Mathf.Rad2Deg);
            node.Image.canvasRenderer.SetAlpha(Mathf.Clamp01(alpha));
        }

        public void End()
        {
            foreach (var node in m_nodes.Values)
            {
                if (!node.Used && node.Image.gameObject.activeSelf)
                    node.Image.gameObject.SetActive(false);
            }
        }
    }
}
