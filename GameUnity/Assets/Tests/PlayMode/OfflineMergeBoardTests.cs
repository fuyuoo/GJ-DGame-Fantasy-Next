using System;
using System.Collections;
using System.Collections.Generic;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class OfflineMergeBoardTests
{
    [UnityTest]
    public IEnumerator PlayerCanMergeOfflineRejectAnEmptySourceAndReopenTheBoard()
    {
        yield return SceneManager.LoadSceneAsync("GameStart");
        var timeout = Time.realtimeSinceStartup + 30;
        while (GameObject.Find("OfflineMergeEntry") == null && Time.realtimeSinceStartup < timeout)
            yield return null;

        var offline = Find("OfflineMergeEntry");
        Assert.That(GameClient.IsValid, Is.False);
        var mouse = InputSystem.AddDevice<Mouse>();
        var events = new List<string>();
        IMergeBoardSession session = null;
        void OnItemMerged(IMergeBoardSession source, MergeCompleted change)
        {
            if (source == session)
                events.Add($"{change.LogicalTick}:{change.Command.Source}->{change.Command.Target}:{change.Item}");
        }
        try
        {
            yield return Click(mouse, offline);
            AssertBoard("A", "A", "A", "A");
            Assert.That(GameClient.IsValid, Is.False);
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.Board.Cells, Is.EqualTo(new[] { MergeItem.A, MergeItem.A, MergeItem.A, MergeItem.A }));
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardItemMerged(OnItemMerged);

            yield return Drag(mouse, 0, 1);
            AssertBoard("空", "B", "A", "A");
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo("已合成 B"));
            Assert.That(events, Is.EqualTo(new[] { "100:0->1:B" }));

            yield return Drag(mouse, 0, 1);
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo("源格是空的"));
            AssertBoard("空", "B", "A", "A");

            var page = Find("MergeBoardUI");
            yield return Click(mouse, Find("CloseMergeBoard"));
            Assert.That(page == null, Is.True);
            yield return Click(mouse, Find("OfflineMergeEntry"));
            Assert.That(Find("MergeBoardUI"), Is.Not.SameAs(page));
            AssertBoard("空", "B", "A", "A");
            Assert.That(session.Board.Cells, Is.EqualTo(new[] { MergeItem.Empty, MergeItem.B, MergeItem.A, MergeItem.A }));
            Assert.That(events, Is.EqualTo(new[] { "100:0->1:B" }));
            Debug.Log($"[OfflineMergeReplay] Board={string.Join(",", session.Board.Cells)}; Events={string.Join(",", events)}");
            yield return Click(mouse, Find("CloseMergeBoard"));
        }
        finally
        {
            if (session != null)
                GameEventHelper.RemoveEvent.MergeBoardEvent.OnMergeBoardItemMerged(OnItemMerged);
            InputSystem.RemoveDevice(mouse);
        }
    }

    internal static void AssertBoard(params string[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
            Assert.That(Find($"MergeCell{i}").GetComponentInChildren<Text>().text, Is.EqualTo(cells[i]));
    }

    internal static IEnumerator Click(Mouse mouse, GameObject target)
    {
        var point = ScreenCenter(target);
        yield return SendMouse(mouse, point, false);
        yield return SendMouse(mouse, point, true);
        yield return SendMouse(mouse, point, false);
    }

    internal static IEnumerator Drag(Mouse mouse, int sourceCell, int targetCell)
    {
        var source = ScreenCenter(Find($"MergeCell{sourceCell}"));
        var target = ScreenCenter(Find($"MergeCell{targetCell}"));
        yield return SendMouse(mouse, source, false);
        yield return SendMouse(mouse, source, true);
        var waypoint = sourceCell == targetCell ? source + new Vector2(48, 0) : Vector2.Lerp(source, target, 0.5f);
        yield return SendMouse(mouse, waypoint, true);
        yield return SendMouse(mouse, target, true);
        yield return SendMouse(mouse, target, false);
    }

    private static IEnumerator SendMouse(Mouse mouse, Vector2 point, bool pressed)
    {
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left, pressed));
        yield return null;
        yield return null;
    }

    private static Vector2 ScreenCenter(GameObject target)
    {
        Canvas.ForceUpdateCanvases();
        var rect = (RectTransform)target.transform;
        var camera = target.GetComponentInParent<Canvas>().rootCanvas.worldCamera;
        return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
    }

    internal static GameObject Find(string name)
    {
        var target = GameObject.Find(name);
        Assert.That(target, Is.Not.Null, name);
        return target;
    }
}
