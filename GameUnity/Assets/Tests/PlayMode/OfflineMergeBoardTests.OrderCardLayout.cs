using System;
using System.Collections;
using System.IO;
using System.Linq;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 订单卡的布局（#502，设计稿 <c>Night_Music_Merge_ResourceBar_new.psd</c>）：托盘、竖排奖励条、交付按钮的位置与稿一致，
/// 各种屏幕上角色、奖励条和交付按钮都完整，滑到末单时末单的奖励条不被订单栏右缘裁切。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    private const float PSD_TOLERANCE = 4f;

    /// <summary>
    /// 1080×2400 首日订单栏：首单托盘、第 1 条奖励条、日程日心形条（第 2 条）和交付按钮的屏幕矩形换算到画布坐标，
    /// 与稿的 PSD 坐标相差不超过 4 px，托盘步距 373±4；再滑到末单，末单奖励条完整在订单栏视口内。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderCardLayoutMatchesTheDraft() => Run(OrderCardScreenSteps(new Vector2Int(1080, 2400), true));

    /// <summary>1220×2656 与 1080×1920：首单的角色头部、奖励条、交付按钮完整在订单栏内，并取图。</summary>
    [UnityTest]
    public IEnumerator OrderCardFitsTheOtherScreens() => Run(OrderCardScreenSteps(new Vector2Int(1220, 2656), false));

    [UnityTest]
    public IEnumerator OrderCardFitsTheShortScreen() => Run(OrderCardScreenSteps(new Vector2Int(1080, 1920), false));

    private static IEnumerator OrderCardScreenSteps(Vector2Int size, bool measure)
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"order-card-{Guid.NewGuid():N}");
        string name = $"order-card-{size.x}x{size.y}";
        var target = new RenderTexture(size.x, size.y, 24) { name = name };
        var cameras = Camera.allCameras;
        try
        {
            foreach (var camera in cameras)
                camera.targetTexture = target;
            yield return null;
            // 正式订单与日程，只清出 4 个空格给摆需求棋子用。
            var production = new OfflineMergeBoardSession(slot).Rules;
            var tables = ControlledTables(production, "order-card-layout");
            var emptied = Enumerable.Range(0, production.InitialBoard.Count)
                .Where(index => production.InitialBoard[index].State == CellState.NormalMask).Take(4).ToArray();
            tables.InitialCells = production.InitialBoard.Select((cell, index) => emptied.Contains(index)
                ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards) : cell).ToArray();
            tables.Schedules = production.Schedules.Values.ToArray();
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, MergeRules.FromTables(tables));
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();

            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            var screen = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
            Assert.That(new Vector2(screen.pixelWidth, screen.pixelHeight), Is.EqualTo(new Vector2(size.x, size.y)), $"{name}：界面相机按目标分辨率出图");
            var orderIds = session.Rules.Days[0].OrderIds;
            // 稿里订单栏左边有临时奖励仓入口（首单 x=453）：往仓里放一颗棋子，入口出现，订单让到稿里的位置。
            Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(session.Rules.Orders[orderIds[1]].Requirements[0].PieceId), out var stored) &&
                stored == MergeRejection.None, Is.True, "GM 往临时奖励仓放一枚棋子");
            yield return WaitForPresentation(session);
            yield return WaitFor(() => Exists("MergeRewardDepot"), "临时奖励仓入口出现");
            yield return WaitForIdle();
            yield return WaitForPlacement();
            var cards = OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).ToArray();
            Assert.That(cards, Has.Length.EqualTo(orderIds.Count));

            // 首单摆齐需求：出现交付按钮，等它跳回原位再量。
            yield return CaptureSettled($"{name}-undeliverable", target: target);
            PutOrderPieces(session, session.Rules.Orders[orderIds[0]]);
            yield return WaitForPresentation(session);
            yield return WaitForPlacement();
            var first = cards[0].gameObject;
            var deliver = Find(first, "m_btnDeliver");
            yield return WaitFor(() => deliver.activeInHierarchy, "首单可交付，交付按钮出现");
            scroll.horizontalNormalizedPosition = 0;
            yield return WaitFor(() => !DOTween.IsTweening(Find(first, "m_rectCard").transform) &&
                Mathf.Abs(deliver.transform.localScale.y - 1f) < 0.0005f, "订单卡抖动结束、交付按钮跳回原位");

            var viewport = ScreenRect(scroll.viewport.gameObject, screen);
            var tray = ScreenRect(Find(first, "Tray"), screen);
            var coinBar = ScreenRect(Find(first, "m_itemReward0"), screen);
            var heartBar = ScreenRect(Find(first, "m_goOrderHeartReward"), screen);
            var button = ScreenRect(deliver, screen);
            var slots = OrderSlots(first, "m_itemRequirement");
            var check = ScreenRect(Find(slots.Last(), "m_goCheck"), screen);
            var role = CardRole(first);
            Assert.That(role, Is.Not.Null, "首单显示角色");
            Debug.Log($"[OrderCardLayout] {name} tray={PsdText(tray, size)} coin={PsdText(coinBar, size)} heart={PsdText(heartBar, size)} " +
                $"check={PsdText(check, size)} slots={slots.Length} deliver={PsdText(button, size)} viewport={RectText(viewport)}");

            if (measure)
            {
                AssertPsd("首单托盘", tray, size, 453, 627, 341, 97);
                AssertPsd("首单第 1 条奖励条", coinBar, size, 678, 459, 133, 53);
                AssertPsd("首单第 2 条奖励条（日程日心形）", heartBar, size, 678, 513, 133, 53);
                AssertPsd("首单交付按钮", button, size, 533, 650, 180, 83);
                if (slots.Length == 2)
                    AssertPsd("首单右侧需求小勾", check, size, 701, 641, 60, 54);
                var second = ScreenRect(Find(cards[1].gameObject, "Tray"), screen);
                AssertPsd("次单托盘", second, size, 826, 627, 341, 97);
                Assert.That(second.xMin - tray.xMin, Is.EqualTo(373f).Within(PSD_TOLERANCE), "托盘步距");
            }

            // 角色头部（骨骼包围盒顶）、奖励条、交付按钮都在订单栏视口内，没有被裁切。
            var head = RoleTop(role, screen);
            Assert.That(head, Is.LessThanOrEqualTo(viewport.yMax), $"{name}：角色头部 {head} 在订单栏上沿 {viewport.yMax} 之内");
            Assert.That(button.yMin, Is.GreaterThanOrEqualTo(viewport.yMin - 0.5f),$"{name}：交付按钮不被订单栏下沿裁切");
            Assert.That(heartBar.xMax, Is.LessThanOrEqualTo(viewport.xMax), $"{name}：奖励条不被订单栏右缘裁切");
            yield return CaptureSettled($"{name}-deliverable", target: target);

            // 滑到末单：末单托盘加伸出的奖励条完整在视口内。
            scroll.horizontalNormalizedPosition = 1;
            yield return null;
            var last = cards.Last().gameObject;
            yield return WaitFor(() => CardRole(last) != null, "滑入视口的末单显示角色");
            yield return WaitForPlacement();
            var lastTray = ScreenRect(Find(last, "Tray"), screen);
            var lastBar = ScreenRect(Find(last, "m_itemReward0"), screen);
            Assert.That(lastBar.xMax, Is.LessThanOrEqualTo(viewport.xMax), $"{name}：末单奖励条 {RectText(lastBar)} 不被订单栏右缘 {viewport.xMax} 裁切");
            Assert.That(lastBar.xMax, Is.GreaterThan(lastTray.xMax), "奖励条伸出托盘右缘");
            yield return CaptureSettled($"{name}-last", target: target);
        }
        finally
        {
            foreach (var camera in cameras.Where(camera => camera != null))
                camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 需求项状态（#503）：受控订单 Big 要 A×2 和 B×1。刚开局两项都没有小勾；只放 B 后只有 B 右下显示小勾；
    /// 再放够 A 后两项都有小勾、交付按钮出现。每个状态在 1080×2400 取一张图，与稿的状态说明图对照。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRequirementsShowTheCheckWhenEnough() =>
        Run(AtScreenSize(new Vector2Int(1080, 2400), target =>
            OnOrderRulesBoard((session, config) => OrderRequirementsShowTheCheckWhenEnoughSteps(session, config.Big, target))));

    private static IEnumerator OrderRequirementsShowTheCheckWhenEnoughSteps(IMergeBoardSession session, MergeOrder big, RenderTexture target)
    {
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        var card = Find("MergeOrder0");
        var slots = OrderSlots(card, "m_itemRequirement");
        Assert.That(slots, Has.Length.EqualTo(2));
        bool[] Checks() => slots.Select(slot => Find(slot, "m_goCheck").activeSelf).ToArray();
        Assert.That(Checks(), Is.EqualTo(new[] { false, false }), "刚开局两项都没有小勾");
        yield return CaptureSettled("order-state-1-unmet", target: target);

        PutOrderPieces(session, new MergeOrder(big.Id, new[] { big.Requirements[1] }, big.Rewards));
        yield return WaitForPresentation(session);
        yield return WaitFor(() => Checks().SequenceEqual(new[] { false, true }), "只放够第二项，只有它显示小勾");
        // 稿里右侧需求的小勾在 (701,641) 60×54，托盘左缘 453：这里的订单不在稿的位置，按相对托盘的偏移比。
        var screen = Find("m_gridBoard").GetComponentInParent<GraphicRaycaster>().eventCamera;
        var tray = Psd(ScreenRect(Find(card, "Tray"), screen), new Vector2Int(1080, 2400));
        var check = Psd(ScreenRect(Find(slots[1], "m_goCheck"), screen), new Vector2Int(1080, 2400));
        Assert.That(check.x - tray.x,Is.EqualTo(701f - 453f).Within(PSD_TOLERANCE), $"小勾相对托盘左缘 {check} {tray}");
        Assert.That(check.y - tray.y, Is.EqualTo(641f - 627f).Within(PSD_TOLERANCE), "小勾上缘相对托盘上缘");
        Assert.That(check.z, Is.EqualTo(60f).Within(PSD_TOLERANCE), "小勾宽");
        Assert.That(check.w, Is.EqualTo(54f).Within(PSD_TOLERANCE), "小勾高");
        yield return CaptureSettled("order-state-2-partial", target: target);

        PutOrderPieces(session, new MergeOrder(big.Id, new[] { big.Requirements[0] }, big.Rewards));
        yield return WaitForPresentation(session);
        yield return WaitFor(() => Checks().SequenceEqual(new[] { true, true }), "两项都放够，两项都显示小勾");
        var deliver = Find(card, "m_btnDeliver");
        yield return WaitFor(() => deliver.activeInHierarchy && Mathf.Abs(deliver.transform.localScale.y - 1f) < 0.0005f, "交付按钮出现并跳回原位");
        yield return CaptureSettled("order-state-3-deliverable", target: target);
    }

    /// <summary>需求还缺且在售时同一位置显示购物车（#503），在 1080×2400 取图与稿的状态说明图对照。</summary>
    [UnityTest]
    public IEnumerator OrderRequirementShowsTheCartInTheDraftPlace() =>
        Run(AtScreenSize(new Vector2Int(1080, 2400), target =>
            OnOrderShelfBoard((session, piece) => OrderCartSteps(session, piece, target))));

    private static IEnumerator OrderCartSteps(IMergeBoardSession session, int piece, RenderTexture target)
    {
        yield return WaitForIcons(session);
        Assert.That(ShopBadgeShown(session, piece), Is.True, "在售且未够时显示购物车");
        yield return CaptureSettled("order-state-4-shop", target: target);
    }

    /// <summary>登录场景加载后、打开棋盘页之前，让相机画到固定分辨率的纹理上，再执行 <paramref name="body"/>（它自己打开棋盘页），结束时还原。</summary>
    private static IEnumerator AtScreenSize(Vector2Int size, Func<RenderTexture, IEnumerator> body)
    {
        yield return LoadLogin();
        var target = new RenderTexture(size.x, size.y, 24) { name = $"screen-{size.x}x{size.y}" };
        var cameras = Camera.allCameras;
        try
        {
            foreach (var camera in cameras)
                camera.targetTexture = target;
            yield return null;
            yield return body(target);
        }
        finally
        {
            foreach (var camera in cameras.Where(camera => camera != null))
                camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.Destroy(target);
        }
    }

    /// <summary>角色骨骼图形的屏幕包围盒上沿（相机像素）。</summary>
    private static float RoleTop(Spine.Unity.SkeletonGraphic role, Camera camera)
    {
        var bounds = new Bounds();
        Assert.That(role.GetMeshBoundsSingleRenderer(ref bounds) || role.GetMeshBoundsMultipleRenderers(ref bounds), Is.True, "角色有网格");
        var top = role.transform.TransformPoint(new Vector3(bounds.center.x, bounds.max.y, 0));
        return RectTransformUtility.WorldToScreenPoint(camera, top).y;
    }

    private static Vector4 Psd(Rect rect, Vector2Int size) => new(rect.xMin, size.y - rect.yMax, rect.width, rect.height);

    private static string PsdText(Rect rect, Vector2Int size)
    {
        var psd = Psd(rect, size);
        return $"({psd.x:0.#},{psd.y:0.#}) {psd.z:0.#}×{psd.w:0.#}";
    }

    /// <summary>屏幕矩形换算成 1080×2400 画布坐标（左上原点）后与 PSD 左上角、尺寸相差不超过 <see cref="PSD_TOLERANCE"/>。</summary>
    private static void AssertPsd(string what, Rect actual, Vector2Int size, float x, float y, float width, float height)
    {
        var psd = Psd(actual, size);
        Assert.That(psd.x, Is.EqualTo(x).Within(PSD_TOLERANCE), $"{what}左缘 {PsdText(actual, size)}");
        Assert.That(psd.y, Is.EqualTo(y).Within(PSD_TOLERANCE), $"{what}上缘 {PsdText(actual, size)}");
        Assert.That(psd.z, Is.EqualTo(width).Within(PSD_TOLERANCE), $"{what}宽 {PsdText(actual, size)}");
        Assert.That(psd.w, Is.EqualTo(height).Within(PSD_TOLERANCE), $"{what}高 {PsdText(actual, size)}");
    }
}
