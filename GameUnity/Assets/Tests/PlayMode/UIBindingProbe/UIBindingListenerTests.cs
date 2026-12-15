using System;
using System.Collections;
using System.Collections.Generic;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// 绑定生成的监听规则（spec #318「进度只读」）：用已编译的最小控件 SliderBindingProbe 驱动公开行为，
/// 计数只来自生成绑定调用的测试分部，不另挂监听。
/// </summary>
public sealed class UIBindingListenerTests
{
    private const string PROBE = "Assets/Tests/PlayMode/UIBindingProbe/SliderBindingProbe.prefab";

    /// <summary>
    /// 只读滑条只由代码设值、不回调；交互滑条、按钮、开关每次实际变化回调一次，同值不回调，隐藏再显示、销毁后重开都不重复。
    /// </summary>
    [UnityTest]
    public IEnumerator ReadOnlySliderIsSetByCodeAndInteractiveControlsCallBackOnce()
    {
        var prefab = LoadCheckedProbe();
        yield return OfflineMergeBoardTests.LoadLogin();
        var parent = GameModule.UIModule.GetWindow<MainLoginUI>();

        var probe = Create(prefab, parent);
        try
        {
            probe.ShowSlider.value = 0.5f;
            Assert.That(probe.ShowSlider.value, Is.EqualTo(0.5f), "只读滑条由代码设值");
            // 只读滑条没有回调声明由编译（private partial 必须有实现）和开头 LoadCheckedProbe 的 CheckBindings 保证；这里只能证明它没被接到别的回调上。
            Assert.That((probe.DragChanges, probe.Clicks, probe.ToggleChanges), Is.EqualTo((0, 0, 0)), "只读滑条改值不触发任何控件的回调");

            probe.DragSlider.value = 0.5f;
            Assert.That(probe.DragChanges, Is.EqualTo(1), "交互滑条改值回调一次");
            probe.DragSlider.value = 0.5f;
            Assert.That(probe.DragChanges, Is.EqualTo(1), "同值不回调");
            probe.Button.onClick.Invoke();
            Assert.That(probe.Clicks, Is.EqualTo(1), "按钮点击回调一次");
            probe.Toggle.isOn = !probe.Toggle.isOn;
            Assert.That(probe.ToggleChanges, Is.EqualTo(1), "开关切换回调一次");

            probe.Show(false);
            yield return null;
            probe.Show(true);
            probe.DragSlider.value = 0.25f;
            Assert.That(probe.DragChanges, Is.EqualTo(2), "隐藏再显示后改值仍只回调一次");
        }
        finally
        {
            probe.Destroy();
        }
        yield return null;

        var reopened = Create(prefab, parent);
        try
        {
            reopened.DragSlider.value = 0.5f;
            Assert.That(reopened.DragChanges, Is.EqualTo(1), "销毁后重开，新控件改值回调一次");
        }
        finally
        {
            reopened.Destroy();
        }
    }

    /// <summary>先确认已编译的生成文件就是生成器当次输出，再取测试控件 Prefab；离开 Editor 时忽略本用例。</summary>
    private static GameObject LoadCheckedProbe()
    {
#if UNITY_EDITOR
        var check = Type.GetType("DGame.UIScriptGenerator, Assembly-CSharp-Editor", true).GetMethod("CheckBindings", new[] { typeof(string) });
        var issues = (IReadOnlyList<string>)check.Invoke(null, new object[] { PROBE });
        Assert.That(issues, Is.Empty, "已编译的生成文件就是生成器当次输出：\n" + string.Join("\n", issues));
        return UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(PROBE);
#else
        throw new IgnoreException("测试控件 Prefab 只在 Editor 里加载");
#endif
    }

    private static SliderBindingProbe Create(GameObject prefab, UIBase parent)
    {
        var probe = new SliderBindingProbe();
        Assert.That(probe.CreateByPrefab(parent, prefab, null), Is.True, "创建测试控件");
        return probe;
    }
}
