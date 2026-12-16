using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public partial class StarScheduleUI
    {
        bool IsPicnic => m_row.Template == "Toast";
        Sprite m_cafe;
        float m_chatLead;

        // 逐级缩采后再放大，避免直接缩到几十像素时的锯齿。仅缓存这一场的远景。
        void DefocusCafe(bool print)
        {
            if (m_cafe == null)
            {
                var previous = RenderTexture.active;
                var small = RenderTexture.GetTemporary(432, 960, 0);
                try
                {
                    Graphics.Blit(m_imgScene.sprite.texture, small);
                    foreach (int width in new[] { 216, 108, 54, 108, 216 })
                    {
                        var next = RenderTexture.GetTemporary(width, width * 20 / 9, 0);
                        small.filterMode = FilterMode.Bilinear;
                        Graphics.Blit(small, next);
                        RenderTexture.ReleaseTemporary(small);
                        small = next;
                    }
                    RenderTexture.active = small;
                    var copy = new Texture2D(small.width, small.height, TextureFormat.RGB24, false)
                        { wrapMode = TextureWrapMode.Clamp };
                    var area = new Rect(0, 0, small.width, small.height);
                    copy.ReadPixels(area, 0, 0, false);
                    copy.Apply(false, true);
                    m_cafe = Sprite.Create(copy, area, new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(small);
                }
            }
            m_imgScene.sprite = m_imgStarCover.sprite = m_cafe;
            m_imgScene.color = print ? new Color(.56f, .48f, .47f) : Color.white;
        }

        private partial void OnClickGlassesBtn() => Clink();

        bool m_develop;
        void DevelopPicnic(float seconds)
        {
            var rect = m_imgPrint.rectTransform;
            float reveal = Mathf.SmoothStep(0, 1, seconds / .46f);
            float settle = Mathf.SmoothStep(0, 1, (seconds - .64f) / .46f);
            rect.anchoredPosition = Vector2.up * Mathf.Lerp(-950, 48 + settle * 230, reveal);
            rect.localScale = Vector3.one * Mathf.Lerp(.73f, 1.14f - .14f * settle, reveal);
            rect.localRotation = Quaternion.Euler(0, 0, Mathf.Lerp(18, -3 + settle * 5, reveal));
            if (seconds < 1.1f) return;
            m_develop = false;
            SetRewardVisible(true);
        }

        void SetRewardVisible(bool visible)
        {
            m_textSceneTitle.gameObject.SetActive(visible);
            m_textSceneCaption.gameObject.SetActive(visible);
            m_textSceneLine.gameObject.SetActive(visible);
            m_btnStarAction.gameObject.SetActive(visible);
            m_btnStarAlt.gameObject.SetActive(visible);
            bool first = visible && Session.Rules.Days[m_day - 1].Rewards.Count > 0;
            bool second = visible && Session.Rules.Days[m_day - 1].Rewards.Count > 1;
            m_imgPrize0.gameObject.SetActive(first);
            m_textPrize0.gameObject.SetActive(first);
            m_imgPrize1.gameObject.SetActive(second);
            m_textPrize1.gameObject.SetActive(second);
        }

        // 两个入口只开启同一段镜头。进入 Clink 立即关掉两处输入，杯响后才触发一次快门。
        void Clink()
        {
            if (m_stage == "Toast" && !m_submitting) Enter("Clink");
        }

        void PreparePicnic(MergeShotConfig shot, bool glasses)
        {
            m_btnStarSkip.gameObject.SetActive(!glasses);
            m_btnStarAction.gameObject.SetActive(m_stage == "Toast");
            if (m_stage == "Toast")
            {
                m_data.Draft.Remember(m_row.Choices[m_choice], true);
                m_textStarAction.text = G.R(51000649);
                m_btnStarAction.transform.localPosition = Vector3.down * 810;
            }
            if (glasses)
            {
                var pair = m_assets.Get(shot.Image);
                if (pair == null)
                {
                    m_stage = null;
                    m_btnStarAction.gameObject.SetActive(false);
                    m_btnGlasses.gameObject.SetActive(false);
                    m_textSceneTitle.text = G.R(51000629);
                    return;
                }
                m_rimgLeft.texture = m_rimgRight.texture = pair.texture;
                m_rimgLeft.uvRect = new Rect(0, 0, .5f, 1);
                m_rimgRight.uvRect = new Rect(.5f, 0, .5f, 1);
            }
            switch (m_stage)
            {
                case "Closet":
                    m_textSceneTitle.text = G.R(m_row.Prepared);
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 440;
                    break;
                case "Cafe":
                    m_textSceneTitle.text = G.R(m_row.Title);
                    m_textSceneCaption.text = G.R(51000644);
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 666;
                    m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 517;
                    m_flash = .16f;
                    break;
                case "Chat":
                    m_textSceneTitle.rectTransform.anchoredPosition = new Vector2(-101, 749);
                    m_textSceneCaption.rectTransform.anchoredPosition = new Vector2(148, 539);
                    m_textSceneTitle.text = G.R(51000645);
                    m_textSceneCaption.text = G.R(51000646);
                    break;
                case "Toast":
                    m_textSceneTitle.text = G.R(51000647);
                    m_textSceneCaption.text = G.R(51000648);
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 776;
                    m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 654;
                    m_flash = .18f;
                    break;
            }
        }

        static void FrameImage(Image image, float x, float y, float width)
        {
            image.rectTransform.sizeDelta = new Vector2(width, width * image.sprite.rect.height / image.sprite.rect.width);
            image.rectTransform.anchoredPosition = new Vector2(x - 540, 1200 - y);
        }

        void DrawPicnic(float t, float q)
        {
            bool chat = m_stage == "Chat";
            m_textSceneTitle.resizeTextMaxSize = chat ? 48 : 79;
            m_textSceneCaption.resizeTextMaxSize = m_stage == "Toast" ? 80 : 46;
            m_textSceneTitle.color = chat ? new Color(.16f, .28f, .21f, Mathf.SmoothStep(0, 1, (t - .4f) / .37f)) : new Color(1, .98f, .88f);
            m_textSceneCaption.color = chat ? new Color(.16f, .28f, .21f, Mathf.SmoothStep(0, 1, (t - 1.97f) / .37f)) : new Color(1, .98f, .88f);
            if (m_stage == "Closet")
            {
                FrameImage(m_imgScene, 540, 1200, 1600 + q * 140);
                return;
            }
            if (chat || m_stage == "Cafe")
            {
                float z = Mathf.SmoothStep(0, 1, (t + (chat ? m_chatLead : 0)) / 1.8f);
                FrameImage(m_imgScene, 540 + 44 * z, 1246 - 141 * z, 1128 + 186 * z);
                if (chat)
                {
                    FrameImage(m_imgCast, 500 + 16 * q, 1265 + 16 * q, 1264 + 34 * q);
                    m_imgCast.color = new Color(1, 1, 1, Mathf.SmoothStep(0, 1, t / .48f));
                }
                return;
            }
            if (m_stage is not ("Toast" or "Clink" or "Cheers")) return;
            bool waiting = m_stage == "Toast";
            float up = waiting ? 1 - Mathf.Pow(1 - Mathf.Clamp01(t / .73f), 3) : 1;
            float contact = waiting ? 0 : m_stage == "Clink" ? q : 1;
            float recoil = m_stage == "Cheers" ? q : 0;
            float spread = (1 - contact) * 127 + (1 - up) * 410 + 15 * recoil;
            float baseline = 1269 - up * 165 - contact * 140 + 10 * recoil;
            void Glass(RawImage image, int side)
            {
                // V2 原画左右各 768×1024，以各自杯沿为旋转参照。
                float k = 1.15f + contact * .045f;
                var angle = Quaternion.Euler(0, 0, side * (.035f + .09f * contact - .045f * recoil) * Mathf.Rad2Deg);
                float bob = waiting ? 7 * Mathf.Sin(2.5f * m_clock + (side > 0 ? 1 : 0)) : 0;
                var pivot = new Vector3(side * (spread + 194), 1200 - baseline - bob);
                image.rectTransform.sizeDelta = new Vector2(768, 1024) * k;
                image.rectTransform.localRotation = angle;
                image.rectTransform.localPosition = pivot + angle * new Vector3(side < 0 ? -77 : 102, -153) * k;
            }
            Glass(m_rimgLeft, -1);
            Glass(m_rimgRight, 1);
        }
    }
}
