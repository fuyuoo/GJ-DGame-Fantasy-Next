using System;
using System.Globalization;
using System.IO;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private const int TEXT_LOAD_FAILED = 51000037;
        private const int TEXT_SAVED = 51000038;
        private const int TEXT_SAVE_FAILED = 51000039;
        private const int TEXT_CLEARED = 51000040;
        private const int TEXT_CLEAR_FAILED = 51000041;
        private readonly string m_path;
        private readonly MergeClock m_clock = new();
        private MergeGame m_game;
        // 已生效的指令数；下一条指令的序号是它加 1，和存档一起保存。
        private long m_sequence;
        // 存档读不出来：原件留着，保存不覆盖它，只有确认清空才删掉。
        private bool m_unreadable;

        public MergeRules Rules { get; }
        public IMergeQuery State => m_game.State;
        public string Notice { get; private set; }
        // 本地会话没有连接和待确认指令：一直可提交，没有可重试的失败，读档和清空后不显示恢复提示。
        public EMergeSessionStatus Status => EMergeSessionStatus.Ready;
        public bool CanSubmit => true;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanRetry => false;
        public int PendingCount => 0;
        public bool? NeedsReplay => null;

        /// <param name="rules">默认用正式配置；测试可传入受控配置。</param>
        public OfflineMergeBoardSession(string savePath = null, MergeRules rules = null)
        {
            m_path = savePath ?? Path.Combine(Application.persistentDataPath, "GM", "merge-board.save");
            Rules = rules ?? MergeBoardTables.Rules;
            Reset();
        }

        public long LogicalTime => m_clock.Now;

        public IMergeQuery Project() => m_game.Project(LogicalTime);

        public void Retry()
        {
        }

        public void Load()
        {
            try
            {
                if (File.Exists(m_path))
                {
                    var rows = File.ReadAllLines(m_path);
                    if (rows.Length != 3 || rows[0] != Rules.PlayVersion ||
                        !long.TryParse(rows[1], NumberStyles.None, CultureInfo.InvariantCulture, out long sequence) ||
                        sequence >= MergeGame.MaxSequence)
                        throw new InvalidDataException("GM 存档版本或内容无效");
                    SetGame(MergeGame.Restore(Rules, Convert.FromBase64String(rows[2])), sequence);
                }
                else
                {
                    Reset();
                }
                Notice = null;
                m_unreadable = false;
            }
            // 存档版本含配置指纹，改表后旧档对不上；版本不符和内容损坏都是 InvalidDataException。
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                                              or InvalidDataException)
            {
                DLogger.Error("GM 离线棋盘读档失败：{0}", error.Message);
                Reset();
                Notice = G.R(TEXT_LOAD_FAILED);
                m_unreadable = true;
            }
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
        }

        /// <summary>写到临时文件再替换原档，写入失败时原档不变；读不出的原档不覆盖，提示先清空。</summary>
        public void Save()
        {
            if (m_unreadable)
            {
                Notice = G.R(TEXT_LOAD_FAILED);
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
                return;
            }

            Write(() =>
            {
                string directory = Path.GetDirectoryName(m_path);
                Directory.CreateDirectory(directory);
                string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllLines(temporary, new[]
                    {
                        Rules.PlayVersion, m_sequence.ToString(CultureInfo.InvariantCulture),
                        Convert.ToBase64String(m_game.SaveState())
                    });
                    if (File.Exists(m_path))
                        File.Replace(temporary, m_path, null);
                    else
                        File.Move(temporary, m_path);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }, TEXT_SAVED, TEXT_SAVE_FAILED);
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        /// <summary>界面确认后才调用；删除失败时原档和当前棋盘都不变。</summary>
        public void Clear()
        {
            Write(() =>
            {
                File.Delete(m_path);
                Reset();
                m_unreadable = false;
            }, TEXT_CLEARED, TEXT_CLEAR_FAILED);
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
        }

        /// <summary>按表开局，开局时间取本机当前时间。</summary>
        private void Reset() => SetGame(MergeGame.Create(Rules, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), 0);

        private void SetGame(MergeGame game, long sequence)
        {
            SkipBubbleConfirmation = false;
            m_game = game;
            m_sequence = sequence;
            m_clock.Anchor(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), game.State.LogicalTime);
        }

        /// <param name="success">成功提示的文本 ID。</param>
        /// <param name="failure">失败提示的文本 ID。</param>
        private void Write(Action operation, int success, int failure)
        {
            try
            {
                operation();
                Notice = G.R(success);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DLogger.Error("GM 离线棋盘写存档失败：{0}", error.Message);
                Notice = G.R(failure);
            }
        }

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            Notice = null;
            if (m_sequence >= MergeGame.MaxSequence)
            {
                rejection = default;
                return false;
            }

            var outcome = m_game.Submit(command, m_sequence + 1, m_clock.Now, allowGm: true);
            rejection = outcome.Rejection;
            if (outcome.Accepted)
            {
                m_sequence++;
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardCommitted(this,
                    new MergeCommitted(command, outcome.Events, m_game.State));
            }
            return true;
        }
    }
}
