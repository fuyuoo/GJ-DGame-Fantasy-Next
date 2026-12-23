using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DGame.SharedGameplay;

namespace GameLogic
{
    /// <summary>读到的本机文件。</summary>
    internal readonly struct MergeSavedBacklog
    {
        /// <summary>玩法版本不同或文件损坏时为空。</summary>
        public MergeBacklog Backlog { get; }
        /// <summary>文件里的步数，连步数都读不出时为空。</summary>
        public int? Steps { get; }

        public MergeSavedBacklog(MergeBacklog backlog, int? steps)
        {
            Backlog = backlog;
            Steps = steps;
        }
    }

    /// <summary>
    /// 一个账号在一个区服没同步完的操作，存在本机一个文件里；没有积压时没有文件。只是玩家的操作请求，服务器照常逐条校验。
    /// 不含口令、授权、分支号和明文账号名。只依赖共享核心；什么时候写、在哪个线程写归会话，要不要写、写哪一份归这里。
    /// 除 <see cref="TakeWrite"/> 取出的那次写之外，都在主线程调用。
    /// </summary>
    internal sealed class MergeBacklogStore
    {
        // 文件格式变了就换一个值，旧文件按损坏处理。
        private const int FORMAT = 0x31424744;
        private const int HASH_BYTES = 32;
        private const int READ_ATTEMPTS = 5;
        private readonly string m_path;
        // 积压变过还没取出来写；取出过的最大版本；文件可能存在。
        private bool m_unsaved;
        private long m_takenVersion;
        private bool m_hasFile;
        // 登录时文件读不出：在玩家有新操作之前不删也不覆盖。
        private bool m_unreadable;
        private readonly object m_lock = new();
        // 已写完的最大版本，由 m_lock 保护。
        private long m_savedVersion;

        public MergeBacklogStore(string path)
        {
            m_path = path;
        }

        public static string PathOf(string root, string environment, string account, int server) =>
            Path.Combine(DirectoryOf(root), $"{AccountKey(environment, account)}-{server}.save");

        /// <summary>删掉这个账号在各区服的文件。</summary>
        public static void DeleteAccount(string root, string environment, string account)
        {
            if (!Directory.Exists(DirectoryOf(root)))
                return;
            foreach (string path in Directory.GetFiles(DirectoryOf(root), AccountKey(environment, account) + "-*"))
                File.Delete(path);
        }

        /// <summary>积压变了：提交、确认、核对或丢弃之后立即调用。</summary>
        public void MarkChanged(MergeConfirmationLedger ledger)
        {
            m_unsaved = true;
            // 读不出的文件只在登录时出现，那时没有积压：有了就是玩家的新操作，旧文件从此可以覆盖或删掉。
            if (m_unreadable && ledger.PendingCount > 0)
            {
                m_unreadable = false;
                m_hasFile = true;
            }
        }

        /// <summary>
        /// 取出现在的积压，返回把它写到本机的动作；没变过、或没有积压也没有文件时为空。返回的动作可以在任意线程执行，
        /// 写不进时抛出且不自动重试，到下次变化或 <see cref="SaveNow"/> 再写。
        /// </summary>
        public Action TakeWrite(MergeConfirmationLedger ledger)
        {
            if (!m_unsaved)
                return null;

            m_unsaved = false;
            var backlog = ledger.Backlog;
            if (backlog == null && !m_hasFile)
                return null;

            m_hasFile = backlog != null;
            long version = ++m_takenVersion;
            return () => Save(version, backlog);
        }

        /// <summary>当场写完最新的积压。取出过的还没写完或写失败时也重写一遍，后台那份随后因版本旧而作废。</summary>
        public void SaveNow(MergeConfirmationLedger ledger)
        {
            bool unfinished;
            lock (m_lock)
                unfinished = m_savedVersion < m_takenVersion;
            if (unfinished)
                m_unsaved = m_hasFile = true;
            TakeWrite(ledger)?.Invoke();
        }

        /// <summary>
        /// 写到临时文件再替换，写入失败时原文件不变；<paramref name="backlog"/> 为空时删除文件。
        /// 比已写完的更旧的 <paramref name="version"/> 不写。
        /// </summary>
        private void Save(long version, MergeBacklog backlog)
        {
            lock (m_lock)
            {
                if (version <= m_savedVersion)
                    return;

                if (backlog == null)
                    File.Delete(m_path);
                else
                    Replace(Encode(backlog));
                m_savedVersion = version;
            }
        }

        /// <summary>
        /// 登录时读文件；一时读不出（被占用、没有权限）时用 <paramref name="wait"/> 等一会再读，最后一次仍读不出就抛出，
        /// 文件在玩家有新操作之前不动。
        /// </summary>
        /// <returns>没有文件时为空。</returns>
        public async Task<MergeSavedBacklog?> ReadAsync(MergeRules rules, Func<Task> wait)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    var saved = Read(rules);
                    m_hasFile = saved != null;
                    return saved;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    if (attempt == READ_ATTEMPTS)
                    {
                        m_unreadable = true;
                        throw;
                    }
                }
                await wait();
            }
        }

        /// <returns>没有文件时为空。</returns>
        public MergeSavedBacklog? Read(MergeRules rules) => File.Exists(m_path) ? Decode(File.ReadAllBytes(m_path), rules) : null;

        private void Replace(byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(m_path));
            string temporary = m_path + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create))
            {
                file.Write(data, 0, data.Length);
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(m_path))
                File.Replace(temporary, m_path, null);
            else
                File.Move(temporary, m_path);
        }

        // 步数单独一段、单独校验：后面的内容截断或损坏时仍能告诉玩家要重做几步。
        private static byte[] Encode(MergeBacklog backlog) => Bytes(file =>
        {
            WriteSection(file, header =>
            {
                header.Write(FORMAT);
                header.Write(backlog.Confirmed.PlayVersion);
                header.Write(backlog.Pending.Length);
            });
            WriteSection(file, body =>
            {
                body.Write(backlog.Sequence);
                body.Write(backlog.Digest);
                WriteBytes(body, backlog.Confirmed.SaveState());
                foreach (var (_, time, command) in backlog.Pending)
                {
                    body.Write(time);
                    body.Write((int)command.Kind);
                    body.Write(command.A);
                    body.Write(command.B);
                    body.Write(command.C);
                    WriteBytes(body, command.Ink?.Copy() ?? Array.Empty<byte>());
                }
            });
        });

        private static MergeSavedBacklog Decode(byte[] data, MergeRules rules)
        {
            using var file = new BinaryReader(new MemoryStream(data, writable: false));
            if (!TryReadSection(file, out var header) || header.ReadInt32() != FORMAT)
                return default;

            string playVersion = header.ReadString();
            int steps = header.ReadInt32();
            var unusable = new MergeSavedBacklog(null, steps);
            if (playVersion != rules.PlayVersion || !TryReadSection(file, out var body))
                return unusable;

            long sequence = body.ReadInt64();
            string digest = body.ReadString();
            MergeGame confirmed;
            try
            {
                confirmed = MergeGame.Restore(rules, ReadBytes(body));
            }
            catch (InvalidDataException)
            {
                return unusable;
            }
            if (confirmed.ComputeStateDigest(sequence) != digest)
                return unusable;

            var pending = new MergePendingCommand[steps];
            for (int index = 0; index < steps; index++)
            {
                long time = body.ReadInt64();
                var kind = (MergeCommandType)body.ReadInt32();
                int a = body.ReadInt32(), b = body.ReadInt32(), c = body.ReadInt32();
                if (!MergeCommand.TryCreate(kind, a, b, c, out var command, ReadBytes(body)))
                    return unusable;
                pending[index] = new MergePendingCommand(sequence + 1 + index, time, command);
            }
            return new MergeSavedBacklog(new MergeBacklog(confirmed, sequence, digest, pending), steps);
        }

        private static void WriteSection(BinaryWriter writer, Action<BinaryWriter> content)
        {
            byte[] bytes = Bytes(content);
            WriteBytes(writer, bytes);
            writer.Write(Hash(bytes));
        }

        private static bool TryReadSection(BinaryReader reader, out BinaryReader section)
        {
            section = null;
            long left = reader.BaseStream.Length - reader.BaseStream.Position - sizeof(int);
            if (left < 0)
                return false;
            int length = reader.ReadInt32();
            if (length < 0 || length > left - HASH_BYTES)
                return false;

            byte[] bytes = reader.ReadBytes(length);
            if (!reader.ReadBytes(HASH_BYTES).SequenceEqual(Hash(bytes)))
                return false;
            section = new BinaryReader(new MemoryStream(bytes, writable: false));
            return true;
        }

        private static byte[] Bytes(Action<BinaryWriter> content)
        {
            using var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer))
                content(writer);
            return buffer.ToArray();
        }

        private static void WriteBytes(BinaryWriter writer, byte[] bytes)
        {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static byte[] ReadBytes(BinaryReader reader) => reader.ReadBytes(reader.ReadInt32());

        private static string DirectoryOf(string root) => Path.Combine(root, "Backlog");

        private static string AccountKey(string environment, string account) =>
            BitConverter.ToString(Hash(Encoding.UTF8.GetBytes($"{environment}\n{account}"))).Replace("-", string.Empty);

        private static byte[] Hash(byte[] bytes)
        {
            using var sha256 = SHA256.Create();
            return sha256.ComputeHash(bytes);
        }
    }
}
