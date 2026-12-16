using UnityEngine;

namespace GameLogic
{
    public partial class StarScheduleUI
    {
        bool IsCampaign => m_row.Template == "Campaign";
        Texture2D m_mirror;
        Color[] m_bareLips;
        float m_colorTime = -1;

        private partial void OnClickPumpBtn() => Spray();

        void Spray()
        {
            // 两个入口只开启一次喷雾。回到试色后必须再次确认并重新喷洒。
            if (m_stage == "Bottle" && !m_submitting) Enter("Mist");
        }

        void PrepareCampaign()
        {
            m_btnStarSkip.gameObject.SetActive(m_stage is "Shop" or "Reveal");
            m_textSceneTitle.color = m_textSceneCaption.color = new Color(1,.98f,.88f);
            m_textSceneTitle.resizeTextMaxSize = 79;
            m_textSceneCaption.resizeTextMaxSize = 46;
            if (m_stage != "Campaign") ReleaseSelfie();
            if (m_stage is "Result" or "Grid" or "Album") ReleaseMirror();
            if (m_stage is "Fitting" or "Bottle" or "Campaign")
            {
                m_data.Draft.RememberShade(m_row.Choices[m_choice], m_stage);
                m_btnStarAction.gameObject.SetActive(true);
                m_btnStarAction.transform.localPosition = Vector3.down * (m_stage == "Fitting" ? 929 : m_stage == "Bottle" ? 850 : 790);
                m_textStarAction.text = G.R(m_stage == "Fitting" ? 51000701 : m_stage == "Bottle" ? 51000703 : 51000706);
                m_textStarAlt.text = G.R(51000704);
                m_btnStarAlt.gameObject.SetActive(m_stage != "Fitting");
            }
            switch (m_stage)
            {
                case "Shop":
                    m_textSceneTitle.text = G.R(m_row.Prepared);
                    break;
                case "Reveal":
                    m_flash = .19f;
                    break;
                case "Fitting":
                    m_textSceneTitle.text = G.R(51000700);
                    m_textSceneTitle.resizeTextMaxSize = 67;
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 998;
                    if (m_mirror == null)
                    {
                        var sprite = m_assets.Get(m_current.Image);
                        if (sprite == null) { MissingCampaignImage(); return; }
                        m_mirror = StarPhotoComposer.ReadPlate(sprite, 887, 1774);
                        m_rimgMirror.texture = m_mirror;
                    }
                    PaintShade();
                    break;
                case "Bottle":
                    m_textSceneTitle.text = G.R(m_row.Title);
                    m_textSceneCaption.text = G.R(51000702);
                    m_textSceneTitle.rectTransform.anchoredPosition = Vector2.up * 865;
                    m_textSceneCaption.rectTransform.anchoredPosition = Vector2.up * 706;
                    break;
                case "Campaign":
                    var plate = m_assets.Get(m_row.Photo);
                    if (plate == null) { MissingCampaignImage(); return; }
                    m_preview = StarPhotoComposer.Compose(plate, m_row, m_row.Choices[m_choice], null);
                    m_rimgSelfie.texture = m_preview;
                    m_textSceneTitle.text = G.R(m_row.Title);
                    m_textSceneCaption.text = G.R(51000705, G.R(m_row.Names[m_choice]));
                    m_btnShutter.gameObject.SetActive(true);
                    m_flash = .18f;
                    break;
                case "Album":
                    m_textStarAction.text = G.R(51000707);
                    break;
            }
        }

        void MissingCampaignImage()
        {
            m_textSceneTitle.text = G.R(51000629);
            m_btnStarAction.gameObject.SetActive(false);
            m_btnStarAlt.gameObject.SetActive(false);
            m_stage = null;
        }

        void PaintShade()
        {
            m_bareLips = StarLipColor.Apply(m_mirror, m_row, m_choice, true, m_bareLips);
            m_mirror.Apply(false, false);
            var gold = new Color(1,.9f,.56f);
            m_textTone0.color = m_choice == 0 ? gold : Color.white;
            m_textTone1.color = m_choice == 1 ? gold : Color.white;
            m_textTone2.color = m_choice == 2 ? gold : Color.white;
        }

        void SelectShade(int i)
        {
            m_choice = i;
            m_colorTime = m_clock;
            PaintShade();
            m_data.Draft.RememberShade(m_row.Choices[i], "Fitting");
            Sound(m_row.Tunes[i]);
            Draw();
        }

        void DrawCampaign(float t, float progress)
        {
            switch (m_stage)
            {
                case "Shop": FrameImage(m_imgScene, 540, 1200, 4800 + 180 * progress); break;
                case "Reveal":
                    FrameImage(m_imgScene, 546 - 16*progress, 1194 + 53*progress, 1114 + 78*progress);
                    bool talking = t >= 1.26f;
                    m_textSceneTitle.text = G.R(talking ? 51000698 : m_row.Title);
                    m_textSceneTitle.rectTransform.anchoredPosition = talking ? new Vector2(-110,982) : Vector2.up * 950;
                    m_textSceneTitle.resizeTextMaxSize = talking ? 46 : 92;
                    m_textSceneTitle.color = m_textSceneCaption.color = new Color(.09f,.27f,.29f);
                    m_textSceneCaption.text = talking ? (t >= 2.3f ? G.R(51000699) : "") : G.R(51000697);
                    m_textSceneCaption.rectTransform.anchoredPosition = talking ? new Vector2(115,785) : Vector2.up * 805;
                    break;
                case "Fitting":
                    var mirrorSize = m_rimgMirror.rectTransform.rect.size;
                    float fill = Mathf.Max(m_viewSize.x / mirrorSize.x, m_viewSize.y / mirrorSize.y);
                    m_rimgMirror.rectTransform.localScale = Vector3.one * (fill * (1.05f - .05f * progress));
                    break;
                case "Mist":
                    m_imgScene.rectTransform.anchoredPosition = m_sceneOrigin
                        + Vector2.down * (6 * Mathf.Sin(Mathf.Clamp01(t/.38f)*Mathf.PI));
                    break;
                case "Campaign":
                    m_rimgSelfie.rectTransform.localScale = Vector3.one * (1.1f - .1f * progress);
                    break;
            }
        }

        void ReleaseMirror()
        {
            if (m_mirror == null) return;
            m_rimgMirror.texture = null;
            UnityEngine.Object.Destroy(m_mirror);
            m_mirror = null;
            m_bareLips = null;
        }
    }
}
