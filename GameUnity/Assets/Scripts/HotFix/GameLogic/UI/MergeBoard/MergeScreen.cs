using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace GameLogic
{
    public abstract class MergeScreen : UIWindow
    {
        private static readonly Color Background = new Color32(17, 37, 42, 255);
        protected static readonly Color Panel = new Color32(44, 68, 74, 255);
        protected static readonly Color Accent = new Color32(54, 122, 106, 255);
        private Font m_font;
        protected RectTransform Content { get; private set; }

        public override bool FullScreen => true;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override UniTask<GameObject> LoadWindowRoot(string location, bool isAsync)
        {
            var root = new GameObject(GetType().Name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster),
                typeof(Image));
            root.layer = UIModule.UICanvas.gameObject.layer;
            var rect = (RectTransform)root.transform;
            rect.SetParent(UIModule.UICanvas, false);
            Stretch(rect, 0, 0, 1, 1);
            root.GetComponent<Image>().color = Background;
            return UniTask.FromResult(root);
        }

        protected override void OnCreate()
        {
            m_font = GameModule.ResourceModule.LoadAsset<Font>("SmileySans");
            Content = CreateRect("Content", rectTransform, 0, 0, 1, 1);
            SetUIFit(Content);
        }

        protected override void OnDestroy()
        {
            if (m_font != null)
                GameModule.ResourceModule.UnloadAsset(m_font);
        }

        protected static RectTransform CreateRect(string name, Transform parent, float left, float bottom,
            float right, float top)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            Stretch(rect, left, bottom, right, top);
            return rect;
        }

        private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        protected Text AddText(RectTransform rect, string label, int size)
        {
            var text = rect.gameObject.AddComponent<Text>();
            text.font = m_font != null ? m_font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.text = label;
            text.color = Color.white;
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 12;
            text.resizeTextMaxSize = size;
            return text;
        }

        protected Button AddButton(RectTransform rect, string label, int size, Color color, UnityAction action)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;

            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(action);
            AddText(CreateRect("Label", rect, 0, 0, 1, 1), label, size);
            return button;
        }
    }
}
