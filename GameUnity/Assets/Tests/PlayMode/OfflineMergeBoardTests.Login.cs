using System.Collections;
using System.Linq;
using DGame;
using Fantasy;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    private static Rect LoginControlBounds(GameObject target)
    {
        var camera = target.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var rect = (RectTransform)target.transform;
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        var min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        var max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
        var bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        Assert.That(Screen.safeArea.Contains(min) && Screen.safeArea.Contains(max), Is.True,
            $"{target.name} 位置 {bounds} 位于安全区 {Screen.safeArea}");
        return bounds;
    }

    internal static IEnumerator TapLoginControl(GameObject target)
    {
        var point = LoginControlBounds(target).center;
        var top = RaycastTop(point);
        Assert.That(top.transform.IsChildOf(target.transform), Is.True, target.name + " 被 " + top.name + " 遮挡");
        var pointer = new PointerEventData(EventSystem.current) { position = point };
        ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.pointerClickHandler);
        yield return null;
    }

    [UnityTest]
    public IEnumerator LoginRecentRoleSelectsAndDisplaysAnotherServer() => Run(RecentRoleSteps());

    private static IEnumerator RecentRoleSteps()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        var data = LoginDataMgr.Instance;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                using (var response = A2C_LoginResponse.Create(false))
                {
                    response.ServerInfoList = new()
                    {
                        new CSServerInfo { ServerID = 8, Name = "Melody 8", State = 1 },
                        new CSServerInfo { ServerID = 9, Name = "Melody 9", State = 3 }
                    };
                    response.RecentServerRoleInfoList = new()
                    {
                        new CSRecentServerRoleInfo { ServerID = 8, Level = 2 },
                        new CSRecentServerRoleInfo { ServerID = 9, Level = 7 }
                    };
                    for (int id = 10; id <= 20; id++)
                    {
                        response.ServerInfoList.Add(new CSServerInfo { ServerID = id, Name = $"Melody {id}", State = 3 });
                        response.RecentServerRoleInfoList.Add(new CSRecentServerRoleInfo { ServerID = id, Level = 7 });
                    }
                    data.UpdateServerInfos(response);
                }
                GameEvent.Get<ILoginUI>().OnLoginAuthSuccess();
                yield return WaitFor(() => PlayingAnimations().Length == 0, "登录页展开", 3);
                yield return null;
                Assert.That(Shown("m_textServer"), Is.EqualTo("Melody 8"));
                yield return TapLoginControl(Find("m_btnSelectServer"));
                yield return WaitFor(() => Exists("m_scrollServer"), "老号默认推荐最近角色");
                yield return CaptureSettled("login-recent-" + locale);
                AssertRecommendedServer("Melody 8", 2, isNew: true, selected: true);
                AssertRecommendedServer("Melody 9", 7, isNew: false, selected: false);
                yield return TapLoginControl(Find("m_textNoSelectText").GetComponentInParent<Button>().gameObject);
                yield return WaitFor(() => Exists("m_scrollRightScroll"), "切到所有区服");
                Assert.That(Shown("m_textSelectedText"), Is.EqualTo(G.R(51000222)));
                yield return TapLoginControl(Find("m_textNoSelectText").GetComponentInParent<Button>().gameObject);
                yield return WaitFor(() => Exists("m_scrollServer"), "返回推荐区服");
                AssertRecommendedServer("Melody 8", 2, isNew: true, selected: true);
                var scroll = Find("m_scrollServer").GetComponent<ScrollRect>();
                Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
                yield return DragDetailToBottom(scroll);
                yield return WaitFor(() => scroll.velocity.sqrMagnitude < 1, "推荐列表停稳", 3);
                yield return CaptureSettled("login-scrolled-" + locale);
                var row = AssertRecommendedServer("Melody 20", 7, isNew: false, selected: false);
                yield return TapLoginControl(row);
                yield return WaitFor(() => !Exists("m_scrollServer"), "推荐项返回登录页", 3);
                Assert.That(Shown("m_textServer"), Is.EqualTo("Melody 20"));
                Assert.That(data.CurServerInfo.ServerID, Is.EqualTo(20));
                yield return TapLoginControl(Find("m_btnSelectServer"));
                yield return WaitFor(() => Exists("m_scrollServer") && PlayingAnimations().Length == 0, "重新打开推荐区服");
                var first = AssertRecommendedServer("Melody 8", 2, isNew: true, selected: false);
                yield return TapLoginControl(first);
                yield return WaitFor(() => !Exists("m_scrollServer"), "点首行返回登录页", 3);
                Assert.That(Shown("m_textServer"), Is.EqualTo("Melody 8"));
                yield return TapLoginControl(Find("m_btnUser"));
                Assert.That(data.RecentServerRoleInfoList.Count, Is.Zero);
                yield return Click(Find("m_btnCloseAccount"));
            }
        }
        finally
        {
            LoginNetMgr.Instance.ReturnToLogin();
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    private static GameObject AssertRecommendedServer(string name, int level, bool isNew, bool selected)
    {
        var label = Find("m_scrollServer").GetComponentsInChildren<Text>()
            .Single(t => t.isActiveAndEnabled && t.text == name);
        var row = label.GetComponentInParent<Button>().gameObject;
        var levelLabel = Find(row, "m_textLevel").GetComponent<Text>();
        Assert.That(levelLabel.isActiveAndEnabled, Is.True, name);
        Assert.That(levelLabel.text, Is.EqualTo(G.R(51000100, level)), name);
        var badge = Find(row, "m_textNew").GetComponent<Text>();
        Assert.That(badge.isActiveAndEnabled, Is.EqualTo(isNew), name);
        if (isNew)
            Assert.That(badge.text, Is.EqualTo(G.R(51000225)), name);
        Assert.That(Find(row, "m_goSelect").activeInHierarchy, Is.EqualTo(selected), name);
        Assert.That(Find(row, "m_goNoSelect").activeInHierarchy, Is.EqualTo(!selected), name);
        return row;
    }

    [UnityTest]
    public IEnumerator LoginNoticeOpensBuildBStepByStepAndKeepsOriginalNotice() => Run(LoginNoticeSteps());

    // 内测演练乙版（#299）：公告按钮分步显示 BuildB，Blonde 图，计步随页变化，最后一页隐藏下一步；
    // 原公告从面板进入，关闭后登录页照常可点。第二轮语言重新打开，从第一页开始。
    private static IEnumerator LoginNoticeSteps()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        var drill = PatchTexts.BuildB;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return TapLoginControl(Find("m_btnNotify"));
                Assert.That(Exists("m_itemNoticeDrill"), Is.True, "公告按钮展开内测公告");
                Assert.That(Shown("m_textNoticeTitle"), Is.EqualTo(G.R(drill.Title)));
                Assert.That(Find("m_imgNoticeArt").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyLoginBlonde"));
                for (int page = 0; page < drill.Pages.Length; page++)
                {
                    Assert.That(Shown("m_textNoticeBody"), Is.EqualTo(G.R(drill.Pages[page])), $"第 {page + 1} 页正文");
                    Assert.That(Shown("m_textNoticeStep"), Is.EqualTo(G.R(drill.StepCounter, page + 1, drill.Pages.Length)));
                    bool last = page == drill.Pages.Length - 1;
                    Assert.That(Exists("m_btnNoticeNext"), Is.EqualTo(!last), "最后一页隐藏下一步");
                    yield return CaptureSettled($"notice-b-step{page + 1}-{locale}");
                    if (last)
                        break;
                    Assert.That(Shown("m_textNoticeNext"), Is.EqualTo(G.R(drill.Next)));
                    yield return TapLoginControl(Find("m_btnNoticeNext"));
                }
                yield return TapLoginControl(Find("m_btnNoticeOrigin"));
                yield return WaitFor(() => Exists("m_textContent") && Shown("m_textContent") == G.R(51000218), "原公告");
                yield return WaitFor(() => PlayingAnimations().Length == 0, "弹窗展开", 3);
                Assert.That(Shown("m_textTitle"), Is.EqualTo(G.R(51000218)));
                yield return CaptureSettled("notice-b-origin-" + locale);
                yield return TapLoginControl(Find("m_btnClose"));
                yield return WaitFor(() => !Exists("m_textContent"), "回到内测公告");
                yield return TapLoginControl(Find("m_btnCloseNotice"));
                Assert.That(Exists("m_itemNoticeDrill"), Is.False);
                yield return CaptureSettled("notice-b-closed-" + locale);
                yield return TapLoginControl(Find("m_btnOpenLogin"));
                Assert.That(Exists("m_goAccountNode"), Is.True, "关闭公告后登录入口照常");
                yield return TapLoginControl(Find("m_btnCloseAccount"));
            }
        }
        finally
        {
            if (Exists("m_btnCloseNotice"))
                ClickButton(Find("m_btnCloseNotice").GetComponent<Button>());
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    [UnityTest]
    public IEnumerator LoginUnknownErrorUsesTheCurrentLanguage() => Run(LoginErrorSteps());

    private static IEnumerator LoginErrorSteps()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                GameModule.UIModule.ShowTipsUI(1007);
                string expected = locale == LocalAreaType.CN ? "未知登录错误" : "An unknown login error occurred.";
                yield return WaitFor(() => TipText() == expected, "登录异常提示 " + locale, 3);
                yield return WaitFor(() => TipText() == null, "提示消失", 4);
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    [UnityTest]
    public IEnumerator LoginOpensAndClosesAccountForm() => Run(LoginFormSteps());

    private static IEnumerator LoginFormSteps()
    {
        yield return LoadLogin();
        Assert.That(Exists("m_goAccountNode"), Is.False, "首次进入账号框收起");
        var debugger = DebuggerDriver.Instance;
        Assert.That(debugger, Is.Not.Null);
        Assert.That(debugger.WindowRect.width, Is.Positive);
        Assert.That(debugger.WindowRect.height, Is.Positive);
        Assert.That(debugger.WindowScale, Is.Positive);
        Assert.That(Exists("Guest_Group"), Is.False);
        Assert.That(Exists("m_btnSelectServer") || Exists("m_btnStartGame") || Exists("m_toggleUserPrivacy"), Is.False);
        yield return CaptureSettled("login-home");
        // 调试器用左上角为原点的 IMGUI 绘制，不参与 UGUI 射线。
        var icon = debugger.IconRect;
        var scale = debugger.WindowScale;
        var fps = new Rect(icon.x * scale, Screen.height - icon.yMax * scale, icon.width * scale, icon.height * scale);
        foreach (string name in new[] { "m_btnAgeTips", "m_textVersion" })
            Assert.That(LoginControlBounds(Find(name)).Overlaps(fps), Is.False, name + " 不能被 FPS 面板遮挡");
        yield return TapLoginControl(Find("m_btnOpenLogin"));
        foreach (string field in new[] { "m_inputAccount", "m_inputPassword" })
            Assert.That(string.IsNullOrEmpty(Find(field).GetComponent<InputField>().text), Is.True, "隔离表单应为空");
        yield return CaptureSettled("login-empty");
        yield return TapLoginControl(Find("m_btnCloseAccount"));
        Assert.That(Exists("m_goAccountNode"), Is.False);
        Assert.That(Exists("m_btnOpenLogin"), Is.True);
    }

    [UnityTest]
    public IEnumerator LoginFormSupportsFocusAndReopeningInEnglish() => Run(LoginFocusSteps());

    private static IEnumerator LoginFocusSteps()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                yield return TapLoginControl(Find("m_btnOpenLogin"));
                Assert.That(Find("m_textAccountTitle").GetComponent<Text>().text, Is.EqualTo(G.R(51000211)));
                foreach (var name in new[] { "m_inputAccount", "m_inputPassword", "m_btnCloseAccount", "m_btnLogin", "m_btnRegister" })
                {
                    var target = Find(name);
                    var point = LoginControlBounds(target).center;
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
                yield return TapLoginControl(Find("m_btnCloseAccount"));
                Assert.That(Exists("m_goAccountNode"), Is.False);
                Assert.That(Exists("m_btnOpenLogin"), Is.True);
            }
        }
        finally
        {
            if (Exists("m_btnCloseAccount"))
                ClickButton(Find("m_btnCloseAccount").GetComponent<Button>());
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
