using UnityEngine;
using static GameLogic.MergePartyEase;

namespace GameLogic
{
    /// <summary>
    /// 升级派对里正在响应声波的一件棋子：蹲、跳起、换图、落回格子，再升起等级角标（策划版 <c>partyResponse</c>）。
    /// 底光和星光画在 <see cref="MergePartyShow"/> 的矢量层里。节点引用来自 <c>MergePartyPiece_Gen.g.cs</c>。
    /// </summary>
    public partial class MergePartyPiece
    {
        private Sprite m_from, m_to;
        private float m_side;
        private MergePartyShowSettings m_settings;

        internal void Init(Sprite from, Sprite to, int level, float side, MergePartyShowSettings settings)
        {
            m_settings = settings;
            m_from = from;
            m_to = to;
            m_side = side;
            m_textPartyLevel.text = level.ToString();
            gameObject.SetActive(false);
        }

        internal void WarmText() => MergePartyShow.Warm(m_textPartyLevel, m_textPartyLevel.text);

        /// <summary>声波到达 <paramref name="age"/> 秒时的样子；还没到或已播完时隐藏。</summary>
        internal void Pose(MergePartyPlan.Response response, float age, float swapDelay)
        {
            bool shown = age >= 0 && age <= m_settings.ResponseSeconds;
            if (gameObject.activeSelf != shown)
                gameObject.SetActive(shown);
            if (!shown)
                return;

            var pose = new MergePartyPose(age, m_side, m_settings);
            rectTransform.anchoredPosition = new Vector2(response.X, -response.Y);
            var piece = m_imgPartyPiece.rectTransform;
            piece.anchoredPosition = new Vector2(pose.Wobble * 10, -pose.Lift);
            piece.localEulerAngles = new Vector3(0, 0, -pose.Wobble * 0.21f * Mathf.Rad2Deg);
            float sway = Mathf.Abs(pose.Wobble);
            piece.localScale = new Vector3(pose.Scale * (1 + sway * 0.10f), pose.Scale * (1 - sway * 0.13f), 1);
            bool swapped = age >= swapDelay;
            m_imgPartyPiece.sprite = swapped ? m_to : m_from;
            m_imgPartyPiece.color = new Color(1, 1, 1, pose.Fade);
            m_imgPartyFlash.color = new Color32(0xff, 0xfc, 0xe5, (byte)(255 * pose.Hit * 0.96f));

            m_canvasGroupPartyBadge.alpha = swapped ? pose.Fade : 0;
            var badge = (RectTransform)m_canvasGroupPartyBadge.transform;
            badge.localScale = Vector3.one * Spring(Step(swapDelay, swapDelay + 0.18f, age));
            badge.anchoredPosition = new Vector2(32, -38 + 14 * Smooth(0.53f, 0.9f, age));
        }
    }

    /// <summary>声波到达后某一刻的姿态，棋子和它身后的光共用。</summary>
    internal readonly struct MergePartyPose
    {
        /// <summary>左右晃动，-1 到 1。</summary>
        public readonly float Wobble;
        /// <summary>跳起的程度，0 到 1。</summary>
        public readonly float Rise;
        /// <summary>中心相对格心向下的偏移。</summary>
        public readonly float Lift;
        public readonly float Scale;
        /// <summary>换图前后的闪白，0 到 1。</summary>
        public readonly float Hit;
        /// <summary>收尾渐隐后剩下的不透明度。</summary>
        public readonly float Fade;

        public MergePartyPose(float age, float side, MergePartyShowSettings settings)
        {
            float shake = Step(0, 0.25f, age);
            Wobble = Mathf.Sin(5 * Mathf.PI * shake) * Pulse(shake) * side;
            Rise = Pulse(Step(0.125f, 0.55f, age));
            Hit = Pulse(Step(0.16f, 0.46f, age));
            float settle = Pulse(Step(0.55f, 0.74f, age));
            Lift = settle * settings.SinkDepth - Rise * settings.JumpHeight;
            Scale = 1 + settings.JumpScale * Rise + settings.SwapScale * Pulse(Step(0.25f, 0.61f, age)) - settings.LandScale * settle;
            Fade = settings.PieceFade(age);
        }
    }
}
