using System;
using System.Collections.Generic;
using System.IO;

namespace DGame.Patch
{
    /// <summary>
    /// 本地版本目录 releases/&lt;发布号&gt;/ 的文件：完整校验、从别的版本复用、回收。只看磁盘上的文件，不读写补丁状态；
    /// 该留哪些版本由 <see cref="PatchStore"/> 的记录决定，经参数传入。
    /// </summary>
    public sealed class PatchReleaseFiles
    {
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
                DLogger.Warning($"======== 补丁文件读不出，按不完整处理：{file.Path} {e.GetType().Name} ========");
                return false;
            }
        }

        /// <summary>别的版本目录里有摘要一致的同名文件就复制到 <paramref name="part"/>，不重复下载。没有可用的返回 false。</summary>
        public bool TryReuse(PatchFile file, string release, string part)
        {
            if (!Directory.Exists(Root))
            {
                return false;
            }
            foreach (string other in Directory.GetDirectories(Root))
            {
                string source = Path.Combine(other, file.Path);
                if (Path.GetFileName(other) == release || !IsIntact(source, file))
                {
                    continue;
                }
                try
                {
                    File.Copy(source, part, true);
                }
                catch (IOException e)
                {
                    throw new PatchException(PatchStage.Write, $"复制 {file.Path} 失败：{e.Message}");
                }
                if (IsIntact(part, file))
                {
                    return true;
                }
                File.Delete(part);
            }
            return false;
        }

        /// <summary>删掉 <paramref name="keep"/> 之外的版本目录，以及留下的目录里残留的临时文件。返回删掉的目录名。</summary>
        internal List<string> DeleteExcept(ICollection<string> keep)
        {
            var removed = new List<string>();
            if (!Directory.Exists(Root))
            {
                return removed;
            }
            foreach (string dir in Directory.GetDirectories(Root))
            {
                string name = Path.GetFileName(dir);
                if (!keep.Contains(name))
                {
                    Directory.Delete(dir, true);
                    removed.Add(name);
                    continue;
                }
                foreach (string part in Directory.GetFiles(dir, "*" + PatchStore.PART_SUFFIX))
                {
                    File.Delete(part);
                }
            }
            return removed;
        }
    }
}
