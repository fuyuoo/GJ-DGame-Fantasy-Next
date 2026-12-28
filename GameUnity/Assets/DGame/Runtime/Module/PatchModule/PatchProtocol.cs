using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

// 整版补丁的签名协议（#297，发布端见 Tools/BuildTools/Patch/AndroidPatch.Common.ps1）。
// 本文件只依赖 .NET 与 Newtonsoft.Json：Test-AndroidPatch.ps1 直接编译它，核对发布端写出的入口和清单。
namespace DGame.Patch
{
    /// <summary>补丁准备与冷启动试用的失败阶段，写进失败记录；提示里显示为编号的字母（ProcedureBase.STAGE_CODES 按这里的顺序，新增阶段要一起加）。</summary>
    public enum PatchStage
    {
        Entry,
        Manifest,
        Host,
        Space,
        Download,
        Verify,
        Write,
        Register,
        /// <summary>上次启动的试用没走到提交就退出（#298）。</summary>
        Interrupted,
        Metadata,
        Assembly,
        Preload,
        Config,
        Startup,
    }

    /// <summary>失败原因，决定给玩家看哪句提示；数值就是提示里编号的后两位，不改已有的值。</summary>
    public enum PatchReason
    {
        /// <summary>连不上、断网或超时。</summary>
        Network = 1,
        /// <summary>服务器有回应，但没给出文件（404 等）。</summary>
        Server = 2,
        /// <summary>内容不符：验签、摘要、代次、范围或安装包要求对不上。</summary>
        Content = 3,
        Space = 4,
        Write = 5,
        /// <summary>资源、程序集或配置没能载入。</summary>
        Load = 6,
        /// <summary>补丁是给更旧的安装包的：本机用不上，按无需更新处理，不提示玩家。</summary>
        OlderHost = 7,
    }

    public sealed class PatchException : Exception
    {
        public PatchException(PatchStage stage, string message, PatchReason reason = PatchReason.Content) : base(message)
        {
            Stage = stage;
            Reason = reason;
        }

        public PatchStage Stage { get; }
        public PatchReason Reason { get; }
    }

    /// <summary>本安装包的补丁范围：渠道与环境决定入口与本地目录，宿主决定能接受的清单。</summary>
    public sealed class PatchScope
    {
        public string Channel;
        public string Environment;
        public string Platform = PatchProtocol.PLATFORM;
        public string PackageName;
        public string ApplicationId;
        public string HostVersion;
        public string PublicKeyXml;
    }

    public sealed class PatchEntry
    {
        public long Generation;
        public string Action;
        public string Release;
        public string Manifest;
        public string ManifestSha256;
        public List<string> Withdrawn = new List<string>();
        public bool IsBuiltin => Release == PatchProtocol.BUILTIN;
    }

    public sealed class PatchFile
    {
        public string Path;
        public long Length;
        public string Sha256;
    }

    public sealed class PatchRelease
    {
        public string Release;
        public string ManifestSha256;
        public byte[] EnvelopeBytes;
        public List<PatchFile> Files = new List<PatchFile>();

        public long TotalBytes
        {
            get
            {
                long total = 0;
                foreach (var file in Files)
                {
                    total += file.Length;
                }
                return total;
            }
        }
    }

    public static class PatchProtocol
    {
        public const string FORMAT = "dgame-signed/1";
        public const string ALGORITHM = "RSA-SHA256-PKCS1";
        public const string PLATFORM = "Android";
        public const string BUILTIN = "builtin";
        public const string MANIFEST_FILE = "release.json";

        /// <summary>入口相对请求根（UpdateSettings 的 &lt;地址&gt;/&lt;projectName&gt;/Android）的位置。</summary>
        public static string EntryKey(string channel) => $"{channel}/entry.json";

        /// <summary>版本目录里一个文件相对请求根的位置。</summary>
        public static string ReleaseKey(string channel, string release, string path) => $"{channel}/releases/{release}/{path}";

        /// <summary>版本目录里 YooAsset 的三个版本文件。</summary>
        public static string[] VersionFiles(string packageName, string release) =>
            new[] { $"{packageName}.version", $"{packageName}_{release}.hash", $"{packageName}_{release}.bytes" };

        public static string Sha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(bytes));
            }
        }

        public static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        public static string KeyId(string publicKeyXml)
        {
            using (var rsa = RSA.Create())
            {
                rsa.FromXmlString(publicKeyXml);
                return Sha256Hex(rsa.ExportParameters(false).Modulus).Substring(0, 16);
            }
        }

        /// <summary>验签并取出载荷；任何不符都按 <paramref name="stage"/> 抛出。</summary>
        public static JObject OpenEnvelope(byte[] bytes, string publicKeyXml, PatchStage stage)
        {
            JObject envelope;
            try
            {
                envelope = JObject.Parse(Encoding.UTF8.GetString(bytes));
            }
            catch (Exception)
            {
                throw new PatchException(stage, "验签失败：不是签名信封");
            }
            if (Text(envelope, "format") != FORMAT || Text(envelope, "alg") != ALGORITHM)
            {
                throw new PatchException(stage, $"验签失败：格式 {Text(envelope, "format")} / 算法 {Text(envelope, "alg")} 不受支持");
            }
            if (Text(envelope, "key") != KeyId(publicKeyXml))
            {
                throw new PatchException(stage, "验签失败：签名密钥不是可信公钥");
            }
            byte[] payload;
            byte[] signature;
            try
            {
                payload = Convert.FromBase64String(Text(envelope, "payload"));
                signature = Convert.FromBase64String(Text(envelope, "signature"));
            }
            catch (FormatException)
            {
                throw new PatchException(stage, "验签失败：信封内容不是 Base64");
            }
            using (var rsa = RSA.Create())
            {
                rsa.FromXmlString(publicKeyXml);
                if (!rsa.VerifyData(payload, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                {
                    throw new PatchException(stage, "验签失败：签名与内容不符");
                }
            }
            try
            {
                return JObject.Parse(Encoding.UTF8.GetString(payload));
            }
            catch (Exception)
            {
                throw new PatchException(stage, "验签通过但载荷不是 JSON");
            }
        }

        /// <summary>入口：签名、渠道、环境、平台，代次不低于已验真的最高代次。</summary>
        public static PatchEntry ReadEntry(byte[] bytes, PatchScope scope, long knownGeneration)
        {
            var data = OpenEnvelope(bytes, scope.PublicKeyXml, PatchStage.Entry);
            if (Text(data, "kind") != "entry")
            {
                throw new PatchException(PatchStage.Entry, $"不是入口：{Text(data, "kind")}");
            }
            CheckScope(data, scope, PatchStage.Entry);
            var entry = new PatchEntry
            {
                Generation = data.Value<long?>("generation") ?? 0,
                Action = Text(data, "action"),
                Release = Text(data, "release"),
                Manifest = Text(data, "manifest"),
                ManifestSha256 = Text(data, "manifestSha256"),
                Withdrawn = Strings(data["withdrawn"]),
            };
            if (entry.Generation <= 0 || string.IsNullOrEmpty(entry.Release))
            {
                throw new PatchException(PatchStage.Entry, "入口缺代次或发布号");
            }
            if (entry.Generation < knownGeneration)
            {
                throw new PatchException(PatchStage.Entry, $"旧代次重放：入口代次 {entry.Generation}，已验真的最高代次 {knownGeneration}");
            }
            if (!entry.IsBuiltin && (entry.Manifest != $"releases/{entry.Release}/{MANIFEST_FILE}" || !IsSha256(entry.ManifestSha256)))
            {
                throw new PatchException(PatchStage.Entry, $"入口指向的清单不符：{entry.Manifest}");
            }
            return entry;
        }

        /// <summary>
        /// 版本清单：与入口记下的摘要逐字节相同，归属、宿主与入口一致，文件名安全，DLL 都在文件表里且摘要一致。
        /// </summary>
        public static PatchRelease ReadRelease(byte[] bytes, PatchScope scope, PatchEntry entry)
        {
            string sha = Sha256Hex(bytes);
            if (sha != entry.ManifestSha256)
            {
                throw new PatchException(PatchStage.Manifest, $"清单与入口代次 {entry.Generation} 记下的摘要不符");
            }
            return ReadVerifiedRelease(bytes, scope, entry.Release);
        }

        /// <summary>读一份已落盘的签名清单（不再对照入口，只核签名、归属与宿主）。</summary>
        public static PatchRelease ReadVerifiedRelease(byte[] bytes, PatchScope scope, string release)
        {
            var data = OpenEnvelope(bytes, scope.PublicKeyXml, PatchStage.Manifest);
            if (Text(data, "kind") != "release")
            {
                throw new PatchException(PatchStage.Manifest, $"不是版本清单：{Text(data, "kind")}");
            }
            CheckScope(data, scope, PatchStage.Manifest);
            if (Text(data, "release") != release)
            {
                throw new PatchException(PatchStage.Manifest, $"清单发布号 {Text(data, "release")} 与入口 {release} 不符");
            }
            if (data["drill"] is JObject && !scope.Channel.StartsWith("qa-fault", StringComparison.Ordinal))
            {
                throw new PatchException(PatchStage.Manifest, "普通渠道收到故障演练清单");
            }
            var yoo = data["yooasset"] as JObject;
            if (yoo == null || Text(yoo, "package") != scope.PackageName || Text(yoo, "version") != release)
            {
                throw new PatchException(PatchStage.Manifest, "清单的资源包名或版本与发布号不符");
            }
            var client = data["host"]?["client"] as JObject;
            if (client == null)
            {
                throw new PatchException(PatchStage.Manifest, "清单缺宿主要求");
            }
            if (!string.IsNullOrEmpty(scope.ApplicationId) && Text(client, "applicationId") != scope.ApplicationId)
            {
                // 装更新的安装包也解决不了，不用 Host
                throw new PatchException(PatchStage.Manifest, $"清单要求应用 {Text(client, "applicationId")}，本机为 {scope.ApplicationId}");
            }
            if (!string.IsNullOrEmpty(scope.HostVersion) && Text(client, "bundleVersion") != scope.HostVersion)
            {
                throw HostMismatch(Text(client, "bundleVersion"), scope.HostVersion);
            }

            var result = new PatchRelease { Release = release, ManifestSha256 = Sha256Hex(bytes), EnvelopeBytes = bytes };
            var byPath = new Dictionary<string, PatchFile>(StringComparer.Ordinal);
            if (data["files"] is JArray files)
            {
                foreach (var token in files)
                {
                    var file = new PatchFile { Path = Text(token, "path"), Length = token.Value<long?>("length") ?? -1, Sha256 = Text(token, "sha256") };
                    if (!IsSafeName(file.Path) || file.Path == MANIFEST_FILE || file.Length < 0 || !IsSha256(file.Sha256) || byPath.ContainsKey(file.Path))
                    {
                        throw new PatchException(PatchStage.Manifest, $"清单文件项不合法：{file.Path}");
                    }
                    byPath.Add(file.Path, file);
                    result.Files.Add(file);
                }
            }
            foreach (string required in VersionFiles(scope.PackageName, release))
            {
                if (!byPath.ContainsKey(required))
                {
                    throw new PatchException(PatchStage.Manifest, $"清单缺资源包版本文件：{required}");
                }
            }
            var dlls = data["dlls"] as JObject;
            var hot = dlls?["hotUpdate"] as JArray;
            var aot = dlls?["aotMeta"] as JArray;
            if (hot == null || hot.Count == 0 || aot == null || aot.Count == 0)
            {
                throw new PatchException(PatchStage.Manifest, "清单缺热更或 AOT 元数据 DLL");
            }
            foreach (var dll in hot.Concat(aot))
            {
                if (!byPath.TryGetValue(Text(dll, "file"), out var file) || file.Sha256 != Text(dll, "sha256"))
                {
                    throw new PatchException(PatchStage.Manifest, $"DLL {Text(dll, "name")} 不在文件表或摘要不符");
                }
            }
            return result;
        }

        /// <summary>安装包版本不同的补丁一律不收，这里只分清原因：按数字比较，要求更高、本机更高，或版本号看不懂。</summary>
        private static PatchException HostMismatch(string required, string installed)
        {
            string message = $"清单要求安装包 {required}，本机为 {installed}";
            if (!Version.TryParse(required, out var need) || !Version.TryParse(installed, out var have))
            {
                return new PatchException(PatchStage.Manifest, message);
            }
            return new PatchException(PatchStage.Host, message, need > have ? PatchReason.Content : PatchReason.OlderHost);
        }

        private static void CheckScope(JObject data, PatchScope scope, PatchStage stage)
        {
            if (Text(data, "channel") != scope.Channel)
            {
                throw new PatchException(stage, $"错渠道：{Text(data, "channel")}，本机为 {scope.Channel}");
            }
            if (Text(data, "environment") != scope.Environment || Text(data, "platform") != scope.Platform)
            {
                throw new PatchException(stage, $"错环境：{Text(data, "environment")}/{Text(data, "platform")}");
            }
        }

        /// <summary>版本目录是平铺的：只许字母、数字、点、下划线、连字符。</summary>
        public static bool IsSafeName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 200 || name == "." || name == "..")
            {
                return false;
            }
            foreach (char c in name)
            {
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '_' || c == '-'))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsSha256(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }
            foreach (char c in value)
            {
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f'))
                {
                    return false;
                }
            }
            return true;
        }

        private static string Text(JToken token, string name) => token?[name]?.Type == JTokenType.String ? (string)token[name] : null;

        private static List<string> Strings(JToken token)
        {
            var list = new List<string>();
            if (token is JArray array)
            {
                foreach (var item in array)
                {
                    list.Add((string)item);
                }
            }
            else if (token?.Type == JTokenType.String)
            {
                list.Add((string)token);
            }
            return list;
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
            {
                builder.Append(b.ToString("x2"));
            }
            return builder.ToString();
        }

        private static IEnumerable<JToken> Concat(this JArray first, JArray second)
        {
            foreach (var item in first)
            {
                yield return item;
            }
            foreach (var item in second)
            {
                yield return item;
            }
        }
    }
}
