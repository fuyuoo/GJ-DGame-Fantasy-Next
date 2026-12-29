# DGame Unity CLI 操作规程

从 DGame 仓库根目录执行以下 CLI 示例。已提供对应 MCP 工具时直接调用工具。按任务读取查询、编译与测试、写入、Player、MuMu 设备或安装与 MCP 接入章节。

## MCP 查询

使用客户端已加载的 Unity CLI 工具，调用 `editor_status` 确认 `projectPath` 是当前 DGame/GameUnity，再直接调用 `scene_list_open` 等工具。现有通用 MCP 服务可复用，服务名与是否写有 `--project-path` 不作为工程身份；没有路径信息、目标不唯一或返回其他工程时使用显式绑定本工程的 CLI，或报告 blocked。

已加载工具直接调用。任务需要 CLI 但项目副本缺失时，先按[安装与验收](#安装与验收)准备项目副本；仅安装、接入、版本或连接排障时核对服务使用的可执行文件和配置。域重载、重连或目标变化后重新核对工程路径。

## Editor 身份记录

优先核对 MCP 的 `editor_status.projectPath` 或显式绑定工程的 CLI `status --project-path`。留证据只选 PID、工程绝对路径、版本和状态。排查 Windows 进程时先在本地提取并校验 `-projectPath`，再输出这些字段。禁止输出完整 `CommandLine`、原始进程记录或实例描述文件。

## 直接 CLI

项目副本存在时：

```powershell
$taskCliPath = (Resolve-Path -LiteralPath 'GameUnity/Tools/unity.exe').Path
$taskProjectPath = (Resolve-Path -LiteralPath 'GameUnity').Path
$taskExpectedVersion = (Get-Content -LiteralPath '.agents/scripts/tool-versions.json' -Raw | ConvertFrom-Json).unityCli
& $taskCliPath --version
& $taskCliPath status --project-path $taskProjectPath --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath pipeline list_commands --detail full --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath scene list_open --format json --no-log-proxy
```

实际版本必须等于 `$taskExpectedVersion`；项目副本缺少时按安装流程准备 `GameUnity/Tools/unity.exe`。`status` 核对本工程唯一实例，`command ... pipeline list_commands --detail full` 发现注册能力；后续 Editor 命令继续显式传入工程绝对路径。

复杂参数按当前工具描述传入；MCP 使用结构化输入，CLI 使用终端能可靠传递的 JSON 参数。

命令参数与 Schema 用 `pipeline list_commands --detail full` 读取；目录保留完整的 group/name 身份，禁止仅凭同名 list/get/status 推断命令。JSON 响应可能是原始结果、响应外壳或 NDJSON；不能剥掉测试的 summary/results，业务 error 和 busy 必须分别报告失败与阻塞。

构建预览要求显式给出 `target`、`output-path` 和非空 `scenes`。成功回执须为 `status=dry_run`、`valid=true`，且目标与有序场景列表和请求一致，不得带验证错误。授权后执行前再次预检。

## 编译与测试

MCP 使用对应工具；CLI 复用上面的绝对路径，按阶段执行以下命令，每次检查响应后才继续：

```powershell
& $taskCliPath command --project-path $taskProjectPath test status --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath script recompile --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath script recompile_status --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath test list --mode editor --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath test status --format json --no-log-proxy
& $taskCliPath command --project-path $taskProjectPath test run --mode editor --filter GameLogic --filter-type assembly --timeout 300 --format json --no-log-proxy
```

`script recompile` 和 `test run` 前分别检查 `test status`（MCP 为 `test_status`）。返回 `running` 时只轮询已有测试，不发送新编译或测试，不调用 `test cancel`；已有测试结束后重新核对工程身份和 Editor 状态，再继续自己的验证。无法确定测试状态时报告 blocked。`editor_status=ready` 不表示测试空闲，新 `test run` 会使旧收集器失效。

每个阶段完成后才开始下一阶段。调用方记录总体截止时间：编译、单轮测试或等待已有测试默认各 300 秒，从触发阶段开始（等待已有测试从首次观察到 running 开始）计时；任务明确需要更长时间时提前确定期限。每次查询成功或收到相同状态不重置期限，轮询间隔 1–5 秒。编译需 `completed` / `up_to_date` 且无编译错误；明确失败、取消或错误时立即记录对应结果并停止依赖阶段。编译之后先按[域重载](#域重载)等 Editor 稳定，不重发触发命令。新增内嵌包或在 Editor 外改了 `Packages/` 后，`script_recompile` 带 `focus: true`（CLI `--focus true`），否则会一直返回 `up_to_date`。CLI `script recompile` 只返回 `up_to_date`（无改动）、`compiling`（已触发）或 `failed`（上次编译错误仍在，退出码 6）；`triggered` 只出现在 `script recompile_status` 里（#318 实测）。

启动 PlayMode 或联机夹具前用 `scene_list_open` 核对 `isDirty`，尤其留意临时实例移除后的未命名场景（`path`、`name` 为空字符串，不是 null；`Run-UnityOnline.ps1` 自动核对，有未保存场景时 blocked）。优先独立加载和保存 Prefab。场景有未保存改动时先保护现场，避免保存对话框阻塞测试。关闭对话框后重新核对 Editor、测试和夹具状态。

读配置表单例（`SoundConfigMgr` 等 `*ConfigMgr`）或进 Play 走启动流程时，先 `scene_open` `Assets/Scenes/GameStart/GameStart.unity` 再进 Play：Edit 模式下 `script_eval` 取单例会因 `DontDestroyOnLoad` 抛异常，未命名场景里 `editor_playmode_start` 不走启动流程。

`script_eval` 的编译上下文不引用 `HybridCLR.Editor`、`UnityEditor.Android` 等编辑器扩展程序集，直接写类型名报 CS0234 / CS0103：按程序集限定名反射取类型，如 `Type.GetType("HybridCLR.Installer.InstallerController, HybridCLR.Editor")`（#283、#288 共 5 次）。局部函数之后写 `using var` 编译失败，改普通 `var`。CLI `script eval --file` 的相对路径从 `GameUnity` 起算，仓库根下的脚本传绝对路径。`--result-only script eval --dry-run true` 编译通过返回 `null`，失败为退出码 6 加 JSON 错误。

异步测试使用调用方的总体期限；CLI 请求超时不能当作后台测试已结束。总体期限到期后报告 blocked/结果未知，记录最后状态与耗时，保留现场；不自动取消测试、删除状态文件或换入口重放。无需为此新增执行脚本。

`GameLogic` 是筛选示例，先从 `test list` 的记录数组找到真实用例。`--filter-type testname`（MCP `test_run` 的 `filter`）按用例全名子串匹配，`"A|B"` 任一段命中即选中，一次跑完；有零匹配的段时一条都不跑，报错列出全部写错的段（PlayMode 是启动后 `test status` 变成 `error`，`--mode all` 不查）。`[Explicit]` 用例只有加 `--include-explicit true` 才选得中。用例清单缓存到下一次域重载：数据驱动用例（`TestCaseSource`）的数据增减后先触发一次[域重载](#域重载)，否则跑的还是旧清单。单跑 PlayMode 直接用 `workflow.py playmode`（见[验证选择](../../../README.md#验证选择)）。`--mode editor` 用同步 `test run`（不传 `--async-tests`，`--timeout` 取本阶段期限）：命令在测试结束时返回每条结果，直接核对用例身份、计数和退出码，不再轮询；`--format json` 输出是每个用例一行的 JSON，先落文件再逐行解析。`--mode playmode` 和 `all` 只能异步（进入 Play 会重载域）：`--async-tests true` 启动后轮询 `test status --detail summary`，结束后用 `--detail failures` 读失败项，确认本次状态文件已更新、用例身份和计数与发现结果一致。会触发重新编译或域重载的 Editor 测试也走异步。空输出、旧结果、零用例或全跳过不能证明通过。需要两个模式时分别串行执行。MCP `test_run` 的 PlayMode 会阻塞到测试结束再返回；有失败时 `test_run` 和 `test_status` 都只返回 400 和失败用例名，消息和堆栈用上面的 CLI `test status --detail failures` 读取，不用 `console_get` 翻日志。

同步 EditMode 失败时，`test status` 可能返回 `no_tests` 或旧结果。若 MCP 只返回失败用例名，核对工程和测试空闲后，按需用项目 CLI 同步 `test run --mode editor --filter <失败用例> --format json` 复测并读取本次失败详情。只有异步轮次才从 `test status --detail failures` 取证。超时先查真实状态，不自动重放。

## 域重载

Refresh、`asset_import`、`script_recompile`、进出 Play（含 `editor_playmode_start`）、切平台、HybridCLR 生成、导表后的刷新之后，先跑一次：

```powershell
python -X utf8 .agents/scripts/workflow.py editor-wait
```

返回 0 再发下一条 Editor 调用。它只读轮询本 checkout 的 `editor status`：`status` 为 `ready`（Play 模式下为 `playing`）、不在编译、`domainReloadInProgress` 为 false，且 `codeLoadCount` 不变，持续满规则文件 `GameServer/Tests/MergeAuthority/EditorRules.json` 的稳定窗口才算稳定。返回 124 表示到期未稳定，下一条消息只再发一次同一命令；返回 2 表示 CLI 或规则文件缺失、工程不符、本线 Editor 没有打开（立即返回）、Editor 停在编译错误上（打印错误，可能停在 Safe Mode 弹窗），或查询连续失败超过断开判定时长，按输出排查，不重发触发命令。期限默认与上限都是 170 秒（`--timeout`）；不建报告目录、不持锁。等待期间的 Cannot connect、Invalid response format、`EDITOR_CONNECTION_LOST`、“No Pipeline instance found” 和 `unity status` 的 `STATUS_PIPELINE_LOAD_PENDING`（列表里暂时没有本工程）都是这类重载中的正常现象。Editor 调用一次发一个，不在同一批里并行发出（#324 并行发出时断连 2 次、Invalid response 3 次）。

代码没有改动时 `script recompile` 只回 `up_to_date`，不触发域重载；要实测域重载，用 `script eval` 调 `UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation()`（#404）。

## 写入与结果

先读取目标，明确工程、参数及影响范围；支持 `dry_run` 时直接预览，例如：

```powershell
& $taskCliPath command --project-path $taskProjectPath asset delete --asset 'Assets/Example.asset' --dry-run true --format json --no-log-proxy
```

实际删除须获得对应授权后才传 `confirm=true`。普通对象/组件编辑按任务和已有授权执行；`gameobject set_transform` 无 `dry_run`，先核对对象身份和当前属性，再传目标值，`position` 表示 localPosition，执行后回读确认。

Prefab 资产写入后核对落盘：

- `component_add`、`component_set_properties` 改 Prefab 资产只改内存，`editor_save_all` 只存场景，Pipeline 没有保存资源的命令。落盘只用 `script_eval` 执行 `AssetDatabase.SaveAssets()` 这一句，不夹带其他写入。
- `prefab_save_contents` 从磁盘重新加载 Prefab，之前未落盘的字段改动会丢掉：先 `SaveAssets()` 再调它；改后回读或看 `git diff` 确认。
- 清空对象引用用 `component_set_properties {"<字段>": null}`；`component_set_field` 的 value 传 `null` 会被当成层级路径 `'null'`。
- `job_batch` 每项的 `params` 传 JSON 对象，传字符串报 `JValue is not compatible with JObject`。
- `prefab_save_contents` 保存时，Unity 会把 Button 空着的 `m_TargetGraphic` 自动补成按钮自身的 `Image`，按下变色随之改变。
- 落盘后看目标 Prefab 的 `git diff`，只应有本次改动；多出的 `m_TargetGraphic` 用 `component_set_properties` 改回空值，再落盘一次。

删除、覆盖、依赖、设置、平台和真实构建遵守 [仓库授权边界](../../../../AGENTS.md)。全局保存可能影响用户其他脏资源，应核对真实保存范围。任务记录用于保存目标、授权和证据，不是 Workflow 执行计划。

超时或断连视作结果未知：通过对应状态命令或目标回读确认，禁止换 MCP/CLI/Workflow 自动重放写入。异步构建、包、平台和烘焙按实际契约轮询并核对业务结果。截图保存到临时证据路径，核对视图与文件；不得为了截图擅自修改场景或相机。`capture game_view` 会把竖屏画面（如 1220×2656）压成 1280×720 输出，比例失真；核对形状和尺寸用 PlayMode 的 `CaptureSettled` / `CaptureSequence`（#383）。

## Development Player

Player 使用明确工作目录，macOS 使用 `.app` 路径：

```powershell
& $taskCliPath command --runtime-path '<player-working-directory>' runtime status --format json --no-log-proxy
```

核对该目录实例描述的 `workingDirectory`，必要时以 `buildGuid` 核对构建；只保留身份字段，不输出鉴权信息或完整运行时响应。业务响应不保证包含路径。MCP 须单独绑定目标 Player，不能把 Editor 服务或其他构建结果代替当前 DGame 验证。

## MuMu 设备

Android 包在 MuMu 模拟器上验收（#288、#289）：

- **现成脚本**：先 `. Tools/MuMu/mumu.sh`，用里面的启动、截图、断网、存档备份与还原、脱敏取日志、代输口令和 `frames`（某个操作的最长停顿）；性能记录用 `Tools/MuMu/perf.sh`，改前改后各跑 3 次取中位，只跑一次分不清波动和变慢（#530）。下面各条是脚本没覆盖时的手工做法。
- **入口**：`"/c/Program Files/Netease/MuMu/nx_main/MuMuManager.exe"`。`info -v all` 查实例号与名称；`sh -v <实例> -c "<命令>"` 以 root 走宿主通道，不依赖模拟器网络，Git Bash 里外包 `timeout 60`。adb 不在 PATH，用同目录的 `adb.exe`。
- **`sh -c` 传参**：中文参数、引号和 `logcat -s` 这类过滤会被吃掉；复杂命令写成共享目录里的脚本再执行，日志用 `logcat -d | grep Unity`。
- **adb 连接**：首次 `adb connect` 显示 offline、关飞行模式后，都先 `adb disconnect` 再 `connect`；重连后首条命令（如 `force-stop`）回 `error: closed` 时核对后重发。
- **断网**：`cmd connectivity airplane-mode enable|disable`，再 `settings get global airplane_mode_on` 回读、`ping` 确认不通。adb 走模拟器网络，断网期间只用 `sh`；同一条命令里开飞行后再跟 `adb` 会挂住约 2 分钟。
- **启动应用**：`am start -n <包>/com.unity3d.player.UnityPlayerActivity`；`monkey -p <包> … LAUNCHER 1` 不报错也拉不起。
- **截图与取回**：`screencap -p /mnt/shared/MuMuShared/<名>.png`，对应宿主「文档/MuMu共享文件夹」，取回到 `.agents/runs/<run-id>/`；多张先用 `compare_shots.py sheet` 拼图缩小再读，不逐张读原图。
- **录屏**：`screenrecord --size 720x1280 --bit-rate 2000000`，3 分钟约 45MB（全分辨率约 140MB）。
- **输入**：`input tap/swipe` 用设备坐标，与截图像素比例不一致时先换算；Unity 输入框点中后 `input text`，再 `input keyevent 66`。输入框保留上次内容，`input text` 会追加：先 `input keyevent MOVE_END` 再连发 `DEL` 清空。界面登录口令只按[用户授权的范围](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/445#issuecomment-7759004373)代输：只限受邀测试账号（b1qa04 除外）、`DGame-QA` 和两台复制机（`DGame-QA-Clone`、`DGame-QA-Clone2`，[#729](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/729#issuecomment-8169926685)）上的 `com.dgame.fantasy.qa`，冒烟包（`.smoke`）不在内，也不替用户勾用户协议；由脚本核对实例、前台应用和账号文件后读文件输入，不打印；键盘弹出时不截图。
- **后台日志与进程**：Git Bash 里 `( adb logcat … & )` 用 `pkill` 停不掉，用 PowerShell 按命令行匹配后 `Stop-Process`；设备内 `pkill -f <脚本名>` 会连 `sh` 自己一起杀，模式写成 `'[x]yz'` 形式；logcat 的 PID 可能带前导空格（`( 3034)`），提取时允许空格。
- **路径**：Git Bash 调 `adb shell` 或 `sh` 时，以 `/` 开头的设备路径会被改写，加 `MSYS_NO_PATHCONV=1`。
- **联网验收前**：先在 MuMu 内 `ping -c1 <测试主机名>` 看解析结果。得到 `198.18.x.x` 说明开发机代理的假 IP（fake-ip）模式改写了 DNS，走 UDP 直连的游戏服连不上：请用户把该主机名加入代理的 fake-ip 过滤或直连规则，或临时关掉假 IP 模式，再开始验收。COS 等 HTTPS 地址不受影响，经代理仍可用；`ping` 不通不代表 HTTPS 不通，要直接请求该地址确认。

## 可选 Workflow

离线检查与组合验证参阅 [项目验证矩阵](../../../README.md)。Workflow 只有[合并门槛](../../../../docs/agents/matt-workflow.md#合并门槛) `verify --profile gate` 和单跑 PlayMode 的 `playmode` 经项目 CLI 调 Unity 编译与测试，其余操作直接用 MCP / CLI；Luban 生产导表走 [luban-dev](../../luban-dev/SKILL.md) 的审批流程。

## 安装与验收

用户要求安装或修复 CLI 时，或任务需要 CLI 且项目副本缺失时，执行这套流程：

1. 读取 [版本配置](../../../scripts/tool-versions.json) 的 `unityCli`，检查 `GameUnity/Tools/unity.exe`。已有项目 CLI 的 `--version` 精确匹配配置且满足所需能力时直接复用。本机全局 CLI（`unity --version`）版本一致时，可直接复制为项目副本。
2. 否则从 Unity 官方发行渠道（`https://public-cdn.cloud.unity3d.com/hub/prod/cli/<版本>/unity-windows-x64.exe`）下载指定版本到临时目录，检查 `--version` 与顶层 `--help`，确认有 `status`、`command`、`pipeline` 和 `mcp`。不以动态 `latest` 替代固定版本。
3. 核对指定版本的官方下载来源。候选包版本不符、缺少所需命令或无法核实来源时报告 blocked，不改装其他版本。仅凭下载完成、安装脚本退出成功或能输出版本号，不算安装验收通过。
4. DGame 项目安装必须把验收通过的 CLI 放到 `GameUnity/Tools/unity.exe`，缺少目录时创建目录；已有项目副本满足版本和能力要求时直接复用。不以仅安装到全局 PATH 作为项目安装完成。替换已有文件按授权边界确认；用户要求终端直接运行 `unity` 时，再按授权范围配置 PATH 并验收该入口。
5. 安装后从 `GameUnity/Tools/unity.exe` 检查版本与顶层帮助，并核对项目副本路径。其他使用入口也分别检查。Editor 已打开时，使用直接 CLI 的 `status`、`pipeline list_commands --detail full` 和 `scene list_open` 查询；涉及 MCP 接入时继续完成工具调用验证。Editor 未打开时区分“CLI 安装已验收”和“Editor 连接尚未验证”。

## MCP 接入

用户要求接入 Codex 时，使用 CLI 的 `mcp` stdio 服务连接 Pipeline。先通过 `codex mcp list --json` 发现实际服务名，选择执行 `unity mcp` 的条目，再用 `codex mcp get <实际服务名> --json` 核对 CLI 路径、版本及参数；只保留非敏感字段。已有服务可连接当前 DGame 时直接复用。

需要新增项目服务且用户已授权配置写入时，使用以下示例；服务名按现有配置选择，CLI 与工程使用绝对路径：

```powershell
$taskCliPath = (Resolve-Path -LiteralPath 'GameUnity/Tools/unity.exe').Path
$taskProjectPath = (Resolve-Path -LiteralPath 'GameUnity').Path
codex mcp add unity-cli-mcp -- $taskCliPath mcp --project-path $taskProjectPath --no-log-proxy
codex mcp get unity-cli-mcp --json
```

该例写入用户级 Codex 设置并固定绑定 DGame，不是普通 Unity 操作的前置步骤。使用 PATH 中的 CLI 时，也写入其解析后的绝对路径。

通过工具发现、`editor_status` 工程路径核对和 `scene_list_open` 实际调用验证连接。若 MCP 因项目 CLI 缺失而未启动，先按[安装与验收](#安装与验收)准备项目副本，再重新加载 MCP 或重启客户端。当前会话尚未加载工具时，可直接使用 CLI 完成当前任务。MCP 调用与授权按本文前述操作规程执行；连接鉴权由 CLI 管理，不输出实例描述文件内容。

## Prefab 与场景合并

`*.prefab`、`*.unity` 由 Unity Smart Merge 合并（`.gitattributes` 的 `merge=unityyamlmerge`，驱动是 [unity_yaml_merge.sh](../../../scripts/unity_yaml_merge.sh)）。本机配置一次，所有 worktree 共用：

```bash
git config merge.unityyamlmerge.driver "bash .agents/scripts/unity_yaml_merge.sh %O %A %B %P"
```

- 两边改的是不同对象或字段时自动合好，git 输出里有 `unity_yaml_merge:` 行；只有 `Auto-merging` 说明按文本合并了，用 `git check-attr merge -- <路径>` 查规则是否生效。
- 合并后在本线 Editor 打开 Prefab 核对，重新生成 UI 绑定并跑 `CheckBindings`；`*_Gen.g.cs` 冲突时取任一边，再在本线 Editor 重新生成。
- 同一字段两边都改时 git 报冲突，文件保留我方版本、没有冲突标记，不能直接 `git add`：以对方版本为准（`git checkout --theirs`，变基时是 `--ours`），在本线 Editor 里重做自己的改动。

## computer-use

只在主会话用：子代理里 `request_access` 会超时，鼠标动作第一步就被判为用户中断。授权按 exe 完整路径申请，例如 `C:\Program Files\Unity 2022.3.62f3\Editor\Unity.exe`；只写 “Unity” 会解析成别的已装版本。多条线的 Editor 同版本时，只操作标题含目标工程名的窗口。
