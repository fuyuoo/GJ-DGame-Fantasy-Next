using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class OfflineMergeBoardTests
{
    private static readonly FieldInfo s_sessionField =
        typeof(GameModule).GetField("s_offlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic); // redline-ok: 反射只用于注入离线棋盘会话，不用于断言
    private static readonly Type s_sessionType =
        typeof(IMergeBoardSession).Assembly.GetType("GameLogic.OfflineMergeBoardSession", true);

    /// <summary>断言用到的文本表 ID。界面逻辑里的同名常量是私有的，测试程序集看不到。</summary>
    internal static class Texts
    {
        public const int Skip = 51000006;
        public const int Bubble = 51000015;
        public const int Free = 51000016;
        public const int Get = 51000017;
        public const int Charging = 51000018;
        public const int NoStamina = 51000019;
        public const int UndoSell = 51000022;
        public const int UndoDelete = 51000023;
        public const int BagFull = 51000024;
        public const int UndoOccupied = 51000026;
        public const int CannotStore = 51000027;
        public const int RestoredReplay = 51000036;
        public const int LoadFailed = 51000037;
        public const int Saved = 51000038;
        public const int Cleared = 51000040;
        public const int DayDone = 51000042;
    }

    // Run 正在推进的协程，外层在底；用例正常结束时为空。
    private static readonly Stack<IEnumerator> s_running = new();

    /// <summary>
    /// 推进用例并展开嵌套协程，记下每一层。测试框架在嵌套协程抛异常时直接丢下外层、不调 Dispose，
    /// 用例和沿途协程（如 <see cref="PlayStep"/>）的 finally 都不执行，窗口、会话和事件订阅留给后续用例。
    /// 记下各层后由 <see cref="DisposeAbandoned"/> 在 TearDown 里补上清理。
    /// </summary>
    internal static IEnumerator Run(IEnumerator test)
    {
        s_running.Push(test);
        while (s_running.Count > 0)
        {
            var top = s_running.Peek();
            if (!top.MoveNext())
                s_running.Pop();
            else if (top.Current is IEnumerator nested)
                s_running.Push(nested);
            else
                yield return top.Current;
        }
    }

    /// <summary>从内到外 Dispose 失败时丢下的协程，执行它们挂起处外层的 finally；用例已经结束时什么也不做。</summary>
    internal static void DisposeAbandoned()
    {
        while (s_running.Count > 0)
            (s_running.Pop() as IDisposable)?.Dispose();
    }

    [TearDown]
    public void DisposeAbandonedTest() => DisposeAbandoned();

    [UnityTest]
    public IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingIn() => Run(GmCanMergeSaveReopenAndClearWithoutLoggingInSteps());

    private static IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingInSteps()
    {
        yield return LoadLogin();
        var gm = Find("MergeGmEntry");
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
        Assert.That(GameObject.Find("OnlineMergeEntry"), Is.Null);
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
            Assert.That(Find("TempEffect", active: false).activeSelf, Is.False, "开局没有选中框");
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);

            // 点选棋子：出现选中框，信息栏显示名称与说明。
            var merge = FirstMergeablePair(session);
            yield return Tap(merge.Source);
            Assert.That(Find("TempEffect").transform.position, Is.EqualTo(Find($"MergeCell{merge.Source}").transform.position));
            var piece = TbMergePieceConfig.DataMap[opening.Cells[merge.Source]];
            Assert.That(Find("TitleTxt").GetComponent<Text>().text, Is.EqualTo(G.R(piece.NameTextId)));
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
                Assert.That(Find($"MergeCell{item.Target}").transform.Find("Mask").gameObject.activeSelf, Is.False);
            yield return Capture("gm-offline-merged-unmasked");

            // 源格已空，再拖一次没有任何变化。
            var merged = session.State;
            yield return Drag(merge.Source, merge.Target);
            Assert.That(session.State, Is.SameAs(merged));
            Assert.That(commits, Has.Count.EqualTo(1));

            yield return Click(Find("SaveGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            var page = Find("GmMergeBoardUI");
            yield return Click(Find("CloseMergeBoard"));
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
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.False);
            Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()));
            yield return WaitForIcons(session);
            AssertBoard(session.State);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            if (session != null)
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardCommitted(OnCommitted);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>GM 面板快捷区只有客户端 GM 一列：服务器 GM、批量、其他三列不存在；GM 表每行一个可点的快捷按钮，按表顺序。</summary>
    [UnityTest]
    public IEnumerator GmPanelQuickAreaHasOnlyTheClientColumn() => Run(GmPanelQuickAreaHasOnlyTheClientColumnSteps());

    private static IEnumerator GmPanelQuickAreaHasOnlyTheClientColumnSteps()
    {
        yield return LoadLogin();
        try
        {
            yield return Click(Find("MergeGmEntry"));
            yield return WaitFor(() => GameObject.Find(nameof(GMPanel)) != null, "打开 GM 面板");
            var panel = Find(nameof(GMPanel)).transform;
            string[] Children(string path) =>
                panel.Find(path).Cast<Transform>().Select(child => child.name).ToArray();
            // 只剩信息区、输入执行区和客户端 GM 列，其余三列连同标题都不在。
            Assert.That(Children("Content"), Is.EqualTo(new[] { "BottomContent", "TopMsg" }));
            Assert.That(Children("Content/BottomContent"), Is.EqualTo(new[] { "Operations", "ClientTitle", "ClientGM" }));
            var buttons = panel.Find("Content/BottomContent/ClientGM/RightScroll/Viewport/m_tfRightQuickList")
                .GetComponentsInChildren<Button>();
            Assert.That(buttons, Is.Not.Empty, "GM 表有行，快捷区生成了按钮");
            Assert.That(buttons.Select(button => button.GetComponentInChildren<Text>().text).ToArray(),
                Is.EqualTo(TbGmConfig.DataList.Select(row => row.GmDesc).ToArray()), "GM 表每行一个快捷按钮");
            Assert.That(buttons.All(button => button.IsInteractable()), Is.True, "快捷按钮可点");
            yield return Capture("gm-panel-client-only");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GMPanel>();
        }
    }

    /// <summary>
    /// 读不了的 GM 存档：改表后配置指纹变了，旧档的玩法版本对不上；或者内容损坏。
    /// 打开时提示无法读档并按表开局，存档文件留着；清空后可以照常玩、保存和读回。
    /// </summary>
    [UnityTest]
    public IEnumerator UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearing() =>
        Run(UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearingSteps());

    private static IEnumerator UnreadableGmSaveShowsANoticeAndPlaysAgainAfterClearingSteps()
    {
        yield return LoadLogin();
        var gm = Find("MergeGmEntry");
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var rules = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            byte[] state = MergeGame.Create(rules, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).SaveState();
            var unreadable = new (string Name, string[] Rows)[]
            {
                ("旧版本的存档", new[] { "merge-outdated-version", "1", Convert.ToBase64String(state) }),
                ("内容被截断的存档", new[]
                    { rules.PlayVersion, "1", Convert.ToBase64String(state.Take(state.Length - 1).ToArray()) })
            };
            foreach (var (name, rows) in unreadable)
            {
                File.WriteAllLines(slot, rows);
                s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
                LogAssert.Expect(LogType.Error, new Regex("GM 离线棋盘读档失败"));
                yield return OpenGmBoard(gm, $"{name}：仍能打开棋盘页");
                var session = GameModule.OfflineMergeBoard;
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.LoadFailed)), $"{name}：提示无法读档");
                Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()), $"{name}：按表开局");
                AssertBoard(session.State);
                Assert.That(File.Exists(slot), Is.True, $"{name}：读档失败不动存档文件");

                yield return Click(Find("ClearGMBoard"));
                yield return Click(Find("ClearGMBoard"));
                Assert.That(File.Exists(slot), Is.False, $"{name}：清空删掉存档");
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Cleared)));

                // 清空后可玩：合成、保存，重新打开读回进度。
                var merge = FirstMergeablePair(session);
                yield return Drag(merge.Source, merge.Target);
                Assert.That(session.State.Cells[merge.Target], Is.EqualTo(merge.Result), $"{name}：清空后可以合成");
                yield return WaitForPresentation(session);
                yield return Click(Find("SaveGMBoard"));
                Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Saved)));
                var saved = session.State;
                yield return Click(Find("CloseMergeBoard"));
                s_sessionField.SetValue(null, Activator.CreateInstance(s_sessionType, slot, null));
                yield return OpenGmBoard(gm, $"{name}：重新打开棋盘页");
                session = GameModule.OfflineMergeBoard;
                Assert.That(session.State.Cells, Is.EqualTo(saved.Cells), $"{name}：新存档读回进度");
                Assert.That(Feedback(), Is.Not.EqualTo(G.R(Texts.LoadFailed)));
                AssertBoard(session.State);
                yield return Click(Find("CloseMergeBoard"));
                File.Delete(slot);
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 表现任务：收益（合成结果、遮罩揭开、体力、临时奖励仓）在动画落地时才显示；播放中的格子锁定、其余格子照常；
    /// 中途关闭页面后重新打开直接是终态。用受控配置把一对可合成的棋子摆到奖励遮罩旁边。
    /// </summary>
    [UnityTest]
    public IEnumerator PresentationLandsGainsLocksCellsAndSkipsToLatestOnClose() =>
        Run(PresentationLandsGainsLocksCellsAndSkipsToLatestOnCloseSteps());

    private static IEnumerator PresentationLandsGainsLocksCellsAndSkipsToLatestOnCloseSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var (rules, source, target, reward, rewards) = RulesWithPairBesideRewardMask(production);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            // 放慢补间，留出足够的帧在落地前后各断言一次。
            Time.timeScale = 0.2f;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            int piece = opening.Cells[source];
            int result = rules.Pieces[piece].MergeResultId;
            int stamina = rewards.Where(item => item.Type == RewardType.Stamina).Sum(item => item.Count);
            int stored = rewards.Where(item => item.Type == RewardType.Piece).Sum(item => item.Count);
            Assert.That(stamina, Is.GreaterThan(0), "受控配置的奖励含体力");
            Assert.That(stored, Is.GreaterThan(0), "受控配置的奖励含棋子");
            AssertBoard(opening);
            AssertTopBar(opening);
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "临时奖励仓为空时入口隐藏");

            yield return Drag(source, target);
            // 逻辑立即结算。
            var merged = session.State;
            Assert.That(merged.Cells[target], Is.EqualTo(result));
            Assert.That(merged.States[reward], Is.EqualTo(CellState.HalfMask));
            Assert.That(merged.Stamina, Is.EqualTo(opening.Stamina + stamina));
            Assert.That(merged.RewardDepot.Count, Is.EqualTo(stored));
            // 落地前界面还是旧值。
            Assert.That(IconName(target), Is.EqualTo(TbMergePieceConfig.DataMap[piece].Icon), "合成结果落地前目标格显示旧棋子");
            Assert.That(MaskActive(reward), Is.True, "遮罩揭开前仍盖着");
            AssertTopBar(opening);
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "奖励棋子落地前入口不出现");
            yield return Capture("presentation-before-landing");

            // 播放中的格子被锁定：拖它没有产生指令。
            yield return Drag(target, source);
            Assert.That(session.State, Is.SameAs(merged), "锁定格拒绝操作");
            // 其他格子照常操作，不用等动画。
            var other = FirstMergeablePair(session, source, target);
            yield return Drag(other.Source, other.Target);
            var afterOther = session.State;
            Assert.That(afterOther, Is.Not.SameAs(merged), "未锁定的格子可以操作");
            Assert.That(afterOther.Cells[other.Target], Is.EqualTo(other.Result));
            Assert.That(MaskActive(reward), Is.True, "第一条的表现仍在播放");

            yield return WaitForPresentation(session);
            yield return WaitForIcons(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(MaskActive(reward), Is.False);
            var depot = Find("MergeRewardDepot");
            Assert.That(depot.transform.Find("RewardDepot/Rewards/Kuang/RedDot/GameText").GetComponent<Text>().text,
                Is.EqualTo(stored.ToString()));
            Assert.That(depot.transform.Find("RewardDepot/Rewards/Kuang/Reward").GetComponent<Image>().sprite.name,
                Is.EqualTo(TbMergePieceConfig.DataMap[session.State.RewardDepot[^1]].Icon), "入口显示最后入仓的棋子");
            yield return Capture("presentation-after-landing");

            // 再合成一次，动画中途关闭页面；重新打开直接显示终态。
            var last = FirstMergeablePair(session);
            int lastPiece = session.State.Cells[last.Target];
            yield return Drag(last.Source, last.Target);
            Assert.That(session.State.Cells[last.Target], Is.EqualTo(last.Result));
            Assert.That(IconName(last.Target), Is.EqualTo(TbMergePieceConfig.DataMap[lastPiece].Icon), "关闭时表现还没落地");
            var page = Find("GmMergeBoardUI");
            yield return Click(Find("CloseMergeBoard"));
            Assert.That(page == null, Is.True);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            var item = (RectTransform)cell.transform.Find("ItemRoot/Item");
            var raycaster = cell.GetComponentInParent<GraphicRaycaster>();
            var camera = raycaster.eventCamera;
            PointerEventData PointerOver(int index) => new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                // pressEventCamera 取自按下时命中的射线模块。
                pointerPressRaycast = new RaycastResult { module = raycaster },
                position = RectTransformUtility.WorldToScreenPoint(camera, Find($"MergeCell{index}").transform.position)
            };

            ExecuteEvents.Execute(cell, PointerOver(source), ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(cell, PointerOver(over), ExecuteEvents.dragHandler);
            yield return null;
            Assert.That(Vector3.Distance(item.position, Find($"MergeCell{over}").transform.position), Is.LessThan(0.01f),
                "拖动中的棋子在指针位置");
            Assert.That(item.parent.name, Is.EqualTo("tempFly"), "拖动中的棋子画在棋盘上面一层");
            yield return Capture("dragging-follows-pointer");
            // 松手时没有落在任何格子上。
            ExecuteEvents.Execute(cell, PointerOver(over), ExecuteEvents.endDragHandler);
            yield return null;
            Assert.That(session.State, Is.SameAs(opening), "没有落在格子上不产生指令");
            Assert.That(item.parent, Is.SameAs(cell.transform.Find("ItemRoot")));
            Assert.That(item.localPosition, Is.EqualTo(Vector3.zero), "棋子回到原格");
            Assert.That(item.localScale, Is.EqualTo(Vector3.one));
            AssertBoard(opening);

            var maskedCell = Find($"MergeCell{masked}");
            var maskedItem = maskedCell.transform.Find("ItemRoot/Item");
            ExecuteEvents.Execute(maskedCell, PointerOver(masked), ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(maskedCell, PointerOver(over), ExecuteEvents.dragHandler);
            Assert.That(maskedItem.parent, Is.SameAs(maskedCell.transform.Find("ItemRoot")), "遮罩格的棋子拖不起来");
            ExecuteEvents.Execute(maskedCell, PointerOver(over), ExecuteEvents.endDragHandler);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// GM 离线棋盘用受控配置走完一轮生产：发射器产出 → 合成 → 气泡 → 释放 → 收取 → 领取。
    /// 每类表现任务在落地前后各断言一次：产出的棋子、合成后掉落的气泡、收取的体力、领取的棋子都在动画落地时才显示；
    /// 花掉的体力立即扣；发射器在产出动画期间可以连点；体力倒计时、充能遮罩和跳过按钮随状态显隐。
    /// </summary>
    [UnityTest]
    public IEnumerator ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLand() =>
        Run(ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLandSteps());

    private static IEnumerator ProductionPresentsOutputBubbleCollectAndClaimWhenTheyLandSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            Time.timeScale = 0.2f;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            var settings = rules.Settings;
            int emitter = config.Emitter, first = config.Emitter - 1, second = config.Emitter + 1;
            string producedIcon = TbMergePieceConfig.DataMap[config.Produced].Icon;
            string resourceIcon = TbMergePieceConfig.DataMap[config.Resource].Icon;
            AssertBoard(opening);
            AssertTopBar(opening);
            Assert.That(opening.Stamina, Is.EqualTo(settings.StaminaMax), "受控配置开局体力是满的");
            Assert.That(Find("EnergyGrowthBG", active: false).activeSelf, Is.False, "体力满时不显示恢复倒计时");
            Assert.That(EmitterBadge(emitter), Is.True, "可激活的发射器显示体力角标");
            Assert.That(ChargeActive(emitter), Is.False);

            // 产出：第一次点是选中，再点才产出。花掉的体力立即扣，棋子落地才出现。
            yield return Tap(emitter);
            Assert.That(session.State, Is.SameAs(opening), "第一次点击只是选中");
            Assert.That(GameObject.Find("CDSkip"), Is.Null, "没有在充能时不显示跳过按钮");
            yield return Tap(emitter);
            var produced = session.State;
            Assert.That(produced.Cells[first], Is.EqualTo(config.Produced), "产出落在离发射器最近的空格");
            Assert.That(produced.Stamina, Is.EqualTo(opening.Stamina - settings.EmitterStaminaCost));
            Assert.That(IconName(first), Is.Null, "产出的棋子落地前不显示");
            Assert.That(Shown("EnergyValue"), Is.EqualTo(produced.Stamina.ToString()), "花掉的体力立即扣");
            string countdown = Shown("LeftTimeTxt");
            Assert.That(countdown, Does.Match(@"^\d\d:\d\d$"), "体力低于上限时显示恢复倒计时");
            int left = int.Parse(countdown[..2]) * 60 + int.Parse(countdown[3..]);
            Assert.That(left, Is.InRange(settings.StaminaRecoverSeconds - 10, settings.StaminaRecoverSeconds));
            // 产出动画期间发射器不锁，可以连点。
            yield return Tap(emitter);
            Assert.That(session.State.Cells[second], Is.EqualTo(config.Produced), "发射器在产出动画期间可以连点");
            Assert.That(IconName(second), Is.Null);
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            Assert.That(IconName(first), Is.EqualTo(producedIcon));
            yield return Capture("gm-offline-produced-charging");

            // 受控配置每层只有 2 次：发射器进入充能，角标换成时钟遮罩，选中时出现跳过按钮。
            Assert.That(session.State.ChargeEndTime(emitter), Is.GreaterThan(0));
            yield return WaitFor(() => ChargeActive(emitter), "充能中的发射器显示时钟遮罩");
            Assert.That(EmitterBadge(emitter), Is.False, "充能中不显示体力角标");
            Assert.That(Find($"MergeCell{emitter}").transform.Find("ItemRoot/Item/Superscript/CDImg/CDMask")
                .GetComponent<Image>().fillAmount, Is.InRange(0.9f, 1f), "遮罩按剩余时间占比填充");
            var charging = session.State;
            yield return Tap(emitter);
            Assert.That(session.State, Is.SameAs(charging), "充能中点击发射器不产出");
            yield return WaitFor(() => TipText() == G.R(Texts.Charging), "充能中点击发射器提示“恢复中”");
            int skipPrice = MergeGame.SkipChargePrice(rules, session.Project(), emitter);
            Assert.That(Find("CDSkip").GetComponentInChildren<Text>().text, Is.EqualTo(PriceLabel(skipPrice, Texts.Skip)));
            yield return Click(Find("CDSkip"));
            Assert.That(session.State.ChargeEndTime(emitter), Is.Zero, "跳过充能后发射器恢复可用");
            Assert.That(session.State.Diamond, Is.EqualTo(charging.Diamond - skipPrice));
            yield return WaitFor(() => !ChargeActive(emitter) && EmitterBadge(emitter) && GameObject.Find("CDSkip") == null,
                "时钟遮罩和跳过按钮消失，体力角标回来");

            // 合成：解开上方的奖励遮罩（体力入账、棋子进临时奖励仓），并在最近的空格掉落气泡。
            var beforeMerge = session.State;
            yield return Drag(second, first);
            var merged = session.State;
            Assert.That(merged.Cells[first], Is.EqualTo(config.Merged));
            Assert.That(merged.States[second], Is.EqualTo(CellState.Bubble));
            Assert.That(merged.Cells[second], Is.EqualTo(config.Resource));
            Assert.That(merged.RewardDepot, Is.EqualTo(new[] { config.Produced }));
            Assert.That(IconName(first), Is.EqualTo(producedIcon), "合成结果落地前目标格显示旧棋子");
            Assert.That(BubbleActive(second), Is.False, "气泡落地前不显示");
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "奖励棋子落地前临时奖励仓入口不出现");
            Assert.That(Shown("EnergyValue"), Is.EqualTo(beforeMerge.Stamina.ToString()), "奖励体力落地前顶栏是旧值");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(BubbleActive(second), Is.True, "气泡落地后显示");
            Assert.That(IconName(second), Is.EqualTo(resourceIcon));
            Assert.That(session.State.Stamina, Is.GreaterThanOrEqualTo(settings.StaminaMax), "受控配置的奖励把体力加到上限以上");
            Assert.That(Find("EnergyGrowthBG", active: false).activeSelf, Is.False, "体力不低于上限时倒计时隐藏");
            Assert.That(Find("MergeRewardDepot").transform.Find("RewardDepot/Rewards/Kuang/RedDot/GameText")
                .GetComponent<Text>().text, Is.EqualTo("1"));
            yield return Capture("gm-offline-merged-bubble");

            // 气泡：选中后出现戳破和钻石释放两个按钮；释放保留原棋子，气泡破掉后才消失。
            yield return Tap(second);
            yield return WaitFor(() => GameObject.Find("PopBubble") != null, "表现播完后，选中的气泡出现戳破按钮");
            Assert.That(Find("PopBubble").GetComponent<Button>().IsInteractable(), Is.True);
            int releasePrice = MergeGame.BubbleReleasePrice(rules, session.Project(), second);
            Assert.That(Find("PopByDiamond").GetComponentInChildren<Text>().text, Is.EqualTo(PriceLabel(releasePrice, Texts.Get)));
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.Bubble)), "气泡的说明是来源的固定文案");
            yield return Capture("gm-offline-bubble-selected");
            yield return Click(Find("PopByDiamond"));
            var released = session.State;
            Assert.That(released.States[second], Is.EqualTo(CellState.Normal));
            Assert.That(released.Cells[second], Is.EqualTo(config.Resource), "释放保留原棋子");
            Assert.That(released.Diamond, Is.EqualTo(merged.Diamond - releasePrice));
            Assert.That(BubbleActive(second), Is.True, "气泡破掉前仍罩着");
            yield return WaitFor(() => !BubbleActive(second) && GameObject.Find("PopBubble") == null,
                "气泡破掉后消失，气泡按钮隐藏");

            // 收取：再点一次已选中的资源棋子。棋子立即拿走，体力飞到顶栏落地才入账。
            yield return Tap(second);
            var collected = session.State;
            Assert.That(collected.Cells[second], Is.Zero);
            Assert.That(collected.Stamina, Is.EqualTo(released.Stamina + rules.Pieces[config.Resource].ResourceValue));
            Assert.That(Shown("EnergyValue"), Is.EqualTo(released.Stamina.ToString()), "收取的体力落地前顶栏是旧值");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(Find("TempEffect", active: false).activeSelf, Is.False, "收取后选中框隐藏");
            yield return Capture("gm-offline-collected");

            // 领取：点临时奖励仓入口，棋子飞到第一个空格落地才出现。
            ClickButton(Find("MergeRewardDepot").transform.Find("RewardDepot/Rewards").GetComponent<Button>());
            yield return null;
            var claimed = session.State;
            Assert.That(claimed.RewardDepot, Is.Empty);
            Assert.That(claimed.Cells[second], Is.EqualTo(config.Produced), "领取到行优先第一个空格");
            Assert.That(IconName(second), Is.Null, "领取的棋子落地前不显示");
            yield return WaitForPresentation(session);
            AssertBoard(session.State);
            Assert.That(IconName(second), Is.EqualTo(producedIcon));
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "领完后入口隐藏");
            yield return Capture("gm-offline-claimed");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 戳破气泡的表现任务：用受控配置产出两个棋子并合成，掉出一个带气泡的资源棋子，选中后点戳破。
    /// 逻辑立即换成替换棋子；气泡破掉前格子仍显示气泡和里面的原棋子，破掉后显示替换棋子并与逻辑一致。
    /// </summary>
    [UnityTest]
    public IEnumerator PoppedBubbleShowsItsReplacementWhenThePopLands() =>
        Run(PoppedBubbleShowsItsReplacementWhenThePopLandsSteps());

    private static IEnumerator PoppedBubbleShowsItsReplacementWhenThePopLandsSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            Time.timeScale = 0.2f;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int emitter = config.Emitter, first = config.Emitter - 1, second = config.Emitter + 1;
            int replacement = rules.Settings.BubbleExpirePieceId;
            string resourceIcon = TbMergePieceConfig.DataMap[config.Resource].Icon;
            string replacementIcon = replacement == 0 ? null : TbMergePieceConfig.DataMap[replacement].Icon;
            Assert.That(replacementIcon, Is.Not.EqualTo(resourceIcon), "替换棋子与气泡里的棋子显示不同");

            // 摆出气泡：第一次点是选中，再点两次产出两个棋子，合成后在最近的空格掉落气泡。
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return WaitForPresentation(session);
            yield return Drag(second, first);
            yield return WaitForPresentation(session);
            var bubbled = session.State;
            Assert.That(bubbled.States[second], Is.EqualTo(CellState.Bubble));
            Assert.That(bubbled.Cells[second], Is.EqualTo(config.Resource));
            Assert.That(BubbleActive(second), Is.True);
            Assert.That(IconName(second), Is.EqualTo(resourceIcon));

            yield return Tap(second);
            yield return WaitFor(() => GameObject.Find("PopBubble") != null, "选中的气泡出现戳破按钮");
            yield return Click(Find("PopBubble"));
            // 逻辑立即结算：气泡结束，格子换成替换棋子，不花资源。
            var popped = session.State;
            Assert.That(popped.States[second], Is.EqualTo(replacement == 0 ? CellState.Empty : CellState.Normal));
            Assert.That(popped.Cells[second], Is.EqualTo(replacement), "戳破后是气泡到期的替换棋子");
            Assert.That(popped.Diamond, Is.EqualTo(bubbled.Diamond), "戳破不花钻石");
            // 气泡破掉前界面还是旧的。
            Assert.That(BubbleActive(second), Is.True, "气泡破掉前仍罩着");
            Assert.That(IconName(second), Is.EqualTo(resourceIcon), "气泡破掉前格子仍显示气泡里的棋子");
            AssertTopBar(bubbled);
            yield return Capture("gm-offline-pop-before-landing");
            // 播放中的格子被锁定：拖它没有产生指令。
            yield return Drag(second, first);
            Assert.That(session.State, Is.SameAs(popped), "戳破表现播放中格子锁定");

            yield return WaitFor(() => !BubbleActive(second), "气泡破掉后消失");
            yield return WaitForPresentation(session);
            Assert.That(IconName(second), Is.EqualTo(replacementIcon), "气泡破掉后显示替换棋子");
            AssertBoard(popped);
            AssertTopBar(popped);
            Assert.That(GameObject.Find("PopBubble"), Is.Null, "气泡按钮隐藏");
            yield return Capture("gm-offline-popped");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            string countdown = Shown("LeftTimeTxt");
            long start = session.LogicalTime;
            yield return WaitFor(() => session.LogicalTime >= start + 2, "等待 2 个逻辑秒", 5);
            yield return null;
            Assert.That(Shown("LeftTimeTxt"), Is.Not.EqualTo(countdown), "体力倒计时逐秒变化");
            Assert.That(IconName(cell), Is.EqualTo(sentinel.name), "无关格没有被重新显示");
            Assert.That(card.anchoredPosition, Is.EqualTo(moved), "订单卡没有被重新排位");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>
    /// 局部刷新-到点更新：受控规则把体力恢复、充能、气泡时限设为几秒。不操作时体力到点加一，充能遮罩逐秒收起、
    /// 结束时换回体力角标，气泡到点变成替换棋子；无关格的哨兵图一直在。
    /// </summary>
    [UnityTest]
    public IEnumerator TimedChangesShowWithoutInput() => Run(TimedChangesShowWithoutInputSteps());

    private static IEnumerator TimedChangesShowWithoutInputSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        Sprite sentinel = null;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, staminaRecoverSeconds: 3, chargeSeconds: 8, bubbleSeconds: 5);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int emitter = config.Emitter, first = config.Emitter - 1, second = config.Emitter + 1;
            string producedIcon = TbMergePieceConfig.DataMap[config.Produced].Icon;
            string resourceIcon = TbMergePieceConfig.DataMap[config.Resource].Icon;
            int replacement = rules.Settings.BubbleExpirePieceId;
            string replacementIcon = replacement == 0 ? null : TbMergePieceConfig.DataMap[replacement].Icon;
            int cell = UnrelatedCell(session);
            sentinel = PutSentinel(cell);

            // 产出两次：体力低于上限，发射器进入充能。
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return WaitFor(() => IconName(first) == producedIcon && IconName(second) == producedIcon, "产出落地");

            int stamina = int.Parse(Shown("EnergyValue"));
            Assert.That(stamina, Is.LessThan(rules.Settings.StaminaMax));
            yield return WaitFor(() => Shown("EnergyValue") == (stamina + 1).ToString(), "体力到点加一", 6);

            yield return WaitFor(() => ChargeActive(emitter), "充能中的发射器显示时钟遮罩");
            var mask = Find($"MergeCell{emitter}").transform.Find("ItemRoot/Item/Superscript/CDImg/CDMask").GetComponent<Image>();
            float fill = mask.fillAmount;
            yield return WaitFor(() => mask.fillAmount < fill, "充能遮罩逐秒收起", 3);
            yield return WaitFor(() => !ChargeActive(emitter) && EmitterBadge(emitter), "充能结束换回体力角标", 10);

            // 合成掉出带气泡的资源棋子，气泡到点变成替换棋子。
            yield return Drag(second, first);
            Assert.That(session.State.States[second], Is.EqualTo(CellState.Bubble));
            yield return WaitFor(() => BubbleActive(second) && IconName(second) == resourceIcon, "气泡落地");
            yield return WaitFor(() => !BubbleActive(second) && IconName(second) == replacementIcon, "气泡到点变成替换棋子", 7);
            Assert.That(IconName(cell), Is.EqualTo(sentinel.name), "无关格没有被重新显示");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>
    /// 局部刷新-变化点重算：充能中跳过充能后遮罩立即消失，体力仍在下一点恢复的时间到账，
    /// 不会停在跳过前求出的充能结束时间上。
    /// </summary>
    [UnityTest]
    public IEnumerator SkippingAChargeRecomputesTheNextChangePoint() => Run(SkippingAChargeRecomputesTheNextChangePointSteps());

    private static IEnumerator SkippingAChargeRecomputesTheNextChangePointSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            const int recover = 4;
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, staminaRecoverSeconds: recover);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            int emitter = config.Emitter;
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return Tap(emitter);
            yield return WaitFor(() => ChargeActive(emitter) && GameObject.Find("CDSkip") != null, "充能中出现跳过按钮");
            yield return Click(Find("CDSkip"));
            Assert.That(session.State.ChargeEndTime(emitter), Is.Zero);
            yield return WaitFor(() => !ChargeActive(emitter) && EmitterBadge(emitter), "跳过后充能遮罩消失");

            var projected = session.Project();
            Assert.That(projected.Stamina, Is.LessThan(rules.Settings.StaminaMax));
            long due = projected.StaminaAnchor + recover;
            string expected = (projected.Stamina + 1).ToString();
            yield return WaitFor(() => Shown("EnergyValue") == expected, "下一点体力恢复到账", recover + 2);
            Assert.That(session.LogicalTime, Is.InRange(due, due + 1), "体力按时到账");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>体力不足时点击发射器：指令被拒绝、状态不变，弹出“体力不足”提示。</summary>
    [UnityTest]
    public IEnumerator EmitterTapWithoutStaminaShowsATip() => Run(EmitterTapWithoutStaminaShowsATipSteps());

    private static IEnumerator EmitterTapWithoutStaminaShowsATipSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = ProductionRules(production, stamina: 0);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            Assert.That(opening.Stamina, Is.Zero);
            yield return Tap(config.Emitter);
            yield return Tap(config.Emitter);
            Assert.That(session.State, Is.SameAs(opening), "体力不足时不产出、不扣体力");
            yield return WaitFor(() => TipText() == G.R(Texts.NoStamina), "弹出“体力不足”提示");
            yield return Capture("gm-offline-no-stamina-tip");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>提示-棋盘连续被拒：“体力不足”还在显示时把发射器拖进背包被拒，提示立即换成“不能入包”。</summary>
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
            var config = ProductionRules(production, stamina: 0);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            yield return Tap(config.Emitter);
            yield return Tap(config.Emitter);
            yield return WaitFor(() => TipText() == G.R(Texts.NoStamina), "弹出“体力不足”提示");
            yield return DragToBag(config.Emitter);
            Assert.That(session.State, Is.SameAs(opening), "体力不足不产出，发射器不能入包");
            Assert.That(TipText(), Is.EqualTo(G.R(Texts.CannotStore)), "第二条提示立即替换第一条");
            yield return Capture("gm-offline-consecutive-rejections-tip");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 资源奖励飞向顶栏对应的图标：出售得金币、收取体力资源棋子、领日奖励得钻石（交付订单的金币从订单卡飞出，一并检查）。
    /// 每个飞行图标消失前最后一帧离落点图标的距离小于起点距离的 10%。
    /// 受控配置在处置用的局面上把第 1 天的订单只留一张，日奖励只给钻石。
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
            tables.Days = production.Days.Select((day, index) => index == 0
                ? new MergeDay(day.Day, new[] { new RewardEntry(RewardType.Diamond, 0, 3) }, new[] { day.OrderIds[0] })
                : day).ToArray();
            var rules = MergeRules.FromTables(tables);
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var flights = new List<Flight>();

            // 出售：金币从这一格飞出。
            yield return Tap(config.SellCell);
            yield return Click(Find("Sell"));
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

            // 交付唯一的订单（金币从订单卡飞出），再领日奖励：钻石从奖励弹窗所在的屏幕中央飞出。
            foreach (var need in rules.Orders[rules.Days[0].OrderIds[0]].Requirements)
            {
                for (int i = 0; i < need.Count; i++)
                    Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(session.State.States.ToList().IndexOf(CellState.Empty),
                        need.PieceId, 0), out var placed) && placed == MergeRejection.None, Is.True, "GM 摆出订单要的棋子");
            }
            yield return WaitForPresentation(session);
            yield return Click(Find("MergeOrder0").transform.Find("OrdeItem/GameButton").gameObject);
            yield return TrackFlights(session, flights);
            yield return WaitFor(() => GameObject.Find("MergeDayRewardEntry") != null, "出现领取日奖励入口", 30);
            yield return Click(Find("Img_daygift_button"));
            yield return WaitFor(() => GameObject.Find("MergePopupReward") != null, "弹出奖励弹窗");
            yield return WaitFor(() => Find("Btn_green1").GetComponent<Button>().IsInteractable(), "入场播完后可以点领取", 30);
            yield return Click(Find("Btn_green1"));
            yield return TrackFlights(session, flights);

            var topBar = Find(nameof(GmMergeBoardUI)).transform.Find("Design/TopBar");
            foreach (var (type, node) in new[]
                     {
                         (RewardType.Gold, "CoinPart/CoinImg"), (RewardType.Stamina, "EnergyPart/EnergyImg"),
                         (RewardType.Diamond, "DiamondPart/DiamondImg")
                     })
            {
                string icon = TbMergeResourceConfig.DataMap[(MergeRewardType)type].Icon;
                var target = topBar.Find(node).position;
                var matched = flights.Where(flight => flight.Icon == icon).ToArray();
                Assert.That(matched, Is.Not.Empty, $"{type} 有飞行图标");
                foreach (var flight in matched)
                    Assert.That(Vector3.Distance(flight.Last, target),
                        Is.LessThan(0.1f * Vector3.Distance(flight.Start, target)), $"{type} 的飞行图标落在顶栏 {node}");
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>一个飞行图标：图标名、第一次看到时的位置和消失前最后一帧的位置。</summary>
    private sealed class Flight
    {
        public string Icon;
        public Vector3 Start;
        public Vector3 Last;
    }

    /// <summary>逐帧记录飞行层里的飞行图标，直到表现任务全部落地、飞行图标都消失。</summary>
    private static IEnumerator TrackFlights(IMergeBoardSession session, List<Flight> flights)
    {
        var layer = Find("tempFly").transform;
        var seen = new Dictionary<int, Flight>();
        var deadline = Time.realtimeSinceStartup + 30;
        while (true)
        {
            bool flying = false;
            foreach (Transform child in layer)
            {
                if (child.name != "MergeRewardFly")
                    continue;
                flying = true;
                if (!seen.TryGetValue(child.GetInstanceID(), out var flight))
                {
                    seen[child.GetInstanceID()] = flight = new Flight
                        { Icon = child.GetComponent<Image>().sprite.name, Start = child.position };
                    flights.Add(flight);
                }
                flight.Last = child.position;
            }
            if (!flying && PresentationLanded(session))
                yield break;
            Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "表现任务全部落地");
            yield return null;
        }
    }

    /// <summary>
    /// GM 离线棋盘用受控配置走一遍处置与背包：出售 → 撤销 → 删除 → 撤销 → 入包 → 扩容 → 出包。
    /// 出售的金币在动画落地时才入账（落地前顶栏是旧值、棋子还在、不能撤销）；撤销、入包、出包、扩容立即更新。
    /// 撤销的原格被占、背包满时被拒绝并有提示。背包面板的格数、扩容价取自传入的规则配置（初始 1 格、上限 3 格）。
    /// </summary>
    [UnityTest]
    public IEnumerator DisposalLandsSaleGoldAndBackpackUpdatesAtOnce() => Run(DisposalLandsSaleGoldAndBackpackUpdatesAtOnceSteps());

    private static IEnumerator DisposalLandsSaleGoldAndBackpackUpdatesAtOnceSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = DisposalRules(production);
            var rules = config.Rules;
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, rules);
            s_sessionField.SetValue(null, session);
            Time.timeScale = 0.2f;
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            var opening = session.State;
            int sellCell = config.SellCell, deleteCell = config.DeleteCell, empty = config.Empty;
            var sold = rules.Pieces[opening.Cells[sellCell]];
            var deleted = rules.Pieces[opening.Cells[deleteCell]];
            string soldIcon = TbMergePieceConfig.DataMap[sold.Id].Icon;
            AssertBoard(opening);
            AssertTopBar(opening);
            Assert.That(GameObject.Find("Sell"), Is.Null, "没有选中时不显示出售按钮");
            Assert.That(GameObject.Find("Revert"), Is.Null, "没有处置过时不显示撤销按钮");

            // 出售：逻辑立即结算；金币飞到顶栏落地才入账，落地前不能撤销。
            yield return Tap(sellCell);
            Assert.That(Find("Sell").GetComponent<Button>().IsInteractable(), Is.True, "出售棋子显示出售按钮");
            Assert.That(GameObject.Find("Delete"), Is.Null, "出售棋子不显示删除按钮");
            yield return Click(Find("Sell"));
            var afterSale = session.State;
            Assert.That(afterSale.Cells[sellCell], Is.Zero);
            Assert.That(afterSale.Gold, Is.EqualTo(opening.Gold + sold.SellPrice), "金币按棋子表的售价结算");
            Assert.That(Shown("CoinValue"), Is.EqualTo(opening.Gold.ToString()), "出售的金币落地前顶栏是旧值");
            Assert.That(IconName(sellCell), Is.EqualTo(soldIcon), "出售表现播完前棋子还在");
            Assert.That(GameObject.Find("Revert"), Is.Null, "出售表现播完前不能撤销");
            yield return WaitForPresentation(session);
            AssertBoard(afterSale);
            AssertTopBar(afterSale);
            Assert.That(Find("TempEffect", active: false).activeSelf, Is.False, "出售后选中框隐藏");
            Assert.That(Find("TitleTxt").GetComponent<Text>().text, Is.EqualTo(G.R(TbMergePieceConfig.DataMap[sold.Id].NameTextId)),
                "出售后标题仍是被出售的棋子");
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.UndoSell, sold.SellPrice)), "说明行写撤销要花的金币");
            Assert.That(GameObject.Find("Sell"), Is.Null);
            yield return Capture("gm-offline-sold-undo-button");

            // 撤销：棋子回到原格、金币扣回，立即显示。
            yield return Click(Find("Revert"));
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sold.Id));
            Assert.That(session.State.Gold, Is.EqualTo(opening.Gold));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            Assert.That(GameObject.Find("Revert"), Is.Null, "撤销后记录用掉");
            yield return Capture("gm-offline-undone");

            // 原格被占：撤销被拒绝并提示，腾出格子后还能撤。
            yield return Tap(sellCell);
            yield return Click(Find("Sell"));
            yield return WaitForPresentation(session);
            yield return Drag(deleteCell, sellCell);
            yield return Tap(empty);
            var occupied = session.State;
            yield return Click(Find("Revert"));
            Assert.That(session.State, Is.SameAs(occupied), "原格被占时撤销不生效");
            yield return WaitFor(() => TipText() == G.R(Texts.UndoOccupied), "提示原位置已被占用");
            GameModule.UIModule.CloseWindow<TipsUI>();
            yield return Drag(sellCell, deleteCell);
            yield return Tap(empty);
            yield return Click(Find("Revert"));
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sold.Id), "腾出原格后撤销成功");
            Assert.That(session.State.Gold, Is.EqualTo(opening.Gold));
            AssertBoard(session.State);
            AssertTopBar(session.State);

            // 删除：不加金币；撤销不花金币。
            yield return Tap(deleteCell);
            Assert.That(Find("Delete").GetComponent<Button>().IsInteractable(), Is.True, "删除棋子显示删除按钮");
            Assert.That(GameObject.Find("Sell"), Is.Null, "删除棋子不显示出售按钮");
            yield return Click(Find("Delete"));
            var afterDelete = session.State;
            Assert.That(afterDelete.Cells[deleteCell], Is.Zero);
            Assert.That(afterDelete.Gold, Is.EqualTo(opening.Gold));
            Assert.That(IconName(deleteCell), Is.EqualTo(TbMergePieceConfig.DataMap[deleted.Id].Icon), "删除表现播完前棋子还在");
            Assert.That(GameObject.Find("Revert"), Is.Null, "删除表现播完前不能撤销");
            AssertTopBar(opening);
            yield return Capture("gm-offline-delete-before-landing");
            yield return WaitForPresentation(session);
            AssertBoard(afterDelete);
            AssertTopBar(afterDelete);
            yield return Capture("gm-offline-deleted");
            Assert.That(Feedback(), Is.EqualTo(G.R(Texts.UndoDelete)));
            yield return Click(Find("Revert"));
            Assert.That(session.State.Cells[deleteCell], Is.EqualTo(deleted.Id));
            AssertBoard(session.State);
            AssertTopBar(session.State);

            // 入包：拖到背包按钮上，立即离开棋盘。受控配置只有 1 格，第二个被拒绝并提示。
            yield return DragToBag(sellCell);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sold.Id }));
            Assert.That(session.State.Cells[sellCell], Is.Zero);
            AssertBoard(session.State);
            var stored = session.State;
            yield return DragToBag(deleteCell);
            Assert.That(session.State, Is.SameAs(stored), "背包满时入包不生效");
            yield return WaitFor(() => TipText() == G.R(Texts.BagFull), "提示背包已满");
            GameModule.UIModule.CloseWindow<TipsUI>();

            // 背包面板：列出到上限为止的 3 格，第 1 格有棋子，只有下一格显示扩容价。
            yield return Click(Find("BtnBag"));
            yield return WaitFor(() => GameObject.Find("MergeBagSlot0") != null, "打开背包面板");
            yield return WaitForIcons(session);
            Assert.That(GameObject.Find($"MergeBagSlot{rules.Settings.BackpackMaxSlots}"), Is.Null, "格数取规则配置的上限");
            AssertBag(session);
            Assert.That(BagSlot(0, "Item").GetComponent<Image>().sprite.name, Is.EqualTo(soldIcon));
            int price = rules.BackpackExpandPrices[2];
            Assert.That(BagSlot(1, "UnLockSlotButton/GameText").GetComponent<Text>().text, Is.EqualTo(price.ToString()));
            yield return Capture("gm-offline-bag-stored");

            // 扩容：扣钻石加一格，立即更新；下一格换成下一档价格。
            yield return Click(BagSlot(1, "UnLockSlotButton").gameObject);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            Assert.That(session.State.Diamond, Is.EqualTo(opening.Diamond - price));
            Assert.That(Shown("DiamondValue"), Is.EqualTo(session.State.Diamond.ToString()), "扩容花的钻石立即扣");
            AssertBag(session);
            Assert.That(BagSlot(2, "UnLockSlotButton/GameText").GetComponent<Text>().text,
                Is.EqualTo(rules.BackpackExpandPrices[3].ToString()));
            yield return Capture("gm-offline-bag-expanded");

            // 出包：点背包里的棋子，回到棋盘行优先第一个空格，立即显示。
            yield return Click(BagSlot(0, "Item").gameObject);
            Assert.That(session.State.Backpack, Is.Empty);
            Assert.That(session.State.Cells[sellCell], Is.EqualTo(sold.Id), "取到行优先第一个空格");
            AssertBag(session);
            AssertBoard(session.State);
            yield return Click(Find("Exitbutton"));
            yield return Capture("gm-offline-bag-taken");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<TipsUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            yield return Click(Find("BtnBag"));
            yield return WaitFor(() => GameObject.Find("MergeBagSlot0") != null, "打开背包面板");
            yield return WaitForIcons(session);
            sentinel = PutSentinel(BagSlot(0, "Item").GetComponent<Image>());

            // 扩容和再入包都刷新背包面板，第 1 格的棋子没变。
            yield return Click(BagSlot(1, "UnLockSlotButton").gameObject);
            Assert.That(session.State.BackpackCapacity, Is.EqualTo(2));
            yield return DragToBag(config.DeleteCell);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { sold, deleted }));
            string deletedIcon = TbMergePieceConfig.DataMap[deleted].Icon;
            var second = BagSlot(1, "Item").GetComponent<Image>();
            yield return WaitFor(() => second.sprite != null && second.sprite.name == deletedIcon, "新入包的第 2 格显示它的图标");
            yield return null;
            Assert.That(BagSlot(0, "Item").GetComponent<Image>().sprite, Is.SameAs(sentinel), "没变的第 1 格没有被重新显示");

            // 取出第 1 格：剩下的棋子挪到第 1 格，第 1 格换图，第 2 格变空。
            yield return Click(BagSlot(0, "Item").gameObject);
            Assert.That(session.State.Backpack, Is.EqualTo(new[] { deleted }));
            yield return WaitForIcons(session);
            AssertBag(session);
            yield return Click(Find("Exitbutton"));
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeBackpackUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
            UnityEngine.Object.Destroy(sentinel);
        }
    }

    /// <summary>
    /// GM 离线棋盘完成第 1 天并换天（正式配置）。放慢补间，在落地前后各断言一次：
    /// 订单完成动画播完前订单卡还在、金币还是旧值、不能再点；最后一单播完才出现领取入口；
    /// 奖励弹窗关闭前棋盘不可操作，关闭后才显示新一天的订单和解开的遮罩。
    /// 换天后的进度随 GM 存档读回；清空后从第 1 天重新开始。
    /// </summary>
    [UnityTest]
    public IEnumerator GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopup() =>
        Run(GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopupSteps());

    private static IEnumerator GmDeliversTheDaysOrdersAndClaimsTheDayRewardBehindAModalPopupSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        float savedTimeScale = Time.timeScale;
        try
        {
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(session.State.Day, Is.EqualTo(MergeGame.FirstDay));
            AssertOrderBar(session);
            Assert.That(GameObject.Find("MergeDayRewardEntry"), Is.Null, "订单没有全部完成时没有领取入口");
            yield return Capture("gm-offline-orders-day1");

            // 正式初始棋盘没有空格：先合成一次腾出一格。
            var merge = FirstMergeablePair(session);
            yield return Drag(merge.Source, merge.Target);
            yield return WaitForPresentation(session);
            Time.timeScale = 0.2f;
            yield return CompleteDayAndClaim(session, "gm-offline", slow: true);

            // 换天后的进度随 GM 存档保存，重新打开仍是第 2 天。
            Time.timeScale = savedTimeScale;
            yield return WaitForPresentation(session);
            var claimed = session.State;
            yield return Click(Find("SaveGMBoard"));
            yield return Click(Find("CloseMergeBoard"));
            session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null);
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
            yield return Click(Find("ClearGMBoard"));
            yield return Click(Find("ClearGMBoard"));
            yield return WaitForIcons(session);
            Assert.That(session.State.Day, Is.EqualTo(MergeGame.FirstDay), "清空后回到第 1 天");
            Assert.That(session.State.OrderDone, Is.All.False, "清空后第 1 天的订单都没完成");
            Assert.That(session.State.Cells, Is.EqualTo(InitialBoard()));
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 订单栏、领取入口和奖励弹窗读的是传入的规则配置：用与正式数值不同的受控配置（见 <see cref="OrderRules"/>）
    /// 完成第 1 天并换天，订单卡的需求、数量、奖励和弹窗里的日奖励都按受控配置显示。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderBarClaimEntryAndRewardPopupFollowTheRulesPassedIn() =>
        Run(OrderBarClaimEntryAndRewardPopupFollowTheRulesPassedInSteps());

    private static IEnumerator OrderBarClaimEntryAndRewardPopupFollowTheRulesPassedInSteps()
    {
        yield return LoadLogin();
        var previous = s_sessionField.GetValue(null);
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        try
        {
            var production = ((IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, null)).Rules;
            var config = OrderRules(production);
            Assert.That(config.Rules.Orders.Keys.Intersect(production.Orders.Keys), Is.Empty, "受控订单不在正式订单表里");
            var session = (IMergeBoardSession)Activator.CreateInstance(s_sessionType, slot, config.Rules);
            s_sessionField.SetValue(null, session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            Assert.That(OrderCards().Select(card => card.name), Is.EquivalentTo(new[] { "MergeOrder0", "MergeOrder1" }),
                "受控配置第 1 天有两单");
            AssertOrderBar(session);
            yield return CompleteDayAndClaim(session, "gm-offline-controlled", slow: false);
            Assert.That(OrderCards().Select(card => card.name), Is.EqualTo(new[] { "MergeOrder0" }), "受控配置第 2 天只有一单");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
                var day = Find($"MergeCell{config.DayCell}").transform;
                Assert.That(day.Find("Mask/LevelMask").gameObject.activeInHierarchy, Is.True, "经营日遮罩显示解锁日");
                Assert.That(day.Find("Mask/LevelMask/Level").GetComponent<Text>().text,
                    Is.EqualTo(config.UnlockDay.ToString()), $"受控解锁日（偏移 {offset}）");
                var reward = Find($"MergeCell{config.RewardCell}").transform;
                Assert.That(reward.Find("Mask/BonusMask/BonusTxt").gameObject.activeInHierarchy, Is.True, "奖励遮罩显示数量");
                Assert.That(reward.Find("Mask/BonusMask/BonusTxt").GetComponent<Text>().text,
                    Is.EqualTo(config.RewardCount.ToString()), $"受控奖励数量（偏移 {offset}）");
                yield return Capture($"gm-offline-controlled-masks-{offset}");
                yield return Click(Find("CloseMergeBoard"));
                yield return WaitFor(() => GameObject.Find("MergeCell0") == null, "关闭棋盘页");
            }
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
    /// 领取入口等所有订单的表现都播完才出现：受控配置里先交付要 3 个棋子的订单，紧接着交付只要 1 个棋子的最后一单。
    /// 后一单先播完（它的金币先落地），这时先交付的那单还在播，入口不出现；等它的奖励也落地才出现。
    /// </summary>
    [UnityTest]
    public IEnumerator ClaimEntryWaitsForAnEarlierOrderThatIsStillPlaying() =>
        Run(ClaimEntryWaitsForAnEarlierOrderThatIsStillPlayingSteps());

    private static IEnumerator ClaimEntryWaitsForAnEarlierOrderThatIsStillPlayingSteps()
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
            PutOrderPieces(session, config.Small);
            yield return WaitForPresentation(session);
            AssertOrderBar(session);
            var before = session.State;
            Assert.That(before.RewardDepot, Is.Empty);
            int smallGold = config.Small.Rewards.Where(reward => reward.Type == RewardType.Gold).Sum(reward => reward.Count);
            Assert.That(config.Big.Rewards.Any(reward => reward.Type == RewardType.Piece), Is.True,
                "先交付的订单最后落地的是进临时奖励仓的棋子");

            Time.timeScale = 0.2f;
            yield return Click(Find("MergeOrder0").transform.Find("OrdeItem/GameButton").gameObject);
            yield return Click(Find("MergeOrder1").transform.Find("OrdeItem/GameButton").gameObject);
            Assert.That(session.State.OrderDone, Is.All.True);
            Assert.That(session.State.DayRewardReady, Is.True, "逻辑上已经可领取");
            Assert.That(GameObject.Find("MergeDayRewardEntry"), Is.Null);

            yield return WaitFor(() => Shown("CoinValue") == (before.Gold + smallGold).ToString(),
                "后交付的最后一单先播完，只有它的金币落地", 60);
            Assert.That(GameObject.Find("MergeRewardDepot"), Is.Null, "先交付的订单还没播完");
            int frames = 0;
            float deadline = Time.realtimeSinceStartup + 60;
            while (GameObject.Find("MergeRewardDepot") == null && Time.realtimeSinceStartup < deadline)
            {
                Assert.That(GameObject.Find("MergeDayRewardEntry"), Is.Null, "先交付的订单还在播时不出现领取入口");
                frames++;
                yield return null;
            }
            Assert.That(frames, Is.GreaterThan(1), "在先交付的订单播放期间核对过");
            yield return WaitFor(() => GameObject.Find("MergeDayRewardEntry") != null, "所有订单的表现播完后出现领取入口");
            yield return WaitForPresentation(session);
            AssertOrderBar(session);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>选中的棋子被订单交付扣走：扣除落地后取消选中，信息栏不再显示它。</summary>
    [UnityTest]
    public IEnumerator DeliveringTheSelectedPieceClearsTheSelectionWhenItLands() =>
        Run(DeliveringTheSelectedPieceClearsTheSelectionWhenItLandsSteps());

    private static IEnumerator DeliveringTheSelectedPieceClearsTheSelectionWhenItLandsSteps()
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
            var empty = session.State.Cells.Select((piece, cell) => (piece, cell)).Where(item => item.piece == 0)
                .Select(item => item.cell).ToArray();
            PutOrderPieces(session, config.Small);
            yield return WaitForPresentation(session);
            int pieceId = config.Small.Requirements[0].PieceId;
            int selected = empty.First(cell => session.State.Cells[cell] == pieceId);

            yield return Tap(selected);
            Assert.That(Find("TitleTxt").GetComponent<Text>().text,
                Is.EqualTo(G.R(TbMergePieceConfig.DataMap[pieceId].NameTextId)), "选中了订单要的棋子");

            yield return Click(Find("MergeOrder1").transform.Find("OrdeItem/GameButton").gameObject);
            Assert.That(session.State.Cells[selected], Is.Zero, "交付扣走了选中的棋子");
            yield return WaitForPresentation(session);
            yield return null;
            Assert.That(GameObject.Find("TitleTxt"), Is.Null, "选中的棋子被扣走后信息栏不再显示标题");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
        }
    }

    /// <summary>
    /// 订单表现播到一半时读档（与重连恢复、服务器纠正走同一个恢复通知）：表现任务全部丢弃，订单栏按读回的完整状态重建，
    /// 交付过的订单卡回到栏里、可以再交付；订单栏自己的补位滑动不再继续播。
    /// </summary>
    [UnityTest]
    public IEnumerator RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullState() =>
        Run(RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullStateSteps());

    private static IEnumerator RestoringWhileOrderCardsSlideRebuildsTheOrderBarFromTheFullStateSteps()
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
            PutOrderPieces(session, config.Small);
            yield return WaitForPresentation(session);
            yield return Click(Find("SaveGMBoard"));
            var saved = session.State;

            // 交付第一张订单卡：它消失后第二张卡向左滑动补位。
            Time.timeScale = 0.2f;
            yield return Click(Find("MergeOrder0").transform.Find("OrdeItem/GameButton").gameObject);
            Assert.That(session.State.OrderDone[0], Is.True);
            yield return WaitFor(() => GameObject.Find("MergeOrder0") == null, "完成动画播完后订单卡从栏里消失", 30);
            var sliding = (RectTransform)Find("MergeOrder1").transform;
            yield return null;
            float midway = sliding.anchoredPosition.x;
            yield return null;
            Assert.That(sliding.anchoredPosition.x, Is.Not.EqualTo(midway), "第二张卡正在滑动补位");
            Assert.That(Shown("CoinValue"), Is.EqualTo(saved.Gold.ToString()), "订单奖励还没落地");

            s_sessionType.GetMethod("Load").Invoke(session, null);
            yield return null;
            var restored = session.State;
            Assert.That(restored.Cells, Is.EqualTo(saved.Cells));
            Assert.That(restored.OrderDone, Is.All.False, "读回交付之前的进度");
            Assert.That(GameObject.Find("MergeRewardFly"), Is.Null, "没播完的飞行表现被丢弃");
            AssertBoard(restored);
            AssertTopBar(restored);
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
                Assert.That(card.Find("OrdeItem").localScale, Is.EqualTo(Vector3.one), $"{card.name} 没有停在完成动画中途");

            // 重建后的订单卡没有锁定，可以再交付。
            yield return Click(Find("MergeOrder0").transform.Find("OrdeItem/GameButton").gameObject);
            Assert.That(session.State.OrderDone[0], Is.True, "重建后可以交付");
            Time.timeScale = savedTimeScale;
            yield return WaitForPresentation(session);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            yield return Click(Find("SaveGMBoard"));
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
                yield return Click(Find("MergeOrder0").transform.Find("OrdeItem/GameButton").gameObject);
                yield return WaitFor(() => GameObject.Find("MergeOrder0") == null, "完成动画播完后订单卡从栏里消失", 30);
                var sliding = (RectTransform)Find("MergeOrder1").transform;
                Assert.That(sliding.anchoredPosition.x, Is.Not.EqualTo(front), "第二张卡正在滑动补位");
                float start = Time.time;
                for (int i = 0; !Mathf.Approximately(sliding.anchoredPosition.x, front) && Time.time - start < limit; i++)
                    yield return refresh ? Tap(i % 2 == 0 ? first : second) : null;
                seconds = Time.time - start;
                Assert.That(sliding.anchoredPosition.x, Is.EqualTo(front).Within(0.01f),
                    $"{(refresh ? "边刷新" : "不刷新")}：第二张卡在 {limit} 秒内滑到第一张卡原来的位置");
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
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            Time.timeScale = savedTimeScale;
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            Assert.That(Find("BigBg_level_1").transform.Find("DayText").GetComponent<Text>().text, Is.EqualTo(day.ToString()),
                "弹窗关闭前顶栏还是前一天");

            // 框架的驱动脚本把 OnApplicationPause 转给注册的监听。
            UnityEngine.Object.FindObjectsOfType<MonoBehaviour>().Single(driver => driver.GetType().Name == "MainMonoBehaviour")
                .SendMessage("OnApplicationPause", true);
            yield return WaitFor(() => GameObject.Find("MergePopupReward") == null, "切后台时奖励弹窗关掉");
            Assert.That(session.State.Day, Is.EqualTo(day + 1));
            yield return WaitForIcons(session);
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            Assert.That(OrderCards(), Has.Length.EqualTo(session.Rules.Days[day].OrderIds.Count), "直接显示新一天的订单");
            foreach (var card in OrderCards())
                Assert.That(card.Find("OrdeItem").localScale, Is.EqualTo(Vector3.one), $"{card.name} 不播入场");
            Assert.That(GameObject.Find("MergeRewardDepot") != null, Is.EqualTo(session.State.RewardDepot.Count > 0));
            var before = session.State;
            var move = FirstMove(session);
            yield return Drag(move.Source, move.Target);
            Assert.That(session.State, Is.Not.SameAs(before), "重建后棋盘可以操作");
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            GameModule.UIModule.CloseWindow<MergeRewardPopupUI>();
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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
            yield return WaitFor(() => GameObject.Find("MergePopupReward") == null && GameObject.Find("MergeCell0") == null,
                "棋盘页关闭时奖励弹窗一起关掉");
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session, "重新打开棋盘页");
            yield return null;
            Assert.That(GameObject.Find("MergePopupReward"), Is.Null, "重建后不再弹奖励弹窗");
            AssertBoard(session.State);
            AssertTopBar(session.State);
            AssertOrderBar(session);
            Assert.That(GameObject.Find("MergeRewardDepot") != null, Is.EqualTo(session.State.RewardDepot.Count > 0));
            var before = session.State;
            var move = FirstMove(session);
            yield return Drag(move.Source, move.Target);
            Assert.That(session.State, Is.Not.SameAs(before), "重建后棋盘可以操作");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            s_sessionField.SetValue(null, previous);
            File.Delete(slot);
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

    /// <summary>不经过订单卡，直接交付当天的全部订单，等领取入口出现后点它，停在奖励弹窗打开的时刻。</summary>
    private static IEnumerator DeliverDayAndOpenRewardPopup(IMergeBoardSession session)
    {
        int day = session.State.Day;
        foreach (int orderId in session.Rules.Days[day - 1].OrderIds)
        {
            PutOrderPieces(session, session.Rules.Orders[orderId]);
            Assert.That(session.TrySubmit(MergeCommand.DeliverOrder(orderId), out var delivered) &&
                delivered == MergeRejection.None, Is.True);
        }
        yield return WaitFor(() => GameObject.Find("MergeDayRewardEntry") != null, "订单动画全部结束后出现领取入口", 30);
        yield return Click(Find("Img_daygift_button"));
        Assert.That(session.State.Day, Is.EqualTo(day + 1), "领取时逻辑立即换天");
        yield return WaitFor(() => GameObject.Find("MergePopupReward") != null, "弹出奖励弹窗");
    }

    /// <summary>
    /// 在正式配置上改出订单与日奖励（与正式数值不同，用来证明订单栏、领取入口和奖励弹窗读的是传入的配置）：
    /// 把前 4 个普通遮罩格清空用来摆棋子。第 1 天两单：Big 要棋子 A×2 和棋子 B×1，给 7 金币和 1 个棋子 C；
    /// Small 要棋子 A×1，给 3 金币。第 1 天的日奖励是 4 钻石、2 个棋子 C、6 体力。第 2 天一单，要棋子 B×2，给 5 金币。
    /// 订单 ID 接在正式订单表后面；棋子取正式棋子表里的普通产品（优先取初始棋盘上没有的），图标照常显示。
    /// </summary>
    private static (MergeRules Rules, MergeOrder Big, MergeOrder Small) OrderRules(MergeRules production)
    {
        var cells = production.InitialBoard;
        var emptied = Enumerable.Range(0, cells.Count).Where(index => cells[index].State == CellState.NormalMask).Take(4).ToArray();
        Assert.That(emptied, Has.Length.EqualTo(4), "初始棋盘上有 4 个普通遮罩格可以清空");
        var changed = cells.Select((cell, index) => emptied.Contains(index)
            ? new MergeInitialCell(cell.Id, cell.X, cell.Y, 0, CellState.Empty, 0, cell.Rewards)
            : cell).ToArray();
        var onBoard = changed.Select(cell => cell.PieceId).ToHashSet();
        var products = production.Pieces.Values.Where(piece => piece.Kind == PieceKind.Product)
            .OrderBy(piece => onBoard.Contains(piece.Id)).ThenBy(piece => piece.Id).Take(3).Select(piece => piece.Id).ToArray();
        int a = products[0], b = products[1], c = products[2];
        int firstId = production.Orders.Keys.Max() + 1;
        RewardEntry Gold(int count) => new(RewardType.Gold, 0, count);
        var big = new MergeOrder(firstId, new[] { new PieceCount(a, 2), new PieceCount(b, 1) },
            new[] { Gold(7), new RewardEntry(RewardType.Piece, c, 1) });
        var small = new MergeOrder(firstId + 1, new[] { new PieceCount(a, 1) }, new[] { Gold(3) });
        var next = new MergeOrder(firstId + 2, new[] { new PieceCount(b, 2) }, new[] { Gold(5) });
        var days = new[]
        {
            new MergeDay(1, new[]
            {
                new RewardEntry(RewardType.Diamond, 0, 4), new RewardEntry(RewardType.Piece, c, 2),
                new RewardEntry(RewardType.Stamina, 0, 6)
            }, new[] { big.Id, small.Id }),
            new MergeDay(2, new[] { Gold(9) }, new[] { next.Id })
        };
        var tables = ControlledTables(production, "order-test");
        tables.InitialCells = changed;
        tables.Orders = new[] { big, small, next };
        tables.Days = days;
        return (MergeRules.FromTables(tables), big, small);
    }

    /// <summary>
    /// 完成当前经营日的全部订单并领取日奖励，沿途核对订单栏、领取入口和奖励弹窗。在线、断网续玩和 GM 离线共用。
    /// 需求棋子用 GM 指令摆到空格（最后一单的第一个棋子再放进背包，走一次从背包扣）；要求棋盘上至少有一个空格。
    /// </summary>
    /// <param name="slow">补间已放慢：在订单完成动画落地之前多断言一次。</param>
    internal static IEnumerator CompleteDayAndClaim(IMergeBoardSession session, string prefix, bool slow)
    {
        var rules = session.Rules;
        int day = session.State.Day;
        var orderIds = rules.Days[day - 1].OrderIds;
        Assert.That(day, Is.LessThan(rules.Days.Count), "不是最后一个配置日");
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        AssertOrderBar(session);
        for (int index = 0; index < orderIds.Count; index++)
        {
            var order = rules.Orders[orderIds[index]];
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
            var button = card.Find("OrdeItem/GameButton").gameObject;
            Assert.That(button.activeSelf, Is.True, $"订单 {order.Id} 凑齐后显示交付按钮");
            yield return WaitFor(() => OrderCards().All(other => other == card ||
                    ((RectTransform)other).anchoredPosition.x > ((RectTransform)card).anchoredPosition.x),
                "可交付的订单排在最前面");
            if (index == 0)
                yield return Capture($"{prefix}-order-deliverable");

            var before = session.State;
            yield return Click(button);
            Assert.That(session.State.OrderDone[index], Is.True, "交付在逻辑上立即完成");
            Assert.That(session.State.Gold, Is.EqualTo(before.Gold + order.Rewards
                .Where(reward => reward.Type == RewardType.Gold).Sum(reward => reward.Count)), "订单的金币奖励取订单表");
            foreach (var need in order.Requirements)
                Assert.That(session.State.Cells.Count(piece => piece == need.PieceId) +
                    session.State.Backpack.Count(piece => piece == need.PieceId),
                    Is.EqualTo(before.Cells.Count(piece => piece == need.PieceId) +
                        before.Backpack.Count(piece => piece == need.PieceId) - need.Count), "按需求数量扣掉棋子");
            if (slow)
            {
                // 完成动画落地前：订单卡还在但锁定，金币还是旧值，领取入口没有出现。
                Assert.That(GameObject.Find($"MergeOrder{index}"), Is.Not.Null, "完成动画播完前订单卡还在");
                Assert.That(Shown("CoinValue"), Is.EqualTo(before.Gold.ToString()), "金币落地前显示旧值");
                Assert.That(GameObject.Find("MergeDayRewardEntry"), Is.Null, "订单动画结束前没有领取入口");
                var delivered = session.State;
                card.Find("OrdeItem/GameButton").GetComponent<Button>().onClick.Invoke();
                yield return null;
                Assert.That(session.State, Is.SameAs(delivered), "正在播放完成动画的订单卡不能再点");
                if (index == 0)
                    yield return Capture($"{prefix}-order-delivering");
            }
            yield return WaitFor(() => GameObject.Find($"MergeOrder{index}") == null, "完成动画播完后订单卡从栏里消失", 30);
            yield return WaitForPresentation(session);
            AssertOrderBar(session);
        }

        Assert.That(session.State.DayRewardReady, Is.True, "当天订单全部完成后日奖励可领取");
        yield return WaitFor(() => GameObject.Find("MergeDayRewardEntry") != null, "最后一单的订单动画结束后出现领取入口", 30);
        Assert.That(OrderCards(), Is.Empty);
        Assert.That(Find("TXT_tishi").GetComponent<Text>().text, Is.EqualTo(G.R(Texts.DayDone)));
        yield return WaitFor(() => Find("alldone_Group_1").transform.localScale.x > 0.99f, "领取提示气泡弹出完毕");
        yield return Capture($"{prefix}-day-reward-entry");

        // 未领取期间棋盘照常可用。
        var idle = session.State;
        var move = FirstMove(session);
        yield return Drag(move.Source, move.Target);
        Assert.That(session.State, Is.Not.SameAs(idle), "未领取日奖励时棋盘照常可用");
        yield return WaitForPresentation(session);

        var unlocking = Enumerable.Range(0, session.State.Cells.Count).Where(cell =>
            session.State.States[cell] == CellState.DayMask && rules.InitialBoard[cell].UnlockDay <= day + 1).ToArray();
        var ready = session.State;
        var rewards = rules.Days[day - 1].Rewards;
        yield return Click(Find("Img_daygift_button"));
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
        yield return WaitFor(() => GameObject.Find("MergePopupReward") != null, "弹出奖励弹窗");
        yield return WaitFor(() => Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(item => item.name == "MergePopupReward" && item.activeInHierarchy)
                .Select(item => item.transform.Find("RewardIcon").GetComponent<Image>().sprite.name).OrderBy(icon => icon)
                .SequenceEqual(rewards.Select(RewardIcon).OrderBy(icon => icon)), "奖励弹窗图标加载完成");

        // 弹窗关闭前：棋盘不可操作，界面还停在前一天。
        Assert.That(Find("day_text").GetComponent<Text>().text, Is.EqualTo(day.ToString()), "弹窗显示刚完成的经营日");
        var shown = Resources.FindObjectsOfTypeAll<GameObject>()
            .Where(item => item.name == "MergePopupReward" && item.activeInHierarchy).ToArray();
        Assert.That(shown.Select(item => (item.transform.Find("RewardIcon").GetComponent<Image>().sprite.name,
                item.transform.Find("RewardCount").GetComponent<Text>().text)),
            Is.EquivalentTo(rewards.Select(reward => (RewardIcon(reward), reward.Count.ToString()))),
            "弹窗展示本次日奖励的图标和数量");
        var blocked = FirstMove(session);
        yield return Drag(blocked.Source, blocked.Target);
        yield return Tap(blocked.Source);
        Assert.That(session.State, Is.SameAs(advanced), "弹窗关闭前棋盘不可操作");
        Assert.That(Find("BigBg_level_1").transform.Find("DayText").GetComponent<Text>().text, Is.EqualTo(day.ToString()),
            "弹窗关闭前顶栏还是前一天");
        Assert.That(OrderCards(), Is.Empty, "弹窗关闭前不显示新订单");
        foreach (int cell in unlocking)
            Assert.That(MaskActive(cell), Is.True, "弹窗关闭前遮罩还盖着");
        Assert.That(Shown("DiamondValue"), Is.EqualTo(ready.Diamond.ToString()), "弹窗关闭前日奖励还没入账显示");
        yield return WaitFor(() => Find("Btn_green1").GetComponent<Button>().IsInteractable(), "入场播完后可以点领取", 30);
        yield return Capture($"{prefix}-day-reward-popup");

        yield return Click(Find("Btn_green1"));
        yield return WaitFor(() => GameObject.Find("MergePopupReward") == null, "点领取后弹窗关闭", 30);
        // 关闭后：新一天的订单入场，遮罩解开，棋盘恢复操作。
        yield return WaitFor(() => OrderCards().Length == rules.Days[day].OrderIds.Count, "弹窗关闭后显示新一天的订单");
        Assert.That(Find("BigBg_level_1").transform.Find("DayText").GetComponent<Text>().text, Is.EqualTo((day + 1).ToString()));
        yield return WaitForPresentation(session);
        yield return WaitForIcons(session);
        foreach (int cell in unlocking)
            Assert.That(MaskActive(cell), Is.False, "弹窗关闭后遮罩解开");
        AssertBoard(session.State);
        AssertTopBar(session.State);
        AssertOrderBar(session);
        yield return Capture($"{prefix}-next-day");
        var free = FirstMove(session);
        yield return Drag(free.Source, free.Target);
        Assert.That(session.State, Is.Not.SameAs(advanced), "弹窗关闭后棋盘恢复操作");
        yield return WaitForPresentation(session);
    }

    /// <summary>订单栏里的订单卡，不含临时奖励仓和领取入口。</summary>
    internal static Transform[] OrderCards() => Find("OrderPart").transform.Find("ScrollView/Viewport/Content").Cast<Transform>()
        .Where(cell => cell.name.StartsWith("MergeOrder") && cell.gameObject.activeSelf).ToArray();

    /// <summary>
    /// 表现全部落地后的订单栏：每个未完成的订单一张卡，显示需求棋子图标、订单表的奖励图标和数量；
    /// 需求数量大于 1 的项显示「已有/需要」；凑齐的订单显示交付按钮并排在凑不齐的前面，同类按当天订单序列从左到右。
    /// </summary>
    internal static void AssertOrderBar(IMergeBoardSession session)
    {
        var state = session.State;
        var rules = session.Rules;
        var orderIds = rules.Days[state.Day - 1].OrderIds;
        var pending = Enumerable.Range(0, orderIds.Count).Where(index => !state.OrderDone[index]).ToArray();
        var cards = OrderCards().OrderBy(card => ((RectTransform)card).anchoredPosition.x).ToArray();
        int Owned(int pieceId) => Enumerable.Range(0, state.Cells.Count).Count(cell => state.Cells[cell] == pieceId &&
            rules.CellStates[state.States[cell]].CanSubmitOrder) + state.Backpack.Count(piece => piece == pieceId);
        // 两个需求项是同一种棋子时，数量合起来算。
        bool Ready(int index) => rules.Orders[orderIds[index]].Requirements.GroupBy(need => need.PieceId)
            .All(need => Owned(need.Key) >= need.Sum(item => item.Count));
        Assert.That(cards.Select(card => card.name), Is.EqualTo(pending.OrderBy(index => Ready(index) ? 0 : 1)
            .ThenBy(index => index).Select(index => $"MergeOrder{index}")), "订单卡的数量与顺序");
        foreach (int index in pending)
        {
            var order = rules.Orders[orderIds[index]];
            var card = cards.Single(item => item.name == $"MergeOrder{index}");
            Assert.That(card.Find("OrdeItem/GameButton").gameObject.activeSelf, Is.EqualTo(Ready(index)), $"订单 {order.Id} 的交付按钮");
            var needs = card.Find("OrdeItem/Requirements").Cast<Transform>().Where(item => item.gameObject.activeSelf).ToArray();
            Assert.That(needs.Select(item => item.Find("requirementbg/requirementItem").GetComponent<Image>().sprite.name),
                Is.EqualTo(order.Requirements.Select(need => TbMergePieceConfig.DataMap[need.PieceId].Icon)), $"订单 {order.Id} 的需求");
            for (int i = 0; i < order.Requirements.Count; i++)
            {
                var need = order.Requirements[i];
                if (need.Count == 1)
                    continue;
                var count = needs[i].Find("requirementbg/RequirementCount").GetComponent<Text>();
                Assert.That(count.gameObject.activeInHierarchy, Is.True, $"订单 {order.Id} 第 {i} 项需求显示数量");
                Assert.That(count.text, Is.EqualTo($"{Math.Min(Owned(need.PieceId), need.Count)}/{need.Count}"),
                    $"订单 {order.Id} 第 {i} 项需求的已有数量和需要数量");
            }
            var gives = card.Find("OrdeItem/Rewards").Cast<Transform>().Where(item => item.gameObject.activeSelf).ToArray();
            Assert.That(gives.Select(item => item.Find("rewardType").GetComponent<Image>().sprite.name),
                Is.EqualTo(order.Rewards.Select(RewardIcon)), $"订单 {order.Id} 的奖励图标");
            Assert.That(gives.Select(item => item.Find("rewardNumber").GetComponent<Text>().text),
                Is.EqualTo(order.Rewards.Select(reward => $"+{reward.Count}")), $"订单 {order.Id} 的奖励");
        }
        Assert.That(GameObject.Find("MergeDayRewardEntry") != null, Is.EqualTo(state.DayRewardReady), "领取日奖励入口");
    }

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
        var defaults = production.Settings;
        var settings = new MergeSettings(staminaMax: defaults.StaminaMax,
            staminaRecoverSeconds: defaults.StaminaRecoverSeconds, emitterStaminaCost: defaults.EmitterStaminaCost,
            initialStamina: defaults.InitialStamina, initialGold: defaults.InitialGold,
            initialDiamond: defaults.InitialDiamond, bubbleExpirePieceId: defaults.BubbleExpirePieceId,
            bubbleReleasePrices: defaults.BubbleReleasePrices, skipChargePrices: defaults.SkipChargePrices,
            skipChargeMinPrice: defaults.SkipChargeMinPrice, backpackInitialSlots: 1, backpackMaxSlots: 3,
            commandTimeToleranceSeconds: defaults.CommandTimeToleranceSeconds);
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

    /// <summary>背包面板第 <paramref name="index"/> 格下的节点。</summary>
    internal static Transform BagSlot(int index, string path) => Find($"MergeBagSlot{index}").transform.Find(path);

    /// <summary>背包面板与逻辑状态一致：已解锁格是实底，有棋子的格显示棋子表的图标，只有下一个可解锁格显示扩容按钮。</summary>
    internal static void AssertBag(IMergeBoardSession session)
    {
        var state = session.State;
        int slots = session.Rules.Settings.BackpackMaxSlots;
        for (int i = 0; i < slots; i++)
        {
            bool unlocked = i < state.BackpackCapacity;
            bool filled = i < state.Backpack.Count;
            Assert.That(BagSlot(i, "bgunLocked").gameObject.activeSelf, Is.EqualTo(unlocked), $"背包第 {i} 格已解锁底");
            Assert.That(BagSlot(i, "bgLocked").gameObject.activeSelf, Is.EqualTo(!unlocked), $"背包第 {i} 格未解锁底");
            var item = BagSlot(i, "Item");
            Assert.That(item.gameObject.activeSelf, Is.EqualTo(filled), $"背包第 {i} 格棋子");
            if (filled)
                Assert.That(item.GetComponent<Image>().sprite.name,
                    Is.EqualTo(TbMergePieceConfig.DataMap[state.Backpack[i]].Icon), $"背包第 {i} 格图标");
            Assert.That(BagSlot(i, "UnLockSlotButton").gameObject.activeSelf,
                Is.EqualTo(i == state.BackpackCapacity), $"背包第 {i} 格扩容按钮");
        }
    }

    /// <summary>把棋盘上的棋子拖到背包按钮上松手。</summary>
    internal static IEnumerator DragToBag(int cell)
    {
        var source = Find($"MergeCell{cell}");
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(source, pointer, ExecuteEvents.beginDragHandler);
        pointer.pointerCurrentRaycast = new RaycastResult { gameObject = Find("BtnBag") };
        ExecuteEvents.Execute(source, pointer, ExecuteEvents.endDragHandler);
        yield return null;
    }

    /// <summary>
    /// 在正式配置上改出一小块生产区：找一个带体力奖励的奖励遮罩，在它下面一行依次摆 空格、发射器、空格，
    /// 并给遮罩追加一个棋子奖励。发射器改成只产出一种棋子、1 层 2 次、充能 <paramref name="chargeSeconds"/> 秒；
    /// 这种棋子的合成结果必掉一个带 <paramref name="bubbleSeconds"/> 秒气泡的体力资源棋子。棋子 ID 都取自正式棋子表，图标照常显示。
    /// </summary>
    private static (MergeRules Rules, int Emitter, int Produced, int Merged, int Resource) ProductionRules(
        MergeRules production, int? stamina = null, int? staminaRecoverSeconds = null, int chargeSeconds = 600,
        int bubbleSeconds = 600)
    {
        var defaults = production.Settings;
        var settings = new MergeSettings(staminaMax: defaults.StaminaMax,
            staminaRecoverSeconds: staminaRecoverSeconds ?? defaults.StaminaRecoverSeconds,
            emitterStaminaCost: defaults.EmitterStaminaCost,
            initialStamina: stamina ?? defaults.InitialStamina, initialGold: defaults.InitialGold,
            initialDiamond: defaults.InitialDiamond, bubbleExpirePieceId: defaults.BubbleExpirePieceId,
            bubbleReleasePrices: defaults.BubbleReleasePrices, skipChargePrices: defaults.SkipChargePrices,
            skipChargeMinPrice: defaults.SkipChargeMinPrice, backpackInitialSlots: defaults.BackpackInitialSlots,
            backpackMaxSlots: defaults.BackpackMaxSlots,
            commandTimeToleranceSeconds: defaults.CommandTimeToleranceSeconds);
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
        MergePiece Piece(MergePiece piece, IReadOnlyList<PieceDrop> drops, MergeEmitterRule rule) => new(
            id: piece.Id, kind: piece.Kind, resourceType: piece.ResourceType, level: piece.Level, chainId: piece.ChainId,
            mergeResultId: piece.MergeResultId, resourceValue: piece.ResourceValue,
            bubbleReleasePrice: piece.BubbleReleasePrice, disposal: piece.Disposal, sellPrice: piece.SellPrice,
            afterMergeDrops: drops, emitter: rule);
        var pieces = production.Pieces.Values.Select(piece =>
            piece.Id == emitter.Id ? Piece(piece, piece.AfterMergeDrops, new MergeEmitterRule(mode: piece.Emitter.Mode,
                dropBag: new[] { new PieceCount(produced.Id, 1) }, usesPerLayer: 2, layers: 1, chargeSeconds: chargeSeconds,
                skipChargeFactor: piece.Emitter.SkipChargeFactor, depletedPieceId: piece.Emitter.DepletedPieceId)) :
            piece.Id == merged.Id ? Piece(piece, new[] { new PieceDrop(resource.Id, 1, bubbleSeconds) }, piece.Emitter) :
            piece).ToArray();
        var tables = ControlledTables(production, "production-test");
        tables.Settings = settings;
        tables.Pieces = pieces;
        tables.InitialCells = changed;
        return (MergeRules.FromTables(tables), first + 1, produced.Id, merged.Id, resource.Id);
    }

    /// <summary>
    /// 在正式配置上只改初始棋盘：找一个下方和右下方都有格子的奖励遮罩，把正式棋盘上第一对可合成的棋子摆到它下面，
    /// 并给它追加一个棋子奖励。图标仍按格子位置取正式表。
    /// </summary>
    private static (MergeRules Rules, int Source, int Target, int Reward, RewardEntry[] Rewards)
        RulesWithPairBesideRewardMask(MergeRules production)
    {
        int width = production.Width;
        var cells = production.InitialBoard;
        var pair = Enumerable.Range(0, cells.Count).Where(index => cells[index].State == CellState.Normal &&
            production.Pieces[cells[index].PieceId].MergeResultId != 0).GroupBy(index => cells[index].PieceId)
            .First(group => group.Count() >= 2);
        int reward = Enumerable.Range(0, cells.Count).First(index => cells[index].State == CellState.RewardMask &&
            cells[index].Rewards.Any(item => item.Type == RewardType.Stamina) &&
            index % width < width - 1 && index + width + 1 < cells.Count);
        int target = reward + width;
        int source = target + 1;
        var rewards = cells[reward].Rewards.Append(new RewardEntry(RewardType.Piece, pair.Key, 1)).ToArray();
        var changed = cells.Select((cell, index) =>
            index == reward ? new MergeInitialCell(cell.Id, cell.X, cell.Y, cell.PieceId, cell.State, cell.UnlockDay, rewards) :
            index == target || index == source ? new MergeInitialCell(cell.Id, cell.X, cell.Y, pair.Key, CellState.Normal, 0, cell.Rewards) :
            cell).ToArray();
        var tables = ControlledTables(production, "presentation-test");
        tables.InitialCells = changed;
        return (MergeRules.FromTables(tables), source, target, reward, rewards);
    }

    /// <summary>正式规则还原成的一组表，棋盘行换成受控规则自己的初始状态 ID；调用方再替换要改的表。</summary>
    private static MergeRuleSources ControlledTables(MergeRules production, string stateId) => new MergeRuleSources
    {
        Boards = new[] { new MergeBoardRow(1, production.Width, production.Height, stateId, "t1", production.Seed) },
        Settings = production.Settings,
        Pieces = production.Pieces.Values.ToArray(),
        CellStates = production.CellStates.Values.ToArray(),
        InitialCells = production.InitialBoard,
        BackpackExpansions = production.BackpackExpandPrices
            .Select(price => new MergeBackpackExpansion(price.Key, price.Value)).ToArray(),
        Orders = production.Orders.Values.ToArray(),
        Days = production.Days
    };

    internal static IEnumerator LoadLogin()
    {
        if (SceneManager.GetActiveScene().name != "GameStart")
            yield return SceneManager.LoadSceneAsync("GameStart");
        yield return WaitFor(() => GameObject.Find("MergeGmEntry") != null, "默认打开登录窗口", 30);
    }

    /// <summary>从 GM 面板打开离线棋盘页，等页面打开、图标加载完成。</summary>
    private static IEnumerator OpenGmBoard(GameObject entry, string expected = "打开棋盘页")
    {
        ClickButton(entry.GetComponent<Button>());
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
        yield return OpenBoard(GameModule.OfflineMergeBoard, expected);
    }

    private static void ClickButton(Button button)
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
    /// 选中后点出售或删除；点订单卡的交付按钮；点临时奖励仓入口；点领取入口，等奖励弹窗可点后领取并关闭。
    /// 格子要等表现播完才解锁，可能晚于落地：输入前后都等棋盘页空闲，输入一次就要生效。
    /// </summary>
    internal static IEnumerator PlayStep(IMergeBoardSession session, MergeCommand step)
    {
        // 联机会话的状态对象原地更新，用提交事件判断这次输入有没有生效。
        var committed = new List<MergeCommand>();
        void OnCommitted(IMergeBoardSession _, MergeCommitted commit) => committed.Add(commit.Command);
        int order = session.Rules.Days[session.State.Day - 1].OrderIds.ToList().IndexOf(step.A);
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
            yield return WaitFor(() => GameObject.Find($"MergeOrder{order}") == null, "完成动画播完后订单卡从栏里消失", 30);
        if (step.Kind == MergeCommandType.ClaimDayReward)
        {
            yield return WaitFor(() => GameObject.Find("Btn_green1") is { } claim && claim.GetComponent<Button>().IsInteractable(),
                "奖励弹窗入场播完后可以点领取", 30);
            yield return Click(Find("Btn_green1"));
            yield return WaitFor(() => GameObject.Find("MergePopupReward") == null, "点领取后弹窗关闭", 30);
        }
        yield return WaitForPresentation(session);
        yield return WaitForIdle();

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
                    yield return Click(Find(step.Kind == MergeCommandType.Sell ? "Sell" : "Delete"));
                    break;
                case MergeCommandType.ClaimReward:
                    yield return Click(Find("MergeRewardDepot").transform.Find("RewardDepot/Rewards").gameObject);
                    break;
                case MergeCommandType.DeliverOrder:
                    yield return Click(Find($"MergeOrder{order}").transform.Find("OrdeItem/GameButton").gameObject);
                    break;
                case MergeCommandType.ClaimDayReward:
                    yield return WaitFor(() => GameObject.Find("MergeDayRewardEntry") != null, "订单动画结束后出现领取入口", 30);
                    yield return Click(Find("Img_daygift_button"));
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
        var sentinel = PutSentinel(Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/GameImage").GetComponent<Image>());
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

    internal static string IconName(int cell)
    {
        var icon = Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/GameImage").GetComponent<Image>();
        return icon.gameObject.activeInHierarchy ? icon.sprite.name : null;
    }

    internal static bool BubbleActive(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/GameImage/BubbleMask").gameObject.activeInHierarchy;

    internal static bool ChargeActive(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/Superscript/CDImg").gameObject.activeInHierarchy;

    internal static bool EmitterBadge(int cell) =>
        Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/Superscript/Transmitter").GetComponent<Image>() is
            { enabled: true, sprite: not null, gameObject: { activeInHierarchy: true } };

    internal static string Shown(string name) => Find(name).GetComponent<Text>().text;

    /// <summary>按钮上的价格写法：价格大于 0 时写在按钮文字上面一行，为 0 时只写“免费”。</summary>
    internal static string PriceLabel(int price, int textId) => price > 0 ? $"{price}\n{G.R(textId)}" : G.R(Texts.Free);

    /// <summary>正在显示的提示文字；没有提示为空。</summary>
    internal static string TipText()
    {
        var tip = GameObject.Find("m_textTips");
        return tip == null ? null : tip.GetComponent<Text>().text;
    }

    internal static bool MaskActive(int cell) => Find($"MergeCell{cell}").transform.Find("Mask").gameObject.activeSelf;

    private static bool IsMasked(CellState state) =>
        state is CellState.DayMask or CellState.NormalMask or CellState.RewardMask;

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
    /// 图标异步加载，首次加载可能晚一帧（spec #73 Q9）：读图标、截图或放哨兵图之前，等界面上的图标都按当前状态加载完成——
    /// 棋盘格的棋子、奖励遮罩和发射器角标，临时奖励仓入口，订单卡的需求与奖励，打开着的背包格。
    /// </summary>
    internal static IEnumerator WaitForIcons(IMergeBoardSession session) =>
        WaitFor(() => IconsLoaded(session), "图标加载完成");

    /// <summary>等棋盘页打开，再等图标加载完成（见 <see cref="WaitForIcons"/>）。</summary>
    internal static IEnumerator OpenBoard(IMergeBoardSession session, string expected = "打开棋盘页")
    {
        yield return WaitFor(() => GameObject.Find("MergeCell0") != null, expected);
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
            var cell = Find($"MergeCell{i}").transform;
            // 奖励遮罩的图标是表现字段，按这一格初始棋盘行的 ID 取初始棋盘表。
            var reward = cell.Find("Mask/BonusMask/BonusImg");
            if (reward.gameObject.activeInHierarchy && reward.GetComponent<Image>().sprite.name !=
                TbMergeInitialBoardConfig.DataMap[rules.InitialBoard[i].Id].RewardIcon)
                return false;
            var badge = cell.Find("ItemRoot/Item/Superscript/Transmitter");
            if (badge.gameObject.activeInHierarchy && !badge.GetComponent<Image>().enabled)
                return false;
        }

        var depot = GameObject.Find("MergeRewardDepot");
        if (depot != null && state.RewardDepot.Count > 0 &&
            depot.transform.Find("RewardDepot/Rewards/Kuang/Reward").GetComponent<Image>().sprite.name !=
            TbMergePieceConfig.DataMap[state.RewardDepot[^1]].Icon)
            return false;

        string[] Icons(Transform list, string path) => list.Cast<Transform>().Where(item => item.gameObject.activeSelf)
            .Select(item => item.Find(path).GetComponent<Image>().sprite.name).ToArray();
        var orderIds = rules.Days[state.Day - 1].OrderIds;
        foreach (var card in OrderCards())
        {
            var order = rules.Orders[orderIds[int.Parse(card.name.Substring("MergeOrder".Length))]];
            if (!Icons(card.Find("OrdeItem/Requirements"), "requirementbg/requirementItem")
                    .SequenceEqual(order.Requirements.Select(need => TbMergePieceConfig.DataMap[need.PieceId].Icon)) ||
                !Icons(card.Find("OrdeItem/Rewards"), "rewardType").SequenceEqual(order.Rewards.Select(RewardIcon)))
                return false;
        }

        for (int i = 0; i < state.Backpack.Count && GameObject.Find($"MergeBagSlot{i}") is { } slot; i++)
        {
            if (slot.transform.Find("Item").GetComponent<Image>().sprite.name != TbMergePieceConfig.DataMap[state.Backpack[i]].Icon)
                return false;
        }
        return true;
    }

    /// <summary>界面每格显示棋子表配置的图标，遮罩和半遮罩与格子状态一致；没有棋子时不显示棋子节点。</summary>
    internal static void AssertBoard(IMergeQuery state)
    {
        for (int i = 0; i < state.Cells.Count; i++)
        {
            var cell = Find($"MergeCell{i}").transform;
            Assert.That(IconName(i), Is.EqualTo(state.Cells[i] == 0 ? null : TbMergePieceConfig.DataMap[state.Cells[i]].Icon),
                $"MergeCell{i} 图标");
            Assert.That(MaskActive(i), Is.EqualTo(IsMasked(state.States[i])), $"MergeCell{i} 遮罩");
            Assert.That(cell.Find("ItemRoot/Item/LockImage").gameObject.activeSelf,
                Is.EqualTo(state.States[i] == CellState.HalfMask), $"MergeCell{i} 半遮罩");
        }
        Assert.That(GameObject.Find($"MergeCell{state.Cells.Count}"), Is.Null, "棋盘格数");
    }

    /// <summary>顶栏显示体力、金币、钻石和当前经营日。</summary>
    internal static void AssertTopBar(IMergeQuery state)
    {
        Assert.That(Find("EnergyValue").GetComponent<Text>().text, Is.EqualTo(state.Stamina.ToString()), "体力");
        Assert.That(Find("CoinValue").GetComponent<Text>().text, Is.EqualTo(state.Gold.ToString()), "金币");
        Assert.That(Find("DiamondValue").GetComponent<Text>().text, Is.EqualTo(state.Diamond.ToString()), "钻石");
        Assert.That(Find("BigBg_level_1").transform.Find("DayText").GetComponent<Text>().text, Is.EqualTo(state.Day.ToString()), "经营日");
    }

    /// <summary>等表现任务全部落地：格子、顶栏资源和临时奖励仓入口都与最新逻辑状态一致。</summary>
    internal static IEnumerator WaitForPresentation(IMergeBoardSession session) =>
        WaitFor(() => PresentationLanded(session), "表现任务全部落地", 30);

    /// <summary>等打开着的棋盘页空闲：表现任务全部播完、格子和订单卡都可操作（<see cref="MergeBoardUI.Idle"/>）。</summary>
    internal static IEnumerator WaitForIdle() => WaitFor(() =>
        (GameModule.UIModule.GetWindow<MergeBoardUI>() ?? GameModule.UIModule.GetWindow<GmMergeBoardUI>()) is MergeBoardUI
            { Idle: true }, "棋盘页空闲：表现播完、格子可操作", 30);

    private static bool PresentationLanded(IMergeBoardSession session)
    {
        var state = session.State;
        return BoardShows(state) && Shown("EnergyValue") == state.Stamina.ToString() &&
            Shown("CoinValue") == state.Gold.ToString() && Shown("DiamondValue") == state.Diamond.ToString() &&
            (GameObject.Find("MergeRewardDepot") != null) == (state.RewardDepot.Count > 0);
    }

    internal static string Feedback() => Find("MergeFeedback").GetComponent<Text>().text;

    internal static IEnumerator WaitFor(Func<bool> ready, string expected, float seconds = 15)
    {
        var deadline = Time.realtimeSinceStartup + seconds;
        while (!ready() && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(ready(), Is.True, expected);
    }

    /// <summary>目录 Library/DGame.MergeBoard.Screenshots 存在时把当前画面存进去，作为验收附件。</summary>
    internal static IEnumerator Capture(string name)
    {
        const string directory = "Library/DGame.MergeBoard.Screenshots";
        if (!Directory.Exists(directory))
            yield break;

        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot($"{directory}/{name}.png");
        yield return null;
    }

    internal static IEnumerator Click(GameObject target)
    {
        ClickButton(target.GetComponent<Button>());
        yield return null;
    }

    internal static IEnumerator Tap(int cell)
    {
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(Find($"MergeCell{cell}"), pointer, ExecuteEvents.pointerUpHandler);
        yield return null;
    }

    internal static IEnumerator Drag(int sourceCell, int targetCell)
    {
        var source = Find($"MergeCell{sourceCell}");
        var target = Find($"MergeCell{targetCell}");
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(source, pointer, ExecuteEvents.beginDragHandler);
        pointer.pointerCurrentRaycast = new RaycastResult { gameObject = target };
        ExecuteEvents.Execute(source, pointer, ExecuteEvents.endDragHandler);
        yield return null;
    }

    internal static GameObject Find(string name, bool active = true)
    {
        var target = active
            ? GameObject.Find(name)
            : Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(item => item.name == name && item.scene.IsValid());
        Assert.That(target, Is.Not.Null, name);
        return target;
    }
}
