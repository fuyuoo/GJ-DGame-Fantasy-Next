using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>通用提示的底条（spec #692「提示」，票 #694）。</summary>
public sealed partial class OfflineMergeBoardTests
{
    // 底图整图高 132，上下各 24 是投影和透明边，看得见的在 24～108。
    private const float TIP_BAR_HEIGHT = 132, TIP_BAR_SHADOW = 24;

    /// <summary>
    /// 中英文各四句，覆盖一、二、三行：文字全部显示，文字框在底条看得见的部分里；提示显示时点得到它下面的棋盘格。每句各取一张图。
    /// </summary>
    [UnityTest]
    public IEnumerator TipBarHoldsEveryLine() => Run(OnPointerBoard(TipBarSteps));

    private static IEnumerator TipBarSteps(IMergeBoardSession session)
    {
        var language = GameModule.LocalizationModule.CurrentLanguage;
        // 显示得够久，取图和断言都落在提示显示期间；下一句直接替换上一句。
        using var duration = new TipsUITests.TipDurationScope(10000, 0, 10000);
        try
        {
            var lines = new HashSet<int>();
            var failures = new List<string>();
            foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                foreach (int id in new[] { 51000020, 51000472, 51000445, 51000447 })
                {
                    string what = $"{locale} {id}";
                    GameModule.UIModule.ShowTipsUI(G.R(id));
                    yield return WaitFor(() => TipText() == G.R(id), $"{what}：显示提示", 3);
                    yield return Frames(2);
                    lines.Add(MeasureTipBar(what, failures));
                    AssertCellUnderTip(session, what);
                    yield return CaptureSettled($"tip-bar-{locale}-{id}");
                }
            }
            Assert.That(failures, Is.Empty, "文字全部显示，文字框在底条看得见的部分里");
            Assert.That(lines, Is.SupersetOf(new[] { 1, 2, 3 }), "一、二、三行都验到了");
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
            GameModule.UIModule.CloseWindow<TipsUI>();
        }
    }

    /// <summary>量正在显示的提示，返回它有几行；文字被截掉或文字框伸出底条看得见的部分，记进 <paramref name="failures"/>。</summary>
    private static int MeasureTipBar(string what, List<string> failures)
    {
        var text = Find("m_textTipsContent").GetComponent<Text>();
        var bar = text.GetComponentInParent<Image>();
        var box = bar.rectTransform.rect;
        // 九宫画法的投影边不随高度变，整图拉伸时按比例变。
        float shadow = bar.type == Image.Type.Sliced
            ? TIP_BAR_SHADOW / (bar.pixelsPerUnit * bar.pixelsPerUnitMultiplier)
            : TIP_BAR_SHADOW * box.height / TIP_BAR_HEIGHT;
        var content = RectTransformUtility.CalculateRelativeRectTransformBounds(bar.transform, text.transform);
        int lines = text.cachedTextGenerator.lineCount;
        string measured = $"{what} 行数={lines} 底条高={box.height:0.0} 投影边={shadow:0.0} 文字高={text.preferredHeight:0.0} " +
                          $"文字框={content.min.y:0.0}～{content.max.y:0.0}";
        Debug.Log($"[TipBar] {measured}");
        if (text.preferredHeight > text.rectTransform.rect.height + 1e-3f || content.max.y > box.yMax - shadow + 1e-3f ||
            content.min.y < box.yMin + shadow - 1e-3f)
            failures.Add(measured);
        return lines;
    }

    /// <summary>提示显示时，最上层命中的是它下面的棋盘格。</summary>
    private static void AssertCellUnderTip(IMergeBoardSession session, string what)
    {
        var bar = Find("m_textTipsContent").GetComponentInParent<Image>();
        var tip = ScreenRect(bar.gameObject, bar.GetComponentInParent<GraphicRaycaster>().eventCamera);
        var grid = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
        var (cell, covered) = Enumerable.Range(0, session.State.Cells.Count)
            .Select(index => (Cell: index, Rect: ScreenRect(Find($"MergeCell{index}"), grid)))
            .First(item => item.Rect.Overlaps(tip));
        var point = new Vector2(covered.center.x, (Mathf.Max(covered.yMin, tip.yMin) + Mathf.Min(covered.yMax, tip.yMax)) / 2);
        Assert.That(RaycastTop(point).transform.IsChildOf(Find($"MergeCell{cell}").transform), Is.True, $"{what}：点得到提示下面的第 {cell} 格");
    }
}
