using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
        typeof(GameModule).GetField("s_offlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly Type s_sessionType =
        typeof(IMergeBoardSession).Assembly.GetType("GameLogic.OfflineMergeBoardSession", true);

    [UnityTest]
    public IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingIn()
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

    /// <summary>
    /// 表现任务：收益（合成结果、遮罩揭开、体力、临时奖励仓）在动画落地时才显示；播放中的格子锁定、其余格子照常；
    /// 中途关闭页面后重新打开直接是终态。用受控配置把一对可合成的棋子摆到奖励遮罩旁边。
    /// </summary>
    [UnityTest]
    public IEnumerator PresentationLandsGainsLocksCellsAndSkipsToLatestOnClose()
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
            yield return WaitFor(() => GameObject.Find("MergeCell0") != null, "打开棋盘页");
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
            yield return WaitFor(() => GameObject.Find("MergeCell0") != null, "重新打开棋盘页");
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
        var rules = MergeRules.FromTables(
            new[] { new MergeBoardRow(1, width, production.Height, "presentation-test", "t1", production.Seed) },
            production.Settings, production.Pieces.Values.ToArray(), production.CellStates.Values.ToArray(), changed,
            production.BackpackExpandPrices.Select(price => new MergeBackpackExpansion(price.Key, price.Value)).ToArray());
        return (rules, source, target, reward, rewards);
    }

    internal static IEnumerator LoadLogin()
    {
        if (SceneManager.GetActiveScene().name != "GameStart")
            yield return SceneManager.LoadSceneAsync("GameStart");
        yield return WaitFor(() => GameObject.Find("MergeGmEntry") != null, "默认打开登录窗口", 30);
    }

    private static IEnumerator OpenGmBoard(GameObject entry)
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
        yield return null;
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

    /// <summary>按下标顺序找第一对都在普通格、棋子表里有合成结果的同 ID 棋子；可以排除指定的格子。</summary>
    internal static (int Source, int Target, int Result) FirstMergeablePair(IMergeBoardSession session, params int[] excluded)
    {
        var state = session.State;
        for (int source = 0; source < state.Cells.Count; source++)
        {
            if (state.States[source] != CellState.Normal || excluded.Contains(source))
                continue;
            int result = TbMergePieceConfig.DataMap[state.Cells[source]].MergeResultId;
            for (int target = source + 1; result != 0 && target < state.Cells.Count; target++)
            {
                if (state.States[target] == CellState.Normal && state.Cells[target] == state.Cells[source] &&
                    !excluded.Contains(target))
                    return (source, target, result);
            }
        }

        Assert.Fail("棋盘上没有可合成的普通格棋子");
        return default;
    }

    internal static string IconName(int cell)
    {
        var icon = Find($"MergeCell{cell}").transform.Find("ItemRoot/Item/GameImage").GetComponent<Image>();
        return icon.gameObject.activeInHierarchy ? icon.sprite.name : null;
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
        Assert.That(Find("BigBg_level_1").GetComponentInChildren<Text>().text, Is.EqualTo(state.Day.ToString()), "经营日");
    }

    /// <summary>等表现任务全部落地：格子、顶栏资源和临时奖励仓入口都与最新逻辑状态一致。</summary>
    internal static IEnumerator WaitForPresentation(IMergeBoardSession session)
    {
        static string Shown(string name) => Find(name).GetComponent<Text>().text;
        return WaitFor(() =>
        {
            var state = session.State;
            return BoardShows(state) && Shown("EnergyValue") == state.Stamina.ToString() &&
                Shown("CoinValue") == state.Gold.ToString() && Shown("DiamondValue") == state.Diamond.ToString() &&
                (GameObject.Find("MergeRewardDepot") != null) == (state.RewardDepot.Count > 0);
        }, "表现任务全部落地", 30);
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
