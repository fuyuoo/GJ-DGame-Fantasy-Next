using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;

namespace DGame.Patch
{
    /// <summary>
    /// 本地版本目录 releases/&lt;发布号&gt;/ 的文件：完整校验、从别的版本复用、回收。只看磁盘上的文件，不读写补丁状态；
    /// 该留哪些版本由 <see cref="PatchStore"/> 的记录决定，经参数传入。
    /// </summary>
    public sealed class PatchReleaseFiles
    {
        /// <summary>本机所有环境、渠道的补丁目录的总目录名。</summary>
        public const string ROOT_DIRECTORY = "DGamePatch";

        private readonly PatchScope m_scope;

        internal PatchReleaseFiles(string root, PatchScope scope)
        {
            Root = root;
            m_scope = scope;
        }

        public string Root { get; }

        public string Dir(string release) => Path.Combine(Root, release);

        /// <summary>完整校验一个已登记的版本目录：签名清单与登记摘要一致，每个文件长度与摘要都对。返回问题列表。</summary>
        public List<string> Verify(PatchVersionRecord record)
        {
            var problems = new List<string>();
            var release = ReadManifest(record.Release, problems);
            if (release == null)
            {
                return problems;
            }
            if (release.ManifestSha256 != record.ManifestSha256)
            {
                problems.Add("签名清单与登记的摘要不符");
                return problems;
            }
            problems.AddRange(FindDamaged(release).ConvertAll(file => file.Path));
            return problems;
        }

        /// <summary>读版本目录里的签名清单并验签；读不到或不合法时返回 null 并写入问题。</summary>
        private PatchRelease ReadManifest(string release, List<string> problems)
        {
            string path = Path.Combine(Dir(release), PatchProtocol.MANIFEST_FILE);
            if (!File.Exists(path))
            {
                problems.Add("缺签名清单");
                return null;
            }
            try
            {
                return PatchProtocol.ReadVerifiedRelease(File.ReadAllBytes(path), m_scope, release);
            }
            catch (Exception e)
            {
                // 读不出、验签不过，或字段名坏了解析抛出别的异常，都算这个版本不完整，不能挡住退回别的版本
                problems.Add(e.Message);
                return null;
            }
        }

        /// <summary>列出版本目录里缺失、读不出或长度、摘要不符的文件。</summary>
        public List<PatchFile> FindDamaged(PatchRelease release)
        {
            string dir = Dir(release.Release);
            return release.Files.FindAll(file => !IsIntact(Path.Combine(dir, file.Path), file));
        }

        /// <summary>文件在且长度、摘要都对。在但读不出（坏块、无权限）也算不完整：启动退回别的版本，下载时重新下。</summary>
        public static bool IsIntact(string path, PatchFile file)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length == file.Length && PatchProtocol.Sha256File(path) == file.Sha256;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Warn($"======== 补丁文件读不出，按不完整处理：{file.Path} {e.GetType().Name} ========");
                return false;
            }
        }

        /// <summary>内容的长度、摘要都对。</summary>
        public static bool IsIntact(byte[] bytes, PatchFile file) => bytes.Length == file.Length && PatchProtocol.Sha256Hex(bytes) == file.Sha256;

        /// <summary><paramref name="release"/> 之外的版本目录里名字、长度都相同的文件；内容没有核对。</summary>
        public List<string> FindCopies(PatchFile file, string release)
        {
            var copies = new List<string>();
            if (!Directory.Exists(Root))
            {
                return copies;
            }
            foreach (string other in Directory.GetDirectories(Root))
            {
                var info = new FileInfo(Path.Combine(other, file.Path));
                if (Path.GetFileName(other) != release && info.Exists && info.Length == file.Length)
                {
                    copies.Add(info.FullName);
                }
            }
            return copies;
        }

        /// <summary>从别的版本目录读一份内容相符的，不用再下载；没有、读不出或内容不符返回 null。</summary>
        public byte[] ReadCopy(PatchFile file, string release)
        {
            foreach (string path in FindCopies(file, release))
            {
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    if (IsIntact(bytes, file))
                    {
                        return bytes;
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Warn($"======== 别的版本里的补丁文件读不出，不复用：{file.Path} {e.GetType().Name} ========");
                }
            }
            return null;
        }

        /// <summary>打警告日志。日志工具不能在后台线程用（共用一个拼接缓冲），不在主线程时转到主线程再打。</summary>
        internal static void Warn(string message)
        {
            if (PlayerLoopHelper.IsMainThread)
            {
                DLogger.Warning(message);
            }
            else
            {
                UniTask.Post(() => DLogger.Warning(message));
            }
        }

        /// <summary>清理时列一个目录；列不出来（无权限、坏块）只写日志、当作空的，不影响清其余的。</summary>
        private static string[] List(string dir, Func<string, string[]> entries)
        {
            try
            {
                return entries(dir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Warn($"======== 补丁目录列不出来，下次再清：{Path.GetFileName(dir)} {e.GetType().Name} ========");
                return Array.Empty<string>();
            }
        }

        /// <summary>删掉 <paramref name="keep"/> 之外的版本目录，以及留下的目录里残留的临时文件。返回删掉的目录名。</summary>
        internal List<string> DeleteExcept(ICollection<string> keep)
        {
            var removed = new List<string>();
            if (!Directory.Exists(Root))
            {
                return removed;
            }
            foreach (string dir in List(Root, Directory.GetDirectories))
            {
                string name = Path.GetFileName(dir);
                if (!keep.Contains(name))
                {
                    if (TryDelete(dir, Root))
                    {
                        removed.Add(name);
                    }
                    continue;
                }
                foreach (string part in List(dir, path => Directory.GetFiles(path, "*" + PatchStore.PART_SUFFIX)))
                {
                    TryDelete(part, Root);
                }
            }
            return removed;
        }

        /// <summary>
        /// 删掉总目录 <see cref="ROOT_DIRECTORY"/>/&lt;环境&gt;/&lt;渠道&gt; 里不属于本渠道的目录。本目录不在这个结构里时什么都不删。
        /// 返回删掉的目录（环境/渠道）。
        /// </summary>
        internal List<string> DeleteOtherScopes()
        {
            var removed = new List<string>();
            var channel = Directory.GetParent(Path.GetFullPath(Root));
            var environment = channel?.Parent;
            var all = environment?.Parent;
            if (all == null || all.Name != ROOT_DIRECTORY || !all.Exists)
            {
                return removed;
            }
            foreach (string environmentDir in List(all.FullName, Directory.GetDirectories))
            {
                bool own = IsSamePath(environmentDir, environment.FullName);
                foreach (string channelDir in List(environmentDir, Directory.GetDirectories))
                {
                    if (!(own && IsSamePath(channelDir, channel.FullName)) && TryDelete(channelDir, all.FullName))
                    {
                        removed.Add($"{Path.GetFileName(environmentDir)}/{Path.GetFileName(channelDir)}");
                    }
                }
                if (!own)
                {
                    TryDelete(environmentDir, all.FullName);
                }
            }
            return removed;
        }

        // 不分大小写：文件系统不分大小写时，磁盘上的写法可能和设置里的不同，宁可多留
        private static bool IsSamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>删一个文件或目录；不在 <paramref name="root"/> 里面的不删，删不掉只写日志，不影响其余。</summary>
        private static bool TryDelete(string path, string root)
        {
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                Warn($"======== 不在补丁目录里，不删：{Path.GetFileName(full)} ========");
                return false;
            }
            try
            {
                if (Directory.Exists(full))
                {
                    Directory.Delete(full, true);
                }
                else
                {
                    File.Delete(full);
                }
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Warn($"======== 旧补丁文件没有删掉，下次再清：{Path.GetFileName(full)} {e.GetType().Name} ========");
                return false;
            }
        }
    }
}
