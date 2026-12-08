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
    [UnityTest]
    public IEnumerator GmCanMergeSaveReopenAndClearWithoutLoggingIn()
    {
        yield return SceneManager.LoadSceneAsync("GameStart");
        var timeout = Time.realtimeSinceStartup + 30;
        while (GameObject.Find("MergeGmEntry") == null && Time.realtimeSinceStartup < timeout)
            yield return null;

        var gm = Find("MergeGmEntry");
        Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
        Assert.That(GameObject.Find("OnlineMergeEntry"), Is.Null);
        var events = new List<string>();
        var slot = Path.Combine(Application.temporaryCachePath, $"merge-{Guid.NewGuid():N}.save");
        var field = typeof(GameModule).GetField("s_offlineMergeBoard", BindingFlags.Static | BindingFlags.NonPublic);
        var previous = field.GetValue(null);
        var sessionType = typeof(IMergeBoardSession).Assembly.GetType("GameLogic.OfflineMergeBoardSession", true);
        IMergeBoardSession session = null;
        void OnItemMerged(IMergeBoardSession source, MergeCompleted change)
        {
            if (source == session)
                events.Add($"{change.LogicalTick}:{change.Command.Source}->{change.Command.Target}:{change.Item}");
        }
        try
        {
            field.SetValue(null, Activator.CreateInstance(sessionType, slot));
            var hits = new List<RaycastResult>();
            timeout = Time.realtimeSinceStartup + 3;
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
            var initial = InitialBoard();
            var merge = MergeablePairs(initial)[0];
            var merged = After(initial, merge);
            string mergeEvent = $"{TbMergeBoardConfig.DataList[0].FirstLogicalTick}:{merge.Source}->{merge.Target}:{merge.Result}";
            AssertBoard(initial);
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.Board.Cells, Is.EqualTo(initial));
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardItemMerged(OnItemMerged);

            yield return Drag(merge.Source, merge.Target);
            AssertBoard(merged);
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo($"已合成 {merge.Result}"));
            Assert.That(events, Is.EqualTo(new[] { mergeEvent }));

            yield return Drag(merge.Source, merge.Target);
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo("源格是空的"));
            AssertBoard(merged);

            yield return Click(Find("SaveGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            var page = Find("GmMergeBoardUI");
            yield return Click(Find("CloseMergeBoard"));
            Assert.That(page == null, Is.True);
            field.SetValue(null, Activator.CreateInstance(sessionType, slot));
            yield return OpenGmBoard(gm);
            session = GameModule.OfflineMergeBoard;
            Assert.That(Find("GmMergeBoardUI"), Is.Not.SameAs(page));
            AssertBoard(merged);
            Assert.That(session.Board.Cells, Is.EqualTo(merged));
            Assert.That(events, Is.EqualTo(new[] { mergeEvent }));
            Debug.Log($"[OfflineMergeReplay] Board={string.Join(",", session.Board.Cells)}; Events={string.Join(",", events)}");
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.False);
            AssertBoard(initial);
            yield return Click(Find("CloseMergeBoard"));
        }
        finally
        {
            if (session != null)
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardItemMerged(OnItemMerged);
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
            GameModule.UIModule.CloseWindow<GMPanel>();
            field.SetValue(null, previous);
            File.Delete(slot);
        }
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

    /// <summary>按下标顺序取互不重叠、棋子表里有合成结果的同 ID 棋子对。</summary>
    internal static (int Source, int Target, int Result)[] MergeablePairs(int[] cells)
    {
        var used = new HashSet<int>();
        var pairs = new List<(int, int, int)>();
        for (int source = 0; source < cells.Length; source++)
        {
            int result = cells[source] == 0 ? 0 : TbMergePieceConfig.DataMap[cells[source]].MergeResultId;
            int target = Array.FindIndex(cells, source + 1, piece => piece == cells[source]);
            while (target >= 0 && used.Contains(target))
                target = Array.FindIndex(cells, target + 1, piece => piece == cells[source]);
            if (result == 0 || target < 0 || !used.Add(source))
                continue;
            used.Add(target);
            pairs.Add((source, target, result));
        }

        Assert.That(pairs, Has.Count.GreaterThanOrEqualTo(2), "初始棋盘上至少有两对可合成的棋子");
        return pairs.ToArray();
    }

    internal static int[] After(int[] cells, params (int Source, int Target, int Result)[] merges)
    {
        var board = (int[])cells.Clone();
        foreach (var (source, target, result) in merges)
        {
            board[source] = 0;
            board[target] = result;
        }
        return board;
    }

    /// <summary>界面每格显示棋子表配置的图标，没有棋子时不显示棋子节点。</summary>
    internal static void AssertBoard(int[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            var icon = Find($"MergeCell{i}").transform.Find("ItemRoot/Item/GameImage").GetComponent<Image>();
            Assert.That(icon.gameObject.activeInHierarchy ? icon.sprite.name : null,
                Is.EqualTo(cells[i] == 0 ? null : TbMergePieceConfig.DataMap[cells[i]].Icon), $"MergeCell{i}");
        }
        Assert.That(GameObject.Find($"MergeCell{cells.Length}"), Is.Null, "棋盘格数");
    }

    internal static IEnumerator Click(GameObject target)
    {
        ClickButton(target.GetComponent<Button>());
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

    internal static GameObject Find(string name)
    {
        var target = GameObject.Find(name);
        Assert.That(target, Is.Not.Null, name);
        return target;
    }
}
