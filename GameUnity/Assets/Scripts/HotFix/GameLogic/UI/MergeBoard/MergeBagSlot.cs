using System;
using System.Threading;
using DG.Tweening;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>背包格，解锁后露出格影，未解锁时显示玻璃。下一格有报价才显示扩容按钮。</summary>
    public partial class MergeBagSlot
    {
        private Action m_onTake;
        private Action m_onExpand;
        private Action<int> m_onDetail;
        /// <summary>上次显示的棋子，变了才换图。</summary>
        private int m_piece;
        private Tween m_hint;

        /// <param name="firstInRow">首列负责显示随列表滚动的层板。</param>
        /// <param name="onTake">点棋子：取回棋盘。</param>
        /// <param name="onExpand">点扩容价：扩容一格。</param>
        /// <param name="onDetail">点感叹号：查看本格当前棋子。</param>
        public void Init(bool firstInRow, Action onTake, Action onExpand, Action<int> onDetail)
        {
            m_goShelf.SetActive(firstInRow);
            m_btnPiece.gameObject.AddComponent<MergeBagPieceHit>().Info = m_btnBagInfo.image.rectTransform;
            m_onTake = onTake;
            m_onExpand = onExpand;
            m_onDetail = onDetail;
        }

        /// <param name="unlocked">格子已解锁。</param>
        /// <param name="filled">格里有棋子；空格只隐藏，不清图片。</param>
        /// <param name="piece">格里的棋子，<paramref name="filled"/> 为假时不用。</param>
        /// <param name="detail">这颗棋子有详情页，显示感叹号。</param>
        /// <param name="expandable">这一格显示扩容按钮。</param>
        /// <param name="price">扩容价。</param>
        /// <param name="token">图标异步加载，窗口销毁后不再设置。</param>
        public void Show(bool unlocked, bool filled, int piece, bool detail, bool expandable, int price, CancellationToken token)
        {
            if (!filled || m_piece != piece)
                StopHint();
            m_goUnlocked.SetActive(unlocked);
            m_goLocked.SetActive(!unlocked);
            m_btnPiece.gameObject.SetActive(filled);
            m_btnBagInfo.gameObject.SetActive(filled && detail);
            if (filled && m_piece != piece)
            {
                m_piece = piece;
                // SetSprite 只兑现最后一次请求，失败时不会回调。清掉旧图并保留透明射线区，仍能点按取出。
                var icon = m_btnPiece.image;
                icon.sprite = null;
                icon.color = Color.clear;
                icon.SetSprite(MergeIcons.Piece(piece), callback: image => image.color = Color.white,
                    cancellationToken: token);
            }
            m_btnExpand.gameObject.SetActive(expandable);
            if (expandable)
            {
                m_textBagExpandLabel.text = G.R(51000300);
                m_textExpandPrice.text = price.ToString();
            }
        }

        internal void HintIfVisible(int pieceId, RectTransform viewport)
        {
            StopHint();
            var image = m_btnPiece.image;
            if (m_piece != pieceId || !image.isActiveAndEnabled || image.sprite == null)
                return;

            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, image.rectTransform);
            if (!viewport.rect.Overlaps(new Rect(bounds.min, bounds.size)))
                return;

            // 棋子宽 139，格宽 148。金色脉冲峰值仍在本格内。
            m_hint = DOTween.Sequence()
                .Append(image.rectTransform.DOScale(1.06f, .25f))
                .Join(image.DOColor(new Color(1f, .81f, .45f), .25f))
                .SetLoops(4, LoopType.Yoyo).SetTarget(image).SetLink(gameObject)
                .OnKill(() => m_hint = null);
        }

        // 偶数次往返的终点就是初始颜色和缩放，复用前同步还原。
        internal void StopHint() => m_hint?.Kill(complete: true);

        protected override void OnDestroy() => StopHint();

        private partial void OnClickPieceBtn() => m_onTake();

        private partial void OnClickBagInfoBtn() => m_onDetail(m_piece);

        private partial void OnClickExpandBtn() => m_onExpand();
    }

    /// <summary>原稿的感叹号盖在棋子右上角。取出触区只扣掉它的矩形，保留其余棋子区域；不显示感叹号时不扣。</summary>
    internal sealed class MergeBagPieceHit : MonoBehaviour, ICanvasRaycastFilter
    {
        public RectTransform Info { private get; set; }

        public bool IsRaycastLocationValid(Vector2 point, Camera eventCamera) =>
            !Info.gameObject.activeSelf || !RectTransformUtility.RectangleContainsScreenPoint(Info, point, eventCamera);
    }
}
