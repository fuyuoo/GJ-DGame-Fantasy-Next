using System;
using System.Globalization;
using System.IO;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    public interface IMergeBoardSession
    {
        MergeRules Rules { get; }
        /// <summary>最新的玩法状态（含尚未确认的本地预测）；还没有加载到状态时为空。</summary>
        IMergeQuery State { get; }
        /// <summary>把最新状态结算到当前逻辑时间，供界面显示体力和倒计时；不改变状态。</summary>
        IMergeQuery Project();
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);
    }

    /// <summary>一条已在本地生效的指令。</summary>
    public sealed class MergeCommitted
    {
        public MergeCommand Command { get; }
        /// <summary>按发生顺序排列的事实。</summary>
        public MergeEvent[] Events { get; }
        /// <summary>这条指令生效后的玩法状态，之后不再变化。</summary>
        public IMergeQuery After { get; }

        public MergeCommitted(MergeCommand command, MergeEvent[] events, IMergeQuery after)
        {
            Command = command;
            Events = events;
            After = after;
        }
    }

    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private readonly string m_path;
        private readonly MergeClock m_clock = new();
        private MergeGame m_game;
        // 已生效的指令数；下一条指令的序号是它加 1，和存档一起保存。
        private long m_sequence;

        public MergeRules Rules { get; }
        public IMergeQuery State => m_game.State;
        public string Notice { get; private set; }

        /// <param name="rules">默认用正式配置；测试可传入受控配置。</param>
        public OfflineMergeBoardSession(string savePath = null, MergeRules rules = null)
        {
            m_path = savePath ?? Path.Combine(Application.persistentDataPath, "GM", "merge-board.save");
            Rules = rules ?? MergeBoardTables.Rules;
            Reset();
        }

        public IMergeQuery Project() => m_game.Project(m_clock.Now);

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
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
            {
                Reset();
                Notice = G.R("无法读档，可清空后重新开始");
            }
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
        }

        public void Save()
        {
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
            }, "已保存本地进度", "保存失败");
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        public void Clear()
        {
            Write(() =>
            {
                File.Delete(m_path);
                Reset();
            }, "已清空本地存档", "清空失败");
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
        }

        /// <summary>按表开局，开局时间取本机当前时间。</summary>
        private void Reset() => SetGame(MergeGame.Create(Rules, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), 0);

        private void SetGame(MergeGame game, long sequence)
        {
            m_game = game;
            m_sequence = sequence;
            m_clock.Anchor(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), game.State.LogicalTime);
        }

        private void Write(Action operation, string success, string failure)
        {
            try
            {
                operation();
                Notice = G.R(success);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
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
