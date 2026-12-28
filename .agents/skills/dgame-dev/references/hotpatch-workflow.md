# 热更资源包工作流

> **适用场景**：YooAsset 包版本、下载器、缓存清理、UpdateSettings、ResourceModuleDriver | **关联文档**：[resource-api.md](resource-api.md)

## 设置来源

| 文件 | 职责 |
|------|------|
| `DGame/Runtime/Module/Settings/UpdateSettings.cs` | 热更开关、包名、版本模式、服务器地址、DLL 列表 |
| `DGame/Runtime/Module/ResourceModule/ResourceModuleDriver.cs` | 运行模式、包名、下载参数、资源清理 |
| `DGame/Editor/ReleaseTools/ReleaseTools.cs` | AssetBundle 构建、整包构建菜单 |

ReleaseTools 菜单入口：

| 菜单 | 行为 |
|------|------|
| `DGame Tools/Build/一键打包AB` | 当前平台构建 AssetBundle，快捷键 `F8` |
| `DGame Tools/Build/AutoBuildWindow` | 构建 Windows AB 和整包 |
| `DGame Tools/Build/AutoBuildAndroid` | 构建 Android AB 和 APK |
| `DGame Tools/Build/AutoBuildIOS` | 构建 iOS AB 和 XCode 工程 |

## 版本模式

`PackageVersionMode`：

- `AutoTimestamp`：版本格式 `yyyy-MM-dd-分钟段`。整版补丁要求此模式，使请求根 `<地址>/<projectName>/Android` 不随版本变化；发布号由 `-PackageVersion` 显式给出，不用时间段格式（Preview 阻止）。
- `Manual`：使用 `m_manualBuildVersion`。

远端地址由 `GetResDownloadPath()` 和 `GetFallbackResDownloadPath()` 生成。

## 运行模式

`ResourceModuleDriver.PlayMode`：

- 编辑器内读取 `EditorPrefs["EditorPlayMode"]`。
- 非编辑器如果配置为 `EditorSimulateMode`，会改成 `OfflinePlayMode`。

## 下载器

```csharp
var downloader = GameModule.ResourceModule.CreateResourceDownloader(packageName);
GameModule.ResourceModule.Downloader = downloader;
```

下载参数与常用成员：

- `DownloadingMaxNum`
- `FailedTryAgainNum`
- `UpdatableWhilePlaying`
- `GameModule.ResourceModule.GetPackageVersion(customPackageName)`：读取本地资源包版本
- `downloader.TotalDownloadBytes`：待下载总字节
- `downloader.DownloadUpdateCallback`：下载进度回调（DGame 实际成员，非 `OnDownloadProgressCallback`）

## 端到端下载示例

资源更新链路按版本、清单、下载器、下载、清缓存顺序执行。多包时每一步都传同一个 `packageName`，不要只在最终加载资源时传包名：

```csharp
string packageName = "DLC_Chapter2";

var versionOp = GameModule.ResourceModule.RequestPackageVersionAsync(
    appendTimeTicks: false,
    timeout: 60,
    customPackageName: packageName);
await versionOp;
if (versionOp.Status != EOperationStatus.Succeed)
{
    return;
}

var manifestOp = GameModule.ResourceModule.UpdatePackageManifestAsync(
    versionOp.PackageVersion,
    timeout: 60,
    customPackageName: packageName);
await manifestOp;
if (manifestOp.Status != EOperationStatus.Succeed)
{
    return;
}

var downloader = GameModule.ResourceModule.CreateResourceDownloader(packageName);
GameModule.ResourceModule.Downloader = downloader;
if (downloader.TotalDownloadCount > 0)
{
    downloader.BeginDownload();
    await downloader;
    if (downloader.Status != EOperationStatus.Succeed)
    {
        return;
    }
}

var clearOp = GameModule.ResourceModule.ClearCacheFilesAsync(
    EFileClearMode.ClearUnusedBundleFiles,
    packageName);
await clearOp;
```

DGame AOT 启动链按后缀式命名（`XxxProcedure`）有序驱动，排障时按此顺序串起来看：

```
LaunchProcedure → SplashProcedure → InitPackageProcedure → InitResourceProcedure
→ CreateDownloaderProcedure → DownloadFileProcedure → DownloadOverProcedure
→ PreloadProcedure → LoadAssemblyProcedure → StartGameProcedure
```

上面的 YooAsset 远端清单与下载器示例只适用于 WebGL（WebPlayMode）；Host 模式的启动链已改为整版补丁（#297），`ResourceModule.InitPackage` 对任何包（含附加包）都只挂本地文件系统，不请求远端清单：

| 流程 | Host 模式行为 |
|---|---|
| `InitPackageProcedure` | `PatchRuntime.SelectBootAsync` 锁定本进程唯一版本（`PatchLaunch`，#298）：上次没走完的试用先隔离；有待试候选就在线复核签名入口（仍指向它、代次不回退、未撤回未隔离）并完整校验，通过才写试用标记试用它；否则用已校验的当前可用、上个可用或内置基线。设 `IResourceModule.BootPackageRoot`；`ResourceModule.InitPackage` 经 `PatchFileSystem.CreateBootParameters` 只挂本地文件系统：版本目录里的加密包直接加载，不走 YooAsset 解包缓存，因此补丁目录只支持 AssetBundle 类型的包（`EBuildBundleType.RawBundle` 在 Android 上会加载失败，已冻结的底包收不了这种补丁）；内置基线走解包缓存，初始化时按 CRC 校验（#451），换了安装包后首次启动清空一次。用内置版本且剩余空间低于 `m_patchBootMinMegabytes` 时先提示，可重试或继续。上次试用被退回时，退回提示与初始化同时进行，至少停 `ProcedureBase.NOTICE_SECONDS` |
| `InitResourceProcedure` | 只读本地清单，不再读写 `GAME_VERSION`；补丁版本的清单读不出按启动失败处理 |
| `CreateDownloaderProcedure` | 本次是试用（`Boot.IsTrial`）时不查入口，直接进预载：试用前刚在线复核过。否则 `PatchPreparer.CheckAsync` 读签名入口（`<请求根>/<渠道>/entry.json`）与清单。入口每个地址限 `m_patchEntryTimeoutSeconds` 秒，清单和文件只有无进展超时；主备相同时入口、清单、文件都只读一次；试用前复核读到的入口（或读失败的原因）留给随后这次检查用一次，之后的检查重新读；读不到或不可信（`PatchStage.Entry`）提示停 `NOTICE_SECONDS` 后自动用本机版本继续，但不是本次启动的第一次检查（点了重试，或下载中途要重新检查）又连不上时，弹“网络断开”框（`E-01`）由玩家选；清单要求更高的安装包（`PatchStage.Host`，版本按数字比较）提示装新包、点一下继续，本机安装包更高（`PatchReason.OlderHost`）按无需更新继续，两种都不下载；应用标识不符等其余失败可重试或继续使用本机版本；候选已就绪转 `DownloadOverProcedure`；提示只写要下载的大小（`PatchCheck.DownloadBytes`，别的版本目录和安装包里同名的不算），不到 `m_patchPromptMegabytes`，或失败后重试而入口指向的版本没变时，不弹确认框，直接进下一步。`CheckAsync`、`PrepareAsync`、`ConfirmTrialAsync` 除取消外不向外抛异常，IO 出错按“写入”失败返回；改用备用地址时打一行警告日志 |
| `DownloadFileProcedure` | 下一帧才开始（`PrepareAsync` 可能同步返回，不在 `OnEnter` 里再切流程）；`PrepareAsync` 把候选放进 `<persistentDataPath>/DGamePatch/<环境>/<渠道>/releases/<发布号>/`：先从别的版本目录、再从安装包（`BuiltinPatchFiles`，读 YooAsset 内置目录清单和 StreamingAssets）复制摘要相符的文件，其余同时下载 `m_patchParallelDownloads` 个，进度按收到的字节走；资源包版本文件总要下载。复制完发现要下的比估算多出 `m_patchPromptMegabytes` 以上，就不下载，回 `CreateDownloaderProcedure` 带着新大小再问；复制不了的文件记在本进程，之后按要下载算。逐个校验后才放到正式文件名，全部通过才登记待试。点“先进游戏”离开本流程即取消，已校验的文件留给下次；一个文件失败就停下其余的，只报最先的失败 |
| `DownloadOverProcedure` | 提示下次启动生效，停够 `NOTICE_SECONDS` 自动继续 |
| `PreloadProcedure` → `LoadAssemblyProcedure` → `GameStart` | 补丁版本的预载失败、AOT 元数据缺失或报错、热更 DLL 缺失或装载异常、入口缺失或抛异常、本地规则装配失败（在打开登录页之前，按 Config 报，不开登录页）、登录页打不开（按 Startup 报），都经 `BootGuard.Fail` 隔离本次版本并提示重开，本进程不再换装另一套；资源初始化、清单与预载失败先问 `BootGuard.TryFailPatch`，内置版本返回 false，由各流程自己重试或跳过；`MergeBoardTables.Rules` 装配通过且登录页可用后 `BootGuard.Commit` 才把试用版本原子转为当前可用，并在登录页铺满后关掉启动画面（`LauncherMgr.HideUnderLogin`），随后 `PatchLaunch.CleanUpAsync` 在后台删旧目录：本渠道留下入口目标、待试、试用、当前可用、上个可用与本次运行的版本，`DGamePatch` 下其他渠道和环境的目录全删；单个删不掉只写日志 |

版本目录的校验、复用和删除在 `PatchReleaseFiles`（`PatchStore.Releases`），都经 `PatchStore.Background` 在线程池里做（#725）。放进去的活不读写补丁状态、不调 Unity API；`DLogger` 也不能在后台线程用（共用一个拼接缓冲），日志走 `PatchReleaseFiles.Warn`。

本地状态 `state.json` 只经 `PatchStore` 的迁移方法修改（`RegisterEntry`、`RegisterPending`、`BeginTrialAsync`、`CommitTrial`、`RecoverInterruptedTrial`、`FailBoot`、`RecordFailure`），调用方不自己 Load、改字段、Save（#452）。读不出（含无权限）时先重试几次；仍读不出或内容解析不了，就改名 `state.json.corrupt` 保留并从空记录开始，之后照常收更新；已验真的最高代次连同那一代入口指向的发布号、清单摘要另存 `highest-generation`，不随之丢失。入口代次与已记目标相同而内容不同按入口异常拒绝；目标、撤回名单和代次都没变时不写盘。当前可用版本的文件坏了而退回别的版本时，入口仍指向它就重新作候选，只补坏文件，再走待试、试用、提交。存储写满时启动不中断：恢复中断的试用与提交写不进去就先留在内存，之后任一次写入成功时带上；提交时把 `trial` 改名 `trial.committed`（不占新空间），下次启动凭它补上提交，没有它的试用照旧隔离。玩家在新版本首次启动、进登录页之前关掉应用，也算试用未完成：该设备会隔离这个发布号，换新发布号重发才能恢复，同号换代次无效；补坏文件或撤回后重发的同一版本再次试用时，同样适用。

渠道、环境与验签公钥在 `UpdateSettings`（为空时不启用整版补丁），`m_patchTimeoutSeconds` 是无进展超时（连续多少秒没收到新数据），不是总时限；发布端 `Publish-AndroidPatch.ps1` 的 Verify、Status、Switch 直接编译 `PatchProtocol.cs` 判定入口与清单（改它即同时改两端规则），`Tools/BuildTools/Test-AndroidPatch.ps1` 核对两端拒绝理由一致，下载与中断用例见 EditMode `AndroidPatchDownloadTests`，冷启动试用、失败恢复与在线复核见 `AndroidPatchBootTests`，失败框、提示停留、坏加密包与写入出错见 `AndroidPatchFlowTests`。随包启动文本 `Resources/Config/UpdateUIDefine.json` 由 `TextDefine` 默认值经菜单 `DGame Tools/Settings/Save Update UI Define Config` 生成（覆盖写），`AndroidPatchBootStartupTextsShipWithThePackage` 核对两者一致。

启动文本每条有 `CN`、`EN` 两列，取用写 `UpdateUIDefine.Instance.<字段>.Text`。语言在 `InitPackageProcedure` 里选一次：先看游戏保存的 `Settings.Language`（`GameStart.InitLanguageSettings` 写入的 `LocalAreaType` 数值，CN、GAT 用中文），没有就看系统语言，中文以外都用英文。

对话框都经 `LauncherMgr.ShowMessageBox` 弹出：背后没有启动画面就先补上，并藏起进度条，关掉后恢复。失败框只写该怎么做，最后一行是小号浅色的编号（`ProcedureBase.FailureTips` 用富文本写）；编号和详情在同一行日志里。编号是阶段字母加原因，如 `D-01`（`ProcedureBase.FailureCode`）：

| 字母 | 阶段（`PatchStage`） | 字母 | 阶段 |
|---|---|---|---|
| E | Entry 发布入口（重试时连不上才弹框，其余只进日志） | R | Register 登记（只在失败记录里） |
| M | Manifest 版本清单 | I | Interrupted 上次启动中断（只在失败记录里） |
| H | Host 安装包要求 | A | Metadata AOT 元数据 |
| S | Space 存储空间 | L | Assembly 热更程序集 |
| D | Download 下载 | P | Preload 预载资源 |
| V | Verify 文件校验、资源包和清单载入 | C | Config 配置 |
| W | Write 写入 | G | Startup 进入登录页 |

| 原因（`PatchReason`） | 含义 | 更新时的提示 |
|---|---|---|
| 01 Network | 连不上、断网或超时 | 网络断开 |
| 02 Server | 有地址回应了，但没给出文件（404 等） | 文件不完整 |
| 03 Content | 验签、摘要、代次、范围或安装包要求不符 | 文件不完整；`H-03` 为安装包过旧 |
| 04 Space | 空间不足 | 空间不足，写还差多少 |
| 05 Write | 写不进去 | 存不进去 |
| 06 Load | 资源、程序集或配置没载入 | 不是更新失败：装载阶段提示“游戏没能启动”，补丁版本另说重新打开会换回可用的版本，内置版本只说重新打开再试；内置资源包或清单（`V-06`）提示重试 |
| 07 OlderHost | 补丁是给更旧的安装包的 | 不提示，按无需更新继续 |

## 缓存清理

```csharp
GameModule.ResourceModule.ClearCacheFilesAsync(EFileClearMode.ClearUnusedBundleFiles, packageName);
GameModule.ResourceModule.ClearAllBundleFiles(packageName);
```

## 日常开发步骤

```
1. Editor 直接 Play：编辑器模式下热更 DLL 编译进工程，无需打包
2. 模拟热更：HybridCLR → Generate All → Build Dll And CopyTo AssemblyTextAssetPath → ReleaseTools 打资源包
3. Android 真机整版补丁：冻结底包（Build-InviteAndroid.ps1 -PatchEnvironment）→ 补丁 AB（-AssetBundlesOnly）
   → Publish-AndroidPatch.ps1 发布并切换入口 → 启动页下载候选并登记待试 → 下次冷启动试用
```

（代码域边界、程序集划分与 `GameStart.Entrance` 见 [hotfix-workflow.md](hotfix-workflow.md)，本文件只覆盖资源包侧。）

## 常见错误

| 错误 | 正确做法 |
|------|---------|
| 只改 ResourceModuleDriver 的 URL | 优先改 `UpdateSettings` |
| 多包流程只加载时传 packageName | 清单、下载、检查、加载都传 |
| 手动版本为空 | `Manual` 模式必须设置版本 |
| 随意改 `BundleAssets/DLL` 文件名 | 必须匹配 `HotUpdateAssemblies` |
