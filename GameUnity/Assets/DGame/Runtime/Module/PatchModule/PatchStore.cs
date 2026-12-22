using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace DGame.Patch
{
    /// <summary>一个已登记的版本：发布号、清单摘要与入口代次。</summary>
    public sealed class PatchVersionRecord
    {
        public string Release;
        public string ManifestSha256;
        public long Generation;
    }

    public sealed class PatchFailureRecord
    {
        public PatchStage Stage;
        public string Release;
        public string Detail;
    }

    /// <summary>
    /// 本地补丁状态（#297、#298）。环境与渠道各占一个目录；状态分项保存：范围、签名目标与已验真的最高代次、待试、
    /// 正在试用、已用（当前与上个可用）、隔离，以及最近一次失败。不保存账号或登录凭据。
    /// </summary>
    public sealed class PatchState
    {
        public string ApplicationId;
        public string HostVersion;
        public long HighestGeneration;
        public PatchVersionRecord Target;
        public List<string> Withdrawn = new List<string>();
        public PatchVersionRecord Pending;
        /// <summary>本次冷启动锁定试用的版本：装载前写入，登录页可用后转为当前可用；下次启动时仍在说明上次没走完。</summary>
        public PatchVersionRecord Trial;
        public PatchVersionRecord Active;
        public PatchVersionRecord Previous;
        public List<string> Quarantined = new List<string>();
        public PatchFailureRecord LastFailure;
    }

    /// <summary>启动选中的版本：内置基线时 <see cref="PackageRoot"/> 为空。</summary>
    public sealed class PatchBoot
    {
        public string Release;
        public string PackageRoot;
        public string Reason;
        /// <summary>本次是待试候选的首次试用，登录页可用后才提交。</summary>
        public bool IsTrial;
        /// <summary>上次没走完试用、本次启动时隔离的版本；没有为空。</summary>
        public string Recovered;

        private bool m_recoveredNoticeTaken;

        /// <summary>取要提示玩家的退回版本；每个进程只给一次，重试初始化时返回空。</summary>
        public string TakeRecoveredNotice()
        {
            string release = m_recoveredNoticeTaken ? null : Recovered;
            m_recoveredNoticeTaken = true;
            return release;
        }

        public bool IsBuiltin => PackageRoot == null;
    }

    /// <summary>
    /// 补丁本地目录：&lt;persistentDataPath&gt;/DGamePatch/&lt;环境&gt;/&lt;渠道&gt;/。releases/&lt;发布号&gt;/ 与服务端版本目录同构
    /// （YooAsset 版本文件、资源包与签名清单 release.json），可直接作为内置文件系统根加载。
    /// 只有校验通过的文件才会以正式文件名出现；本次运行的版本目录不写入。
    /// 状态只经这里的具名迁移方法修改（#452）：每个方法读最新记录、改完一次写入，调用方不自己改字段再保存。
    /// </summary>
    public sealed class PatchStore
    {
        private const string STATE_FILE = "state.json";
        /// <summary>状态文件读坏时改成这个名字留下，供排查。</summary>
        public const string CORRUPT_SUFFIX = ".corrupt";
        /// <summary>已验真的最高代次另存一份，状态文件读坏后仍能拒绝旧入口重放。</summary>
        private const string GENERATION_FILE = "highest-generation";
        /// <summary>试用凭据：开始试用时写下版本，走到提交时改名为已提交。改名不占新空间，存储写满时也能留下“已启动成功”。</summary>
        private const string TRIAL_FILE = "trial";
        private const string TRIAL_COMMITTED_FILE = "trial.committed";
        public const string PART_SUFFIX = ".part";

        /// <summary>启动恢复或提交没能写进磁盘的记录：本进程以它为准，下一次写入成功时一并落盘。</summary>
        private string m_unsaved;

        /// <summary>最近一次没能读出状态文件：手里是空记录，不能写回去，也不能据此回收。</summary>
        private bool m_unreadable;

        public PatchStore(string root, PatchScope scope)
        {
            Root = root;
            Scope = scope;
        }

        public string Root { get; }
        public PatchScope Scope { get; }

        public string ReleasesRoot => Path.Combine(Root, "releases");

        public string ReleaseDir(string release) => Path.Combine(ReleasesRoot, release);

        /// <summary>
        /// 读最新记录。最高代次取状态文件与单独保存的那份里较大的；状态文件读坏时改名保留，换成一份只带最高代次的新记录。
        /// 只是读不出（被占用、无权限）时文件不动，本次按空记录继续，能读之前不写入。
        /// </summary>
        public PatchState Load()
        {
            var state = ReadState();
            state.HighestGeneration = Math.Max(state.HighestGeneration, ReadGeneration());
            return state;
        }

        private PatchState ReadState()
        {
            if (m_unsaved != null)
            {
                return Parse(m_unsaved);
            }
            string path = Path.Combine(Root, STATE_FILE);
            m_unreadable = false;
            if (!File.Exists(path))
            {
                return NewState();
            }
            string text;
            try
            {
                text = ReadText(path);
            }
            catch (Exception e) when (IsReadError(e))
            {
                m_unreadable = true;
                DLogger.Warning($"======== 补丁状态文件暂时读不出，本次按空记录继续：{e.GetType().Name} {e.Message} ========");
                return NewState();
            }
            try
            {
                return Parse(text);
            }
            catch (Exception e)
            {
                var state = NewState();
                state.HighestGeneration = ReadGeneration();
                state.LastFailure = new PatchFailureRecord { Stage = PatchStage.Register, Detail = $"状态文件无法读取：{e.Message}" };
                DLogger.Warning($"======== 补丁{state.LastFailure.Detail} ========");
                try
                {
                    Replace(path, path + CORRUPT_SUFFIX);
                    Save(state);
                }
                catch (Exception error)
                {
                    // 改名或重写失败不影响本次启动：最高代次另存着，下次写入时再替换
                    DLogger.Warning($"======== 损坏的补丁状态文件没有处理完：{error.GetType().Name} {error.Message} ========");
                }
                return state;
            }
        }

        /// <summary>读文本；可能只是被短暂占用，稍等重试几次，仍失败才抛出。</summary>
        private static string ReadText(string path)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return File.ReadAllText(path, Encoding.UTF8);
                }
                catch (IOException) when (attempt < 5)
                {
                    Thread.Sleep(20 * attempt);
                }
            }
        }

        private PatchState Parse(string text)
        {
            var data = JObject.Parse(text);
            var state = new PatchState
            {
                ApplicationId = (string)data["applicationId"],
                HostVersion = (string)data["hostVersion"],
                HighestGeneration = data.Value<long?>("highestGeneration") ?? 0,
                Target = ReadRecord(data["target"]),
                Withdrawn = ReadStrings(data["withdrawn"]),
                Pending = ReadRecord(data["pending"]),
                Trial = ReadRecord(data["trial"]),
                Active = ReadRecord(data["active"]),
                Previous = ReadRecord(data["previous"]),
                Quarantined = ReadStrings(data["quarantined"]),
            };
            if (data["lastFailure"] is JObject failure && Enum.TryParse((string)failure["stage"], out PatchStage stage))
            {
                state.LastFailure = new PatchFailureRecord { Stage = stage, Release = (string)failure["release"], Detail = (string)failure["detail"] };
            }
            // 换装了别的安装包：待试与试用中的候选是按旧宿主核对的，不再沿用。
            if (state.ApplicationId != Scope.ApplicationId || state.HostVersion != Scope.HostVersion)
            {
                state.ApplicationId = Scope.ApplicationId;
                state.HostVersion = Scope.HostVersion;
                state.Pending = null;
                state.Trial = null;
            }
            return state;
        }

        private long ReadGeneration()
        {
            string path = Path.Combine(Root, GENERATION_FILE);
            try
            {
                return File.Exists(path) && long.TryParse(File.ReadAllText(path), out long generation) ? generation : 0;
            }
            catch (Exception e)
            {
                DLogger.Warning($"======== 补丁最高代次无法读取：{e.GetType().Name} {e.Message} ========");
                return 0;
            }
        }

        /// <summary>
        /// 整份写入，只供本类的迁移方法与测试夹具使用。先写最高代次再写状态：中途退出时代次只会偏高，不会让旧入口通过。
        /// </summary>
        public void Save(PatchState state)
        {
            if (m_unreadable)
            {
                throw new IOException("状态文件读不出，不用空记录覆盖它");
            }
            Directory.CreateDirectory(Root);
            if (state.HighestGeneration > ReadGeneration())
            {
                WriteText(Path.Combine(Root, GENERATION_FILE), state.HighestGeneration.ToString());
            }
            WriteText(Path.Combine(Root, STATE_FILE), Serialize(state));
            m_unsaved = null;
        }

        /// <summary>启动恢复与提交用：写不进去时不打断启动，改动留在本进程，之后任何一次写入成功都会带上它。</summary>
        private void SaveOrKeep(PatchState state)
        {
            try
            {
                Save(state);
            }
            catch (Exception e)
            {
                m_unsaved = Serialize(state);
                DLogger.Warning($"======== 补丁启动记录没有写入，本次启动先按内存中的记录继续：{e.GetType().Name} {e.Message} ========");
            }
        }

        private string Serialize(PatchState state)
        {
            var data = new JObject
            {
                ["schema"] = 1,
                ["channel"] = Scope.Channel,
                ["environment"] = Scope.Environment,
                ["applicationId"] = state.ApplicationId,
                ["hostVersion"] = state.HostVersion,
                ["highestGeneration"] = state.HighestGeneration,
                ["target"] = WriteRecord(state.Target),
                ["withdrawn"] = new JArray(state.Withdrawn.ToArray()),
                ["pending"] = WriteRecord(state.Pending),
                ["trial"] = WriteRecord(state.Trial),
                ["active"] = WriteRecord(state.Active),
                ["previous"] = WriteRecord(state.Previous),
                ["quarantined"] = new JArray(state.Quarantined.ToArray()),
                ["lastFailure"] = state.LastFailure == null
                    ? null
                    : new JObject { ["stage"] = state.LastFailure.Stage.ToString(), ["release"] = state.LastFailure.Release, ["detail"] = state.LastFailure.Detail },
            };
            return data.ToString();
        }

        /// <summary>先写临时文件并落盘再替换，进程退出或断电都只留下旧内容或新内容。</summary>
        private static void WriteText(string path, string text)
        {
            string temp = path + PART_SUFFIX;
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            Replace(temp, path);
        }

        /// <summary>
        /// 验真读到的入口并记下目标、撤回与最高代次；待试候选不再是入口目标（新发布或撤回）就作废，文件留给回收。
        /// 验签不过、旧代次重放，或代次与已记目标相同而内容不同时抛 <see cref="PatchException"/>，记录不变。
        /// </summary>
        public PatchEntry RegisterEntry(byte[] entryBytes)
        {
            var state = Load();
            var entry = PatchProtocol.ReadEntry(entryBytes, Scope, state.HighestGeneration);
            var target = state.Target;
            if (target != null && target.Generation == entry.Generation && (target.Release != entry.Release || target.ManifestSha256 != entry.ManifestSha256))
            {
                throw new PatchException(PatchStage.Entry, $"同代次异物：入口代次 {entry.Generation} 指向 {entry.Release}，与已验真的同代次目标 {target.Release} 内容不同");
            }
            state.HighestGeneration = entry.Generation;
            state.Target = new PatchVersionRecord { Release = entry.Release, ManifestSha256 = entry.ManifestSha256, Generation = entry.Generation };
            state.Withdrawn = entry.Withdrawn;
            if (state.Pending != null && (state.Pending.Release != entry.Release || state.Pending.ManifestSha256 != entry.ManifestSha256))
            {
                state.Pending = null;
            }
            Save(state);
            return entry;
        }

        /// <summary>
        /// 入口指向的版本仍可作候选：仍是已记目标，未撤回、未隔离，也不是本次运行的版本。
        /// 它是当前可用但本次没能运行（文件损坏而退回）时也可以：补齐坏文件后重新试用。
        /// </summary>
        public static bool IsCandidate(PatchState state, PatchEntry entry, string running) =>
            state.Target != null && state.Target.Generation == entry.Generation && state.Target.Release == entry.Release &&
            state.Target.ManifestSha256 == entry.ManifestSha256 && !state.Withdrawn.Contains(entry.Release) &&
            !state.Quarantined.Contains(entry.Release) && entry.Release != running;

        /// <summary>整版校验通过的候选登记为待试，并清掉失败记录。下载期间它已不能作候选时不登记，返回 false。</summary>
        public bool RegisterPending(PatchEntry entry, string running)
        {
            var state = Load();
            if (!IsCandidate(state, entry, running))
            {
                return false;
            }
            state.Pending = new PatchVersionRecord { Release = entry.Release, ManifestSha256 = entry.ManifestSha256, Generation = entry.Generation };
            state.LastFailure = null;
            Save(state);
            return true;
        }

        /// <summary>
        /// 入口复核过之后写下试用标记，返回 null。候选已被入口作废、撤回、隔离或本地不完整时不试用并作废待试，返回原因。
        /// </summary>
        public string BeginTrial(string release)
        {
            var state = Load();
            if (state.Pending == null || state.Pending.Release != release)
            {
                return $"入口已指向 {state.Target?.Release}，候选 {release} 作废";
            }
            var problems = state.Withdrawn.Contains(release) || state.Quarantined.Contains(release)
                ? new List<string> { "已撤回或隔离" }
                : VerifyRelease(state.Pending);
            if (problems.Count > 0)
            {
                state.Pending = null;
                Save(state);
                return $"候选 {release} 不试用：{problems[0]}";
            }
            // 先清掉以前的已提交凭据再开始：清不掉就抛出、不试用，免得这次崩溃被旧凭据当成已成功
            File.Delete(Path.Combine(Root, TRIAL_COMMITTED_FILE));
            WriteText(Path.Combine(Root, TRIAL_FILE), TrialMark(state.Pending));
            state.Trial = state.Pending;
            Save(state);
            return null;
        }

        private static string TrialMark(PatchVersionRecord record) => $"{record.Release} {record.ManifestSha256}";

        /// <summary>试用走到了提交：凭据改名。只是改名，写满时也能成；失败只写日志，提交照常进行。</summary>
        private void MarkTrialCommitted()
        {
            try
            {
                File.Move(Path.Combine(Root, TRIAL_FILE), Path.Combine(Root, TRIAL_COMMITTED_FILE));
            }
            catch (Exception e)
            {
                DLogger.Warning($"======== 试用提交凭据没有改名：{e.GetType().Name} {e.Message} ========");
            }
        }

        /// <summary>这次试用留有同一版本、同一清单的已提交凭据；读不出按没有算，照旧隔离。</summary>
        private bool IsTrialCommitted(PatchVersionRecord trial)
        {
            try
            {
                string path = Path.Combine(Root, TRIAL_COMMITTED_FILE);
                return File.Exists(path) && File.ReadAllText(path) == TrialMark(trial);
            }
            catch (Exception e)
            {
                DLogger.Warning($"======== 试用提交凭据无法读取：{e.GetType().Name} {e.Message} ========");
                return false;
            }
        }

        /// <summary>
        /// 提交没写进记录的版本后来启动失败：撤掉凭据，隔离即使也写不进去，下次启动仍按试用未完成隔离。撤不掉只写日志，不挡住隔离的写入。
        /// </summary>
        private void RevokeTrialCommitted(PatchVersionRecord active)
        {
            try
            {
                if (IsTrialCommitted(active))
                {
                    File.Delete(Path.Combine(Root, TRIAL_COMMITTED_FILE));
                }
            }
            catch (Exception e)
            {
                DLogger.Warning($"======== 试用提交凭据没有撤掉：{e.GetType().Name} {e.Message} ========");
            }
        }

        /// <summary>只记下最近一次失败；记录本身写不进去（磁盘满、文件被占用）时只写日志，不盖过原来的失败。</summary>
        public void RecordFailure(PatchStage stage, string release, string detail)
        {
            try
            {
                var state = Load();
                state.LastFailure = new PatchFailureRecord { Stage = stage, Release = release, Detail = detail };
                Save(state);
            }
            catch (Exception e)
            {
                DLogger.Warning($"======== 补丁失败记录没有写入（{stage}）：{e.GetType().Name} {e.Message} ========");
            }
        }

        /// <summary>
        /// 上次试用没走到提交（进程退出、崩溃，或失败没来得及记下）：隔离该版本并作废同号待试，同一个坏包不再试第二次。
        /// 上次其实已提交、只是没写进记录的（存储写满），补上提交而不隔离。写不进去时本进程照样按结果启动。
        /// 返回被隔离的发布号，没有为空。
        /// </summary>
        public string RecoverInterruptedTrial()
        {
            var state = Load();
            if (state.Trial == null)
            {
                return null;
            }
            if (IsTrialCommitted(state.Trial))
            {
                Commit(state);
                SaveOrKeep(state);
                return null;
            }
            string release = state.Trial.Release;
            Quarantine(state, release);
            state.LastFailure = new PatchFailureRecord { Stage = PatchStage.Interrupted, Release = release, Detail = "上次试用没有进入登录页就退出" };
            SaveOrKeep(state);
            return release;
        }

        /// <summary>
        /// 本次试用走到登录页且本地规则能装配：一次写入把试用版本转为当前可用、原当前可用转为上个可用。
        /// 不是本次试用的版本（非试用启动、已失败）不改记录，返回 false。记录写不进去时凭据已改名，下次启动补上提交。
        /// </summary>
        public bool CommitTrial(string release)
        {
            var state = Load();
            if (state.Trial == null || state.Trial.Release != release)
            {
                return false;
            }
            MarkTrialCommitted();
            Commit(state);
            SaveOrKeep(state);
            return true;
        }

        /// <summary>试用版本转为当前可用，原当前可用转为上个可用；试用标记、同号待试与失败记录一并清掉。</summary>
        private static void Commit(PatchState state)
        {
            string release = state.Trial.Release;
            if (state.Active == null || state.Active.Release != release)
            {
                state.Previous = state.Active;
                state.Active = state.Trial;
            }
            state.Trial = null;
            if (state.Pending != null && state.Pending.Release == release)
            {
                state.Pending = null;
            }
            state.LastFailure = null;
        }

        /// <summary>
        /// 本进程装载或进入业务失败：隔离这个版本；它是试用版本就清掉试用标记，是当前可用就由上个可用顶上，内置基线只记失败。
        /// 本进程不再换装另一套，下一次新进程按记录选启动版本。
        /// </summary>
        public void FailBoot(string release, PatchStage stage, string detail)
        {
            var state = Load();
            if (release != PatchProtocol.BUILTIN)
            {
                Quarantine(state, release);
            }
            state.LastFailure = new PatchFailureRecord { Stage = stage, Release = release, Detail = detail };
            Save(state);
        }

        /// <summary>隔离一个版本：之后不下载、不试用、不启动；同号的待试、试用标记与上个可用一并清掉，是当前可用就由上个可用顶上。</summary>
        private void Quarantine(PatchState state, string release)
        {
            if (!state.Quarantined.Contains(release))
            {
                state.Quarantined.Add(release);
            }
            if (state.Pending != null && state.Pending.Release == release)
            {
                state.Pending = null;
            }
            if (state.Trial != null && state.Trial.Release == release)
            {
                state.Trial = null;
            }
            if (state.Active != null && state.Active.Release == release)
            {
                RevokeTrialCommitted(state.Active);
                state.Active = state.Previous;
                state.Previous = null;
            }
            else if (state.Previous != null && state.Previous.Release == release)
            {
                state.Previous = null;
            }
        }

        /// <summary>
        /// 选启动版本：当前可用版本未撤回、未隔离且完整校验通过才用，否则上个可用版本，否则内置基线。
        /// 已验真的入口指向内置基线（撤回到 builtin）时直接用内置基线。只读，不改记录。
        /// </summary>
        public PatchBoot SelectBoot()
        {
            var state = Load();
            if (state.Target != null && state.Target.Release == PatchProtocol.BUILTIN)
            {
                return new PatchBoot { Release = PatchProtocol.BUILTIN, Reason = $"入口（代次 {state.Target.Generation}）指向 {PatchProtocol.BUILTIN}" };
            }
            var reasons = new List<string>();
            foreach (var record in new[] { state.Active, state.Previous })
            {
                if (record == null)
                {
                    continue;
                }
                if (state.Withdrawn.Contains(record.Release))
                {
                    reasons.Add($"{record.Release} 已撤回");
                    continue;
                }
                if (state.Quarantined.Contains(record.Release))
                {
                    reasons.Add($"{record.Release} 已隔离");
                    continue;
                }
                var problems = VerifyRelease(record);
                if (problems.Count == 0)
                {
                    return new PatchBoot { Release = record.Release, PackageRoot = ReleaseDir(record.Release), Reason = string.Join("；", reasons) };
                }
                reasons.Add($"{record.Release} 不完整：{problems[0]}");
            }
            return new PatchBoot { Release = PatchProtocol.BUILTIN, Reason = reasons.Count == 0 ? "没有可用版本记录" : string.Join("；", reasons) };
        }

        /// <summary>完整校验一个已登记的版本目录：签名清单与登记摘要一致，每个文件长度与摘要都对。返回问题列表。</summary>
        public List<string> VerifyRelease(PatchVersionRecord record)
        {
            var problems = new List<string>();
            var release = ReadLocalRelease(record.Release, problems);
            if (release == null)
            {
                return problems;
            }
            if (release.ManifestSha256 != record.ManifestSha256)
            {
                problems.Add("签名清单与登记的摘要不符");
                return problems;
            }
            problems.AddRange(FindDamaged(release, ReleaseDir(record.Release)));
            return problems;
        }

        /// <summary>读版本目录里的签名清单并验签；读不到或不合法时返回 null 并写入问题。</summary>
        public PatchRelease ReadLocalRelease(string release, List<string> problems)
        {
            string path = Path.Combine(ReleaseDir(release), PatchProtocol.MANIFEST_FILE);
            if (!File.Exists(path))
            {
                problems.Add("缺签名清单");
                return null;
            }
            try
            {
                return PatchProtocol.ReadVerifiedRelease(File.ReadAllBytes(path), Scope, release);
            }
            catch (Exception e) when (e is PatchException || IsReadError(e))
            {
                problems.Add(e.Message);
                return null;
            }
        }

        /// <summary>列出目录里缺失、读不出或长度、摘要不符的文件。</summary>
        public static List<string> FindDamaged(PatchRelease release, string dir)
        {
            var damaged = new List<string>();
            foreach (var file in release.Files)
            {
                if (!IsIntact(Path.Combine(dir, file.Path), file))
                {
                    damaged.Add(file.Path);
                }
            }
            return damaged;
        }

        /// <summary>文件在且长度、摘要都对。在但读不出（坏块、无权限）也算不完整：启动退回别的版本，下载时重新下。</summary>
        public static bool IsIntact(string path, PatchFile file)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length == file.Length && PatchProtocol.Sha256File(path) == file.Sha256;
            }
            catch (Exception e) when (IsReadError(e))
            {
                DLogger.Warning($"======== 补丁文件读不出，按不完整处理：{file.Path} {e.GetType().Name} ========");
                return false;
            }
        }

        private static bool IsReadError(Exception e) => e is IOException || e is UnauthorizedAccessException;

        /// <summary>
        /// 回收：删掉待试、试用、当前可用、上个可用与本次运行版本之外的版本目录，以及残留的临时文件。返回删掉的目录名。
        /// </summary>
        public List<string> CollectGarbage(string running)
        {
            var removed = new List<string>();
            if (!Directory.Exists(ReleasesRoot))
            {
                return removed;
            }
            var state = Load();
            if (m_unreadable)
            {
                return removed;
            }
            var keep = new HashSet<string>(StringComparer.Ordinal) { running ?? string.Empty };
            foreach (var record in new[] { state.Pending, state.Trial, state.Active, state.Previous })
            {
                if (record != null)
                {
                    keep.Add(record.Release);
                }
            }
            foreach (string dir in Directory.GetDirectories(ReleasesRoot))
            {
                string name = Path.GetFileName(dir);
                if (!keep.Contains(name))
                {
                    Directory.Delete(dir, true);
                    removed.Add(name);
                    continue;
                }
                foreach (string part in Directory.GetFiles(dir, "*" + PART_SUFFIX))
                {
                    File.Delete(part);
                }
            }
            return removed;
        }

        /// <summary>
        /// 把已校验的临时文件放到正式位置；目标已存在时用新内容替换。Windows 上刚写完的文件可能被杀毒或索引短暂占用，
        /// 替换失败时稍等重试几次，仍失败才抛出（源文件还在，原目标不变）。
        /// </summary>
        public static void Replace(string source, string target)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(target))
                    {
                        File.Replace(source, target, null);
                    }
                    else
                    {
                        File.Move(source, target);
                    }
                    return;
                }
                catch (IOException) when (attempt < 5 && File.Exists(source))
                {
                    Thread.Sleep(20 * attempt);
                }
            }
        }

        private PatchState NewState() => new PatchState { ApplicationId = Scope.ApplicationId, HostVersion = Scope.HostVersion };

        private static PatchVersionRecord ReadRecord(JToken token) => token is JObject data
            ? new PatchVersionRecord { Release = (string)data["release"], ManifestSha256 = (string)data["manifestSha256"], Generation = data.Value<long?>("generation") ?? 0 }
            : null;

        private static JToken WriteRecord(PatchVersionRecord record) => record == null
            ? null
            : new JObject { ["release"] = record.Release, ["manifestSha256"] = record.ManifestSha256, ["generation"] = record.Generation };

        private static List<string> ReadStrings(JToken token)
        {
            var list = new List<string>();
            if (token is JArray array)
            {
                foreach (var item in array)
                {
                    list.Add((string)item);
                }
            }
            return list;
        }
    }
}
