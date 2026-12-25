using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    // 领取应援礼盒的整段表现：把事件换成画面部件（MergeAssistGiftShow）要的排期、位置和回调，信息栏写礼盒名称。
    public partial class MergeBoardUI
    {
        private const int TEXT_ASSIST = 51000820;
        private const int TEXT_GIFT_STORED = 51000836;

        private MergeAssistGiftShow m_giftShow;
        // 画面部件的载入与准备，还没开始或上次失败时为空。
        private UniTaskCompletionSource m_giftReady;
        // 正在播的这一次，没有时为空。
        private IMergeStageRun m_giftRun;
        // 发奖期间信息栏的短句，没有时为空。
        private string m_giftNote;
        // 从临时奖励仓取出时仓的位置（世界坐标），按落点格；同一格落地前不会再有第二件飞来。
        private readonly Dictionary<int, Vector3> m_takeOrigins = new();

        /// <summary>发奖画面，也画从临时奖励仓取出的棋子；第一次待领、仓里第一次有棋子之前为空。</summary>
        internal MergeAssistGiftShow AssistGift => m_giftShow;

        private IMergeStage AssistStageOf(MergeCommitted commit) =>
            commit.Command.Kind == MergeCommandType.ClaimAssistBox ? new MergeAssistGiftStage(PlayGifts) : null;

        /// <summary>备好发奖画面。待领时提前调用，领取那一帧不再载入；只载入一次，失败后下次重来。</summary>
        private UniTask PrepareGiftShow()
        {
            if (m_giftReady == null)
            {
                m_giftReady = new UniTaskCompletionSource();
                LoadGiftShow(m_giftReady).Forget();
            }
            return m_giftReady.Task;
        }

        private async UniTaskVoid LoadGiftShow(UniTaskCompletionSource ready)
        {
            try
            {
                m_giftShow ??= await CreateWidgetByPathAsync<MergeAssistGiftShow>(m_rectDesign, nameof(MergeAssistGiftShow), false);
                // 创建期间棋盘页关掉时也返回空，那不算失败。
                if (IsDestroyed)
                {
                    ready.TrySetCanceled();
                    return;
                }
                if (m_giftShow == null)
                    throw new InvalidOperationException($"{nameof(MergeAssistGiftShow)} 载入失败");
                m_giftShow.ShowsTakes(m_viewLogic.DepotTakes, m_grid.Cell, cell => m_takeOrigins[cell],
                    piece => m_icons.Get(MergeIcons.Piece(piece)));
                await m_giftShow.Prepare(gameObject.GetCancellationTokenOnDestroy());
                MergeAssistGiftShow.Warm(m_textGuideNote, G.R(TEXT_ASSIST));
                ready.TrySetResult();
            }
            catch (OperationCanceledException)
            {
                ready.TrySetCanceled();
            }
            catch (Exception error)
            {
                m_giftReady = null;
                ready.TrySetException(error);
            }
        }

        /// <summary>
        /// 从临时奖励仓取出的一件飞到棋盘，落地时结束；落地效果接着播，不占表现队列。时刻由界面逻辑的 <see cref="MergeDepotTakes"/> 推进，
        /// 画面在仓里有棋子时就开始载入，还没好时先不画，好了从当时的进度接上。
        /// </summary>
        private async UniTask TakeFromDepot(MergeEvent item, CancellationToken token)
        {
            var landed = new UniTaskCompletionSource();
            using var stop = token.Register(() => landed.TrySetResult());
            m_viewLogic.TakeFromDepot(item, m_assist.TakeTimes, tool =>
            {
                // 棋子在这一次调用里显示出来，之后才放大。
                landed.TrySetResult();
                m_giftShow?.TakeLanded(item.Target, tool);
            });
            m_giftShow?.TakeLaunched();
            await landed.Task;
        }

        // 从临时奖励仓取出：记下这一刻仓的位置，再让订单栏回到最前。之后订单栏滑动、重新排位都不影响起飞点。指令提交时调用，此时订单栏还没有重新显示。
        private void MarkTakeOrigin(MergeCommitted commit)
        {
            if (commit.Command.Kind != MergeCommandType.ClaimReward)
                return;
            foreach (var item in commit.Events)
            {
                if (item.Kind == MergeEventKind.RewardClaimed)
                    m_takeOrigins[item.Target] = m_orderBar.Depot.position;
            }
            // 起飞点记下之后，订单栏回到最前，接着取时仓就在眼前（策划版 claimDepot）。
            m_orderBar.ReturnToFront();
        }

        private void ShowTakes()
        {
            if (m_giftShow is not { Prepared: true })
                return;
            if (m_viewLogic.DepotTakes.Active)
                AlignGiftShow();
            m_giftShow.DrawTakesFrame();
        }

        private void AlignGiftShow() =>
            m_giftShow.Align(m_grid.Cell(0).rectTransform, m_grid.Cell(Rules.Width - 1).rectTransform, Rules.Width);

        private async UniTask PlayGifts(IMergeStageRun run)
        {
            // 跳到终态时当场收起画面，不等下一帧。
            using var stop = run.Token.Register(() => EndGifts(run));
            int stored;
            try
            {
                m_giftRun = run;
                m_giftNote = G.R(TEXT_ASSIST);
                ShowInfoBar(m_viewData);
                m_assist.Cover(MergeAssistCover.All);
                await PrepareGiftShow().AttachExternalCancellation(run.Token);
                var rules = m_viewLogic.Session.Rules;
                AlignGiftShow();
                m_orderBar.SlideTo(new MergeGuideTarget(MergeGuideTargetKind.ProgressCard), m_giftShow.RailSeconds, Ease.OutCubic);
                var scene = new MergeAssistGiftScene
                {
                    Plan = new MergeAssistGiftPlan(m_giftShow.Times(TbMergeAssistConfig.Instance.Data), rules, run.Events,
                        m_giftShow.ToStage(m_assist.Gift.position).y,
                        cell => m_giftShow.ToStage(cell >= 0 ? m_grid.Cell(cell).RestPosition : m_orderBar.Depot.position).y),
                    Home = m_assist.Gift, Depot = m_orderBar.Depot, Cell = m_grid.Cell,
                    PieceIcon = piece => m_icons.Get(MergeIcons.Piece(piece)), OrderStar = m_orderBar.AssistStarAt,
                    Docked = () => m_assist.Cover(MergeAssistCover.Gift), Land = index => run.Land(index),
                    Cheers = MergeAssist.NeedsMissing(rules, m_viewLogic.Session.State)
                };
                stored = scene.Plan.Stored;
                await m_giftShow.Play(scene, run.Token);
            }
            finally
            {
                EndGifts(run);
            }
            if (stored > 0)
                GameModule.UIModule.ShowTipsUI(G.R(TEXT_GIFT_STORED, stored));
        }

        // 只收自己这一次的：被中断的那次晚一帧才退出，不能动已经开始的下一次。
        private void EndGifts(IMergeStageRun run)
        {
            if (m_giftRun != run)
                return;
            m_giftRun = null;
            m_giftNote = null;
            m_giftShow?.End();
            if (IsDestroyed)
                return;
            m_assist.Cover(MergeAssistCover.None);
            ShowInfoBar(m_viewData);
        }

        /// <summary>发奖的整段表现：锁住整盘；逐件落地时订单跟着更新，不推迟。</summary>
        private sealed class MergeAssistGiftStage : MergeAsyncStage
        {
            private readonly Func<IMergeStageRun, UniTask> m_play;

            public MergeAssistGiftStage(Func<IMergeStageRun, UniTask> play) => m_play = play;

            public override bool LocksBoard => true;
            public override bool DelaysDeliverable => false;

            protected override UniTask PlayAsync(IMergeStageRun run) => m_play(run);
        }
    }
}
