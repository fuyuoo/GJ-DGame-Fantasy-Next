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
            AssertBoard("A", "A", "A", "A");
            Assert.That(GameClient.Instance.IsStatusEnter, Is.False);
            session = GameModule.OfflineMergeBoard;
            Assert.That(session.Board.Cells, Is.EqualTo(new[] { MergeItem.A, MergeItem.A, MergeItem.A, MergeItem.A }));
            GameEventHelper.AddEvent.MergeBoardEvent.OnMergeBoardItemMerged(OnItemMerged);

            yield return Drag(0, 1);
            AssertBoard("空", "B", "A", "A");
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo("已合成 B"));
            Assert.That(events, Is.EqualTo(new[] { "100:0->1:B" }));

            yield return Drag(0, 1);
            Assert.That(Find("MergeFeedback").GetComponent<Text>().text, Is.EqualTo("源格是空的"));
            AssertBoard("空", "B", "A", "A");

            yield return Click(Find("SaveGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            var page = Find("GmMergeBoardUI");
            yield return Click(Find("CloseMergeBoard"));
            Assert.That(page == null, Is.True);
            field.SetValue(null, Activator.CreateInstance(sessionType, slot));
            yield return OpenGmBoard(gm);
            session = GameModule.OfflineMergeBoard;
            Assert.That(Find("GmMergeBoardUI"), Is.Not.SameAs(page));
            AssertBoard("空", "B", "A", "A");
            Assert.That(session.Board.Cells, Is.EqualTo(new[] { MergeItem.Empty, MergeItem.B, MergeItem.A, MergeItem.A }));
            Assert.That(events, Is.EqualTo(new[] { "100:0->1:B" }));
            Debug.Log($"[OfflineMergeReplay] Board={string.Join(",", session.Board.Cells)}; Events={string.Join(",", events)}");
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.True);
            yield return Click(Find("ClearGMBoard"));
            Assert.That(File.Exists(slot), Is.False);
            AssertBoard("A", "A", "A", "A");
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

    internal static void AssertBoard(params string[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
            Assert.That(Find($"MergeCell{i}").GetComponentInChildren<Text>().text, Is.EqualTo(cells[i]));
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
