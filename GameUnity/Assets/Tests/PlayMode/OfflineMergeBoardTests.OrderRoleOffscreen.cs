using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
/// 换页的时刻、页名和移动距离都从角色数据和画出来的范围算，换素材不用改。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 舞台上把一个角色整个移出遮罩再移回来：在外面时网格不变、动作在走；移回来的第一帧与对照一样，包括在外面时换了页
    /// （待机里的换页，如眨眼；待机与反馈互换）和反馈在外面播完、回到待机。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleOutOfSightComesBackOnTheCurrentPose() => Run(OnOrderRoleTwins(OrderRoleOutOfSightSteps));

    private static IEnumerator OrderRoleOutOfSightSteps(OrderRoleTwins twins)
    {
        var (role, moved, twin) = (twins.Role, twins.Moved, twins.Twin);

        // 移出去：停在移出去之前的网格，动作继续。
        yield return twins.MoveOut();
        var kept = DrawnVertices(moved);
        float time = OrderRoleTrack(moved).TrackTime;
        yield return WaitGameSeconds(0.5f);
        Assert.That(DrawnVertices(moved), Is.EqualTo(kept), "看不见时不更新网格");
        Assert.That(DrawnVertices(twin), Is.Not.EqualTo(kept), "对照的画面已经变了");
        Assert.That(OrderRoleTrack(moved).TrackTime, Is.GreaterThan(time + 0.4f), "看不见时动作照常推进");
        yield return Capture("order-role-offscreen-out");
        yield return twins.MoveBack("待机");
        yield return Capture("order-role-offscreen-back");

        // 在外面时换页：移回来那一帧，画的页已经对上。
        var switches = PageSwitches(moved, role);
        Assert.That(switches.Select(at => string.Join("、", at.Pages)).Distinct().Count(), Is.GreaterThan(1), $"角色 {role.Id} 的动作里有换页");
        foreach (var (animation, at, pages) in switches)
        {
            string what = $"{animation} 第 {at:0.###} 秒";
            yield return twins.MoveOut();
            twins.Restart(animation, at, frozen: true);
            yield return null;
            yield return twins.MoveBack(what);
            Assert.That(DrawnTextures(moved).Distinct().OrderBy(page => page), Is.EqualTo(pages), $"{what}画的页");
        }

        // 反馈在外面开始并播完，移回来是待机。
        twins.Restart(role.IdleAnimation, 0);
        yield return twins.MoveOut();
        foreach (var spine in twins.Spines)
            spine.PlayFeedback();
        yield return WaitFor(() => OrderRoleTrack(moved).Animation.Name == role.IdleAnimation, "反馈在外面播完");
        yield return WaitGameSeconds(0.5f);
        twins.SetFrozen(true);
        yield return twins.MoveBack("反馈播完");
        Assert.That(DrawnTextures(moved).Distinct().OrderBy(page => page),
            Is.EqualTo(OrderRolePages(moved, role.IdleAnimation, OrderRoleTrack(moved).TrackTime)), "移回来画的是待机的页");
        yield return Capture("order-role-offscreen-after-feedback");
    }

    /// <summary>四边各只露出一点人（一条手臂、头顶或衣摆）时照常动，与对照逐帧一样。</summary>
    [UnityTest]
    public IEnumerator OrderRolePartlyInSightKeepsMoving() => Run(OnOrderRoleTwins(OrderRolePartlyInSightSteps));

    private static IEnumerator OrderRolePartlyInSightSteps(OrderRoleTwins twins)
    {
        foreach (var (side, offset) in EdgeOffsets(twins))
        {
            twins.Mount.anchoredPosition = twins.Home + offset;
            yield return null;
            yield return null;
            var first = DrawnVertices(twins.Moved);
            for (int i = 0; i < 20; i++)
            {
                twins.AssertSameDrawing($"{side}露出一点");
                yield return null;
            }
            Assert.That(DrawnVertices(twins.Moved), Is.Not.EqualTo(first), $"{side}露出一点时在动");
            yield return Capture($"order-role-offscreen-edge-{side}");
        }
    }

    /// <summary>舞台上放同一角色的两个实例，从待机开头同时播，跑完清掉。</summary>
    private static IEnumerator OnOrderRoleTwins(Func<OrderRoleTwins, IEnumerator> steps)
    {
        yield return LoadLogin();
        var stage = OrderRoleStage(2);
        var twins = new OrderRoleTwins
        {
            Role = TbMergeOrderRoleConfig.DataMap[1],
            Mount = stage.Mounts[0],
            Home = stage.Mounts[0].anchoredPosition,
            Spines = stage.Mounts.Select(mount => new MergeOrderRoleSpine(mount, OrderRoleMaterial())).ToArray()
        };
        try
        {
            foreach (var spine in twins.Spines)
                yield return spine.LoadAsync(twins.Role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            twins.Restart(twins.Role.IdleAnimation, 0);
            yield return null;
            yield return null;
            twins.AssertSameDrawing("起点");
            yield return steps(twins);
        }
        finally
        {
            foreach (var spine in twins.Spines)
                spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
    }

    /// <summary>同一角色的两个实例：<see cref="Moved"/> 会被移来移去，<see cref="Twin"/> 一直看得见，作对照。</summary>
    private sealed class OrderRoleTwins
    {
        public MergeOrderRoleConfig Role;
        public MergeOrderRoleSpine[] Spines;
        public RectTransform Mount;
        public Vector2 Home;

        public SkeletonGraphic Moved => Spines[0].Graphic;
        public SkeletonGraphic Twin => Spines[1].Graphic;

        /// <summary>两个从同一进度重新开始；frozen 时停在这一刻。</summary>
        public void Restart(string animation, float at, bool frozen = false)
        {
            foreach (var spine in Spines)
            {
                OrderRoleState(spine.Graphic).ClearTracks();
                // 头发这些物理摆动有自己的惯性，一起清掉；移动本身也会甩动它们，关掉才能与不动的对照比。
                var skeleton = spine.Graphic.Skeleton;
                spine.Graphic.PhysicsPositionInheritanceFactor = Vector2.zero;
                skeleton.SetupPose();
                skeleton.Time = 0;
                skeleton.UpdateWorldTransform(Spine.Physics.Reset);
                OrderRoleState(spine.Graphic).SetAnimation(0, animation, true).TrackTime = at;
            }
            SetFrozen(frozen);
        }

        public void SetFrozen(bool frozen)
        {
            foreach (var spine in Spines)
                ((SkeletonAnimation)spine.Graphic.Animation).timeScale = frozen ? 0 : 1;
        }

        public IEnumerator MoveOut()
        {
            float width = ((RectTransform)Mount.parent).rect.width + Moved.rectTransform.rect.width;
            Mount.anchoredPosition = Home + new Vector2(width, 0);
            yield return null;
            yield return null;
            Assert.That(Moved.canvasRenderer.cull, Is.True, "整个在遮罩外面");
        }

        /// <summary>移回来后只过一帧：这时网格是移回来那一帧画的。</summary>
        public IEnumerator MoveBack(string what)
        {
            Mount.anchoredPosition = Home;
            yield return null;
            Assert.That(Moved.canvasRenderer.cull, Is.False, $"{what}：移回来了");
            AssertSameDrawing($"{what}：移回来的第一帧");
        }

        public void AssertSameDrawing(string what)
        {
            Assert.That(DrawnTextures(Moved), Is.EqualTo(DrawnTextures(Twin)), $"{what}：画的页与对照一样");
            var (moved, twin) = (DrawnVertices(Moved), DrawnVertices(Twin));
            Assert.That(moved, Is.Not.Empty, $"{what}：画出了网格");
            Assert.That(moved.Length, Is.EqualTo(twin.Length), $"{what}：顶点数与对照一样");
            Assert.That(moved.Zip(twin, Vector3.Distance).Max(), Is.LessThanOrEqualTo(1e-3f), $"{what}：网格与对照一样");
        }
    }

    /// <summary>四边各露出一点时要移多远：画出来的范围只留四分之一在格子里。</summary>
    private static (string Side, Vector2 Offset)[] EdgeOffsets(OrderRoleTwins twins)
    {
        const float SEEN = 1 / 4f;
        var parent = (RectTransform)twins.Mount.parent;
        var cell = parent.rect;
        var points = DrawnVertices(twins.Moved).Select(vertex => (Vector2)parent.InverseTransformPoint(twins.Moved.transform.TransformPoint(vertex))).ToArray();
        var min = points.Aggregate(Vector2.Min);
        var max = points.Aggregate(Vector2.Max);
        var seen = (max - min) * SEEN;
        return new[]
        {
            ("左边", new Vector2(cell.xMin + seen.x - max.x, 0)), ("右边", new Vector2(cell.xMax - seen.x - min.x, 0)),
            ("下边", new Vector2(0, cell.yMin + seen.y - max.y)), ("上边", new Vector2(0, cell.yMax - seen.y - min.y))
        };
    }

    /// <summary>角色换页的时刻和换成的页：待机里画的页变了的关键帧，再加反馈开头和回到待机开头。</summary>
    private static List<(string Animation, float Time, string[] Pages)> PageSwitches(SkeletonGraphic graphic, MergeOrderRoleConfig role)
    {
        var switches = new List<(string, float, string[])>();
        var shown = OrderRolePages(graphic, role.IdleAnimation, 0);
        foreach (float time in graphic.Skeleton.Data.FindAnimation(role.IdleAnimation).Timelines.OfType<Spine.AttachmentTimeline>()
                     .SelectMany(timeline => timeline.Frames).Distinct().OrderBy(time => time))
        {
            var pages = OrderRolePages(graphic, role.IdleAnimation, time);
            if (!pages.SequenceEqual(shown))
                switches.Add((role.IdleAnimation, time, pages));
            shown = pages;
        }
        foreach (string animation in new[] { role.FeedbackAnimation, role.IdleAnimation })
            switches.Add((animation, 0, OrderRolePages(graphic, animation, 0)));
        return switches;
    }

    /// <summary>按骨骼数据，动作播到这一刻该画哪些图集页：另起一副骨架摆好姿势，看各插槽挂着什么，透明的不画。按名字排序。</summary>
    private static string[] OrderRolePages(SkeletonGraphic graphic, string animation, float time)
    {
        var data = graphic.Skeleton.Data;
        var skeleton = new Spine.Skeleton(data);
        var state = new Spine.AnimationState(new Spine.AnimationStateData(data));
        state.SetAnimation(0, animation, true).TrackTime = time;
        state.Apply(skeleton);
        skeleton.UpdateWorldTransform(Spine.Physics.Pose);
        return skeleton.Slots.Where(slot => slot.AppliedPose.GetColor().a > 0).Select(slot => slot.AppliedPose.Attachment).OfType<Spine.MeshAttachment>()
            .Select(mesh => Path.GetFileNameWithoutExtension(((Spine.AtlasRegion)mesh.Sequence.Regions[0]).page.name)).Distinct().OrderBy(page => page).ToArray();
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
