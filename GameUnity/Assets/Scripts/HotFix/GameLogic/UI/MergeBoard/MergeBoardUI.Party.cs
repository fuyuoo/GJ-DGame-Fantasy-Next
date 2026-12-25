using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    // 升级派对的接线：把事件换成画面部件（MergePartyShow）要的排期、图标和回调，件数写进信息栏。
    public partial class MergeBoardUI
    {
        private const int TEXT_PARTY = 51000850;

        // 画面部件，第一次开派对时才创建。
        private MergePartyShow m_party;
        // 派对期间信息栏的短句，没有时为空。
        private string m_partyNote;

        /// <summary>派对画面；还没有开过派对时为空。</summary>
        internal MergePartyShow Party => m_party;

        /// <summary>信息栏的短句：派对的件数优先于引导。</summary>
        private string InfoNote => m_partyNote ?? m_viewLogic.GuideNote;

        /// <summary>指令触发了升级派对时给出整段表现，否则为空。给 <see cref="StageSource"/> 用。</summary>
        internal IMergeStage PartyStageOf(MergeCommitted commit) =>
            Array.Exists(commit.Events, item => item.Kind == MergeEventKind.PartyStarted) ? new MergePartyStage(PlayParty) : null;

        /// <summary>
        /// 派对之前的事件（合成、解遮罩、掉落）按先后照常播；从合成起播算起，过了配置的延迟就开派对，不等它们播完。
        /// </summary>
        private async UniTask PlayParty(IMergeStageRun run)
        {
            float start = Time.time;
            var config = MergePartyShowConfigMgr.Instance.Config;
            var times = new MergePartyTimes(config.StartDelaySeconds, config.TotalSeconds, config.WaveStartSeconds, config.WaveSeconds,
                config.SwapDelaySeconds);
            int party = run.Events.TakeWhile(item => item.Kind != MergeEventKind.PartyStarted).Count();
            var upgrades = run.Events.Skip(party + 1).TakeWhile(item => item.Kind == MergeEventKind.PartyPieceUpgraded).ToArray();
            ShowCount(0);
            PlayBefore(run, 0, party, upgrades);
            var rules = m_viewLogic.Session.Rules;
            var result = run.Events[party];
            var scene = new MergePartyScene
            {
                Plan = new MergePartyPlan(times, rules.Width, rules.InitialBoard.Count / rules.Width, result.Source,
                    upgrades.Select(item => new MergePartyItem(item.Target, item.UpgradedFrom, item.Piece)).ToArray()),
                Icon = PieceIcon(result.Piece), Name = G.R(TbMergePieceConfig.DataMap[result.Piece].NameTextId),
                Level = rules.Pieces[result.Piece].Level, TargetLevel = rules.Settings.PartyTargetLevel,
                PieceOf = index => (PieceIcon(upgrades[index].UpgradedFrom), PieceIcon(upgrades[index].Piece),
                    rules.Pieces[upgrades[index].Piece].Level),
                Lift = index => run.Show(MergeStageCell.Empty(upgrades[index].Target)),
                Land = index => run.Land(party + 1 + index),
                Counted = ShowCount
            };
            try
            {
                // 合成动画播着时异步载入画面，派对开始那一帧不再加载；创建后先隐藏，由 Play 显示。
                m_party ??= await CreateWidgetByPathAsync<MergePartyShow>(m_rectDesign, nameof(MergePartyShow), false);
                run.Token.ThrowIfCancellationRequested();
                m_party.Align(m_grid.Cell(0).rectTransform, m_grid.Cell(rules.Width - 1).rectTransform, rules.Width);
                foreach (var item in upgrades)
                    PieceIcon(item.Piece);
                float wait = start + times.StartDelay - Time.time;
                if (wait > 0)
                    await UniTask.Delay(TimeSpan.FromSeconds(wait), cancellationToken: run.Token);
                await m_party.Play(scene, Mathf.Max(0, Time.time - start - times.StartDelay), run.Token);
            }
            finally
            {
                ShowPartyNote(null);
            }
        }

        // 逐条播，前一条播完再播下一条。落地后还要升级的格子先显示升级前的棋子。
        private static void PlayBefore(IMergeStageRun run, int index, int end, MergeEvent[] upgrades)
        {
            if (index >= end)
                return;
            var cells = MergePresentationQueue.ChangedCells(run.Events[index]);
            run.Play(index, () => PlayBefore(run, index + 1, end, upgrades), upgrades.Where(item => cells.Contains(item.Target))
                .Select(item => new MergeStageCell(item.Target, item.UpgradedFrom)).ToArray());
        }

        private Sprite PieceIcon(int pieceId) => m_icons.Get(MergeIcons.Piece(pieceId));

        private void ShowCount(int count) => ShowPartyNote(G.R(TEXT_PARTY, count));

        private void ShowPartyNote(string note)
        {
            m_partyNote = note;
            if (!IsDestroyed && m_viewData != null)
                ShowInfoBar(m_viewData);
        }

        /// <summary>升级派对的整段表现：锁住整盘，可交付反馈等派对结束。</summary>
        private sealed class MergePartyStage : MergeAsyncStage
        {
            private readonly Func<IMergeStageRun, UniTask> m_play;

            public MergePartyStage(Func<IMergeStageRun, UniTask> play) => m_play = play;

            public override bool LocksBoard => true;
            public override bool DelaysDeliverable => true;

            protected override UniTask PlayAsync(IMergeStageRun run) => m_play(run);
        }
    }
}
