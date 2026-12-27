using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameModule = GameLogic.GameModule;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>窗口的显隐与层级变化（spec #708 窗口显隐，票 #712），用不带内容、不挡点击的受控窗口驱动真实的窗口栈。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>只有一块空画布的窗口。</summary>
    private abstract class ProbeWindow : UIWindow
    {
        protected override bool NeedTweenPop => false;

        protected override ModelType GetModelType() => ModelType.NoneType;

        protected override UniTask<GameObject> LoadWindowRoot(string location, bool isAsync)
        {
            var root = new GameObject(location, typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(UIModule.UICanvas, false);
            return UniTask.FromResult(root);
        }
    }

    private sealed class LowerProbeWindow : ProbeWindow
    {
    }

    private sealed class CoverProbeWindow : ProbeWindow
    {
        public override bool FullScreen => true;
    }

    /// <summary>按先后记下收到的回调。</summary>
    private class ToldProbeWindow : ProbeWindow
    {
        public readonly List<string> Told = new();

        protected override void OnVisible() => Told.Add("显示");
        protected override void OnHidden() => Told.Add("隐藏");
        protected override void OnSortingOrderChange() => Told.Add("层级");
    }

    /// <summary>在最底层，全屏窗口开着时也能创建在它下面。</summary>
    private sealed class BottomToldProbeWindow : ToldProbeWindow
    {
        protected override UILayer windowLayer => UILayer.Bottom;
    }

    /// <summary>
    /// 首次显示不回调显隐；被全屏窗口盖住、重新露出各回调一次。盖着时层级变了先记着，露出时补一次，没变就不补。
    /// Hide() 后再打开也各回调一次。盖着时关掉窗口，关闭途中和之后都没有回调。创建时已被盖住的先隐藏，露出时显示。
    /// </summary>
    [UnityTest]
    public IEnumerator WindowTellsWhenItIsCoveredAndShownAgain() => Run(WindowTellsSteps());

    private static IEnumerator WindowTellsSteps()
    {
        yield return LoadLogin();
        var ui = GameModule.UIModule;
        try
        {
            ui.ShowWindow<LowerProbeWindow>();
            ui.ShowWindow<ToldProbeWindow>();
            var window = (ToldProbeWindow)ui.GetWindow<ToldProbeWindow>();
            Assert.That(window.IsVisible, Is.True, "窗口已显示");
            Assert.That(window.Told, Is.EqualTo(new[] { "层级" }), "首次显示只有第一次排序");

            window.Told.Clear();
            ui.ShowWindow<CoverProbeWindow>();
            Assert.That(window.IsVisible, Is.False, "被全屏窗口盖住");
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏" }), "盖住");
            yield return null;
            int covered = window.SortingOrder;
            ui.CloseWindow<LowerProbeWindow>();
            Assert.That(window.SortingOrder, Is.LessThan(covered), "盖着时层级下降");
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏" }), "盖着时层级变化先记着");
            ui.CloseWindow<CoverProbeWindow>();
            Assert.That(window.IsVisible, Is.True, "重新露出");
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏", "层级", "显示" }), "露出时补一次层级变化");

            window.Told.Clear();
            ui.ShowWindow<CoverProbeWindow>();
            ui.CloseWindow<CoverProbeWindow>();
            yield return null;
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏", "显示" }), "盖着时层级没变就不补");

            window.Told.Clear();
            window.Hide();
            Assert.That(window.IsVisible, Is.False, "Hide() 后不可见");
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏" }), "Hide()");
            ui.ShowWindow<ToldProbeWindow>();
            Assert.That(ui.GetWindow<ToldProbeWindow>(), Is.SameAs(window), "再打开复用同一个窗口");
            Assert.That(window.IsVisible, Is.True, "再打开后可见");
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏", "显示" }), "Hide() 后再打开");

            window.Told.Clear();
            ui.ShowWindow<CoverProbeWindow>();
            ui.CloseWindow<ToldProbeWindow>();
            ui.CloseWindow<CoverProbeWindow>();
            yield return null;
            Assert.That(window.Told, Is.EqualTo(new[] { "隐藏" }), "盖着时关掉，没有多出回调");

            ui.ShowWindow<CoverProbeWindow>();
            ui.ShowWindow<BottomToldProbeWindow>();
            var bottom = (BottomToldProbeWindow)ui.GetWindow<BottomToldProbeWindow>();
            Assert.That(bottom.IsVisible, Is.False, "创建时已被盖住");
            Assert.That(bottom.Told, Is.EqualTo(new[] { "隐藏" }), "创建时已被盖住，先隐藏");
            ui.CloseWindow<CoverProbeWindow>();
            Assert.That(bottom.IsVisible, Is.True, "第一次露出");
            Assert.That(bottom.Told, Is.EqualTo(new[] { "隐藏", "显示" }), "第一次露出时显示");
        }
        finally
        {
            ui.CloseWindow<CoverProbeWindow>();
            ui.CloseWindow<BottomToldProbeWindow>();
            ui.CloseWindow<ToldProbeWindow>();
            ui.CloseWindow<LowerProbeWindow>();
        }
    }

    /// <summary>商城下面开着的普通窗口关掉后，商城层级下降，顶栏跟着，仍是商城加 1。</summary>
    [UnityTest]
    public IEnumerator TopBarFollowsTheShopOrder() =>
        Run(OnStaminaBoard(shop => StaminaShop(shop, 1), 0, TopBarFollowsTheShopOrderSteps));

    private static IEnumerator TopBarFollowsTheShopOrderSteps(IMergeBoardSession session, int emitter)
    {
        var topBar = Find("m_canvasTopBar").GetComponent<Canvas>();
        GameModule.UIModule.ShowWindow<LowerProbeWindow>();
        try
        {
            yield return OpenShop("m_btnShop");
            var shop = Find(nameof(MergeShopUI)).GetComponent<Canvas>();
            int opened = shop.sortingOrder;
            Assert.That(topBar.sortingOrder, Is.EqualTo(opened + 1), "打开商城后");

            GameModule.UIModule.CloseWindow<LowerProbeWindow>();
            yield return null;
            Assert.That(shop.sortingOrder, Is.LessThan(opened), "下面的窗口关掉后商城层级下降");
            Assert.That(topBar.sortingOrder, Is.EqualTo(shop.sortingOrder + 1), "关掉下面的窗口后");
            Assert.That(topBar.overrideSorting, Is.True, "顶栏仍单独排序");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<LowerProbeWindow>();
        }
        yield return CloseShop();
        Assert.That(topBar.overrideSorting, Is.False, "商城关闭后顶栏随棋盘页排序");
    }
}
