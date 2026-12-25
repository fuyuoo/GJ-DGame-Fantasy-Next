using UnityEngine;
using UnityEngine.UI;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    /// <summary>转场时在棋盘页上量取位置的节点，只读。</summary>
    internal struct StarBoardParts
    {
        /// <summary>订单区的当天背景图。</summary>
        public RawImage Backdrop;
        /// <summary>台面，从它的上边往下是棋盘。</summary>
        public RectTransform Floor;
        /// <summary>经营日头像，顶栏里最低的节点。</summary>
        public RectTransform Avatar;
    }

    // 第 1～4 天从棋盘进演出：起播时截下棋盘，在窗口最上层叠化，同时棋盘那块下滑、顶栏那块上移，当天背景放大铺满。
    // 棋盘本体不动，中途关窗不用复原。第 2～4 天在准备镜头里播，第 1 天在第一个镜头前多加一段。
    public partial class StarScheduleUI
    {
        RenderTexture m_boardShot;
        bool m_crossing;
        // 起播转场的那一帧，没有转场时为负。
        int m_openFrame = -1;
        // 转场开始时镜头已经走过的秒数的相反数，只有第 1 天不为 0。
        float m_lead;
        // 背景图在订单区里的位置和大小，棋盘上边和顶栏下边的高度，以画面中心为原点。
        Rect m_crossFrom;
        float m_boardTop, m_barBottom;

        void Open()
        {
            var first = m_shots[0].Stage;
            if (OwnsFrame) { Enter(first); return; }
            m_lead = first == Stage.Backstage ? m_show.OpenSeconds : 0;
            Enter(first, forward: true);
            // 素材缺失时不转场，直接露出返回按钮。
            if (m_stage == null) return;
            var scene = m_assets.Get(m_shots[0].Image);
            if (scene == null)
            {
                MissingArt();
                return;
            }
            CaptureBoard();
            m_openFrame = Time.frameCount;
            m_crossing = true;
            m_seconds = -m_lead;
            if (m_lead > 0) Sound(SOUND_POP);
            m_btnStarSkip.gameObject.SetActive(false);
            m_imgCrossScene.sprite = scene;
            m_rimgCrossBoard.texture = m_rimgCrossBar.texture = m_rimgCrossStill.texture = m_boardShot;
            Slice(m_rimgCrossStill, m_viewSize.y * .5f, -m_viewSize.y * .5f);
            Slice(m_rimgCrossBoard, m_boardTop, -m_viewSize.y * .5f);
            Slice(m_rimgCrossBar, m_viewSize.y * .5f, m_barBottom);
            m_goCrossing.SetActive(true);
            Draw();
        }

        // 窗口自己不入镜。
        void CaptureBoard()
        {
            var parts = m_data.BoardParts;
            var area = FrameRect(parts.Backdrop.rectTransform);
            var crop = parts.Backdrop.uvRect;
            var size = new Vector2(area.width / crop.width, area.height / crop.height);
            m_crossFrom = new Rect(area.min - Vector2.Scale(crop.min, size), size);
            m_boardTop = FrameRect(parts.Floor).yMax;
            m_barBottom = FrameRect(parts.Avatar).yMin;

            var camera = GameModule.UIModule.UICamera;
            var canvas = gameObject.GetComponent<Canvas>();
            var target = camera.targetTexture;
            m_boardShot = RenderTexture.GetTemporary(camera.pixelWidth, camera.pixelHeight, 24);
            canvas.enabled = false;
            camera.targetTexture = m_boardShot;
            camera.Render();
            camera.targetTexture = target;
            canvas.enabled = true;
        }

        Rect FrameRect(RectTransform node)
        {
            Vector2 a = m_rectStarFrame.InverseTransformPoint(node.TransformPoint(node.rect.min));
            Vector2 b = m_rectStarFrame.InverseTransformPoint(node.TransformPoint(node.rect.max));
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        // 截图里从 top 到 bottom 的一条，放在原来的位置。
        void Slice(RawImage image, float top, float bottom)
        {
            image.uvRect = new Rect(0, .5f + bottom / m_viewSize.y, 1, (top - bottom) / m_viewSize.y);
            image.rectTransform.sizeDelta = new Vector2(m_viewSize.x, top - bottom);
            image.rectTransform.anchoredPosition = Vector2.up * ((top + bottom) * .5f);
        }

        void DrawCrossing()
        {
            float t = m_seconds + m_lead;
            var style = m_show.CrossingOf(m_row.Template);
            float go = StarLights.Ease(style.From, style.To, t), half = m_viewSize.y * .5f;
            var end = new Vector2(0, 1200 - style.SceneY);
            float width = style.SceneWidth, aspect = m_crossFrom.height / m_crossFrom.width;
            if (!style.SceneFades)
                width = Mathf.Max(width, m_viewSize.x, (m_viewSize.y + 2 * Mathf.Abs(end.y)) / aspect);
            m_imgCrossScene.rectTransform.anchoredPosition = Vector2.Lerp(m_crossFrom.center, end, go);
            m_imgCrossScene.rectTransform.sizeDelta = new Vector2(1, aspect) * Mathf.Lerp(m_crossFrom.width, width, go);
            m_imgCrossScene.color = new Color(1, 1, 1, style.SceneFades ? 1 - go : 1);
            float drop = Mathf.Max(style.BoardDrop, m_boardTop + half), rise = Mathf.Max(style.BarRise, half - m_barBottom);
            m_rimgCrossBoard.rectTransform.anchoredPosition = Vector2.up * ((m_boardTop - half) * .5f - drop * go);
            m_rimgCrossBar.rectTransform.anchoredPosition = Vector2.up * ((half + m_barBottom) * .5f + rise * go);
            m_rimgCrossBar.color = new Color(1, 1, 1, 1 - go);
            m_rimgCrossStill.color = new Color(1, 1, 1, m_show.Still(t));
        }

        // 第 1 天转场演完接着放第一个镜头，配乐这时才起；其余几天换镜头时收掉。
        void EndCrossing()
        {
            if (!m_crossing) return;
            m_crossing = false;
            m_goCrossing.SetActive(false);
            ReleaseBoardShot();
            if (m_lead == 0) return;
            m_lead = 0;
            Music(m_current.Music);
            m_btnStarSkip.gameObject.SetActive(true);
        }

        void ReleaseBoardShot()
        {
            if (m_boardShot == null) return;
            m_rimgCrossBoard.texture = m_rimgCrossBar.texture = m_rimgCrossStill.texture = null;
            RenderTexture.ReleaseTemporary(m_boardShot);
            m_boardShot = null;
        }
    }
}
