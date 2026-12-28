using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 看不见的角色不更新网格（#763）：动作照常推进，露出来的第一帧就是当前动作，露出一部分时照常动。
/// 画面用网格顶点判断：同一角色另放一个一直看得见、动作进度相同的作对照。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 舞台上把一个角色移出遮罩再移回来：在外面时网格不变、动作在走；移回来的第一帧与对照一样，包括在外面时换了页
    /// （睁眼、眨眼）和反馈在外面播完、回到待机。四边各只露出一点时，与对照逐帧一样。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleOutOfSightComesBackOnTheCurrentPose() => Run(OrderRoleOutOfSightSteps());

    private static IEnumerator OrderRoleOutOfSightSteps()
    {
        yield return LoadLogin();
        var role = TbMergeOrderRoleConfig.DataMap[1];
        var stage = OrderRoleStage(2);
        var spines = stage.Mounts.Select(mount => new MergeOrderRoleSpine(mount, OrderRoleMaterial())).ToArray();
        var mount = stage.Mounts[0];
        var home = mount.anchoredPosition;
        try
        {
            foreach (var spine in spines)
                yield return spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            var moved = spines[0].Graphic;
            var twin = spines[1].Graphic;
            Restart(0);
            yield return null;
            yield return null;
            AssertSameDrawing("起点");

            // 移出去：停在移出去之前的网格，动作继续。
            yield return MoveOut();
            var kept = DrawnVertices(moved);
            float time = OrderRoleTrack(moved).TrackTime;
            yield return WaitGameSeconds(0.5f);
            Assert.That(DrawnVertices(moved), Is.EqualTo(kept), "看不见时不更新网格");
            Assert.That(DrawnVertices(twin), Is.Not.EqualTo(kept), "对照的画面已经变了");
            Assert.That(OrderRoleTrack(moved).TrackTime, Is.GreaterThan(time + 0.4f), "看不见时动作照常推进");
            yield return Capture("order-role-offscreen-out");
            yield return MoveBack("待机");
            yield return Capture("order-role-offscreen-back");

            // 在外面时换页数：睁眼只画一页，眨眼（26 帧，30 帧/秒）多画一页；移回来那一帧页数已经对上。
            foreach (int frame in new[] { 26, 10 })
            {
                yield return MoveOut();
                Restart(frame / 30f, frozen: true);
                yield return null;
                yield return MoveBack($"第 {frame} 帧");
                Assert.That(DrawnTextures(moved).Contains("ani_role_1_blink"), Is.EqualTo(frame == 26), $"第 {frame} 帧画不画眨眼页");
            }

            // 反馈在外面开始并播完，移回来是待机。
            Restart(0);
            yield return MoveOut();
            foreach (var spine in spines)
                spine.PlayFeedback();
            yield return WaitFor(() => OrderRoleTrack(moved).Animation.Name == role.IdleAnimation, "反馈在外面播完");
            yield return WaitGameSeconds(0.5f);
            yield return MoveBack("反馈播完");
            Assert.That(DrawnTextures(moved), Is.EqualTo(new[] { "ani_role_1_daiji" }), "移回来画的是待机页");
            yield return Capture("order-role-offscreen-after-feedback");

            // 四边各只露出一点人：一条手臂、头顶或衣摆。
            foreach (var (side, offset) in new[]
                     {
                         ("左边", new Vector2(-215, 0)), ("右边", new Vector2(215, 0)), ("下边", new Vector2(0, -240)), ("上边", new Vector2(0, 240))
                     })
            {
                mount.anchoredPosition = home + offset;
                yield return null;
                yield return null;
                var first = DrawnVertices(moved);
                for (int i = 0; i < 20; i++)
                {
                    AssertSameDrawing($"{side}露出一点");
                    yield return null;
                }
                Assert.That(DrawnVertices(moved), Is.Not.EqualTo(first), $"{side}露出一点时在动");
                yield return Capture($"order-role-offscreen-edge-{side}");
            }

            // 两个从同一进度重新开始；frozen 时停在这一刻。
            void Restart(float at, bool frozen = false)
            {
                foreach (var graphic in new[] { moved, twin })
                {
                    OrderRoleState(graphic).ClearTracks();
                    graphic.Skeleton.SetupPose();
                    OrderRoleState(graphic).SetAnimation(0, role.IdleAnimation, true).TrackTime = at;
                    ((SkeletonAnimation)graphic.Animation).timeScale = frozen ? 0 : 1;
                }
            }

            IEnumerator MoveOut()
            {
                mount.anchoredPosition = home + new Vector2(600, 0);
                yield return null;
                yield return null;
                Assert.That(moved.canvasRenderer.cull, Is.True, "整个在遮罩外面");
            }

            // 移回来后只过一帧：这时网格是移回来那一帧画的。
            IEnumerator MoveBack(string what)
            {
                mount.anchoredPosition = home;
                yield return null;
                Assert.That(moved.canvasRenderer.cull, Is.False, $"{what}：移回来了");
                AssertSameDrawing($"{what}：移回来的第一帧");
            }

            void AssertSameDrawing(string what)
            {
                Assert.That(DrawnTextures(moved), Is.EqualTo(DrawnTextures(twin)), $"{what}：画的页与对照一样");
                Assert.That(DrawnVertices(moved), Is.EqualTo(DrawnVertices(twin)), $"{what}：网格与对照一样");
            }
        }
        finally
        {
            foreach (var spine in spines)
                spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
    }

    /// <summary>
    /// 入场、滑到末端再滑回来、切后台、恢复快照：每一步之后视口里的角色都在动，整个滑出去的停住不更新。换天见 <see cref="AssertNewDayRoles"/>。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRolesDrawOnlyInTheViewport() => Run(OrderRolesDrawOnlyInTheViewportSteps());

    private static IEnumerator OrderRolesDrawOnlyInTheViewportSteps()
    {
        yield return LoadLogin();
        using var scope = new SessionScope();
        try
        {
            var session = scope.Create();
            // 订单最多的一天，滑到末端时最前面的一定整个滑出去。
            FastForwardTo(session, session.Rules.Days.OrderByDescending(day => day.OrderIds.Count).First().Day);
            scope.Use(session);
            GameModule.UIModule.ShowWindow<GmMergeBoardUI>(session);
            yield return OpenBoard(session);
            yield return WaitForIdle();
            yield return WaitForVisibleOrderRoles("开局");
            yield return AssertDrawing("入场后");

            var scroll = Find("m_rectOrderScroll").GetComponent<ScrollRect>();
            scroll.horizontalNormalizedPosition = 1;
            yield return WaitForVisibleOrderRoles("滑到末端");
            Assert.That(SceneOrderRoles().Any(graphic => graphic.canvasRenderer.cull), Is.True, "最前面的角色整个滑出去了");
            yield return AssertDrawing("滑到末端");
            foreach (var (what, interrupt) in Interruptions(session))
            {
                interrupt();
                yield return WaitForVisibleOrderRoles(what);
                yield return AssertDrawing(what);
            }
            scroll.horizontalNormalizedPosition = 0;
            yield return WaitForVisibleOrderRoles("滑回最前");
            yield return AssertDrawing("滑回最前");
        }
        finally
        {
            GameModule.UIModule.CloseWindow<GmMergeBoardUI>();
        }
    }

    /// <summary>场景里的订单角色：矩形与视口有重叠的在动，没有重叠的网格不变、动作照常推进。</summary>
    private static IEnumerator AssertDrawing(string what)
    {
        yield return null;
        yield return null;
        var viewport = OrderBounds(Find("m_rectOrderScroll").GetComponent<ScrollRect>().viewport.gameObject);
        var roles = SceneOrderRoles();
        Assert.That(roles, Is.Not.Empty, $"{what}：有订单角色");
        var before = roles.Select(DrawnVertices).ToArray();
        var time = roles.Select(graphic => OrderRoleTrack(graphic).TrackTime).ToArray();
        yield return WaitGameSeconds(0.5f);
        for (int i = 0; i < roles.Length; i++)
        {
            bool seen = OrderBounds(roles[i].gameObject).Overlaps(viewport);
            Assert.That(roles[i].canvasRenderer.cull, Is.EqualTo(!seen), $"{what}：{roles[i].name} 在不在视口里");
            Assert.That(DrawnVertices(roles[i]).SequenceEqual(before[i]), Is.EqualTo(!seen), $"{what}：{roles[i].name} {(seen ? "在动" : "不更新网格")}");
            Assert.That(OrderRoleTrack(roles[i]).TrackTime, Is.GreaterThan(time[i]), $"{what}：{roles[i].name} 的动作在推进");
        }
        yield return Capture($"order-role-offscreen-board-{what}");
    }

    /// <summary>上一帧各子网格画出的顶点。</summary>
    private static Vector3[] DrawnVertices(SkeletonGraphic graphic) =>
        graphic.MeshesMultipleCanvasRenderers.Items.Take(graphic.MaterialsMultipleCanvasRenderers.Length).SelectMany(mesh => mesh.vertices).ToArray();
}
