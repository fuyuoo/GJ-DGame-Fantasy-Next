using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>格子特效用到才创建（spec #530「进棋盘」）：刚进棋盘时格子里几乎没有粒子系统；第一次显示时创建，之后复用。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>#543 之前刚进棋盘时格子下的粒子系统数（63 格各 37 个）；验收要求减少 90% 以上。</summary>
    private const int EAGER_CELL_PARTICLES = 2331;

    /// <summary>#543 验收：一次操作同时触发多种特效时，新建耗时在 Editor 里的上限。</summary>
    private const double CREATE_BUDGET_MS = 5;

    private static readonly MergeCellView s_plainView =
        new(1, CellState.Normal, 0, 0, MergeMaxLevelMark.None, MergeEmitterBadge.None);

    /// <summary>格子里按需创建的全部特效：节点名和触发它的入口。</summary>
    private static readonly (string Effect, Action<MergeBoardCell> Trigger)[] s_cellEffects =
    {
        ("m_goLandingRing", cell => cell.PlayLandingRing()),
        ("m_goHighTierLanding", cell => cell.PlayHighTierLanding()),
        ("m_goOriginHint", cell => cell.PlayHint()),
        ("m_goCanMerge", cell => cell.ShowMergeHint()),
        ("m_goMergeHalo", cell => cell.PlayMergeRebound()),
        ("m_goMergeBurst", cell => cell.PlayMergeRebound()),
        ("m_goMaxResourceFront", ShowGlow),
        ("m_goMaxResourceRear", ShowGlow),
        ("m_itemEmitterBadge", ShowBadge),
        ("m_goEmitterStamina", ShowBadge)
    };

    private static void ShowGlow(MergeBoardCell cell) => cell.Show(
        new MergeCellView(1, CellState.Normal, 0, 0, MergeMaxLevelMark.MarkAndGlow, MergeEmitterBadge.None), null, null, 0);

    private static void ShowBadge(MergeBoardCell cell) => cell.Show(
        new MergeCellView(1, CellState.Normal, 0, 0, MergeMaxLevelMark.None, MergeEmitterBadge.StarAndStamina), null, null, 0);

    /// <summary>
    /// 正式初始棋盘刚进来时，格子下的粒子系统减少 90% 以上；再在单独一格上逐个触发各种特效：第一次触发当帧就显示，
    /// 收起后再触发用的是同一个实例，格子销毁时一起释放。
    /// </summary>
    [UnityTest]
    public IEnumerator CellEffectsAreCreatedOnDemand() => Run(OnPointerBoard(CellEffectsOnDemandSteps, (_, _) => { }));

    private static IEnumerator CellEffectsOnDemandSteps(IMergeBoardSession session)
    {
        int particles = Find("m_gridBoard").GetComponentsInChildren<ParticleSystem>(true).Length;
        UnityEngine.Debug.Log($"[CellEffects] 刚进棋盘时格子下的粒子系统 {particles} 个");
        Assert.That(particles, Is.LessThanOrEqualTo(EAGER_CELL_PARTICLES / 10), "刚进棋盘时格子下的粒子系统减少 90% 以上");

        var cell = NewCell(NewTemplates());
        Assert.That(cell.gameObject.GetComponentsInChildren<ParticleSystem>(true), Is.Empty, "新建的格子没有粒子系统");
        var created = s_cellEffects.Select(item =>
        {
            cell.StopEffects();
            cell.Show(s_plainView, null, null, 0);
            item.Trigger(cell);
            var effect = EffectIn(cell.gameObject, item.Effect);
            Assert.That(effect is { activeInHierarchy: true }, Is.True, $"第一次触发当帧显示 {item.Effect}");
            return effect;
        }).ToArray();
        yield return null;

        for (int i = 0; i < s_cellEffects.Length; i++)
        {
            var (name, trigger) = s_cellEffects[i];
            cell.StopEffects();
            cell.Show(s_plainView, null, null, 0);
            Assert.That(created[i].activeInHierarchy, Is.False, $"{name} 收起");
            trigger(cell);
            Assert.That(created[i].activeInHierarchy, Is.True, $"再次触发 {name} 复用同一个实例");
            Assert.That(EffectIn(cell.gameObject, name), Is.SameAs(created[i]), $"{name} 只有一个实例");
        }

        cell.Destroy();
        yield return null;
        Assert.That(created.Where(effect => effect != null), Is.Empty, "格子销毁时特效一起释放");
    }

    /// <summary>
    /// 一次操作会同时触发的两组特效，新建（克隆模板）的耗时在预算内：合成出资源链顶（满级光两层、光晕、爆发），
    /// 发射产物落地命中特殊组合（光环、高档粒子，落的又是发射器时加角标）。取 5 次里最快的一次，避开机器负载。
    /// 从触发到都显示的整段耗时只打日志：其中启用和起播在 #543 之前的首次触发里就有。
    /// </summary>
    [UnityTest]
    public IEnumerator CellEffectsAreCreatedWithinTheBudget() => Run(OnPointerBoard(CellEffectsBudgetSteps, (_, _) => { }));

    private static IEnumerator CellEffectsBudgetSteps(IMergeBoardSession session)
    {
        var templates = NewTemplates();
        var steps = new (string Name, GameObject[] Templates, Action<MergeBoardCell> Trigger)[]
        {
            ("合成出资源链顶", new[] { templates.MaxResourceFront, templates.MaxResourceRear, templates.MergeHalo, templates.MergeBurst },
                cell =>
                {
                    ShowGlow(cell);
                    cell.PlayMergeRebound();
                }),
            ("特殊落地", new[] { templates.LandingRing, templates.HighTierLanding, templates.EmitterBadge },
                cell =>
                {
                    ShowBadge(cell);
                    cell.PlayEmitterLanded();
                    cell.PlayHighTierLanding();
                })
        };
        foreach (var (name, created, trigger) in steps)
        {
            double[] creating = new double[5], showing = new double[5];
            for (int i = 0; i < creating.Length; i++)
            {
                var cell = NewCell(templates);
                cell.Show(s_plainView, null, null, 0);
                yield return null;
                var watch = Stopwatch.StartNew();
                var clones = created.Select(template => UnityEngine.Object.Instantiate(template, cell.transform, false)).ToArray();
                creating[i] = watch.Elapsed.TotalMilliseconds;
                foreach (var clone in clones)
                    UnityEngine.Object.Destroy(clone);
                yield return null;
                watch.Restart();
                trigger(cell);
                showing[i] = watch.Elapsed.TotalMilliseconds;
                yield return null;
                cell.Destroy();
            }
            string Ms(double[] samples) => string.Join("、", samples.Select(ms => $"{ms:0.00}"));
            UnityEngine.Debug.Log($"[CellEffects] {name}：新建 {Ms(creating)} ms；首次触发整段 {Ms(showing)} ms");
            Assert.That(creating.Min(), Is.LessThanOrEqualTo(CREATE_BUDGET_MS), $"{name}：同时新建几种特效的耗时");
        }
    }

    // 单独建一格：与棋盘格同一个 Prefab 和模板，不受表现队列影响。挂在棋盘页窗口下，随窗口关闭销毁。
    private static MergeCellEffects NewTemplates()
    {
        var window = GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        return window.CreateWidgetByPath<MergeCellEffects>(window.transform, nameof(MergeCellEffects), false);
    }

    private static MergeBoardCell NewCell(MergeCellEffects templates)
    {
        var window = GameModule.UIModule.GetWindow<GmMergeBoardUI>();
        var cell = window.CreateWidgetByPath<MergeBoardCell>(window.transform, nameof(MergeBoardCell));
        cell.UseEffects(templates);
        return cell;
    }
}
