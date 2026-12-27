using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.Patch;
using Launcher;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// 冷启动试用整版（#298）：用受控缓存与受控补丁站模拟进程。每个 <see cref="PatchLaunch"/> 是一个进程，
    /// 进程退出就是磁盘上的状态停在那一步；新建一个即重新启动。断言每次启动都锁定一个完整的单一版本，
    /// 未完成的试用被隔离不再重试，装载失败不在同一进程换装，在线复核不过就不试用。
    /// </summary>
    public class AndroidPatchBootTests
    {
        private PatchFixture m_fx;

        [SetUp]
        public void SetUp() => m_fx = new PatchFixture();

        [TearDown]
        public void TearDown() => m_fx.Dispose();

        public enum ExitPoint
        {
            BeforeRegister,
            AfterRegister,
            DuringFirstLoad,
            AfterEnteringBusiness,
            BeforeCommit,
            AfterCommit,
        }

        [TestCase(ExitPoint.BeforeRegister, "r1", false)]
        [TestCase(ExitPoint.AfterRegister, "r2", true)]
        [TestCase(ExitPoint.DuringFirstLoad, "r1", false)]
        [TestCase(ExitPoint.AfterEnteringBusiness, "r1", false)]
        [TestCase(ExitPoint.BeforeCommit, "r1", false)]
        [TestCase(ExitPoint.AfterCommit, "r2", false)]
        public void AndroidPatchBootRestartAfterAnExitSelectsOneCompleteVersion(ExitPoint exit, string expected, bool trial)
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            if (exit != ExitPoint.BeforeRegister)
            {
                Prepare("r1");
            }
            if (exit >= ExitPoint.DuringFirstLoad)
            {
                // 首次冷启动：试用标记在装载程序集之前写下；首次装载、进入业务、写成功记录之间的退出都停在这个状态。
                var first = NewProcess();
                Assert.That(Run(first.SelectAsync(CancellationToken.None)).IsTrial, Is.True);
                Assert.That(m_fx.Store.Load().Trial.Release, Is.EqualTo("r2"), "装载前持久化试用标记");
                if (exit == ExitPoint.AfterCommit)
                {
                    Assert.That(first.Commit(), Is.True);
                }
            }

            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo(expected), exit.ToString());
            Assert.That(boot.IsTrial, Is.EqualTo(trial));
            Assert.That(m_fx.Store.Releases.Verify(Record(boot.Release)), Is.Empty, "选中的是完整的单一版本");
            var state = m_fx.Store.Load();
            switch (exit)
            {
                case ExitPoint.DuringFirstLoad:
                case ExitPoint.AfterEnteringBusiness:
                case ExitPoint.BeforeCommit:
                    Assert.That(boot.Recovered, Is.EqualTo("r2"), "上次没走完的试用被隔离");
                    Assert.That(state.Quarantined, Does.Contain("r2"));
                    Assert.That(state.Pending, Is.Null);
                    Assert.That(state.Trial, Is.Null);
                    Assert.That(state.Active.Release, Is.EqualTo("r1"), "当前可用版本不变");
                    Assert.That(state.LastFailure.Stage, Is.EqualTo(PatchStage.Interrupted));
                    // 不进入崩溃循环：再启动仍是 r1，入口仍指向 r2 也不再下载或试用。
                    var again = Run(NewProcess().SelectAsync(CancellationToken.None));
                    Assert.That(again.Release, Is.EqualTo("r1"));
                    Assert.That(again.Recovered, Is.Null);
                    Assert.That(Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate));
                    break;
                case ExitPoint.AfterCommit:
                    Assert.That(state.Active.Release, Is.EqualTo("r2"));
                    Assert.That(state.Previous.Release, Is.EqualTo("r1"));
                    Assert.That(state.Trial, Is.Null);
                    Assert.That(state.Pending, Is.Null);
                    break;
            }
        }

        [TestCase(PatchStage.Metadata, "AOT 元数据缺失或与安装包不配套")]
        [TestCase(PatchStage.Assembly, "热更 DLL 缺失或装载到一半失败")]
        [TestCase(PatchStage.Config, "配置与代码不配对")]
        [TestCase(PatchStage.Preload, "预载资源失败")]
        [TestCase(PatchStage.Startup, "入口异常")]
        public void AndroidPatchBootFailureInsideTheProcessIsRecoveredOnlyByTheNextProcess(PatchStage stage, string detail)
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");

            var process = NewProcess();
            var boot = Run(process.SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r2"));
            process.Fail(stage, detail);

            // 同一进程：已装载的部分留着，不提交、不换装另一套。
            Assert.That(process.Failed, Is.True);
            Assert.That(process.Commit(), Is.False, "失败后不提交");
            Assert.That(Run(process.SelectAsync(CancellationToken.None)), Is.SameAs(boot), "本进程仍锁定 r2，不重装 r1");
            var state = m_fx.Store.Load();
            Assert.That(state.Trial, Is.Null);
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.Quarantined, Does.Contain("r2"));
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
            Assert.That(state.LastFailure.Stage, Is.EqualTo(stage));
            Assert.That(state.LastFailure.Release, Is.EqualTo("r2"));
            Assert.That(state.LastFailure.Detail, Is.EqualTo(detail));

            // 下一次新进程：回到完整的 r1。
            var next = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(next.Release, Is.EqualTo("r1"));
            Assert.That(next.IsTrial, Is.False);
            Assert.That(m_fx.Store.Releases.Verify(state.Active), Is.Empty);
        }

        [Test]
        public void AndroidPatchBootFallsBackToThePreviousVersionThenToBuiltin()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");
            var first = NewProcess();
            Run(first.SelectAsync(CancellationToken.None));
            Assert.That(first.Commit(), Is.True);

            // 已提交的 r2 在之后某次启动进入业务失败：隔离 r2，上个可用 r1 顶上。
            var broken = NewProcess();
            Assert.That(Run(broken.SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r2"));
            broken.Fail(PatchStage.Startup, "受控入口异常");
            var state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
            Assert.That(state.Previous, Is.Null);
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));

            // 上一版也坏了：回内置基线，GM 仍可进入。
            m_fx.Damage("r1", "ui.bundle");
            var builtin = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(builtin.IsBuiltin, Is.True, builtin.Reason);
            Assert.That(builtin.Reason, Does.Contain("ui.bundle"));
        }

        public enum Recheck
        {
            StillTheTarget,
            Offline,
            Withdrawn,
            OldEntryReplay,
            WrongScope,
            Quarantined,
            DamagedBeforeLoading,
            NewerTarget,
        }

        [TestCase(Recheck.StillTheTarget, true)]
        [TestCase(Recheck.Offline, false)]
        [TestCase(Recheck.Withdrawn, false)]
        [TestCase(Recheck.OldEntryReplay, false)]
        [TestCase(Recheck.WrongScope, false)]
        [TestCase(Recheck.Quarantined, false)]
        [TestCase(Recheck.DamagedBeforeLoading, false)]
        [TestCase(Recheck.NewerTarget, false)]
        public void AndroidPatchBootRechecksTheCandidateOnlineBeforeTrying(Recheck recheck, bool tried)
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            byte[] firstEntry = m_fx.EntryBytes;
            Prepare("r1");
            switch (recheck)
            {
                case Recheck.Offline:
                    m_fx.Transport.FailAll = PatchNetError.Offline;
                    break;
                case Recheck.Withdrawn:
                    m_fx.SetEntry(2, "r1", action: "withdraw", withdrawn: new[] { "r2" });
                    break;
                case Recheck.OldEntryReplay:
                    // 入口已升到代次 2（同一目标），之后有人重放代次 1 的旧入口。
                    m_fx.SetEntry(2, "r2");
                    Assert.That(Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.Ready));
                    m_fx.EntryBytes = firstEntry;
                    break;
                case Recheck.WrongScope:
                    m_fx.SetEntry(2, "r2", environment: "invite-other");
                    break;
                case Recheck.Quarantined:
                    var state = m_fx.Store.Load();
                    state.Quarantined.Add("r2");
                    m_fx.Store.Save(state);
                    break;
                case Recheck.DamagedBeforeLoading:
                    m_fx.Damage("r2", "gamelogic.rawfile");
                    break;
                case Recheck.NewerTarget:
                    m_fx.Publish("r3", "c");
                    m_fx.SetEntry(2, "r3");
                    break;
            }
            long highest = m_fx.Store.Load().HighestGeneration;

            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            var after = m_fx.Store.Load();
            Assert.That(boot.IsTrial, Is.EqualTo(tried), boot.Reason);
            Assert.That(after.HighestGeneration, Is.GreaterThanOrEqualTo(highest), "已验真的最高代次不降低");
            Assert.That(after.Active.Release, Is.EqualTo("r1"), "复核不改当前可用版本");
            if (tried)
            {
                Assert.That(boot.Release, Is.EqualTo("r2"));
                Assert.That(after.Trial.Release, Is.EqualTo("r2"));
                // 换号：AOT 不保存账号，复核结果与登录哪个账号无关，登录后由版本协商核验。
                Assert.That(File.ReadAllText(Path.Combine(m_fx.Store.Root, "state.json")), Does.Not.Match("(?i)account|token|password|session|ticket"));
                return;
            }
            Assert.That(boot.Release, Is.EqualTo("r1"), "不试用时用已验证的当前可用版本");
            Assert.That(after.Trial, Is.Null, "不试用就不写试用标记");
            Assert.That(boot.Reason, Is.Not.Empty);
            bool keepsPending = recheck == Recheck.Offline || recheck == Recheck.OldEntryReplay || recheck == Recheck.WrongScope;
            Assert.That(after.Pending?.Release, Is.EqualTo(keepsPending ? "r2" : null), "读不到或不可信的入口只跳过本次；目标变了、撤回、隔离或损坏则作废候选");
            if (keepsPending)
            {
                Assert.That(after.LastFailure.Stage, Is.EqualTo(PatchStage.Entry));
            }
        }

        [Test]
        public void AndroidPatchBootCommitsOnlyTheTrialAndWithdrawalReturnsToTheOldContent()
        {
            m_fx.Install("r1", active: true);
            m_fx.Install("r0");
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");

            var process = NewProcess();
            Assert.That(Run(process.SelectAsync(CancellationToken.None)).IsTrial, Is.True);
            Assert.That(Run(m_fx.Store.CollectGarbageAsync("r2")), Is.EqualTo(new[] { "r0" }), "试用期间保留试用与当前可用版本");
            Assert.That(process.Commit(), Is.True);
            Assert.That(process.Commit(), Is.False, "只提交一次");
            var state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r2"));
            Assert.That(state.Previous.Release, Is.EqualTo("r1"));
            Assert.That(state.Trial, Is.Null);
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.LastFailure, Is.Null);

            // 非试用启动提交不改记录。
            var plain = NewProcess();
            Assert.That(Run(plain.SelectAsync(CancellationToken.None)).IsTrial, Is.False);
            Assert.That(plain.Commit(), Is.False);
            Assert.That(m_fx.Store.Load().Active.Release, Is.EqualTo("r2"));

            // 撤回：入口代次 2 指回 r1。本机已有完整的 r1，不再下载，登记待试后下次冷启动回到 r1。
            m_fx.SetEntry(2, "r1", action: "withdraw", withdrawn: new[] { "r2" });
            var check = Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download));
            Assert.That(check.Missing, Is.Empty, "撤回到的旧版本文件都在，不重复下载");
            m_fx.Transport.Requests.Clear();
            Assert.That(Run(m_fx.NewPreparer("r2").PrepareAsync(check, null, CancellationToken.None)).Kind, Is.EqualTo(PatchOutcomeKind.Ready));
            Assert.That(m_fx.Transport.Requests, Is.Empty);
            var back = NewProcess();
            var boot = Run(back.SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"));
            Assert.That(back.Commit(), Is.True);
            state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
            Assert.That(state.HighestGeneration, Is.EqualTo(2));
        }

        [Test]
        public void OldChannelFoldersAreRemovedAfterLogin()
        {
            m_fx.Install("r1", active: true);
            var old = OldFolders();
            // 玩家点了“先进游戏”：r2 只下了一部分，下次还要接着用。
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            var preparer = m_fx.NewPreparer("r1");
            m_fx.Transport.FailAfter = 2;
            Run(preparer.PrepareAsync(Run(preparer.CheckAsync(CancellationToken.None)), null, CancellationToken.None));

            string outside = Folder(Path.GetDirectoryName(m_fx.PatchesRoot), "saves", "qa");
            Run(EnterLogin().CleanUpAsync());
            Assert.That(old, Is.All.Not.Matches<string>(Directory.Exists));
            Assert.That(Directory.Exists(outside), Is.True, "补丁总目录之外不碰");
            Assert.That(Directory.GetFiles(m_fx.Store.Releases.Dir("r2")), Has.Length.EqualTo(3), "没下完的候选留给下次：下好的两个和从 r1 复制的一个");
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
        }

        [TestCase(false, TestName = "OldFoldersStayUntilTheVersionReachesLogin(还没进登录页)")]
        [TestCase(true, TestName = "OldFoldersStayUntilTheVersionReachesLogin(启动失败)")]
        public void OldFoldersStayUntilTheVersionReachesLogin(bool failed)
        {
            m_fx.Install("r1", active: true);
            var old = OldFolders();
            var process = NewProcess();
            Assert.That(Run(process.SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            if (failed)
            {
                process.Fail(PatchStage.Startup, "受控");
                process.Commit();
            }
            Run(process.CleanUpAsync());
            Assert.That(old, Is.All.Matches<string>(Directory.Exists));
        }

        [Test]
        public void FoldersThatCannotBeDeletedAreLeftForTheNextTime()
        {
            m_fx.Install("r1", active: true);
            var old = OldFolders();
            string release = m_fx.Store.Releases.Dir("r0");
            string channel = Path.Combine(m_fx.PatchesRoot, "invite-old", "aa");
            var process = EnterLogin();
            using (Lock(release, "ui.bundle"))
            using (Lock(channel, "file"))
            {
                Run(process.CleanUpAsync());
            }
            Assert.That(old.Where(Directory.Exists), Is.EquivalentTo(new[] { release, channel }), "删不掉的留着，其余照删");
            Run(process.CleanUpAsync());
            Assert.That(old, Is.All.Not.Matches<string>(Directory.Exists));
        }

        [Test]
        public void FoldersThatCannotBeListedDoNotStopTheCleaning()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
            var old = OldFolders();
            // 目录联接指向已不存在的位置：看得见这个目录，但列不出内容。
            string candidate = m_fx.Store.Releases.Dir("r2");
            string environment = Path.Combine(m_fx.PatchesRoot, "invite-a");
            try
            {
                BrokenFolder(candidate);
                BrokenFolder(environment);
                Assert.That(() => Directory.GetFiles(candidate), Throws.InstanceOf<IOException>());
                Run(EnterLogin().CleanUpAsync());
                Assert.That(old, Is.All.Not.Matches<string>(Directory.Exists), "其余照清");
            }
            finally
            {
                Command($"rmdir \"{candidate}\" & rmdir \"{environment}\"");
            }
        }

        /// <summary>用不到的旧目录：同渠道的两个旧版本、同环境的别的渠道、别的环境。</summary>
        private string[] OldFolders()
        {
            m_fx.Install("r0");
            m_fx.Install("r7");
            return new[]
            {
                m_fx.Store.Releases.Dir("r0"), m_fx.Store.Releases.Dir("r7"), Folder(m_fx.PatchesRoot, PatchFixture.ENVIRONMENT, "old"),
                Folder(m_fx.PatchesRoot, "invite-old", "aa"), Folder(m_fx.PatchesRoot, "invite-old", "qa"), Folder(m_fx.PatchesRoot, "invite-older", "qa"),
            };
        }

        private PatchLaunch EnterLogin()
        {
            var process = NewProcess();
            Run(process.SelectAsync(CancellationToken.None));
            process.Commit();
            return process;
        }

        private static void BrokenFolder(string path)
        {
            string target = path + ".target";
            Directory.CreateDirectory(target);
            Command($"mklink /J \"{path}\" \"{target}\"");
            Directory.Delete(target);
        }

        private static void Command(string text)
        {
            var info = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c \"{text}\"") { UseShellExecute = false, CreateNoWindow = true };
            using (var process = System.Diagnostics.Process.Start(info))
            {
                process.WaitForExit();
            }
        }

        private static string Folder(params string[] parts)
        {
            string dir = Path.Combine(parts);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "file"), "旧文件");
            return dir;
        }

        private static FileStream Lock(string dir, string file) => new FileStream(Path.Combine(dir, file), FileMode.Open, FileAccess.Read, FileShare.None);

        private static void Run(UniTask task)
        {
            Assert.That(task.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        public void AndroidPatchBootWithdrawToBuiltinReturnsToBuiltin()
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            Prepare("r1");
            var first = NewProcess();
            Run(first.SelectAsync(CancellationToken.None));
            Assert.That(first.Commit(), Is.True);

            // 撤回到内置基线：入口代次 2 指向 builtin，撤回 r2；上个可用 r1 不在撤回列表里，也不再选它。
            m_fx.SetEntry(2, PatchProtocol.BUILTIN, action: "withdraw", withdrawn: new[] { "r2" }, manifestSha: string.Empty);
            var running = NewProcess();
            Assert.That(Run(running.SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r2"), "入口在启动后才读，本次仍是 r2");
            Assert.That(Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate), "回内置不下载");
            var state = m_fx.Store.Load();
            Assert.That(state.Target.Release, Is.EqualTo(PatchProtocol.BUILTIN));
            Assert.That(state.Withdrawn, Does.Contain("r2"));

            var back = NewProcess();
            var boot = Run(back.SelectAsync(CancellationToken.None));
            Assert.That(boot.IsBuiltin, Is.True, boot.Reason);
            Assert.That(boot.Reason, Does.Contain(PatchProtocol.BUILTIN));
            Assert.That(back.Commit(), Is.False, "内置基线不是试用，不改记录");

            // 断网冷启：已验真的入口记录仍指向 builtin，不退回被撤回的版本。
            m_fx.Transport.FailAll = PatchNetError.Offline;
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).IsBuiltin, Is.True);
            Assert.That(m_fx.Store.Releases.Verify(Record("r1")), Is.Empty, "撤回不删本机文件");
        }

        [Test]
        public void AndroidPatchBootSkipsAWithdrawnActiveVersionBeforeTheRetainedOneIsPrepared()
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            m_fx.SetEntry(2, "r1", action: "withdraw", withdrawn: new[] { "r2" });
            var check = Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download));

            // 用户没点下载：下次冷启动也不再选被撤回的当前可用 r2，退到上个可用 r1。
            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"), boot.Reason);
            Assert.That(boot.Reason, Does.Contain("r2"));

            // r1 也被撤回时回内置基线。
            var state = m_fx.Store.Load();
            state.Withdrawn.Add("r1");
            m_fx.Store.Save(state);
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).IsBuiltin, Is.True);
        }

        [Test]
        public void AndroidPatchBootWithdrawnToThePreviousVersionThatCrashesFallsBackToBuiltin()
        {
            // 当前可用 r2、上个可用 r1；撤回 r2 指回 r1，r1 试用时崩溃。
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            m_fx.SetEntry(1, "r1", action: "withdraw", withdrawn: new[] { "r2" });
            Prepare("r2");
            var trial = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(trial.Release, Is.EqualTo("r1"));
            Assert.That(trial.IsTrial, Is.True);

            var next = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(next.Recovered, Is.EqualTo("r1"));
            Assert.That(next.IsBuiltin, Is.True, $"崩溃过的 r1 不再启动，实际启动 {next.Release}");
            var again = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(again.IsBuiltin, Is.True, $"之后也不再选它，实际启动 {again.Release}");
            Assert.That(m_fx.Store.Load().Quarantined, Does.Contain("r1"));
        }

        public enum OldRecord
        {
            Active,
            Pending,
            Previous,
        }

        /// <summary>#721 V5：在 1.0 的包上装好的补丁，覆盖安装 1.1 之后一个都不能加载。</summary>
        [Test]
        public void NewHostIgnoresPatchesOfTheOldOne([Values] OldRecord record)
        {
            m_fx.Install("r1", active: record != OldRecord.Previous, previous: record == OldRecord.Previous);
            if (record == OldRecord.Pending)
            {
                m_fx.Publish("r2", "b");
                m_fx.SetEntry(1, "r2");
                Prepare("r1");
            }
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo(record == OldRecord.Pending ? "r2" : "r1"), "旧包上会用它");

            var store = new PatchStore(m_fx.Store.Root, m_fx.ScopeWith(hostVersion: "1.1.0"));
            var boot = Run(new PatchLaunch(store, m_fx.NewPreparer(store: store)).SelectAsync(CancellationToken.None));
            Assert.That(boot.IsBuiltin, Is.True, $"{boot.Release}：{boot.Reason}");
            Assert.That(boot.IsTrial, Is.False);
        }

        [Test]
        public void AndroidPatchBootNeverSelectsAQuarantinedVersion()
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            var state = m_fx.Store.Load();
            state.Quarantined.Add("r2");
            m_fx.Store.Save(state);
            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"));
            Assert.That(boot.Reason, Does.Contain("r2 已隔离"));
        }

        [TestCase("ui.bundle")]
        [TestCase(PatchProtocol.MANIFEST_FILE)]
        public void AndroidPatchBootFallsBackWhenAFileExistsButCannotBeRead(string file)
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            using (new FileStream(Path.Combine(m_fx.Store.Releases.Dir("r2"), file), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
                Assert.That(boot.Release, Is.EqualTo("r1"), "读不出按不完整处理，退回完好的版本");
                Assert.That(boot.Reason, Does.Contain("r2 不完整"));
            }
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r2"), "能读了照常用");
        }

        [TestCase("payload")]
        [TestCase("signature")]
        public void AndroidPatchBootFallsBackWhenTheManifestLosesAField(string field)
        {
            // 存储静默出错：字段名坏了，但仍是合法 JSON。
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            RenameField(Path.Combine(m_fx.Store.Releases.Dir("r2"), PatchProtocol.MANIFEST_FILE), field);
            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"));
            Assert.That(boot.Reason, Does.Contain("r2 不完整"));
        }

        [Test]
        public void AndroidPatchBootStartsBuiltinWhenAStateRecordLosesItsRelease()
        {
            m_fx.Install("r1", active: true);
            string path = Path.Combine(m_fx.Store.Root, "state.json");
            RenameField(path, "release");
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).IsBuiltin, Is.True, "按状态文件损坏处理，用内置版本");
            Assert.That(File.Exists(path + PatchStore.CORRUPT_SUFFIX), Is.True, "坏文件改名保留");
        }

        private static void RenameField(string path, string field)
        {
            string text = File.ReadAllText(path);
            Assert.That(text, Does.Contain($"\"{field}\""));
            File.WriteAllText(path, text.Replace($"\"{field}\"", $"\"_{field}\""));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AndroidPatchBootRepairsTheDamagedActiveVersionAndTriesItAgain(bool commits)
        {
            m_fx.Install("r1", previous: true);
            m_fx.Install("r2", active: true);
            m_fx.SetEntry(1, "r2");
            Assert.That(Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate), "正在运行 r2 时无需下载");

            m_fx.Damage("r2", "ui.bundle");
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            // 受控的资源包名不带内容哈希，r1 里同名不同内容；差的这点字节不用再问。
            m_fx.PromptBytes = 1048576;
            var preparer = m_fx.NewPreparer("r1");
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), check.Detail);
            Assert.That(check.Missing.ConvertAll(f => f.Path), Is.EqualTo(new[] { "ui.bundle" }), "只补坏的文件");
            var outcome = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
            Assert.That(outcome.Downloaded, Is.EqualTo(1));

            var process = NewProcess();
            var trial = Run(process.SelectAsync(CancellationToken.None));
            Assert.That(trial.Release, Is.EqualTo("r2"));
            Assert.That(trial.IsTrial, Is.True);
            if (commits)
            {
                Assert.That(process.Commit(), Is.True);
                var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
                Assert.That(boot.Release, Is.EqualTo("r2"));
                Assert.That(boot.IsTrial, Is.False);
                Assert.That(m_fx.Store.Load().Previous.Release, Is.EqualTo("r1"));
                return;
            }

            // 补完后试用崩溃：隔离 r2，由 r1 顶上，不反复选 r2，也不再下载它。
            var next = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(next.Recovered, Is.EqualTo("r2"));
            Assert.That(next.Release, Is.EqualTo("r1"));
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            Assert.That(Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate));

            // 之后的新版本以 r1 作上个可用，不是被隔离的 r2。
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(2, "r3");
            Prepare("r1");
            var newer = NewProcess();
            Assert.That(Run(newer.SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r3"));
            Assert.That(newer.Commit(), Is.True);
            Assert.That(m_fx.Store.Load().Previous.Release, Is.EqualTo("r1"));
        }

        [Test]
        public void AndroidPatchBootStartupTextsShipWithThePackage()
        {
            string path = Path.Combine(Application.dataPath, "Resources/Config/UpdateUIDefine.json");
            var shipped = JObject.Parse(File.ReadAllText(path));
            var defaults = JObject.Parse(JsonUtility.ToJson(new TextDefine()));
            Assert.That(JToken.DeepEquals(shipped, defaults), Is.True,
                "随包启动文本与 TextDefine 默认值一致；改字段或文案后用菜单 DGame Tools/Settings/Save Update UI Define Config 重新生成");
            Assert.That(shipped.Property("Game_Version_Key"), Is.Null, "不再记录 GAME_VERSION");
            foreach (var text in shipped.Properties())
            {
                string chinese = (string)text.Value["CN"];
                string english = (string)text.Value["EN"];
                Assert.That(chinese, Is.Not.Empty, text.Name);
                Assert.That(english, Is.Not.Empty.And.Not.Match(@"\p{IsCJKUnifiedIdeographs}"), text.Name);
                Assert.That(Placeholders(english), Is.EqualTo(Placeholders(chinese)), $"{text.Name} 两种语言的占位符一致");
            }
        }

        private static string[] Placeholders(string text) =>
            Regex.Matches(text, @"\{.*?\}").Cast<Match>().Select(match => match.Value).ToArray();

        private PatchLaunch NewProcess() => new PatchLaunch(new PatchStore(m_fx.Store.Root, m_fx.Store.Scope), m_fx.NewPreparer());

        private PatchVersionRecord Record(string release) =>
            new PatchVersionRecord { Release = release, ManifestSha256 = m_fx.ManifestSha(release) };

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
}
