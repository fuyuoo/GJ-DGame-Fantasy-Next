using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// GM 离线棋盘。存档目录里每个玩法版本一个槽位（&lt;PlayVersion&gt;.save）：同版重开直接读；本版本没有槽位而目录里有
    /// 其他版本的存档时，原档不动，经确认才为本版本另开进度（#298）。读不出的原件不被覆盖，确认清空只删本版本的槽位。
    /// </summary>
    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private const int TEXT_SAVED = 51000038;
        private const int TEXT_SAVE_FAILED = 51000039;
        private const int TEXT_CLEARED = 51000040;
        private const int TEXT_CLEAR_FAILED = 51000041;
        private const string SLOT_EXTENSION = ".save";
        private readonly string m_directory;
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
        public ESessionFailure Failure => ESessionFailure.None;
        public bool CanSubmit => true;
        public bool SkipBubbleConfirmation { get; set; }
        public bool CanRetry => false;
        public int PendingCount => 0;
        public bool SyncDelayed => false;
        public bool SwitchPaused => false;
        public bool? NeedsReplay => null;
        public bool DroppedPending => false;
        public MergeSavedProgress? SavedProgress => null;

        /// <summary>本玩法版本的槽位文件。</summary>
        public string SlotPath { get; }

        /// <summary>本版本还没有槽位、目录里有其他玩法版本的存档：确认另开之前不写本版本的槽位。</summary>
        public bool AwaitingSeparateSlot { get; private set; }

        /// <param name="saveDirectory">存档目录，默认 persistentDataPath/GM；测试传隔离目录。</param>
        /// <param name="rules">默认用正式配置；测试可传入受控配置。</param>
        public OfflineMergeBoardSession(string saveDirectory = null, MergeRules rules = null)
        {
            Rules = rules ?? MergeBoardTables.Rules;
            m_directory = saveDirectory ?? Path.Combine(Application.persistentDataPath, "GM");
            SlotPath = SlotOf(m_directory, Rules.PlayVersion);
            Reset();
        }

        /// <summary>某个玩法版本在存档目录里的槽位文件。</summary>
        public static string SlotOf(string saveDirectory, string playVersion) => Path.Combine(saveDirectory, playVersion + SLOT_EXTENSION);

        public long LogicalTime => m_clock.Now;

        public IMergeQuery Project() => m_game.Project(LogicalTime);

        public void Retry()
        {
        }

        public void Load()
        {
            try
            {
                AwaitingSeparateSlot = false;
                if (File.Exists(SlotPath))
                {
                    var rows = File.ReadAllLines(SlotPath);
                    if (rows.Length != 3 || rows[0] != Rules.PlayVersion ||
                        !long.TryParse(rows[1], NumberStyles.None, CultureInfo.InvariantCulture, out long sequence) ||
                        sequence >= MergeGame.MaxSequence)
                        throw new InvalidDataException("GM 存档版本或内容无效");
                    SetGame(MergeGame.Restore(Rules, Convert.FromBase64String(rows[2])), sequence);
                }
                else
                {
                    Reset();
                    AwaitingSeparateSlot = Directory.Exists(m_directory) &&
                                           Directory.EnumerateFiles(m_directory, "*" + SLOT_EXTENSION).Any(path => path != SlotPath);
                }
                Notice = AwaitingSeparateSlot ? SeparateSlotPrompt() : null;
                m_unreadable = false;
            }
            // 槽位文件名里的版本对上了，但内容损坏、被截断或写进了别的版本；都是 InvalidDataException 或 FormatException。
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
                                              or InvalidDataException)
            {
                DLogger.Error("GM 离线棋盘读档失败：{0}", error.Message);
                Reset();
                Notice = G.R(PatchTexts.GM_SAVE_UNREADABLE);
                m_unreadable = true;
            }
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
        }

        /// <summary>写到临时文件再替换原档，写入失败时原档不变；读不出的原档不覆盖、等待另开时不写，各自提示。</summary>
        public void Save()
        {
            if (m_unreadable || AwaitingSeparateSlot)
            {
                Notice = m_unreadable ? G.R(PatchTexts.GM_SAVE_UNREADABLE) : SeparateSlotPrompt();
                GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
                return;
            }

            Write(WriteSlot, TEXT_SAVED, TEXT_SAVE_FAILED);
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        /// <summary>界面确认另开后调用：把当前棋盘写成本版本的槽位，其他版本的存档不动。写入失败时仍等待确认。</summary>
        public void OpenSeparateSlot()
        {
            if (AwaitingSeparateSlot && Write(WriteSlot, TEXT_SAVED, TEXT_SAVE_FAILED))
                AwaitingSeparateSlot = false;
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        /// <summary>界面确认后才调用；只删本版本的槽位，删除失败时原档和当前棋盘都不变。</summary>
        /// <returns>是否清空了。</returns>
        public bool Clear()
        {
            bool cleared = Write(() =>
            {
                if (File.Exists(SlotPath))
                    File.Delete(SlotPath);
                Reset();
                m_unreadable = false;
            }, TEXT_CLEARED, TEXT_CLEAR_FAILED);
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardRestored(this);
            return cleared;
        }

        private static string SeparateSlotPrompt() => $"{G.R(PatchTexts.GM_SAVE_OTHER_VERSION)}\n{G.R(PatchTexts.GM_SAVE_CONFIRM_SEPARATE)}";

        private void WriteSlot()
        {
            Directory.CreateDirectory(m_directory);
            string temporary = Path.Combine(m_directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllLines(temporary, new[]
                {
                    Rules.PlayVersion, m_sequence.ToString(CultureInfo.InvariantCulture),
                    Convert.ToBase64String(m_game.SaveState())
                });
                if (File.Exists(SlotPath))
                    File.Replace(temporary, SlotPath, null);
                else
                    File.Move(temporary, SlotPath);
            }
            finally
            {
                File.Delete(temporary);
            }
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
        /// <returns>是否写成功。</returns>
        private bool Write(Action operation, int success, int failure)
        {
            try
            {
                operation();
                Notice = G.R(success);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                DLogger.Error("GM 离线棋盘写存档失败：{0}", error.Message);
                Notice = G.R(failure);
                return false;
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
