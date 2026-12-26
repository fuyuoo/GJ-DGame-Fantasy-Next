using System;
using System.Collections;
using System.IO;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// 三档屏幕的落点、遮挡与背包（spec #266 验收第 1 行，票 #273）。场景相机和界面相机临时改画到目标分辨率的 RenderTexture，
/// 画布按纹理尺寸适配，再打开受控棋盘排版；不改 Game 视图分辨率、GameViewSizes 或项目设置。
/// 每档核对：棋盘整体在画面内、每格中心的最上层命中就是这一格、背包按钮完整且可命中；格缝松手合成到显示顺序靠前的一格；
/// 普通范围边界两侧一侧移动、一侧回源；贴着画面左缘的合成范围仍合成；拖到背包入包。取图直接读纹理。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    internal static readonly Vector2Int[] s_boardScreens = { new(1220, 2656), new(1080, 2400), new(1080, 1920) };

    [UnityTest]
    public IEnumerator BoardScreensKeepDropsUncoveredAndTheBagReachable() => Run(OnBoardScreens(BoardScreenSteps));

    /// <summary>
    /// 在 <see cref="s_boardScreens"/> 每一档屏幕上打开受控棋盘（<paramref name="arrange"/> 不传时是 BoardSnap 的），各跑一次 <paramref name="steps"/>。
    /// </summary>
    private static IEnumerator OnBoardScreens(Func<IMergeBoardSession, RenderTexture, IEnumerator> steps,
        Action<MergeRules, MergeRuleSources> arrange = null)
    {
        yield return LoadLogin();
        yield return OnEveryScreen("board-screen",
            target => OnPointerBoard(session => steps(session, target), arrange ?? ArrangeSnapBoard));
    }

    /// <summary>
    /// 依次在每档屏幕上（<paramref name="sizes"/> 不传时是 <see cref="s_boardScreens"/>）按 <see cref="OnScreen"/> 执行
    /// <paramref name="steps"/>，纹理名为 <c>{prefix}-{宽}x{高}</c>。
    /// </summary>
    internal static IEnumerator OnEveryScreen(string prefix, Func<RenderTexture, IEnumerator> steps, Action cleanup = null,
        Vector2Int[] sizes = null)
    {
        foreach (var size in sizes ?? s_boardScreens)
            yield return OnScreen(size, $"{prefix}-{size.x}x{size.y}", steps, cleanup);
    }

    /// <summary>
    /// 切屏幕的唯一入口：把此刻启用的全部相机改画到 <paramref name="size"/> 的 RenderTexture（名为 <paramref name="name"/>，
    /// 取图常用它作文件名），等一帧让画布按它适配，再执行 <paramref name="steps"/>。要先进登录页、后打开被测界面，界面才按这个尺寸排版。
    /// 结束时（含失败）先执行 <paramref name="cleanup"/>，再把相机还原到改之前的 <c>targetTexture</c>（已销毁的跳过）、释放纹理；
    /// <paramref name="cleanup"/> 抛异常也照样还原。
    /// </summary>
    internal static IEnumerator OnScreen(Vector2Int size, string name, Func<RenderTexture, IEnumerator> steps, Action cleanup = null)
    {
        var target = new RenderTexture(size.x, size.y, 24) { name = name };
        var entered = Camera.allCameras.Select(camera => (Camera: camera, Texture: camera.targetTexture)).ToArray();
        try
        {
            foreach (var (camera, _) in entered)
                camera.targetTexture = target;
            yield return null;
            yield return steps(target);
        }
        finally
        {
            try
            {
                cleanup?.Invoke();
            }
            finally
            {
                foreach (var (camera, texture) in entered)
                {
                    if (camera != null)
                        camera.targetTexture = texture;
                }
                target.Release();
                Object.Destroy(target);
            }
        }
    }

    /// <summary>步骤失败后，收尾的 cleanup 又抛异常：异常照样报出来，相机还原、纹理释放。</summary>
    [Test]
    public void OnScreenRestoresTheCamerasWhenCleanupFails()
    {
        var node = new GameObject(nameof(OnScreenRestoresTheCamerasWhenCleanupFails));
        try
        {
            var camera = node.AddComponent<Camera>();
            RenderTexture screen = null;

            IEnumerator Fails(RenderTexture target)
            {
                screen = target;
                target.Create();
                Assert.That(camera.targetTexture, Is.SameAs(target), "相机改画到纹理上");
                yield return null;
                throw new InvalidOperationException("故意失败");
            }

            AbandonOnThrow(Run(OnScreen(new Vector2Int(64, 64), "failing-cleanup", Fails,
                () => throw new InvalidOperationException("关窗失败"))));

            var error = Assert.Throws<InvalidOperationException>(DisposeAbandoned);
            Assert.That(error.Message, Is.EqualTo("关窗失败"));
            Assert.That(camera.targetTexture == null, Is.True, "相机还原");
            Assert.That(screen.IsCreated(), Is.False, "纹理已释放");
        }
        finally
        {
            Object.DestroyImmediate(node);
        }
    }

    private static IEnumerator BoardScreenSteps(IMergeBoardSession session, RenderTexture target)
    {
        string name = target.name;
        var viewport = new Rect(0, 0, target.width, target.height);
        var grid = Find("m_gridBoard");
        var camera = grid.GetComponentInParent<GraphicRaycaster>().eventCamera;
        Assert.That(new Vector2(camera.pixelWidth, camera.pixelHeight), Is.EqualTo(viewport.size), $"{name}：界面相机按目标分辨率出图");
        var config = BoardGestureConfigMgr.Instance.Config;
        float padding = config.TargetEdgePadding, ratio = config.TargetResponseRatio, extra = config.MergeExtraDistance;
        using var log = new CommitLog(session);
        int p = session.State.Cells[SNAP_S];
        int r = session.Rules.Pieces[p].MergeResultId;
        try
        {
            // 与 BoardSnap 相同的受控范围：普通范围半格 + 5，合成范围再加 30。
            config.TargetEdgePadding = 5;
            config.TargetResponseRatio = 1;
            config.MergeExtraDistance = 30;
            var cellRect = ((RectTransform)Find($"MergeCell{SNAP_S}").transform).rect;
            float half = cellRect.width / 2;
            Debug.Log($"[BoardScreens] {name} board={Find("m_rectBoard").transform.localScale.x:0.000} " +
                $"cell={ScreenSize(Find($"MergeCell{SNAP_S}"))} bag={ScreenRect(Find("m_btnBag"), camera)}");

            // 遮挡：棋盘和背包按钮整体在画面内；每格中心、背包按钮中心的最上层命中就是它自己。
            Assert.That(Contains(viewport, ScreenRect(grid, camera)), Is.True, $"{name}：棋盘 {ScreenRect(grid, camera)} 在画面内");
            int cells = session.State.Cells.Count;
            for (int cell = 0; cell < cells; cell++)
                Assert.That(RaycastTop(CellCenter(cell)).transform.IsChildOf(Find($"MergeCell{cell}").transform), Is.True,
                    $"{name}：第 {cell} 格中心没被别的界面盖住");
            var bag = Find("m_btnBag");
            Assert.That(Contains(viewport, ScreenRect(bag, camera)), Is.True, $"{name}：背包按钮完整");
            Assert.That(RaycastTop(ScreenCenter(bag)).transform.IsChildOf(bag.transform), Is.True, $"{name}：背包按钮可命中");
            yield return CaptureTarget(target, $"{name}-idle");

            // 左列格子外侧的普通范围边界两侧（棋盘左缘之外、画面之内）：一侧回源、一侧移动，再拖回。
            var outside = LocalPoint(SNAP_LEFT, new Vector2(-(half + 5.5f), 0));
            Assert.That(viewport.Contains(outside), Is.True, $"{name}：左列普通范围边界 {outside} 在画面内");
            yield return SnapRelease(SNAP_S, outside);
            Assert.That(log.Drags, Is.Empty, $"{name}：普通范围外回源");
            yield return SnapRelease(SNAP_S, LocalPoint(SNAP_LEFT, new Vector2(-(half + 4.5f), 0)));
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_LEFT)), $"{name}：普通范围边界内移动");
            yield return Drag(SNAP_LEFT, SNAP_S);

            // 格缝：拿起停在两枚同种棋子的格缝上、往靠前的一格偏半个局部单位，提示它；松手当帧合成到它。
            // 不取正中：棋盘缩放不为 1 时，正中两格的距离只差浮点误差（1080×1920 实测落到后一格），同距规则由 GameClientTests 和 BoardSnap 用例覆盖。
            var up2 = CellCenter(SNAP_UP2);
            var up = CellCenter(SNAP_UP);
            float unit = ScreenSize(Find($"MergeCell{SNAP_UP}")).y / cellRect.height;
            var seam = (up2 + up) / 2 + (up2 - up).normalized * unit * 0.5f;
            var pointer = ScreenPointer.Press(CellCenter(SNAP_S), Find($"MergeCell{SNAP_S}"));
            pointer.MoveTo(seam);
            Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_UP2 }), $"{name}：格缝提示靠前的一格");
            yield return CaptureTarget(target, $"{name}-seam-hover");
            pointer.Release();
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_UP2)), $"{name}：格缝松手合成");
            yield return CaptureTarget(target, $"{name}-seam-merged");
            // 选框四角是同样的纯青色，只数格子中间六成（#271 见过的占位块在棋子上）。
            var merged = ScreenRect(Find($"MergeCell{SNAP_UP2}"), camera);
            var inner = new Rect(merged.x + merged.width * 0.2f, merged.y + merged.height * 0.2f, merged.width * 0.6f, merged.height * 0.6f);
            Debug.Log($"[BoardScreens] {name} 合成落地帧青色像素 {CyanPixels(target, inner)}");
            yield return WaitForIdle();

            // 贴边合成：左列格子的合成范围伸到画面左缘之外时，指针贴着画面左缘（取 1 像素）仍合成；记下指针离格心的局部距离。
            yield return PutPiece(session, SNAP_S, p);
            yield return PutPiece(session, SNAP_LEFT, p);
            var edge = LocalPoint(SNAP_LEFT, new Vector2(-(half + 5 + 30) + 1, 0));
            var atEdge = new Vector2(Mathf.Max(edge.x, 1), edge.y);
            Assert.That(viewport.Contains(atEdge), Is.True, $"{name}：贴边指针 {atEdge} 在画面内");
            var leftRect = (RectTransform)Find($"MergeCell{SNAP_LEFT}").transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(leftRect, atEdge, camera, out var local);
            Debug.Log($"[BoardScreens] {name} 贴边指针离左列格心 {local.x - leftRect.rect.center.x:0.0} 局部单位");
            pointer = ScreenPointer.Press(CellCenter(SNAP_S), Find($"MergeCell{SNAP_S}"));
            pointer.MoveTo(atEdge);
            Assert.That(MergeHints(), Is.EqualTo(new[] { SNAP_LEFT }), $"{name}：贴边提示左列格子");
            pointer.Release();
            Assert.That(log.Drags.Last(), Is.EqualTo((SNAP_S, SNAP_LEFT)), $"{name}：贴边松手合成");
            Assert.That(session.State.Cells[SNAP_LEFT], Is.EqualTo(r));
            yield return WaitForIdle();

            // 背包：合成结果拖到背包入包。
            int stored = session.State.Backpack.Count;
            yield return DragToBag(SNAP_LEFT);
            Assert.That(session.State.Backpack.Count, Is.EqualTo(stored + 1), $"{name}：拖到背包入包");
            Assert.That(session.State.Cells[SNAP_LEFT], Is.Zero);
            yield return WaitForIdle();
            AssertBoard(session.State);
            yield return CaptureTarget(target, $"{name}-after");
        }
        finally
        {
            config.TargetEdgePadding = padding;
            config.TargetResponseRatio = ratio;
            config.MergeExtraDistance = extra;
        }
    }

    private static bool Contains(Rect outer, Rect inner) => outer.Contains(inner.min) && outer.Contains(inner.max);

    /// <summary>节点矩形在屏幕（相机像素）上的范围。</summary>
    internal static Rect ScreenRect(GameObject node, Camera camera)
    {
        var corners = new Vector3[4];
        ((RectTransform)node.transform).GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    /// <summary>
    /// 等本帧画完，把 <paramref name="target"/> 存进截图目录（与 <see cref="Capture"/> 同目录、同条件）；目录不存在时也照样等同样的帧。
    /// </summary>
    internal static IEnumerator CaptureTarget(RenderTexture target, string name)
    {
        const string directory = "Library/DGame.MergeBoard.Screenshots";
        yield return new WaitForEndOfFrame();
        if (Directory.Exists(directory))
        {
            var image = ReadTarget(target);
            File.WriteAllBytes($"{directory}/{name}.png", image.EncodeToPNG());
            AssertPainted(image, name);
            Object.Destroy(image);
        }
        yield return null;
    }

    /// <summary>画面不是单一颜色：相机没有画到目标纹理上时，读回来是一整张黑图。</summary>
    internal static void AssertPainted(Texture2D image, string what)
    {
        var pixels = image.GetPixels32();
        var first = pixels[0];
        Assert.That(pixels.Any(pixel => pixel.r != first.r || pixel.g != first.g || pixel.b != first.b), Is.True,
            $"{what}：整张图只有一种颜色 {first}，没有画面");
    }

    internal static Texture2D ReadTarget(RenderTexture target)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        image.Apply();
        RenderTexture.active = previous;
        return image;
    }

    /// <summary>纹理在 <paramref name="area"/> 内近乎纯青（Editor 异步编译着色器时的占位色）的像素数。</summary>
    private static int CyanPixels(RenderTexture target, Rect area)
    {
        var image = ReadTarget(target);
        var clipped = Rect.MinMaxRect(Mathf.Max(0, area.xMin), Mathf.Max(0, area.yMin),
            Mathf.Min(target.width, area.xMax), Mathf.Min(target.height, area.yMax));
        var pixels = image.GetPixels32();
        int count = 0;
        for (int y = (int)clipped.yMin; y < (int)clipped.yMax; y++)
        for (int x = (int)clipped.xMin; x < (int)clipped.xMax; x++)
        {
            var pixel = pixels[y * target.width + x];
            // 占位色是 (0, 255, 255)；选框的亮蓝不够纯，按近乎纯青计数。
            if (pixel.r <= 10 && pixel.g >= 248 && pixel.b >= 248)
                count++;
        }
        Object.Destroy(image);
        return count;
    }
}
