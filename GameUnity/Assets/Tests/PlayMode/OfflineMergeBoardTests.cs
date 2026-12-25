using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DG.Tweening;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed partial class OfflineMergeBoardTests
{
    internal static readonly FieldInfo s_sessionField =
        typeof(GameModule).GetField("s_offlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic); // redline-ok: 反射只用于注入离线棋盘会话，不用于断言
    internal static readonly Type s_sessionType =
        typeof(IMergeBoardSession).Assembly.GetType("GameLogic.OfflineMergeBoardSession", true);
    // 截图与取样报告的输出目录：存在时才写，作为验收附件。
    internal const string SCREENSHOT_DIRECTORY ="Library/DGame.MergeBoard.Screenshots";

    /// <summary>断言用到的文本表 ID。界面逻辑里的同名常量是私有的，测试程序集看不到。</summary>
    internal static class Texts
    {
        public const int Skip = 51000006;
        public const int Pop = 51000007;
        public const int Bubble = 51000015;
        public const int Free = 51000016;
        public const int Get = 51000017;
        public const int Charging = 51000018;
        public const int NoDiamond = 51000020;
        public const int StaminaRecovery = 51000046;
        public const int StaminaCap = 51000045;
        public const int UndoSell = 51000022;
        public const int CannotStore = 51000027;
        public const int Restored = 51000035;
        public const int RestoredReplay = 51000036;
        public const int GmSaveOtherVersion = 51000440;
        public const int GmSaveUnreadable = 51000441;
        public const int GmSaveConfirmSeparate = 51000442;
        public const int GmSaveSeparate = 51000443;
        public const int Saved = 51000038;
        public const int SaveFailed = 51000039;
        public const int Cleared = 51000040;
        public const int ClearFailed = 51000041;
        public const int Save = 51000008;
        public const int Clear = 51000009;
        public const int ConfirmClear = 51000010;
        public const int Cancel = 51000244;
        public const int WrongAccount = 51000400;
        public const int LoginExpired = 51000235;
        public const int LoginTimeout = 51000402;
        public const int DayDone = 51000042;
    }

    /// <summary>GM 存档目录里某套规则（玩法版本）的槽位文件。</summary>
    internal static string GmSlot(string saveDirectory, MergeRules rules) => OfflineMergeBoardSession.SlotOf(saveDirectory, rules.PlayVersion);

    /// <summary>删掉用例的 GM 存档目录（每个用例一个隔离目录）。</summary>
    internal static void DeleteGmSaves(string saveDirectory)
    {
        if (Directory.Exists(saveDirectory))
            Directory.Delete(saveDirectory, true);
    }

    // Run 正在推进的协程，外层在底；用例正常结束时为空。
    private static readonly Stack<IEnumerator> s_running = new();

    /// <summary>
    /// 推进用例，嵌套协程逐层包装后原样交给测试框架（保持原有帧时序），并记下每一层。
    /// 测试框架在嵌套协程抛异常时直接丢下外层、不调 Dispose，
    /// 用例和沿途协程（如 <see cref="PlayStep"/>）的 finally 都不执行，窗口、会话和事件订阅留给后续用例。
    /// 记下各层后由 <see cref="DisposeAbandoned"/> 在 TearDown 里补上清理。
    /// </summary>
    internal static IEnumerator Run(IEnumerator test)
    {
        s_running.Push(test);
        while (test.MoveNext())
            yield return test.Current is IEnumerator nested ? Run(nested) : test.Current;
        s_running.Pop();
    }

    /// <summary>从内到外 Dispose 失败时丢下的协程，执行它们挂起处外层的 finally；用例已经结束时什么也不做。</summary>
    internal static void DisposeAbandoned()
    {
        try
        {
            while (s_running.Count > 0)
                (s_running.Pop() as IDisposable)?.Dispose();
        }
        finally
        {
            CloseErrorWindow();
#if UNITY_EDITOR
            Assert.That(DGame.Utility.PlayerPrefsUtil.PersistentAccessCount, Is.Zero, "测试不得调用本地玩家存储");
#endif
        }
    }

    /// <summary>未捕获的异常弹出的全屏报错窗口还开着：关掉，免得挡住后面用例的点击，并让当前用例失败。故意抛异常的用例自己关掉它。</summary>
    private static void CloseErrorWindow()
    {
        var window = UIModule.IsValid ? UIModule.Instance.GetWindow<LogUI>() : null;
        if (window == null)
            return;
        var error = window.UserData;
        UIModule.Instance.CloseWindow(window);
        Assert.Fail($"用例结束时报错窗口 LogUI 还开着，最后一条报错：{error}");
    }

    /// <summary>
    /// 夹具级（本类全部用例）：受控订单不在正式订单表里（<c>受控订单不在正式订单表里</c> 的断言保留），由
    /// <see cref="ControlledOrderRole"/> 这份独立的测试映射给角色；用例内可用作用域再改写，TearDown 撤销。
    /// </summary>
    [SetUp]
    public void UseControlledOrderRoles() => m_orderRoles = MergeOrderRoleConfigMgr.OverrideForTests(ControlledOrderRole);

    private IDisposable m_orderRoles;

    [TearDown]
    public void DisposeAbandonedTest()
    {
        try
        {
            DisposeAbandoned();
        }
        finally
        {
            m_orderRoles.Dispose();
            Diagnostics.Stop();
        }
    }

    /// <summary>受控订单按订单 ID 依次分给正式角色；正式订单返回 null，照常查正式表。表在用到时才读：SetUp 时配置可能还没加载。</summary>
    private static MergeOrderRoleConfig ControlledOrderRole(int orderId)
    {
        if (TbMergeOrderConfig.ContainsKey(orderId))
            return null;
        var roles = TbMergeOrderRoleConfig.DataList;
        return roles[orderId % roles.Count];
    }

    [UnityTest]
    public IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingIn() => Run(GmCanMergeSaveReopenAndClearWithoutLoggingInSteps());

    private static IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingInSteps()
    {
        yield return LoadLogin();
        var gm = Find("m_btnGm");
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
        Assert.That(Exists("OnlineMergeEntry"), Is.False);
        var commits = new List<MergeCommitted>();
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var previous = s_sessionField.GetValue(null);
        IMergeBoardSession session = null;
        void OnCommitted(IMergeBoardSession source, MergeCommitted commit)
        {
            if (source == session)
                commits.Add(commit);
        }
        try
        {
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            var hits = new List<RaycastResult>();
            float timeout = Time.realtimeSinceStartup + 3;
            do
            {
                yield return null;
                var gmRect = (RectTransform)gm.transform;
                var camera = gm.GetComponentInParent<GraphicRaycaster>().eventCamera;
                var position = RectTransformUtility.WorldToScreenPoint(camera, gmRect.TransformPoint(gmRect.rect.center));
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            } while (hits.Count == 0 && Time.realtimeSinceStartup < timeout);
            Assert.That(hits.Count > 0 && hits[0].gameObject.transform.IsChildOf(gm.transform), Is.True,
                $"GM 按钮不可交互：{string.Join(", ", hits.ConvertAll(hit => hit.gameObject.name))}");
            yield return OpenGmBoard(gm);
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
            session = GameModule.OfflineMergeBoard;
            var opening = session.State;
            Assert.That(opening.Cells, Is.EqualTo(InitialBoard()));
            AssertBoard(opening);
            AssertTopBar(opening);
            Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.False, "开局没有选中框");
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            AssertResourceIcons(session);
            yield return CaptureSettled("gm-offline-resource-icons");

            // 点选棋子：出现选中框，信息栏显示名称与说明。
            var merge = FirstMergeablePair(session);
            yield return Tap(merge.Source);
            var selected = Find($"MergeCell{merge.Source}");
            var boardCamera = selected.GetComponentInParent<GraphicRaycaster>().eventCamera;
            var cellCenter = RectTransformUtility.WorldToScreenPoint(boardCamera, selected.transform.position);
            var frameCenter = RectTransformUtility.WorldToScreenPoint(boardCamera, Find("m_tfChoose").transform.position);
            Assert.That(Vector2.Distance(frameCenter, cellCenter), Is.LessThan(0.01f), "选中框与格心重合（屏幕像素）");
            var piece = TbMergePieceConfig.DataMap[opening.Cells[merge.Source]];
            Assert.That(Find("m_textInfoTitle").GetComponent<Text>().text, Is.EqualTo(G.R(piece.NameTextId)));
            Assert.That(Feedback(), Is.EqualTo(G.R(piece.DescTextId)));

            yield return Drag(merge.Source, merge.Target);
            Assert.That(session.State.Cells[merge.Source], Is.Zero);
            Assert.That(session.State.Cells[merge.Target], Is.EqualTo(merge.Result), "合成结果取自棋子表");
            Assert.That(commits, Has.Count.EqualTo(1));
            Assert.That(commits[0].Events[0], Is.EqualTo(
                new MergeEvent(MergeEventKind.PiecesMerged, merge.Source, merge.Target, merge.Result, 0)));
            var unmasked = commits[0].Events.Where(item => item.Kind == MergeEventKind.CellStateChanged).ToArray();
            Assert.That(unmasked, Is.Not.Empty, "合成解开了相邻遮罩");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            foreach (var item in unmasked)
                Assert.That(MaskActive(item.Target), Is.False);
            yield return Capture("gm-offline-merged-unmasked");

            // 源格已空，再拖一次没有任何变化。
            var merged = session.State;
            yield return Drag(merge.Source, merge.Target);
            Assert.That(session.State, Is.SameAs(merged));
            Assert.That(commits, Has.Count.EqualTo(1));

            yield return ClickDetailButton(Find("m_btnSave"));
            var file = GmSlot(slot, session.Rules);
            Assert.That(File.Exists(file), Is.True);
            var page = Find("GmMergeBoardUI");
            yield return Click(Find("m_btnCloseBoard"));
            Assert.That(page == null, Is.True);
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(gm);
            session = GameModule.OfflineMergeBoard;
            Assert.That(Find("GmMergeBoardUI"), Is.Not.SameAs(page));
            Assert.That(session.State.Cells, Is.EqualTo(merged.Cells));
            Assert.That(session.State.States, Is.EqualTo(merged.States));
            Assert.That(session.State.LogicalTime, Is.EqualTo(merged.LogicalTime));
            AssertBoard(session.State);
            Assert.That(commits, Has.Count.EqualTo(1));
            Debug.Log($"[OfflineMergeReplay] Board={string.Join(",", session.State.Cells)}");
            yield return ClickDetailButton(Find("m_btnClear"));
            Assert.That(File.Exists(file), Is.True);
            yield return ClickDetailButton(Find("m_btnClear"));
            Assert.That(File.Exists(file), Is.False);
            Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()));
            yield return WaitForIcons(session);
            AssertBoard(session.State);
            Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.True, "Esc 可退出 GM 棋盘");
            yield return WaitFor(() => !Exists("GmMergeBoardUI"), "GM 棋盘已关闭");
            Assert.That(GameModule.UIModule.GetWindow<MainLoginUI>().IsVisible, Is.True);
        }
        finally
        {
            if (session != null)
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>GM 面板快捷区只有客户端 GM 一列：服务器 GM、批量、其他三列不存在；GM 表每行一个可点的快捷按钮，按表顺序，文字完整、字号不变。</summary>
    [UnityTest]
    public IEnumerator GmPanelQuickAreaHasOnlyTheClientColumn() => Run(GmPanelQuickAreaHasOnlyTheClientColumnSteps());

    private static IEnumerator GmPanelQuickAreaHasOnlyTheClientColumnSteps()
    {
        yield return LoadLogin();
        try
        {
            yield return Click(Find("m_btnGm"));
            yield return WaitFor(() => Exists(nameof(GMPanel)), "打开 GM 面板");
            var panel = Find(nameof(GMPanel));
            string[] Children(string name) =>
                Find(panel, name).transform.Cast<Transform>().Select(child => child.name).ToArray();
            // 只剩信息区、输入执行区和客户端 GM 列，其余三列连同标题都不在；没有选项来源的下拉框已删除。
            Assert.That(Children("Content"), Is.EqualTo(new[] { "BottomContent", "TopMsg" }));
            Assert.That(Children("BottomContent"), Is.EqualTo(new[] { "Operations", "ClientTitle", "ClientGM" }));
            Assert.That(panel.GetComponentsInChildren<Dropdown>(true), Is.Empty, "GM 面板没有下拉框");
            var buttons = Find(panel, "m_tfQuickList").transform.Cast<Transform>()
                .Where(item => item.name.StartsWith("QuickGm") && item.gameObject.activeSelf)
                .Select(item => item.GetComponent<Button>()).ToArray();
            Assert.That(buttons, Is.Not.Empty, "GM 表有行，快捷区生成了按钮");
            var texts = buttons.Select(button => button.GetComponentInChildren<Text>()).ToArray();
            Assert.That(texts.Select(text => text.text).ToArray(),
                Is.EqualTo(TbGmConfig.DataList.Select(row => row.GmDesc).ToArray()), "GM 表每行一个快捷按钮");
            Assert.That(buttons.All(button => button.IsInteractable()), Is.True, "快捷按钮可点");
            // 文字完整靠加宽单元格，不靠缩字号：26 是改前的字号。
            Canvas.ForceUpdateCanvases();
            foreach (var text in texts)
            {
                Assert.That(text.fontSize, Is.EqualTo(26), $"{text.text} 字号不变");
                Assert.That(text.preferredWidth, Is.LessThanOrEqualTo(text.rectTransform.rect.width),
                    $"{text.text} 完整显示");
            }
            yield return Capture("gm-panel-client-only");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GMPanel>();
        }
    }

    /// <summary>
    /// <see cref="CaptureSettled"/> 等弹出补间播完才取帧，不等无限循环补间；补间一直不结束时超时并报出目标。
    /// 截图 settled-gm-panel 两次独立运行的像素差由 compare_shots.py diff 核对（裁剪框见 #137）。
    /// </summary>
    [UnityTest]
    public IEnumerator CaptureSettledWaitsForAnimations() => Run(CaptureSettledWaitsForAnimationsSteps());

    private static IEnumerator CaptureSettledWaitsForAnimationsSteps()
    {
        yield return LoadLogin();
        var looping = new GameObject("CaptureSettledLoopProbe");
        var endless = new GameObject("CaptureSettledTimeoutProbe");
        try
        {
            looping.transform.DOScale(2f, 1f).SetLoops(-1, LoopType.Yoyo).SetLink(looping);
            yield return Click(Find("m_btnGm"));
            yield return WaitFor(() => Exists(nameof(GMPanel)), "打开 GM 面板");
            Assert.That(PlayingAnimations(), Is.Not.Empty, "GM 面板刚打开时弹出补间在播");
            yield return CaptureSettled("settled-gm-panel");
            Assert.That(PlayingAnimations(), Is.Empty, "返回时没有在播的非循环补间");
            Assert.That(Find(nameof(GMPanel)).transform.localScale, Is.EqualTo(Vector3.one), "弹出补间已播完");
            Assert.That(DOTween.IsTweening(looping.transform), Is.True, "无限循环补间不等");

            // 超时路径：一个 30 秒的补间等不完，报错列出它的目标。
            endless.transform.DOMoveX(1f, 30f).SetLink(endless);
            var settle = CaptureSettled("never-settled", 0.2f);
            TimeoutException timeout = null;
            while (true)
            {
                try
                {
                    if (!settle.MoveNext())
                        break;
                }
                catch (TimeoutException exception)
                {
                    timeout = exception;
                    break;
                }
                yield return settle.Current;
            }
            Assert.That(timeout?.Message, Does.Contain(endless.name), "超时报出仍在播的补间目标");
        }
        finally
        {
            UnityEngine.Object.Destroy(looping);
            UnityEngine.Object.Destroy(endless);
            GameModule.UIModule.CloseWindow<GMPanel>();
        }
    }

    /// <summary>
    /// 读不了的 GM 存档：本版本槽位里写的是别的玩法版本，或者内容损坏。
    /// 打开时提示存档无法读取并按表开局，存档文件留着；清空后可以照常玩、保存和读回。
    /// </summary>
    [UnityTest]
    public IEnumerator UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearing() =>
        Run(UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearingSteps());

    private static IEnumerator UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearingSteps()
    {
        yield return LoadLogin();
        var gm = Find("m_btnGm");
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}");
        try
        {
            var rules = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var file = GmSlot(slot, rules);
            byte[] state = MergeGame.Create(rules, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).SaveState();
            var unreadable = new (string Name, string[] Rows)[]
            {
                ("槽位里是旧版本的存档", new[] { "merge-outdated-version", "1", Convert.ToBase64String(state) }),
                ("内容被截断的存档", new[]
                    { rules.PlayVersion, "1", Convert.ToBase64String(state.Take(state.Length - 1).ToArray()) })
            };
            foreach (var (name, rows) in unreadable)
            {
                Directory.CreateDirectory(slot);
                File.WriteAllLines(file, rows);
                s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
                LogAssert.Expect(LogType.Error, new Regex("GM 离线棋盘读档失败"));
                yield return OpenGmBoard(gm, $"{name}：仍能打开棋盘页");
                var session = GameModule.OfflineMergeBoard;
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.GmSaveUnreadable)), $"{name}：提示存档无法读取、原档保留");
                Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()), $"{name}：按表开局");
                AssertBoard(session.State);
                Assert.That(File.Exists(file), Is.True, $"{name}：读档失败不动存档文件");

                // 原件受保护：手动保存不覆盖、取消清空不删、清空失败不删，重新打开仍是同一份读不出的原件。
                var original = File.ReadAllBytes(file);
                yield return Click(Find("m_btnSave"));
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.GmSaveUnreadable)), $"{name}：读不出的存档不能被保存覆盖");
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(original), $"{name}：手动保存不写原件");
                yield return Click(Find("m_btnClear"));
                Assert.That(Shown("m_textBoardSave"), Is.EqualTo(G.R(Texts.Cancel)), $"{name}：等待确认时保存换成取消");
                Assert.That(Shown("m_textBoardClear"), Is.EqualTo(G.R(Texts.ConfirmClear)));
                yield return Click(Find("m_btnSave"));
                Assert.That(Shown("m_textBoardSave"), Is.EqualTo(G.R(Texts.Save)), $"{name}：取消清空");
                Assert.That(Shown("m_textBoardClear"), Is.EqualTo(G.R(Texts.Clear)));
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(original), $"{name}：取消清空不删也不写原件");
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    LogAssert.Expect(LogType.Error, new Regex("GM 离线棋盘写存档失败"));
                    yield return Click(Find("m_btnClear"));
                    yield return Click(Find("m_btnClear"));
                    Assert.That(Feedback(), Is.EqualTo(G.R(Texts.ClearFailed)), $"{name}：清空失败有提示");
                }
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(original), $"{name}：清空失败保留原件");
                yield return Click(Find("m_btnCloseBoard"));
                s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
                LogAssert.Expect(LogType.Error, new Regex("GM 离线棋盘读档失败"));
                yield return OpenGmBoard(gm, $"{name}：重新打开核对原件");
                session = GameModule.OfflineMergeBoard;
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.GmSaveUnreadable)), $"{name}：原件仍读不出，仍提示");
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(original));
                yield return CaptureSettled("gm-unreadable-protected");

                yield return Click(Find("m_btnClear"));
                yield return Click(Find("m_btnClear"));
                Assert.That(File.Exists(file), Is.False, $"{name}：清空删掉存档");
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Cleared)));

                // 清空后可玩：合成、保存，重新打开读回进度。
                var merge = FirstMergeablePair(session);
                yield return Drag(merge.Source, merge.Target);
                Assert.That(session.State.Cells[merge.Target], Is.EqualTo(merge.Result), $"{name}：清空后可以合成");
                yield return WaitForPresentation(session);
                yield return Click(Find("m_btnSave"));
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Saved)));
                var saved = session.State;
                yield return Click(Find("m_btnCloseBoard"));
                s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
                yield return OpenGmBoard(gm, $"{name}：重新打开棋盘页");
                session = GameModule.OfflineMergeBoard;
                Assert.That(session.State.Cells, Is.EqualTo(saved.Cells), $"{name}：新存档读回进度");
                Assert.That(Feedback(), Is.Not.EqualTo(G.R(Texts.GmSaveUnreadable)));
                AssertBoard(session.State);
                yield return Click(Find("m_btnCloseBoard"));
                DeleteGmSaves(slot);
            }

            // 写入失败：原档不变，重新打开读回失败前保存的进度。
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(gm, "写入失败：打开新档");
            var current = GameModule.OfflineMergeBoard;
            yield return Click(Find("m_btnSave"));
            var savedBytes = File.ReadAllBytes(file);
            var savedCells = current.State.Cells.ToArray();
            var pair = FirstMergeablePair(current);
            yield return Drag(pair.Source, pair.Target);
            yield return WaitForPresentation(current);
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                LogAssert.Expect(LogType.Error, new Regex("GM 离线棋盘写存档失败"));
                yield return Click(Find("m_btnSave"));
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.SaveFailed)), "写入失败有提示");
            }
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(savedBytes), "写入失败不动原档");
            yield return Click(Find("m_btnCloseBoard"));
            s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
            yield return OpenGmBoard(gm, "写入失败后重新打开");
            Assert.That(GameModule.OfflineMergeBoard.State.Cells, Is.EqualTo(savedCells), "读回写入失败前保存的进度");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>拖动时棋子跟着指针走并画在其他格子上面；松手没有落在格子上时回到原格，不产生指令。遮罩格拖不起来。</summary>
    [UnityTest]
    public IEnumerator DraggedPieceFollowsThePointerAndReturnsToItsCell() =>
        Run(DraggedPieceFollowsThePointerAndReturnsToItsCellSteps());

    private static IEnumerator DraggedPieceFollowsThePointerAndReturnsToItsCellSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            int source = FirstMergeablePair(session).Source;
            int masked = Enumerable.Range(0, opening.Cells.Count).First(index => IsMasked(opening.States[index]));
            int over = Enumerable.Range(0, opening.Cells.Count).First(index => index != source && index != masked);
            var cell = Find($"MergeCell{source}");
            var item = (RectTransform)Find(cell, "m_rectItem").transform;
            var config = BoardGestureConfigMgr.Instance.Config;

            var drag = ScreenPointer.Press(CellCenter(source), cell);
            drag.MoveTo(CellCenter(over));
            yield return null;
            // 跟手有平滑，按当前格距核算：棋子中心落后指针不超过配置的最大落后格数。
            Assert.That(LagCells(item, cell, drag.Data.position), Is.LessThanOrEqualTo(config.FollowMaxLagCells + 0.001f),
                "拖动中的棋子落后指针不超过最大落后格数");
            Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "拖动中的棋子画在棋盘上面一层");
            yield return Capture("dragging-follows-pointer");
            // 在棋盘上方的盘外松手：没有落点，从松手位置收拢回原格。
            drag.MoveTo(OffBoard());
            drag.Release();
            yield return null;
            Assert.That(session.State, Is.SameAs(opening), "没有落在格子上不产生指令");
            Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "盘外松手后先从松手位置收拢");
            yield return WaitSettled();
            Assert.That(item.parent, Is.SameAs(Find(cell, "ItemRoot").transform));
            Assert.That(item.localPosition, Is.EqualTo(Vector3.zero), "棋子回到原格");
            Assert.That(item.localScale, Is.EqualTo(Vector3.one));
            AssertBoard(opening);

            // 指针还没松开就切后台或恢复快照：飞行层清空，迟到的抬手不能提交原来的合成。
            int target = FirstMergeablePair(session).Target;
            var otherCell = Find($"MergeCell{target}");
            var otherItem = Find(otherCell, "m_rectItem").transform;
            foreach (bool restore in new[] { false, true })
            {
                var pointer = ScreenPointer.Press(CellCenter(source), cell);
                pointer.MoveTo(CellCenter(target));
                Assert.That(item.parent.name, Is.EqualTo("m_tfFly"));
                var second = ScreenPointer.Press(CellCenter(target), otherCell, 1);
                second.MoveTo(CellCenter(over));
                Assert.That(otherItem.parent, Is.SameAs(Find(otherCell, "ItemRoot").transform), "第二根手指不能拿起另一枚棋子");
                Assert.That(otherItem.GetComponent<CanvasGroup>().blocksRaycasts, Is.True);
                second.Release();
                if (restore)
                    DGame.GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(session);
                else
                {
                    SimulatePause(true);
                    SimulatePause(false);
                }
                yield return null;
                Assert.That(item.parent, Is.SameAs(Find(cell, "ItemRoot").transform), "中断拖动应把棋子放回原格");
                Assert.That(item.GetComponent<CanvasGroup>().blocksRaycasts, Is.True);

                // 第二根手指重新拖起同一格，第一根手指迟到的移动和松手都不能接管它。
                var resumed = ScreenPointer.Press(CellCenter(source), cell, 1);
                resumed.MoveTo(CellCenter(over));
                var position = item.position;
                pointer.MoveTo(CellCenter(target) + Vector2.up * 20);
                Assert.That(item.position, Is.EqualTo(position), "忽略旧指针的移动");
                pointer.Release();
                Assert.That(session.State, Is.SameAs(opening), "忽略已中断的拖动");
                Assert.That(item.parent.name, Is.EqualTo("m_tfFly"), "旧指针松手不结束新拖动");
                resumed.MoveTo(OffBoard());
                resumed.Release();
                yield return WaitSettled();
                Assert.That(item.parent, Is.SameAs(Find(cell, "ItemRoot").transform));
                Assert.That(item.GetComponent<CanvasGroup>().blocksRaycasts, Is.True);
            }

            var maskedCell = Find($"MergeCell{masked}");
            var maskedItem = Find(maskedCell, "m_rectItem").transform;
            var maskedDrag = ScreenPointer.Press(CellCenter(masked), maskedCell);
            maskedDrag.MoveTo(CellCenter(over));
            Assert.That(maskedItem.parent, Is.SameAs(Find(maskedCell, "ItemRoot").transform), "遮罩格的棋子拖不起来");
            maskedDrag.Release();
            Assert.That(session.State, Is.SameAs(opening), "遮罩格越过阈值后的抬手不产生指令");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// GM 离线棋盘用受控配置产出、充能、跳过并合成出气泡，只看界面：产物飞出落地才显示图标、体力倒计时文字、
    /// 体力角标与充能遮罩填充、跳过与钻石释放按钮的价格文字（TMP 内嵌钻石精灵），以及点一次跳过按钮。价格序列受控：
    /// 第一轮跳过免费、释放 1 钻；第二轮价格序列为空、跳过系数等于充能秒数，跳过价格逐秒变化。
    /// 花费、落地兑现和拒绝提示的逻辑由 GameClientTests 的 ProductionChargesCostsAtOnceAndLandsOutputs、
    /// BubbleReleaseCollectAndDepotClaimLandTheirGains 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLand() =>
        Run(ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLandSteps());

    private static IEnumerator ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLandSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var pricedSlot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, skipChargePrices: new[] { 0 });
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var settings = rules.Settings;
            int emitter = config.Emitter, first = config.Emitter - 1, second = config.Emitter + 1;
            string producedIcon = TbMergePieceConfig.DataMap[config.Produced].Icon;
            Assert.That(Find("m_goStaminaCountdown", active: false).activeSelf, Is.False, "体力满时不显示恢复倒计时");
            Assert.That(EmitterStamina(emitter), Is.True, "可激活的发射器显示体力角标");
            Assert.That(ChargeActive(emitter), Is.False);

            // 产出：先选中再点，棋子飞出落地才显示图标；体力低于上限后显示 mm:ss 倒计时。
            yield return Tap(emitter);
            Assert.That(Exists("m_btnSkipCharge"), Is.False, "没有在充能时不显示跳过按钮");
            yield return Tap(emitter);
            Assert.That(IconName(first), Is.Null, "产出的棋子落地前不显示");
            string countdown = Shown("m_textStaminaCountdown");
            Assert.That(countdown, Does.Match(@"^\d\d:\d\d$"), "体力低于上限时显示恢复倒计时");
            int left = int.Parse(countdown[..2]) * 60 + int.Parse(countdown[3..]);
            Assert.That(left, Is.InRange(settings.StaminaRecoverSeconds - 10, settings.StaminaRecoverSeconds));
            yield return Tap(emitter);
            yield return WaitForPresentation(session);
            Assert.That(IconName(first), Is.EqualTo(producedIcon), "产物落地后显示图标");
            yield return Capture("gm-offline-produced-charging");

            // 受控配置每层只有 2 次：角标换成按剩余时间填充的时钟遮罩，选中时跳过按钮写价格；点一次跳过后遮罩和按钮消失。
            yield return WaitFor(() => ChargeActive(emitter), "充能中的发射器显示时钟遮罩");
            Assert.That(CellNode(emitter, "m_goCharge").GetComponent<Image>().sprite.name, Is.EqualTo("MelodyBoardCharge"));
            Assert.That(EmitterStamina(emitter), Is.False, "充能中不显示体力角标");
            Assert.That(CellNode(emitter, "m_imgChargeMask").GetComponent<Image>().fillAmount, Is.InRange(0.9f, 1f),
                "遮罩按剩余时间占比填充");
            int skipPrice = MergeGame.SkipChargePrice(rules, session.Project(), emitter);
            Assert.That(skipPrice, Is.Zero, "受控价格序列第一次跳过免费");
            AssertPriceLabel("m_tmpSkipPrice", skipPrice, Texts.Skip);
            yield return CaptureSettled("gm-offline-skip-free");
            yield return ClickDetailButton(Find("m_btnSkipCharge"));
            Assert.That(session.State.ChargeEndTime(emitter), Is.Zero, "点跳过按钮提交了跳过充能");
            yield return WaitFor(() => !ChargeActive(emitter) && EmitterStamina(emitter) && !Exists("m_btnSkipCharge"),
                "时钟遮罩和跳过按钮消失，体力角标回来");

            // 合成掉出气泡，选中后钻石释放按钮写价格。
            yield return Drag(second, first);
            yield return WaitForPresentation(session);
            yield return Tap(second);
            yield return WaitFor(() => Exists("m_btnPopBubble"), "表现播完后，选中的气泡出现戳破按钮");
            int releasePrice = MergeGame.BubbleReleasePrice(rules, session.Project(), second);
            Assert.That(releasePrice, Is.Positive, "第一次释放就要花钻石");
            AssertPriceLabel("m_tmpReleasePrice", releasePrice, Texts.Get);
            var bubble = CellNode(second, "m_rectBubble");
            Assert.That(bubble.activeInHierarchy, Is.True);
            Assert.That(bubble.GetComponent<Image>().sprite.name, Is.EqualTo("MelodyBoardBubble"));
            yield return CaptureSettled("gm-offline-bubble-selected");
            var language = GameModule.LocalizationModule.CurrentLanguage;
            try
            {
                foreach (var locale in new[] { LocalAreaType.CN, LocalAreaType.EN })
                {
                    GameModule.LocalizationModule.SetLanguage(locale);
                    yield return null;
                    Assert.That(Shown("m_textPopBubble"), Is.EqualTo(G.R(Texts.Pop)));
                    AssertPriceLabel("m_tmpReleasePrice", releasePrice, Texts.Get);
                    Assert.That(OrderBounds(Find("m_textPopBubble")).xMax,
                        Is.LessThan(OrderBounds(Find("m_tmpReleasePrice")).xMin), "戳破文字与释放价格分开");
                    if (locale == LocalAreaType.EN)
                        yield return CaptureSettled("gm-offline-bubble-en");
                }
            }
            finally
            {
                GameModule.LocalizationModule.SetLanguage(language);
            }
            int diamonds = session.State.Diamond;
            int gold = session.State.Gold;
            yield return ClickDetailButton(Find("m_btnPopBubble"));
            Assert.That(session.State.States[second], Is.EqualTo(CellState.Bubble), "首次点击只请求确认");
            Assert.That(Find("m_imgBubbleTarget").GetComponent<Image>().sprite,
                Is.SameAs(CellNode(second, "m_imgPiece").GetComponent<Image>().sprite));
            yield return CaptureSettled("gm-offline-bubble-confirm");
            yield return ClickDetailButton(Find("m_btnConfirmBubble"));
            Assert.That(Exists(nameof(MergeBubblePopupUI)), Is.False);
            Assert.That(session.State.States[second], Is.EqualTo(CellState.Empty));
            Assert.That(session.State.Diamond, Is.EqualTo(diamonds), "戳破不走付费释放");
            Assert.That(session.State.Gold, Is.EqualTo(gold + settings.BubblePopGold));
            yield return WaitForPresentation(session);
            Assert.That(IconName(second), Is.Null, "格子腾空");
            Assert.That(BubbleActive(second), Is.False);
            AssertTopBar(session.State);
            yield return CaptureSettled("gm-offline-bubble-popped");
            yield return Click(Find("m_btnCloseBoard"));
            yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");

            // 跳过价格按剩余秒数计算、每秒变一次：价格数字变了，钻石精灵仍紧跟在价格后面。
            config = ProductionRules(production, skipChargePrices: Array.Empty<int>(), skipChargeFactor: 600);
            rules = config.Rules;
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, pricedSlot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return WaitForPresentation(session);
            yield return WaitFor(() => ChargeActive(emitter) && Exists("m_btnSkipCharge"), "充能中，选中时显示跳过按钮");
            // 价格每秒变：取价与读文字放在同一帧比较，避开整秒边界。
            bool ShowsSkipPrice(Func<int, bool> expected)
            {
                skipPrice = MergeGame.SkipChargePrice(rules, session.Project(), emitter);
                return expected(skipPrice) && PriceText("m_tmpSkipPrice") == PriceLabel(skipPrice, Texts.Skip);
            }
            yield return WaitFor(() => ShowsSkipPrice(price => price > 0), "价格序列为空时按剩余时间计价");
            yield return Capture("gm-offline-skip-priced");
            int before = skipPrice;
            yield return WaitFor(() => ShowsSkipPrice(price => price < before), "跳过价格随剩余时间逐秒更新");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            File.Delete(pricedSlot);
        }
    }

    /// <summary>
    /// 局部刷新-空闲不重设：体力低于上限时不操作，倒计时逐秒变化，无关格的哨兵图一直在，
    /// 挪开的订单卡没有被排回原位（定时更新不动订单栏）。恢复周期取 600 秒，等待的 2 秒内没有变化点。
    /// </summary>
    [UnityTest]
    public IEnumerator IdleBoardTicksTheCountdownWithoutRedrawingOtherCells() =>
        Run(IdleBoardTicksTheCountdownWithoutRedrawingOtherCellsSteps());

    private static IEnumerator IdleBoardTicksTheCountdownWithoutRedrawingOtherCellsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        Sprite sentinel = null;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, stamina: 0, staminaRecoverSeconds: 600);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(session.State.Stamina, Is.LessThan(config.Rules.Settings.StaminaMax));
            int cell = UnrelatedCell(session);
            sentinel = PutSentinel(cell);
            var card = (RectTransform)Find("MergeOrder0").transform;
            var moved = card.anchoredPosition + new Vector2(37f, 0f);
            card.anchoredPosition = moved;
            string countdown = Shown("m_textStaminaCountdown");
            long start = session.LogicalTime;
            yield return WaitFor(() => session.LogicalTime >= start + 2, "等待 2 个逻辑秒", 5);
            yield return null;
            Assert.That(Shown("m_textStaminaCountdown"), Is.Not.EqualTo(countdown), "体力倒计时逐秒变化");
            Assert.That(IconName(cell), Is.EqualTo(sentinel.name), "无关格没有被重新显示");
            Assert.That(Vector2.Distance(card.anchoredPosition, moved), Is.LessThan(1e-3f), "订单卡没有被重新排位");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>局部刷新-指令只改涉及格：一次移动落地后两格显示新棋子，无关格的哨兵图仍在。</summary>
    [UnityTest]
    public IEnumerator AMoveRedrawsOnlyTheCellsItTouches() => Run(AMoveRedrawsOnlyTheCellsItTouchesSteps());

    private static IEnumerator AMoveRedrawsOnlyTheCellsItTouchesSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        Sprite sentinel = null;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int source = UnrelatedCell(session);
            int target = config.Emitter - 1;
            int cell = UnrelatedCell(session, source);
            int piece = session.State.Cells[source];
            string icon = TbMergePieceConfig.DataMap[piece].Icon;
            Assert.That(session.State.Cells[target], Is.Zero, "落点是空格");
            sentinel = PutSentinel(cell);
            yield return Drag(source, target);
            Assert.That(session.State.Cells[target], Is.EqualTo(piece), "棋子移到空格");
            yield return WaitFor(() => IconName(source) == null && IconName(target) == icon, "移动落地后两格显示新棋子");
            Assert.That(IconName(cell), Is.EqualTo(sentinel.name), "无关格没有被重新显示");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>
    /// 提示-棋盘连续被拒：发射器用完本层次数后再点被拒，“充能中”还在显示时把发射器拖进背包被拒，提示立即换成“不能入包”。
    /// （体力不足改为打开体力不足弹窗、不再给文字提示，见 <c>StaminaPopupOpensWhenATapIsRejected</c>。）
    /// </summary>
    [UnityTest]
    public IEnumerator ConsecutiveRejectionsShowTheLatestTip() => Run(ConsecutiveRejectionsShowTheLatestTipSteps());

    private static IEnumerator ConsecutiveRejectionsShowTheLatestTipSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            // 受控发射器每层 2 次：点两次产出，之后进入充能。
            yield return Tap(config.Emitter);
            for (int i = 0; i < 2; i++)
            {
                yield return Tap(config.Emitter);
                yield return WaitForPresentation(session);
            }
            var charging = session.State;
            yield return Tap(config.Emitter);
            yield return WaitFor(() => TipText() == G.R(Texts.Charging), "弹出“充能中”提示");
            yield return DragToBag(config.Emitter);
            Assert.That(session.State, Is.SameAs(charging), "充能中不产出，发射器不能入包");
            Assert.That(TipText(), Is.EqualTo(G.R(Texts.CannotStore)), "第二条提示立即替换第一条");
            yield return Capture("gm-offline-consecutive-rejections-tip");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 资源奖励飞向顶栏对应的图标：出售得金币、收取体力资源棋子、交付订单（金币与钻石 10 从订单卡飞出）、领日奖励得钻石 3。
    /// 来源奖励飞行编排（spec #167 Q4）：全部在奖励飞行层，每条 clamp(数量, 1, 4) 枚——钻石 3 飞 3 枚、10 飞 4 枚；
    /// 图标是该资源类型的序列帧（按模板贴图认类型），帧动画在播、帧率 60；每枚消失前最后一帧离落点图标的距离小于起点距离的 10%。
    /// 受控配置在处置用的局面上把第 1 天的订单只留一张并加一条钻石 10，日奖励只给钻石 3。
    /// </summary>
    [UnityTest]
    public IEnumerator ResourceRewardsFlyToTheirTopBarIcons() => Run(ResourceRewardsFlyToTheirTopBarIconsSteps());

    private static IEnumerator ResourceRewardsFlyToTheirTopBarIconsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = DisposalRules(production);
            var tables = ControlledTables(config.Rules, "fly-target-test");
            int orderId = production.Days[0].OrderIds[0];
            tables.Days = production.Days.Select((day, index) => index == 0
                ? new MergeDay(day.Day, new[] { new RewardEntry(RewardType.Diamond, 0, 3) }, new[] { orderId })
                : day).ToArray();
            tables.Orders = config.Rules.Orders.Values.Select(order => order.Id == orderId
                ? new MergeOrder(order.Id, order.Requirements,
                    order.Rewards.Append(new RewardEntry(RewardType.Diamond, 0, 10)).ToArray())
                : order).ToArray();
            var rules = MergeRules.FromTables(tables);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var flights = new List<Flight>();
            var diamondTexture = RewardFlyTexture(RewardType.Diamond);
            int Diamonds(IEnumerable<Flight> phase) => phase.Count(flight => flight.Texture == diamondTexture);

            // 出售：金币从这一格飞出。
            yield return Tap(config.SellCell);
            yield return Click(Find("m_btnSell"));
            yield return TrackFlights(session, flights);

            // 收取体力资源棋子：选中后再点一次，体力从这一格飞出。
            var stamina = rules.Pieces.Values.OrderBy(piece => piece.Id)
                .First(piece => piece.Kind == PieceKind.Resource && piece.ResourceType == RewardType.Stamina);
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(config.Empty, stamina.Id, 0), out var put) &&
                put == MergeRejection.None, Is.True, "GM 摆出体力资源棋子");
            yield return WaitForPresentation(session);
            yield return Tap(config.Empty);
            yield return Tap(config.Empty);
            Assert.That(session.State.Cells[config.Empty], Is.Zero, "体力资源棋子被收取");
            yield return TrackFlights(session, flights);

            // 交付唯一的订单（金币从订单卡飞出），再领日奖励：钻石从奖励弹窗里的钻石图标处飞出。
            foreach (var need in rules.Orders[rules.Days[0].OrderIds[0]].Requirements)
            {
                for (int i = 0; i < need.Count; i++)
                    Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(session.State.States.ToList().IndexOf(CellState.Empty),
                        need.PieceId, 0), out var placed) && placed == MergeRejection.None, Is.True, "GM 摆出订单要的棋子");
            }
            yield return WaitForPresentation(session);
            var delivered = new List<Flight>();
            yield return Click(Find(Find("MergeOrder0"), "m_btnDeliver"));
            yield return TrackFlights(session, delivered);
            Assert.That(Diamonds(delivered), Is.EqualTo(4), "订单的钻石 10 飞 4 枚");
            flights.AddRange(delivered);
            yield return WaitFor(ProgressClaimable, "进度卡变为可领取", 30);
            yield return Click(Find("m_btnProgressGift"));
            yield return WaitFor(() => Exists(nameof(MergeRewardPopupUI)), "弹出奖励弹窗");
            yield return WaitFor(() => Find("m_btnClaimReward").GetComponent<Button>().IsInteractable(), "入场播完后可以点领取", 30);
            var claimed = new List<Flight>();
            yield return Click(Find("m_btnClaimReward"));
            yield return TrackFlights(session, claimed);
            yield return SkipNewDay();
            Assert.That(Diamonds(claimed), Is.EqualTo(3), "日奖励的钻石 3 飞 3 枚");
            flights.AddRange(claimed);

            // 交付时订单要的棋子从格子飞向订单卡，仍在飞行层 m_tfFly；其余全是奖励飞行层里的资源序列帧。
            var required = rules.Orders[orderId].Requirements.Select(need => TbMergePieceConfig.DataMap[need.PieceId].Icon).ToArray();
            Assert.That(flights.Where(flight => flight.Layer == "m_tfFly" && !required.Contains(flight.Icon))
                .Select(flight => flight.Icon), Is.Empty, "飞行层里只有交付的棋子");
            var resources = new[] { RewardType.Gold, RewardType.Stamina, RewardType.Diamond }.Select(RewardFlyTexture).ToArray();
            Assert.That(flights.Where(flight => flight.Layer == "m_tfRewardFly" && !resources.Contains(flight.Texture))
                .Select(flight => flight.Icon), Is.Empty, "奖励飞行层里的图标都是资源序列帧");
            Assert.That(flights.Where(flight => resources.Contains(flight.Texture)).Select(flight => flight.Layer),
                Is.All.EqualTo("m_tfRewardFly"), "资源奖励都在奖励飞行层");
            foreach (var (type, node) in new[]
                     {
                         (RewardType.Gold, "m_tfCoinImg"), (RewardType.Stamina, "m_tfEnergyImg"),
                         (RewardType.Diamond, "m_tfDiamondImg")
                     })
            {
                var texture = RewardFlyTexture(type);
                var target = Find(node).transform.position;
                var matched = flights.Where(flight => flight.Texture == texture).ToArray();
                Assert.That(matched, Is.Not.Empty, $"{type} 有飞行图标");
                foreach (var flight in matched)
                {
                    Assert.That(flight.Animated, Is.True, $"{type} 的飞行图标序列帧在播");
                    Assert.That(flight.Fps, Is.EqualTo(60f), $"{type} 的序列帧按 60 帧播放");
                    Assert.That(Vector3.Distance(flight.Last, target),
                        Is.LessThan(0.1f * Vector3.Distance(flight.Start, target)), $"{type} 的飞行图标落在顶栏 {node}");
                }
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 一个飞行图标：所在飞行层（<c>m_tfFly</c> 或奖励飞行层 <c>m_tfRewardFly</c>）、第一次看到时的图标名与贴图
    /// （资源奖励是序列帧，按贴图认资源类型）、帧动画是否在播与帧率、逐帧的位置与倾斜，以及第一次看到时的位置和消失前最后一帧的位置。
    /// </summary>
    private sealed class Flight
    {
        public string Layer;
        public string Icon;
        public Texture Texture;
        public bool Animated;
        public float Fps;
        public Vector3 Start;
        public Vector3 Last;
        /// <summary>消失前最后一帧的 <see cref="Time.frameCount"/>。</summary>
        public int LastFrame;
        public readonly List<(int Frame, Vector3 Position, float Tilt)> Path = new();
    }

    /// <summary>两个飞行层里正在飞的图标（实例名 <c>MergeRewardFly</c>）。</summary>
    internal static Transform[] FlyingIcons() => new[] { "m_tfFly", "m_tfRewardFly" }
        .SelectMany(layer => Find(layer).transform.Cast<Transform>()).Where(child => child.name == "MergeRewardFly").ToArray();

    /// <summary>资源奖励飞行图标的贴图：取该资源类型的飞行模板（生成绑定名 <c>m_goRewardFly…</c>）上的序列帧贴图。</summary>
    private static Texture RewardFlyTexture(RewardType type) =>
        Find($"m_goRewardFly{type}", active: false).GetComponent<Image>().sprite.texture;

    /// <summary>
    /// 逐帧记录两个飞行层里的飞行图标，直到表现任务全部落地、飞行图标都消失。<paramref name="onFrame"/> 每帧在记录后调用一次，
    /// 供用例同一帧读取顶栏数值等显示。
    /// </summary>
    private static IEnumerator TrackFlights(IMergeBoardSession session, List<Flight> flights, Action onFrame = null)
    {
        var seen = new Dictionary<int, Flight>();
        var deadline = Time.realtimeSinceStartup + 30;
        while (true)
        {
            var flying = FlyingIcons();
            foreach (var child in flying)
            {
                if (!seen.TryGetValue(child.GetInstanceID(), out var flight))
                {
                    var anim = child.GetComponent<SpriteAnim>();
                    var sprite = child.GetComponent<Image>().sprite;
                    seen[child.GetInstanceID()] = flight = new Flight
                    {
                        Layer = child.parent.name, Icon = sprite.name, Texture = sprite.texture,
                        Animated = anim != null && anim.IsPlaying, Fps = anim != null ? anim.Fps : 0f, Start = child.position
                    };
                    flights.Add(flight);
                }
                flight.Last = child.position;
                flight.LastFrame = Time.frameCount;
                flight.Path.Add((Time.frameCount, child.position, Mathf.DeltaAngle(0f, child.localEulerAngles.z)));
            }
            onFrame?.Invoke();
            if (flying.Length == 0 && PresentationLanded(session))
                yield break;
            Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "表现任务全部落地");
            yield return null;
        }
    }

    /// <summary>
    /// <see cref="TrackFlights"/> 逐帧记录的同时，截图目录存在时从 <paramref name="shootWhen"/> 首次成立起用
    /// <see cref="CaptureSequence"/> 连拍，记录和连拍都结束才返回；截图目录不存在时只记录。
    /// </summary>
    private static IEnumerator TrackFlightsWhileShooting(IMergeBoardSession session, List<Flight> flights, Action onFrame,
        Func<bool> shootWhen, string prefix, int count, float interval)
    {
        var track = TrackFlights(session, flights, onFrame);
        IEnumerator shots = null;
        bool tracking = true, shooting = Shooting;
        while (tracking || shooting)
        {
            if (tracking)
                tracking = track.MoveNext();
            if (shooting && shots == null && shootWhen())
                shots = CaptureSequence(prefix, count, interval);
            if (shots != null && shooting && (shooting = shots.MoveNext()))
                yield return shots.Current;
            else if (tracking)
                yield return null;
            else
                shooting = false;
        }
    }

    [UnityTest]
    public IEnumerator BackpackLabelsFollowTheCurrentLanguage() => Run(BackpackLabelSteps());

    private static IEnumerator BackpackLabelSteps()
    {
        yield return LoadLogin();
        var language = GameModule.LocalizationModule.CurrentLanguage;
        try
        {
            // #343 明确了两种语言的成文，不带格式参数。
            foreach (var (locale, title, expand) in new[]
            {
                (LocalAreaType.CN, "仓库背包", "扩容"),
                (LocalAreaType.EN, "Backpack", "Expand")
            })
            {
                GameModule.LocalizationModule.SetLanguage(locale);
                Assert.That(G.R(51000001), Is.EqualTo(title));
                Assert.That(G.R(51000300), Is.EqualTo(expand));
            }
        }
        finally
        {
            GameModule.LocalizationModule.SetLanguage(language);
        }
    }

    /// <summary>
    /// GM 离线棋盘用受控配置核对处置按钮与背包面板（处置与背包的兑现时机、拒绝提示由 GameClientTests 的
    /// <c>SaleGoldLandsLaterWhileUndoAndDeleteShowAtOnce</c>、<c>DisposalRejectionsShowTheirTips</c> 覆盖）：
    /// 出售、撤销、删除按钮按选中与处置记录显隐，各点一次生效；背包面板的格数和扩容价取自传入的规则配置（初始 1 格、上限 3 格）。
    /// </summary>
    [UnityTest]
    public IEnumerator DisposalLandsSaleGoldAndBackpackUpdatesAtOnce() => Run(DisposalLandsSaleGoldAndBackpackUpdatesAtOnceSteps());

    private static IEnumerator DisposalLandsSaleGoldAndBackpackUpdatesAtOnceSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = DisposalRules(production);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int sellCell = config.SellCell, deleteCell = config.DeleteCell;
            int sold = session.State.Cells[sellCell];
            Assert.That(Exists("m_btnSell"), Is.False, "没有选中时不显示出售按钮");
            Assert.That(Exists("m_btnUndo"), Is.False, "没有处置过时不显示撤销按钮");
            Assert.That(Shown("m_textBagCount"), Is.EqualTo("0/1"), "受控背包只解锁一格");

            // 出售：选中可出售的棋子出现出售按钮，点一次；表现落地后出售按钮换成撤销按钮。
            yield return Tap(sellCell);
            Assert.That(Find("m_btnSell").GetComponent<Button>().IsInteractable(), Is.True, "出售棋子显示出售按钮");
            Assert.That(Exists("m_btnDelete"), Is.False, "出售棋子不显示删除按钮");
            yield return Capture("gm-offline-sell-selected");
            yield return ClickDetailButton(Find("m_btnSell"));
            Assert.That(session.State.Cells[sellCell], Is.Zero, "点一次出售就生效");
            yield return WaitForPresentation(session);
            Assert.That(Find("m_tfChoose", active: false).activeSelf, Is.False, "出售后选中框隐藏");
            Assert.That(Exists("m_btnSell"), Is.False, "出售后不再显示出售按钮");
            Assert.That(Find("m_btnUndo").GetComponent<Button>().IsInteractable(), Is.True, "出售落地后显示撤销按钮");
            yield return Capture("gm-offline-sold-undo-button");

            // 撤销：点一次棋子回到原格，撤销按钮隐藏。
            yield return ClickDetailButton(Find("m_btnUndo"));
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sold), "点一次撤销就生效");
            AssertBoard(session.State);
            Assert.That(Exists("m_btnUndo"), Is.False, "撤销后记录用掉");
            Assert.That(Exists("m_textInfoTitle"), Is.False, "没有选中也没有处置记录时信息栏不显示标题");

            // 删除：选中可删除的棋子出现删除按钮，点一次。
            yield return Tap(deleteCell);
            Assert.That(Find("m_btnDelete").GetComponent<Button>().IsInteractable(), Is.True, "删除棋子显示删除按钮");
            Assert.That(Exists("m_btnSell"), Is.False, "删除棋子不显示出售按钮");
            yield return ClickDetailButton(Find("m_btnDelete"));
            Assert.That(session.State.Cells[deleteCell], Is.Zero, "点一次删除就生效");

            // 背包面板：列出到上限为止的 3 格，第 1 格有棋子，只有下一格显示扩容价；扩容后下一格换成下一档价格。
            yield return DragToBag(sellCell);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sold }));
            Assert.That(Shown("m_textBagCount"), Is.EqualTo("1/1"));
            yield return ClickDetailButton(Find("m_btnBag"));
            yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包面板");
            yield return WaitForIcons(session);
            Assert.That(Exists($"MergeBagSlot{rules.Settings.BackpackMaxSlots}"), Is.False, "格数取规则配置的上限");
            AssertBag(session);
            Assert.That(BagSlot(1, "m_textExpandPrice").GetComponent<Text>().text,
                Is.EqualTo(rules.BackpackExpandPrices[2].ToString()));
            yield return CaptureSettled("gm-offline-bag-stored");
            yield return Click(BagSlot(1, "m_btnExpand").gameObject);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            AssertBag(session);
            Assert.That(BagSlot(2, "m_textExpandPrice").GetComponent<Text>().text,
                Is.EqualTo(rules.BackpackExpandPrices[3].ToString()));
            yield return CaptureSettled("gm-offline-bag-expanded");
            yield return Click(Find("m_btnCloseBag"));
            Assert.That(Shown("m_textBagCount"), Is.EqualTo("1/2"));
            yield return ClickDetailButton(Find("m_btnBag"));
            yield return WaitFor(() => Exists("MergeBagSlot0"), "重新打开背包");
            yield return WaitForIcons(session);
            yield return ClickDetailButton(BagSlot(2, "m_btnExpand"));
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(3));
            AssertBag(session);
            int firstEmpty = session.State.States.ToList().IndexOf(CellState.Empty);
            yield return ClickDetailButton(BagSlot(0, "m_btnPiece"));
            Assert.That(session.State.Cells[firstEmpty], Is.EqualTo(sold), "取回首个空格");
            Assert.That(session.State.Backpack, Is.Empty);
            AssertBag(session);
            Assert.That(GameModule.UIModule.GetAndCloseTopWindow((int)UILayer.System), Is.True, "Esc 关闭背包");
            yield return WaitFor(() => !Exists("m_btnCloseBag"), "Esc 回到棋盘");
            Assert.That(Shown("m_textBagCount"), Is.EqualTo("0/3"));
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 局部刷新-背包面板只改变化的格：第 1 格放哨兵图后扩容、再入包一个棋子，第 1 格的哨兵图一直在，新入包的第 2 格显示它的图标；
    /// 取出第 1 格后剩下的棋子挪到第 1 格，按新的背包重新显示。
    /// </summary>
    [UnityTest]
    public IEnumerator BagRefreshRedrawsOnlyTheSlotsThatChanged() => Run(BagRefreshRedrawsOnlyTheSlotsThatChangedSteps());

    private static IEnumerator BagRefreshRedrawsOnlyTheSlotsThatChangedSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        Sprite sentinel = null;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = DisposalRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int sold = session.State.Cells[config.SellCell];
            int deleted = session.State.Cells[config.DeleteCell];
            yield return DragToBag(config.SellCell);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sold }));
            yield return Click(Find("m_btnBag"));
            yield return WaitFor(() => Exists("MergeBagSlot0"), "打开背包面板");
            yield return WaitForIcons(session);
            sentinel = PutSentinel(BagSlot(0, "m_btnPiece").GetComponent<Image>());

            // 扩容和再入包都刷新背包面板，第 1 格的棋子没变。
            yield return Click(BagSlot(1, "m_btnExpand").gameObject);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            // 面板遮住棋盘，直接提交入包指令，观察已打开面板的局部刷新。
            Assert.That(session.TrySubmit(MergeCommand.StoreToBag(config.DeleteCell), out var rejection) &&
                rejection == MergeRejection.None, Is.True, "再放一件进背包");
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sold, deleted }));
            string deletedIcon = TbMergePieceConfig.DataMap[deleted].Icon;
            var second = BagSlot(1, "m_btnPiece").GetComponent<Image>();
            yield return WaitFor(() => second.sprite != null && second.sprite.name == deletedIcon, "新入包的第 2 格显示它的图标");
            yield return null;
            Assert.That(BagSlot(0, "m_btnPiece").GetComponent<Image>().sprite, Is.SameAs(sentinel), "没变的第 1 格没有被重新显示");

            // 取出第 1 格：剩下的棋子挪到第 1 格，第 1 格换图，第 2 格变空。
            yield return Click(BagSlot(0, "m_btnPiece").gameObject);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { deleted }));
            yield return WaitForIcons(session);
            AssertBag(session);
            yield return Click(Find("m_btnCloseBag"));
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>
    /// GM 离线棋盘用受控配置（第 1 天一单，见 <see cref="OrderRules"/>）完成第 1 天并换天：订单卡完成动画播完后消失，
    /// 进度卡变为可领取，奖励弹窗按传入的日奖励显示，领取表现播完后显示新一天的订单和解开的遮罩。
    /// 换天后的进度随 GM 存档读回；清空后从第 1 天重新开始。
    /// 落地前后的订单卡、金币、进度卡与领取表现期间不可操作由 GameClientTests 的 <c>OrderCardStaysUntilItsCompletionLands</c>、
    /// <c>ProgressCardBecomesClaimableAfterTheLastOrderLands</c>、<c>DayAdvanceShowsAfterTheNewDayPopup</c> 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopup() =>
        Run(GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopupSteps());

    private static IEnumerator GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopupSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var rules = OrderRules(production, oneOrderFirstDay: true).Rules;
            Assert.That(rules.Orders.Keys.Intersect(production.Orders.Keys), Is.Empty, "受控订单不在正式订单表里");
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(session.State.Day, Is.EqualTo(MergeGame.FirstDay));
            AssertOrderBar(session);
            Assert.That(ProgressClaimable(), Is.False, "订单没有全部完成时进度卡不可领取");
            yield return Capture("gm-offline-orders-day1");

            yield return CompleteDayAndClaim(session, "gm-offline");

            // 换天后的进度随 GM 存档保存，重新打开仍是第 2 天。
            var claimed = session.State;
            yield return Click(Find("m_btnSave"));
            yield return Click(Find("m_btnCloseBoard"));
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            s_sessionType.GetMethod("Load").Invoke(session, null);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            Assert.That(session.State.Day, Is.EqualTo(claimed.Day));
            Assert.That(session.State.OrderDone, Is.EqualTo(claimed.OrderDone));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);

            // 清空后从第 1 天重新开始：订单栏换回第 1 天的订单。
            yield return Click(Find("m_btnClear"));
            yield return Click(Find("m_btnClear"));
            yield return WaitForIcons(session);
            Assert.That(session.State.Day, Is.EqualTo(MergeGame.FirstDay), "清空后回到第 1 天");
            Assert.That(session.State.OrderDone, Is.All.False, "清空后第 1 天的订单都没完成");
            Assert.That(session.State.Cells, Is.EqualTo(rules.InitialBoard.Select(cell => cell.PieceId)), "清空后回到传入规则的初始棋盘");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// GM 表的 <c>merge_put_orders</c> 快捷项（触屏设备走完一天、领日奖励用）：按订单顺序在空格上摆出在场订单还缺的棋子，
    /// 已凑齐时再执行不多摆；交付一单后再执行，补上共用棋子被扣掉的那一单。受控配置见 <see cref="OrderRules"/>（大单 a×2+b，小单 a）。
    /// </summary>
    [UnityTest]
    public IEnumerator GmQuickItemPutsTheMissingOrderPiecesOfTheDay() =>
        Run(GmQuickItemPutsTheMissingOrderPiecesOfTheDaySteps());

    private static IEnumerator GmQuickItemPutsTheMissingOrderPiecesOfTheDaySteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var (rules, big, small) = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var row = TbGmConfig.DataList.Single(item => item.GmOrder == "merge_put_orders");
            var wanted = big.Requirements.Select(need => need.PieceId).ToHashSet();
            // 只数订单要的棋子：自动发射器空闲时会往空格补别的棋子。
            int Placed() => session.State.Cells.Count(wanted.Contains);
            bool Deliverable(MergeOrder order) => MergeGame.OrderProgress(rules, session.State, order.Id).Deliverable;

            int before = Placed();
            Assert.That(Deliverable(big) || Deliverable(small), Is.False, "开局两单都凑不齐");
            ClientGM.Instance.HandleClientGm(row.GmOrder);
            Assert.That(Placed() - before, Is.EqualTo(3), "大单缺 a×2、b×1，小单与它共用 a，只摆 3 个");
            Assert.That(Deliverable(big) && Deliverable(small), Is.True, "两单各自凑齐");
            yield return WaitForPresentation(session);
            Assert.That(Find(Find("MergeOrder0"), "m_btnDeliver").activeSelf, Is.True, "凑齐后订单卡显示交付按钮");

            ClientGM.Instance.HandleClientGm(row.GmOrder);
            Assert.That(Placed() - before, Is.EqualTo(3), "都凑齐时再执行不多摆");

            Assert.That(session.TrySubmit(MergeCommand.DeliverOrder(big.Id), out var delivered) &&
                        delivered == MergeRejection.None, Is.True, "交付大单");
            Assert.That(Deliverable(small), Is.False, "大单扣走了共用的 a");
            ClientGM.Instance.HandleClientGm(row.GmOrder);
            Assert.That(Deliverable(small), Is.True, "再执行补上小单的 a");
            yield return WaitForPresentation(session);
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 遮罩上的解锁日和奖励数量读的是传入的规则配置：两组受控配置（见 <see cref="MaskRules"/>）把一个经营日遮罩格的解锁日、
    /// 一个奖励遮罩格的奖励数量改成与正式表不同、两组之间也不同的值，棋盘页各自显示受控值。
    /// </summary>
    [UnityTest]
    public IEnumerator MaskUnlockDayAndRewardCountFollowTheRulesPassedIn() =>
        Run(MaskUnlockDayAndRewardCountFollowTheRulesPassedInSteps());

    private static IEnumerator MaskUnlockDayAndRewardCountFollowTheRulesPassedInSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            foreach (int offset in new[] { 3, 6 })
            {
                var config = MaskRules(production, offset);
                var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
                s_sessionField.SetValue(null, session);
                GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
                yield return OpenBoard(session);
                Assert.That(CellNode(config.DayCell, "m_goDayMask").activeInHierarchy, Is.True, "经营日遮罩显示解锁日");
                Assert.That(CellNode(config.DayCell, "m_imgMaskMotif").activeInHierarchy, Is.False, "解锁日不叠音乐图案");
                var patterns = new[] { "MelodyBoardMic", "MelodyBoardNote", "MelodyBoardVinyl" };
                var board = config.Rules.InitialBoard;
                var normal = Enumerable.Range(0, board.Count).Where(i => board[i].State == CellState.NormalMask).ToArray();
                Assert.That(normal, Is.Not.Empty);
                var motifs = Enumerable.Range(0, board.Count)
                    .Select(i => CellNode(i, "m_imgMaskMotif").GetComponent<Image>()).ToArray();
                Assert.That(Enumerable.Range(0, board.Count).Where(i => motifs[i].isActiveAndEnabled),
                    Is.EqualTo(normal), "每个普通遮罩格都显示音乐图案，其他格不显示");
                foreach (int i in normal)
                    Assert.That(motifs[i].sprite?.name, Is.EqualTo(patterns[(board[i].X + board[i].Y) % patterns.Length]),
                        $"第 {i} 格沿对角线交替显示音乐图案");
                Assert.That(EnabledGraphic<Text>(CellNode(config.DayCell, "m_textUnlockDay")).text,
                    Is.EqualTo(config.UnlockDay.ToString()), $"受控解锁日（偏移 {offset}）");
                Assert.That(EnabledGraphic<Text>(CellNode(config.RewardCell, "m_textRewardCount")).text,
                    Is.EqualTo(config.RewardCount.ToString()), $"受控奖励数量（偏移 {offset}）");
                yield return Capture($"gm-offline-controlled-masks-{offset}");
                yield return Click(Find("m_btnCloseBoard"));
                yield return WaitFor(() => !Exists("MergeCell0"), "关闭棋盘页");
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 在正式配置上只改两格：第一个经营日遮罩格的解锁日、第一个有奖励图标的奖励遮罩格的首项奖励数量，各加 <paramref name="offset"/>。
    /// </summary>
    private static (MergeRules Rules, int DayCell, int UnlockDay, int RewardCell, int RewardCount) MaskRules(
        MergeRules production, int offset)
    {
        var cells = production.InitialBoard;
        int dayCell = Enumerable.Range(0, cells.Count).First(index => cells[index].State == CellState.DayMask);
        int rewardCell = Enumerable.Range(0, cells.Count).First(index => cells[index].State == CellState.RewardMask &&
            !string.IsNullOrEmpty(TbMergeInitialBoardConfig.DataMap[cells[index].Id].RewardIcon));
        int unlockDay = cells[dayCell].UnlockDay + offset;
        var first = cells[rewardCell].Rewards[0];
        int rewardCount = first.Count + offset;
        var rewards = cells[rewardCell].Rewards.Skip(1).Prepend(new RewardEntry(first.Type, first.PieceId, rewardCount))
            .ToArray();
        var changed = cells.Select((cell, index) =>
            index == dayCell ? new MergeInitialCell(cell.Id, cell.X, cell.Y, cell.PieceId, cell.State, unlockDay, cell.Rewards) :
            index == rewardCell ? new MergeInitialCell(cell.Id, cell.X, cell.Y, cell.PieceId, cell.State, cell.UnlockDay, rewards) :
            cell).ToArray();
        var tables = ControlledTables(production, $"mask-test-{offset}");
        tables.InitialCells = changed;
        return (MergeRules.FromTables(tables), dayCell, unlockDay, rewardCell, rewardCount);
    }

    /// <summary>
    /// 订单表现播到一半、第二张订单卡正在滑动补位时读档：没播完的奖励飞行被丢弃，订单栏按读回的状态重新显示，
    /// 补位滑动不再继续播，订单卡停在完成动画终点（缩放回 1）。表现任务丢弃、显示参数按完整状态重建与再交付由 GameClientTests 的
    /// <c>RestoreDropsTasksAndRebuildsOrdersFromTheFullState</c> 覆盖。
    /// </summary>
    [UnityTest]
    public IEnumerator RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullState() =>
        Run(RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullStateSteps());

    private static IEnumerator RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullStateSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            PutOrderPieces(session, config.Big);
            PutOrderPieces(session, config.Small);
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnSave"));

            // 交付第一张订单卡：它消失后第二张卡向左滑动补位。
            yield return Click(Find(Find("MergeOrder0"), "m_btnDeliver"));
            yield return WaitFor(() => !Exists("MergeOrder0"), "完成动画播完后订单卡从栏里消失", 30);
            var sliding = (RectTransform)Find("MergeOrder1").transform;
            yield return null;
            float midway = sliding.anchoredPosition.x;
            yield return null;
            Assert.That(sliding.anchoredPosition.x, Is.Not.EqualTo(midway), "第二张卡正在滑动补位");

            s_sessionType.GetMethod("Load").Invoke(session, null);
            yield return null;
            Assert.That(FlyingIcons(), Is.Empty, "没播完的飞行表现被丢弃：两个飞行层都没有飞行图标");
            AssertOrderBar(session);
            var cards = OrderCards();
            var settled = cards.Select(card => ((RectTransform)card).anchoredPosition.x).ToArray();
            for (int frame = 0; frame < 5; frame++)
            {
                yield return null;
                Assert.That(OrderCards().Select(card => ((RectTransform)card).anchoredPosition.x), Is.EqualTo(settled),
                    "重建后订单卡直接就位，不再滑动");
            }
            foreach (var card in cards)
                Assert.That(Find(card.gameObject, "m_rectCard").transform.localScale, Is.EqualTo(Vector3.one), $"{card.name} 没有停在完成动画中途");
            AssertNoRoleFeedbackLeft("恢复后");
            yield return WaitForVisibleOrderRoles("恢复后");
            AssertOrderRoleIdentity(session, "恢复后");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 订单卡滑动补位途中界面连续刷新（每帧点选不同的棋子，界面每次整体重算）：卡片不从头重开滑动，
    /// 到达前一张卡原来位置的用时与不刷新时相同。先不刷新交付一次量出用时，读档回到交付之前，再边刷新边交付一次。
    /// </summary>
    [UnityTest]
    public IEnumerator RefreshingWhileAnOrderCardSlidesKeepsItsArrivalTime() =>
        Run(RefreshingWhileAnOrderCardSlidesKeepsItsArrivalTimeSteps());

    private static IEnumerator RefreshingWhileAnOrderCardSlidesKeepsItsArrivalTimeSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            PutOrderPieces(session, config.Big);
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnSave"));
            int first = UnrelatedCell(session);
            int second = UnrelatedCell(session, first);
            // 临时奖励仓入口出现时订单卡会右移，等第一张卡停稳再记它的位置。
            var card = (RectTransform)Find("MergeOrder0").transform;
            float front = float.NaN;
            yield return WaitFor(() => front == (front = card.anchoredPosition.x), "第一张订单卡停稳");
            Time.timeScale = 0.2f;

            // 交付第一张订单卡：它消失后第二张卡向左滑动补位，量到达原位用了多久（游戏时间）；超过 limit 停止刷新。
            float seconds = 0f;
            IEnumerator DeliverAndTimeTheSlide(bool refresh, float limit)
            {
                using var trace = new SlideTrace((RectTransform)Find("MergeOrder1").transform);
                yield return Click(Find(Find("MergeOrder0"), "m_btnDeliver"));
                yield return WaitFor(() =>
                {
                    trace.Sample();
                    return !Exists("MergeOrder0");
                }, "完成动画播完后订单卡从栏里消失", 30);
                var sliding = (RectTransform)Find("MergeOrder1").transform;
                Assert.That(sliding.anchoredPosition.x, Is.Not.EqualTo(front), "第二张卡正在滑动补位");
                bool depot = Exists("MergeRewardDepot");
                Assert.That(depot, Is.False, "滑动开始时仓入口还没出现" + trace.Report(!depot));
                float start = Time.time;
                for (int i = 0; !Mathf.Approximately(sliding.anchoredPosition.x, front) && Time.time - start < limit; i++)
                {
                    yield return refresh ? Tap(i % 2 == 0 ? first : second) : null;
                    trace.Sample();
                }
                seconds = Time.time - start;
                Assert.That(sliding.anchoredPosition.x, Is.EqualTo(front).Within(0.01f),
                    $"{(refresh ? "边刷新" : "不刷新")}：第二张卡在 {limit} 秒内滑到第一张卡原来的位置" +
                    trace.Report(Mathf.Abs(sliding.anchoredPosition.x - front) <= 0.01f));
            }

            yield return DeliverAndTimeTheSlide(false, 5f);
            float alone = seconds;
            s_sessionType.GetMethod("Load").Invoke(session, null);
            yield return null;
            Assert.That(session.State.OrderDone, Is.All.False, "读回交付之前的进度");
            yield return WaitForIcons(session);
            // 从头重开时每帧刷新都让卡片停不下来；容差取四分之一用时，吸收帧间隔。
            yield return DeliverAndTimeTheSlide(true, alone * 2);
            Assert.That(seconds, Is.LessThanOrEqualTo(alone * 1.25f), "刷新没有让滑动从头重开");
            Time.timeScale = savedTimeScale;
            yield return WaitForPresentation(session);
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 奖励弹窗还开着时切到后台：弹窗关掉，没播完的换天表现被丢弃，界面直接是新一天的订单和解开的遮罩，棋盘可以操作。
    /// </summary>
    [UnityTest]
    public IEnumerator PausingUnderTheRewardPopupRebuildsTheNextDayFromTheFullState() =>
        Run(PausingUnderTheRewardPopupRebuildsTheNextDayFromTheFullStateSteps());

    private static IEnumerator PausingUnderTheRewardPopupRebuildsTheNextDayFromTheFullStateSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, OrderRules(production).Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int day = session.State.Day;
            yield return DeliverDayAndOpenRewardPopup(session);
            Assert.That(Shown("m_textDay"), Is.EqualTo(day.ToString()),
                "点领取前顶栏还是前一天");

            SimulatePause(true);
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "切后台时奖励弹窗关掉");
            Assert.That(session.State.Day, Is.EqualTo(day + 1));
            yield return WaitForIcons(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            Assert.That(OrderCards(), Has.Length.EqualTo(session.Rules.Days[day].OrderIds.Count), "直接显示新一天的订单");
            foreach (var card in OrderCards())
                Assert.That(Find(card.gameObject, "m_rectCard").transform.localScale, Is.EqualTo(Vector3.one), $"{card.name} 不播入场");
            Assert.That(Exists("MergeRewardDepot"), Is.EqualTo(session.State.RewardDepot.Count > 0));
            var before = session.State;
            var move = FirstMove(session);
            yield return Drag(move.Source, move.Target);
            Assert.That(session.State, Is.Not.SameAs(before), "重建后棋盘可以操作");
            yield return Click(Find("m_btnCloseBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>
    /// 奖励弹窗还开着时关掉棋盘页：弹窗一起关掉，没播完的换天表现被丢弃；
    /// 重新打开按完整状态重建，直接是新一天的订单和解开的遮罩，棋盘可以操作。
    /// </summary>
    [UnityTest]
    public IEnumerator ClosingTheBoardUnderTheRewardPopupRebuildsTheNextDayFromTheFullState() =>
        Run(ClosingTheBoardUnderTheRewardPopupRebuildsTheNextDayFromTheFullStateSteps());

    private static IEnumerator ClosingTheBoardUnderTheRewardPopupRebuildsTheNextDayFromTheFullStateSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, OrderRules(production).Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return DeliverDayAndOpenRewardPopup(session);

            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)) && !Exists("MergeCell0"),
                "棋盘页关闭时奖励弹窗一起关掉");
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            yield return null;
            Assert.That(Exists(nameof(MergeRewardPopupUI)), Is.False, "重建后不再弹奖励弹窗");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            Assert.That(Exists("MergeRewardDepot"), Is.EqualTo(session.State.RewardDepot.Count > 0));
            var before = session.State;
            var move = FirstMove(session);
            yield return Drag(move.Source, move.Target);
            Assert.That(session.State, Is.Not.SameAs(before), "重建后棋盘可以操作");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            DeleteGmSaves(slot);
        }
    }

    /// <summary>用 GM 指令把订单要的棋子按需求数量摆到空格上；棋盘上的空格要够摆。</summary>
    private static void PutOrderPieces(IMergeBoardSession session, MergeOrder order)
    {
        foreach (var need in order.Requirements)
        {
            for (int i = 0; i < need.Count; i++)
                Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, need.PieceId, 0), out var put) &&
                    put == MergeRejection.None, Is.True, "GM 把订单要的棋子摆到空格上");
        }
    }

    /// <summary>订单此刻应有的内容：当前需求和交付得到的全部奖励。</summary>
    private static MergeOrder CurrentOrder(IMergeBoardSession session, int orderId) => new MergeOrder(orderId,
        MergeOrders.Needs(session.Rules, session.State, orderId), MergeOrders.Rewards(session.Rules, session.State, orderId));

    /// <summary>不经过订单卡，直接交付当天的全部订单，等进度卡变为可领取后点它，停在奖励弹窗打开的时刻。</summary>
    private static IEnumerator DeliverDayAndOpenRewardPopup(IMergeBoardSession session)
    {
        int day = session.State.Day;
        foreach (int orderId in session.Rules.Days[day - 1].OrderIds)
        {
            PutOrderPieces(session, CurrentOrder(session, orderId));
            Assert.That(session.TrySubmit(MergeCommand.DeliverOrder(orderId), out var delivered) &&
                delivered == MergeRejection.None, Is.True);
        }
        yield return WaitFor(ProgressClaimable, "订单动画全部结束后进度卡变为可领取", 30);
        yield return Click(Find("m_btnProgressGift"));
        bool final = day == session.Rules.Days.Count;
        Assert.That((session.State.Day, session.State.AllDaysCompleted), Is.EqualTo((final ? day : day + 1, final)),
            "领取时逻辑立即换天，最后一个配置日为全部完成");
        yield return WaitFor(() => Exists(nameof(MergeRewardPopupUI)), "弹出奖励弹窗");
    }

    /// <summary>
    /// 在正式配置上改出订单与日奖励（与正式数值不同，用来证明订单栏、进度卡和奖励弹窗读的是传入的配置）：
    /// 把前 4 个普通遮罩格清空用来摆棋子。第 1 天两单：Big 要棋子 A×2 和棋子 B×1，给 9 金币和 1 个棋子 C；
    /// Small 要棋子 A×1，给 3 金币。第 1 天的日奖励是 4 钻石、2 个棋子 C、6 体力。第 2 天一单，要棋子 B×2，给 6 金币。
    /// 订单 ID 接在正式订单表后面；棋子取正式棋子表里的 1 级普通产品（优先取初始棋盘上没有的），图标照常显示。
    /// 订单金币单价 3，都是 1 级棋子，所以每件值 3 金币。
    /// </summary>
    /// <param name="oneOrderFirstDay">第 1 天只有 Small 一单。</param>
    /// <param name="shop">商城配置；不传时照正式配置。</param>
    /// <param name="extraFirstDayOrder">第 1 天在 Big、Small 后面再加第三单 Extra：要棋子 B×1，给 3 金币。</param>
    private static (MergeRules Rules, MergeOrder Big, MergeOrder Small) OrderRules(MergeRules production,
        bool oneOrderFirstDay = false, MergeShopSettings shop = null, bool extraFirstDayOrder = false)
    {
        var cells = production.InitialBoard;
        var emptied = Enumerable.Range(0, cells.Count).Where(index => cells[index].State == CellState.NormalMask).Take(4).ToArray();
        Assert.That(emptied, Has.Length.EqualTo(4), "初始棋盘上有 4 个普通遮罩格可以清空");
        var changed = cells.Select((cell, index) => emptied.Contains(index)
            ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
            : cell).ToArray();
        var onBoard = changed.Select(cell => cell.PieceId).ToHashSet();
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product && piece.Level == 1)
            .OrderBy(piece => onBoard.Contains(piece.Id)).ThenBy(piece => piece.Id).Take(3).Select(piece => piece.Id).ToArray();
        int a = products[0], b = products[1], c = products[2];
        int firstId = production.Orders.Keys.Max() + 1;
        var big = new MergeOrder(firstId, new[] { new PieceCount(a, 2), new PieceCount(b, 1) },
            new[] { new RewardEntry(RewardType.Piece, c, 1) });
        var small = new MergeOrder(firstId + 1, new[] { new PieceCount(a, 1) }, Array.Empty<RewardEntry>());
        var next = new MergeOrder(firstId + 2, new[] { new PieceCount(b, 2) }, Array.Empty<RewardEntry>());
        var extra = new MergeOrder(firstId + 3, new[] { new PieceCount(b, 1) }, Array.Empty<RewardEntry>());
        var days = new[]
        {
            new MergeDay(1, new[]
            {
                new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, c, 2),
                new RewardEntry(RewardType.Stamina, 0, 6)
            }, oneOrderFirstDay ? new[] { small.Id } : extraFirstDayOrder ? new[] { big.Id, small.Id, extra.Id } : new[] { big.Id, small.Id }),
            new MergeDay(2, new[] { new RewardEntry(RewardType.Gold, 0, 9) }, new[] { next.Id })
        };
        var tables = ControlledTables(production, "order-test");
        var defaults = production.Settings;
        tables.Settings = BagSettings(defaults, defaults.BackpackInitialSlots, defaults.BackpackMaxSlots, defaults.InitialDiamond,
            orderGold: 3);
        tables.InitialCells = changed;
        tables.Orders = extraFirstDayOrder ? new[] { big, small, next, extra } : new[] { big, small, next };
        tables.Days = days;
        tables.Shop = shop ?? production.Shop;
        return (MergeRules.FromTables(tables), big, small);
    }

    /// <summary>
    /// 完成当前经营日的全部订单并领取日奖励，沿途核对订单栏、进度卡和奖励弹窗。在线、断网续玩和 GM 离线共用。
    /// 需求棋子用 GM 指令摆到空格（最后一单的第一个棋子再放进背包，走一次从背包扣）；要求棋盘上至少有一个空格。
    /// 订单完成动画落地前的订单卡、金币与进度卡由 GameClientTests 的 <c>OrderCardStaysUntilItsCompletionLands</c> 覆盖。
    /// <paramref name="beforeClaim"/> 在日程拍照或点可领取的进度卡之前运行（断网续玩用它放行网络，见调用处）。
    /// </summary>
    internal static IEnumerator CompleteDayAndClaim(IMergeBoardSession session, string prefix,
        Func<IEnumerator> beforeClaim = null)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        var orderIds = rules.Days[day - 1].OrderIds;
        bool final = day == rules.Days.Count;
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        AssertOrderBar(session);
        for (int index = 0; index < orderIds.Count; index++)
        {
            var order = CurrentOrder(session, orderIds[index]);
            bool last = index == orderIds.Count - 1;
            bool bagged = false;
            foreach (var need in order.Requirements)
            {
                for (int i = 0; i < need.Count; i++)
                {
                    int cell = session.State.States.ToList().IndexOf(CellState.Empty);
                    Assert.That(cell, Is.GreaterThanOrEqualTo(0), "棋盘上有空格摆订单要的棋子");
                    Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, need.PieceId, 0), out var put) &&
                        put == MergeRejection.None, Is.True, "GM 摆出订单要的棋子");
                    if (!last || bagged)
                        continue;
                    yield return WaitForPresentation(session);
                    yield return DragToBag(cell);
                    Assert.That(session.State.Backpack, Does.Contain(need.PieceId), "棋子放进了背包");
                    bagged = true;
                }
            }
            yield return WaitForPresentation(session);

            // 凑齐后出现交付按钮，这张卡排到最前面。
            var card = Find($"MergeOrder{index}").transform;
            var button = Find(card.gameObject, "m_btnDeliver");
            Assert.That(button.activeSelf, Is.True, $"订单 {order.Id} 凑齐后显示交付按钮");
            yield return WaitForPlacement();
            yield return WaitFor(() => OrderCards().All(other => other == card ||
                    ((RectTransform)other).anchoredPosition.x > ((RectTransform)card).anchoredPosition.x),
                "可交付的订单排在最前面");
            if (index == 0)
                yield return Capture($"{prefix}-order-deliverable");

            var before = session.State;
            yield return Click(button);
            Assert.That(session.State.OrderDone[index], Is.True, "交付在逻辑上立即完成");
            Assert.That(session.State.Gold, Is.EqualTo(before.Gold + rules.Settings.OrderGoldPerLevelOne *
                order.Requirements.Sum(need => need.Count << (rules.Pieces[need.PieceId].Level - 1))), "订单的金币按棋子等级算");
            foreach (var need in order.Requirements)
                Assert.That(session.State.Cells.Count(piece => piece == need.PieceId) +
                    session.State.Backpack.Count(piece => piece == need.PieceId),
                    Is.EqualTo(before.Cells.Count(piece => piece == need.PieceId) +
                        before.Backpack.Count(piece => piece == need.PieceId) - need.Count), "按需求数量扣掉棋子");
            yield return WaitFor(() => !Exists($"MergeOrder{index}"), "完成动画播完后订单卡从栏里消失", 30);
            yield return WaitForPresentation(session);
            yield return WaitForPlacement();
            yield return CloseAssistPopup();
            AssertOrderBar(session);
        }

        if (rules.Schedules.TryGetValue(day, out var schedule))
        {
            Assert.IsFalse(session.State.DayRewardReady, "活动日拍照前不能领取");
            if (beforeClaim != null) yield return beforeClaim();
            yield return PlayStep(session, MergeCommand.RecordSchedulePhoto(day, schedule.Choices[0], PhotoInk(schedule)));
            Assert.IsTrue(MergeGame.HasPendingPhoto(session.State));
            var photographed = session.State;
            yield return PlayStep(session, MergeCommand.ClaimDayReward());
            Assert.AreEqual((final ? day : day + 1, final), (session.State.Day, session.State.AllDaysCompleted));
            Assert.AreEqual(photographed.Diamond + rules.Days[day - 1].Rewards
                .Where(r => r.Type == RewardType.Diamond).Sum(r => r.Count), session.State.Diamond);
            CollectionAssert.AreEqual(photographed.Photos, session.State.Photos);
            AssertOrderBar(session);
            AssertTopBar(session.State);
            yield break;
        }
        Assert.That(final, Is.False, "下面核对换天；没有日程的最后一天由进度弹窗的用例覆盖");
        Assert.That(session.State.DayRewardReady, Is.True, "当天订单全部完成后日奖励可领取");
        yield return WaitFor(ProgressClaimable, "最后一单的订单动画结束后进度卡变为可领取", 30);
        Assert.That(OrderCards(), Is.Empty);
        Assert.That(Find(Find("MergeProgressCard"), "TXT_tishi").GetComponent<Text>().text, Is.EqualTo(G.R(Texts.DayDone)));
        yield return WaitFor(() => Find("m_goProgressAllDone").transform.localScale.x > 0.99f, "完成长条展开完毕");
        var claimGlow = Find(Find("MergeProgressCard"), "m_goProgressGlow");
        Assert.That(claimGlow.activeInHierarchy, Is.True, "进度卡可领取时礼包发光");
        yield return WaitFor(() => Particles(claimGlow) > 0, "礼包发光粒子在播放", 1);
        yield return Capture($"{prefix}-day-reward-entry");
        // 未领取期间棋盘照常可用。
        var idle = session.State;
        var move = FirstMove(session);
        yield return Drag(move.Source, move.Target);
        Assert.That(session.State, Is.Not.SameAs(idle), "未领取日奖励时棋盘照常可用");
        yield return WaitForPresentation(session);
        if (beforeClaim != null)
            yield return beforeClaim();

        var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
        var ready = session.State;
        var rewards = rules.Days[day - 1].Rewards;
        yield return Click(Find("m_btnProgressGift"));
        var advanced = session.State;
        Assert.That(advanced.Day, Is.EqualTo(day + 1), "领取时逻辑立即换天");
        Assert.That(advanced.OrderDone, Is.EqualTo(new bool[rules.Days[day].OrderIds.Count]), "装入新一天的订单");
        Assert.That(advanced.Diamond, Is.EqualTo(ready.Diamond + rewards.Where(reward => reward.Type == RewardType.Diamond)
            .Sum(reward => reward.Count)), "日奖励的资源取日奖励表");
        Assert.That(advanced.RewardDepot.Count, Is.EqualTo(ready.RewardDepot.Count + rewards
            .Where(reward => reward.Type == RewardType.Piece).Sum(reward => reward.Count)), "日奖励的棋子进临时奖励仓");
        foreach (int cell in unlocking)
            Assert.That(advanced.States[cell], Is.EqualTo(rules.CellStates[CellState.DayMask].NextState),
                "到解锁日的经营日遮罩变成格子状态表配置的下一状态");
        yield return WaitFor(() => Exists(nameof(MergeRewardPopupUI)), "弹出奖励弹窗");
        yield return WaitFor(() => Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(item => item.name == "MergePopupReward" && item.activeInHierarchy)
                .Select(item => Find(item, "m_imgIcon").GetComponent<Image>().sprite.name).OrderBy(icon => icon)
                .SequenceEqual(rewards.Select(RewardIcon).OrderBy(icon => icon)), "奖励弹窗图标加载完成");

        // 点领取前：棋盘不可操作，界面还停在前一天。
        Assert.That(Find("m_tmpCalendarDay").GetComponent<TextMeshProUGUI>().text, Is.EqualTo(day.ToString()), "弹窗显示刚完成的经营日");
        var shown = Resources.FindObjectsOfTypeAll<GameObject>()
            .Where(item => item.name == "MergePopupReward" && item.activeInHierarchy).ToArray();
        Assert.That(shown.Select(item => (Find(item, "m_imgIcon").GetComponent<Image>().sprite.name,
                Find(item, "m_textCount").GetComponent<Text>().text)),
            Is.EquivalentTo(rewards.Select(reward => (RewardIcon(reward), reward.Count.ToString()))),
            "弹窗展示本次日奖励的图标和数量");
        var blocked = FirstMove(session);
        yield return Drag(blocked.Source, blocked.Target, covered: true);
        yield return Tap(blocked.Source, covered: true);
        Assert.That(session.State, Is.SameAs(advanced), "点领取前棋盘不可操作");
        Assert.That(Shown("m_textDay"), Is.EqualTo(day.ToString()),
            "点领取前顶栏还是前一天");
        Assert.That(OrderCards(), Is.Empty, "点领取前不显示新订单");
        foreach (int cell in unlocking)
            Assert.That(MaskActive(cell), Is.True, "点领取前遮罩还盖着");
        Assert.That(Shown("m_textDiamond"), Is.EqualTo(ready.Diamond.ToString()), "点领取前日奖励还没入账显示");
        yield return WaitFor(() => Find("m_btnClaimReward").GetComponent<Button>().IsInteractable(), "入场播完后可以点领取", 30);
        yield return Capture($"{prefix}-day-reward-popup");

        yield return Click(Find("m_btnClaimReward"));
        yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "点领取后弹窗关闭", 30);
        yield return SkipNewDay();
        // 领取表现与新一天弹窗之后：新一天的订单入场，遮罩解开，棋盘恢复操作。
        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "领取表现播完后显示新一天的订单");
        Assert.That(claimGlow.activeInHierarchy, Is.False, "领取后进度卡不再可领取，礼盒发光隐藏");
        Assert.That(Shown("m_textDay"), Is.EqualTo((day + 1).ToString()));
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        foreach (int cell in unlocking)
            Assert.That(MaskActive(cell), Is.False, "领取表现播完后遮罩解开");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return Capture($"{prefix}-next-day");
        var free = FirstMove(session);
        yield return Drag(free.Source, free.Target);
        Assert.That(session.State, Is.Not.SameAs(advanced), "领取表现播完后棋盘恢复操作");
        yield return WaitForPresentation(session);
    }

    /// <summary>订单栏里的订单卡，不含临时奖励仓和进度卡。</summary>
    internal static Transform[] OrderCards() => Find("m_rectOrderContent").transform.Cast<Transform>()
        .Where(cell => cell.name.StartsWith("MergeOrder") && cell.gameObject.activeSelf).ToArray();

    /// <summary>订单卡上显示着的需求项或奖励项（<c>m_itemRequirement0</c>、<c>1</c>… 或 <c>m_itemReward0</c>、<c>1</c>…），按序号。</summary>
    internal static GameObject[] OrderSlots(GameObject card, string slot) => Enumerable.Range(0, int.MaxValue)
        .TakeWhile(i => Exists(card, $"{slot}{i}")).Select(i => Find(card, $"{slot}{i}"))
        .Where(item => item.activeInHierarchy).ToArray();

    // 订单列表中滚出视口的卡片仍参与排布，裁切在应当位于视口内的节点上单独检查。
    private static T EnabledGraphic<T>(GameObject node) where T : Graphic
    {
        var graphic = node.GetComponent<T>();
        Assert.That(graphic.isActiveAndEnabled, Is.True, $"{node.name} 图形和祖先节点均启用");
        return graphic;
    }

    /// <summary>
    /// 表现全部落地后的订单栏：每个在场订单一张卡（候场的没有），显示当前需求的棋子图标、金币和额外奖励的图标与数量；
    /// 需求数量大于 1 的项显示「已有/需要」；凑齐的订单显示交付按钮并排在凑不齐的前面，同类按当天订单序列从左到右。
    /// </summary>
    internal static void AssertOrderBar(IMergeBoardSession session)
    {
        var state = session.State;
        var rules = session.Rules;
        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var pending = MergeOrders.Active(rules, state);
        var cards = OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).ToArray();
        int Owned(int pieceId) => Enumerable.Range(0, state.Cells.Count).Count(cell => state.Cells[cell] == pieceId &&
            rules.CellStates[state.States[cell]].CanSubmitOrder) + state.Backpack.Count(piece => piece == pieceId);
        // 两个需求项是同一种棋子时，数量合起来算。
        bool Ready(int index) => CurrentOrder(session, orderIds[index]).Requirements.GroupBy(need => need.PieceId)
            .All(need => Owned(need.Key) >= need.Sum(item => item.Count));
        var names = pending.OrderBy(index => Ready(index) ? 0 : 1).ThenBy(index => index).Select(index => $"MergeOrder{index}");
        // 刚解锁的追加单排最前，取决于交付先后，逻辑状态里没有；它在场时这里只核对数量，顺序由 GameClientTests 和 UnlockedOrderCardComesFirst 验。
        bool unlocked = pending.Any(index => rules.Orders[orderIds[index]].AfterOrderId != 0);
        Assert.That(cards.Select(card => card.name), unlocked ? Is.EquivalentTo(names) : Is.EqualTo(names), "订单卡的数量与顺序");
        foreach (int index in pending)
        {
            var order = CurrentOrder(session, orderIds[index]);
            var card = cards.Single(item => item.name == $"MergeOrder{index}");
            Assert.That(Find(card.gameObject, "m_btnDeliver").activeSelf, Is.EqualTo(Ready(index)), $"订单 {order.Id} 的交付按钮");
            var needs = OrderSlots(card.gameObject, "m_itemRequirement");
            Assert.That(needs.Select(item => EnabledGraphic<Image>(Find(item, "m_btnIcon")).sprite.name),
                Is.EqualTo(order.Requirements.Select(need => TbMergePieceConfig.DataMap[need.PieceId].Icon)), $"订单 {order.Id} 的需求");
            for (int i = 0; i < order.Requirements.Count; i++)
            {
                var need = order.Requirements[i];
                if (need.Count == 1)
                    continue;
                var count = EnabledGraphic<Text>(Find(needs[i], "m_textCount"));
                Assert.That(count.text, Is.EqualTo($"{Math.Min(Owned(need.PieceId), need.Count)}/{need.Count}"),
                    $"订单 {order.Id} 第 {i} 项需求的已有数量和需要数量");
            }
            var gives = OrderSlots(card.gameObject, "m_itemReward");
            Assert.That(gives.Select(item => EnabledGraphic<Image>(Find(item, "m_imgIcon")).sprite.name),
                Is.EqualTo(order.Rewards.Select(RewardIcon)), $"订单 {order.Id} 的奖励图标");
            Assert.That(gives.Select(item => EnabledGraphic<Text>(Find(item, "m_textCount")).text),
                Is.EqualTo(order.Rewards.Select(reward => $"+{reward.Count}")), $"订单 {order.Id} 的奖励");
        }
        if (MergeGame.SchedulePrepared(rules, state))
        {
            Assert.IsTrue(Exists("m_btnStarEntry"));
            Assert.IsFalse(Exists("m_btnProgressGift"));
            return;
        }
        Assert.That(ProgressClaimable(), Is.EqualTo(state.DayRewardReady), "进度卡可领取时显示完成长条");
        Assert.That(EnabledGraphic<Text>(Find(Find("MergeProgressCard"), "m_textProgress")).text,
            Is.EqualTo($"{state.OrderDone.Count(done => done)}/{state.OrderDone.Count}"), "进度卡显示今日进度");
    }

    /// <summary>
    /// 进度卡处于可领取状态：完成长条 <c>m_goProgressAllDone</c> 与发光 <c>m_goProgressGlow</c> 都显示。
    /// 领取中收起片段播放期间完成长条还在，但发光已停，不算可领取。
    /// </summary>
    internal static bool ProgressClaimable() => Exists("m_goProgressAllDone") && Exists("m_goProgressGlow");

    /// <summary>一条奖励在界面上的图标：棋子取棋子表，资源取资源配置表。</summary>
    private static string RewardIcon(RewardEntry reward) => reward.Type == RewardType.Piece
        ? TbMergePieceConfig.DataMap[reward.PieceId].Icon
        : TbMergeResourceConfig.DataMap[(MergeRewardType)reward.Type].Icon;

    /// <summary>一次能成功的移动：普通格上可拖的棋子拖到空格。</summary>
    internal static (int Source, int Target) FirstMove(IMergeBoardSession session)
    {
        var state = session.State;
        int source = state.States.ToList().IndexOf(CellState.Normal);
        int target = state.States.ToList().IndexOf(CellState.Empty);
        Assert.That(source >= 0 && target >= 0, Is.True, "棋盘上有普通格棋子和空格");
        return (source, target);
    }

    /// <summary>
    /// 在正式配置上改出处置与背包的局面：三个相邻的普通格依次摆一个出售棋子、一个删除棋子和一个空格；
    /// 背包初始 1 格、上限 3 格，扩到第 2、3 格各 7、9 钻石（与正式数值不同，用来证明界面读的是传入的配置）。
    /// </summary>
    private static (MergeRules Rules, int SellCell, int DeleteCell, int Empty) DisposalRules(MergeRules production)
    {
        var settings = BagSettings(production.Settings, 1, 3, 16);
        var cells = production.InitialBoard;
        int first = Enumerable.Range(0, cells.Count - 2).First(index =>
            index % production.Width < production.Width - 2 &&
            Enumerable.Range(index, 3).All(cell => cells[cell].State == CellState.Normal));
        int sold = production.Pieces.Values.Where(piece => piece.Disposal == PieceDisposal.Sell).Min(piece => piece.Id);
        int deleted = production.Pieces.Values.Where(piece => piece.Disposal == PieceDisposal.Delete).Min(piece => piece.Id);
        MergeInitialCell Cell(int index, int piece) => new(cells[index].Id, cells[index].X, cells[index].Y, piece,
            piece == 0 ? CellState.Empty : CellState.Normal, 0, cells[index].Rewards);
        var changed = cells.Select((cell, index) =>
            index == first ? Cell(index, sold) : index == first + 1 ? Cell(index, deleted) :
            index == first + 2 ? Cell(index, 0) : cell).ToArray();
        var tables = ControlledTables(production, "disposal-test");
        tables.Settings = settings;
        tables.InitialCells = changed;
        tables.BackpackExpansions = new[] { new MergeBackpackExpansion(2, 7), new MergeBackpackExpansion(3, 9) };
        return (MergeRules.FromTables(tables), first, first + 1, first + 2);
    }

    /// <summary>第 <paramref name="index"/> 个背包格里按唯一节点名找节点（背包格有多份，格内节点都限定在格实例下找）。</summary>
    internal static GameObject BagSlot(int index, string name) => Find(Find($"MergeBagSlot{index}"), name);

    /// <summary>背包面板与逻辑状态一致：已解锁格是实底，有棋子的格显示棋子表的图标，只有下一个可解锁格显示扩容按钮。</summary>
    internal static void AssertBag(IMergeBoardSession session)
    {
        var state = session.State;
        int slots = session.Rules.Settings.BackpackMaxSlots;
        for (int i = 0; i < slots; i++)
        {
            bool unlocked = i < state.BackpackCapacity;
            bool filled = i < state.Backpack.Count;
            Assert.That(BagSlot(i, "m_goUnlocked").activeInHierarchy, Is.EqualTo(unlocked), $"背包第 {i} 格已解锁底");
            Assert.That(BagSlot(i, "m_goLocked").activeInHierarchy, Is.EqualTo(!unlocked), $"背包第 {i} 格未解锁底");
            var item = BagSlot(i, "m_btnPiece");
            Assert.That(item.activeInHierarchy, Is.EqualTo(filled), $"背包第 {i} 格棋子");
            var info = BagSlot(i, "m_btnBagInfo");
            Assert.That(info.activeInHierarchy, Is.EqualTo(filled), $"背包第 {i} 格详情入口");
            if (filled)
            {
                Assert.That(EnabledGraphic<Image>(info).sprite.name, Is.EqualTo("MelodyBagInfo"));
                var icon = EnabledGraphic<Image>(item);
                Assert.That(icon.color.a, Is.GreaterThan(0), $"背包第 {i} 格棋子可见");
                Assert.That(icon.sprite.name,
                    Is.EqualTo(TbMergePieceConfig.DataMap[state.Backpack[i]].Icon), $"背包第 {i} 格图标");
            }
            bool expandable = i == state.BackpackCapacity && session.Rules.BackpackExpandPrices.ContainsKey(i + 1);
            Assert.That(BagSlot(i, "m_btnExpand").activeInHierarchy, Is.EqualTo(expandable), $"背包第 {i} 格扩容按钮");
            if (expandable)
            {
                Assert.That(EnabledGraphic<Text>(BagSlot(i, "m_textBagExpandLabel")).text, Is.EqualTo(G.R(51000300)));
                Assert.That(EnabledGraphic<Text>(BagSlot(i, "m_textExpandPrice")).text,
                    Is.EqualTo(session.Rules.BackpackExpandPrices[i + 1].ToString()));
            }
        }
    }

    /// <summary>把棋盘上的棋子拖到背包按钮上松手。</summary>
    internal static IEnumerator DragToBag(int cell)
    {
        DropOnBag(cell);
        yield return null;
        yield return WaitSettled();
    }

    /// <summary>同 <see cref="DragToBag"/>，松手后立即返回，不等棋子归位。</summary>
    private static void DropOnBag(int cell)
    {
        var pointer = ScreenPointer.Press(CellCenter(cell), Find($"MergeCell{cell}"));
        var bag = Find("m_btnBag");
        pointer.MoveTo(ScreenCenter(bag));
        AssertTraced(ExecuteEvents.GetEventHandler<IPointerClickHandler>(pointer.Data.pointerCurrentRaycast.gameObject),
            Is.EqualTo(bag), "拖至背包中心可命中");
        pointer.Release();
    }

    /// <summary>
    /// 在正式配置上改出一小块生产区：找一个带体力奖励的奖励遮罩，在它下面一行依次摆 空格、发射器、空格，
    /// 并给遮罩追加一个棋子奖励。发射器改成只产出一种棋子、1 层 2 次、充能 600 秒；
    /// 这种棋子的合成结果必掉一个带气泡的体力资源棋子。棋子 ID 都取自正式棋子表，图标照常显示。
    /// 跳过充能的价格序列和系数不传时照正式配置。
    /// </summary>
    private static (MergeRules Rules, int Emitter, int Produced, int Merged, int Resource) ProductionRules(
        MergeRules production, int? stamina = null, int? staminaRecoverSeconds = null,
        IReadOnlyList<int> skipChargePrices = null, int? skipChargeFactor = null, int? diamond = null, MergeShopSettings shop = null)
    {
        const int chargeSeconds = 600;
        var defaults = production.Settings;
        var settings = new MergeSettings(staminaMax: defaults.StaminaMax,
            staminaRecoverSeconds: staminaRecoverSeconds ?? defaults.StaminaRecoverSeconds,
            emitterStaminaCost: defaults.EmitterStaminaCost, autoEmitterStaminaCost: defaults.AutoEmitterStaminaCost,
            initialStamina: stamina ?? defaults.InitialStamina, initialGold: defaults.InitialGold,
            initialDiamond: diamond ?? defaults.InitialDiamond,
            skipChargePrices: skipChargePrices ?? defaults.SkipChargePrices,
            skipChargeMinPrice: defaults.SkipChargeMinPrice, backpackInitialSlots: defaults.BackpackInitialSlots,
            backpackMaxSlots: defaults.BackpackMaxSlots,
            commandTimeToleranceSeconds: defaults.CommandTimeToleranceSeconds, activeOrderLimit: defaults.ActiveOrderLimit,
            orderGoldPerLevelOne: defaults.OrderGoldPerLevelOne, bubblePopGold: defaults.BubblePopGold,
            openingMerges: Array.Empty<OpeningMerge>(), firstEmission: null, partyUnlockDay: defaults.PartyUnlockDay,
            partyTriggerLevel: defaults.PartyTriggerLevel, partyTargetLevel: defaults.PartyTargetLevel);
        int width = production.Width;
        var cells = production.InitialBoard;
        var emitter = production.Pieces.Values.OrderBy(piece => piece.Id).First(piece =>
            piece.Emitter?.Mode == EmitMode.Manual && production.Pieces[piece.Emitter.DropBag[0].PieceId].MergeResultId != 0);
        var produced = production.Pieces[emitter.Emitter.DropBag[0].PieceId];
        var merged = production.Pieces[produced.MergeResultId];
        var resource = production.Pieces.Values.OrderBy(piece => piece.Id).First(piece =>
            piece.Kind == PieceKind.Resource && piece.ResourceType == RewardType.Stamina);
        int reward = Enumerable.Range(0, cells.Count).First(index => cells[index].State == CellState.RewardMask &&
            cells[index].Rewards.Any(item => item.Type == RewardType.Stamina) &&
            index % width < width - 2 && index + width + 2 < cells.Count);
        int first = reward + width;
        MergeInitialCell Cell(int index, int piece, CellState state) =>
            new(cells[index].Id, cells[index].X, cells[index].Y, piece, state, 0, cells[index].Rewards);
        var changed = cells.Select((cell, index) =>
            index == reward ? new MergeInitialCell(cell.Id, cell.X, cell.Y, cell.PieceId, cell.State, cell.UnlockDay,
                cell.Rewards.Append(new RewardEntry(RewardType.Piece, produced.Id, 1)).ToArray()) :
            index == first || index == first + 2 ? Cell(index, 0, CellState.Empty) :
            index == first + 1 ? Cell(index, emitter.Id, CellState.Normal) : cell).ToArray();
        var pieces = production.Pieces.Values.Select(piece =>
            piece.Id == emitter.Id ? WithRules(piece, piece.AfterMergeDrops, new MergeEmitterRule(mode: piece.Emitter.Mode,
                dropBag: new[] { new PieceCount(produced.Id, 1) }, usesPerLayer: 2, layers: 1, chargeSeconds: chargeSeconds,
                skipChargeFactor: skipChargeFactor ?? piece.Emitter.SkipChargeFactor,
                depletedPieceId: piece.Emitter.DepletedPieceId)) :
            piece.Id == merged.Id ? WithRules(piece, new[] { new PieceDrop(resource.Id, 1, true) }, piece.Emitter) :
            piece).ToArray();
        var tables = ControlledTables(production, "production-test");
        tables.Settings = settings;
        tables.Shop = shop ?? production.Shop;
        tables.Pieces = pieces;
        tables.InitialCells = changed;
        return (MergeRules.FromTables(tables), first + 1, produced.Id, merged.Id, resource.Id);
    }

    /// <summary>复制一个棋子，可换合成掉落、发射器规则与货架原价；受控规则改棋子都用它。</summary>
    private static MergePiece WithRules(MergePiece piece, IReadOnlyList<PieceDrop> drops, MergeEmitterRule emitter,
        int? shopDiamondPrice = null) => new(
        id: piece.Id, kind: piece.Kind, resourceType: piece.ResourceType, level: piece.Level, chainId: piece.ChainId,
        mergeResultId: piece.MergeResultId, resourceValue: piece.ResourceValue,
        bubbleReleasePrice: piece.BubbleReleasePrice, disposal: piece.Disposal, sellPrice: piece.SellPrice,
        shopDiamondPrice: shopDiamondPrice ?? piece.ShopDiamondPrice, afterMergeDrops: drops, emitter: emitter);

    /// <summary>正式规则还原成的一组表，棋盘行换成受控规则自己的初始状态 ID；调用方再替换要改的表。</summary>
    private static MergeRuleSources ControlledTables(MergeRules production, string stateId) => new MergeRuleSources
    {
        Boards = new[] { new MergeBoardRow(1, production.Width, production.Height, stateId, "t1", production.Seed) },
        Settings = BagSettings(production.Settings, production.Settings.BackpackInitialSlots,
            production.Settings.BackpackMaxSlots, production.Settings.InitialDiamond),
        Pieces = production.Pieces.Values.ToArray(),
        CellStates = production.CellStates.Values.ToArray(),
        InitialCells = production.InitialBoard,
        BackpackExpansions = production.BackpackExpandPrices
            .Select(price => new MergeBackpackExpansion(price.Key, price.Value)).ToArray(),
        Orders = production.Orders.Values.ToArray(),
        Days = production.Days,
        Schedules = Array.Empty<MergeSchedule>(),
        Shop = production.Shop,
        Tools = production.Tools,
        Assist = production.Assist
    };

    internal static IEnumerator LoadLogin()
    {
        // 整轮 Play 共用 GameStart 和登录单例。退出 Play 前一直隔离，包括异步清理和失败路径。
#if UNITY_EDITOR
        DGame.Utility.PlayerPrefsUtil.DisableForPlayModeTests();
#else
        Assert.Ignore("登录测试需要 Editor 隔离本地玩家存储");
#endif
        if (SceneManager.GetActiveScene().name != "GameStart")
            yield return SceneManager.LoadSceneAsync("GameStart");
        // 等登录窗口画过一帧：没画过的 Graphic 深度为 -1，射线检测跳过它，刚进 Play 就点会落空。
        yield return WaitFor(() => Exists("m_btnGm") && Find("m_btnGm").GetComponent<Graphic>().depth >= 0, "默认打开登录窗口", 30);
        // 开场视频约 17 秒：现有联机、离线用例开局前预置“已播放”，不被视频拖慢；只有开场视频用例自己置 0 并还原。
        LoginSaveData.Get.OpeningVideoPlayed = 1;
        // 棋盘引导默认关：开局三步会挡下别的操作。引导自己的用例打开（GuideOn），下一条用例又从这里关上。
        BoardGuideSaveData.Get.GuideOn = false;
    }

    /// <summary>从 GM 面板打开离线棋盘页，等页面打开、图标加载完成。</summary>
    internal static IEnumerator OpenGmBoard(GameObject entry, string expected = "打开棋盘页")
    {
        ClickButton(entry.GetComponent<Button>());
        yield return SelectGmBoard();
        yield return OpenBoard(GameModule.OfflineMergeBoard, expected);
    }

    private static IEnumerator SelectGmBoard()
    {
        string label = TbGmConfig.DataList.Single(row => row.GmOrder == "merge_offline").GmDesc;
        Button command = null;
        float deadline = Time.realtimeSinceStartup + 10;
        do
        {
            yield return null;
            command = UnityEngine.Object.FindObjectsOfType<Button>()
                .FirstOrDefault(button => button.GetComponentInChildren<Text>()?.text == label);
        } while (command == null && Time.realtimeSinceStartup < deadline);
        Assert.That(command, Is.Not.Null, label);
        ClickButton(command);
    }

    internal static void ClickButton(Button button)
    {
        Assert.That(button.IsInteractable(), Is.True, button.name);
        ExecuteEvents.Execute(button.gameObject,
            new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left },
            ExecuteEvents.pointerClickHandler);
    }

    /// <summary>按初始棋盘表摆出的每格棋子 ID，下标为 Y × 宽 + X。</summary>
    internal static int[] InitialBoard()
    {
        var board = TbMergeBoardConfig.DataList[0];
        var cells = new int[board.Width * board.Height];
        foreach (var cell in TbMergeInitialBoardConfig.DataList)
            cells[cell.Y * board.Width + cell.X] = cell.PieceId;
        return cells;
    }

    /// <summary>
    /// 按下标顺序找第一对可以对调的合成（源格下标小于目标格，两格都可拖起），取棋子表里的合成结果；可以排除指定的格子。
    /// </summary>
    internal static (int Source, int Target, int Result) FirstMergeablePair(IMergeBoardSession session, params int[] excluded)
    {
        var state = session.State;
        foreach (var (source, target) in ProductionStepPicker.Merges(session.Rules, state, mergeOnlyTarget: false))
        {
            if (source < target && !excluded.Contains(source) && !excluded.Contains(target))
                return (source, target, TbMergePieceConfig.DataMap[state.Cells[source]].MergeResultId);
        }

        Assert.Fail("棋盘上没有可合成的普通格棋子");
        return default;
    }

    /// <summary>
    /// 只用界面输入执行一步，再等表现落地：拖拽合成；点两次发射器或资源棋子（先选中再生效，已选中时一次）；
    /// 选中后点出售或删除；点订单卡的交付按钮；点临时奖励仓入口；点可领取的进度卡，等奖励弹窗可点后领取并关闭。
    /// 格子要等表现播完才解锁，可能晚于落地：输入前后都等棋盘页空闲，输入一次就要生效。
    /// </summary>
    internal static IEnumerator PlayStep(IMergeBoardSession session, MergeCommand step)
    {
        // 联机会话的状态对象原地更新，用提交事件判断这次输入有没有生效。
        var committed = new List<MergeCommand>();
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit) => committed.Add(commit.Command);
        int order = session.Rules.Days[session.State.Day - 1].OrderIds.ToList().IndexOf(step.A);
        // 日程日的日奖励在日程窗口的结算里领，不经进度卡和奖励弹窗。
        bool scheduledClaim = step.Kind == MergeCommandType.ClaimDayReward && session.Rules.Schedules.ContainsKey(session.State.Day);
        yield return WaitForIdle();
        GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        try
        {
            yield return Input();
        }
        finally
        {
            GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
        }
        Assert.That(committed, Is.EqualTo(new[] { step }), $"界面输入提交的正是选中的这一步：{step.Kind} {step.A} {step.B} {step.C}");

        if (step.Kind == MergeCommandType.DeliverOrder)
            yield return WaitFor(() => !Exists($"MergeOrder{order}"), "完成动画播完后订单卡从栏里消失", 30);
        if (scheduledClaim)
            yield return session.State.AllDaysCompleted ? LeaveFinalAlbum() : SkipNewDay();
        else if (step.Kind == MergeCommandType.ClaimDayReward)
        {
            yield return WaitFor(() => Exists("m_btnClaimReward") && Find("m_btnClaimReward").GetComponent<Button>().IsInteractable(),
                "奖励弹窗入场播完后可以点领取", 30);
            yield return Click(Find("m_btnClaimReward"));
            yield return WaitFor(() => !Exists(nameof(MergeRewardPopupUI)), "点领取后弹窗关闭", 30);
            yield return SkipNewDay();
        }
        yield return WaitForPresentation(session);
        yield return WaitForIdle();
        if (step.Kind == MergeCommandType.DeliverOrder)
            yield return CloseAssistPopup();

        // 日程窗口与切镜时刚激活的按钮，在画布首帧重建前还没有可射线命中的绘制深度。
        // 与三档屏幕的日程用例相同，等一帧后再检查安全区、最上层命中，并从按下走到抬起。
        IEnumerator PressSchedule(string name)
        {
            yield return null;
            yield return WaitForStarTap(name);
            var button = Find(name);
            Assert.IsTrue(button.GetComponent<Button>().IsInteractable(), name);
            ScreenPointer.Press(ScreenCenter(button), button).Release();
            yield return null;
        }

        IEnumerator Input()
        {
            switch (step.Kind)
            {
                case MergeCommandType.Drag:
                    yield return Drag(step.A, step.B);
                    break;
                case MergeCommandType.TapEmitter or MergeCommandType.CollectResource:
                    yield return Tap(step.A);
                    if (committed.Count == 0)
                        yield return Tap(step.A);
                    break;
                case MergeCommandType.Sell or MergeCommandType.Delete:
                    yield return Tap(step.A);
                    yield return Click(Find(step.Kind == MergeCommandType.Sell ? "m_btnSell" : "m_btnDelete"));
                    break;
                case MergeCommandType.ClaimReward:
                    yield return Click(Find(Find("MergeRewardDepot"), "m_btnDepot"));
                    break;
                case MergeCommandType.DeliverOrder:
                    yield return Click(Find(Find($"MergeOrder{order}"), "m_btnDeliver"));
                    break;
                case MergeCommandType.RecordSchedulePhoto:
                    yield return WaitFor(() => Exists("m_btnStarEntry"), "可前往后台");
                    yield return PressSchedule("m_btnStarEntry");
                    yield return WaitFor(() => Exists("m_btnStarSkip") || Exists("m_btnTone0") || Exists("m_btnShutter"),
                        "日程开场");
                    Assert.IsTrue(Exists("m_btnStarSkip"),
                        $"新角色应从后台开场，实际选色={Exists("m_btnTone0")}，取景={Exists("m_btnShutter")}，画面={Screen.width}×{Screen.height}");
                    yield return PressSchedule("m_btnStarSkip");
                    var scheduleRow = TbMergeScheduleConfig.DataMap[session.Rules.Schedules[step.A].Id];
                    int shade = scheduleRow.Choices.IndexOf(step.B);
                    if (scheduleRow.Template == MergeScheduleTemplate.Campaign)
                    {
                        yield return WaitFor(() => Exists("m_btnTone0"), "跳过后试色");
                        yield return PressSchedule("m_btnTone" + shade);
                        yield return PressSchedule("m_btnStarAction");
                        yield return WaitFor(() => Exists("m_btnPump"), "等待试香");
                        yield return PressSchedule("m_btnPump");
                        yield return WaitFor(() => Exists("m_btnShutter"), "喷洒后取景");
                        yield return PressSchedule("m_btnShutter");
                        break;
                    }
                    if (scheduleRow.RequiresInk)
                    {
                        yield return WaitFor(() => Exists("m_btnStarAction"), "一键签名");
                        yield return PressSchedule("m_btnStarAction");
                        yield return WaitFor(() => Exists("m_btnStarAlt") && Exists("m_btnStarAction"), "预设完成");
                        yield return PressSchedule("m_btnStarAction");
                        yield return WaitFor(() => Exists("m_btnShutter"), "签售取景");
                        yield return PressSchedule("m_btnShutter");
                        break;
                    }
                    if (scheduleRow.Template == MergeScheduleTemplate.Toast)
                    {
                        yield return WaitFor(() => Exists("m_btnGlasses"), "跳过聊天后等待碰杯");
                        yield return PressSchedule("m_btnGlasses");
                        yield return WaitFor(() => MergeGame.HasPendingPhoto(session.State), "碰杯拍照");
                        break;
                    }
                    yield return WaitFor(() => Exists("m_btnTone0"), "跳过后台后必须进入选色");
                    // 首演默认选中第一色；演唱会不选颜色不能点亮。
                    if (shade > 0 || scheduleRow.Template == MergeScheduleTemplate.EncoreConcert)
                        yield return PressSchedule("m_btnTone" + shade);
                    yield return PressSchedule("m_btnStarAction");
                    yield return WaitFor(() => Exists("m_btnStarSkip"), "演出可跳过");
                    yield return PressSchedule("m_btnStarSkip");
                    yield return WaitFor(() => Exists("m_btnShutter"), "跳过演出后必须进入取景");
                    yield return PressSchedule("m_btnShutter");
                    break;
                case MergeCommandType.ClaimDayReward when scheduledClaim:
                    // 按下快门后取景镜头还要淡出一会儿，这时的主按钮是取景的，等换到结算。
                    yield return WaitFor(() => session.PendingCount == 0 && StarTaps() && Exists("m_btnStarAction") &&
                        Find("m_btnStarAction").GetComponent<Button>().IsInteractable(), "等待快门确认", 60);
                    yield return PressSchedule("m_btnStarAction");
                    yield return WaitFor(() => committed.Count > 0, "停留结束后提交领取");
                    break;
                case MergeCommandType.ClaimDayReward:
                    yield return WaitFor(ProgressClaimable, "订单动画结束后进度卡变为可领取", 30);
                    yield return Click(Find("m_btnProgressGift"));
                    break;
                default:
                    Assert.Fail($"纯生产试玩不用 {step.Kind}");
                    break;
            }
        }
    }

    /// <summary>与这次操作无关的一格：普通格上不是发射器的棋子，不在排除的格子里。</summary>
    private static int UnrelatedCell(IMergeBoardSession session, params int[] excluded)
    {
        var state = session.State;
        return Enumerable.Range(0, state.Cells.Count).First(cell => state.States[cell] == CellState.Normal &&
            state.Cells[cell] != 0 && session.Rules.Pieces[state.Cells[cell]].Emitter?.Mode != EmitMode.Manual &&
            !excluded.Contains(cell));
    }

    /// <summary>把一格的棋子图标换成哨兵图：这一格之后只要被重新显示，哨兵图就会被换掉。</summary>
    private static Sprite PutSentinel(int cell)
    {
        var sentinel = PutSentinel(CellNode(cell, "m_imgPiece").GetComponent<Image>());
        Assert.That(IconName(cell), Is.EqualTo(sentinel.name));
        return sentinel;
    }

    /// <summary>把一个图标换成哨兵图。</summary>
    private static Sprite PutSentinel(Image icon)
    {
        var sentinel = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.zero);
        sentinel.name = "MergeSentinel";
        icon.sprite = sentinel;
        return sentinel;
    }

    /// <summary>这一格显示的棋子图标名；没有显示、或产物正飞入（棋子节点挂在飞行层，还没落地）时为空。</summary>
    internal static string IconName(int cell)
    {
        if (!Exists(Find($"MergeCell{cell}"), "m_imgPiece"))
            return null;
        var icon = CellNode(cell, "m_imgPiece").GetComponent<Image>();
        return icon.gameObject.activeInHierarchy ? icon.sprite.name : null;
    }

    internal static bool BubbleActive(int cell) => CellNode(cell, "m_rectBubble").activeInHierarchy;

    internal static bool ChargeActive(int cell) => CellNode(cell, "m_goCharge").activeInHierarchy;

    /// <summary>角标粒子的体力闪电（来源名 dianli）在显示：可激活、不在充能的手动发射器。</summary>
    internal static bool EmitterStamina(int cell) => CellEffect(cell, "m_goEmitterStamina") is { activeInHierarchy: true };

    /// <summary>角标粒子的星星（角标 m_itemEmitterBadge 下的来源名 lizi）在显示：可激活、不在充能的发射器。</summary>
    internal static bool EmitterStars(int cell) => CellEffect(cell, "m_itemEmitterBadge") is { } badge &&
        Find(badge, "lizi").activeInHierarchy;

    /// <summary>角标特效下的星星粒子节点；合成提示特效里也有同名的 lizi，限定在角标特效下找。</summary>
    internal static GameObject EmitterStarNode(int cell) => Find(CellNode(cell, "m_itemEmitterBadge"), "lizi");

    /// <summary>这一格的特效节点。特效第一次显示时才创建，没显示过为空；棋子挂在飞行层时特效跟着棋子、不在格子下，也为空。</summary>
    internal static GameObject CellEffect(int cell, string effect) => EffectIn(Find($"MergeCell{cell}"), effect);

    /// <summary><paramref name="root"/>（格子或棋子节点）下的特效节点，没创建过为空。</summary>
    internal static GameObject EffectIn(GameObject root, string effect) => Exists(root, effect) ? Find(root, effect) : null;

    /// <summary>特效实例下的活粒子数；UIParticle 下 <c>isPlaying</c> 恒为假，“在播放”按粒子数判定，启用当帧为 0。</summary>
    internal static int Particles(GameObject effect) =>
        effect.GetComponentsInChildren<ParticleSystem>().Sum(particle => particle.particleCount);

    internal static string Shown(string name) => Find(name).GetComponent<Text>().text;

    /// <summary>
    /// 按钮上的价格写法：价格大于 0 时放大写在按钮文字上面一行，后面内嵌资源配置表钻石图标同名的精灵；为 0 时只写“免费”。
    /// </summary>
    internal static string PriceLabel(int price, int textId) => price > 0
        ? $"<size=130%>{price}<sprite name=\"{DiamondIcon}\"></size>\n{G.R(textId)}"
        : G.R(Texts.Free);

    private static string DiamondIcon => TbMergeResourceConfig.DataMap[MergeRewardType.Diamond].Icon;

    internal static string PriceText(string label) => Find(label).GetComponent<TMP_Text>().text;

    /// <summary>
    /// 价格按钮的文字与渲染结果：有价格时文字含钻石精灵标签，渲染出的精灵正好一个、是钻石图标、紧跟在价格数字后面；
    /// 价格为 0 时只写“免费”，没有精灵。
    /// </summary>
    internal static void AssertPriceLabel(string label, int price, int textId)
    {
        var text = Find(label).GetComponent<TMP_Text>();
        Assert.That(text.text, Is.EqualTo(PriceLabel(price, textId)), $"{label} 价格文字");
        text.ForceMeshUpdate();
        var info = text.textInfo;
        Assert.That(text.isTextOverflowing || text.isTextTruncated, Is.False, $"{label} 按钮文字完整");
        Assert.That(info.lineCount, Is.EqualTo(price == 0 ? 1 : 2), $"{label} 价格和内嵌钻石不换行");
        var sprites = Enumerable.Range(0, info.characterCount)
            .Where(i => info.characterInfo[i].elementType == TMP_TextElementType.Sprite).ToArray();
        if (price == 0)
        {
            Assert.That(sprites, Is.Empty, $"{label} 免费时没有钻石精灵");
            return;
        }

        Assert.That(text.text, Does.Contain("<sprite name=\"").And.Contain(DiamondIcon), $"{label} 文字含钻石精灵标签");
        Assert.That(sprites, Is.EqualTo(new[] { price.ToString().Length }), $"{label} 渲染出一个精灵，紧跟在价格数字后面");
        Assert.That(((TMP_SpriteCharacter)info.characterInfo[sprites[0]].textElement).name, Is.EqualTo(DiamondIcon),
            $"{label} 渲染出的精灵是钻石图标");
    }

    /// <summary>正在显示的提示文字；没有提示为空。</summary>
    internal static string TipText() => Exists("m_textTipsContent") ? Find("m_textTipsContent").GetComponent<Text>().text : null;

    internal static bool MaskActive(int cell) => CellNode(cell, "m_rectMask").activeSelf;

    private static bool IsMasked(CellState state) =>
        state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask;

    // #247 A1 指定的美术映射。格号是初始棋盘的配置 ID，不能按显示顺序推断。
    private static void AssertResourceIcons(IMergeBoardSession session)
    {
        foreach (var (type, expected, target) in new[]
                 {
                     (MergeRewardType.Stamina, "i_s_Energy01", "m_tfEnergyImg"),
                     (MergeRewardType.Gold, "i_s_Coin01", "m_tfCoinImg"),
                     (MergeRewardType.Diamond, "i_s_Gem01", "m_tfDiamondImg")
                 })
        {
            var icon = TbMergeResourceConfig.DataMap[type].Icon;
            Assert.That(icon, Is.EqualTo(expected), $"资源配置表 {type}");
            var sprite = GameModule.ResourceModule.LoadAsset<Sprite>(icon);
            Assert.That(sprite, Is.Not.Null, icon);
            try
            {
                Assert.That(sprite.name, Is.EqualTo(expected), $"{type} 实际加载的资源");
                var image = Find(target).GetComponent<Image>();
                Assert.That(image.isActiveAndEnabled, Is.True, $"{type} 飞行落点可见");
                Assert.That(image.sprite.name, Is.EqualTo(icon), $"{type} 飞行落点使用资源配置图标");
            }
            finally
            {
                GameModule.ResourceModule.UnloadAsset(sprite);
            }
        }

        var energy = TbMergeResourceConfig.DataMap[MergeRewardType.Stamina].Icon;
        var cells = session.Rules.InitialBoard;
        foreach (var (id, expected) in new[]
                 {
                     (21, energy), (46, energy), (54, energy), (11, "i_s_orderscrazebox_base2_2"),
                     (17, "i_s_diamond2"), (48, "i_s_diamond1")
                 })
        {
            int index = Enumerable.Range(0, cells.Count).Single(i => cells[i].Id == id);
            var reward = CellNode(index, "m_imgReward").GetComponent<Image>();
            Assert.That(reward.isActiveAndEnabled, Is.True, $"奖励遮罩 {id} 图标可见");
            Assert.That(reward.sprite.name, Is.EqualTo(expected), $"奖励遮罩 {id}");
        }
    }

    private static bool BoardShows(IMergeQuery state)
    {
        for (int i = 0; i < state.Cells.Count; i++)
        {
            string expected = state.Cells[i] == 0 ? null : TbMergePieceConfig.DataMap[state.Cells[i]].Icon;
            if (IconName(i) != expected || MaskActive(i) != IsMasked(state.States[i]))
                return false;
        }
        return true;
    }

    /// <summary>
    /// 奖励遮罩、临时奖励仓、订单卡与背包的图标异步加载（spec #73 Q9）：读图标、截图或放哨兵图之前，等界面上的图标都按当前状态加载完成——
    /// 棋盘格的奖励遮罩，临时奖励仓入口，订单卡的需求与奖励，打开着的背包格；棋盘格的棋子同步取图（spec #118 Q11），
    /// 这里只核对与状态一致。发射器角标是当帧克隆的粒子，不用等加载。
    /// </summary>
    internal static IEnumerator WaitForIcons(IMergeBoardSession session) =>
        WaitFor(() => IconsLoaded(session), "图标加载完成");

    /// <summary>等棋盘页打开，再等图标加载完成（见 <see cref="WaitForIcons"/>）。</summary>
    internal static IEnumerator OpenBoard(IMergeBoardSession session, string expected = "打开棋盘页")
    {
        yield return WaitFor(() => Exists("MergeCell0"), expected);
        yield return WaitForIcons(session);
    }

    private static bool IconsLoaded(IMergeBoardSession session)
    {
        var state = session.State;
        var rules = session.Rules;
        if (!BoardShows(state))
            return false;

        for (int i = 0; i < state.Cells.Count; i++)
        {
            // 奖励遮罩的图标是表现字段，按这一格初始棋盘行的 ID 取初始棋盘表。
            var reward = CellNode(i, "m_imgReward");
            if (reward.activeInHierarchy && reward.GetComponent<Image>().sprite.name !=
                TbMergeInitialBoardConfig.DataMap[rules.InitialBoard[i].Id].RewardIcon)
                return false;
        }

        if (Exists("MergeRewardDepot") && state.RewardDepot.Count > 0 &&
            Find(Find("MergeRewardDepot"), "m_imgDepotTop").GetComponent<Image>().sprite.name !=
            TbMergePieceConfig.DataMap[state.RewardDepot[^1]].Icon)
            return false;

        string[] Icons(GameObject card, string slot, string icon) => OrderSlots(card, slot)
            .Select(item => Find(item, icon).GetComponent<Image>().sprite.name).ToArray();
        var orderIds = rules.Days[state.Day - 1].OrderIds;
        foreach (var card in OrderCards())
        {
            var order = CurrentOrder(session, orderIds[int.Parse(card.name.Substring("MergeOrder".Length))]);
            if (!Icons(card.gameObject, "m_itemRequirement", "m_btnIcon")
                    .SequenceEqual(order.Requirements.Select(need => TbMergePieceConfig.DataMap[need.PieceId].Icon)) ||
                !Icons(card.gameObject, "m_itemReward", "m_imgIcon").SequenceEqual(order.Rewards.Select(RewardIcon)))
                return false;
        }

        for (int i = 0; i < state.Backpack.Count && Exists($"MergeBagSlot{i}"); i++)
        {
            var icon = BagSlot(i, "m_btnPiece").GetComponent<Image>();
            if (!icon.isActiveAndEnabled || icon.sprite?.name != TbMergePieceConfig.DataMap[state.Backpack[i]].Icon)
                return false;
        }
        return true;
    }

    /// <summary>界面每格显示棋子表配置的图标，遮罩和半遮罩与格子状态一致；没有棋子时不显示棋子节点。</summary>
    internal static void AssertBoard(IMergeQuery state)
    {
        for (int i = 0; i < state.Cells.Count; i++)
        {
            Assert.That(IconName(i), Is.EqualTo(state.Cells[i] == 0 ? null : TbMergePieceConfig.DataMap[state.Cells[i]].Icon),
                $"MergeCell{i} 图标");
            Assert.That(MaskActive(i), Is.EqualTo(IsMasked(state.States[i])), $"MergeCell{i} 遮罩");
            Assert.That(CellNode(i, "m_goHalfMask").activeSelf,
                Is.EqualTo(state.States[i] == CellState.HalfMask), $"MergeCell{i} 半遮罩");
        }
        Assert.That(Exists($"MergeCell{state.Cells.Count}"), Is.False, "棋盘格数");
    }

    /// <summary>顶栏显示体力、金币、钻石和当前经营日。</summary>
    internal static void AssertTopBar(IMergeQuery state)
    {
        Assert.That(Find("m_textStamina").GetComponent<Text>().text, Is.EqualTo(state.Stamina.ToString()), "体力");
        Assert.That(Find("m_textGold").GetComponent<Text>().text, Is.EqualTo(state.Gold.ToString()), "金币");
        Assert.That(Find("m_textDiamond").GetComponent<Text>().text, Is.EqualTo(state.Diamond.ToString()), "钻石");
        Assert.That(Shown("m_textDay"), Is.EqualTo(state.Day.ToString()), "经营日");
    }

    /// <summary>
    /// 等表现任务全部落地并播完：格子、顶栏资源和临时奖励仓入口都与最新逻辑状态一致，两个飞行层里也没有飞行图标
    /// （奖励第一枚到达就兑现，最后一枚到达时这条表现才播完）。
    /// </summary>
    internal static IEnumerator WaitForPresentation(IMergeBoardSession session) =>
        WaitFor(() => PresentationLanded(session) && FlyingIcons().Length == 0, "表现任务全部落地、飞行图标都消失", 30);

    /// <summary>
    /// 等打开着的棋盘页空闲：表现任务全部播完、格子和订单卡都可操作（<see cref="MergeBoardUI.Idle"/>）。
    /// 不含排位补间：订单卡可能还在滑动，按位置判断卡片顺序前用 <see cref="WaitForPlacement"/>。
    /// </summary>
    internal static IEnumerator WaitForIdle() => WaitFor(() =>
        (GameModule.UIModule.GetWindow<MergeBoardUI>() ?? GameModule.UIModule.GetWindow<GmMergeBoardUI>()) is MergeBoardUI
            { Idle: true }, "棋盘页空闲：表现播完、格子可操作", 30);

    /// <summary>等棋盘页空闲（<see cref="WaitForIdle"/>），再等订单栏的排位与回滚补间也都停下；读订单卡位置前调用。</summary>
    internal static IEnumerator WaitForPlacement()
    {
        yield return WaitForIdle();
        yield return WaitFor(() => PlayingAnimations().Length == 0, "订单卡排位停稳");
    }

    private static bool PresentationLanded(IMergeBoardSession session)
    {
        var state = session.State;
        // 松手后还在收拢的棋子不在格子里，收拢完才算落定。
        return !Settling() && BoardShows(state) && Shown("m_textStamina") == state.Stamina.ToString() &&
            Shown("m_textGold") == state.Gold.ToString() && Shown("m_textDiamond") == state.Diamond.ToString() &&
            Exists("MergeRewardDepot") == (state.RewardDepot.Count > 0);
    }

    internal static string Feedback() => Find("m_textFeedback").GetComponent<Text>().text;

    /// <summary>
    /// 逐帧等 <paramref name="ready"/>，<paramref name="seconds"/> 秒（真实时间）内不成立即失败。
    /// 期限可能被一次整段卡顿用完，这时界面还没机会响应：到期后再给两帧，一帧让计时器走完卡掉的时间，一帧让 Destroy 生效。
    /// </summary>
    internal static IEnumerator WaitFor(Func<bool> ready, string expected, float seconds = 15)
    {
        var deadline = Time.realtimeSinceStartup + seconds;
        while (!ready() && Time.realtimeSinceStartup < deadline)
            yield return null;
        for (int frame = 0; frame < 2 && !ready(); frame++)
            yield return null;
        AssertTraced(ready(), Is.True, expected);
    }

    /// <summary>模拟切后台（<paramref name="paused"/> 为 true）或回到前台：框架的驱动脚本把 OnApplicationPause 转给注册的监听。</summary>
    internal static void SimulatePause(bool paused) =>
        UnityEngine.Object.FindObjectsOfType<MonoBehaviour>().Single(driver => driver.GetType().Name == "MainMonoBehaviour")
            .SendMessage("OnApplicationPause", paused);

    /// <summary>
    /// 截图目录 Library/DGame.MergeBoard.Screenshots 存在：取图票临时建、跑完删。只为取图的连拍和降速只在这时执行；
    /// 断言需要的采样按帧或事件进行，不借连拍的间隔，也不为取图降速。
    /// </summary>
    internal static bool Shooting => Directory.Exists(SCREENSHOT_DIRECTORY);

    /// <summary>
    /// 截图目录存在时把当前画面存进去，作为验收附件；不存在时只等同样的帧、不存图。
    /// </summary>
    internal static IEnumerator Capture(string name)
    {
        yield return new WaitForEndOfFrame();
        if (Directory.Exists(SCREENSHOT_DIRECTORY))
            ScreenCapture.CaptureScreenshot($"{SCREENSHOT_DIRECTORY}/{name}.png");
        yield return null;
    }

    /// <summary>
    /// 等在播的非无限循环 DOTween 补间和在播的帧动画（<see cref="SpriteAnim"/>）都结束再 <see cref="Capture"/>，
    /// 避免取到弹出、飞行、遮罩翻开等动效的中间帧。
    /// 选中框呼吸这类无限循环补间、粒子和 Timeline 不等：对照时把它们所在区域排除在裁剪框外，
    /// Timeline 画面用 <see cref="CaptureSequence"/>。超过 <paramref name="seconds"/> 秒（真实时间）
    /// 抛 <see cref="TimeoutException"/>，列出仍在播的补间目标与帧动画节点。
    /// </summary>
    internal static IEnumerator CaptureSettled(string name, float seconds = 10, RenderTexture target = null)
    {
        var deadline = Time.realtimeSinceStartup + seconds;
        string[] playing;
        while ((playing = PlayingAnimations()).Length > 0 && Time.realtimeSinceStartup < deadline)
            yield return null;
        if (playing.Length > 0)
            throw new TimeoutException($"等动效结束超时（{seconds} 秒），仍在播：{string.Join("；", playing)}");
        yield return target == null ? Capture(name) : CaptureTarget(target, name);
    }

    /// <summary>
    /// 按真实时间间隔连拍 <paramref name="count"/> 帧，存为 <c>{prefix}-01</c>、<c>{prefix}-02</c>……；
    /// 第一帧立即拍。截图目录不存在时仍按间隔等、只是不存图，所以只为取图的连拍（连同为它降的速）由调用方在
    /// <see cref="Shooting"/> 时才执行；连拍期间顺带采样的用例，不取图时改为逐帧采样。
    /// 相机都画到 <paramref name="target"/> 时（如固定分辨率的取图）传它，存的是纹理而不是 Game 视图。
    /// </summary>
    internal static IEnumerator CaptureSequence(string prefix, int count, float interval, RenderTexture target = null)
    {
        var start = Time.realtimeSinceStartup;
        for (int i = 0; i < count; i++)
        {
            while (Time.realtimeSinceStartup < start + i * interval)
                yield return null;
            Debug.Log($"[CaptureSequence] {prefix}-{i + 1:00} t={Time.realtimeSinceStartup - start:0.000}s");
            yield return target == null ? Capture($"{prefix}-{i + 1:00}") : CaptureTarget(target, $"{prefix}-{i + 1:00}");
        }
    }

    /// <summary>在播且不是无限循环的补间（写目标与进度）和在播的帧动画（写节点），供等待和超时报错使用。</summary>
    internal static string[] PlayingAnimations() =>
        (DOTween.PlayingTweens() ?? new List<Tween>()).Where(tween => tween.Loops() != -1)
            .Select(tween => $"{Describe(tween.target)} {tween.Elapsed():0.00}/{tween.Duration():0.00}s")
            .Concat(UnityEngine.Object.FindObjectsByType<SpriteAnim>(FindObjectsSortMode.None)
                .Where(anim => anim.IsPlaying).Select(anim => $"{anim.name}（帧动画）"))
            .ToArray();

    private static string Describe(object target) => target switch
    {
        Component item when item != null => $"{item.name}（{item.GetType().Name}）",
        UnityEngine.Object item when item != null => item.name,
        UnityEngine.Object item => $"已销毁的 {item.GetType().Name}",
        null => "无目标",
        _ => target.ToString()
    };

    internal static IEnumerator Click(GameObject target)
    {
        ClickButton(target.GetComponent<Button>());
        yield return null;
    }

    /// <summary>在格子中心按下后原地抬手；按下点须命中这一格。</summary>
    /// <param name="covered">棋盘被弹窗盖住：断言屏幕最上层不是棋盘，再把同一手势送给弹窗下面的棋盘，核对棋盘自己也不接受。</param>
    internal static IEnumerator Tap(int cell, bool covered = false)
    {
        PressCell(cell, covered).Release();
        yield return null;
    }

    /// <summary>
    /// 从源格中心按下，一步移到目标格中心后抬手，等松手后的收拢结束；按下点须命中源格。
    /// 拖回原格时先移出四分之一格把棋子拿起，并确认已拿起。
    /// </summary>
    /// <param name="covered">同 <see cref="Tap"/>。</param>
    internal static IEnumerator Drag(int sourceCell, int targetCell, bool covered = false)
    {
        var source = Find($"MergeCell{sourceCell}");
        var pointer = PressCell(sourceCell, covered);
        if (sourceCell == targetCell)
        {
            pointer.MoveTo(CellCenter(sourceCell) + Vector2.up * ScreenSize(source).y / 4);
            AssertTraced(Settling(), Is.EqualTo(!covered), "拖回原格前已越过阈值拿起");
        }
        pointer.MoveTo(CellCenter(targetCell));
        pointer.Release();
        yield return null;
        yield return WaitSettled();
    }

    /// <summary>飞行层里有棋子：拿起中或松手后还在收拢（收拢不锁格，<see cref="WaitForIdle"/> 不等它）。</summary>
    internal static bool Settling() =>
        Find("m_tfFly").GetComponentsInChildren<Transform>(true).Any(node => node.name == "m_rectItem");

    /// <summary>等松手后的收拢都结束，棋子都回到格子里。</summary>
    internal static IEnumerator WaitSettled() => WaitFor(() => !Settling(), "松手后的棋子都收拢回格子");

    /// <summary>棋盘上方、离第一行一格半的屏幕点：在棋盘页内、不在任何格子的合成范围里（真实的盘外松手坐标）。</summary>
    internal static Vector2 OffBoard()
    {
        var board = (RectTransform)Find("m_gridBoard").transform;
        var camera = board.GetComponentInParent<GraphicRaycaster>().eventCamera;
        var top = RectTransformUtility.WorldToScreenPoint(camera, board.TransformPoint(new Vector2(board.rect.center.x, board.rect.yMax)));
        return top + Vector2.up * ScreenSize(Find("MergeCell0")).y * 1.5f;
    }

    internal static ScreenPointer PressCell(int cell, bool covered)
    {
        var target = Find($"MergeCell{cell}");
        var center = CellCenter(cell);
        if (!covered)
            return ScreenPointer.Press(center, target);

        var board = Find("m_gridBoard");
        Diagnostics.Moved($"MergeCell{cell} 被盖住时按下前", center);
        AssertTraced(RaycastTop(center).transform.IsChildOf(board.transform), Is.False, $"MergeCell{cell} 被弹窗盖住");
        return ScreenPointer.Press(center, target, beneath: board);
    }

    /// <summary>第 <paramref name="cell"/> 格中心的屏幕坐标。</summary>
    internal static Vector2 CellCenter(int cell) => ScreenCenter(Find($"MergeCell{cell}"));

    /// <summary>节点矩形在屏幕上的宽高（像素）。</summary>
    internal static Vector2 ScreenSize(GameObject target)
    {
        var rect = (RectTransform)target.transform;
        var camera = target.GetComponentInParent<GraphicRaycaster>().eventCamera;
        return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.max)) -
               RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.min));
    }

    /// <summary>
    /// 按 InputSystemUIInputModule 的顺序同步派发一次指针手势，按下点和相机都取自屏幕射线：
    /// 按下（按下、潜在拖动）→ 移动（越过输入模块的拖拽阈值或被关掉阈值后开始拖拽，再送拖动）→ 抬手（抬起，再点击或落点、结束拖拽）。
    /// 共用的 Tap、Drag、DragToBag 与直接构造的手势都走这里；经实际输入模块分发的手势用 <see cref="VirtualTouch"/>。
    /// </summary>
    internal sealed class ScreenPointer
    {
        public PointerEventData Data { get; }
        private readonly GameObject m_beneath;

        private ScreenPointer(PointerEventData data, GameObject beneath)
        {
            Data = data;
            m_beneath = beneath;
        }

        /// <param name="expected">按下点应命中的拖拽或点击接收者，为空时不检查。</param>
        /// <param name="beneath">不为空时整个手势只取这个节点下的射线命中，模拟盖在上面的弹窗漏掉了输入。</param>
        public static ScreenPointer Press(Vector2 position, GameObject expected = null, int pointerId = 0,
            GameObject beneath = null)
        {
            var hit = Raycast(position, beneath);
            var data = new PointerEventData(EventSystem.current)
            {
                pointerId = pointerId, button = PointerEventData.InputButton.Left, position = position,
                pressPosition = position, pointerCurrentRaycast = hit, pointerPressRaycast = hit,
                eligibleForClick = true, useDragThreshold = true
            };
            var target = hit.gameObject;
            var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
            data.pointerPress = ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.pointerDownHandler) ?? click;
            data.pointerClick = click;
            data.rawPointerPress = target;
            data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(target);
            var pointer = new ScreenPointer(data, beneath);
            Diagnostics.Pressed($"ScreenPointer#{pointerId} 按下", position, target, pointer);
            // 格子和其中的棋子各有一份手势监听：按在棋子上由棋子接收，算命中这一格。
            if (expected != null)
                AssertTraced(new[] { data.pointerDrag, click }.Any(handler =>
                        handler != null && handler.transform.IsChildOf(expected.transform)), Is.True,
                    $"按下点 {position} 应命中 {expected.name}，实际命中 {target?.name}");
            if (data.pointerDrag != null)
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.initializePotentialDrag);
            return pointer;
        }

        public void MoveTo(Vector2 position)
        {
            var data = Data;
            Diagnostics.Moved($"ScreenPointer#{data.pointerId} 移动", position);
            data.delta = position - data.position;
            data.position = position;
            data.pointerCurrentRaycast = Raycast(position, m_beneath);
            if (data.delta == Vector2.zero || data.pointerDrag == null)
                return;

            float threshold = EventSystem.current.pixelDragThreshold;
            if (!data.dragging && (!data.useDragThreshold || (data.pressPosition - position).sqrMagnitude >= threshold * threshold))
            {
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.beginDragHandler);
                data.dragging = true;
            }
            if (!data.dragging)
                return;

            if (data.pointerPress != data.pointerDrag)
            {
                ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
                data.eligibleForClick = false;
                data.pointerPress = null;
                data.rawPointerPress = null;
            }
            ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.dragHandler);
        }

        public void Release()
        {
            var data = Data;
            Diagnostics.Moved($"ScreenPointer#{data.pointerId} 抬手", data.position);
            data.pointerCurrentRaycast = Raycast(data.position, m_beneath);
            var current = data.pointerCurrentRaycast.gameObject;
            bool isClick = data.pointerClick != null && data.eligibleForClick &&
                data.pointerClick == ExecuteEvents.GetEventHandler<IPointerClickHandler>(current);
            ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            if (isClick)
                ExecuteEvents.Execute(data.pointerClick, data, ExecuteEvents.pointerClickHandler);
            else if (data.dragging && data.pointerDrag != null)
                ExecuteEvents.ExecuteHierarchy(current, data, ExecuteEvents.dropHandler);
            data.eligibleForClick = false;
            data.pointerPress = null;
            data.rawPointerPress = null;
            if (data.dragging && data.pointerDrag != null)
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.endDragHandler);
            data.dragging = false;
            data.pointerDrag = null;
        }

        private static RaycastResult Raycast(Vector2 position, GameObject beneath)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = position }, hits);
            return hits.FirstOrDefault(hit => beneath == null || hit.gameObject.transform.IsChildOf(beneath.transform));
        }
    }

    /// <summary>
    /// 按唯一节点名找节点（spec #126 Q7）：场景里名为 <paramref name="name"/> 的节点恰好一个，否则失败。
    /// 名字用生成绑定名（<c>m_…</c>）或代码设置的实例名，不写路径；<paramref name="active"/> 为假时连同未激活的节点一起找。
    /// </summary>
    internal static GameObject Find(string name, bool active = true) => Single(name, Named(name, active), "场景里");

    /// <summary>在 <paramref name="root"/>（含自身，连同未激活的节点）下按唯一节点名找节点：恰好一个，否则失败。</summary>
    internal static GameObject Find(GameObject root, string name) => Single(name, Named(root, name), root.name);

    /// <summary>第 <paramref name="cell"/> 格里按唯一节点名找节点（格子有多份，格子内部节点都限定在格子实例下找）。</summary>
    internal static GameObject CellNode(int cell, string name) => Find(Find($"MergeCell{cell}"), name);

    /// <summary>场景里有没有名为 <paramref name="name"/> 的节点；<paramref name="active"/> 为假时连同未激活的节点。多于一个时失败。</summary>
    internal static bool Exists(string name, bool active = true) => AtMostOne(name, Named(name, active), "场景里");

    /// <summary><paramref name="root"/>（含自身，连同未激活的节点）下有没有名为 <paramref name="name"/> 的节点。多于一个时失败。</summary>
    internal static bool Exists(GameObject root, string name) => AtMostOne(name, Named(root, name), root.name);

    // 场景节点按名字分组，每帧只取一次：等待条件每帧要查几十个格子，逐次遍历整个场景会拖慢用例、改变联机用例的时序。
    private static int s_sceneFrame = -1;
    private static ILookup<string, Transform> s_sceneNodes;

    /// <summary>
    /// 场景里名为 <paramref name="name"/> 的节点。先查本帧的分组，查不到再重取一次场景，接住本帧里新建或改名的节点；
    /// 名字和激活状态都按当前值核对。
    /// </summary>
    private static GameObject[] Named(string name, bool active)
    {
        CheckName(name);
        var found = SceneNodes(name, active, false);
        return found.Length > 0 ? found : SceneNodes(name, active, true);
    }

    private static GameObject[] SceneNodes(string name, bool active, bool refresh)
    {
        if (refresh || s_sceneFrame != Time.frameCount)
        {
            s_sceneNodes = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .ToLookup(node => node.name);
            s_sceneFrame = Time.frameCount;
        }
        return s_sceneNodes[name].Where(node => node != null && node.name == name && (!active || node.gameObject.activeInHierarchy))
            .Select(node => node.gameObject).ToArray();
    }

    private static GameObject[] Named(GameObject root, string name)
    {
        CheckName(name);
        return root.GetComponentsInChildren<Transform>(true).Where(node => node.name == name).Select(node => node.gameObject)
            .ToArray();
    }

    // 只按节点名找：名字里带“/”就是在写路径。
    private static void CheckName(string name) =>
        Assert.That(name, Does.Not.Contain("/"), $"只按唯一节点名找节点，不写路径：{name}");

    private static GameObject Single(string name, GameObject[] found, string where)
    {
        Assert.That(found, Has.Length.EqualTo(1), $"{where}名为 {name} 的节点应恰好一个");
        return found[0];
    }

    private static bool AtMostOne(string name, GameObject[] found, string where)
    {
        Assert.That(found, Has.Length.LessThanOrEqualTo(1), $"{where}名为 {name} 的节点多于一个");
        return found.Length == 1;
    }
}
