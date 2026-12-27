using System.Collections;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameModule = GameLogic.GameModule;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>窗口的层级变化（spec #708 窗口显隐，票 #712），用不带内容、不挡点击的受控窗口驱动真实的窗口栈。</summary>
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
