using System;
using System.Collections.Generic;
using System.Threading;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>
    /// 整段表现：一条指令的全部事件由它决定何时起播、何时落地（可以重叠、按间隔、按轮次），队列不再按事件顺序逐条播放。
    /// 界面在 <see cref="IMergeBoardView.StageOf"/> 里给出；涉及的格子照旧锁定，有更早的同格任务时等它播完才开始。
    /// 界面的整段表现从 <c>MergeAsyncStage</c> 派生，只写异步方法，结束与出错都由它兜底；直接实现本接口的只有不引用 UniTask 的测试。
    /// </summary>
    internal interface IMergeStage
    {
        /// <summary>
        /// 从指令提交到整段结束锁住整盘：棋盘、订单、背包、商城和体力入口都不可操作，合成吸引、自动补位和商城结算暂停。
        /// 与换天的模态是两件事，进度卡显示不变，点击无效。
        /// </summary>
        bool LocksBoard { get; }

        /// <summary>
        /// 从指令提交到整段结束，订单卡停在提交前的样子（已有数量、绿勾、可交付与排序），
        /// 结束时才按最新状态显示，刚变为可交付的反馈这时播一次；被跳到终态时不补播。
        /// 途中可以用 <see cref="IMergeStageRun.ReleaseOrder"/> 逐件放行某张订单。
        /// </summary>
        bool DelaysDeliverable { get; }

        /// <summary>
        /// 开始播放，立即返回；播完或返回之后出错都以 <see cref="IMergeStageRun.Complete"/> 结束（<c>MergeAsyncStage</c> 自动调用），
        /// 返回前抛出的异常由队列结束整段。
        /// </summary>
        void Play(IMergeStageRun run);
    }

    /// <summary>
    /// 队列交给 <see cref="IMergeStage"/> 的一次播放。整段结束或跳到终态之后，全部调用都被忽略。
    /// 落地时，后面没有未落地事件再涉及的格子显示指令生效后的样子；还有的格子显示 <c>board</c> 里给的中间内容，没给就保持不变，
    /// 所以不会提前露出最终结果。<c>board</c> 里其余的格子不采用。
    /// </summary>
    internal interface IMergeStageRun
    {
        MergeCommand Command { get; }

        /// <summary>这条指令的全部事件，下面的 <c>index</c> 是它的下标。</summary>
        IReadOnlyList<MergeEvent> Events { get; }

        /// <summary>整段结束（含出错、跳到终态）时取消，用来停掉自己的补间、声音和遮罩。</summary>
        CancellationToken Token { get; }

        /// <summary>
        /// 按平时的表现播放一条事件（同 <see cref="IMergeBoardView.Play"/>，含反馈与落地），立即返回；
        /// 播完调用 <paramref name="done"/>，它可以在本方法返回前同步调用。这条表现出错时整段直接结束。
        /// </summary>
        void Play(int index, Action done = null, params MergeStageCell[] board);

        /// <summary>一条事件落地，收益与入仓同时兑现；已经落地的忽略。</summary>
        void Land(int index, params MergeStageCell[] board);

        /// <summary>只改中间棋盘，不落地。</summary>
        void Show(params MergeStageCell[] board);

        /// <summary>
        /// 放行一件：推迟可交付反馈（<see cref="IMergeStage.DelaysDeliverable"/>）期间，只让订单 <paramref name="orderId"/> 的卡
        /// 给棋子 <paramref name="piece"/> 的已有数量加 1，不超过最新逻辑状态里的数量；凑齐且这条指令补给它的各件都放行后，
        /// 当场亮绿勾、可交付，“刚变为可交付”的反馈播一次，结束时不再播。别的订单和排序仍到结束才更新，不影响棋子落地。
        /// 这条指令有补给它的蝴蝶补件时，每件只认一次；多余的放行、不在订单栏里的订单、没有推迟反馈的整段表现都忽略。
        /// </summary>
        void ReleaseOrder(int orderId, int piece);

        /// <summary>整段结束：没落地的事件直接落地，解除锁定。</summary>
        void Complete();
    }

    /// <summary>中间棋盘上一格的内容。</summary>
    internal readonly struct MergeStageCell
    {
        public readonly int Cell;
        public readonly int Piece;
        public readonly CellState State;

        public MergeStageCell(int cell, int piece, CellState state = CellState.Normal)
        {
            Cell = cell;
            Piece = piece;
            State = state;
        }

        public static MergeStageCell Empty(int cell) => new(cell, 0, CellState.Empty);
    }
}
