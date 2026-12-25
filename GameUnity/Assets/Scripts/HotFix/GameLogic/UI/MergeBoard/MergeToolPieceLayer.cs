using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>
    /// 道具表现里画棋子的一层：每件棋子按编号占一个从模板克隆的节点，这一帧没画到的收起、留给之后的棋子用，
    /// 所以节点数只到同时在场的最多件数。后出现的盖在上面。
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
        private readonly Stack<Node> m_free = new();
        private readonly List<int> m_unused = new();

        /// <param name="root">这一层的节点，克隆挂在它下面。</param>
        /// <param name="template">棋子模板，pivot 居中、锚点在左上角、宽高一格。</param>
        public MergeToolPieceLayer(RectTransform root, Image template, MergeIconCache icons)
        {
            m_root = root;
            m_template = template;
            m_icons = icons;
        }

        /// <summary>先备好 <paramref name="count"/> 个节点，播放中不再克隆。</summary>
        public void Warm(int count)
        {
            while (m_nodes.Count + m_free.Count < count)
                m_free.Push(Create());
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
            {
                m_nodes[key] = node = m_free.Count > 0 ? m_free.Pop() : Create();
                node.Image.transform.SetAsLastSibling();
                node.Image.gameObject.SetActive(true);
            }
            if (node.Piece != piece)
            {
                node.Piece = piece;
                node.Image.sprite = m_icons.Get(MergeIcons.Piece(piece));
            }
            node.Used = true;
            var rect = node.Image.rectTransform;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.localScale = new Vector3(size, size * squash, 1);
            rect.localRotation = Quaternion.Euler(0, 0, -angle * Mathf.Rad2Deg);
            node.Image.canvasRenderer.SetAlpha(Mathf.Clamp01(alpha));
        }

        public void End()
        {
            m_unused.Clear();
            foreach (var pair in m_nodes)
            {
                if (!pair.Value.Used)
                    m_unused.Add(pair.Key);
            }
            foreach (int key in m_unused)
            {
                m_nodes.Remove(key, out var node);
                node.Image.gameObject.SetActive(false);
                m_free.Push(node);
            }
        }

        // 模板是收起的，克隆出来也是。
        private Node Create() => new() { Image = Object.Instantiate(m_template, m_root, false) };
    }
}
