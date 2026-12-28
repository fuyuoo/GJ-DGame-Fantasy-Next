using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.Patch;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace DGame.Tests
{
    /// <summary>
    /// 整版候选的下载与校验（#297）：用隔离目录作受控缓存、受控补丁站与一次性测试密钥，
    /// 逐项模拟断网、退出、空间不足、错签名、坏清单、坏 DLL、缺件和清单与入口不符，
    /// 断言当前可用、上个可用与内置版本不受影响，失败记录指出阶段，候选只在完整校验后登记为待试。
    /// </summary>
    public class AndroidPatchDownloadTests
    {
        private PatchFixture m_fx;

        [SetUp]
        public void SetUp() => m_fx = new PatchFixture();

        [TearDown]
        public void TearDown() => m_fx.Dispose();

        [Test]
        public void FirstLaunchWithoutRecordsBootsTheBuiltinVersionWhenThePatchSiteIsOfflineSlowOrEmpty()
        {
            Assert.That(Run(m_fx.Store.SelectBootAsync()).IsBuiltin, Is.True, "没有版本记录用完整内置版本");

            foreach (var error in new[] { PatchNetError.Offline, PatchNetError.Timeout })
            {
                m_fx.Transport.FailAll = error;
                var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
                Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed), error.ToString());
                Assert.That(check.Stage, Is.EqualTo(PatchStage.Entry));
                Assert.That(check.Detail, Does.Contain(error.ToString()));
                Assert.That(m_fx.Store.Load().LastFailure.Stage, Is.EqualTo(PatchStage.Entry));
            }
            m_fx.Transport.FailAll = PatchNetError.None;
            var empty = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(empty.Kind, Is.EqualTo(PatchCheckKind.Failed), "补丁站还没有入口");
            Assert.That(empty.Detail, Does.Contain("NotFound"));
            Assert.That(m_fx.Transport.Requests.Count(url => url.StartsWith(PatchFixture.FALLBACK)), Is.GreaterThan(0), "主地址失败后读备地址");

            var state = m_fx.Store.Load();
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.Active, Is.Null);
            Assert.That(Run(m_fx.Store.SelectBootAsync()).IsBuiltin, Is.True, "检查失败后仍用内置版本");
        }

        [Test]
        public void ExistingRecordsAreTrustedOnlyWhenTheWholeVersionVerifies()
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r2"));

            m_fx.Damage("r2", "ui.bundle");
            var boot = Run(m_fx.Store.SelectBootAsync());
            Assert.That(boot.Release, Is.EqualTo("r1"), "当前版本缺损时用上个可用版本");
            Assert.That(boot.Reason, Does.Contain("r2").And.Contain("ui.bundle"));

            File.Delete(Path.Combine(m_fx.Store.Releases.Dir("r1"), PatchProtocol.MANIFEST_FILE));
            boot = Run(m_fx.Store.SelectBootAsync());
            Assert.That(boot.IsBuiltin, Is.True, "两个记录都不完整时回内置");
            Assert.That(boot.Reason, Does.Contain("缺签名清单"));
            Assert.That(m_fx.Store.Load().Active.Release, Is.EqualTo("r2"), "选启动版本只读，不改记录");
        }

        [Test]
        public void CandidateIsRegisteredAsPendingOnlyAfterTheWholeVersionVerifies()
        {
            m_fx.Install("r1", active: true);
            var activeBefore = m_fx.Snapshot("r1");
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");

            var preparer = m_fx.NewPreparer("r1");
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download));
            Assert.That(check.Missing.Select(f => f.Path), Is.EquivalentTo(m_fx.FileNames("r2")));

            var progress = new List<PatchProgress>();
            var outcome = Run(preparer.PrepareAsync(check, progress.Add, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
            Assert.That(outcome.Reused, Is.EqualTo(1), "与当前版本摘要相同的 AOT 元数据直接复用");
            Assert.That(progress.Last().DoneBytes, Is.EqualTo(progress.Last().TotalBytes));

            var state = m_fx.Store.Load();
            Assert.That(state.Pending.Release, Is.EqualTo("r2"));
            Assert.That(state.Pending.Generation, Is.EqualTo(1));
            Assert.That(state.Active.Release, Is.EqualTo("r1"), "准备候选不改当前可用版本");
            Assert.That(m_fx.Snapshot("r1"), Is.EqualTo(activeBefore), "当前版本目录未被写入");
            Assert.That(m_fx.Store.Releases.Verify(state.Pending), Is.Empty);
            Assert.That(Directory.GetFiles(m_fx.Store.Releases.Dir("r2"), "*" + PatchStore.PART_SUFFIX), Is.Empty);

            m_fx.Transport.Requests.Clear();
            var again = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(again.Kind, Is.EqualTo(PatchCheckKind.Ready), "重复进入：已完成的候选不再下载");
            Assert.That(m_fx.Transport.Requests, Is.EqualTo(new[] { m_fx.Url(PatchProtocol.EntryKey(PatchFixture.CHANNEL)) }));
        }

        public enum Fault
        {
            Disconnect,
            ProcessExit,
            NoSpace,
            WrongSignature,
            BrokenManifest,
            BrokenDll,
            MissingBundle,
            ManifestNotFromEntry,
        }

        [TestCase(Fault.Disconnect, PatchStage.Download)]
        [TestCase(Fault.ProcessExit, null)]
        [TestCase(Fault.NoSpace, PatchStage.Space)]
        [TestCase(Fault.WrongSignature, PatchStage.Entry)]
        [TestCase(Fault.BrokenManifest, PatchStage.Manifest)]
        [TestCase(Fault.BrokenDll, PatchStage.Verify)]
        [TestCase(Fault.MissingBundle, PatchStage.Download)]
        [TestCase(Fault.ManifestNotFromEntry, PatchStage.Manifest)]
        public void FaultsKeepActivePreviousAndBuiltinIntactAndNameTheStage(Fault fault, PatchStage? stage)
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            var before = m_fx.Snapshot("r1") + m_fx.Snapshot("r2");
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(1, "r3", manifestSha: fault == Fault.ManifestNotFromEntry ? m_fx.ManifestSha("r1") : null,
                key: fault == Fault.WrongSignature ? RSA.Create(2048) : null);
            switch (fault)
            {
                case Fault.BrokenManifest:
                    m_fx.Transport.Objects[m_fx.Url(PatchProtocol.ReleaseKey(PatchFixture.CHANNEL, "r3", PatchProtocol.MANIFEST_FILE))] = Encoding.UTF8.GetBytes("{\"format\":");
                    break;
                case Fault.BrokenDll:
                    m_fx.Transport.Objects[m_fx.Url(PatchProtocol.ReleaseKey(PatchFixture.CHANNEL, "r3", "gamelogic.rawfile"))] = Encoding.UTF8.GetBytes("broken dll");
                    break;
                case Fault.MissingBundle:
                    m_fx.Transport.Objects.Remove(m_fx.Url(PatchProtocol.ReleaseKey(PatchFixture.CHANNEL, "r3", "ui.bundle")));
                    break;
                case Fault.NoSpace:
                    m_fx.Disk.Available = 100;
                    break;
            }

            var preparer = m_fx.NewPreparer("r2");
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            PatchStage? failed = check.Kind == PatchCheckKind.Failed ? check.Stage : (PatchStage?)null;
            if (failed == null)
            {
                Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download));
                using (var cancel = new CancellationTokenSource())
                {
                    if (fault == Fault.Disconnect)
                    {
                        m_fx.Transport.FailAfter = 3;
                    }
                    if (fault == Fault.ProcessExit)
                    {
                        // 进程在请求第 3 个版本文件时退出（前两次请求是入口与清单）：之后的回调与写入都不再发生。
                        m_fx.Transport.OnRequest = count => { if (count == 5) cancel.Cancel(); };
                    }
                    var outcome = Run(preparer.PrepareAsync(check, null, cancel.Token));
                    Assert.That(outcome.Kind, Is.EqualTo(fault == Fault.ProcessExit ? PatchOutcomeKind.Cancelled : PatchOutcomeKind.Failed), outcome.Detail);
                    failed = outcome.Kind == PatchOutcomeKind.Failed ? outcome.Stage : (PatchStage?)null;
                }
            }

            Assert.That(failed, Is.EqualTo(stage));
            var state = m_fx.Store.Load();
            if (stage != null)
            {
                Assert.That(state.LastFailure.Stage, Is.EqualTo(stage), "失败记录指出阶段");
                Assert.That(state.LastFailure.Detail, Is.Not.Empty);
            }
            Assert.That(state.Pending, Is.Null, "失败或中断都不登记候选");
            Assert.That(state.Active.Release, Is.EqualTo("r2"));
            Assert.That(state.Previous.Release, Is.EqualTo("r1"));
            Assert.That(m_fx.Snapshot("r1") + m_fx.Snapshot("r2"), Is.EqualTo(before), "当前与上个可用版本的文件逐字节不变");
            Assert.That(m_fx.Store.Releases.Verify(state.Active), Is.Empty);
            Assert.That(m_fx.Store.Releases.Verify(state.Previous), Is.Empty);
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r2"), "下次启动仍用当前可用版本（内置基线不在受控缓存里，始终可回）");
            string candidateDir = m_fx.Store.Releases.Dir("r3");
            var written = Directory.Exists(candidateDir) ? Directory.GetFiles(candidateDir) : Array.Empty<string>();
            foreach (string path in written.Where(p => !p.EndsWith(PatchStore.PART_SUFFIX)))
            {
                Assert.That(m_fx.IsServed("r3", Path.GetFileName(path)), Is.True, $"候选目录里只有校验通过的正式文件：{Path.GetFileName(path)}");
            }
        }

        [Test]
        public void RetryAfterAnInterruptionOnlyFetchesMissingOrDamagedFiles()
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            m_fx.Transport.FailAfter = 3;
            var first = Run(m_fx.NewPreparer().PrepareAsync(check, null, CancellationToken.None));
            Assert.That(first.Kind, Is.EqualTo(PatchOutcomeKind.Failed));
            Assert.That(first.Downloaded, Is.EqualTo(3));
            m_fx.Damage("r2", check.Missing[0].Path);
            File.WriteAllText(Path.Combine(m_fx.Store.Releases.Dir("r2"), "ui.bundle.dead.part"), "左下的临时文件");

            // 新进程：新的状态读取与准备器
            m_fx.Transport.FailAfter = -1;
            m_fx.Transport.Requests.Clear();
            var preparer = m_fx.NewPreparer();
            var retry = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(retry.Missing.Count, Is.EqualTo(m_fx.FileNames("r2").Count - 2), "两个已校验的文件不再下载，损坏的那个重下");
            var outcome = Run(preparer.PrepareAsync(retry, null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
            Assert.That(outcome.Downloaded, Is.EqualTo(retry.Missing.Count));
            Assert.That(m_fx.Transport.Requests.Count(url => url.Contains("/releases/r2/") && !url.EndsWith(PatchProtocol.MANIFEST_FILE)), Is.EqualTo(retry.Missing.Count));
            Assert.That(Run(m_fx.Store.CollectGarbageAsync(PatchProtocol.BUILTIN)), Is.Empty);
            Assert.That(Directory.GetFiles(m_fx.Store.Releases.Dir("r2"), "*" + PatchStore.PART_SUFFIX), Is.Empty, "回收清掉残留临时文件");
        }

        [Test]
        public void UpdateReusesFilesShippedInTheApp()
        {
            // 同内容补丁：资源包都在安装包里，只有版本文件是新的。
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.ShipInApp("r2");
            var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(check.Missing.Select(f => f.Path), Is.EquivalentTo(m_fx.FileNames("r2")), "空间仍按全部要写入的文件算");
            var outcome = Run(m_fx.NewPreparer().PrepareAsync(check, null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
            Assert.That(m_fx.RequestedFiles("r2"), Is.EquivalentTo(PatchFixture.VersionFiles("r2")));
            Assert.That(outcome.Reused, Is.EqualTo(m_fx.FileNames("r2").Count - 3));
            Assert.That(m_fx.Store.Releases.Verify(m_fx.Store.Load().Pending), Is.Empty);
        }

        [TestCase(true, TestName = "ShippedFileWithAnotherDigestIsDownloaded(内容不同)")]
        [TestCase(false, TestName = "ShippedFileWithAnotherDigestIsDownloaded(读不出)")]
        public void ShippedFileWithAnotherDigestIsDownloaded(bool readable)
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.ShipInApp("r2");
            m_fx.PromptBytes = 1048576;
            m_fx.Builtin.Files["ui.bundle"] = readable ? Encoding.UTF8.GetBytes("damaged") : null;
            var preparer = m_fx.NewPreparer();
            var outcome = Run(preparer.PrepareAsync(Run(preparer.CheckAsync(CancellationToken.None)), null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
            Assert.That(m_fx.RequestedFiles("r2"), Is.EquivalentTo(PatchFixture.VersionFiles("r2").Append("ui.bundle")));
            Assert.That(m_fx.Store.Releases.Verify(m_fx.Store.Load().Pending), Is.Empty);
        }

        [TestCase(2)]
        [TestCase(4)]
        public void ProgressMovesInsideALargeFile(int parallel)
        {
            const int LARGE = 4 * 1048576;
            m_fx.ParallelDownloads = parallel;
            m_fx.Publish("r2", "b", uiBundle: new byte[LARGE]);
            m_fx.SetEntry(1, "r2");
            var held = m_fx.FileNames("r2").ToDictionary(file => file, file => m_fx.Transport.Defer(m_fx.FileUrl("r2", file)));
            var progress = new List<PatchProgress>();
            var preparer = m_fx.NewPreparer();
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            var download = preparer.PrepareAsync(check, progress.Add, CancellationToken.None);

            // 除大文件外逐个放行：同时下的始终不超过设定的个数。
            int most = m_fx.Transport.InFlight;
            for (string file; (file = m_fx.RequestedFiles("r2").FirstOrDefault(name => name != "ui.bundle" && held.ContainsKey(name))) != null;)
            {
                held[file].TrySetResult(PatchResponse.Of(m_fx.Transport.Objects[m_fx.FileUrl("r2", file)]));
                held.Remove(file);
                most = Math.Max(most, m_fx.Transport.InFlight);
            }
            Assert.That(most, Is.EqualTo(parallel));
            Assert.That(m_fx.Transport.InFlight, Is.EqualTo(1), "只剩大文件");

            long small = check.DownloadBytes - LARGE;
            progress.Clear();
            string large = m_fx.FileUrl("r2", "ui.bundle");
            foreach (long received in new long[] { 1000, 1048576, 3 * 1048576 })
            {
                m_fx.Transport.Receive(large, received);
                Assert.That(progress.Last().DoneBytes, Is.EqualTo(small + received));
            }
            held["ui.bundle"].TrySetResult(PatchResponse.Of(new byte[LARGE]));
            Assert.That(Run(download).Kind, Is.EqualTo(PatchOutcomeKind.Ready));
            Assert.That(progress.Select(p => p.DoneBytes), Is.Ordered.And.Unique);
            Assert.That(progress.Last().DoneBytes, Is.EqualTo(check.DownloadBytes));
            Assert.That(progress.Last().TotalBytes, Is.EqualTo(check.DownloadBytes));
        }

        [TestCase(2)]
        [TestCase(4)]
        public void FirstFailureStopsTheOtherDownloadsAndIsTheOneReported(int parallel)
        {
            m_fx.ParallelDownloads = parallel;
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.Transport.AbortOnCancel = true;
            var held = m_fx.FileNames("r2").ToDictionary(file => file, file => m_fx.Transport.Defer(m_fx.FileUrl("r2", file)));
            var preparer = m_fx.NewPreparer();
            var download = preparer.PrepareAsync(Run(preparer.CheckAsync(CancellationToken.None)), null, CancellationToken.None);
            var started = m_fx.RequestedFiles("r2");
            Assert.That(started, Has.Count.EqualTo(parallel));

            held[started[1]].TrySetResult(PatchResponse.Of(Encoding.UTF8.GetBytes("broken")));
            var outcome = Run(download);
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Failed), "其余的被停下，不算玩家取消");
            Assert.That(outcome.Stage, Is.EqualTo(PatchStage.Verify));
            Assert.That(outcome.Detail, Does.Contain(started[1]));
            Assert.That(m_fx.RequestedFiles("r2"), Is.EqualTo(started), "失败后不再开始新的下载");
            Assert.That(Directory.GetFiles(m_fx.Store.Releases.Dir("r2")), Is.Empty);
        }

        [Test]
        public void BuiltinCatalogListsTheShippedBundles()
        {
            var names = new[] { "ui_01.bundle", "gamelogic_02.rawfile" };
            Assert.That(PatchFileSystem.ReadBuiltinNames(BuiltinCatalogProbe.Write(names)), Is.EquivalentTo(names));
            Assert.That(PatchFileSystem.BuiltinUrl("DefaultPackage", "ui_01.bundle"), Does.StartWith("file:///").And.EndWith("/StreamingAssets/yoo/DefaultPackage/ui_01.bundle"));
        }

        [Test]
        public void LateCallbacksOfAnOldDownloadCannotSwitchOrCorruptAnything()
        {
            m_fx.Install("r1", active: true);
            var activeBefore = m_fx.Snapshot("r1");
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            string late = m_fx.Url(PatchProtocol.ReleaseKey(PatchFixture.CHANNEL, "r2", "ui.bundle"));

            var oldSession = new CancellationTokenSource();
            var oldCheck = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            var deferred = m_fx.Transport.Defer(late);
            int oldProgress = 0;
            var oldTask = m_fx.NewPreparer("r1").PrepareAsync(oldCheck, _ => oldProgress++, oldSession.Token);
            Assert.That(oldTask.Status, Is.EqualTo(UniTaskStatus.Pending), "旧会话卡在一个文件上");

            // 重复进入：旧会话被取消，新会话完成并登记。
            oldSession.Cancel();
            m_fx.Transport.Deferred.Remove(late);
            var newCheck = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            var newOutcome = Run(m_fx.NewPreparer("r1").PrepareAsync(newCheck, null, CancellationToken.None));
            Assert.That(newOutcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), newOutcome.Detail);
            string pendingSha = m_fx.Store.Load().Pending.ManifestSha256;
            var candidate = m_fx.Snapshot("r2");
            int progressBefore = oldProgress;

            // 旧回调迟到，带回的是错的内容。
            deferred.TrySetResult(PatchResponse.Of(Encoding.UTF8.GetBytes("late and wrong")));
            var oldOutcome = oldTask.GetAwaiter().GetResult();
            Assert.That(oldOutcome.Kind, Is.EqualTo(PatchOutcomeKind.Cancelled));
            Assert.That(oldProgress, Is.EqualTo(progressBefore), "迟到回调不再推进进度");
            var state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
            Assert.That(state.Pending.ManifestSha256, Is.EqualTo(pendingSha));
            Assert.That(state.LastFailure, Is.Null, "取消不是失败");
            Assert.That(m_fx.Snapshot("r2"), Is.EqualTo(candidate), "候选文件未被迟到内容覆盖");
            Assert.That(m_fx.Snapshot("r1"), Is.EqualTo(activeBefore));
        }

        [Test]
        public void WithdrawQuarantineOldEntryReplayAndOfflineRestartDoNotKeepACandidate()
        {
            // 受控的资源包名不带内容哈希，几个版本之间同名不同内容；差的这点字节不用再问。
            m_fx.PromptBytes = 1048576;
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(2, "r2");
            byte[] oldEntry = m_fx.EntryBytes;
            Prepare("r1");
            Assert.That(m_fx.Store.Load().Pending.Release, Is.EqualTo("r2"));

            // 下载完后撤回：入口代次 3 指回 r1。
            m_fx.SetEntry(3, "r1", action: "withdraw", withdrawn: new[] { "r2" });
            var check = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.UpToDate));
            var state = m_fx.Store.Load();
            Assert.That(state.Pending, Is.Null, "撤回后候选作废");
            Assert.That(state.HighestGeneration, Is.EqualTo(3));
            Assert.That(state.Withdrawn, Is.EqualTo(new[] { "r2" }));

            // 重放旧入口：代次 2 低于已验真的 3。
            m_fx.EntryBytes = oldEntry;
            check = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            Assert.That(check.Detail, Does.Contain("旧代次重放"));
            state = m_fx.Store.Load();
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.HighestGeneration, Is.EqualTo(3), "最高代次不降低");

            // 隔离后重放：r3 试用失败被隔离（#298 写入），同一入口不再准备它。
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(4, "r3");
            Prepare("r1");
            state = m_fx.Store.Load();
            state.Pending = null;
            state.Quarantined.Add("r3");
            m_fx.Store.Save(state);
            m_fx.Transport.Requests.Clear();
            check = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.UpToDate));
            Assert.That(m_fx.Store.Load().Pending, Is.Null);
            Assert.That(m_fx.Transport.Requests, Has.Count.EqualTo(1), "只读入口，不下载隔离版本");

            // 断网再启：入口读不到，登记不变，启动仍用当前可用版本。
            m_fx.Publish("r4", "d");
            m_fx.SetEntry(5, "r4");
            Prepare("r1");
            m_fx.Transport.FailAll = PatchNetError.Offline;
            check = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r1"), "断网时不切换到候选");
        }

        [Test]
        public void StateKeepsScopeTargetPendingUsedAndQuarantineApartWithoutCredentials()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");

            string text = File.ReadAllText(Path.Combine(m_fx.Store.Root, "state.json"));
            var data = JObject.Parse(text);
            Assert.That(data.Properties().Select(p => p.Name), Is.EquivalentTo(new[]
            {
                "schema", "channel", "environment", "applicationId", "hostVersion", "highestGeneration", "target", "withdrawn",
                "pending", "trial", "active", "previous", "quarantined", "lastFailure",
            }));
            Assert.That(m_fx.Store.Root, Does.EndWith(Path.Combine(PatchFixture.ENVIRONMENT, PatchFixture.CHANNEL)), "环境与渠道各占一个目录");
            Assert.That(text, Does.Not.Match("(?i)account|token|password|session|ticket"), "不留账号凭据");

            // 换了安装包：按旧宿主核对的候选不再沿用。
            var other = new PatchStore(m_fx.Store.Root, m_fx.ScopeWith(hostVersion: "9.9.9"));
            Assert.That(other.Load().Pending, Is.Null);
            Assert.That(other.Load().Active.Release, Is.EqualTo("r1"));
        }

        [Test]
        public void RegisteringACandidateAndCommittingItsTrialEachClearTheLastFailure()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.Store.RecordFailure(PatchStage.Download, "r2", "受控");
            Prepare("r1");
            Assert.That(m_fx.Store.Load().LastFailure, Is.Null, "登记待试后清掉");

            var process = new PatchLaunch(m_fx.Store, m_fx.NewPreparer());
            Assert.That(Run(process.SelectAsync(CancellationToken.None)).IsTrial, Is.True);
            m_fx.Store.RecordFailure(PatchStage.Entry, "r2", "受控");
            Assert.That(process.Commit(), Is.True);
            Assert.That(m_fx.Store.Load().LastFailure, Is.Null, "提交为当前可用后清掉");
        }

        [TestCase("r3", TestName = "SameGenerationWithAnotherReleaseIsRefused")]
        [TestCase("r2", TestName = "SameGenerationWithAnotherManifestIsRefused")]
        public void SameGenerationWithDifferentContentIsRefused(string release)
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");
            string sha = m_fx.ManifestSha("r2");
            m_fx.Publish(release, "other");
            m_fx.SetEntry(1, release);

            var check = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            Assert.That(check.Stage, Is.EqualTo(PatchStage.Entry));
            Assert.That(check.Detail, Does.Contain("同代次异物"));
            var boot = Run(new PatchLaunch(m_fx.Store, m_fx.NewPreparer()).SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"), "冷启动复核同样拒绝，不试用");

            var state = m_fx.Store.Load();
            foreach (var record in new[] { state.Target, state.Pending })
            {
                Assert.That(record.Release, Is.EqualTo("r2"), "目标与待试都不变");
                Assert.That(record.ManifestSha256, Is.EqualTo(sha));
                Assert.That(record.Generation, Is.EqualTo(1));
            }
        }

        [TestCase("")]
        [TestCase("{\"schema\": 1, \"highestGen")]
        [TestCase("not json")]
        public void CorruptStateIsKeptAsideAndOldEntriesStayRefused(string corrupt)
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(4, "r2");
            byte[] oldEntry = m_fx.EntryBytes;
            m_fx.SetEntry(5, "r2");
            byte[] currentEntry = m_fx.EntryBytes;
            Prepare(PatchProtocol.BUILTIN);

            string path = Path.Combine(m_fx.Store.Root, "state.json");
            File.WriteAllText(path, corrupt);
            m_fx.EntryBytes = oldEntry;
            var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            Assert.That(check.Detail, Does.Contain("旧代次重放"));
            Assert.That(File.ReadAllText(path + PatchStore.CORRUPT_SUFFIX), Is.EqualTo(corrupt), "坏文件原样保留");
            Assert.That(m_fx.Store.Load().HighestGeneration, Is.EqualTo(5));

            m_fx.EntryBytes = currentEntry;
            check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), "同代次的真入口照常可用");
            Assert.That(check.Missing, Is.Empty, "已下载的文件不重下");
        }

        [TestCase("r3", TestName = "SameGenerationStaysRefusedAfterStateIsLost(另一个版本)")]
        [TestCase("r2", TestName = "SameGenerationStaysRefusedAfterStateIsLost(另一份清单)")]
        [TestCase(PatchProtocol.BUILTIN, TestName = "SameGenerationStaysRefusedAfterStateIsLost(内置版本)")]
        public void SameGenerationStaysRefusedAfterStateIsLost(string release)
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(5, "r2");
            byte[] realEntry = m_fx.EntryBytes;
            Prepare(PatchProtocol.BUILTIN);
            if (release == PatchProtocol.BUILTIN)
            {
                m_fx.SetEntry(5, release, manifestSha: string.Empty);
            }
            else
            {
                m_fx.Publish(release, "other");
                m_fx.SetEntry(5, release);
            }
            byte[] otherEntry = m_fx.EntryBytes;

            File.WriteAllText(Path.Combine(m_fx.Store.Root, "state.json"), "{");
            // 连着两个进程都拒绝：第一次读坏后重写的记录也带着它。
            for (int start = 0; start < 2; start++)
            {
                m_fx.EntryBytes = otherEntry;
                var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
                Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
                Assert.That(check.Stage, Is.EqualTo(PatchStage.Entry));
                Assert.That(check.Detail, Does.Contain("同代次异物"));
            }
            Assert.That(m_fx.Store.RegisterEntry(realEntry).Release, Is.EqualTo("r2"), "原来的入口照常接受");
        }

        [Test]
        public void UnreadableLocalFilesAreDownloadedInsteadOfFailingTheUpdate()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.PromptBytes = 1048576;
            var preparer = m_fx.NewPreparer("r1");
            // 别的版本目录里可复用的文件读不出：不复用，照常下载。
            using (new FileStream(Path.Combine(m_fx.Store.Releases.Dir("r1"), "mscorlib.rawfile"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var check = Run(preparer.CheckAsync(CancellationToken.None));
                var outcome = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
                Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
                Assert.That(outcome.Reused, Is.EqualTo(0));
            }
            // 候选目录里已有的文件读不出：列为要重新下载，不报检查失败。
            using (new FileStream(Path.Combine(m_fx.Store.Releases.Dir("r2"), "ui.bundle"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var again = Run(preparer.CheckAsync(CancellationToken.None));
                Assert.That(again.Kind, Is.EqualTo(PatchCheckKind.Download), again.Detail);
                Assert.That(again.Missing.Select(f => f.Path), Is.EqualTo(new[] { "ui.bundle" }));
            }
        }

        [Test]
        public void EntryPointingAtItsOwnWithdrawnReleaseIsNotACandidate()
        {
            // 这种候选永远登记不上；若仍报“需要下载”，文件齐全时启动流程会不经确认地反复重查。
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2", withdrawn: new[] { "r2" });
            Assert.That(Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate));
        }

        [Test]
        public void HostMismatchAndSameReleaseNumberWithDifferentContentAreRefused()
        {
            m_fx.Publish("r2", "b", applicationId: "com.other.app");
            m_fx.SetEntry(1, "r2");
            var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            Assert.That(check.Stage, Is.EqualTo(PatchStage.Manifest), "装更新的安装包也解决不了，不提示装新包");
            Assert.That(check.Detail, Does.Contain("com.other.app"));

            m_fx.Install("r1", previous: true);
            var before = m_fx.Snapshot("r1");
            m_fx.Publish("r1", "other");
            m_fx.SetEntry(2, "r1");
            check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Failed));
            Assert.That(check.Detail, Does.Contain("同号异物"));
            Assert.That(m_fx.Snapshot("r1"), Is.EqualTo(before));
        }

        [TestCase("1.10", "1.9", PatchCheckKind.Failed, PatchStage.Host)]
        [TestCase("1.9", "1.10", PatchCheckKind.UpToDate, null)]
        [TestCase("1.0", "1.1", PatchCheckKind.UpToDate, null)]
        [TestCase("beta", "1.1", PatchCheckKind.Failed, PatchStage.Manifest)]
        public void OnlyAReleaseForANewerAppIsRefused(string required, string installed, PatchCheckKind kind, PatchStage? stage)
        {
            m_fx.Publish("r2", "b", hostVersion: required);
            m_fx.SetEntry(1, "r2");
            var store = new PatchStore(m_fx.Store.Root, m_fx.ScopeWith(hostVersion: installed));
            var check = Run(m_fx.NewPreparer(store: store).CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(kind), check.Detail);
            Assert.That(check.Kind == PatchCheckKind.Failed ? check.Stage : (PatchStage?)null, Is.EqualTo(stage));
            Assert.That(store.Load().LastFailure?.Stage, Is.EqualTo(stage), "本机更新时不算失败");
            Assert.That(m_fx.RequestedFiles("r2"), Is.Empty, "安装包不符的补丁都不下载");
            Assert.That(store.Load().Pending, Is.Null);
            Assert.That(Run(store.SelectBootAsync()).IsBuiltin, Is.True);

            // 本机更新也只放过版本要求这一项：清单和入口记下的对不上照样报失败。
            m_fx.SetEntry(2, "r2", manifestSha: new string('0', 64));
            Assert.That(Run(m_fx.NewPreparer(store: store).CheckAsync(CancellationToken.None)).Stage, Is.EqualTo(PatchStage.Manifest));
        }

        [Test]
        public void SameAddressIsNotAskedTwiceForAFile()
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            m_fx.Transport.Objects.Remove(m_fx.FileUrl("r2", "ui.bundle"));
            var preparer = m_fx.NewPreparer(fallback: PatchFixture.MAIN);
            var outcome = Run(preparer.PrepareAsync(Run(preparer.CheckAsync(CancellationToken.None)), null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Failed));
            Assert.That(m_fx.RequestedFiles("r2").Count(file => file == "ui.bundle"), Is.EqualTo(1));
        }

        [Test]
        public void GarbageCollectionKeepsPendingActivePreviousAndTheRunningVersion()
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            m_fx.Install("r0");
            m_fx.Install("r9");
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(1, "r3");
            Prepare("r9");

            var removed = Run(m_fx.Store.CollectGarbageAsync("r9"));
            Assert.That(removed, Is.EqualTo(new[] { "r0" }));
            Assert.That(Directory.GetDirectories(m_fx.Store.Releases.Root).Select(Path.GetFileName), Is.EquivalentTo(new[] { "r1", "r2", "r3", "r9" }));
        }

        [Test]
        public void ShippedPatchSettingsMatchTheReleaseTool()
        {
            var settings = Settings.UpdateSettings;
            string tool = File.ReadAllText(Path.Combine(UnityEngine.Application.dataPath, "../../Tools/BuildTools/Patch/patch-signing.public.xml")).Trim();
            Assert.That(settings.PatchPublicKey, Is.EqualTo(tool), "安装包内的验签公钥与发布工具相同");
            Assert.That(settings.PatchChannel, Does.Match("^[a-z0-9][a-z0-9-]{1,31}$"));
            Assert.That(settings.PatchEnvironment, Does.Match("^invite-[a-z0-9-]+$"));
            Assert.That(settings.GetResDownloadPath(), Does.EndWith("/Android").Or.EndWith("/Windows64"), "请求根固定为 <地址>/<projectName>/<平台>");
        }

        [Test]
        public void PlayerForbidsCleartextPatchSourcesAndUnsentRequestsBecomeFailures()
        {
            // 补丁只走 HTTPS；Player 禁止明文，UnityWebRequest 对 http:// 发请求时抛 InvalidOperationException（Editor 不拦，只能核设置）。
            Assert.That(UnityEditor.PlayerSettings.insecureHttpOption, Is.EqualTo(UnityEditor.InsecureHttpOption.NotAllowed));

            // 请求没能发出的异常（这里用不合法的地址触发）转成失败结果，调用方照常换来源、提示重试，不让启动流程卡住。
            var response = Run(new UnityPatchTransport().GetAsync("http://[bad/entry.json", 5, 0, null, CancellationToken.None));
            Assert.That(response.Ok, Is.False);
            Assert.That(response.Error, Is.EqualTo(PatchNetError.Http));
            Assert.That(response.Detail, Does.Contain("UriFormatException"));
        }

        [Test]
        public void SlowDownloadKeepsGoingWhileBytesArriveAndFailsOnlyAfterAStall()
        {
            // #299 M09：补丁站约 450 KB/s，10 MB 的包要 20 多秒；期限是“连续多久没收到新数据”，不是整次请求的总时长。
            const int STALL = 15;
            const long FILE = 10 * 1048576L;
            double now = 0;
            long received = 0;
            // 每 0.5 秒一帧；每 10 秒到一批 1 MB（约 100 KB/s，批间空 10 秒，短于阈值）。
            UniTask Frame(long burst, double stopAt)
            {
                now += 0.5;
                if (now <= stopAt && now % 10 == 0)
                {
                    received = Math.Min(FILE, received + burst);
                }
                return UniTask.CompletedTask;
            }

            string timedOut = Run(PatchStall.WaitAsync(() => received >= FILE, () => received, STALL, () => now,
                () => Frame(1048576, double.MaxValue), CancellationToken.None));
            Assert.That(timedOut, Is.Null, "慢但一直有进展不算超时");
            Assert.That(now, Is.GreaterThan(STALL * 6), "总时长远超阈值仍能下完");

            // 收到 3 MB 后再无数据：最后一批之后满阈值即判停滞，不再等。
            now = 0;
            received = 0;
            timedOut = Run(PatchStall.WaitAsync(() => received >= FILE, () => received, STALL, () => now,
                () => Frame(1048576, 30), CancellationToken.None));
            Assert.That(timedOut, Does.Contain("没有收到新数据"), "停滞超过阈值即失败");
            Assert.That(received, Is.EqualTo(3 * 1048576L));
            Assert.That(now, Is.EqualTo(30 + STALL), "从最后一次收到数据起算");

            // 连上后一个字节都没有：从请求开始起算。
            now = 0;
            received = 0;
            timedOut = Run(PatchStall.WaitAsync(() => false, () => 0, STALL, () => now, () => Frame(0, 0), CancellationToken.None));
            Assert.That(timedOut, Does.Contain("没有收到新数据"));
            Assert.That(now, Is.EqualTo(STALL));

            // 取消照常向外抛，由下载流程转成取消结果。
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                var task = PatchStall.WaitAsync(() => false, () => 0, STALL, () => now, () => UniTask.CompletedTask, cancel.Token);
                Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Canceled));
            }
        }

        [UnityTest]
        public IEnumerator UnityTransportFinishesASlowStreamAndAbortsAStalledOne()
        {
            // 真实 UnityWebRequest 对本机慢速站：阈值 1 秒；每 0.3 秒发一块、共约 2.4 秒能下完，发一块后不再发的判 Timeout。
            using (var slow = SlowSite.Start(chunks: 8, stallAfter: -1))
            {
                var received = new List<long>();
                var task = new UnityPatchTransport().GetAsync(slow.Url, 1, 0, received.Add, CancellationToken.None);
                while (task.Status == UniTaskStatus.Pending)
                {
                    yield return null;
                }
                var response = task.GetAwaiter().GetResult();
                Assert.That(response.Ok, Is.True, $"{response.Error} {response.Detail}");
                Assert.That(response.Bytes.Length, Is.EqualTo(8 * SlowSite.CHUNK));
                Assert.That(received.Count, Is.GreaterThan(3), "收完之前多次报告收到的字节数");
                Assert.That(received, Is.Ordered.And.Unique);
                Assert.That(received[0], Is.LessThan(8 * SlowSite.CHUNK));
            }
            using (var stalled = SlowSite.Start(chunks: 8, stallAfter: 1))
            {
                // 设了总时长也一样：先停住的就写停住，不写成没读完。
                var task = new UnityPatchTransport().GetAsync(stalled.Url, 1, 30, null, CancellationToken.None);
                while (task.Status == UniTaskStatus.Pending)
                {
                    yield return null;
                }
                var response = task.GetAwaiter().GetResult();
                Assert.That(response.Error, Is.EqualTo(PatchNetError.Timeout), response.Detail);
                Assert.That(response.Detail, Does.Contain("没有收到新数据"));
            }
        }

        [Test]
        public void Il2CppClassLibraryCreatesTheVerifierTypesWithoutReflection()
        {
            // PatchProtocol 用 SHA256.Create()、RSA.Create() 与 RSA.VerifyData(SHA256, Pkcs1)。IL2CPP 用的 unityaot 类库里这条链全是直接 newobj，
            // 裁剪器顺着引用保留 SHA256Managed 与 RSACryptoServiceProvider，不需要 link.xml。换 Unity 版本后这里失败就要重新评估。
            string path = Path.Combine(UnityEditor.EditorApplication.applicationContentsPath, "MonoBleedingEdge/lib/mono/unityaot-linux/mscorlib.dll");
            using (var module = dnlib.DotNet.ModuleDefMD.Load(path))
            {
                string[] Calls(string type, string method, int parameters) => module.Find(type, false).Methods
                    .Where(m => m.Name == method && m.MethodSig.Params.Count == parameters && m.HasBody)
                    .SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<dnlib.DotNet.IMethod>().Select(m => m.FullName).ToArray();

                Assert.That(Calls("System.Security.Cryptography.SHA256", "Create", 0), Does.Contain("System.Void System.Security.Cryptography.SHA256Managed::.ctor()"));
                Assert.That(Calls("System.Security.Cryptography.RSA", "Create", 0), Does.Contain("System.Void System.Security.Cryptography.RSACryptoServiceProvider::.ctor()"));
                Assert.That(Calls("System.Security.Cryptography.RSACryptoServiceProvider", "HashData", 4),
                    Does.Contain("System.Security.Cryptography.HashAlgorithm System.Security.Cryptography.HashAlgorithm::Create(System.String)"));
                Assert.That(Calls("System.Security.Cryptography.HashAlgorithm", "Create", 1),
                    Does.Contain("System.Object System.Security.Cryptography.CryptoConfigForwarder::CreateFromName(System.String)"));
                var createFromName = module.Find("System.Security.Cryptography.CryptoConfig", false).Methods
                    .Single(m => m.Name == "CreateFromName" && m.MethodSig.Params.Count == 2).Body.Instructions;
                Assert.That(createFromName.Select(i => i.Operand).OfType<string>(), Does.Contain("sha256"), "按名字的分支表里有 SHA256");
                Assert.That(createFromName.Select(i => i.Operand).OfType<dnlib.DotNet.IMethod>().Select(m => m.FullName),
                    Does.Contain("System.Void System.Security.Cryptography.SHA256Managed::.ctor()"));
            }
        }

        private void Prepare(string running)
        {
            var preparer = m_fx.NewPreparer(running);
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), check.Detail);
            var outcome = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
        }

        private static T Run<T>(UniTask<T> task)
        {
            Assert.That(task.Status, Is.Not.EqualTo(UniTaskStatus.Pending), "受控补丁站同步完成");
            return task.GetAwaiter().GetResult();
        }
    }

    /// <summary>受控补丁站、受控缓存与一次性测试密钥。版本内容按种子生成，AOT 元数据各版本相同。</summary>
    internal sealed class PatchFixture : IDisposable
    {
        public const string MAIN = "http://main.patch.test/Demo/Android";
        public const string FALLBACK = "http://fallback.patch.test/Demo/Android";
        public const string CHANNEL = "qa";
        public const string ENVIRONMENT = "invite-test";
        private const string PACKAGE = "DefaultPackage";
        private const string APP = "com.dgame.test";
        private const string HOST = "1.0.0";

        private readonly string m_root = Path.Combine(Path.GetTempPath(), "dgame-patch-download-" + Guid.NewGuid().ToString("N"));
        private readonly RSA m_key = RSA.Create(2048);
        private readonly Dictionary<string, Dictionary<string, byte[]>> m_releases = new Dictionary<string, Dictionary<string, byte[]>>();
        private readonly Dictionary<string, byte[]> m_manifests = new Dictionary<string, byte[]>();

        public PatchFixture()
        {
            Store = new PatchStore(Path.Combine(m_root, "DGamePatch", ENVIRONMENT, CHANNEL), ScopeWith());
        }

        public FakeTransport Transport { get; } = new FakeTransport();
        public FakeDisk Disk { get; } = new FakeDisk();
        public FakeBuiltin Builtin { get; } = new FakeBuiltin();
        /// <summary>要下载的不到这么多字节时不弹框；默认有要下的就弹。</summary>
        public long PromptBytes;
        public int StallSeconds = 15;
        public int ParallelDownloads = 3;
        public PatchStore Store { get; }

        public byte[] EntryBytes
        {
            get => Transport.Objects[Url(PatchProtocol.EntryKey(CHANNEL))];
            set => Transport.Objects[Url(PatchProtocol.EntryKey(CHANNEL))] = value;
        }

        public PatchScope ScopeWith(string hostVersion = HOST) => new PatchScope
        {
            Channel = CHANNEL, Environment = ENVIRONMENT, PackageName = PACKAGE, ApplicationId = APP, HostVersion = hostVersion,
            PublicKeyXml = m_key.ToXmlString(false),
        };

        /// <summary>本机所有环境、渠道的补丁总目录。</summary>
        public string PatchesRoot => Path.Combine(m_root, "DGamePatch");

        public PatchPreparer NewPreparer(string running = PatchProtocol.BUILTIN, string fallback = FALLBACK, PatchStore store = null) =>
            new PatchPreparer(store ?? new PatchStore(Store.Root, Store.Scope), new PatchSettings
            {
                Sources = new[] { MAIN, fallback }, ReserveBytes = 10, PromptBytes = PromptBytes, EntrySeconds = Settings.UpdateSettings.PatchEntryTimeoutSeconds,
                StallSeconds = StallSeconds, ParallelDownloads = ParallelDownloads,
            }, Transport, Disk, Builtin)
            {
                Running = running,
            };

        public string Url(string key) => $"{MAIN}/{key}";

        public List<string> FileNames(string release) => m_releases[release].Keys.ToList();

        /// <summary>一个版本文件在补丁站主地址的网址。</summary>
        public string FileUrl(string release, string file) => Url(PatchProtocol.ReleaseKey(CHANNEL, release, file));

        /// <summary>资源包版本文件，每个版本都不同，总要下载。</summary>
        public static string[] VersionFiles(string release) => new[] { $"{PACKAGE}.version", $"{PACKAGE}_{release}.hash", $"{PACKAGE}_{release}.bytes" };

        /// <summary>向补丁站请求过的版本文件（不含签名清单），按请求顺序。</summary>
        public List<string> RequestedFiles(string release) => Transport.Requests
            .Where(url => url.Contains($"/releases/{release}/") && !url.EndsWith(PatchProtocol.MANIFEST_FILE)).Select(Path.GetFileName).ToList();

        public long SizeOf(string release, IEnumerable<string> files) => files.Sum(file => (long)m_releases[release][file].Length);

        /// <summary>安装包里带着这个版本的资源包，不含版本文件。</summary>
        public void ShipInApp(string release)
        {
            foreach (var file in m_releases[release].Where(file => !VersionFiles(release).Contains(file.Key)))
            {
                Builtin.Files[file.Key] = file.Value;
            }
        }

        public bool IsServed(string release, string name) => name == PatchProtocol.MANIFEST_FILE || m_releases[release].ContainsKey(name);

        public string ManifestSha(string release) => PatchProtocol.Sha256Hex(m_manifests[release]);

        /// <summary>在受控补丁站发布一个版本（版本文件、两份 DLL、资源包与签名清单），不动入口。</summary>
        public void Publish(string release, string seed, string applicationId = APP, byte[] uiBundle = null, string hostVersion = HOST)
        {
            var files = new Dictionary<string, byte[]>
            {
                [$"{PACKAGE}.version"] = Encoding.UTF8.GetBytes(release),
                [$"{PACKAGE}_{release}.hash"] = Encoding.UTF8.GetBytes(seed + "|hash"),
                [$"{PACKAGE}_{release}.bytes"] = Encoding.UTF8.GetBytes(seed + "|manifest"),
                ["gamelogic.rawfile"] = Encoding.UTF8.GetBytes(seed + "|GameLogic.dll"),
                ["mscorlib.rawfile"] = Encoding.UTF8.GetBytes("aot|mscorlib.dll"),
                ["ui.bundle"] = uiBundle ?? Encoding.UTF8.GetBytes(seed + "|ui|" + new string('x', 64)),
                ["config.bundle"] = Encoding.UTF8.GetBytes(seed + "|config"),
            };
            JObject Dll(string name, string file) => new JObject { ["name"] = name, ["file"] = file, ["length"] = files[file].Length, ["sha256"] = PatchProtocol.Sha256Hex(files[file]) };
            var payload = new JObject
            {
                ["schema"] = 1, ["kind"] = "release", ["channel"] = CHANNEL, ["environment"] = ENVIRONMENT, ["platform"] = PatchProtocol.PLATFORM, ["release"] = release,
                ["host"] = new JObject { ["client"] = new JObject { ["applicationId"] = applicationId, ["bundleVersion"] = hostVersion, ["versionCode"] = 1 } },
                ["yooasset"] = new JObject { ["package"] = PACKAGE, ["version"] = release },
                ["dlls"] = new JObject { ["hotUpdate"] = new JArray(Dll("GameLogic.dll", "gamelogic.rawfile")), ["aotMeta"] = new JArray(Dll("mscorlib.dll", "mscorlib.rawfile")) },
                ["drill"] = null,
                ["files"] = new JArray(files.OrderBy(f => f.Key, StringComparer.Ordinal)
                    .Select(f => new JObject { ["path"] = f.Key, ["length"] = f.Value.Length, ["sha256"] = PatchProtocol.Sha256Hex(f.Value) })),
            };
            m_releases[release] = files;
            m_manifests[release] = Sign(payload, m_key);
            foreach (var file in files)
            {
                Transport.Objects[Url(PatchProtocol.ReleaseKey(CHANNEL, release, file.Key))] = file.Value;
            }
            Transport.Objects[Url(PatchProtocol.ReleaseKey(CHANNEL, release, PatchProtocol.MANIFEST_FILE))] = m_manifests[release];
        }

        public void SetEntry(long generation, string release, string action = "publish", string[] withdrawn = null, string manifestSha = null, RSA key = null,
            string channel = CHANNEL, string environment = ENVIRONMENT)
        {
            var payload = new JObject
            {
                ["schema"] = 1, ["kind"] = "entry", ["channel"] = channel, ["environment"] = environment, ["platform"] = PatchProtocol.PLATFORM,
                ["generation"] = generation, ["action"] = action, ["release"] = release,
                ["manifest"] = $"releases/{release}/{PatchProtocol.MANIFEST_FILE}", ["manifestSha256"] = manifestSha ?? ManifestSha(release),
                ["withdrawn"] = new JArray(withdrawn ?? Array.Empty<string>()), ["previous"] = null,
            };
            EntryBytes = Sign(payload, key ?? m_key);
        }

        /// <summary>把一个版本完整放进受控缓存并登记为当前或上个可用版本（模拟 #298 已提交的记录）。</summary>
        public void Install(string release, bool active = false, bool previous = false)
        {
            if (!m_releases.ContainsKey(release))
            {
                Publish(release, release);
            }
            string dir = Store.Releases.Dir(release);
            Directory.CreateDirectory(dir);
            foreach (var file in m_releases[release])
            {
                File.WriteAllBytes(Path.Combine(dir, file.Key), file.Value);
            }
            File.WriteAllBytes(Path.Combine(dir, PatchProtocol.MANIFEST_FILE), m_manifests[release]);
            var state = Store.Load();
            var record = new PatchVersionRecord { Release = release, ManifestSha256 = ManifestSha(release) };
            if (active)
            {
                state.Active = record;
            }
            if (previous)
            {
                state.Previous = record;
            }
            Store.Save(state);
        }

        public void Damage(string release, string file) => File.WriteAllText(Path.Combine(Store.Releases.Dir(release), file), "damaged");

        /// <summary>版本目录的逐文件摘要，用来断言目录没有被写过。</summary>
        public string Snapshot(string release)
        {
            string dir = Store.Releases.Dir(release);
            return string.Join("\n", Directory.GetFiles(dir).OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Path.GetFileName(p) + " " + PatchProtocol.Sha256File(p)));
        }

        private static byte[] Sign(JObject payload, RSA key)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload.ToString());
            var envelope = new JObject
            {
                ["format"] = PatchProtocol.FORMAT, ["alg"] = PatchProtocol.ALGORITHM, ["key"] = PatchProtocol.KeyId(key.ToXmlString(false)),
                ["payload"] = Convert.ToBase64String(bytes),
                ["signature"] = Convert.ToBase64String(key.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)),
            };
            return Encoding.UTF8.GetBytes(envelope.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void Dispose()
        {
            m_key.Dispose();
            if (Directory.Exists(m_root))
            {
                Directory.Delete(m_root, true);
            }
        }
    }

    internal sealed class FakeTransport : IPatchTransport
    {
        public readonly Dictionary<string, byte[]> Objects = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, UniTaskCompletionSource<PatchResponse>> Deferred = new Dictionary<string, UniTaskCompletionSource<PatchResponse>>();
        public readonly List<string> Requests = new List<string>();
        public PatchNetError FailAll = PatchNetError.None;
        /// <summary>再成功读这么多个版本文件后断网；-1 不限。</summary>
        public int FailAfter = -1;
        public Action<int> OnRequest;
        /// <summary>挂起的请求在取消时立刻中止，与真实请求一样；默认不响应取消，模拟迟到的回调。</summary>
        public bool AbortOnCancel;
        private readonly Dictionary<string, Action<long>> m_receivers = new Dictionary<string, Action<long>>();
        private int m_fileReads;

        /// <summary>挂起中的请求数。</summary>
        public int InFlight { get; private set; }

        public UniTaskCompletionSource<PatchResponse> Defer(string url) => Deferred[url] = new UniTaskCompletionSource<PatchResponse>();

        /// <summary>挂起的请求累计收到这么多字节，还没收完。</summary>
        public void Receive(string url, long bytes) => m_receivers[url]?.Invoke(bytes);

        private async UniTask<PatchResponse> Hold(UniTaskCompletionSource<PatchResponse> deferred, CancellationToken cancellationToken)
        {
            InFlight++;
            try
            {
                return await (AbortOnCancel ? deferred.Task.AttachExternalCancellation(cancellationToken) : deferred.Task);
            }
            finally
            {
                InFlight--;
            }
        }

        /// <summary>连着网但不通：每秒只来 1 个字节，永远收不完，走到期限才返回。时间走 <see cref="Now"/>。</summary>
        public bool Crawling;
        /// <summary>连上了却一个字节都不来的网址，等到无进展超时才返回。</summary>
        public readonly HashSet<string> Silent = new HashSet<string>();

        /// <summary>受控时钟（秒），<see cref="NextFrame"/> 每次走 0.25 秒。</summary>
        public double Now { get; private set; }

        public UniTask NextFrame()
        {
            Now += 0.25;
            return UniTask.CompletedTask;
        }

        private async UniTask<PatchResponse> Crawl(int bytesPerSecond, int stallSeconds, int limitSeconds, CancellationToken cancellationToken)
        {
            double start = Now;
            await PatchStall.WaitAsync(() => Now - start > 600, () => (long)(Now - start) * bytesPerSecond, stallSeconds, () => Now, NextFrame, cancellationToken, limitSeconds: limitSeconds);
            return PatchResponse.Fail(PatchNetError.Timeout, "受控");
        }

        public UniTask<PatchResponse> GetAsync(string url, int stallSeconds, int limitSeconds, Action<long> onReceived, CancellationToken cancellationToken)
        {
            Requests.Add(url);
            OnRequest?.Invoke(Requests.Count);
            if (Crawling || Silent.Contains(url))
            {
                return Crawl(Crawling ? 1 : 0, stallSeconds, limitSeconds, cancellationToken);
            }
            if (Deferred.TryGetValue(url, out var deferred))
            {
                m_receivers[url] = onReceived;
                return Hold(deferred, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (FailAll != PatchNetError.None)
            {
                return UniTask.FromResult(PatchResponse.Fail(FailAll, "受控"));
            }
            if (url.Contains("/releases/") && !url.EndsWith(PatchProtocol.MANIFEST_FILE) && FailAfter >= 0 && m_fileReads++ >= FailAfter)
            {
                return UniTask.FromResult(PatchResponse.Fail(PatchNetError.Offline, "受控断网"));
            }
            return UniTask.FromResult(Objects.TryGetValue(url, out var bytes) ? PatchResponse.Of(bytes) : PatchResponse.Fail(PatchNetError.NotFound, "HTTP 404"));
        }
    }

    /// <summary>本机慢速补丁站：一个连接，按块慢慢发；stallAfter 块后不再发也不断开。</summary>
    internal sealed class SlowSite : IDisposable
    {
        public const int CHUNK = 4096;
        private readonly TcpListener m_listener;
        private readonly CancellationTokenSource m_stop = new CancellationTokenSource();

        private SlowSite(int chunks, int stallAfter)
        {
            m_listener = new TcpListener(IPAddress.Loopback, 0);
            m_listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)m_listener.LocalEndpoint).Port}/file.bin";
            new Thread(() => Serve(chunks, stallAfter)) { IsBackground = true }.Start();
        }

        public string Url { get; }

        public static SlowSite Start(int chunks, int stallAfter) => new SlowSite(chunks, stallAfter);

        private void Serve(int chunks, int stallAfter)
        {
            try
            {
                using (var client = m_listener.AcceptTcpClient())
                using (var stream = client.GetStream())
                {
                    stream.Read(new byte[4096], 0, 4096);
                    var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {chunks * CHUNK}\r\nConnection: close\r\n\r\n");
                    stream.Write(header, 0, header.Length);
                    for (int i = 0; i < chunks; i++)
                    {
                        if (i == stallAfter)
                        {
                            m_stop.Token.WaitHandle.WaitOne();
                            return;
                        }
                        stream.Write(new byte[CHUNK], 0, CHUNK);
                        stream.Flush();
                        if (m_stop.Token.WaitHandle.WaitOne(300))
                        {
                            return;
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException)
            {
                // 客户端中止或站点关闭。
            }
        }

        public void Dispose()
        {
            m_stop.Cancel();
            m_listener.Stop();
        }
    }

    /// <summary>受控的安装包内置资源；默认什么都没有。</summary>
    internal sealed class FakeBuiltin : IPatchBuiltinFiles
    {
        public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();

        public UniTask<ICollection<string>> NamesAsync(CancellationToken cancellationToken) => UniTask.FromResult<ICollection<string>>(Files.Keys);

        public UniTask<byte[]> ReadAsync(string file, CancellationToken cancellationToken) =>
            UniTask.FromResult(Files.TryGetValue(file, out var bytes) ? bytes : null);
    }

    internal sealed class FakeDisk : IPatchDisk
    {
        public long Available = long.MaxValue;

        public long AvailableBytes(string path) => Available;
    }
}
