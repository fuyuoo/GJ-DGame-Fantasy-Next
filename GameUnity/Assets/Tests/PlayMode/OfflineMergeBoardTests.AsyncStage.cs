using System;
using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameLogic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>异步整段表现的兜底（#577，<see cref="MergeAsyncStage"/>）；落地、锁定与反馈的规则由 GameClientTests 的 StageCases 覆盖。</summary>
public sealed partial class OfflineMergeBoardTests
{
    /// <summary>
    /// 锁整盘的异步整段表现，过几帧后分别：抛异常（记录一次）、正常返回、切后台被取消。
    /// 三种都没有自己结束整段：期间棋子没落地、点背包打不开；之后整盘解锁、棋子落地、Token 已取消，取消不记录异常。
    /// </summary>
    [UnityTest]
    public IEnumerator AsyncStageEndsItselfOnEveryExit() => Run(OnOrderRulesBoard(AsyncStageEndsItselfSteps));

    private static IEnumerator AsyncStageEndsItselfSteps(IMergeBoardSession session)
    {
        yield return WaitForIdle();
        const string error = "受控的整段表现出错";
        // 未捕获的异常会异步弹出全屏的报错窗口：等它出现再关；中途失败时也关掉、不再抛，免得盖住后面的用例。
        bool abandoned = false;
        try
        {
            yield return EndsItself("抛异常", async _ =>
            {
                await UniTask.DelayFrame(5);
                if (!abandoned)
                    throw new InvalidOperationException(error);
            }, () => LogAssert.Expect(LogType.Exception, new Regex(error)));
            yield return WaitFor(() => Exists("m_textError"), "弹出报错窗口");
        }
        finally
        {
            abandoned = true;
            GameModule.UIModule.CloseWindow<LogUI>();
        }
        yield return null;
        Assert.That(Exists("m_textError"), Is.False, "报错窗口已关闭");
        yield return EndsItself("正常返回", async _ => await UniTask.DelayFrame(5), () => { });
        yield return EndsItself("切后台", run => UniTask.Delay(TimeSpan.FromMinutes(1), cancellationToken: run.Token), () =>
        {
            SimulatePause(true);
            SimulatePause(false);
        });

        IEnumerator EndsItself(string what, Func<IMergeStageRun, UniTask> play, Action exit)
        {
            var board = IntroBoard();
            var stage = new ProbeStage(play);
            int cell = session.State.States.ToList().IndexOf(CellState.Empty);
            int piece = session.Rules.Pieces.Values.Where(item => item.Kind == PieceKind.Product).Min(item => item.Id);
            board.StageSource = _ => stage;
            Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, 0), out var rejection) &&
                rejection == MergeRejection.None, Is.True, $"{what}：放棋子被接受");
            board.StageSource = _ => null;

            Assert.That(board.Idle || stage.Run.Token.IsCancellationRequested, Is.False, $"{what}：整段在播，整盘锁定");
            Assert.That(IconName(cell), Is.Null, $"{what}：棋子还没落地");
            Find("m_btnBag").GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            Assert.That(GameModule.UIModule.GetWindow<MergeBackpackUI>(), Is.Null, $"{what}：锁定时点背包打不开");

            exit();
            yield return WaitFor(() => board.Idle, $"{what}：整盘解锁", 3);
            Assert.That(stage.Run.Token.IsCancellationRequested, Is.True, $"{what}：Token 已取消");
            AssertBoard(session.State);
            // 没有预期的异常日志由测试框架判失败，多等一帧让迟到的也落在本用例里。
            yield return null;
        }
    }

    /// <summary>
    /// 任何锁整盘的整段表现期间，手指滑不动订单栏：锁定前就按着的、锁定后才按的都一样；解锁时还按着的手指再动也不跳，重新按下就能滑。
    /// </summary>
    [UnityTest]
    public IEnumerator BoardLockStopsTheOrderBarFromScrolling() => Run(OnOrderRulesBoard(BoardLockStopsTheOrderBarSteps));

    private static IEnumerator BoardLockStopsTheOrderBarSteps(IMergeBoardSession session)
    {
        int piece = session.Rules.Pieces.Values.Where(item => item.Kind == PieceKind.Product).Min(item => item.Id);
        // 临时奖励仓入口占一格，订单栏才比一屏宽。
        Assert.That(session.TrySubmit(MergeCommand.GmStoreReward(piece), out _), Is.True, "临时奖励仓放一件");
        yield return WaitForIdle();
        yield return WaitFor(() => PlayingAnimations().Length == 0, "订单补位结束");
        var content = (RectTransform)Find("m_rectOrderContent").transform;
        var bar = (RectTransform)Find("m_rectOrderScroll").transform;
        Assert.That(content.rect.width, Is.GreaterThan(bar.rect.width), "订单比一屏多");
        var from = ScreenCenter(bar.gameObject);
        // 每步不大，滑不到尽头，不受回弹影响。
        var step = Vector2.left * (Screen.width * 0.04f);
        float X() => content.anchoredPosition.x;

        // 过了阈值的那次移动只开始拖动，下一次才带着内容走。
        ScreenPointer Drag()
        {
            var pointer = ScreenPointer.Press(from);
            pointer.MoveTo(from + step);
            pointer.MoveTo(from + step * 2);
            return pointer;
        }

        var board = IntroBoard();
        var done = new UniTaskCompletionSource();
        var finger = Drag();
        float scrolled = X();
        Assert.That(scrolled, Is.LessThan(-1f), "平时能滑");
        board.StageSource = _ => new ProbeStage(_ => done.Task);
        Assert.That(session.TrySubmit(MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, piece, 0), out var rejection) &&
            rejection == MergeRejection.None, Is.True, "放棋子被接受");
        board.StageSource = _ => null;
        Assert.That(board.Idle, Is.False, "整盘锁定");

        finger.MoveTo(from + step * 3);
        yield return null;
        Assert.That(X(), Is.EqualTo(scrolled).Within(1e-3f), "锁定前按着的手指滑不动");
        finger.Release();
        finger = Drag();
        yield return null;
        Assert.That(X(), Is.EqualTo(scrolled).Within(1e-3f), "锁定后按下的手指滑不动");

        done.TrySetResult();
        yield return WaitForIdle();
        float unlocked = X();
        finger.MoveTo(from + step * 3);
        yield return null;
        Assert.That(X(), Is.EqualTo(unlocked).Within(1e-3f), "解锁时还按着的手指不会让它跳");
        finger.Release();
        finger = ScreenPointer.Press(from);
        finger.MoveTo(from - step);
        finger.MoveTo(from - step * 2);
        Assert.That(X(), Is.GreaterThan(unlocked + 1f), "解锁后能滑");
        finger.Release();
    }

    private sealed class ProbeStage : MergeAsyncStage
    {
        private readonly Func<IMergeStageRun, UniTask> m_play;

        public ProbeStage(Func<IMergeStageRun, UniTask> play) => m_play = play;

        public IMergeStageRun Run { get; private set; }
        public override bool LocksBoard => true;
        public override bool DelaysDeliverable => false;

        protected override UniTask PlayAsync(IMergeStageRun run)
        {
            Run = run;
            return m_play(run);
        }
    }
}
