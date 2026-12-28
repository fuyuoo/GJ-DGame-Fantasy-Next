using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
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
    /// 取消时抛 <see cref="OperationCanceledException"/>。
    /// </summary>
    public interface IPatchTransport
    {
        /// <param name="limitSeconds">总时长上限（秒），到时还没收完也返回 <see cref="PatchNetError.Timeout"/>；0 表示不限。</param>
        /// <param name="onReceived">收到新数据时报告本次请求累计收到的字节数，可空。</param>
        UniTask<PatchResponse> GetAsync(string url, int stallSeconds, int limitSeconds, Action<long> onReceived, CancellationToken cancellationToken);
    }

    /// <summary>安装包内置的资源文件。内容不在这里核对，由调用方按签名清单校验。</summary>
    public interface IPatchBuiltinFiles
    {
        /// <summary>包内资源文件名；目录清单读不出时为空集合。</summary>
        UniTask<ICollection<string>> NamesAsync(CancellationToken cancellationToken);

        /// <summary>读一个包内文件；读不出返回 null。</summary>
        UniTask<byte[]> ReadAsync(string file, CancellationToken cancellationToken);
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
        public int StallSeconds;
        /// <summary>读入口时每个地址的总时长上限（秒）。</summary>
        public int EntrySeconds;
        /// <summary>下载前在所需空间之外预留的字节数。</summary>
        public long ReserveBytes;
        /// <summary>要下载的不到这么多字节时不询问玩家，直接准备。</summary>
        public long PromptBytes;
        /// <summary>同时下载的文件数上限；小于 1 按 1 算，不然一个都不会下。</summary>
        public int ParallelDownloads;
    }

    public enum PatchCheckKind
    {
        /// <summary>入口读不到或不可信，保留当前版本。</summary>
        Failed,
        /// <summary>入口指向内置基线、当前可用版本、已隔离或已撤回的版本，或给更旧安装包的版本，无需下载；指向内置基线时下次冷启动回到内置基线。</summary>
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
        /// <summary>候选目录里还缺的文件，含本机别处能复制到的。</summary>
        public List<PatchFile> Missing = new List<PatchFile>();
        /// <summary>要从补丁站下载的字节数：<see cref="Missing"/> 去掉别的版本目录和安装包里有的，按文件名估算。</summary>
        public long DownloadBytes;
        /// <summary>要下载的够多，先问玩家。</summary>
        public bool NeedsPrompt;
        public PatchStage Stage;
        public PatchReason Reason;
        public string Detail;

        /// <summary>全部要写入的字节数，空间检查用。</summary>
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
        /// <summary>本机能复制的比估算少，要多下的够多：还没开始下载，重新检查后带着新大小再问玩家。</summary>
        MoreToDownload,
    }

    public sealed class PatchOutcome
    {
        public PatchOutcomeKind Kind;
        public PatchStage Stage;
        public PatchReason Reason;
        public string Detail;
        /// <summary>空间不足时还差多少字节。</summary>
        public long ShortBytes;
        public int Downloaded;
        public int Reused;
    }

    /// <summary>下载进度，只算要从补丁站下载的文件；字节数按已收到的算，不等整个文件收完。</summary>
    public readonly struct PatchProgress
    {
        public PatchProgress(long doneBytes, long totalBytes)
        {
            DoneBytes = doneBytes;
            TotalBytes = totalBytes;
        }

        public long DoneBytes { get; }
        public long TotalBytes { get; }
        public float Ratio => TotalBytes <= 0 ? 1f : (float)((double)DoneBytes / TotalBytes);
    }

    /// <summary>
    /// 读签名入口并准备整版候选（#297）。候选写在自己的版本目录里，只在全部文件校验通过、且入口目标仍是它时登记为待试；
    /// 不改当前可用版本，不写入本次运行的版本目录。
    /// </summary>
    public sealed class PatchPreparer
    {
        private readonly PatchStore m_store;
        private readonly PatchSettings m_settings;
        private readonly IPatchTransport m_transport;
        private readonly IPatchDisk m_disk;
        private readonly IPatchBuiltinFiles m_builtin;
        /// <summary>试用前读入口失败的原因，留给随后那次检查用一次，不让玩家再等一轮；之后的检查（点了重试）重新读。</summary>
        private PatchException m_trialEntryFailure;
        /// <summary>试用前刚读到的入口，留给随后那次检查用一次（照样验真），免得慢网下等两遍；之后的检查重新读。</summary>
        private byte[] m_trialEntry;
        /// <summary>按名字以为本机有、实际读不出或内容不符的文件（内容摘要）。只能下载：之后的估算算进去，也不再试着复制。</summary>
        private readonly HashSet<string> m_mustDownload = new HashSet<string>();

        public PatchPreparer(PatchStore store, PatchSettings settings, IPatchTransport transport, IPatchDisk disk, IPatchBuiltinFiles builtin)
        {
            m_builtin = builtin;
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
                var failure = m_trialEntryFailure;
                m_trialEntryFailure = null;
                if (failure != null)
                {
                    throw failure;
                }
                var bytes = m_trialEntry ?? await FetchEntryAsync(cancellationToken);
                m_trialEntry = null;
                var entry = m_store.RegisterEntry(bytes);
                release = entry.Release;
                var state = m_store.Load();

                var check = new PatchCheck { Entry = entry };
                foreach (var kept in new[] { state.Active, state.Previous })
                {
                    if (kept != null && kept.Release == entry.Release && kept.ManifestSha256 != entry.ManifestSha256)
                    {
                        throw new PatchException(PatchStage.Manifest, $"同号异物：本机已保留的 {entry.Release} 与入口记下的清单不同");
                    }
                }
                // 与登记待试用同一个判断：这里放行的候选不会在 PrepareAsync 里又因同样的记录判为已变化，启动流程不会来回重查。
                if (entry.IsBuiltin || !PatchStore.IsCandidate(state, entry, Running))
                {
                    check.Kind = PatchCheckKind.UpToDate;
                    return check;
                }
                if (state.Pending != null && (await m_store.VerifyAsync(state.Pending)).Count == 0)
                {
                    check.Kind = PatchCheckKind.Ready;
                    return check;
                }

                var manifestBytes = await FetchAsync(PatchProtocol.ReleaseKey(scope.Channel, entry.Release, PatchProtocol.MANIFEST_FILE), PatchStage.Manifest, cancellationToken);
                try
                {
                    check.Release = PatchProtocol.ReadRelease(manifestBytes, scope, entry);
                }
                catch (PatchException e) when (e.Reason == PatchReason.OlderHost)
                {
                    DLogger.Info($"======== {entry.Release} 是给更旧的安装包的，不更新：{e.Message} ========");
                    check.Kind = PatchCheckKind.UpToDate;
                    return check;
                }
                var builtin = await m_builtin.NamesAsync(cancellationToken);
                await m_store.Background(() =>
                {
                    check.Missing = m_store.Releases.FindDamaged(check.Release);
                    check.DownloadBytes = TotalBytes(check.Missing.FindAll(file => MustDownload(file, entry.Release) ||
                        !builtin.Contains(file.Path) && m_store.Releases.FindCopies(file, entry.Release).Count == 0));
                });
                cancellationToken.ThrowIfCancellationRequested();
                check.NeedsPrompt = IsWorthAsking(check.DownloadBytes);
                check.Kind = PatchCheckKind.Download;
                return check;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                var failed = Fail(e, release);
                return new PatchCheck { Kind = PatchCheckKind.Failed, Stage = failed.Stage, Reason = failed.Reason, Detail = failed.Message };
            }
        }

        /// <summary>
        /// 准备并校验候选：先从别的版本目录和安装包复制，再下载其余的。失败或取消时保留已校验的文件，下次只补缺失或损坏的部分。
        /// </summary>
        public async UniTask<PatchOutcome> PrepareAsync(PatchCheck check, Action<PatchProgress> onProgress, CancellationToken cancellationToken)
        {
            var outcome = new PatchOutcome();
            var release = check.Release;
            string dir = m_store.Releases.Dir(release.Release);
            try
            {
                if (!PatchStore.IsCandidate(m_store.Load(), check.Entry, Running))
                {
                    outcome.Kind = PatchOutcomeKind.Superseded;
                    return outcome;
                }
                Directory.CreateDirectory(dir);
                long need = check.MissingBytes + release.EnvelopeBytes.Length + m_settings.ReserveBytes;
                long available = m_disk.AvailableBytes(m_store.Root);
                if (available < need)
                {
                    outcome.ShortBytes = need - available;
                    throw new PatchException(PatchStage.Space, $"需要 {need / 1048576f:F1}MB，可用 {available / 1048576f:F1}MB", PatchReason.Space);
                }

                var downloads = await CopyLocalFilesAsync(check, dir, outcome, cancellationToken);
                if (IsWorthAsking(TotalBytes(downloads) - check.DownloadBytes))
                {
                    outcome.Kind = PatchOutcomeKind.MoreToDownload;
                    return outcome;
                }
                await DownloadAsync(downloads, release.Release, dir, outcome, onProgress, cancellationToken);
                Place(Path.Combine(dir, PatchProtocol.MANIFEST_FILE), release.EnvelopeBytes);

                var record = new PatchVersionRecord { Release = release.Release, ManifestSha256 = release.ManifestSha256, Generation = check.Entry.Generation };
                var problems = await m_store.VerifyAsync(record);
                if (problems.Count > 0)
                {
                    throw new PatchException(PatchStage.Verify, $"整版校验未通过：{string.Join("、", problems)}");
                }

                cancellationToken.ThrowIfCancellationRequested();
                outcome.Kind = m_store.RegisterPending(check.Entry, Running) ? PatchOutcomeKind.Ready : PatchOutcomeKind.Superseded;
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
                outcome.Reason = failure.Reason;
                outcome.Detail = failure.Message;
                return outcome;
            }
        }

        /// <summary>
        /// 把本机别处已有的文件放进候选目录，返回仍要下载的。每个文件依次找别的版本目录、安装包，内容和签名清单不符就归入下载。
        /// </summary>
        private async UniTask<List<PatchFile>> CopyLocalFilesAsync(PatchCheck check, string dir, PatchOutcome outcome, CancellationToken cancellationToken)
        {
            string release = check.Release.Release;
            var builtin = await m_builtin.NamesAsync(cancellationToken);
            var downloads = new List<PatchFile>();
            await ForEachAsync(check.Missing, async (file, token) =>
            {
                if (MustDownload(file, release))
                {
                    downloads.Add(file);
                    return;
                }
                string target = Path.Combine(dir, file.Path);
                bool copied = false;
                await m_store.Background(() =>
                {
                    var copy = m_store.Releases.ReadCopy(file, release);
                    if (copy != null)
                    {
                        Place(target, copy);
                        copied = true;
                    }
                });
                token.ThrowIfCancellationRequested();
                if (!copied && builtin.Contains(file.Path))
                {
                    var bytes = await m_builtin.ReadAsync(file.Path, token);
                    token.ThrowIfCancellationRequested();
                    if (bytes != null)
                    {
                        copied = await PlaceIfIntactAsync(target, bytes, file);
                        token.ThrowIfCancellationRequested();
                        if (!copied)
                        {
                            DLogger.Warning($"======== 安装包里的 {file.Path} 与签名清单不符，改为下载 ========");
                        }
                    }
                }
                if (!copied)
                {
                    m_mustDownload.Add(file.Sha256);
                    downloads.Add(file);
                    return;
                }
                outcome.Reused++;
            }, cancellationToken);
            return downloads;
        }

        /// <summary>下载并逐个校验，校验通过才落到正式文件名。进度随收到的字节走，只增不减。</summary>
        private async UniTask DownloadAsync(List<PatchFile> files, string release, string dir, PatchOutcome outcome, Action<PatchProgress> onProgress,
            CancellationToken cancellationToken)
        {
            long totalBytes = TotalBytes(files);
            long doneBytes = 0;
            void Report() => onProgress?.Invoke(new PatchProgress(doneBytes, totalBytes));

            Report();
            await ForEachAsync(files, async (file, token) =>
            {
                long counted = 0;
                var bytes = await FetchAsync(PatchProtocol.ReleaseKey(m_store.Scope.Channel, release, file.Path), PatchStage.Download, token, received =>
                {
                    // 换备用地址会从头收，已经算过的不退回去
                    long now = Math.Min(received, file.Length);
                    if (now > counted && !token.IsCancellationRequested)
                    {
                        doneBytes += now - counted;
                        counted = now;
                        Report();
                    }
                });
                if (!await PlaceIfIntactAsync(Path.Combine(dir, file.Path), bytes, file))
                {
                    throw new PatchException(PatchStage.Verify, $"{file.Path} 的长度或摘要与签名清单不符");
                }
                token.ThrowIfCancellationRequested();
                outcome.Downloaded++;
                doneBytes += file.Length - counted;
                Report();
            }, cancellationToken);
        }

        /// <summary>
        /// 同时处理最多 <see cref="PatchSettings.ParallelDownloads"/> 个文件。一个失败就停下其余的，等它们都停住再抛出最先的那个失败；
        /// 调用方取消时抛 <see cref="OperationCanceledException"/>。
        /// </summary>
        private async UniTask ForEachAsync(List<PatchFile> files, Func<PatchFile, CancellationToken, UniTask> handle, CancellationToken cancellationToken)
        {
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                int next = 0;
                Exception failure = null;
                async UniTask Work()
                {
                    while (next < files.Count && !stop.IsCancellationRequested)
                    {
                        try
                        {
                            await handle(files[next++], stop.Token);
                        }
                        catch (Exception e)
                        {
                            failure ??= e;
                            stop.Cancel();
                        }
                    }
                }

                var workers = new UniTask[Math.Min(Math.Max(m_settings.ParallelDownloads, 1), files.Count)];
                for (int i = 0; i < workers.Length; i++)
                {
                    workers[i] = Work();
                }
                await UniTask.WhenAll(workers);
                cancellationToken.ThrowIfCancellationRequested();
                if (failure != null)
                {
                    ExceptionDispatchInfo.Capture(failure).Throw();
                }
            }
        }

        /// <summary>
        /// 不用找本机的，直接下载：试过复制不了的，和资源包版本文件（每个版本都不同，文件名不含内容哈希，不能按名字估算）。
        /// </summary>
        private bool MustDownload(PatchFile file, string release) =>
            m_mustDownload.Contains(file.Sha256) || Array.IndexOf(PatchProtocol.VersionFiles(m_store.Scope.PackageName, release), file.Path) >= 0;

        /// <summary>要下载（或比说好的多下）这么多字节，值得问一次玩家。</summary>
        private bool IsWorthAsking(long bytes) => bytes > 0 && bytes >= m_settings.PromptBytes;

        private static long TotalBytes(List<PatchFile> files)
        {
            long total = 0;
            foreach (var file in files)
            {
                total += file.Length;
            }
            return total;
        }

        /// <summary>
        /// 三个入口共用的失败出口：调用方是不等结果的启动流程，异常跑出去界面就停住，所以除取消外一律转成失败结果。
        /// 没有归好阶段的（磁盘满、无权限等）按写入失败报。
        /// </summary>
        private PatchException Fail(Exception e, string release)
        {
            var failure = e as PatchException ?? new PatchException(PatchStage.Write, $"{e.GetType().Name} {e.Message}", PatchReason.Write);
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
            var pending = m_store.Load().Pending;
            if (pending == null)
            {
                return "没有待试版本";
            }
            try
            {
                try
                {
                    m_trialEntry = await FetchEntryAsync(cancellationToken);
                }
                catch (PatchException e)
                {
                    m_trialEntryFailure = e;
                    throw;
                }
                m_store.RegisterEntry(m_trialEntry);
                return await m_store.BeginTrialAsync(pending.Release);
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                return $"无法核对候选 {pending.Release}：{Fail(e, pending.Release).Message}";
            }
        }

        /// <summary>读签名入口的内容，还没有验真。</summary>
        private UniTask<byte[]> FetchEntryAsync(CancellationToken cancellationToken) =>
            FetchAsync(PatchProtocol.EntryKey(m_store.Scope.Channel), PatchStage.Entry, cancellationToken);

        private async UniTask<byte[]> FetchAsync(string key, PatchStage stage, CancellationToken cancellationToken, Action<long> onReceived = null)
        {
            bool isEntry = stage == PatchStage.Entry;
            var errors = new List<string>();
            // 有一个地址回应了就不是断网
            var reason = PatchReason.Network;
            for (int i = 0; i < m_settings.Sources.Length; i++)
            {
                string source = m_settings.Sources[i];
                // 主备相同时只读一次，不让玩家对着同一个地址等两遍
                if (string.IsNullOrEmpty(source) || Array.IndexOf(m_settings.Sources, source) < i)
                {
                    continue;
                }
                if (errors.Count > 0)
                {
                    DLogger.Warning($"======== 补丁改用备用地址（{stage}）：{Path.GetFileName(key)}，上一地址失败：{errors[errors.Count - 1]} ========");
                }
                var response = await m_transport.GetAsync($"{source}/{key}", m_settings.StallSeconds, isEntry ? m_settings.EntrySeconds : 0, onReceived, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (response.Ok)
                {
                    return response.Bytes;
                }
                errors.Add($"{response.Error} {response.Detail}");
                if (response.Error == PatchNetError.NotFound || response.Error == PatchNetError.Http)
                {
                    reason = PatchReason.Server;
                }
            }
            throw new PatchException(stage, $"{Path.GetFileName(key)} 读取失败：{string.Join("；", errors)}", reason);
        }

        /// <summary>在后台核对内容，长度、摘要都对才放到正式位置；不对返回 false。</summary>
        private async UniTask<bool> PlaceIfIntactAsync(string target, byte[] bytes, PatchFile file)
        {
            bool intact = false;
            await m_store.Background(() =>
            {
                intact = PatchReleaseFiles.IsIntact(bytes, file);
                if (intact)
                {
                    Place(target, bytes);
                }
            });
            return intact;
        }

        /// <summary>先写临时文件再放到正式位置；不论因什么失败，临时文件都不留下。</summary>
        private static void Place(string target, byte[] bytes)
        {
            string part = $"{target}.{Guid.NewGuid():N}{PatchStore.PART_SUFFIX}";
            try
            {
                Write(part, bytes);
                Move(part, target);
            }
            finally
            {
                TryDelete(part);
            }
        }

        private static void Write(string path, byte[] bytes)
        {
            try
            {
                File.WriteAllBytes(path, bytes);
            }
            catch (IOException e)
            {
                throw new PatchException(PatchStage.Write, $"写入 {Path.GetFileName(path)} 失败：{e.Message}", PatchReason.Write);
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
                throw new PatchException(PatchStage.Write, $"放置 {Path.GetFileName(target)} 失败：{e.Message}", PatchReason.Write);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e)
            {
                PatchReleaseFiles.Warn($"======== 补丁临时文件没有删掉：{Path.GetFileName(path)} {e.GetType().Name} ========");
            }
        }
    }
}
