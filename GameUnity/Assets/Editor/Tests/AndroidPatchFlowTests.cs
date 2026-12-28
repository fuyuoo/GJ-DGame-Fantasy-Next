using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.Patch;
using GameProto;
using Launcher;
using NUnit.Framework;
using Procedure;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using YooAsset;

namespace DGame.Tests
{
    using ProcedureBase = Procedure.ProcedureBase;

    /// <summary>
    /// 启动流程里玩家看得到的部分（#451、#721）：检查、询问、下载、取消、重试与各种失败各走到哪一步、写什么；
    /// 入口不通或清单停住要等多久；空间不足、写不进去、坏的加密包和读坏的状态文件都不卡住启动；校验在后台做，提示停够时长，文字跟随语言。
    /// </summary>
    public class AndroidPatchFlowTests
    {
        private PatchFixture m_fx;
        private GameObject m_root;
        private bool m_useChinese;

        [SetUp]
        public void SetUp()
        {
            m_fx = new PatchFixture();
            m_root = new GameObject("UIRoot");
            new GameObject("UICanvas", typeof(RectTransform)).transform.SetParent(m_root.transform);
            LauncherMgr.Initialize();
            m_useChinese = UpdateUIDefine.Instance.UseChinese;
            UpdateUIDefine.Instance.UseChinese = true;
        }

        [TearDown]
        public void TearDown()
        {
            LauncherMgr.CloseUI<LoadTipsUI>();
            LauncherMgr.CloseUI<LoadUpdateUI>();
            UpdateUIDefine.Instance.UseChinese = m_useChinese;
            UnityEngine.Object.DestroyImmediate(m_root);
            m_fx.Dispose();
        }

        [Test]
        public void NoSpaceFailureDialogIsNotClosedByTheClickThatStartedTheDownload()
        {
            var preparer = NewCandidate(out var check);
            m_fx.Disk.Available = 100;
            m_fx.Transport.Requests.Clear();
            var frame = new UniTaskCompletionSource();
            var download = default(UniTask<PatchOutcome>);
            LauncherMgr.ShowMessageBox("确定下载", "确定", () => download = DownloadThenShowFailure(preparer, check, () => frame.Task).Preserve());

            ClickConfirm();
            Assert.That(download.Status, Is.EqualTo(UniTaskStatus.Pending), "确认回调返回时下载还没开始");
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "确认框已关");

            frame.TrySetResult();
            var outcome = Run(download);
            Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Failed));
            Assert.That(outcome.Stage, Is.EqualTo(PatchStage.Space));
            Assert.That(m_fx.Transport.Requests, Is.Empty, "空间不足不发下载请求");
            Assert.That(DialogText(), Does.Contain("手机空间不足").And.EndWith("S-04"), "失败框还在，写明原因");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProgressIsHiddenWhileADialogIsOpen(bool launcherShown)
        {
            // 进业务后启动画面已经关掉，这时启动失败，对话框背后也要有启动画面
            if (launcherShown)
            {
                LauncherMgr.ShowUI<LoadUpdateUI>("正在准备…");
            }
            bool ProgressVisible() => LauncherMgr.GetActiveUI<LoadUpdateUI>().gameObject.GetComponentInChildren<Scrollbar>(true).gameObject.activeInHierarchy;

            LauncherMgr.ShowMessageBox("第一个", "确定", () => LauncherMgr.ShowMessageBox("第二个", "确定", null));
            Assert.That(ProgressVisible(), Is.False);
            LauncherMgr.RefreshProgress(0.5f);
            Assert.That(ProgressVisible(), Is.False, "刷新进度不会让它露出来");
            ClickConfirm();
            Assert.That(DialogText(), Is.EqualTo("第二个"));
            Assert.That(ProgressVisible(), Is.False);
            ClickConfirm();
            Assert.That(ProgressVisible(), Is.True, "对话框关掉后恢复");
        }

        [Test]
        public void DialogOpenedInsideTheConfirmCallbackStaysOpen()
        {
            // 重试立刻又失败（请求没能发出等）：新框在回调里同步弹出，也不能被这次点击关掉。
            LauncherMgr.ShowMessageBox("第一次失败", "确定", () => LauncherMgr.ShowMessageBox("第二次失败", "确定", () => { }));
            ClickConfirm();
            Assert.That(DialogText(), Is.EqualTo("第二次失败"));
        }

        [Test]
        public void WriteErrorsBecomeFailuresInsteadOfEscaping()
        {
            // 候选目录的位置被一个文件占着：建目录抛 IOException。记录失败本身照常成功。
            var preparer = NewCandidate(out var check);
            Directory.CreateDirectory(m_fx.Store.Releases.Root);
            File.WriteAllText(m_fx.Store.Releases.Dir("r2"), "占位");
            var outcome = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
            AssertWriteFailure(outcome.Kind == PatchOutcomeKind.Failed, outcome.Stage, outcome.Reason, outcome.Detail);
            Assert.That(m_fx.Store.Load().LastFailure.Stage, Is.EqualTo(PatchStage.Write));
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r1"), "继续用本机版本");
        }

        [Test]
        public void FailingToRecordTheFailureOnlyLogs()
        {
            var preparer = NewCandidate(out var check);
            var recordLog = new Regex("补丁失败记录没有写入");

            using (LockState())
            {
                // 空间不足，且失败记不下来：仍报空间不足。
                m_fx.Disk.Available = 100;
                LogAssert.Expect(LogType.Warning, recordLog);
                var space = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
                Assert.That(space.Kind, Is.EqualTo(PatchOutcomeKind.Failed));
                Assert.That(space.Stage, Is.EqualTo(PatchStage.Space));
                m_fx.Disk.Available = long.MaxValue;

                // 全部下完，登记待试时写不进去。
                LogAssert.Expect(LogType.Warning, recordLog);
                var register = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
                AssertWriteFailure(register.Kind == PatchOutcomeKind.Failed, register.Stage, register.Reason, register.Detail);
            }

            // 恢复可写后重试成功，已下载的文件不重下；冷启动复核时又写不进去：不试用，用本机版本。
            var retry = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(retry.Missing, Is.Empty);
            Assert.That(Run(preparer.PrepareAsync(retry, null, CancellationToken.None)).Kind, Is.EqualTo(PatchOutcomeKind.Ready));
            using (LockState())
            {
                LogAssert.Expect(LogType.Warning, recordLog);
                Assert.That(Run(preparer.ConfirmTrialAsync(CancellationToken.None)), Does.Contain("无法核对候选 r2").And.Contain("IOException"));

                // 入口变了却写不进去：保存状态抛 IOException，记录失败时再抛一次。
                m_fx.SetEntry(2, "r2");
                LogAssert.Expect(LogType.Warning, recordLog);
                var changed = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None));
                AssertWriteFailure(changed.Kind == PatchCheckKind.Failed, changed.Stage, changed.Reason, changed.Detail);
            }
            Assert.That(m_fx.Store.Load().Trial, Is.Null);
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r1"));
        }

        [Test]
        public void UnchangedEntryIsNotSavedAgainSoAFullDiskDoesNotStopTheGame()
        {
            m_fx.Install("r2", active: true);
            m_fx.SetEntry(1, "r2", withdrawn: new[] { "r1" });
            var fsm = new RecordingFsm();
            Assert.That(Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate));
            using (LockState())
            {
                Handle(fsm, Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None)));
            }
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "没有新版本，不弹框");
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }));

            // 另存的最高代次丢了：入口没变也补写，之后状态文件再坏仍拒绝旧入口。
            string generation = Path.Combine(m_fx.Store.Root, "highest-generation");
            File.Delete(generation);
            Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None));
            Assert.That(File.Exists(generation), Is.True);

            // 撤回名单或代次变了照常记下。
            m_fx.SetEntry(1, "r2", withdrawn: new[] { "r1", "r0" });
            Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None));
            Assert.That(m_fx.Store.Load().Withdrawn, Is.EqualTo(new[] { "r1", "r0" }));
            m_fx.SetEntry(2, "r2", withdrawn: new[] { "r1", "r0" });
            Run(m_fx.NewPreparer("r2").CheckAsync(CancellationToken.None));
            Assert.That(m_fx.Store.Load().HighestGeneration, Is.EqualTo(2));
        }

        [Test]
        public void BootFailureThatCannotBeRecordedStillLetsTheNextProcessRecover()
        {
            Prepare(NewCandidate(out var check), check);
            var process = NewProcess();
            Assert.That(Run(process.SelectAsync(CancellationToken.None)).IsTrial, Is.True);
            using (LockState())
            {
                LogAssert.Expect(LogType.Warning, new Regex("启动失败没有写入记录"));
                process.Fail(PatchStage.Preload, "受控");
            }
            Assert.That(process.Failed, Is.True);
            var next = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(next.Release, Is.EqualTo("r1"));
            Assert.That(next.Recovered, Is.EqualTo("r2"), "试用标记还在，按试用未完成隔离");
        }

        [Test]
        public void InterruptedTrialIsSkippedEvenWhenTheQuarantineCannotBeSaved()
        {
            StartTrial();
            using (LockState())
            {
                for (int start = 0; start < 2; start++)
                {
                    ExpectBootRecordNotSaved();
                    var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
                    Assert.That(boot.Release, Is.EqualTo("r1"), "启动不中断，也不再试 r2");
                    Assert.That(boot.Recovered, Is.EqualTo("r2"));
                }
            }
            Assert.That(m_fx.Store.Load().Trial.Release, Is.EqualTo("r2"), "磁盘上还是旧记录");

            // 同一进程里恢复可写：检查入口的那次写入带上隔离，不再下载 r2。
            var store = new PatchStore(m_fx.Store.Root, m_fx.Store.Scope);
            using (LockState())
            {
                ExpectBootRecordNotSaved();
                Assert.That(store.RecoverInterruptedTrial(), Is.EqualTo("r2"));
            }
            store.RegisterEntry(m_fx.EntryBytes);
            AssertQuarantined();
            Assert.That(Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)).Kind, Is.EqualTo(PatchCheckKind.UpToDate));
        }

        [Test]
        public void InterruptedTrialIsQuarantinedByTheNextStartThatCanWrite()
        {
            StartTrial();
            using (LockState())
            {
                ExpectBootRecordNotSaved();
                Run(NewProcess().SelectAsync(CancellationToken.None));
            }
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            AssertQuarantined();
        }

        [TestCase(0)]
        [TestCase(3)]
        public void CommittedVersionSurvivesWhenTheCommitCannotBeSaved(int fullStarts)
        {
            var process = StartTrial();
            using (LockState())
            {
                ExpectBootRecordNotSaved();
                Assert.That(process.Commit(), Is.True);
                for (int start = 0; start < fullStarts; start++)
                {
                    ExpectBootRecordNotSaved();
                    AssertBootsCommitted();
                }
            }
            AssertBootsCommitted();
            var state = m_fx.Store.Load();
            Assert.That(state.Active.Release, Is.EqualTo("r2"), "恢复可写后补上提交");
            Assert.That(state.Previous.Release, Is.EqualTo("r1"));
            Assert.That(state.Trial, Is.Null);
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.Quarantined, Is.Empty);
        }

        [Test]
        public void CommittedVersionThatLaterFailsIsStillQuarantinedWhileNothingCanBeSaved()
        {
            var process = StartTrial();
            using (LockState())
            {
                ExpectBootRecordNotSaved();
                Assert.That(process.Commit(), Is.True);
                ExpectBootRecordNotSaved();
                var next = NewProcess();
                Assert.That(Run(next.SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r2"));
                LogAssert.Expect(LogType.Warning, new Regex("启动失败没有写入记录"));
                next.Fail(PatchStage.Startup, "受控");
                ExpectBootRecordNotSaved();
                Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            }
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"));
            AssertQuarantined();
        }

        [Test]
        public void EarlierCommitOfTheSameVersionDoesNotExcuseALaterCrash()
        {
            // r2 正常提交过；撤回到 r1 并提交后，再以新代次发布同一个 r2 重新试用，这次没走到提交。
            Assert.That(StartTrial().Commit(), Is.True);
            m_fx.SetEntry(2, "r1", action: "withdraw", withdrawn: new[] { "r2" });
            Assert.That(StartTrialOf("r1", running: "r2").Commit(), Is.True);
            m_fx.SetEntry(3, "r2");
            StartTrialOf("r2", running: "r1");

            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Recovered, Is.EqualTo("r2"), "旧的提交凭据不算数，照旧隔离");
            AssertQuarantined();
        }

        [Test]
        public void DamagedLocalManifestIsRewrittenWithoutAskingToDownloadZeroFiles()
        {
            var preparer = NewCandidate(out var check);
            var fsm = new RecordingFsm();
            var procedure = new CreateDownloaderProcedure();
            procedure.OnCreate(fsm);
            procedure.HandleCheck(check);
            Assert.That(DialogText(), Does.Contain("发现新版本"), "有文件要下时照常确认");
            Assert.That(fsm.Switched, Is.Empty);
            LauncherMgr.CloseUI<LoadTipsUI>();

            Prepare(preparer, check);
            m_fx.Damage("r2", PatchProtocol.MANIFEST_FILE);
            var again = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(again.Missing, Is.Empty);
            procedure.HandleCheck(again);
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "不弹“0 个文件”的确认框");
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }));
            Assert.That(fsm.GetShareData<PatchCheck>(DownloadFileProcedure.CHECK_KEY), Is.SameAs(again), "下载流程取到的是最近一次检查");

            Prepare(preparer, again);
            Assert.That(m_fx.Store.Releases.Verify(m_fx.Store.Load().Pending), Is.Empty, "清单已重写");
        }

        [Test]
        public void PromptCountsOnlyWhatMustBeDownloaded()
        {
            // 要下载：1.5 MB 的界面包、热更代码和三个版本文件；配置包在安装包里，AOT 元数据在 r1 目录里。
            var bundle = new byte[3 * 1048576 / 2];
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b", uiBundle: bundle);
            m_fx.SetEntry(1, "r2");
            m_fx.Builtin.Files["config.bundle"] = m_fx.Transport.Objects[m_fx.FileUrl("r2", "config.bundle")];
            m_fx.PromptBytes = 1048576;
            var preparer = m_fx.NewPreparer("r1");
            var check = Run(preparer.CheckAsync(CancellationToken.None));
            var fsm = new RecordingFsm();
            Handle(fsm, check);
            Assert.That(DialogText(), Is.EqualTo("发现新版本，需要下载 1.5 MB\n下载好后，下次启动生效"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "下载", "先进游戏" }));
            Assert.That(fsm.Switched, Is.Empty);
            LauncherMgr.CloseUI<LoadTipsUI>();

            Prepare(preparer, check);
            var requested = m_fx.RequestedFiles("r2");
            Assert.That(requested, Is.EquivalentTo(PatchFixture.VersionFiles("r2").Append("ui.bundle").Append("gamelogic.rawfile")));
            Assert.That(check.DownloadBytes, Is.EqualTo(m_fx.SizeOf("r2", requested)));

            // 比下限只少 1 字节：不弹框，直接准备。
            m_fx.Publish("r3", "c", uiBundle: bundle);
            m_fx.SetEntry(2, "r3");
            m_fx.PromptBytes = Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)).DownloadBytes + 1;
            fsm = new RecordingFsm();
            Handle(fsm, Run(m_fx.NewPreparer("r1").CheckAsync(CancellationToken.None)));
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null);
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }));
        }

        [Test]
        public void CancelKeepsVerifiedFiles()
        {
            var preparer = NewCandidate(out var check);
            var late = m_fx.Transport.Defer(m_fx.FileUrl("r2", "ui.bundle"));
            var fsm = new RecordingFsm();
            var procedure = new DownloadFileProcedure();
            procedure.OnCreate(fsm);
            procedure.Begin(preparer, check, () => UniTask.CompletedTask);
            m_fx.Transport.Receive(m_fx.FileUrl("r2", "ui.bundle"), 10);
            Assert.That(NoticeText(), Does.StartWith("正在下载"));
            Assert.That(fsm.Switched, Is.Empty);

            ClickPlayNow();
            procedure.OnExit();
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }), "用本机版本继续");
            Assert.That(ButtonsOf(LauncherMgr.GetActiveUI<LoadUpdateUI>()), Is.Empty, "离开下载画面后按钮收起");

            // 迟到的数据：内容是对的也不落地，不再切换流程。
            late.TrySetResult(PatchResponse.Of(m_fx.Transport.Objects[m_fx.FileUrl("r2", "ui.bundle")]));
            Assert.That(fsm.Switched, Has.Count.EqualTo(1));
            Assert.That(NoticeText(), Does.Not.Contain("正在下载"));
            var state = m_fx.Store.Load();
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.LastFailure, Is.Null, "取消不是失败");
            Assert.That(Run(m_fx.Store.SelectBootAsync()).Release, Is.EqualTo("r1"));
            Assert.That(Directory.GetFiles(m_fx.Store.Releases.Dir("r2"), "*" + PatchStore.PART_SUFFIX), Is.Empty);

            // 下次启动只下剩下的那个。
            m_fx.Transport.Deferred.Clear();
            m_fx.Transport.Requests.Clear();
            var next = m_fx.NewPreparer("r1");
            Prepare(next, Run(next.CheckAsync(CancellationToken.None)));
            Assert.That(m_fx.RequestedFiles("r2"), Is.EqualTo(new[] { "ui.bundle" }));
        }

        [Test]
        public void RetryResumesWithoutAskingAgain()
        {
            var preparer = NewCandidate(out var check);
            var fsm = new RecordingFsm();
            Handle(fsm, check);
            ClickConfirm();
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }));

            m_fx.Transport.FailAfter = 2;
            var procedure = new DownloadFileProcedure();
            procedure.OnCreate(fsm);
            fsm.Switched.Clear();
            Assert.That(Run(procedure.Download(preparer, fsm.GetShareData<PatchCheck>(DownloadFileProcedure.CHECK_KEY), () => UniTask.CompletedTask, CancellationToken.None)).Kind,
                Is.EqualTo(PatchOutcomeKind.Failed));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "重试", "先进游戏" }));
            ClickConfirm();
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(CreateDownloaderProcedure) }), "重试先重读入口");

            // 入口没变：不弹框，接着下剩余的。
            m_fx.Transport.FailAfter = -1;
            fsm.Switched.Clear();
            var again = Run(preparer.CheckAsync(CancellationToken.None));
            Handle(fsm, again);
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "不再问一次");
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }));
            Assert.That(again.DownloadBytes, Is.LessThan(check.DownloadBytes).And.GreaterThan(0));

            // 期间入口换了版本：重新问。
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(2, "r3");
            fsm.Switched.Clear();
            Handle(fsm, Run(preparer.CheckAsync(CancellationToken.None)));
            Assert.That(DialogText(), Does.Contain("发现新版本"));
            Assert.That(fsm.Switched, Is.Empty);
        }

        [TestCase(true, TestName = "MoreToDownloadThanEstimatedAsksOnceMore(安装包里的读不出)")]
        [TestCase(false, TestName = "MoreToDownloadThanEstimatedAsksOnceMore(别的版本里的内容不符)")]
        public void MoreToDownloadThanEstimatedAsksOnceMore(bool inApp)
        {
            var bundle = new byte[3 * 1048576 / 2];
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b", uiBundle: bundle);
            m_fx.SetEntry(1, "r2");
            m_fx.ShipInApp("r2");
            m_fx.PromptBytes = 1048576;
            if (inApp)
            {
                m_fx.Builtin.Files["ui.bundle"] = null;
            }
            else
            {
                m_fx.Builtin.Files.Remove("ui.bundle");
                var damaged = new byte[bundle.Length];
                damaged[0] = 1;
                File.WriteAllBytes(Path.Combine(m_fx.Store.Releases.Dir("r1"), "ui.bundle"), damaged);
            }
            var preparer = m_fx.NewPreparer("r1");
            var fsm = new RecordingFsm();
            Handle(fsm, Run(preparer.CheckAsync(CancellationToken.None)));
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }), "按名字估算只差版本文件，不问");

            Download(fsm, preparer);
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(CreateDownloaderProcedure) }), "实际要下的多出很多，回去再问");
            Assert.That(m_fx.RequestedFiles("r2"), Is.Empty, "没同意之前不下载");

            fsm.Switched.Clear();
            var again = Run(preparer.CheckAsync(CancellationToken.None));
            Handle(fsm, again);
            Assert.That(DialogText(), Does.StartWith("发现新版本，需要下载 1.5 MB"));
            Assert.That(fsm.Switched, Is.Empty);
            ClickConfirm();

            // 同意之后断网重试：不再问，也不会又绕回来。
            m_fx.Transport.FailAfter = 0;
            Download(fsm, preparer);
            ClickConfirm();
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(CreateDownloaderProcedure) }));
            m_fx.Transport.FailAfter = -1;
            m_fx.Transport.Requests.Clear();
            fsm.Switched.Clear();
            Handle(fsm, Run(preparer.CheckAsync(CancellationToken.None)));
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null);
            Download(fsm, preparer);
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadOverProcedure) }));
            Assert.That(m_fx.RequestedFiles("r2"), Is.EquivalentTo(PatchFixture.VersionFiles("r2").Append("ui.bundle")));
            Assert.That(m_fx.SizeOf("r2", m_fx.RequestedFiles("r2")), Is.EqualTo(again.DownloadBytes));
        }

        /// <summary>用流程共享数据里的检查结果跑一遍下载流程；切换记录从头开始。</summary>
        private static void Download(RecordingFsm fsm, PatchPreparer preparer)
        {
            fsm.Switched.Clear();
            var procedure = new DownloadFileProcedure();
            procedure.OnCreate(fsm);
            Run(procedure.Download(preparer, fsm.GetShareData<PatchCheck>(DownloadFileProcedure.CHECK_KEY), () => UniTask.CompletedTask, CancellationToken.None));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StalledManifestFailsAfterOneStallPerAddress(bool sameSource)
        {
            NewCandidate(out _);
            string manifest = m_fx.FileUrl("r2", PatchProtocol.MANIFEST_FILE);
            m_fx.Transport.Silent.Add(manifest);
            m_fx.Transport.Silent.Add(manifest.Replace(PatchFixture.MAIN, PatchFixture.FALLBACK));
            m_fx.Transport.Requests.Clear();
            var check = Run(m_fx.NewPreparer("r1", sameSource ? PatchFixture.MAIN : PatchFixture.FALLBACK).CheckAsync(CancellationToken.None));
            int addresses = sameSource ? 1 : 2;
            Assert.That(m_fx.Transport.Requests.Count(url => url.EndsWith(PatchProtocol.MANIFEST_FILE)), Is.EqualTo(addresses));
            Assert.That(m_fx.Transport.Now, Is.EqualTo(addresses * m_fx.StallSeconds));
            Handle(new RecordingFsm(), check);
            Assert.That(DialogText(), Does.EndWith("M-01"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "重试", "先进游戏" }));
        }

        [Test]
        public void EntryReadBeforeTheTrialServesTheNextCheckOnce()
        {
            Prepare(NewCandidate(out var pending), pending);
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(2, "r3");
            m_fx.Transport.Requests.Clear();
            var preparer = m_fx.NewPreparer();
            var boot = Run(new PatchLaunch(new PatchStore(m_fx.Store.Root, m_fx.Store.Scope), preparer).SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"), "入口已换成 r3，不试用 r2");
            int EntryReads() => m_fx.Transport.Requests.Count(url => url == m_fx.Url(PatchProtocol.EntryKey(PatchFixture.CHANNEL)));

            Assert.That(Run(preparer.CheckAsync(CancellationToken.None)).Entry.Release, Is.EqualTo("r3"));
            Assert.That(EntryReads(), Is.EqualTo(1), "同一次启动不等第二遍");

            // 之后的检查（失败重试、下载期间入口变了）重新读。
            m_fx.SetEntry(3, "r3");
            Assert.That(Run(preparer.CheckAsync(CancellationToken.None)).Entry.Generation, Is.EqualTo(3));
            Assert.That(EntryReads(), Is.EqualTo(2));
        }

        private static void Handle(RecordingFsm fsm, PatchCheck check)
        {
            var procedure = new CreateDownloaderProcedure();
            procedure.OnCreate(fsm);
            procedure.HandleCheck(check);
        }

        private static string[] ButtonTexts(UIBase ui) => ButtonsOf(ui).Select(button => button.GetComponentInChildren<Text>().text).ToArray();

        [Test]
        public void CorruptStateThatCannotBeRewrittenStillKeepsTheHighestGeneration()
        {
            NewCandidate(out _);
            File.WriteAllText(Path.Combine(m_fx.Store.Root, "state.json"), "{");
            using (LockState())
            {
                LogAssert.Expect(LogType.Warning, new Regex("状态文件无法读取"));
                LogAssert.Expect(LogType.Warning, new Regex("没有处理完"));
                Assert.That(m_fx.Store.Load().HighestGeneration, Is.EqualTo(1));
            }
            Assert.That(m_fx.Store.Load().HighestGeneration, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DamagedEncryptedBundleFailsTheBootAndTheNextProcessFallsBack([Values(true, false)] bool trial)
        {
            Prepare(NewCandidate(out var check, EncryptedBundle()), check);
            var process = NewProcess();
            var boot = Run(process.SelectAsync(CancellationToken.None));
            if (!trial)
            {
                Assert.That(process.Commit(), Is.True);
                process = NewProcess();
                boot = Run(process.SelectAsync(CancellationToken.None));
            }
            Assert.That(boot.Release, Is.EqualTo("r2"));
            Assert.That(boot.IsTrial, Is.EqualTo(trial));

            // 完好的加密包直接从已校验的版本目录加载；解包缓存里没有它也不影响。
            var intact = Load(boot);
            Assert.That(intact.OverridesUnpackRule, Is.True, "Android 上加密包也不走解包缓存");
            Assert.That(Path.GetFullPath(intact.FilePath), Is.EqualTo(Path.GetFullPath(Path.Combine(boot.PackageRoot, "ui.bundle"))));
            yield return WaitDone(intact);
            Assert.That(intact.Succeeded, Is.True, intact.Error);
            intact.Unload();

            // 启动校验之后文件坏了：有限帧内报失败，不重试。
            m_fx.Damage("r2", "ui.bundle");
            LogAssert.ignoreFailingMessages = true;
            var damaged = Load(boot);
            yield return WaitDone(damaged);
            LogAssert.ignoreFailingMessages = false;
            Assert.That(damaged.IsDone, Is.True, "不无限重试");
            Assert.That(damaged.Succeeded, Is.False);

            process.Fail(PatchStage.Preload, damaged.Error);
            var state = m_fx.Store.Load();
            Assert.That(state.Quarantined, Does.Contain("r2"));
            Assert.That(state.LastFailure.Stage, Is.EqualTo(PatchStage.Preload));
            Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r1"), "下次启动退回上个可用版本");
        }

        [UnityTest]
        public IEnumerator BuiltinVersionChecksTheUnpackCacheByContent()
        {
            using (var cache = new UnpackCacheProbe(PatchFileSystem.CreateBootParameters(new FileOffsetDecryption(), null)))
            {
                cache.Write("aa01", "content", "content");
                cache.Write("bb02", "content", "c0ntent");
                cache.StartInitialize();
                for (int frame = 0; frame < 600 && !cache.IsDone; frame++)
                {
                    cache.Update();
                    yield return null;
                }
                Assert.That(cache.Succeeded, Is.True, cache.Error);
                Assert.That(cache.Contains("aa01"), Is.True, "完好的缓存保留");
                Assert.That(cache.Contains("bb02"), Is.False, "大小没变、内容坏了的缓存被清掉，之后重新解包");
            }
        }

        [UnityTest]
        public IEnumerator ReadyNoticeStaysForTheNoticeTime()
        {
            Assert.That(ProcedureBase.NOTICE_SECONDS, Is.GreaterThanOrEqualTo(2f), "#451 验收：至少 2 秒");
            var fsm = new RecordingFsm();
            var procedure = new DownloadOverProcedure();
            procedure.OnCreate(fsm);
            float enteredAt = Time.realtimeSinceStartup;
            procedure.OnEnter();
            // 进入后的第一次更新带着上一帧的长间隔，不能算进停留时长。
            procedure.OnUpdate(10f, 10f);
            Assert.That(fsm.Switched, Is.Empty);
            while (fsm.Switched.Count == 0 && Time.realtimeSinceStartup - enteredAt < ProcedureBase.NOTICE_SECONDS + 5f)
            {
                Assert.That(NoticeText(), Is.EqualTo(UpdateUIDefine.Instance.Download_Over_Tips.Text));
                yield return null;
                procedure.OnUpdate(0f, 0f);
            }
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }), "停够后自动继续");
            Assert.That(Time.realtimeSinceStartup - enteredAt, Is.GreaterThanOrEqualTo(ProcedureBase.NOTICE_SECONDS));
        }

        [TestCase(0.5, ProcedureBase.NOTICE_SECONDS)]
        [TestCase(5.0, 5.0)]
        public void RecoveredNoticeStaysWhileThePackageInitializes(double initSeconds, double continuesAt)
        {
            double now = 100;
            bool initStarted = false;
            async UniTask<InitializationOperation> Init()
            {
                initStarted = true;
                Assert.That(NoticeText(), Is.EqualTo("新版本没能启动，已换回原来的版本"), "初始化与提示同时进行");
                now += initSeconds;
                await UniTask.CompletedTask;
                return null;
            }
            UniTask Frame()
            {
                Assert.That(NoticeText(), Does.Contain("已换回原来的版本"));
                now += 0.25;
                return UniTask.CompletedTask;
            }

            Run(InitPackageProcedure.InitUnderRecoveredNotice("r2", Init, () => now, Frame));
            Assert.That(initStarted, Is.True);
            Assert.That(now - 100, Is.EqualTo(continuesAt), "只补足剩下的时长");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TrialBootSkipsTheEntryCheckAndPreloads(bool trial)
        {
            var process = StartTrial();
            if (!trial)
            {
                Assert.That(process.Commit(), Is.True);
                process = NewProcess();
                Run(process.SelectAsync(CancellationToken.None));
            }
            Assert.That(process.Boot.IsTrial, Is.EqualTo(trial));
            m_fx.Publish("r3", "c");
            m_fx.SetEntry(2, "r3");
            m_fx.Transport.Requests.Clear();

            var fsm = new RecordingFsm();
            var procedure = new CreateDownloaderProcedure();
            procedure.OnCreate(fsm);
            procedure.Begin(process.Boot, m_fx.NewPreparer("r2"), () => 0, () => UniTask.CompletedTask);
            if (trial)
            {
                Assert.That(m_fx.Transport.Requests, Is.Empty, "试用前刚复核过，不再请求入口");
                Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "不弹框");
                Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }));
            }
            else
            {
                Assert.That(m_fx.Transport.Requests, Does.Contain(m_fx.Url(PatchProtocol.EntryKey(PatchFixture.CHANNEL))));
                Assert.That(DialogText(), Does.Contain("发现新版本"), "普通启动照常检查并询问");
                Assert.That(fsm.Switched, Is.Empty);
            }
            procedure.OnExit();
        }

        [TestCase("ui.bundle", TestName = "FailedPlacementLeavesNoTempFile(下载)")]
        [TestCase("mscorlib.rawfile", TestName = "FailedPlacementLeavesNoTempFile(复用)")]
        public void FailedPlacementLeavesNoTempFile(string file)
        {
            // 目标位置有一个无权替换的坏文件：抛的是 UnauthorizedAccessException，不是 IOException。
            var preparer = NewCandidate(out var check);
            string dir = m_fx.Store.Releases.Dir("r2");
            string target = Path.Combine(dir, file);
            Directory.CreateDirectory(dir);
            File.WriteAllText(target, "damaged");
            File.SetAttributes(target, FileAttributes.ReadOnly);
            try
            {
                var outcome = Run(preparer.PrepareAsync(check, null, CancellationToken.None));
                Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Failed));
                Assert.That(outcome.Detail, Does.Contain(nameof(UnauthorizedAccessException)));
                Assert.That(Directory.GetFiles(dir, "*" + PatchStore.PART_SUFFIX), Is.Empty);
            }
            finally
            {
                File.SetAttributes(target, FileAttributes.Normal);
            }
        }

        [Test]
        public void StateThatCannotBeReadForAMomentIsReadAgain()
        {
            InstallWithQuarantine();
            var reader = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.None);
            AssertBootsAfterOneWait(reader.Dispose);
        }

        /// <summary>第一次重试等待时恢复状态文件，之后照常启动，记录都在。</summary>
        private void AssertBootsAfterOneWait(Action restore)
        {
            int waits = 0;
            var store = new PatchStore(m_fx.Store.Root, m_fx.Store.Scope)
            {
                ReadRetryWait = _ =>
                {
                    waits++;
                    restore();
                },
            };
            var boot = Run(new PatchLaunch(store, m_fx.NewPreparer(store: store)).SelectAsync(CancellationToken.None));
            Assert.That(waits, Is.EqualTo(1));
            Assert.That(boot.Release, Is.EqualTo("r1"));
            AssertStateKept();
        }

        [Test]
        public void StateWithoutReadPermissionForAMomentIsReadAgain()
        {
            InstallWithQuarantine();
            // 同名目录占着位置：读它抛的是 UnauthorizedAccessException。
            string aside = StatePath + ".aside";
            File.Move(StatePath, aside);
            Directory.CreateDirectory(StatePath);
            AssertBootsAfterOneWait(() =>
            {
                Directory.Delete(StatePath);
                File.Move(aside, StatePath);
            });
        }

        [TestCase(true, false, TestName = "UnreachableEntryStartsTheGameWithinTheLimit(有待试版本)")]
        [TestCase(false, false, TestName = "UnreachableEntryStartsTheGameWithinTheLimit(没有待试版本)")]
        [TestCase(true, true, TestName = "UnreachableEntryStartsTheGameWithinTheLimit(有待试版本，主备相同)")]
        [TestCase(false, true, TestName = "UnreachableEntryStartsTheGameWithinTheLimit(没有待试版本，主备相同)")]
        public void UnreachableEntryStartsTheGameWithinTheLimit(bool pending, bool sameSource)
        {
            if (pending)
            {
                Prepare(NewCandidate(out var check), check);
            }
            else
            {
                m_fx.Install("r1", active: true);
            }
            m_fx.Transport.Crawling = true;
            m_fx.Transport.Requests.Clear();
            var preparer = m_fx.NewPreparer(fallback: sameSource ? PatchFixture.MAIN : PatchFixture.FALLBACK);
            var boot = Run(new PatchLaunch(new PatchStore(m_fx.Store.Root, m_fx.Store.Scope), preparer).SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r1"));

            var fsm = new RecordingFsm();
            var procedure = new CreateDownloaderProcedure();
            procedure.OnCreate(fsm);
            double noticed = 0;
            procedure.Begin(boot, preparer, () => m_fx.Transport.Now, () =>
            {
                Assert.That(NoticeText(), Is.EqualTo("暂时连不上更新服务器，先进入游戏"));
                noticed += 0.25;
                return m_fx.Transport.NextFrame();
            });
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }), "不用点，自动用本机版本继续");
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "不弹框");
            Assert.That(noticed, Is.EqualTo(ProcedureBase.NOTICE_SECONDS));
            Assert.That(m_fx.Transport.Now, Is.LessThanOrEqualTo(12), "#721 V4：12 秒内进入载入");
            Assert.That(m_fx.Transport.Requests, Has.Count.EqualTo(sameSource ? 1 : 2), "每个地址只读一次，同一次启动不再读第二遍");
            procedure.OnExit();
            Assert.That(m_fx.Store.Load().Pending?.Release, Is.EqualTo(pending ? "r2" : null), "待试版本留到下次启动");
        }

        /// <summary>下载途中断网，没恢复就点重试：回到“网络断开”框，不自动进游戏；网络恢复后再点重试，不再问就接着下。</summary>
        [Test]
        public void RetryWhileStillOfflineReturnsToTheDisconnectedDialog()
        {
            var preparer = NewCandidate(out _);
            var fsm = new RecordingFsm();
            var procedure = new CreateDownloaderProcedure();
            procedure.OnCreate(fsm);
            void Check()
            {
                fsm.Switched.Clear();
                procedure.Begin(null, preparer, () => 0, () => throw new InvalidOperationException("不该停下来提示"));
                procedure.OnExit();
            }
            Check();
            ClickConfirm();
            m_fx.Transport.FailAfter = 1;
            var check = fsm.GetShareData<PatchCheck>(DownloadFileProcedure.CHECK_KEY);
            Assert.That(Run(DownloadThenShowFailure(preparer, check, () => UniTask.CompletedTask)).Kind, Is.EqualTo(PatchOutcomeKind.Failed));
            LauncherMgr.CloseUI<LoadTipsUI>();

            m_fx.Transport.FailAll = PatchNetError.Offline;
            for (int retry = 0; retry < 2; retry++)
            {
                Check();
                Assert.That(DialogText(), Is.EqualTo("网络断开，下载没有完成\n已下载的部分会保留\n\nE-01"));
                Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "重试", "先进游戏" }));
                Assert.That(fsm.Switched, Is.Empty, "不自动进游戏");
                ClickConfirm();
                Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(CreateDownloaderProcedure) }));
            }

            m_fx.Transport.FailAll = PatchNetError.None;
            m_fx.Transport.FailAfter = -1;
            Check();
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "不再问一次");
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(DownloadFileProcedure) }));
        }

        [Test]
        public void OutdatedAppIsToldOnceAndContinuesWithOneTap()
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            var old = new PatchStore(m_fx.Store.Root, m_fx.ScopeWith(hostVersion: "0.9.0"));
            var fsm = new RecordingFsm();
            Handle(fsm, Run(m_fx.NewPreparer(store: old).CheckAsync(CancellationToken.None)));
            Assert.That(DialogText(), Is.EqualTo("这个安装包收不到新版本了\n请安装最新的安装包\n\nH-03"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EqualTo(new[] { "知道了" }));
            Assert.That(fsm.Switched, Is.Empty);
            ClickConfirm();
            Assert.That(fsm.Switched, Is.EqualTo(new[] { typeof(PreloadProcedure) }), "用本机版本继续");
        }

        public enum VerifyAt
        {
            CurrentVersion,
            Trial,
            Candidate,
        }

        [UnityTest]
        public IEnumerator VerificationKeepsTheScreenResponsive([Values] VerifyAt at)
        {
            var plain = NewCandidate(out var check);
            if (at == VerifyAt.Trial)
            {
                Prepare(plain, check);
            }
            using (var gate = new ManualResetEventSlim())
            {
                // 正式环境用的后台执行方式，前面加一道闸：闸没开就是还没校验完。
                var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
                var store = new PatchStore(m_fx.Store.Root, m_fx.Store.Scope, work => PatchRuntime.InBackground(() =>
                {
                    threads.Add(Thread.CurrentThread.ManagedThreadId);
                    gate.Wait(10000);
                    work();
                }));
                var preparer = m_fx.NewPreparer("r1", store: store);
                var process = new PatchLaunch(store, preparer);
                bool done = false;
                PatchBoot boot = null;
                PatchOutcome outcome = null;
                async UniTaskVoid Start()
                {
                    if (at == VerifyAt.Candidate)
                    {
                        outcome = await preparer.PrepareAsync(check, null, CancellationToken.None);
                    }
                    else
                    {
                        boot = await process.SelectAsync(CancellationToken.None);
                    }
                    Assert.That(PlayerLoopHelper.IsMainThread, Is.True, "校验完回到主线程");
                    done = true;
                }
                Start().Forget();
                for (int frame = 0; frame < 5; frame++)
                {
                    yield return null;
                }
                Assert.That(done, Is.False, "没校验完，主线程照常走");
                Assert.That(process.Boot, Is.Null, "没校验完不启动");
                Assert.That(m_fx.Store.Load().Trial, Is.Null);
                gate.Set();
                for (int frame = 0; frame < 2000 && !done; frame++)
                {
                    yield return null;
                }
                Assert.That(done, Is.True);
                Assert.That(threads, Has.None.EqualTo(Thread.CurrentThread.ManagedThreadId).And.Not.Empty);
                if (at == VerifyAt.Candidate)
                {
                    Assert.That(outcome.Kind, Is.EqualTo(PatchOutcomeKind.Ready), outcome.Detail);
                }
                else
                {
                    Assert.That(boot.Release, Is.EqualTo(at == VerifyAt.Trial ? "r2" : "r1"));
                }
            }
        }

        [Test]
        public void LowStorageWarnsBeforeUnpacking()
        {
            const long MB = 1048576;
            var builtin = new PatchBoot { Release = PatchProtocol.BUILTIN };
            long free = 100 * MB;
            var wait = InitPackageProcedure.ConfirmStorage(builtin, () => free, 120).Preserve();
            Assert.That(wait.Status, Is.EqualTo(UniTaskStatus.Pending), "没选之前不往下走");
            Assert.That(DialogText(), Is.EqualTo("手机空间不足，可能进不了游戏\n请留出至少 120 MB"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "重试", "继续" }));
            ClickConfirm();
            Assert.That(wait.Status, Is.EqualTo(UniTaskStatus.Pending), "重试时还不够，继续提示");
            Assert.That(DialogText(), Does.Contain("手机空间不足"));
            free = 120 * MB;
            ClickConfirm();
            Assert.That(wait.Status, Is.EqualTo(UniTaskStatus.Succeeded), "清理后重试通过");
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null);

            free = 0;
            wait = InitPackageProcedure.ConfirmStorage(builtin, () => free, 120).Preserve();
            Click(LauncherMgr.GetActiveUI<LoadTipsUI>(), "m_btnCancel");
            Assert.That(wait.Status, Is.EqualTo(UniTaskStatus.Succeeded), "也可以直接继续");

            wait = InitPackageProcedure.ConfirmStorage(new PatchBoot { Release = "r2", PackageRoot = "r2" }, () => free, 120).Preserve();
            Assert.That(wait.Status, Is.EqualTo(UniTaskStatus.Succeeded), "补丁版本不解包，不提示");
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null);
        }

        [UnityTest]
        public IEnumerator OverwriteInstallClearsTheUnpackCacheOnce([Values(true, false)] bool builtin)
        {
            string bootRoot = builtin ? null : m_fx.Store.Releases.Dir("r1");
            string root = Path.Combine(Path.GetDirectoryName(m_fx.PatchesRoot), "unpack");
            // 第一轮是换了安装包后的首次启动，第二轮是之后的启动。
            for (int start = 0; start < 2; start++)
            {
                using (var cache = new UnpackCacheProbe(PatchFileSystem.CreateBootParameters(new FileOffsetDecryption(), bootRoot), root, builtin))
                {
                    if (start == 0)
                    {
                        cache.WriteFootPrint("旧安装包");
                    }
                    cache.Write("aa01", "content", "content");
                    cache.StartInitialize();
                    for (int frame = 0; frame < 600 && !cache.IsDone; frame++)
                    {
                        cache.Update();
                        yield return null;
                    }
                    Assert.That(cache.Succeeded, Is.True, cache.Error);
                    Assert.That(cache.Contains("aa01"), Is.EqualTo(start == 1), start == 0 ? "旧条目清掉" : "之后不再清");
                }
            }
        }

        [Test]
        public void StateThatStaysUnreadableIsKeptAsideAndUpdatesGoOn()
        {
            InstallWithQuarantine();
            string original = File.ReadAllText(StatePath);
            m_fx.Publish("r2", "b");
            // 一直读不出，但能改名（坏块）：和内容解析不了一样处理，设备不会从此收不了更新。
            using (new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.Delete))
            {
                Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).IsBuiltin, Is.True, "没有版本记录，用内置版本启动");
                Assert.That(m_fx.Store.Load().HighestGeneration, Is.EqualTo(3), "最高代次另存着，不归零");

                m_fx.SetEntry(2, "r2");
                var old = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
                Assert.That(old.Kind, Is.EqualTo(PatchCheckKind.Failed));
                Assert.That(old.Detail, Does.Contain("旧代次重放"));

                m_fx.SetEntry(4, "r2");
                var preparer = m_fx.NewPreparer();
                var check = Run(preparer.CheckAsync(CancellationToken.None));
                Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), $"之后照常收更新：{check.Detail}");
                Prepare(preparer, check);
                Assert.That(SelectTrial("r2").Commit(), Is.True);
                Assert.That(Run(NewProcess().SelectAsync(CancellationToken.None)).Release, Is.EqualTo("r2"));
            }
            Assert.That(File.ReadAllText(StatePath + PatchStore.CORRUPT_SUFFIX), Is.EqualTo(original), "读不出的文件原样保留");
        }

        private string StatePath => Path.Combine(m_fx.Store.Root, "state.json");

        /// <summary>r1 当前可用，r9 已隔离，最高代次 3。</summary>
        private void InstallWithQuarantine()
        {
            m_fx.Install("r1", active: true);
            var state = m_fx.Store.Load();
            state.Quarantined.Add("r9");
            state.HighestGeneration = 3;
            m_fx.Store.Save(state);
        }

        private void AssertStateKept()
        {
            var state = m_fx.Store.Load();
            Assert.That(state.Active?.Release, Is.EqualTo("r1"));
            Assert.That(state.Quarantined, Is.EqualTo(new[] { "r9" }));
            Assert.That(File.Exists(StatePath + PatchStore.CORRUPT_SUFFIX), Is.False);
        }

        [Test]
        public void RecoveredNoticeIsShownOnlyOncePerProcess()
        {
            StartTrial();
            var process = NewProcess();
            var boot = Run(process.SelectAsync(CancellationToken.None));
            Assert.That(boot.Recovered, Is.EqualTo("r2"));
            double now = 0;
            UniTask Frame()
            {
                now += 0.25;
                return UniTask.CompletedTask;
            }
            UniTask<InitializationOperation> Init() => UniTask.FromResult<InitializationOperation>(null);

            Run(InitPackageProcedure.InitUnderRecoveredNotice(boot.TakeRecoveredNotice(), Init, () => now, Frame));
            Assert.That(NoticeText(), Does.Contain("已换回原来的版本"));

            // 初始化失败后重试：不再显示，也不再等。
            now = 0;
            LauncherMgr.ShowUI<LoadUpdateUI>(UpdateUIDefine.Instance.Preparing_Tips.Text);
            Run(InitPackageProcedure.InitUnderRecoveredNotice(Run(process.SelectAsync(CancellationToken.None)).TakeRecoveredNotice(), Init, () => now, Frame));
            Assert.That(NoticeText(), Is.EqualTo(UpdateUIDefine.Instance.Preparing_Tips.Text));
            Assert.That(now, Is.EqualTo(0));
        }

        [Test]
        public void FallingBackToTheSecondSourceLogsStageFileAndReasonWithoutTheAddress()
        {
            m_fx.Publish("r2", "b");
            m_fx.SetEntry(1, "r2");
            string entry = PatchProtocol.EntryKey(PatchFixture.CHANNEL);
            m_fx.Transport.Objects[$"{PatchFixture.FALLBACK}/{entry}"] = m_fx.EntryBytes;
            m_fx.Transport.Objects.Remove(m_fx.Url(entry));

            var logs = new List<string>();
            void Capture(string message, string stackTrace, LogType type) => logs.Add(message);
            Application.logMessageReceived += Capture;
            try
            {
                var check = Run(m_fx.NewPreparer().CheckAsync(CancellationToken.None));
                Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), check.Detail);
            }
            finally
            {
                Application.logMessageReceived -= Capture;
            }
            var fallback = logs.Where(line => line.Contains("备用地址")).ToArray();
            Assert.That(fallback, Has.Length.EqualTo(1), "只有入口回落；清单走主地址，不打");
            Assert.That(fallback[0], Does.Contain(nameof(PatchStage.Entry)).And.Contain(Path.GetFileName(entry)).And.Contain("NotFound HTTP 404"));
            Assert.That(fallback[0], Does.Not.Contain("://").And.Not.Contain("patch.test"));
        }

        [Test]
        public void OnlyALocalPatchVersionTurnsALoadFailureIntoABootFailure()
        {
            Assert.That(BootGuard.TryFailPatch(null, PatchStage.Verify, "受控"), Is.False, "不走整版补丁");
            Assert.That(BootGuard.TryFailPatch(new PatchBoot { Release = PatchProtocol.BUILTIN }, PatchStage.Verify, "受控"), Is.False);
            Assert.That(LauncherMgr.GetActiveUI<LoadTipsUI>(), Is.Null, "内置版本由调用方提示重试");

            LogAssert.Expect(LogType.Error, new Regex("启动失败 P-06 Preload.*受控"));
            Assert.That(BootGuard.TryFailPatch(new PatchBoot { Release = "r2", PackageRoot = m_fx.Store.Releases.Dir("r2") }, PatchStage.Preload, "受控"), Is.True);
            Assert.That(DialogText(), Is.EqualTo("游戏没能启动\n重新打开会自动换回可用的版本\n\nP-06"));
        }

        /// <summary>热更入口抛异常：记下异常后仍要弹出启动失败，不停在载入画面。</summary>
        [Test]
        public void AnExceptionWhileEnteringTheGameShowsTheBootFailure()
        {
            LogAssert.Expect(LogType.Error, new Regex("InvalidOperationException.*受控入口异常"));
            LogAssert.Expect(LogType.Error, new Regex("启动失败 G-06 Startup.*受控入口异常"));
            new LoadAssemblyProcedure().EnterGame(((Action<object[]>)ThrowingEntrance).Method);
            Assert.That(DialogText(), Is.EqualTo("游戏没能启动，请重新打开再试\n\nG-06"));
        }

        private static void ThrowingEntrance(object[] objects) => throw new InvalidOperationException("受控入口异常");

        [TestCase(true, "游戏没能启动，请重新打开再试")]
        [TestCase(false, "The game couldn't start.\nPlease reopen it and try again.")]
        public void BuiltinBootFailureDoesNotPromiseAnotherVersion(bool chinese, string tips)
        {
            UpdateUIDefine.Instance.UseChinese = chinese;
            foreach (var boot in new[] { null, new PatchBoot { Release = PatchProtocol.BUILTIN } })
            {
                LogAssert.Expect(LogType.Error, new Regex("启动失败 C-06 Config.*受控"));
                BootGuard.Fail(boot, PatchStage.Config, "受控");
                Assert.That(DialogText(), Is.EqualTo($"{tips}\n\nC-06"));
                Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EqualTo(new[] { chinese ? "退出" : "Quit" }));
            }
        }

        public enum UpdateFault
        {
            Offline,
            NotFound,
            BrokenFile,
            NoSpace,
            NotSaved,
            ManifestOffline,
            BrokenManifest,
        }

        private static IEnumerable<TestCaseData> UpdateFaults()
        {
            const string OFFLINE_CN = "网络断开，下载没有完成\n已下载的部分会保留";
            const string OFFLINE_EN = "Connection lost before the download finished\nDownloaded files are kept";
            const string BROKEN_CN = "下载的文件不完整，请重试";
            const string BROKEN_EN = "Some files didn't download correctly.\nPlease try again.";
            yield return new TestCaseData(UpdateFault.Offline, OFFLINE_CN, OFFLINE_EN, "D-01");
            yield return new TestCaseData(UpdateFault.NotFound, BROKEN_CN, BROKEN_EN, "D-02");
            yield return new TestCaseData(UpdateFault.BrokenFile, BROKEN_CN, BROKEN_EN, "V-03");
            yield return new TestCaseData(UpdateFault.NoSpace, "手机空间不足，还需要 1 MB\n清理后再试", "Not enough storage. 1 MB more is needed.\nFree up space and try again.", "S-04");
            yield return new TestCaseData(UpdateFault.NotSaved, "更新文件没能保存，请检查手机空间后重试", "Couldn't save the update.\nCheck your storage and try again.", "W-05");
            yield return new TestCaseData(UpdateFault.ManifestOffline, OFFLINE_CN, OFFLINE_EN, "M-01");
            yield return new TestCaseData(UpdateFault.BrokenManifest, BROKEN_CN, BROKEN_EN, "M-03");
        }

        [TestCaseSource(nameof(UpdateFaults))]
        public void FailureTextsHideInternalDetails(UpdateFault fault, string chinese, string english, string code)
        {
            foreach (bool useChinese in new[] { true, false })
            {
                UpdateUIDefine.Instance.UseChinese = useChinese;
                var logs = new List<string>();
                void Capture(string message, string stackTrace, LogType type) => logs.Add(message);
                Application.logMessageReceived += Capture;
                string detail;
                try
                {
                    detail = FailUpdate(fault);
                }
                finally
                {
                    Application.logMessageReceived -= Capture;
                }
                // 整句相等：没有异常文字、地址和文件名
                Assert.That(DialogText(), Is.EqualTo($"{(useChinese ? chinese : english)}\n\n{code}"));
                Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()),
                    Is.EquivalentTo(useChinese ? new[] { "重试", "先进游戏" } : new[] { "Retry", "Play now" }));
                Assert.That(detail, Is.Not.Empty);
                Assert.That(logs.Any(line => line.Contains(code) && line.Contains(detail)), Is.True, "同一行日志里有编号和详情");
                LauncherMgr.CloseUI<LoadTipsUI>();
                m_fx.Dispose();
                m_fx = new PatchFixture();
            }
        }

        /// <summary>按故障跑真实的检查或下载流程，直到弹出失败框；返回失败详情。</summary>
        private string FailUpdate(UpdateFault fault)
        {
            var preparer = NewCandidate(out var check);
            string manifest = m_fx.FileUrl("r2", PatchProtocol.MANIFEST_FILE);
            switch (fault)
            {
                case UpdateFault.ManifestOffline:
                case UpdateFault.BrokenManifest:
                    if (fault == UpdateFault.BrokenManifest)
                    {
                        m_fx.Transport.Objects[manifest] = System.Text.Encoding.UTF8.GetBytes("{");
                    }
                    else
                    {
                        // 两个地址都要失败
                        foreach (string url in new[] { manifest, manifest.Replace(PatchFixture.MAIN, PatchFixture.FALLBACK) })
                        {
                            m_fx.Transport.Defer(url).TrySetResult(PatchResponse.Fail(PatchNetError.Offline, "Cannot resolve destination host"));
                        }
                    }
                    var failed = Run(preparer.CheckAsync(CancellationToken.None));
                    Handle(new RecordingFsm(), failed);
                    return failed.Detail;
                case UpdateFault.Offline:
                    m_fx.Transport.FailAfter = 1;
                    break;
                case UpdateFault.NotFound:
                    m_fx.Transport.Objects.Remove(m_fx.FileUrl("r2", "ui.bundle"));
                    break;
                case UpdateFault.BrokenFile:
                    m_fx.Transport.Objects[m_fx.FileUrl("r2", "ui.bundle")] = new byte[] { 1 };
                    break;
                case UpdateFault.NoSpace:
                    m_fx.Disk.Available = 100;
                    break;
            }
            using (fault == UpdateFault.NotSaved ? LockState() : null)
            {
                return Run(DownloadThenShowFailure(preparer, check, () => UniTask.CompletedTask)).Detail;
            }
        }

        [Test]
        public void BootFailureTextsHideInternalDetails()
        {
            const string DETAIL = "http://main.patch.test/gamelogic.dll NullReferenceException";
            var patch = new PatchBoot { Release = "r2", PackageRoot = m_fx.Store.Releases.Dir("r2") };
            var codes = new HashSet<string>();
            foreach (PatchStage stage in Enum.GetValues(typeof(PatchStage)))
            {
                string code = ProcedureBase.FailureCode(stage, PatchReason.Load);
                Assert.That(code, Does.Match("^[A-Z]-06$"));
                Assert.That(codes.Add(code), Is.True, $"每个阶段的字母不同：{stage}");
                LogAssert.Expect(LogType.Error, new Regex($"{code} {stage}.*{Regex.Escape(DETAIL)}"));
                BootGuard.TryFailPatch(patch, stage, DETAIL);
                Assert.That(DialogText(), Is.EqualTo($"游戏没能启动\n重新打开会自动换回可用的版本\n\n{code}"));
                Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EqualTo(new[] { "退出" }));
            }

            // 内置版本的资源没载入：可以重试。
            bool retried = false;
            LogAssert.Expect(LogType.Error, new Regex($"V-06.*{Regex.Escape(DETAIL)}"));
            ProcedureBase.ShowLoadFailure(null, DETAIL, () => retried = true);
            Assert.That(DialogText(), Is.EqualTo("游戏资源没能载入，请重试\n\nV-06"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "重试", "退出" }));
            ClickConfirm();
            Assert.That(retried, Is.True);

            UpdateUIDefine.Instance.UseChinese = false;
            LogAssert.Expect(LogType.Error, new Regex("V-06"));
            ProcedureBase.ShowLoadFailure(null, DETAIL, () => { });
            Assert.That(DialogText(), Is.EqualTo("Couldn't load game files. Please try again.\n\nV-06"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EquivalentTo(new[] { "Retry", "Quit" }));
            LogAssert.Expect(LogType.Error, new Regex("L-06"));
            BootGuard.TryFailPatch(patch, PatchStage.Assembly, DETAIL);
            Assert.That(DialogText(), Is.EqualTo("The game couldn't start\nReopen it to use a working version\n\nL-06"));
            Assert.That(ButtonTexts(LauncherMgr.GetActiveUI<LoadTipsUI>()), Is.EqualTo(new[] { "Quit" }));
        }

        [TestCase(LocalAreaType.CN, SystemLanguage.English, true)]
        [TestCase(LocalAreaType.GAT, SystemLanguage.English, true)]
        [TestCase(LocalAreaType.EN, SystemLanguage.ChineseSimplified, false)]
        [TestCase(LocalAreaType.JP, SystemLanguage.ChineseSimplified, false)]
        [TestCase(null, SystemLanguage.ChineseSimplified, true)]
        [TestCase(null, SystemLanguage.ChineseTraditional, true)]
        [TestCase(null, SystemLanguage.Chinese, true)]
        [TestCase(null, SystemLanguage.English, false)]
        [TestCase(null, SystemLanguage.French, false)]
        public void StartupTextFollowsTheGameLanguage(LocalAreaType? saved, SystemLanguage system, bool chinese)
        {
            // 与 GameStart.InitLanguageSettings 读写同一个键；本机原来的值用完还原。
            const string KEY = Constant.Settings.LANGUAGE;
            int? original = PlayerPrefs.HasKey(KEY) ? PlayerPrefs.GetInt(KEY) : (int?)null;
            try
            {
                SaveLanguage(KEY, (int?)saved);
                UpdateUIDefine.Instance.InitLanguage(system);
                Assert.That(UpdateUIDefine.Instance.Preparing_Tips.Text, Is.EqualTo(chinese ? "正在准备…" : "Getting ready…"));
            }
            finally
            {
                SaveLanguage(KEY, original);
            }
        }

        private static void SaveLanguage(string key, int? value)
        {
            if (value == null)
            {
                Utility.PlayerPrefsUtil.DeleteKey(key);
            }
            else
            {
                Utility.PlayerPrefsUtil.SetInt(key, value.Value);
            }
        }

        /// <summary>跑真实的下载流程：下载在下一帧开始，失败后弹框。</summary>
        private static UniTask<PatchOutcome> DownloadThenShowFailure(PatchPreparer preparer, PatchCheck check, Func<UniTask> nextFrame)
        {
            var procedure = new DownloadFileProcedure();
            procedure.OnCreate(new RecordingFsm());
            return procedure.Download(preparer, check, nextFrame, CancellationToken.None);
        }

        private static void AssertWriteFailure(bool failed, PatchStage stage, PatchReason reason, string detail)
        {
            Assert.That(failed, Is.True);
            Assert.That(stage, Is.EqualTo(PatchStage.Write));
            Assert.That(reason, Is.EqualTo(PatchReason.Write));
            Assert.That(detail, Does.Contain("IOException"));
        }

        /// <summary>r1 可用，r2 已下载并开始试用，还没提交；返回试用的进程，丢下它就是崩溃。</summary>
        private PatchLaunch StartTrial()
        {
            Prepare(NewCandidate(out var check), check);
            return SelectTrial("r2");
        }

        private PatchLaunch StartTrialOf(string release, string running)
        {
            var preparer = m_fx.NewPreparer(running);
            Prepare(preparer, Run(preparer.CheckAsync(CancellationToken.None)));
            return SelectTrial(release);
        }

        private PatchLaunch SelectTrial(string release)
        {
            var process = NewProcess();
            var boot = Run(process.SelectAsync(CancellationToken.None));
            Assert.That(boot.IsTrial, Is.True, boot.Reason);
            Assert.That(boot.Release, Is.EqualTo(release));
            return process;
        }

        private void AssertBootsCommitted()
        {
            var boot = Run(NewProcess().SelectAsync(CancellationToken.None));
            Assert.That(boot.Release, Is.EqualTo("r2"), boot.Reason);
            Assert.That(boot.IsTrial, Is.False);
            Assert.That(boot.Recovered, Is.Null, "不当成试用未完成");
        }

        private void AssertQuarantined()
        {
            var state = m_fx.Store.Load();
            Assert.That(state.Quarantined, Does.Contain("r2"));
            Assert.That(state.Trial, Is.Null);
            Assert.That(state.Pending, Is.Null);
            Assert.That(state.Active.Release, Is.EqualTo("r1"));
        }

        private static void ExpectBootRecordNotSaved() => LogAssert.Expect(LogType.Warning, new Regex("补丁启动记录没有写入.*IOException"));

        /// <summary>占住状态文件的临时文件：之后每次保存状态都抛 IOException。</summary>
        private FileStream LockState() =>
            new FileStream(Path.Combine(m_fx.Store.Root, "state.json" + PatchStore.PART_SUFFIX), FileMode.Create, FileAccess.Write, FileShare.None);

        /// <summary>本机 r1 可用，入口指向 r2，已读到需要下载。</summary>
        private PatchPreparer NewCandidate(out PatchCheck check, byte[] uiBundle = null)
        {
            m_fx.Install("r1", active: true);
            m_fx.Publish("r2", "b", uiBundle: uiBundle);
            m_fx.SetEntry(1, "r2");
            var preparer = m_fx.NewPreparer("r1");
            check = Run(preparer.CheckAsync(CancellationToken.None));
            Assert.That(check.Kind, Is.EqualTo(PatchCheckKind.Download), check.Detail);
            return preparer;
        }

        private static void Prepare(PatchPreparer preparer, PatchCheck check) =>
            Assert.That(Run(preparer.PrepareAsync(check, null, CancellationToken.None)).Kind, Is.EqualTo(PatchOutcomeKind.Ready));

        private PatchLaunch NewProcess() => new PatchLaunch(new PatchStore(m_fx.Store.Root, m_fx.Store.Scope), m_fx.NewPreparer());

        private static BundleLoadProbe Load(PatchBoot boot) =>
            new BundleLoadProbe(PatchFileSystem.CreateBootParameters(new FileOffsetDecryption(), boot.PackageRoot), "ui.bundle");

        private static IEnumerator WaitDone(BundleLoadProbe load)
        {
            for (int frame = 0; frame < 600 && !load.IsDone; frame++)
            {
                load.Update();
                yield return null;
            }
        }

        /// <summary>真实资源包按正式出包的偏移加密处理。</summary>
        private static byte[] EncryptedBundle()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dgame-patch-bundle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var build = new AssetBundleBuild { assetBundleName = "ui.bundle", assetNames = new[] { "Assets/Resources/Config/UpdateUIDefine.json" } };
                BuildPipeline.BuildAssetBundles(dir, new[] { build }, BuildAssetBundleOptions.UncompressedAssetBundle, EditorUserBuildSettings.activeBuildTarget);
                return new FileOffsetEncryption().Encrypt(new EncryptFileInfo { FileLoadPath = Path.Combine(dir, "ui.bundle") }).EncryptedData;
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        private static void ClickConfirm() => Click(LauncherMgr.GetActiveUI<LoadTipsUI>(), "m_btnConfirm");

        private static void ClickPlayNow() => Click(LauncherMgr.GetActiveUI<LoadUpdateUI>(), "m_btnPlayNow");

        private static void Click(UIBase ui, string name) => ButtonsOf(ui).Single(button => button.name == name).onClick.Invoke();

        /// <summary>界面上看得见的按钮。</summary>
        private static Button[] ButtonsOf(UIBase ui) => ui.gameObject.GetComponentsInChildren<Button>();

        /// <summary>对话框正文；最后一行编号的字号和颜色标签换成空行，用例只比文字。</summary>
        private static string DialogText() =>
            Regex.Replace(TextOf(LauncherMgr.GetActiveUI<LoadTipsUI>(), "m_textDesc"), "\n<size=20><color=#A39FC9>(.*)</color></size>$", "\n\n$1");

        private static string NoticeText() => TextOf(LauncherMgr.GetActiveUI<LoadUpdateUI>(), "m_textUpdateDesc");

        private static string TextOf(UIBase ui, string name)
        {
            Assert.That(ui, Is.Not.Null, "界面还开着");
            return ui.gameObject.GetComponentsInChildren<Text>().Single(text => text.name == name).text;
        }

        private static T Run<T>(UniTask<T> task)
        {
            Assert.That(task.Status, Is.Not.EqualTo(UniTaskStatus.Pending), "受控补丁站同步完成");
            return task.GetAwaiter().GetResult();
        }

        /// <summary>只记录切换到哪个流程与流程间传的数据，不真正进入。</summary>
        private sealed class RecordingFsm : IFsm<IProcedureModule>
        {
            public readonly List<Type> Switched = new List<Type>();
            private readonly Dictionary<string, object> m_shareData = new Dictionary<string, object>();

            public string Name => string.Empty;
            public string FullName => string.Empty;
            public IProcedureModule Owner => null;
            public int FsmStateCount => 0;
            public bool IsRunning => true;
            public bool IsDestroyed => false;
            public IFsmState<IProcedureModule> CurrentState => null;
            public float CurrentStateTime => 0f;

            public void SwitchState<TState>() where TState : IFsmState<IProcedureModule> => Switched.Add(typeof(TState));
            public void SwitchState(Type type) => Switched.Add(type);

            public void Start<TState>() where TState : IFsmState<IProcedureModule> { }
            public void Start(Type stateType) { }
            public bool ContainsFsmState<TState>() where TState : IFsmState<IProcedureModule> => false;
            public bool ContainsFsmState(Type type) => false;
            public IFsmState<IProcedureModule> GetState<TState>() where TState : IFsmState<IProcedureModule> => null;
            public IFsmState<IProcedureModule> GetState(Type type) => null;
            public IFsmState<IProcedureModule>[] GetAllStates() => Array.Empty<IFsmState<IProcedureModule>>();
            public void GetAllStates(List<IFsmState<IProcedureModule>> states) { }
            public void AddAnimationClip(params AnimationWrapper[] animations) { }
            public void AddAnimationClip(List<AnimationWrapper> animations) { }
            public void AddAnimationClip(AnimationWrapper animation) { }
            public void PlayAnimation(string animationName, float fadeDuration = 0.25f) { }
            public bool ContainsShareData(string name) => false;
            public TData GetShareData<TData>(string name) => (TData)m_shareData[name];
            public bool TryGetShareData<TData>(string name, out TData data)
            {
                bool found = m_shareData.TryGetValue(name, out var value);
                data = found ? (TData)value : default;
                return found;
            }
            public void AddShareData<TData>(string name, TData data) => m_shareData[name] = data;
            public void UpdateShareData<TData>(string name, TData data) { }
            public bool RemoveShareData(string name) => m_shareData.Remove(name);
            public void ClearShareData() { }
        }
    }
}
