using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
    /// 本地补丁状态（#297）。环境与渠道各占一个目录；状态分项保存：范围、签名目标与已验真的最高代次、待试、
    /// 已用（当前与上个可用）、隔离，以及最近一次失败。不保存账号或登录凭据。
    /// </summary>
    public sealed class PatchState
    {
        public string ApplicationId;
        public string HostVersion;
        public long HighestGeneration;
        public PatchVersionRecord Target;
        public List<string> Withdrawn = new List<string>();
        public PatchVersionRecord Pending;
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
        public bool IsBuiltin => PackageRoot == null;
    }

    /// <summary>
    /// 补丁本地目录：&lt;persistentDataPath&gt;/DGamePatch/&lt;环境&gt;/&lt;渠道&gt;/。releases/&lt;发布号&gt;/ 与服务端版本目录同构
    /// （YooAsset 版本文件、资源包与签名清单 release.json），可直接作为内置文件系统根加载。
    /// 只有校验通过的文件才会以正式文件名出现；正在使用的版本目录不写入。
    /// </summary>
    public sealed class PatchStore
    {
        private const string STATE_FILE = "state.json";
        public const string PART_SUFFIX = ".part";

        public PatchStore(string root, PatchScope scope)
        {
            Root = root;
            Scope = scope;
        }

        public string Root { get; }
        public PatchScope Scope { get; }

        public string ReleasesRoot => Path.Combine(Root, "releases");

        public string ReleaseDir(string release) => Path.Combine(ReleasesRoot, release);

        public PatchState Load()
        {
            string path = Path.Combine(Root, STATE_FILE);
            if (!File.Exists(path))
            {
                return NewState();
            }
            try
            {
                var data = JObject.Parse(File.ReadAllText(path, Encoding.UTF8));
                var state = new PatchState
                {
                    ApplicationId = (string)data["applicationId"],
                    HostVersion = (string)data["hostVersion"],
                    HighestGeneration = data.Value<long?>("highestGeneration") ?? 0,
                    Target = ReadRecord(data["target"]),
                    Withdrawn = ReadStrings(data["withdrawn"]),
                    Pending = ReadRecord(data["pending"]),
                    Active = ReadRecord(data["active"]),
                    Previous = ReadRecord(data["previous"]),
                    Quarantined = ReadStrings(data["quarantined"]),
                };
                if (data["lastFailure"] is JObject failure && Enum.TryParse((string)failure["stage"], out PatchStage stage))
                {
                    state.LastFailure = new PatchFailureRecord { Stage = stage, Release = (string)failure["release"], Detail = (string)failure["detail"] };
                }
                // 换装了别的安装包：待试候选是按旧宿主核对的，不再沿用。
                if (state.ApplicationId != Scope.ApplicationId || state.HostVersion != Scope.HostVersion)
                {
                    state.ApplicationId = Scope.ApplicationId;
                    state.HostVersion = Scope.HostVersion;
                    state.Pending = null;
                }
                return state;
            }
            catch (Exception e)
            {
                var state = NewState();
                state.LastFailure = new PatchFailureRecord { Stage = PatchStage.Register, Detail = $"状态文件无法读取：{e.Message}" };
                return state;
            }
        }

        /// <summary>先写临时文件再替换，进程在任何时刻退出都只留下旧状态或新状态。</summary>
        public void Save(PatchState state)
        {
            Directory.CreateDirectory(Root);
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
                ["active"] = WriteRecord(state.Active),
                ["previous"] = WriteRecord(state.Previous),
                ["quarantined"] = new JArray(state.Quarantined.ToArray()),
                ["lastFailure"] = state.LastFailure == null
                    ? null
                    : new JObject { ["stage"] = state.LastFailure.Stage.ToString(), ["release"] = state.LastFailure.Release, ["detail"] = state.LastFailure.Detail },
            };
            string path = Path.Combine(Root, STATE_FILE);
            string temp = path + PART_SUFFIX;
            File.WriteAllText(temp, data.ToString(), new UTF8Encoding(false));
            Replace(temp, path);
        }

        public void RecordFailure(PatchStage stage, string release, string detail)
        {
            var state = Load();
            state.LastFailure = new PatchFailureRecord { Stage = stage, Release = release, Detail = detail };
            Save(state);
        }

        /// <summary>
        /// 选启动版本：当前可用版本完整校验通过才用，否则上个可用版本，否则内置基线。只读，不改记录。
        /// </summary>
        public PatchBoot SelectBoot()
        {
            var state = Load();
            var reasons = new List<string>();
            foreach (var record in new[] { state.Active, state.Previous })
            {
                if (record == null)
                {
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
            catch (PatchException e)
            {
                problems.Add(e.Message);
                return null;
            }
        }

        /// <summary>列出目录里缺失或长度、摘要不符的文件。</summary>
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

        public static bool IsIntact(string path, PatchFile file)
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == file.Length && PatchProtocol.Sha256File(path) == file.Sha256;
        }

        /// <summary>
        /// 回收：删掉待试、当前可用、上个可用与本次运行版本之外的版本目录，以及残留的临时文件。返回删掉的目录名。
        /// </summary>
        public List<string> CollectGarbage(string running)
        {
            var removed = new List<string>();
            if (!Directory.Exists(ReleasesRoot))
            {
                return removed;
            }
            var state = Load();
            var keep = new HashSet<string>(StringComparer.Ordinal) { running ?? string.Empty };
            foreach (var record in new[] { state.Pending, state.Active, state.Previous })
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

        /// <summary>把已校验的临时文件放到正式位置；目标已存在时用新内容替换。</summary>
        public static void Replace(string source, string target)
        {
            if (File.Exists(target))
            {
                File.Replace(source, target, null);
            }
            else
            {
                File.Move(source, target);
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
