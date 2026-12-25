using System;
using System.IO;
using System.Linq;
using DGame;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>一次性搭建日程窗口与两个入口。保留设计师已有的 Prefab 及其绑定。</summary>
public static class StarScheduleAuthoring
{
    const string UI = "Assets/BundleAssets/UI/";
    static readonly Color Ink = new Color(.14f, .06f, .26f, .84f);
    static readonly Color Paper = new Color(1, .96f, .89f);

    static RectTransform Node(Transform parent, string name, float x, float y, float w, float h)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.gameObject.layer = LayerMask.NameToLayer("UI");
        rect.SetParent(parent, false);
        rect.anchoredPosition = new Vector2(x - 540, 1200 - y);
        rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    static Image Image(Transform p, string name, float x, float y, float w, float h, Color color)
    {
        var image = Node(p, name, x, y, w, h).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static void Label(Transform p, string name, float x, float y, float w, int size, bool dark = false)
    {
        var text = Node(p, "m_text" + name, x, y, w, size * 1.8f).gameObject.AddComponent<Text>();
        text.raycastTarget = false;
        text.font = AssetDatabase.LoadAssetAtPath<Font>("Assets/BundleAssets/Fonts/HanChanYunMoHei-Bold.ttf");
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 20;
        text.resizeTextMaxSize = text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = dark ? Ink : Paper;
        if (dark) return;
        var outline = text.gameObject.AddComponent<Outline>();
        outline.effectColor = Ink;
        outline.effectDistance = new Vector2(3, -3);
    }

    static RectTransform Button(Transform p, string name, float x, float y, float w, float h, int size = 0,
        bool transparent = false)
    {
        var image = Image(p, "m_btn" + name, x, y, w, h, transparent ? Color.clear : Color.white);
        image.raycastTarget = true;
        if (!transparent)
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/BundleAssets/UIRaw/Raw/MelodyLogin/MelodyLoginButton.png");
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (size > 0) Label(image.transform, name, 540, 1200, w * .86f, size);
        return image.rectTransform;
    }

    static void Window()
    {
        const string name = "StarScheduleUI";
        var root = Node(null, name, 540, 1200, 750, 1624);
        try
        {
            root.gameObject.AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            root.gameObject.AddComponent<GraphicRaycaster>();
            var blocker = root.gameObject.AddComponent<Image>();
            blocker.color = Ink;
            var d = Node(root, "m_rectStarFrame", 540, 1200, 1080, 2400);
            d.localScale = Vector3.one * (750f / 1080);
            Image(d, "m_imgScene", 540, 1200, 1080, 2400, Color.white);
            Node(d, "m_goLightRig", 540, 1200, 1080, 2400);
            Image(d, "m_imgCast", 540, 1200, 1080, 1800, Color.white);
            Node(d, "m_goAudience", 540, 1200, 1080, 2400);
            var print = Image(d, "m_imgPrint", 540, 922, 818, 940, Paper).rectTransform;
            var photo = Node(print, "m_rimgPhotograph", 540, 1148, 776, 776).gameObject.AddComponent<RawImage>();
            photo.raycastTarget = false;
            Label(print, "PhotoTitle", 360, 1596, 398, 56, true);
            Label(print, "PhotoNumber", 765, 1596, 280, 49, true);
            Image(print, "Stamp", 807, 1417, 208, 78, Ink).rectTransform.localEulerAngles = new Vector3(0, 0, 10);
            Label(print, "Stamp", 807, 1417, 210, 40);
            Label(d, "SceneTitle", 540, 255, 980, 79);
            Label(d, "SceneCaption", 540, 387, 980, 46);
            Label(d, "SceneLine", 540, 2010, 975, 55);
            Label(d, "SceneNote", 540, 2160, 985, 48);
            for (int i = 0; i < 3; i++)
            {
                int x = 240 + i * 300;
                Button(d, "Tone" + i, x, 1760, 270, 300, 0, true);
                Label(d, "Tone" + i, x, 1875, 285, 46);
                Image(d, "m_imgLook" + i, 375 + 165 * i, 1830, 130, 130, Color.white);
            }
            for (int i = 0; i < 2; i++)
            {
                Image(d, "m_imgPrize" + i, 340 + i * 295, 1655, 130, 130, Color.white);
                Label(d, "Prize" + i, 477 + i * 295, 1655, 135, 53);
            }
            Button(d, "StarExit", 101, 115, 155, 112, 46, true);
            Button(d, "StarSkip", 952, 115, 180, 115, 41, true);
            Button(d, "Crystal", 540, 545, 375, 330, 0, true);
            Button(d, "Shutter", 540, 1791, 175, 175, 0, true);
            Button(d, "StarAction", 540, 2070, 735, 187, 59);
            Button(d, "StarAlt", 540, 2260, 590, 130, 46, true);
            Button(d, "StarPrev", 211, 1840, 302, 115, 42, true);
            Button(d, "StarNext", 869, 1840, 302, 115, 42, true);
            Image(d, "m_imgStarFlash", 540, 1200, 1800, 3200, Color.clear);
            PrefabUtility.SaveAsPrefabAsset(root.gameObject, UI + name + ".prefab");
        }
        finally { UnityEngine.Object.DestroyImmediate(root.gameObject); }
        UIScriptGenerator.ConfigureBinding(UI + name + ".prefab", name, name, "UIWindow");
    }

    static void Entrance(string name, bool album)
    {
        string path = UI + name + ".prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            string id = album ? "StarAlbum" : "StarEntry";
            if (nodes.Any(t => t.name == "m_btn" + id)) return;
            var d = nodes.Single(t => t.name == "m_rectDesign");
            if (album)
                Button(d, id, 540, 1810, 528, 148, 53);
            else
            {
                var entry = Button(d, id, 540, 560, 603, 154, 54);
                entry.gameObject.SetActive(false);
                for (int i = 0; i < 3; i++)
                    Image(entry, "m_imgPrepared" + i, 403 + i * 137, 1053, 130, 130, Color.white);
                Label(entry, "Prepared", 540, 920, 730, 59);
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void AlbumGrid(string path)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            if (nodes.Any(t => t.name == "m_goStarGrid")) return;
            root.GetComponent<Image>().color = new Color(.08f, .035f, .16f);
            var frame = nodes.Single(t => t.name == "m_rectStarFrame");
            var grid = Node(frame, "m_goStarGrid", 540, 1200, 1080, 2400);
            for (int i = 0; i < 6; i++)
            {
                var button = Button(grid, "AlbumSlot" + i, 306 + 468 * (i % 2), 677 + 478 * (i / 2), 378, 416, 0, true);
                button.GetComponent<Image>().color = new Color(.95f, .91f, 1, .18f);
                Image(button, "m_imgStarLock" + i, 540, 1154, 98, 98, Color.white);
                Label(button, "AlbumDay" + i, 540, 1300, 360, 40);
                var thumb = Node(button, "m_rimgThumb" + i, 540, 1177, 350, 350).gameObject.AddComponent<RawImage>();
                thumb.raycastTarget = false;
            }
            Label(grid, "AlbumPage", 540, 1910, 270, 43);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    static void CastLayers(string path)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            if (nodes.Any(t => t.name == "m_rimgVocal")) return;
            var frame = nodes.Single(t => t.name == "m_rectStarFrame");
            var cover = Image(root.transform, "m_imgStarCover", 540, 1200, 1080, 2400, new Color(.52f, .42f, .58f));
            cover.rectTransform.SetAsFirstSibling();
            var audience = nodes.Single(t => t.name == "m_goAudience");
            foreach (string actor in new[] { "Left", "Right", "Vocal" })
            {
                var r = Node(frame, "m_rimg" + actor, 540, 1200, 540, 1024);
                r.SetSiblingIndex(audience.GetSiblingIndex());
                r.gameObject.AddComponent<RawImage>().raycastTarget = false;
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // 在原日程窗内追加独立碰杯热区，复用现有演员层、字幕和主按钮。
    public static string ToastInput(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_btnGlasses");
            var frame = nodes.Single(t => t.name == "m_rectStarFrame");
            if (preview) return path + " glasses=" + exists;
            if (!exists)
            {
                var glasses = Button(frame, "Glasses", 540, 1130, 1050, 908, 0, true);
                glasses.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    public static string Signing(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_rectSigning");
            var frame = nodes.Single(t => t.name == "m_rectStarFrame");
            var audience = nodes.Single(t => t.name == "m_goAudience");
            if (preview) return path + " signing=" + exists;
            if (!exists)
            {
                var drawing = Node(frame, "m_rectSigning", 540, 1200, 1080, 2400);
                drawing.SetSiblingIndex(audience.GetSiblingIndex());
                drawing.gameObject.SetActive(false);
                var photo = Node(frame, "m_rimgSelfie", 540, 1011, 1015, 1015);
                photo.SetSiblingIndex(audience.GetSiblingIndex());
                photo.gameObject.AddComponent<RawImage>().raycastTarget = false;
                photo.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 见面会落笔后的第三个按钮，和运行时摆到右边的重写并排。
    public static string PresetSign(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_btnStarPreset");
            if (preview) return path + " preset=" + exists;
            if (!exists)
            {
                var source = nodes.Single(t => t.name == "m_btnStarAlt");
                var button = UnityEngine.Object.Instantiate(source, source.parent, false);
                button.name = "m_btnStarPreset";
                button.GetComponentInChildren<Text>(true).name = "m_textStarPreset";
                button.anchoredPosition = new Vector2(-190, -1004);
                button.sizeDelta = new Vector2(354, 143);
                button.SetSiblingIndex(source.GetSiblingIndex() + 1);
                button.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 第三个奖励位照第二个复制，运行时按奖励数量居中摆放。
    public static string ThirdPrize(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_imgPrize2");
            if (preview) return path + " prize2=" + exists;
            if (!exists)
            {
                int next = nodes.Single(t => t.name == "m_textPrize1").GetSiblingIndex() + 1;
                foreach (string kind in new[] { "m_imgPrize", "m_textPrize" })
                {
                    var source = nodes.Single(t => t.name == kind + 1);
                    var copy = UnityEngine.Object.Instantiate(source, source.parent, false);
                    copy.name = kind + 2;
                    copy.anchoredPosition += Vector2.right * 295;
                    copy.SetSiblingIndex(next++);
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 第 5、6 天结算的相纸、照片上的闪光和奖励名称，由窗口按日程模板显隐；印章底板改名后可以绑定。
    public static string Settlement(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_rectSheet");
            if (preview) return path + " settlement=" + exists;
            if (!exists)
            {
                nodes.Single(t => t.name == "Stamp").name = "m_imgStamp";
                var frame = nodes.Single(t => t.name == "m_rectStarFrame");
                var print = nodes.Single(t => t.name == "m_imgPrint");
                var sheet = Node(print, "m_rectSheet", 540, 1200, 1080, 2400);
                sheet.SetAsFirstSibling();
                var glint = Node(frame, "m_rectGlint", 540, 1200, 1080, 2400);
                glint.SetSiblingIndex(print.GetSiblingIndex() + 1);
                sheet.gameObject.SetActive(false);
                glint.gameObject.SetActive(false);
                int next = nodes.Single(t => t.name == "m_textPrize2").GetSiblingIndex() + 1;
                for (int i = 0; i < 3; i++)
                {
                    Label(frame, "PrizeName" + i, 220 + i * 320, 1734, 310, 35);
                    var name = (RectTransform)frame.GetChild(frame.childCount - 1);
                    name.SetSiblingIndex(next++);
                    name.gameObject.SetActive(false);
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 相纸改成策划版 900×1042 的摆法；网格每格补上底纸、印章、片名和当天的贴纸，尺寸是相纸的 375/900。底纸和印章底框由 StarLights 画。
    public static string AlbumCards(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        const float k = 375f / 900;
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_rectAlbumSheet0");
            if (preview) return path + " cards=" + exists;
            if (!exists)
            {
                RectTransform At(string name) => nodes.Single(t => t && t.name == name);
                void Put(RectTransform rect, float x, float y, float w, float h)
                {
                    rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
                    rect.anchoredPosition = new Vector2(x, y);
                    rect.sizeDelta = new Vector2(w, h);
                }
                void Type(RectTransform rect, float x, float y, float w, int size, Color32 color)
                {
                    Put(rect, x, y, w, size * 1.8f);
                    var text = rect.GetComponent<Text>();
                    text.fontSize = text.resizeTextMaxSize = size;
                    text.resizeTextMinSize = Mathf.Min(20, size / 2);
                    text.color = color;
                    if (text.TryGetComponent<Outline>(out var outline)) UnityEngine.Object.DestroyImmediate(outline);
                }
                var caption = new Color32(0x43, 0x34, 0x4a, 255);
                var number = new Color32(0x25, 0x58, 0x60, 255);
                var cream = new Color32(0xff, 0xf1, 0xc6, 255);
                var stampTilt = new Vector3(0, 0, .19f * Mathf.Rad2Deg);
                var stickerTilt = new Vector3(0, 0, -.1f * Mathf.Rad2Deg);

                var print = At("m_imgPrint");
                print.sizeDelta = new Vector2(900, 1042);
                print.GetComponent<Image>().color = Color.clear;
                At("m_rectSheet").gameObject.SetActive(true);
                Put(At("m_rimgPhotograph"), 0, 71, 840, 840);
                Type(At("m_textPhotoTitle"), -213, -423, 398, 59, caption);
                Type(At("m_textPhotoNumber"), 248, -432, 280, 55, number);
                UnityEngine.Object.DestroyImmediate(At("m_imgStamp").gameObject);
                var words = At("m_textStamp");
                var plate = Node(print, "m_rectStamp", 540 + 289, 1200 + 265, 1080, 2400);
                plate.SetSiblingIndex(words.GetSiblingIndex());
                plate.localEulerAngles = stampTilt;
                words.SetParent(plate, false);
                words.localEulerAngles = Vector3.zero;
                Type(words, 0, 0, 210, 44, cream);
                var sticker = At("m_imgDiaryCollected");
                Put(sticker, 394, 457, 150, 158);
                sticker.localEulerAngles = stickerTilt;

                for (int i = 0; i < 6; i++)
                {
                    var slot = At("m_btnAlbumSlot" + i);
                    slot.sizeDelta = new Vector2(378, 434);
                    slot.GetComponent<Image>().color = Color.clear;
                    var button = slot.GetComponent<Button>();
                    var colors = button.colors;
                    colors.disabledColor = Color.white;
                    button.colors = colors;
                    var sheet = Node(slot, "m_rectAlbumSheet" + i, 540, 1200, 1080, 2400);
                    sheet.localScale = Vector3.one * k;
                    sheet.SetAsFirstSibling();
                    Put(At("m_rimgThumb" + i), 0, 71 * k, 350, 350);
                    At("m_textAlbumDay" + i).GetComponent<Text>().resizeTextMinSize = 11;
                    Label(slot, "AlbumTitle" + i, 540, 1200, 100, 25, true);
                    Type((RectTransform)slot.GetChild(slot.childCount - 1), -213 * k, -423 * k, 398 * k, 25, caption);
                    var mark = Node(slot, "m_rectAlbumStamp" + i, 540 + 289 * k, 1200 + 265 * k, 1080, 2400);
                    mark.localEulerAngles = stampTilt;
                    Label(mark, "AlbumStamp" + i, 540, 1200, 100, 18, true);
                    Type((RectTransform)mark.GetChild(0), 0, 0, 210 * k, 18, cream);
                    var badge = Image(slot, "m_imgAlbumSticker" + i, 540, 1200, 100, 100, Color.white);
                    badge.sprite = sticker.GetComponent<Image>().sprite;
                    // 网格里的贴纸比大图上大一号。
                    Put(badge.rectTransform, 394 * k, 457 * k, 186 * k, 196 * k);
                    badge.rectTransform.localEulerAngles = stickerTilt;
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 跳过按钮照策划版：底框和双箭头由 StarLights 画，文字去掉描边、给箭头让出右边。
    public static string SkipPlate(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_rectSkipPlate");
            if (preview) return path + " skip=" + exists;
            if (!exists)
            {
                var button = nodes.Single(t => t.name == "m_btnStarSkip");
                button.anchoredPosition = new Vector2(375, 1084);
                button.sizeDelta = new Vector2(270, 142);
                Node(button, "m_rectSkipPlate", 540, 1200, 1080, 2400).SetAsFirstSibling();
                var label = nodes.Single(t => t.name == "m_textStarSkip").GetComponent<Text>();
                label.rectTransform.anchoredPosition = new Vector2(-27, 0);
                label.rectTransform.sizeDelta = new Vector2(116, 79);
                label.fontSize = label.resizeTextMaxSize = 44;
                label.color = new Color32(255, 250, 242, 255);
                UnityEngine.Object.DestroyImmediate(label.GetComponent<Outline>());
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    // 棋盘进演出的转场层，盖住镜头和按钮，在淡入淡出的遮罩下面。图和位置由 StarScheduleUI.Crossing.cs 每次填。
    public static string Crossing(bool preview)
    {
        const string path = UI + "StarScheduleUI.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var nodes = root.GetComponentsInChildren<RectTransform>(true);
            bool exists = nodes.Any(t => t.name == "m_goCrossing");
            if (preview) return path + " crossing=" + exists;
            if (!exists)
            {
                var flash = nodes.Single(t => t.name == "m_imgStarFlash");
                var layer = Node(flash.parent, "m_goCrossing", 540, 1200, 1080, 2400);
                layer.SetSiblingIndex(flash.GetSiblingIndex());
                Image(layer, "m_imgCrossScene", 540, 1200, 1080, 540, Color.white);
                foreach (string name in new[] { "m_rimgCrossBoard", "m_rimgCrossBar", "m_rimgCrossStill" })
                    Node(layer, name, 540, 1200, 1080, 2400).gameObject.AddComponent<RawImage>().raycastTarget = false;
                layer.gameObject.SetActive(false);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return string.Join("\n", UIScriptGenerator.GenerateBindings(path));
    }

    public static string Campaign(bool preview)
    {
        string[] paths = { UI + "MergeBoardUI.prefab", UI + "StarScheduleUI.prefab" };
        foreach (var path in paths)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var nodes = root.GetComponentsInChildren<RectTransform>(true);
                bool board = path == paths[0];
                var anchor = nodes.Single(t => t.name == (board ? "m_imgPrepared0" : "m_imgLook0"));
                string icon = board ? "m_imgPrepared3" : "m_imgLook3";
                if (preview) continue;
                bool changed = false;
                if (!nodes.Any(n => n.name == icon))
                {
                    Image(anchor.parent, icon, 540, board ? 1053 : 1830, 130, 130, Color.white).gameObject.SetActive(false);
                    changed = true;
                }
                if (!board && !nodes.Any(n => n.name == "m_btnPump"))
                {
                    var frame = nodes.Single(n => n.name == "m_rectStarFrame");
                    Button(frame, "Pump", 498, 987, 624, 552, 0, true).gameObject.SetActive(false);
                    var mirror = Node(frame, "m_rimgMirror", 540, 1200, 1200, 2400);
                    mirror.SetSiblingIndex(nodes.Single(n => n.name == "m_goAudience").GetSiblingIndex());
                    mirror.gameObject.AddComponent<RawImage>().raycastTarget = false;
                    mirror.gameObject.SetActive(false);
                    changed = true;
                }
                if (changed) PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        if (preview) return string.Join(", ", paths);
        return string.Join("\n", paths.SelectMany(path => UIScriptGenerator.GenerateBindings(path)));
    }

    // 不重命名 Ui_calendar 或其子节点，保留共享 Timeline 的曲线与跳过按钮绑定。
    public static string DayPreview(bool preview)
    {
        string[] paths = { UI + "MergeBoardUI.prefab", UI + "MergeNewDayPopupUI.prefab" };
        var ribbon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/BundleAssets/UIRaw/Atlas/Common/MelodyPopupTitle.png");
        var paper = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/BundleAssets/UIRaw/Atlas/MergeDetail/MelodyDetailTray.png");
        if (ribbon == null || paper == null) throw new InvalidOperationException("Missing schedule artwork");
        foreach (string path in paths)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var nodes = root.GetComponentsInChildren<Transform>(true);
                bool board = path == paths[0];
                var parent = nodes.Single(t => t.name == (board ? "m_rectScenery" : "m_rectDesign"));
                if (preview) continue;
                var cream = new Color(1f,1f,.97f,.97f);
                void Paper(Image image)
                {
                    image.sprite = paper;
                    image.type = UnityEngine.UI.Image.Type.Sliced;
                    image.color = cream;
                    image.rectTransform.sizeDelta = board ? new Vector2(686, 78) : new Vector2(944,132);
                }
                var existing = nodes.SingleOrDefault(t => t.name == (board ? "m_imgOrderTheme" : "m_imgAgendaNote"));
                if (existing != null)
                {
                    var image = existing.GetComponent<Image>();
                    if (image.sprite != paper)
                    {
                        Paper(image);
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                    }
                    continue;
                }
                if (board)
                {
                    var bg = Node(parent,"m_rimgOrderBackdrop",540,1200,0,0);
                    bg.anchorMin = Vector2.zero;
                    bg.anchorMax = Vector2.one;
                    bg.gameObject.AddComponent<RawImage>().raycastTarget = false;
                    bg.gameObject.SetActive(false);
                    var chip = Image(parent,"m_imgOrderTheme",540,1200,686,78,cream);
                    Paper(chip);
                    chip.rectTransform.anchorMin = chip.rectTransform.anchorMax = new Vector2(.5f,1);
                    Label(chip.transform,"OrderTheme",540,1200,630,42,true);
                    chip.gameObject.SetActive(false);
                }
                else
                {
                    var calendar = nodes.Single(t => t.name == "Ui_calendar");
                    if (!calendar.GetComponent<CanvasGroup>()) calendar.gameObject.AddComponent<CanvasGroup>();
                    var panel = Node(parent,"m_canvasGroupAgenda",540,1200,1080,620);
                    panel.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
                    var title = Image(panel,"m_imgAgendaRibbon",540,1090,892,222,Color.white);
                    title.sprite = ribbon;
                    Label(title.transform,"AgendaTitle",576,1207,690,67);
                    var note = Image(panel,"m_imgAgendaNote",540,1297,944,132,cream);
                    Paper(note);
                    Label(note.transform,"AgendaNote",540,1198,848,47,true);
                    panel.gameObject.SetActive(false);
                }
                PrefabUtility.SaveAsPrefabAsset(root,path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        if (preview) return string.Join(", ",paths);
        return string.Join("\n", paths.SelectMany(path => UIScriptGenerator.GenerateBindings(path)));
    }

    public static string Build(bool preview)
    {
        string[] names = { "StarScheduleUI", "MergeBoardUI", "MergeProgressPopupUI" };
        if (preview) return string.Join(", ", names.Select(n => n + " exists=" + File.Exists(UI + n + ".prefab")));
        if (!File.Exists(UI + names[0] + ".prefab")) Window();
        AlbumGrid(UI + names[0] + ".prefab");
        CastLayers(UI + names[0] + ".prefab");
        ToastInput(false);
        Signing(false);
        ThirdPrize(false);
        PresetSign(false);
        Settlement(false);
        SkipPlate(false);
        Crossing(false);
        AlbumCards(false);
        Entrance(names[1], false);
        Entrance(names[2], true);
        Campaign(false);
        DayPreview(false);
        return string.Join("\n", names.SelectMany(n => UIScriptGenerator.GenerateBindings(UI + n + ".prefab")));
    }
}
