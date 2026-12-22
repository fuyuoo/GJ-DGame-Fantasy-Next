using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace DGame.Patch
{
    public enum PatchNetError
    {
        None,
        Offline,
        Timeout,
        NotFound,
        Http,
    }

    public readonly struct PatchResponse
    {
        public PatchResponse(byte[] bytes, PatchNetError error, string detail)
        {
            Bytes = bytes;
            Error = error;
            Detail = detail;
        }

        public byte[] Bytes { get; }
        public PatchNetError Error { get; }
        public string Detail { get; }
        public bool Ok => Error == PatchNetError.None;

        public static PatchResponse Of(byte[] bytes) => new PatchResponse(bytes, PatchNetError.None, null);
        public static PatchResponse Fail(PatchNetError error, string detail) => new PatchResponse(null, error, detail);
    }

    /// <summary>
    /// 补丁站读取：只读核准来源，不跟随重定向；连续 <paramref name="stallSeconds"/> 秒没有收到新数据返回 <see cref="PatchNetError.Timeout"/>，
    /// 总时长不限；取消时抛 <see cref="OperationCanceledException"/>。
    /// </summary>
    public interface IPatchTransport
    {
        UniTask<PatchResponse> GetAsync(string url, int stallSeconds, CancellationToken cancellationToken);
    }

    public interface IPatchDisk
    {
        long AvailableBytes(string path);
    }

    public sealed class PatchSettings
    {
        /// <summary>请求根：主、备地址（&lt;地址&gt;/&lt;projectName&gt;/Android），按顺序尝试。</summary>
        public string[] Sources;
        /// <summary>无进展超时（秒）：单个请求连续这么久没有收到新数据就判失败，不限总时长。</summary>
        public int StallSeconds = 15;
        /// <summary>下载前在所需空间之外预留的字节数。</summary>
        public long ReserveBytes;
    }

    public enum PatchCheckKind
    {
        /// <summary>入口读不到或不可信，保留当前版本。</summary>
        Failed,
        /// <summary>入口指向内置基线、当前可用版本或已隔离的版本，无需下载；指向内置基线时下次冷启动回到内置基线。</summary>
        UpToDate,
        /// <summary>目标已下载并校验，登记为待试。</summary>
        Ready,
        /// <summary>需要下载候选。</summary>
        Download,
    }

    public sealed class PatchCheck
    {
        public PatchCheckKind Kind;
        public PatchEntry Entry;
        public PatchRelease Release;
        public List<PatchFile> Missing = new List<PatchFile>();
        public PatchStage Stage;
        public string Detail;

        public long MissingBytes
        {
            get
            {
                long total = 0;
                foreach (var file in Missing)
                {
                    total += file.Length;
                }
                return total;
            }
        }
    }

    public enum PatchOutcomeKind
    {
        Ready,
        Failed,
        Cancelled,
        /// <summary>下载期间入口已变化（新发布、撤回或隔离），本次结果不登记。</summary>
        Superseded,
    }

    public sealed class PatchOutcome
    {
        public PatchOutcomeKind Kind;
        public PatchStage Stage;
        public string Detail;
        public int Downloaded;
        public int Reused;
    }

    public readonly struct PatchProgress
    {
        public PatchProgress(int doneFiles, int totalFiles, long doneBytes, long totalBytes)
        {
            DoneFiles = doneFiles;
            TotalFiles = totalFiles;
            DoneBytes = doneBytes;
            TotalBytes = totalBytes;
        }

        public int DoneFiles { get; }
        public int TotalFiles { get; }
        public long DoneBytes { get; }
        public long TotalBytes { get; }
        public float Ratio => TotalBytes <= 0 ? 1f : (float)((double)DoneBytes / TotalBytes);
    }

    /// <summary>
    /// 读签名入口并准备整版候选（#297）。候选写在自己的版本目录里，只在全部文件校验通过、且入口目标仍是它时登记为待试；
    /// 不改当前可用版本，不写入本次运行或当前可用的版本目录。
    /// </summary>
    public sealed class PatchPreparer
    {
        private readonly PatchStore m_store;
        private readonly PatchSettings m_settings;
        private readonly IPatchTransport m_transport;
        private readonly IPatchDisk m_disk;

        public PatchPreparer(PatchStore store, PatchSettings settings, IPatchTransport transport, IPatchDisk disk)
        {
            m_store = store;
            m_settings = settings;
            m_transport = transport;
            m_disk = disk;
        }

        /// <summary>本次运行装载的版本（内置基线为 builtin），准备候选时不写它的目录。</summary>
        public string Running { get; set; } = PatchProtocol.BUILTIN;

        public async UniTask<PatchCheck> CheckAsync(CancellationToken cancellationToken)
        {
            var scope = m_store.Scope;
            string release = null;
            try
            {
                var state = m_store.Load();
                var entry = await ReadEntryAsync(state, cancellationToken);
                release = entry.Release;

                var check = new PatchCheck { Entry = entry };
                foreach (var kept in new[] { state.Active, state.Previous })
                {
                    if (kept != null && kept.Release == entry.Release && kept.ManifestSha256 != entry.ManifestSha256)
                    {
                        throw new PatchException(PatchStage.Manifest, $"同号异物：本机已保留的 {entry.Release} 与入口记下的清单不同");
                    }
                }
                if (entry.IsBuiltin || entry.Release == Running || state.Quarantined.Contains(entry.Release) ||
                    state.Active != null && state.Active.Release == entry.Release)
                {
                    check.Kind = PatchCheckKind.UpToDate;
                    return check;
                }
                if (state.Pending != null && m_store.VerifyRelease(state.Pending).Count == 0)
                {
                    check.Kind = PatchCheckKind.Ready;
                    return check;
                }

                var manifestBytes = await FetchAsync(PatchProtocol.ReleaseKey(scope.Channel, entry.Release, PatchProtocol.MANIFEST_FILE), PatchStage.Manifest, cancellationToken);
                check.Release = PatchProtocol.ReadRelease(manifestBytes, scope, entry);
                check.Missing = PatchStore.FindDamaged(check.Release, m_store.ReleaseDir(entry.Release)).ConvertAll(path => check.Release.Files.Find(f => f.Path == path));
                check.Kind = PatchCheckKind.Download;
                return check;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                var failure = Fail(e, release);
                return new PatchCheck { Kind = PatchCheckKind.Failed, Stage = failure.Stage, Detail = failure.Message };
            }
        }

        /// <summary>下载并校验候选。失败时保留已校验的文件，下次只补缺失或损坏的部分。</summary>
        public async UniTask<PatchOutcome> PrepareAsync(PatchCheck check, Action<PatchProgress> onProgress, CancellationToken cancellationToken)
        {
            var outcome = new PatchOutcome();
            var release = check.Release;
            string dir = m_store.ReleaseDir(release.Release);
            string session = Guid.NewGuid().ToString("N");
            try
            {
                if (!IsTarget(check.Entry, m_store.Load()))
                {
                    outcome.Kind = PatchOutcomeKind.Superseded;
                    return outcome;
                }
                Directory.CreateDirectory(dir);
                long need = check.MissingBytes + release.EnvelopeBytes.Length + m_settings.ReserveBytes;
                long available = m_disk.AvailableBytes(m_store.Root);
                if (available < need)
                {
                    throw new PatchException(PatchStage.Space, $"需要 {need / 1048576f:F1}MB，可用 {available / 1048576f:F1}MB");
                }

                long doneBytes = 0;
                for (int i = 0; i < check.Missing.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var file = check.Missing[i];
                    string target = Path.Combine(dir, file.Path);
                    if (!PatchStore.IsIntact(target, file))
                    {
                        string part = $"{target}.{session}{PatchStore.PART_SUFFIX}";
                        if (TryReuse(file, release.Release, part))
                        {
                            outcome.Reused++;
                        }
                        else
                        {
                            var bytes = await FetchAsync(PatchProtocol.ReleaseKey(m_store.Scope.Channel, release.Release, file.Path), PatchStage.Download, cancellationToken);
                            if (bytes.Length != file.Length || PatchProtocol.Sha256Hex(bytes) != file.Sha256)
                            {
                                throw new PatchException(PatchStage.Verify, $"{file.Path} 的长度或摘要与签名清单不符");
                            }
                            Write(part, bytes);
                            outcome.Downloaded++;
                        }
                        // 迟到的旧会话到这里才发现已被取消：临时文件丢弃，不动正式文件。
                        if (cancellationToken.IsCancellationRequested)
                        {
                            File.Delete(part);
                            cancellationToken.ThrowIfCancellationRequested();
                        }
                        Move(part, target);
                    }
                    doneBytes += file.Length;
                    onProgress?.Invoke(new PatchProgress(i + 1, check.Missing.Count, doneBytes, check.MissingBytes));
                }

                string manifest = Path.Combine(dir, PatchProtocol.MANIFEST_FILE);
                string manifestPart = $"{manifest}.{session}{PatchStore.PART_SUFFIX}";
                Write(manifestPart, release.EnvelopeBytes);
                Move(manifestPart, manifest);

                var record = new PatchVersionRecord { Release = release.Release, ManifestSha256 = release.ManifestSha256, Generation = check.Entry.Generation };
                var problems = m_store.VerifyRelease(record);
                if (problems.Count > 0)
                {
                    throw new PatchException(PatchStage.Verify, $"整版校验未通过：{string.Join("、", problems)}");
                }

                cancellationToken.ThrowIfCancellationRequested();
                var state = m_store.Load();
                if (!IsTarget(check.Entry, state))
                {
                    outcome.Kind = PatchOutcomeKind.Superseded;
                    return outcome;
                }
                state.Pending = record;
                state.LastFailure = null;
                m_store.Save(state);
                outcome.Kind = PatchOutcomeKind.Ready;
                return outcome;
            }
            catch (OperationCanceledException)
            {
                outcome.Kind = PatchOutcomeKind.Cancelled;
                return outcome;
            }
            catch (Exception e)
            {
                var failure = Fail(e, release.Release);
                outcome.Kind = PatchOutcomeKind.Failed;
                outcome.Stage = failure.Stage;
                outcome.Detail = failure.Message;
                return outcome;
            }
        }

        /// <summary>
        /// 三个入口共用的失败出口：调用方是不等结果的启动流程，异常跑出去界面就停住，所以除取消外一律转成失败结果。
        /// 没有归好阶段的（磁盘满、无权限等）按写入失败报。
        /// </summary>
        private PatchException Fail(Exception e, string release)
        {
            var failure = e as PatchException ?? new PatchException(PatchStage.Write, $"{e.GetType().Name} {e.Message}");
            m_store.RecordFailure(failure.Stage, release, failure.Message);
            return failure;
        }

        /// <summary>
        /// 冷启动试用前在线复核待试候选（#298）：入口以不低于已验真最高代次的签名仍指向它、未撤回、未隔离，且本地文件完整，
        /// 才写下试用标记、返回 null；否则返回不试用的原因，当前版本不变。入口读不到时待试保留，下次启动再核。
        /// 受邀范围与账号不在这里核对，由登录后的版本协商把关。
        /// </summary>
        public async UniTask<string> ConfirmTrialAsync(CancellationToken cancellationToken)
        {
            var state = m_store.Load();
            var pending = state.Pending;
            if (pending == null)
            {
                return "没有待试版本";
            }
            try
            {
                var entry = await ReadEntryAsync(state, cancellationToken);
                if (state.Pending == null)
                {
                    return $"入口已指向 {entry.Release}，候选 {pending.Release} 作废";
                }
                var problems = state.Withdrawn.Contains(pending.Release) || state.Quarantined.Contains(pending.Release)
                    ? new List<string> { "已撤回或隔离" }
                    : m_store.VerifyRelease(pending);
                if (problems.Count > 0)
                {
                    state.Pending = null;
                    m_store.Save(state);
                    return $"候选 {pending.Release} 不试用：{problems[0]}";
                }
                state.Trial = pending;
                m_store.Save(state);
                return null;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                return $"无法核对候选 {pending.Release}：{Fail(e, pending.Release).Message}";
            }
        }

        /// <summary>
        /// 读签名入口，记下目标、撤回与已验真的最高代次；待试候选不再是入口目标（新发布或撤回）就作废，文件留给回收。
        /// </summary>
        private async UniTask<PatchEntry> ReadEntryAsync(PatchState state, CancellationToken cancellationToken)
        {
            var entryBytes = await FetchAsync(PatchProtocol.EntryKey(m_store.Scope.Channel), PatchStage.Entry, cancellationToken);
            var entry = PatchProtocol.ReadEntry(entryBytes, m_store.Scope, state.HighestGeneration);
            state.HighestGeneration = entry.Generation;
            state.Target = new PatchVersionRecord { Release = entry.Release, ManifestSha256 = entry.ManifestSha256, Generation = entry.Generation };
            state.Withdrawn = entry.Withdrawn;
            if (state.Pending != null && (state.Pending.Release != entry.Release || state.Pending.ManifestSha256 != entry.ManifestSha256))
            {
                state.Pending = null;
            }
            m_store.Save(state);
            return entry;
        }

        /// <summary>候选仍是入口目标，且未撤回、未隔离、不是本次运行或当前可用的版本。</summary>
        private bool IsTarget(PatchEntry entry, PatchState state) =>
            state.Target != null && state.Target.Generation == entry.Generation && state.Target.Release == entry.Release &&
            state.Target.ManifestSha256 == entry.ManifestSha256 && !state.Withdrawn.Contains(entry.Release) &&
            !state.Quarantined.Contains(entry.Release) && entry.Release != Running &&
            (state.Active == null || state.Active.Release != entry.Release);

        /// <summary>别的版本目录里有摘要一致的同名文件就复制过来，不重复下载。</summary>
        private bool TryReuse(PatchFile file, string release, string part)
        {
            if (!Directory.Exists(m_store.ReleasesRoot))
            {
                return false;
            }
            foreach (string other in Directory.GetDirectories(m_store.ReleasesRoot))
            {
                string source = Path.Combine(other, file.Path);
                if (Path.GetFileName(other) == release || !PatchStore.IsIntact(source, file))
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
                if (PatchStore.IsIntact(part, file))
                {
                    return true;
                }
                File.Delete(part);
            }
            return false;
        }

        private async UniTask<byte[]> FetchAsync(string key, PatchStage stage, CancellationToken cancellationToken)
        {
            var errors = new List<string>();
            foreach (string source in m_settings.Sources)
            {
                if (string.IsNullOrEmpty(source))
                {
                    continue;
                }
                if (errors.Count > 0)
                {
                    DLogger.Warning($"======== 补丁改用备用地址（{stage}）：{Path.GetFileName(key)}，上一地址失败：{errors[errors.Count - 1]} ========");
                }
                var response = await m_transport.GetAsync($"{source}/{key}", m_settings.StallSeconds, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (response.Ok)
                {
                    return response.Bytes;
                }
                errors.Add($"{response.Error} {response.Detail}");
            }
            throw new PatchException(stage, $"{Path.GetFileName(key)} 读取失败：{string.Join("；", errors)}");
        }

        private static void Write(string path, byte[] bytes)
        {
            try
            {
                File.WriteAllBytes(path, bytes);
            }
            catch (IOException e)
            {
                TryDelete(path);
                throw new PatchException(PatchStage.Write, $"写入 {Path.GetFileName(path)} 失败：{e.Message}");
            }
        }

        private static void Move(string part, string target)
        {
            try
            {
                PatchStore.Replace(part, target);
            }
            catch (IOException e)
            {
                TryDelete(part);
                throw new PatchException(PatchStage.Write, $"放置 {Path.GetFileName(target)} 失败：{e.Message}");
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }
}
