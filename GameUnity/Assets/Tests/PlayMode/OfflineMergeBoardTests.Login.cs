using System.Collections;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    [UnityTest]
    public IEnumerator LoginOpensAndClosesAccountForm() => Run(LoginFormSteps());

    private static IEnumerator LoginFormSteps()
    {
        yield return LoadLogin();
        Assert.That(Exists("m_goAccountNode"), Is.False, "首次进入账号框收起");
        Assert.That(Exists("Guest_Group"), Is.False);
        Assert.That(Exists("m_btnSelectServer") || Exists("m_btnStartGame") || Exists("m_toggleUserPrivacy"), Is.False);
        yield return CaptureSettled("login-home");
        yield return Click(Find("m_btnOpenLogin"));
        foreach (string field in new[] { "m_inputAccount", "m_inputPassword" })
            Assert.That(string.IsNullOrEmpty(Find(field).GetComponent<InputField>().text), Is.True, "隔离表单应为空");
        yield return CaptureSettled("login-empty");
        yield return Click(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_goAccountNode"), Is.False);
        Assert.That(Exists("m_btnOpenLogin"), Is.True);
    }

    [UnityTest]
    public IEnumerator LoginFormSupportsFocusAndReopeningInEnglish() => Run(LoginFocusSteps());

    private static IEnumerator LoginFocusSteps()
    {
        yield return LoadLogin();
        var camera = Find(nameof(MainLoginUI)).GetComponent<GraphicRaycaster>().eventCamera;
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return Click(Find("m_btnOpenLogin"));
                Assert.That(Find("m_textAccountTitle").GetComponent<Text>().text, Is.EqualTo(G.R(51000211)));
                foreach (var name in new[] { "m_inputAccount", "m_inputPassword", "m_btnCloseAccount", "m_btnLogin", "m_btnRegister" })
                {
                    var target = Find(name);
                    var point = SourceScreenRect(target, camera).center;
                    Assert.That(RaycastTop(point).transform.IsChildOf(target.transform), Is.True, name);
                    if (!target.TryGetComponent<InputField>(out var input))
                        continue;
                    Assert.That(string.IsNullOrEmpty(input.text), Is.True, "仅截取空表单");
                    var pointer = new PointerEventData(EventSystem.current) { position = point };
                    ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerDownHandler);
                    ExecuteEvents.Execute(target, pointer, ExecuteEvents.pointerClickHandler);
                    yield return WaitFor(() => input.isFocused, name + " 可聚焦", 2);
                }
                EventSystem.current.SetSelectedGameObject(null);
                yield return CaptureSettled("login-form-" + locale);
                yield return Click(Find("m_btnCloseAccount"));
                Assert.That(Exists("m_goAccountNode"), Is.False);
                Assert.That(Exists("m_btnOpenLogin"), Is.True);
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    [UnityTest]
    public IEnumerator LoginArtFitsTallAndShortScreens() => Run(LoginLayoutSteps());

    private static IEnumerator LoginLayoutSteps()
    {
        yield return LoadLogin();
        var window = (RectTransform)Find(nameof(MainLoginUI)).transform;
        var camera = window.GetComponent<GraphicRaycaster>().eventCamera;
        var original = window.sizeDelta;
        try
        {
            // #240 A1：在现有 Game 视图内改变登录窗口的像素尺寸，不改 Editor 分辨率或项目设置。
            foreach (int height in new[] { 2400, 1920 })
            {
                float scale = window.GetComponent<Canvas>().rootCanvas.scaleFactor;
                window.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1080 / scale);
                window.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height / scale);
                yield return null;
                yield return CaptureSettled($"login-{height}");
                var viewport = SourceScreenRect(window.gameObject, camera);
                var bg = SourceScreenRect(Find("m_rectLoginBackground"), camera);
                Assert.That(bg.Contains(viewport.min) && bg.Contains(viewport.max), Is.True, "夜景覆盖窗口");
                var layerNames = new[] { "Blonde", "Violet", "Singer", "Guitarist", "Lead", "Logo" };
                foreach (string layer in layerNames)
                {
                    var image = Find("MelodyLogin" + layer).GetComponent<Image>();
                    Assert.That(image.sprite.name, Is.EqualTo("MelodyLogin" + layer));
                    var bounds = SourceScreenRect(image.gameObject, camera);
                    Assert.That(bounds.yMax, Is.LessThanOrEqualTo(viewport.yMax), layer);
                    Assert.That(bounds.yMin, Is.GreaterThanOrEqualTo(viewport.yMin), layer);
                    Assert.That(viewport.Contains(bounds.center), Is.True, layer);
                }
                var button = Find("m_btnOpenLogin");
                var rect = SourceScreenRect(button, camera);
                Assert.That(viewport.Contains(rect.min) && viewport.Contains(rect.max), Is.True, "登录按钮完整");
                var point = RectTransformUtility.WorldToScreenPoint(camera, button.transform.position);
                Assert.That(RaycastTop(point).transform.IsChildOf(button.transform), Is.True, "登录按钮可点击");
            }
        }
        finally
        {
            window.sizeDelta = original;
        }
    }
}
