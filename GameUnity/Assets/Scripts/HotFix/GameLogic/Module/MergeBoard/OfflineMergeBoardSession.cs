using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DGame;
using DGame.SharedGameplay;
using UnityEngine;

namespace GameLogic
{
    public interface IMergeBoardSession
    {
        IMergeBoardQuery Board { get; }
        bool TrySubmit(MergeCommand command, out MergeRejection rejection);
    }

    internal sealed class OfflineMergeBoardSession : IMergeBoardSession
    {
        private readonly MergeSample m_sample = MergeBoardTables.Sample;
        private readonly string m_path;
        private MergeGame m_game;
        private long m_nextTick;

        public IMergeBoardQuery Board => m_game.Board;
        public string Notice { get; private set; }

        public OfflineMergeBoardSession(string savePath = null)
        {
            m_path = savePath ?? Path.Combine(Application.persistentDataPath, "GM", "merge-board.save");
            SetBoard(m_sample.CreateGame(), m_sample.FirstLogicalTick);
        }

        public void Load()
        {
            try
            {
                if (File.Exists(m_path))
                {
                    var rows = File.ReadAllLines(m_path);
                    if (rows.Length != m_sample.InitialCells.Count + 2 || rows[0] != m_sample.PlayVersion ||
                        !long.TryParse(rows[1], NumberStyles.None, CultureInfo.InvariantCulture, out long tick) ||
                        tick < m_sample.FirstLogicalTick)
                        throw new InvalidDataException("GM 存档版本或内容无效");
                    var cells = rows.Skip(2).Select(value => (MergeItem)int.Parse(value,
                        NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
                    SetBoard(new MergeGame(m_sample.Configuration, m_sample.Width, m_sample.Height, cells, m_sample.Seed), tick);
                }
                else
                {
                    SetBoard(m_sample.CreateGame(), m_sample.FirstLogicalTick);
                }
                Notice = null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or FormatException or OverflowException or ArgumentException)
            {
                SetBoard(m_sample.CreateGame(), m_sample.FirstLogicalTick);
                Notice = G.R("无法读档，可清空后重新开始");
            }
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
                    File.WriteAllLines(temporary, new[] { m_sample.PlayVersion, m_nextTick.ToString(CultureInfo.InvariantCulture) }
                        .Concat(Board.Cells.Select(cell => ((int)cell).ToString(CultureInfo.InvariantCulture))));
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
        }

        public void Clear()
        {
            Write(() =>
            {
                File.Delete(m_path);
                SetBoard(m_sample.CreateGame(), m_sample.FirstLogicalTick);
            }, "已清空本地存档", "清空失败");
        }

        private void SetBoard(MergeGame game, long nextTick)
        {
            if (m_game != null)
                m_game.ItemMerged -= OnItemMerged;
            m_game = game;
            m_game.ItemMerged += OnItemMerged;
            m_nextTick = nextTick;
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
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardChanged(this);
        }

        private void OnItemMerged(MergeCompleted change) =>
            GameEvent.Get<IMergeBoardEvent>().OnMergeBoardItemMerged(this, change);

        public bool TrySubmit(MergeCommand command, out MergeRejection rejection)
        {
            Notice = null;
            if (m_nextTick == long.MaxValue)
            {
                rejection = default;
                return false;
            }
            rejection = m_game.Submit(command, m_nextTick++);
            return true;
        }
    }
}
