using System;
using UnityEngine;
using Stage = GameProto.MergeShotStage;

namespace GameLogic
{
    // 第 1～4 天镜头首尾的淡入淡出，以及漂浮物和主按钮的呼吸。各镜头的颜色、时长和数量在 StarShowSettings。
    public partial class StarScheduleUI
    {
        StarShowSettings m_show;
        // 当前镜头的参数，第 5、6 天和没有配的镜头为空。
        StarShowSettings.Shot m_style;
        // 顺着演出往下走才淡入；重进、回选和重签直接看到画面。
        bool m_fadesIn;
        // 点了按钮，正在淡出，还没换镜头。这段时间不接受操作。
        Action m_leave;
        float m_leaveLeft;
        Vector2 m_actionSize;

        bool Leaving => m_leave != null;

        /// <summary>现在接不接受点击：正在淡出时不接受；顺着演出进来的，要等到镜头的 <see cref="StarShowSettings.Shot.TapAt"/>。返回、跳过和关闭不用它。</summary>
        internal bool CanTap() => !Leaving && !(m_fadesIn && m_style != null && m_seconds < m_style.TapAt);

        // 标题和说明的淡入进度，比画面淡入晚一点开始。
        bool Appears => m_fadesIn && m_style != null && m_style.Text.To > 0;
        float Appear => Appears ? m_style.Text.Smooth(m_seconds) : 1;

        /// <summary>演完当前镜头的淡出再执行 <paramref name="next"/>。</summary>
        void Leave(Action next)
        {
            if (m_style == null || m_style.Hold <= 0) { next(); return; }
            m_leaveLeft = m_style.Hold;
            m_leave = next;
        }

        // 点按钮换镜头：下一个镜头的音效跟着点击响，画面淡出后才换。
        void LeaveTo(Stage next)
        {
            if (OwnsFrame) { Enter(next); return; }
            Sound(Shot(next).Sound);
            if (m_pad != null) m_pad.raycastTarget = false;
            Leave(() => Enter(next, forward: true, sounded: true));
        }

        bool DrawLeaving()
        {
            if (!Leaving) return false;
            m_leaveLeft -= Time.unscaledDeltaTime;
            if (m_leaveLeft > 0)
            {
                Draw();
                return true;
            }
            var next = m_leave;
            m_leave = null;
            next();
            return true;
        }

        Color Veil()
        {
            if (m_crossing) return m_show.Veil(m_seconds + m_lead);
            if (m_style == null) return Color.clear;
            float left = Leaving ? m_leaveLeft : m_current.Duration > 0 ? m_current.Duration * .001f - m_seconds + m_style.Hold : float.MaxValue;
            var fade = m_style.Out.At(left);
            return fade.a > 0 || !m_fadesIn ? fade : m_style.In.At(m_seconds);
        }

        // 换镜头或签名状态变化后，按当前镜头取参数。
        void StyleShot()
        {
            m_style = OwnsFrame ? null : m_view != StarView.Show ? m_show.Album
                : m_show.Of(m_row.Template, m_stage == Stage.Sign && m_page != Page.Blank ? Stage.Pen : m_stage.Value);
            // 花瓣落在杯子后面，第 4 天取景的闪星在照片后面，其余镜头在人物和照片前面。第 3 天合影的闪星在照片后面、花瓣在前面，两层都给。
            bool behind = m_stage is Stage.Toast or Stage.Clink or Stage.Cheers or Stage.Campaign;
            m_rig.Floats = behind || m_stage == Stage.Selfie ? m_style : null;
            m_audience.Floats = behind ? null : m_style;
            m_rectActionSpark.gameObject.SetActive(m_stage is Stage.Toast or Stage.Clink);
            float width = m_style?.ButtonWidth ?? 0;
            ((RectTransform)m_btnStarAction.transform).sizeDelta = width > 0 ? new Vector2(width, width * m_show.ButtonAspect) : m_actionSize;
        }

        void PulseAction() => m_btnStarAction.transform.localScale = Vector3.one * (m_style == null ? 1 : m_show.Pulse(m_style, m_clock));
    }
}
