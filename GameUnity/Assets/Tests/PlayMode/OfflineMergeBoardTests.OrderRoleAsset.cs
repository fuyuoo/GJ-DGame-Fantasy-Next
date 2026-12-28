using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using GameLogic;
using GameProto;
using NUnit.Framework;
using Spine.Unity;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>
/// 订单角色 Spine 资源（#314）：按订单角色配置经资源模块加载全部角色，检查图集页与贴图、待机与反馈、多页绘制、
/// 双实例与引用归还、坏配置定位。只用临时画布，不打开棋盘页；订单卡接入见 #315。
/// 常驻用例只守通用约束，正常换图、重导出或加角色不应失败；本次迁入的具体值（角色清单、页数、页名、眨眼帧）
/// 在 Explicit 的迁入核对用例里。
/// </summary>
public sealed partial class OfflineMergeBoardTests
{
    // 订单角色使用直通 alpha 的 SkeletonGraphic 材质，订单卡模板接入后由模板提供。
    private const string ORDER_ROLE_MATERIAL =
        "Packages/com.esotericsoftware.spine.spine-unity/Runtime/spine-unity/Materials/UI-StraightAlphaTex/CanvasGroup/SkeletonGraphicDefault-CanvasGroupStraight.mat";
    private const string ASSET_POOL = "Asset Object Pool";
    private const string ORDER_ROLE_CONTEXT = "资源核对";

    /// <summary>
    /// 配置里的每个角色按 ID 串行加载：骨骼数据可按配置地址独立寻址，图集页与贴图一一对应（页数等于材质数、贴图未缩小），
    /// 待机循环；随后同时播一次反馈，每人恰好开始、完成各一次并回到待机循环；绘制节点都不接射线；清空后引用回到基线。
    /// 连拍附件记录待机与反馈。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleAssetPlaysEveryConfiguredRole() => Run(OrderRoleAssetPlaysEveryConfiguredRoleSteps());

    private static IEnumerator OrderRoleAssetPlaysEveryConfiguredRoleSteps()
    {
        yield return LoadLogin();
        var roles = TbMergeOrderRoleConfig.DataList.OrderBy(role => role.Id).ToArray();
        Assert.That(roles, Is.Not.Empty, "角色表有角色");
        var baseline = roles.ToDictionary(role => role.Id, role => SkeletonDataRefs(role.SkeletonData));
        var stage = OrderRoleStage(roles.Length);
        var spines = roles.Select((_, i) => new MergeOrderRoleSpine(stage.Mounts[i], OrderRoleMaterial())).ToArray();
        try
        {
            yield return LoadOrderRoles(roles, spines, baseline);

            // 出现后画过一帧，用到裁剪的（目前只有 2 号）已经把裁剪输出留够，其余的没有预留；待机、反馈播完都不再增长。
            yield return null;
            var clipCapacity = spines.Select(spine => ((MergeRoleGraphic)spine.Graphic).ClipCapacity).ToArray();
            for (int i = 0; i < roles.Length; i++)
                Assert.That(clipCapacity[i] > 0, Is.EqualTo(MergeRoleSkeleton.ClipReserve(spines[i].Graphic.Skeleton.Data).Vertices > 0), $"角色 {roles[i].Id} 用到裁剪才预留");
            Assert.That(clipCapacity.Any(capacity => capacity > 0), Is.True, "至少有一个角色用到裁剪");

            // 待机走满一轮仍是同一段循环。
            var idleEntries = spines.Select(spine => OrderRoleTrack(spine.Graphic)).ToArray();
            float idleLength = spines.Max(spine => spine.Graphic.Skeleton.Data.FindAnimation(spine.Role.IdleAnimation).Duration);
            yield return ObserveFrames(() => idleEntries.All(track => track.TrackTime > track.AnimationEnd), () =>
            {
                for (int i = 0; i < roles.Length; i++)
                    AssertTraced(OrderRoleTrack(spines[i].Graphic), Is.SameAs(idleEntries[i]), $"角色 {roles[i].Id} 待机途中没有被替换");
            }, "待机都走满一轮", idleLength + 2, new Burst("order-role-asset-idle", 4, idleLength / 4));
            for (int i = 0; i < roles.Length; i++)
            {
                var track = OrderRoleTrack(spines[i].Graphic);
                Assert.That(track, Is.SameAs(idleEntries[i]), $"角色 {roles[i].Id} 待机没有被替换");
                Assert.That(track.TrackTime, Is.GreaterThan(track.AnimationEnd), $"角色 {roles[i].Id} 待机已循环一轮");
                Debug.Log($"[OrderRoleAsset] role {roles[i].Id} {roles[i].IdleAnimation} loop trackTime={track.TrackTime:0.000}s " +
                          $"end={track.AnimationEnd:0.000}s");
            }

            // 同时播一次反馈：逐人记下动作起止。
            var events = roles.ToDictionary(role => role.Id, _ => new List<string>());
            var start = Time.realtimeSinceStartup;
            float played = Time.time;
            for (int i = 0; i < roles.Length; i++)
            {
                int id = roles[i].Id;
                var state = OrderRoleState(spines[i].Graphic);
                state.Start += entry => Record(events[id], id, "start", entry, start);
                state.Complete += entry => Record(events[id], id, "complete", entry, start);
                spines[i].PlayFeedback();
            }
            yield return new WaitForSeconds(0.5f);
            for (int i = 0; i < roles.Length; i++)
                Assert.That(OrderRoleTrack(spines[i].Graphic).Animation.Name, Is.EqualTo(roles[i].FeedbackAnimation),
                    $"角色 {roles[i].Id} 在播反馈");
            // 逐帧看到最长的反馈播完后 0.6 秒：没回待机之前一直是反馈，回去之后一直是待机。
            float feedbackLength = spines.Max(spine => spine.Graphic.Skeleton.Data.FindAnimation(spine.Role.FeedbackAnimation).Duration);
            yield return ObserveFrames(() => Time.time - played >= feedbackLength + 0.6f, () =>
            {
                for (int i = 0; i < roles.Length; i++)
                {
                    var role = roles[i];
                    bool back = events[role.Id].Any(line => line.StartsWith($"start {role.IdleAnimation}"));
                    AssertTraced(OrderRoleTrack(spines[i].Graphic).Animation.Name, Is.EqualTo(back ? role.IdleAnimation : role.FeedbackAnimation),
                        $"角色 {role.Id} {(back ? "已回待机" : "反馈没播完")}");
                }
            }, "反馈都播完", feedbackLength + 15, new Burst("order-role-asset-feedback", 5, 0.4f));
            for (int i = 0; i < roles.Length; i++)
            {
                var role = roles[i];
                var log = events[role.Id];
                Assert.That(log.Count(line => line.StartsWith($"start {role.FeedbackAnimation}")), Is.EqualTo(1), $"角色 {role.Id} 反馈开始一次：{string.Join("；", log)}");
                Assert.That(log.Count(line => line.StartsWith($"complete {role.FeedbackAnimation}")), Is.EqualTo(1), $"角色 {role.Id} 反馈完成一次：{string.Join("；", log)}");
                Assert.That(log.Count(line => line.StartsWith($"start {role.IdleAnimation}")), Is.EqualTo(1), $"角色 {role.Id} 回到待机一次：{string.Join("；", log)}");
                var track = OrderRoleTrack(spines[i].Graphic);
                Assert.That(track.Animation.Name == role.IdleAnimation && track.Loop, Is.True, $"角色 {role.Id} 反馈后回待机循环");
                Assert.That(((MergeRoleGraphic)spines[i].Graphic).ClipCapacity, Is.EqualTo(clipCapacity[i]), $"角色 {role.Id} 的裁剪输出数组没有再增长");
            }

            Assert.That(stage.Root.GetComponentsInChildren<SkeletonGraphic>(true).SelectMany(graphic => graphic.GetComponentsInChildren<Graphic>(true))
                .Where(graphic => graphic.raycastTarget).Select(graphic => graphic.name), Is.Empty, "角色绘制节点都不接射线");
        }
        finally
        {
            foreach (var spine in spines)
                spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
        foreach (var role in roles)
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id]), $"角色 {role.Id} 清空后引用回到基线");
    }

    /// <summary>
    /// 迁入核对（#314 的验收证据，spec #312「整表分布用于本次迁入核对」）：角色表为来源 1–8、10–14，共 28 页；
    /// 每人有 daiji、xiao 页，01、07 另有 blink 页；反馈期间只画 xiao 页；01、07 待机眨眼帧（25–27、44–46 帧，30 帧/秒）
    /// 画出 blink 页，第 10 帧睁眼不画。锁定的是这次迁入的美术产出，换图或加角色后按新产出改写或不再运行。
    /// </summary>
    [UnityTest, Explicit("迁入核对：锁定 #314 迁入的角色清单、页名与眨眼帧，手动运行")]
    public IEnumerator OrderRoleAssetMatchesTheMigratedSource() => Run(OrderRoleAssetMatchesTheMigratedSourceSteps());

    private static IEnumerator OrderRoleAssetMatchesTheMigratedSourceSteps()
    {
        yield return LoadLogin();
        var roles = TbMergeOrderRoleConfig.DataList.OrderBy(role => role.Id).ToArray();
        Assert.That(roles.Select(role => role.Id), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14 }),
            "角色表 1–8、10–14");
        var baseline = roles.ToDictionary(role => role.Id, role => SkeletonDataRefs(role.SkeletonData));
        var stage = OrderRoleStage(roles.Length);
        var spines = roles.Select((_, i) => new MergeOrderRoleSpine(stage.Mounts[i], OrderRoleMaterial())).ToArray();
        try
        {
            yield return LoadOrderRoles(roles, spines, baseline);
            int pages = 0;
            for (int i = 0; i < roles.Length; i++)
            {
                int id = roles[i].Id;
                var names = spines[i].Graphic.skeletonDataAsset.atlasAssets[0].GetAtlas().Pages
                    .Select(page => Path.GetFileNameWithoutExtension(page.name)).OrderBy(name => name).ToArray();
                var expected = new[] { "daiji", "xiao" }.Concat(id is 1 or 7 ? new[] { "blink" } : Array.Empty<string>())
                    .Select(page => $"ani_role_{id}_{page}").OrderBy(name => name).ToArray();
                Assert.That(names, Is.EqualTo(expected), $"角色 {id} 的图集页");
                pages += names.Length;
            }
            Assert.That(pages, Is.EqualTo(28), "13 个角色共 28 页");

            // 反馈期间只画 xiao 页。
            foreach (var spine in spines)
                spine.PlayFeedback();
            yield return new WaitForSeconds(0.5f);
            for (int i = 0; i < roles.Length; i++)
                Assert.That(DrawnTextures(spines[i].Graphic).Distinct(), Is.EqualTo(new[] { $"ani_role_{roles[i].Id}_xiao" }),
                    $"角色 {roles[i].Id} 反馈只画 xiao 页");
            yield return CaptureSequence("order-role-asset-xiao", 5, 0.4f);

            // 01、07 定在待机眨眼帧：画出 blink 页，眼睛附件可见；第 10 帧睁眼不画。
            foreach (var spine in spines)
                spine.StopFeedback();
            foreach (var (id, frame) in new[] { (1, 26), (7, 45) })
            {
                var graphic = spines[Array.FindIndex(roles, role => role.Id == id)].Graphic;
                ((SkeletonAnimation)graphic.Animation).timeScale = 0;
                OrderRoleTrack(graphic).TrackTime = 10 / 30f;
                yield return null;
                yield return null;
                Assert.That(graphic.Skeleton.FindSlot("blink_L").AppliedPose.Attachment, Is.Null, $"角色 {id} 第 10 帧睁眼");
                Assert.That(DrawnTextures(graphic), Does.Not.Contain($"ani_role_{id}_blink"), $"角色 {id} 第 10 帧睁眼不画 blink 页");
                OrderRoleTrack(graphic).TrackTime = frame / 30f;
                yield return null;
                yield return null;
                Assert.That(DrawnTextures(graphic), Does.Contain($"ani_role_{id}_blink"), $"角色 {id} 第 {frame} 帧画 blink 页");
                Assert.That(DrawnTextures(graphic), Does.Contain($"ani_role_{id}_daiji"), $"角色 {id} 第 {frame} 帧仍画 daiji 页");
                foreach (var slot in new[] { "blink_L", "blink_R" })
                    Assert.That(graphic.Skeleton.FindSlot(slot).AppliedPose.Attachment, Is.Not.Null, $"角色 {id} 第 {frame} 帧 {slot} 可见");
            }
            yield return CaptureSettled("order-role-asset-blink");
        }
        finally
        {
            foreach (var spine in spines)
                spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
        foreach (var role in roles)
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id]), $"角色 {role.Id} 清空后引用回到基线");
    }

    /// <summary>
    /// 同一角色两个实例：反馈只在被点的那个播放，进度各自推进；卸下一个后另一个照常播放，最后一个卸下后引用回到基线。
    /// 加载未完成就清空或换人，晚到的结果直接归还，挂点下不留节点。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleAssetInstancesPlayIndependently() => Run(OrderRoleAssetInstancesPlayIndependentlySteps());

    private static IEnumerator OrderRoleAssetInstancesPlayIndependentlySteps()
    {
        yield return LoadLogin();
        var role = TbMergeOrderRoleConfig.DataMap[1];
        var other = TbMergeOrderRoleConfig.DataMap[2];
        var third = TbMergeOrderRoleConfig.DataMap[3];
        var baseline = new[] { role, other, third }.ToDictionary(item => item.Id, item => SkeletonDataRefs(item.SkeletonData));
        var stage = OrderRoleStage(2);
        var first = new MergeOrderRoleSpine(stage.Mounts[0], OrderRoleMaterial());
        var second = new MergeOrderRoleSpine(stage.Mounts[1], OrderRoleMaterial());
        try
        {
            yield return first.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            yield return second.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            Assert.That(first.Graphic, Is.Not.Null.And.Not.SameAs(second.Graphic), "两个实例各有节点");
            Assert.That(first.Graphic.skeletonDataAsset, Is.SameAs(second.Graphic.skeletonDataAsset), "共用一份骨骼数据");
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id] + 2), "两个实例各持一份引用");

            yield return new WaitForSeconds(0.3f);
            first.PlayFeedback();
            yield return new WaitForSeconds(0.4f);
            var firstTrack = OrderRoleTrack(first.Graphic);
            var secondTrack = OrderRoleTrack(second.Graphic);
            Assert.That(firstTrack.Animation.Name, Is.EqualTo(role.FeedbackAnimation), "被点的实例在播反馈");
            Assert.That(secondTrack.Animation.Name, Is.EqualTo(role.IdleAnimation), "另一个实例仍在待机");
            Assert.That(firstTrack.TrackTime, Is.LessThan(secondTrack.TrackTime), "反馈从头播，进度互不影响");
            yield return CaptureSequence("order-role-asset-two-instances", 3, 0.3f);

            first.Clear();
            yield return null;
            Assert.That(first.Graphic, Is.Null);
            Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, "卸下后挂点不留节点");
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id] + 1), "卸下一个归还一份引用");
            float before = OrderRoleTrack(second.Graphic).TrackTime;
            yield return new WaitForSeconds(0.3f);
            Assert.That(second.Graphic.IsValid, Is.True, "另一个实例骨骼仍有效");
            Assert.That(OrderRoleTrack(second.Graphic).TrackTime, Is.GreaterThan(before), "另一个实例照常推进");
            second.Clear();
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id]), "最后一个卸下后引用回到基线");

            // 加载未完成就清空：结果晚到也不显示、不占引用。
            bool loaded = true;
            var pending = first.LoadAsync(other, ORDER_ROLE_CONTEXT, default);
            first.Clear();
            yield return pending.ToCoroutine(result => loaded = result);
            Assert.That(loaded, Is.False, "清空后的旧加载不生效");
            Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, "旧加载不留节点");
            Assert.That(SkeletonDataRefs(other.SkeletonData), Is.EqualTo(baseline[other.Id]), "旧加载的引用已归还");

            // 加载未完成就换人：只显示后一个。
            var stale = first.LoadAsync(other, ORDER_ROLE_CONTEXT, default);
            var latest = first.LoadAsync(third, ORDER_ROLE_CONTEXT, default);
            yield return stale.ToCoroutine(result => loaded = result);
            Assert.That(loaded, Is.False, "被换掉的加载不生效");
            yield return latest.ToCoroutine(result => loaded = result);
            Assert.That(loaded && first.Role == third, Is.True, "显示后一个角色");
            Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true).Length, Is.EqualTo(1), "挂点只有一个角色节点");
            Assert.That(SkeletonDataRefs(other.SkeletonData), Is.EqualTo(baseline[other.Id]), "被换掉的引用已归还");
            Assert.That(SkeletonDataRefs(third.SkeletonData), Is.EqualTo(baseline[third.Id] + 1));
        }
        finally
        {
            first.Clear();
            second.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
        foreach (var item in new[] { role, other, third })
            Assert.That(SkeletonDataRefs(item.SkeletonData), Is.EqualTo(baseline[item.Id]), $"角色 {item.Id} 引用回到基线");
    }

    /// <summary>
    /// 骨骼数据还没读过时，两个实例同时要同一个角色都能显示、共用一份骨骼数据、各持一份引用；加载途中清空的不留节点、不占引用，
    /// 早清晚清都一样，接着再要一次照常显示。
    /// </summary>
    [UnityTest]
    public IEnumerator OrderRoleAssetSharesTheDataBeingRead() => Run(OrderRoleAssetSharesTheDataBeingReadSteps());

    private static IEnumerator OrderRoleAssetSharesTheDataBeingReadSteps()
    {
        yield return LoadLogin();
        var role = TbMergeOrderRoleConfig.DataMap[1];
        int baseline = SkeletonDataRefs(role.SkeletonData);
        var stage = OrderRoleStage(2);
        var spines = stage.Mounts.Select(mount => new MergeOrderRoleSpine(mount, OrderRoleMaterial())).ToArray();
        try
        {
            yield return spines[0].LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            var asset = spines[0].Graphic.skeletonDataAsset;
            foreach (int frames in new[] { 0, 1, 2, 3, 6 })
            {
                foreach (var spine in spines)
                    spine.Clear();
                yield return null;
                asset.Clear();
                var pending = Array.ConvertAll(spines, spine => spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).Preserve());
                for (int i = 0; i < frames; i++)
                    yield return null;
                spines[0].Clear();
                foreach (var task in pending)
                    yield return task.ToCoroutine();
                yield return null;
                Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, $"第 {frames} 帧清空的不留节点");
                Assert.That(spines[1].Graphic.IsValid, Is.True, $"第 {frames} 帧清空，另一个照常显示");
                Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline + 1), $"第 {frames} 帧清空的不占引用");
            }

            yield return spines[0].LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            Assert.That(spines[0].Graphic.SkeletonData, Is.SameAs(spines[1].Graphic.SkeletonData), "共用一份骨骼数据");
        }
        finally
        {
            foreach (var spine in spines)
                spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
        Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline), "引用回到基线");
    }

    /// <summary>缺资源、骨骼内容损坏、缺待机或缺反馈动作：不生成节点、不占引用，一条错误日志写明上下文、角色 ID、字段和值。</summary>
    [UnityTest]
    public IEnumerator OrderRoleAssetReportsBrokenRoles() => Run(OrderRoleAssetReportsBrokenRolesSteps());

    private static IEnumerator OrderRoleAssetReportsBrokenRolesSteps()
    {
        yield return LoadLogin();
        var production = TbMergeOrderRoleConfig.DataMap[1];
        int baseline = SkeletonDataRefs(production.SkeletonData);
        var stage = OrderRoleStage(1);
        var spine = new MergeOrderRoleSpine(stage.Mounts[0], OrderRoleMaterial());
        SkeletonDataAsset damaged = null;
        TextAsset skeletonFile = null;
        var broken = new[]
        {
            (Role: new MergeOrderRoleConfig { Id = 9, SkeletonData = "ani_role_9_SkeletonData", IdleAnimation = "daiji", FeedbackAnimation = "xiao" },
                Field: "SkeletonData", Value: "ani_role_9_SkeletonData"),
            (Role: new MergeOrderRoleConfig { Id = 901, SkeletonData = production.SkeletonData, IdleAnimation = "idle", FeedbackAnimation = "xiao" },
                Field: "IdleAnimation", Value: "idle"),
            (Role: new MergeOrderRoleConfig { Id = 902, SkeletonData = production.SkeletonData, IdleAnimation = "daiji", FeedbackAnimation = "smile" },
                Field: "FeedbackAnimation", Value: "smile"),
        };
        try
        {
            spine.PlayFeedback();
            Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, "没有角色时不播反馈、不生成节点");
            foreach (var (role, field, value) in broken)
            {
                if (field == "SkeletonData")
                    LogAssert.Expect(LogType.Error, new Regex(Regex.Escape($"[{value}]")));
                LogAssert.Expect(LogType.Error, new Regex(Regex.Escape($"{ORDER_ROLE_CONTEXT}：订单角色 {role.Id} 的 {field}=\"{value}\"")));
                bool loaded = true;
                yield return spine.LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine(result => loaded = result);
                Assert.That(loaded, Is.False, $"角色 {role.Id} 的 {field} 有错时不加载");
                Assert.That(spine.Role, Is.Null);
                Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, $"角色 {role.Id} 不留节点");
                Assert.That(SkeletonDataRefs(production.SkeletonData), Is.EqualTo(baseline), $"角色 {role.Id} 不占引用");
            }

            // 骨骼内容损坏：资源在，读不出骨骼。
            yield return spine.LoadAsync(production, ORDER_ROLE_CONTEXT, default).ToCoroutine();
            damaged = spine.Graphic.skeletonDataAsset;
            skeletonFile = damaged.skeletonJSON;
            spine.Clear();
            yield return null;
            damaged.skeletonJSON = new TextAsset("not a skeleton") { name = skeletonFile.name };
            damaged.Clear();
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(
                $"{ORDER_ROLE_CONTEXT}：订单角色 {production.Id} 的 SkeletonData=\"{production.SkeletonData}\"：资源缺失或骨骼数据无效")));
            bool shown = true;
            yield return spine.LoadAsync(production, ORDER_ROLE_CONTEXT, default).ToCoroutine(result => shown = result);
            Assert.That(shown, Is.False, "骨骼内容损坏时不加载");
            Assert.That(spine.Role, Is.Null);
            Assert.That(stage.Mounts[0].GetComponentsInChildren<SkeletonGraphic>(true), Is.Empty, "骨骼内容损坏时不留节点");
            Assert.That(SkeletonDataRefs(production.SkeletonData), Is.EqualTo(baseline), "骨骼内容损坏时归还引用");
        }
        finally
        {
            if (damaged != null)
            {
                damaged.skeletonJSON = skeletonFile;
                damaged.Clear();
            }
            spine.Clear();
            UnityEngine.Object.Destroy(stage.Root);
        }
    }

    /// <summary>
    /// 按顺序把 <paramref name="roles"/> 串行加载进 <paramref name="spines"/>：每人按配置地址加载出有效骨骼，图集页与贴图对应，
    /// 循环待机，并比 <paramref name="baseline"/> 多持一份骨骼数据引用。
    /// </summary>
    private static IEnumerator LoadOrderRoles(MergeOrderRoleConfig[] roles, MergeOrderRoleSpine[] spines, Dictionary<int, int> baseline)
    {
        for (int i = 0; i < roles.Length; i++)
        {
            var role = roles[i];
            bool loaded = false;
            yield return spines[i].LoadAsync(role, ORDER_ROLE_CONTEXT, default).ToCoroutine(result => loaded = result);
            Assert.That(loaded, Is.True, $"角色 {role.Id} 按 {role.SkeletonData} 加载");
            var graphic = spines[i].Graphic;
            Assert.That(graphic.skeletonDataAsset.name, Is.EqualTo(role.SkeletonData), $"角色 {role.Id} 的骨骼数据");
            Assert.That(graphic.IsValid && graphic.Skeleton != null, Is.True, $"角色 {role.Id} 骨骼有效");
            AssertOrderRolePages(role, graphic.skeletonDataAsset);
            var track = OrderRoleTrack(graphic);
            Assert.That(track.Animation.Name, Is.EqualTo(role.IdleAnimation), $"角色 {role.Id} 加载后待机");
            Assert.That(track.Loop, Is.True, $"角色 {role.Id} 待机循环");
            Assert.That(SkeletonDataRefs(role.SkeletonData), Is.EqualTo(baseline[role.Id] + 1), $"角色 {role.Id} 持有一份引用");
        }
    }

    private sealed class OrderRoleStageNodes
    {
        public GameObject Root;
        public RectTransform[] Mounts;
    }

    /// <summary>
    /// 覆盖整屏的临时画布：按 1220×2656 缩放，每格 300×320 带 RectMask2D 裁剪，4 列排开。挂点在格底中央上方 24，
    /// 角色设计坐标 y ∈ [−14, 286] 落在格内。
    /// </summary>
    private static OrderRoleStageNodes OrderRoleStage(int count)
    {
        const int columns = 4;
        var root = new GameObject("OrderRoleAssetStage", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1220, 2656);
        scaler.matchWidthOrHeight = 0;
        var backdrop = new GameObject("OrderRoleBackdrop", typeof(RectTransform), typeof(Image));
        backdrop.transform.SetParent(root.transform, false);
        var backdropRect = (RectTransform)backdrop.transform;
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.sizeDelta = Vector2.zero;
        backdrop.GetComponent<Image>().color = new Color(0.36f, 0.33f, 0.42f);
        backdrop.GetComponent<Image>().raycastTarget = false;
        int rows = (count + columns - 1) / columns;
        var mounts = new RectTransform[count];
        for (int i = 0; i < count; i++)
        {
            var cell = new GameObject($"OrderRoleCell{i}", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            cell.transform.SetParent(root.transform, false);
            var cellRect = (RectTransform)cell.transform;
            cellRect.sizeDelta = new Vector2(300, 320);
            cellRect.anchoredPosition = new Vector2((i % columns - (columns - 1) / 2f) * 302, ((rows - 1) / 2f - i / columns) * 330);
            cell.GetComponent<Image>().color = new Color(0.97f, 0.93f, 0.85f);
            cell.GetComponent<Image>().raycastTarget = false;
            var mount = new GameObject($"OrderRoleMount{i}", typeof(RectTransform));
            mount.transform.SetParent(cell.transform, false);
            mounts[i] = (RectTransform)mount.transform;
            mounts[i].anchorMin = mounts[i].anchorMax = new Vector2(0.5f, 0);
            mounts[i].anchoredPosition = new Vector2(0, 24);
        }
        return new OrderRoleStageNodes { Root = root, Mounts = mounts };
    }

    private static Material OrderRoleMaterial()
    {
#if UNITY_EDITOR
        var material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(ORDER_ROLE_MATERIAL);
        Assert.That(material, Is.Not.Null, ORDER_ROLE_MATERIAL);
        return material;
#else
        Assert.Ignore("订单角色材质由订单卡模板提供（#315），本组用例只在 Editor 里取包内材质");
        return null;
#endif
    }

    /// <summary>
    /// 一个图集，每页一个材质：页数等于材质数，材质贴图名等于页名，贴图尺寸等于图集页声明的尺寸（未缩小）。
    /// </summary>
    private static void AssertOrderRolePages(MergeOrderRoleConfig role, SkeletonDataAsset asset)
    {
        Assert.That(asset.atlasAssets.Length, Is.EqualTo(1), $"角色 {role.Id} 一个图集");
        var atlas = asset.atlasAssets[0];
        var pages = atlas.GetAtlas().Pages;
        Assert.That(pages.Count, Is.EqualTo(atlas.MaterialCount), $"角色 {role.Id} 页数等于材质数");
        foreach (var page in pages)
        {
            var texture = ((Material)page.rendererObject).mainTexture;
            Assert.That(texture.name, Is.EqualTo(Path.GetFileNameWithoutExtension(page.name)), $"角色 {role.Id} 页 {page.name} 的贴图");
            Assert.That((texture.width, texture.height), Is.EqualTo((page.width, page.height)), $"角色 {role.Id} 页 {page.name} 未缩小");
        }
    }

    private static Spine.AnimationState OrderRoleState(SkeletonGraphic graphic) =>
        ((IAnimationStateComponent)graphic.Animation).AnimationState;

    private static Spine.TrackEntry OrderRoleTrack(SkeletonGraphic graphic) => OrderRoleState(graphic).GetTrack(0);

    /// <summary>
    /// 上一帧各子网格实际用到的贴图名。贴图列表只增不减，有效项数等于本帧子网格材质数。
    /// </summary>
    private static string[] DrawnTextures(SkeletonGraphic graphic) =>
        graphic.TexturesMultipleCanvasRenderers.Items.Take(graphic.MaterialsMultipleCanvasRenderers.Length)
            .Where(texture => texture != null).Select(texture => texture.name).ToArray();

    private static void Record(List<string> log, int id, string kind, Spine.TrackEntry entry, float start)
    {
        string line = $"{kind} {entry.Animation.Name} t={Time.realtimeSinceStartup - start:0.000}s";
        log.Add(line);
        Debug.Log($"[OrderRoleAsset] role {id} {line}");
    }

    /// <summary>资源模块里某地址资源被借出的份数（资源对象池的借出计数），未加载过为 0。</summary>
    private static int SkeletonDataRefs(string location) =>
        DGame.ModuleSystem.GetModule<DGame.IObjectPoolModule>().GetObjectPool(pool => pool.Name == ASSET_POOL).GetAllPoolObjectInfos()
            .Where(info => info.Name == location).Sum(info => info.SpawnCount);
}
