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

        private string InfoNote => m_viewLogic.InfoNote(m_partyNote);

        // 指令触发了升级派对时给出整段表现，否则为空。
        private IMergeStage PartyStageOf(MergeCommitted commit) =>
            Array.Exists(commit.Events, item => item.Kind == MergeEventKind.PartyStarted) ? new MergePartyStage(PlayParty) : null;

        /// <summary>
        /// 派对之前的事件（合成、解遮罩、掉落）照常播（见 <see cref="MergePartyPrelude"/>）；从合成起播算起，过了配置的延迟就开派对，
        /// 不等它们播完。画面没在延迟内备好时顺延，声音和画面仍一起从头开始。
        /// </summary>
        private async UniTask PlayParty(IMergeStageRun run)
        {
            try
            {
                float start = Time.time;
                ShowCount(0);
                var config = MergePartyShowConfigMgr.Instance.Config;
                var times = new MergePartyTimes(config.StartDelaySeconds, config.TotalSeconds, config.WaveStartSeconds, config.WaveSeconds,
                    config.SwapDelaySeconds);
                int party = run.Events.TakeWhile(item => item.Kind != MergeEventKind.PartyStarted).Count();
                var upgrades = run.Events.Skip(party + 1).TakeWhile(item => item.Kind == MergeEventKind.PartyPieceUpgraded).ToArray();
                var prelude = new MergePartyPrelude(run, party, cell => m_grid.Cell(cell).StopEffects());
                prelude.Play();
                var rules = m_viewLogic.Session.Rules;
                var result = run.Events[party];
                var scene = new MergePartyScene
                {
                    Plan = new MergePartyPlan(times, rules.Width, rules.InitialBoard.Count / rules.Width, result.Source,
                        Array.ConvertAll(upgrades, item => item.Target)),
                    Icon = PieceIcon(result.Piece), Name = G.R(TbMergePieceConfig.DataMap[result.Piece].NameTextId),
                    Level = rules.Pieces[result.Piece].Level, TargetLevel = rules.Settings.PartyTargetLevel,
                    PieceOf = index => (PieceIcon(upgrades[index].UpgradedFrom), PieceIcon(upgrades[index].Piece),
                        rules.Pieces[upgrades[index].Piece].Level),
                    Lift = index => prelude.Lift(upgrades[index].Target),
                    Land = index => run.Land(party + 1 + index),
                    Counted = ShowCount
                };
                // 合成动画播着时载入并备好画面和声音，派对开始那一帧不再加载；创建后先隐藏，由 Play 显示。
                m_party ??= await CreateWidgetByPathAsync<MergePartyShow>(m_rectDesign, nameof(MergePartyShow), false);
                run.Token.ThrowIfCancellationRequested();
                m_party.Align(m_grid.Cell(0).rectTransform, m_grid.Cell(rules.Width - 1).rectTransform, rules.Width);
                await m_party.Prepare(scene, run.Token);
                float wait = start + times.StartDelay - Time.time;
                if (wait > 0)
                    await UniTask.Delay(TimeSpan.FromSeconds(wait), cancellationToken: run.Token);
                using var music = PauseMusic();
                await m_party.Play(run.Token);
            }
            finally
            {
                ShowPartyNote(null);
            }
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
