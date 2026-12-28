# 在线合成权威验收

在仓库根目录使用 PowerShell 7、.NET 10 和本地 MongoDB 8 可执行文件运行。

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-Isolated.ps1
```

手工传 `-Exercise` 脚本块（如验证失败路径）时 `-File` 绑定不了，改用 `pwsh.exe -NoProfile -Command "& ./GameServer/Tests/MergeAuthority/Run-Isolated.ps1 -Exercise { throw '故意失败' }; exit $LASTEXITCODE"`。故意失败保留的 `database/` 不手工删除，交给 `clean-fixture-db`（见下方「日志」）；不可避免的删除先设 `$ErrorActionPreference='Stop'`，前一步出错即停，不带着失效的检查继续删。

`mongod.exe` 按“`-MongoExe` 参数 → 环境变量 `DGAME_MONGOD` → `PATH` 里的 `mongod` → `C:\Program Files\MongoDB\Server\<最高版本>\bin\mongod.exe`”查找，参数或环境变量指向不存在的文件时直接 blocked。查找与失败格式化在同目录 `MergeAuthority.Common.ps1`，两个入口点源引用。退出码：0 通过；1 构建、编译或测试失败；2 环境类问题（找不到 `mongod`、项目 CLI 缺失、Editor 未连接或不是本工程、已有测试在运行、等待超过期限），输出以 `blocked: <原因>` 开头的一行。

脚本启动真实 Fantasy，客户端走 Authentication 注册与认证、Gate 登录及玩家玩法 RPC，分演练、重启、切换、切换后重启、结清、结清后重启、放行七个阶段（全程约 5 分钟，其中放行约 3 分钟）。下面两个参数只跑一部分，不能当作完整结果，不能同时给：

- `-From switch|settle|release`：改后面阶段的用例时用。演练阶段只跑主流程，之后直接跳到那一阶段。
- `-Only "<组名>|<组名>"`：改演练阶段的用例时用。只起演练阶段、只跑这几组，跳过 Headless 基线、版本协商契约、玩法模块检查和切换用的测试变体。组名写错时不起服务，列出全部组名并以退出码 2 结束。例如 `-Only "坏档|玩家下线"`。

演练阶段的组在 `Program.cs` 的 `ExerciseGroup` 里定义，按声明顺序跑，每组结束打印 `演练组 <组名> 用时 N 秒`。各组只用自己注册的账号，新增的组也要这样；预设场景那条连续的流程是第一组“主流程”，后面各阶段接着用它的账号。

各阶段验收的内容：

- **夹具**：回环地址、临时端口和独立 MongoDB 数据目录。每次运行另生成一份临时签发材料，经 `DGAME_ACCOUNT_TOKEN_KEY` 交给全部进程，结束时逐个日志与报告文件核对不含该材料。每个阶段都要全部进程打印 `Startup Complete` 才继续；任一进程提前退出或 40 秒内未全部启动时，报出是哪个进程及已启动数、停止全部已启动进程、保留日志并以非零退出。
- **版本协商契约**：启动 Fantasy 前先跑受控序列化往返（`MergeContractFixture.cs`，两端共用）。本工程 `--contract-encode` 用客户端生成物编码开局、批次和结清回执请求，`GameServer/Tests/MergeContract` 用服务端生成物解码，经 Gate 的 `MergeGate` 转成 Inner 并过一次 MemoryPack，模拟 Game 回包后转回 Outer，`--contract-decode` 再用客户端生成物核对。执行版本与目标版本相异、各字段取值互不相同，逐字段报出串值；覆盖缺目标读作 `Unknown`、切换通知和同一回执重发五次的裁决（`NotYet` → `SettledAwaitBatch` → `TargetEffective` → `BatchCancelled` → `InviteRevoked`），回包状态取服务器记录而不是客户端声明。交换文件留在 `contract/`。
- **生命周期系统漏标**：MergeContract 不起 Fantasy，遍历 `Entity`、`Hotfix` 两个业务程序集里的全部实体生命周期系统（实现 `IEntitySystem` 的类，含 Awake、Update、Destroy、Deserialize 和传送），没标 `[Entity]` 的列出类名并失败（`EntitySystemCases.cs`，#666）；框架对漏标的系统不注册也不报错。
- **玩法模块**：先核对服务端输出只在 `gameplay/` 带玩法模块；再由 MergeContract 直接装载（`GameplayModuleCases.cs`）：宿主程序集不引用模块，两份隔离配置各装一版且与先后无关，缺表、错表、缺程序集和坏档都明确失败、不影响已装载的版本，卸载后上下文能回收。改过的配置和模块副本留在 `contract/gameplay-module/`。
- **玩法执行**：MergeContract 不起 Fantasy 和数据库，对装载的玩法版本核对接受、拒绝（GM、时间超前与倒退）和不认识的指令各自的回执与状态（`MergePlayCases.cs`）。
- **玩法路由**：MergeContract 不起 Fantasy 核对换版（`GameplayRouteCases.cs`，#305）：在途批次用旧版做完才卸载，连续换版 8 次后弱引用证实旧上下文全部回收，读不出或读出别的状态的版本被存档核对拒绝，激活指针损坏即报。
- **版本配对**：MergeContract 用一张表核对“部署绑定 × 请求 → 服务端处置 → 客户端裁决”，协议每种处置都要有对应裁决，双端协议版本相等（`MergeVersionCases.cs`）。绑定直接传入，不读环境变量；从环境变量到开局回包由重启阶段验证。
- **认证响应**：各阶段都不改写认证响应，逐条核对下发的区服 ID 与 Gate 地址、端口就是服务端所读配置目录里的 `TbServerConfig`。
- **演练阶段（`-m Develop`）**：一个系统进程启动配置里的全部进程。
  - 开局后把服务器下发的开局存档交给 Headless（`--from-state`）执行同一预设场景，再逐条比较每条确认的拒绝原因、事件和状态摘要；完整状态字节在各次开局与续接快照上比较。
  - 覆盖合法合成并解开遮罩、空源格拒绝、重复批次只结算一次、逻辑时间超前与倒退被拒后按快照恢复；测试丢弃首次确认作为应用层丢包模拟。
  - 之后逐条提交预设场景里的生产指令（合成出发射器、点击发射器、跳过充能、收取、释放、戳破、领取），用 GM 指令摆出自动发射器后提交两条自动补位（第一条补满八邻空格，第二条 `NothingToEmit`），再用 GM 指令生成气泡和临时奖励仓棋子，走通戳破、释放、收取、领取的成功路径，再买两次体力（免费一次只加体力、付费一次扣钻），然后是出售、删除、撤销、入包、出包、扩容，最后交付第 1 天的全部订单并领取日奖励换天，每条确认都与 Headless 一致。
  - 其中最后 8 条（含交付订单和领取日奖励）按断网积压处理：握手换支后一批补发，逐条拒绝原因、全部事件和最终状态与客户端本地预测（Headless）一致；再把同一批原样重发一次，交付和领取只结算一次。
  - 纯生产 3 个经营日（`ProductionOnlyThreeDays`）：另注册一个新账号（现有账号由演练与重启阶段占用），把它的开局存档交给 Headless（`--from-state`）跑固定时间脚本试玩 `orders-3days-fixed`，逐条提交，每条的拒绝原因、事件和状态摘要与 Headless 一致；断言指令里没有 GM 类型，3 个日奖励都领取、经营日到 4；到第 4 天（货架解锁日）后脚本再接商城结算、买货架棋子与领取应援礼盒各一条，同样逐条比较；领取礼盒按原序号并发重发两次，都返回原确认，存档只领一盒。只靠发射器产出、合成、交付和换天，证明服务端权威在纯生产下与共享规则一致。全部指令取开局逻辑时间，因为服务器拒绝晚于“收到时间 + 容差”（`CommandTimeToleranceSeconds`）的逻辑时间，而原脚本每步推进 1 秒。
  - 升级派对（`UpgradeParty`，#596）：接着纯生产账号的第 4 天，用 GM 指令摆两件低级产品和一对比待触发等级（还没触发过的最低一级）低一级的产品（正式开放日晚于第 4 天时打印 `SKIP` 并跳过），拖动合成一次，逐条与本地共享规则比对；断言服务器确认了派对事件、升级件数和摆上的两件都升级，续接快照逐字节相同。
  - 手写签名（`HandwrittenSignature`，#438）：再注册一个账号，客户端确认账本（`MergeConfirmationLedger`）按同一份纯生产选步走到签名日，签名换成满额手写笔迹（`ScheduleInk.MaxBytes` 字节），逐批经 Gate→Game 确认，每批拒绝码与摘要和账本本地重放一致；重开后照片笔迹字节不变。输出 `写档字节：` 一行：签名那次写档和回执窗口全在签名后时的存档 BSON 字节数（从隔离 MongoDB 读），后者不超过 64 KB。另各打印一行签名前与满额签名后的 `单步确认回包字节`，都不超过 1024 且不带状态字节（#531）。最后连发 20 批、每批 64 条，打印 `整批耗时：` 一行（中位数、最大值，不设断言），写入次数等于批数。
  - 蝴蝶发夹（`ButterflyTool`，spec #607）：再注册一个账号，用 GM 摆局，在两张在场订单上单蝶、双蝶、蝶加磁铁、蝶加造型机各成功一次，四种拒绝原因各一次；订单、材料和格子在运行时按配置挑选，挑不出时报出当时的需求；逐条核对拒绝原因、事件和状态摘要与本地重放一致，重开后状态相同。
  - 回执与写档（`SaveCheck` 的 `Resend`、`Interrupted`、`WriteRejected`、`WriteUnsure`，#535）：四条用例各注册一个账号，结束时都核对续接快照与本地预测逐字节相同。预期由共享规则本地重放，写入次数读 MongoDB 对存档集合的写操作计数（`$collStats`）。64 条一批只写 1 次；窗口内每个序号逐个重发都得到原拒绝码、原事件和原摘要，早一个序号得到 `BranchClosed`，重发不写档；批次中途遇到缺号、不支持的指令、非法序号或已滑出窗口的序号时，前面的部分已存下，补交后每条只结算一次；临时给集合加校验规则让写档失败，整批不确认、存档逐字节不变，恢复后原序号重发成功；再用故障点（`failCommand` 加 `writeConcernError`，本脚本的 `mongod` 以 `enableTestCommands=1` 启动）模拟已写入但报错，回包同样整批不确认，原序号重发取回原结果且不再写档。
  - 签名载荷：笔迹放错指令、截断、单条超过 `ScheduleInk.MaxBytes`、一批两条笔迹（`ScheduleInk.MaxPerBatch` 为 1），都由 Game（`G2Game_MergeRequestHandler.Admit` 与逐条结算）回 `UnsupportedCommand`，不确认序号、存档不变；MergeContract 另直接核对批次准入。
  - 坏档（`SaveCheck.Damaged`，#303）：把库里的状态截断、写坏或换成别的玩法版本，开局、续接和提交都返回 `SaveUnavailable`，不写档、原档逐字节不变；换回好档后原序号照常结算。
  - 玩家下线（`OfflineCheck`，`下线-` 前缀，#635）：断线满 `DelayOfflineTime` 后 Gate 写库并把玩家移出内存。玩家在内存里时改库里的签名，被盖掉说明下线写了库；写完后再改，重登读到改过的值才算移出。写库和建角用故障点停住，各处时长由 `tbfuncparamconfig` 的 `DelayOfflineTime`、`OldSessionLifeTime` 推导。覆盖延迟内不写库且重登沿用内存、满延迟后重登、写库期间重登、写库期间重登又断线、建角期间断线、建角断线后在下线写库期间重登（登录也要写库）、顶号、两个会话同时首次登录、同一连接登录第二个区服被拒且不留在内存，以及对象池复用时不带别人的已开放功能。
  - 联机 PlayMode 的 `BackpackShopPurchaseIsConfirmedByTheServer` 另用开发服 GM 补齐订单，逐日领奖到货架解锁日，验证背包直购的确认和快照恢复。
  - 版本协商（`协商-` 前缀，spec #291）：开局报告发布号、宿主和客户端协议版本（`MergeVersionCheck.ProtocolVersion`，客户端同一份文件）。错版开局、续接与批次，以及协议不合，都回 `VersionMismatch` 和“更新重登”目标，不建分支、不下发快照、不确认序号，之后普通开局仍是原分支原状态；同 PlayVersion 的另一发布号（`kcp-release-b`）照常继续当前分支，断网重连时报告它仍换支续玩，积压只结算一次。演练阶段不绑定协商目标，编辑器客户端照常继续；同一回包若来自整版补丁包则读作目标未知（`协商-未绑定目标发布号与代次`）。
- **重启阶段（`-m Release`）**：按正式部署方式为每个进程 id 各起一个系统进程（`-p <id>`），每个进程的标准输出与错误各写一份日志（`server-reload-<id>.out.log` / `.err.log`）。本版 Binary 复制到 `release/Configs/Binary`，由部署绑定 `DGAME_CONFIG_ROOT`、`DGAME_ENVIRONMENT`、`DGAME_PLAY_VERSION` 显式指定，另绑版本协商的 `DGAME_TARGET_RELEASE`、`DGAME_RELEASE_GENERATION`、`DGAME_MIN_HOST_VERSION`（服务端 `MergeVersionPolicy`）；演练阶段不绑定，沿用开发目录约定。
  - 就绪拒绝：启动前先用缺表、错表和空订单表的配置副本各起一次，都须报“部署未就绪”及原因、没有 `Startup Complete`；随后按正常配置恢复的仍是原进度。
  - 持久化：通过正式登录和握手验证重启前的状态。
  - 宿主过旧：宿主低于最低宿主或不报宿主时回“换安装包”目标并带最低宿主，不建分支、不下发快照；绑定的目标发布号与代次随开局下发，客户端发布号不同仍继续。
  - GM 拒绝：一批提交 `GmPutPiece`、`GmStoreReward` 与 `GmAddAssistStars`，断言非开发模式下业务成功、序号确认、三条都是 `GmNotAllowed`、零事件、状态摘要不变。
  - 回执窗口：连续确认超过一个回执窗口的指令，重发窗口内最早的序号得到原确认，早一个序号得到 `BranchClosed`，再握手换支取得最后确认的快照。
- **切换阶段（`switch`，`同进程切换-` 前缀，#305）**：沿用重启阶段的部署绑定，另绑玩法目录 `DGAME_GAMEPLAY_ROOT`（运行目录下的 `gameplay/`）、渠道 `DGAME_GAMEPLAY_CHANNEL` 和补丁环境 `DGAME_GAMEPLAY_ENVIRONMENT`（与部署环境标识故意不同）。两个新角色同时在线，验收程序（`SwitchCheck.cs`）打包签名候选、经目录交命令；目录结构与命令格式见 `GameServer/Server/GameplayCandidate/GameplayHome.cs`。
  - 兼容切换：用故障点（`blockConnection`）把甲的一批（含交付）拖在写库上，此时激活修复。这一批的回包仍是旧版的发布号与代次；激活前就在等玩家锁的下一批、以及乙的后续提交都由新版执行。交付那批重发取回原结算、存档不变。PID、权威实例、连接和分支不变，状态与同版本地重放逐字节相同。
  - 每批由谁执行看回包目标的发布号与代次，并与 `status` 里该版本的执行诊断和请求数对照。打印 `切换期间另一玩家的提交耗时：` 一行。
  - 错误处置：重复激活、代次重复或过旧、不在准入目录、越界名字、篡改、别人的签名、规则不同、读不出现有存档（`GameServer/Tests/GameplayUnrestorable`）、坏命令，路由和激活指针都不变，当前版本接着确认。
  - 撤回与回收：以新代次撤回后由原版本接手，再反复激活、撤回 4 轮，换下的上下文全部回收，候选文件保留；权威 Game 只监听配置里的内网端口。
- **切换后重启（`switched`）**：指针或候选损坏时权威 Game 不就绪；部署代次更高时改用随程序的玩法；正常重启装回指针记录的候选，进度不变，仍可撤回。
- **结清判定**：MergeContract 不起 Fantasy 和数据库，逐种核对结清声明（`MergeSettlementCases.cs`，#306）：对不上存档的不改任何东西，首次声明的上界不再变，正常结清、三种权威恢复和撤销各得各的结果；放行后重复询问得到同一份结清结果（#308）。
- **结清阶段（`settle`，`规则切换结清-` 前缀，#306）**：`SettleCheck.cs` 把原规则停在候选 `fix-22`，目标 `rules-30` 只改 `EmitterStaminaCost`；前面各阶段留下的账号放进 `absent`。测试客户端不发心跳，歇过几秒的角色要先重新登录。
  - 不能发起、有角色没有结清能力时整批暂停、装上有能力的版本后自己继续；冻结、无效声明、缺号与越界、丢回包和写档不确定；断线积压、带本机积压的冷登录；强退、换设备、摘要分歧走权威恢复；有角色没结清时另一角色照常提交（打印耗时）。
  - 声明上界后撤销邀请：终止并保留确认点，取消批次的写入先失败一次再重来，其他角色按原规则继续。最后以更高代次再发起一批，停在没结清完的地方。
- **结清后重启（`settled`）**：换成新规则的部署不就绪；目标候选损坏时照常启动、批次暂停；正常重启后阶段、上界和执行版本都按数据库接上，结清到 `AllSettled` 再取消。
- **放行阶段（`release`，`规则切换放行-` 前缀，#308）**：`ReleaseCheck.cs` 先确认随程序的玩法不能发起切换，把原规则打成候选激活后，再切到隔离规则、撤回、反复切换，甲乙丙三个角色全程核对“状态逐字节不变、确认点不变、摘要按当前规则重算、从下一号接着确认”。提交点和恢复规则见 `MergeSwitchReleaseSystem`。
  - 不能放行：没结清完、客户端清单缺失或与目标不符；复检途中撤销邀请、预检之后又提交了目标读不出的状态（扩背包超出新规则上限），都取消整批。
  - 生效：在途写入先落盘再判断，冻结期间谁都进不来；旧客户端的迟到请求、重复回执；没登录的角色之后开局才切换，坏档和没有来历的存档明确失败；撤回后新规则下的进度还在；过期清单和旧代次无效；换下的规则都回收。
  - 时好时坏（`ReleaseCheck.Unsteady.cs`）：放行提交失败后连读也失败、冻结中重发放行；批次已写入但推进、报错或通知失败；发起已写入但报错，紧接着再发起、激活或撤回实现都接上库里那一批并拒绝；读不到批次时激活、撤回实现都失败，什么都不改；命令重做；生效后又激活修复，旧客户端用新代次来问；批次途中用更高代次重新部署原规则。
  - 中断：写库、写激活指针失败时进程自己退回或补完，紧接着的撤回实现先补完再判断；在提交前、刚提交、切了一个角色、指针没写、没记成已生效五处杀掉权威 Game（`AuthorityProcess.cs`，日志 `gameplay.authority-*.log`）再启动。补完之前目标内容或指针坏了都不就绪。
  - 启动检查：指针丢了从批次补回；重新部署原规则、或部署没切换过的规则都不就绪；提高代次、换发布号部署已生效的规则可以启动，切换期间没登录的角色这时才登录也进得来；再补成候选激活后能撤回规则。
- **编码同源**：发送的指令由共享玩法指令经客户端同一份编码生成（项目文件链接 `GameUnity/Assets/Scripts/HotFix/GameLogic/Module/MergeBoard/MergeCommandEncoder.cs`），只有类型 99、多余参数这类故意构造的坏指令在测试里手写。`workflow.py verify --profile pre-merge` 的 `merge-authority-build` 步骤脱离 Unity 编译本工程，守住编码器只引用协议与共享玩法。
- **日志**：日志与报告位于 `.agents/runs/merge-authority-<guid>/`（传 `-RunDirectory` 时为该目录），始终保留。MongoDB 数据目录 `database/`（约 200 MB）在 MongoDB 退出后按结果处理：通过即删；失败、blocked 或中断时保留，并打印“保留 MongoDB 数据目录：<路径>”和历史清理命令。删除失败只打印警告，不改退出码。历史目录用 `python -X utf8 .agents/scripts/workflow.py clean-fixture-db` 预览，删除见 [.agents/README.md](../../../.agents/README.md#联机夹具数据目录)。

## 部署配置预检

```powershell
dotnet run --project GameServer/Tests/MergeAuthority -- --check-deployment-config
```

`workflow.py verify --profile pre-merge` 的 `deployment-config-check` 步骤自动运行它，改部署配置检查时可用上面的命令单跑。不启动 Fantasy、不连 Unity，也不经 PlayMode 夹具的地址覆盖。服务端就绪检查（`Hotfix/Scene/Shared/Helper/DeploymentCheck.cs`）、客户端认证入口解析（`GameLogic/NetworkMgr/AuthEntry.cs`）和认证响应的区服列表都编译同一份源码。不带参数时在 `.agents/runs/deployment-config-<guid>/` 复制本批导出，生成两组受控入口（回环、合成的内测组）和各类错误配置，逐场景打印 `PASS` / `FAIL`，通过后删除隔离目录：

- 两组入口各在自己的版本目录：服务端就绪，客户端解析出各自的认证入口，认证响应下发各自的区服与 Gate，PlayVersion 不变；未绑定目录时仍按开发约定读取。
- 非法端口、区服重复、空入口、配置目录缺失、缺表、错版本（含非同批导出的 Binary）、错环境和空环境标识都报出表、行、字段或缺失文件，不回落到其他目录。
- 内测配置（`InviteOnly`）缺部署绑定、以 `-m Develop` 启动或缺签发材料时不得就绪；无法解析的签发材料只报变量名。
- 区服 ID 都是 `Fantasy.jsonc` 里的 Gate Scene；客户端生成代码、Binary、JSON 不含签发字段或 RSA 密钥。
- 部署注入白名单（`DeploymentCheck.InjectableFields`）：相对同批导出只改入口地址与端口、只保留部分区服时通过；改了其他字段（含 `InviteOnly`）、其他表或多出文件都报出表与字段。

实际部署目录的检查在部署工具 `GameServer/Tools/InviteDeploy`：`dotnet GameServer/Tools/InviteDeploy/bin/Release/net10.0/InviteDeploy.dll check --root <Binary 目录> --environment <环境标识> --play-version <PlayVersion> [--fantasy <Fantasy.jsonc>] [--exported <同批 Luban 导出>]`，通过时只打印端口与区服，不打印入口地址。服务端启动时按同一份检查读取部署绑定（未绑定时为开发约定），并核对每个区服都是本进程 Fantasy 配置里的 Gate Scene：

| 环境变量 | 内容 |
|---|---|
| `DGAME_CONFIG_ROOT` | 本版 Binary 目录，设置后只读这里 |
| `DGAME_ENVIRONMENT` | 环境标识，须等于 `TbFuncParamConfig.EnvironmentId` |
| `DGAME_PLAY_VERSION` | 本版 PlayVersion，须等于目录里规则装配出的版本 |
| `DGAME_ACCOUNT_TOKEN_KEY` | 签发材料：Base64 编码的 PKCS#1 RSA 私钥（至少 2048 位），只由运行环境提供 |

内测配置四项都必须提供。回环 `-m Develop` 未提供签发材料时用进程内临时材料；`-m Release` 缺材料不就绪。不通过时 `SceneLifecycle.OnCreate` 抛出，整个服务器启动失败。

## 内测准入

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-Invite.ps1
```

`mongod.exe` 查找与退出码同上；失败时打印 `FAIL 阶段「<阶段>」：<原因>`。与 `Run-Isolated.ps1` 一样用临时端口、独立 MongoDB 数据目录和临时签发材料，另把本批 Binary 复制成隔离的内测配置目录（测试夹具：环境 `invite-check`、`InviteOnly`，与云端环境区分开；云端的内测配置走 Luban 内测变体，见「云端内测部署」），以部署绑定和 `-m Release` 每个进程 id 一个系统进程启动。逐行打印 `PASS [场景] 说明`，最后一行按场景汇总通过数：

- **就绪拒绝**：同一内测配置以 `-m Develop` 启动、缺 `DGAME_ACCOUNT_TOKEN_KEY` 启动，都报 `部署未就绪` 且没有 `Startup Complete`。
- **邀请开通和撤销**：KCP 注册被拒且不建账号；没有开通、`Invited=false` 的账号登录返回 `LOGIN_ACCOUNT_NOT_EXIST`，不签发授权。邀请工具随机生成口令（标准输入给的自设口令不被采用），按独立盐的 PBKDF2-SHA512 保存，完成认证、选服、开局、合成（与 Headless 一致）与重登；最近区服只接受本认证会话的账号和配置里的区服，未配置区服的 Gate 登录不建角色。撤销时连发 4 批（每批 64 条），用 MongoDB 故障点（`failCommand`，本脚本的 `mongod` 以 `enableTestCommands=1` 启动）停住第一批的写档，等它停住后写入撤销：持锁的批次完整结清一次，其余已转发的批次在 Game 玩家锁内被拒（服务端日志 `二合拒绝写档：角色 … 的邀请已撤销`），Game 排过锁后确认撤销；之后既有会话重发、断网补发、旧分支恢复被拒或因会话已关闭无法送达，Gate 在下一轮检查关闭该账号的既有会话，旧授权进 Gate（`RLOGIN_TOKEN_ERROR`）和再认证都被拒，存档序号与状态字节不变。邀请工具的诊断不含连接串里的合成标记。
- **内测禁用在线 GM**：服务端直接收到 `GmPutPiece`、`GmStoreReward` 与 `GmAddAssistStars`，按序确认，三条均 `GmNotAllowed`、零事件、状态摘要不变，重登后完整状态字节不变。
- **脱敏**：运行目录的日志与报告不含签发材料和测试口令。

### 云端受邀并发

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-Invite.ps1 -Environment <内测环境标识> -Clients <独立客户端数> [-HoldSeconds 45] [-Reserve <留给模拟器的账号>]
```

不起本机服务，按部署映射（默认 `~/.dgame-invite/invite.json`，环境须与 `-Environment` 一致）连云端，开局报告映射的 `hostVersion`。从映射的本机口令文件（`accounts`，默认 `~/.dgame-invite/accounts.json`）按名排序取 `-Clients` 个未保留的受邀账号，每个账号一个独立进程同时跑 `InviteDeploy probe … relogin`：认证 → Gate → 开局 → 合成一次（状态摘要与 Headless 或共享核心预期一致）→ 保持在线 `-HoldSeconds` 秒 → 断开重登，确认点、状态摘要和完整状态字节必须等于合成结果。同时在云主机上每秒采样游戏与数据库进程的 CPU、常驻内存和主机可用内存，结束时统计期间的错误日志与服务重启次数。打印逐账号的确认点与在线时段、在线重叠秒数和云端峰值；任一账号失败、重复结算（确认点不是开局 +1）、重登不一致或在线区间不重叠都判失败。记录放 `.agents/runs/invite-cloud-<UTC 时间>/`，结束前扫描不含口令和入口地址。

### 邀请工具

内测账号只由 `GameServer/Tools/InviteAccess` 开通和撤销，按部署的 Fantasy 配置连接 Authentication 所在 World 的账号库与 Game 所在 World 的玩家库，连接串里的 `${变量}` 从运行环境读取：

```powershell
dotnet run --project GameServer/Tools/InviteAccess -- --fantasy <Fantasy.jsonc> add <账号>      # 口令随机生成，单独一行以「受邀口令 」输出
dotnet run --project GameServer/Tools/InviteAccess -- --fantasy <Fantasy.jsonc> revoke <账号> [--wait-seconds 30]
dotnet run --project GameServer/Tools/InviteAccess -- --fantasy <Fantasy.jsonc> show <账号>
```

测试账号一律用工具随机生成的口令，不接受自设口令；云端只经 `Deploy-Invite.ps1 -Action Invite` 开通，它取走口令存本机、不显示。撤销先写玩家库、再写账号库的 `AccountRevocation`：认证、Gate 与 Game 即时拒绝；二合权威 Game（Gate 转发的那个）按 `TbFuncParamConfig.AccountRevokeCheckInterval` 取未确认的撤销，依次取得该账号各角色的玩家锁、等锁内批次结清后写确认时间，`revoke` 等到确认才以 0 退出；Gate 按同一间隔查在线账号里已确认撤销的，关闭其会话（`AccountRevocationGateComponent`），终止现有访问。除开通时那一行口令外，输出只有账号名、账号 Id 与时间，不含哈希或连接串。

## 云端内测部署

```powershell
pwsh.exe -NoProfile -File Tools/BuildTools/Preview-Invite.ps1                      # 脱敏样例的发布计划，另造缺表、错环境、目录越界、端口冲突、版本协商绑定缺项（三项各缺一次）各一例，须全部阻止
pwsh.exe -NoProfile -File Tools/BuildTools/Preview-Invite.ps1 -Mapping <部署映射>  # 只读核对远端后列出发布计划
pwsh.exe -NoProfile -File Tools/BuildTools/Deploy-Invite.ps1 -Mapping <部署映射> -Action <动作>
```

部署映射放仓库外，字段见 `Tools/BuildTools/Invite/invite.sample.json`：`alias` 是 ssh 别名（密钥免交互、远端 `sudo -n` 可用），`bindAddress` 选对外接入方式：`tailscale` 时 KCP 绑远端隧道地址、客户端经隧道接入；`public` 时 KCP 绑远端出网网卡的内网地址、客户端连映射里的 `publicAddress`（云主机公网地址经 NAT 映射），只在云厂商防火墙放行两个 KCP UDP 端口，口令与登录令牌明文传输，只用于本轮内部测试（#282 偏差），有外部玩家前改回 `tailscale` 重新部署。计划列出目标别名、源提交、拓扑与配置目录摘要、待用端口、服务、目录、备份位置和撤回顺序；有任一 `BLOCK` 时退出码 1，`Upload` 也不写远端。更新内测服时补丁入口和服务端的先后、装不上时怎么退，见[出包检查清单](../../../docs/design/系统/热更与出包/出包检查清单.md#6-android-补丁发布)第 6 节“和服务端一起更新”。

拓扑默认是 `Tools/BuildTools/Invite/Fantasy.invite.jsonc`（B1），映射的 `fantasy` 可换成别的拓扑（B2 演练服用 `Invite/Fantasy.invite-b2.jsonc`，KCP 21101/21151），部署时复制成版本目录里的 `Fantasy.invite.jsonc`：一个启动组，以 `-m Release -g 1` 在一个系统进程里跑全部 Scene；只有 Authentication 与 Gate 的 KCP 绑对外地址（`DGAME_INVITE_BIND_IP`，客户端连接地址为 `DGAME_INVITE_OUTER_IP`，都由部署写进远端 `net.env`），内网端口和私有 MongoDB 只绑本机。

同一台主机可并行多个实例：远端运行环境与签发材料在 `/etc/<游戏单元名>/`，系统用户为 `<游戏单元名>` 与 `<游戏单元名>-db`，演练规则表、根目录标记（记所属单元）也按单元名区分，只共用 `/opt/dgame-invite` 下的 MongoDB 程序；B1（`dgame-invite`）推出的名字与原先相同。第二个实例的映射换掉 `root`、`service`、`mongoService`、`mongoPort`、`fantasy`，口令文件用 `accounts` 另起一份（同名账号在各自库里口令不同）。版本协商的部署绑定（#296）来自映射的必填字段：`minHostVersion` → `DGAME_MIN_HOST_VERSION`、`targetRelease` → `DGAME_TARGET_RELEASE`、`generation` → `DGAME_RELEASE_GENERATION`，缺任一项计划报 `BLOCK`、不部署（整版补丁包把空发布号或代次 0 当作目标未知，暂停新开局；编辑器资源模式不要求）；要换目标时先改映射再 `Upload`，目标随版本打包，`Install` 只重启该实例。

部署配置不改业务值：`InviteOnly` 与环境标识写在功能参数配置表的内测变体（`EnvironmentId@invite`、`InviteOnly@invite`），部署时用 Luban `--variant default=invite` 把服务端 Binary 导到本机暂存目录（只导数据，代码沿用本提交的生成代码）；`InviteDeploy server-config` 只注入白名单字段（`DeploymentCheck.InjectableFields`：认证地址与端口、区服地址与端口），端口与区服取自拓扑，区服只保留拓扑里的 Gate，再用 `check --exported` 与同批导出逐表比对。映射的 `environment` 须等于 `EnvironmentId@invite`。客户端入口：映射给了 `entryHost` 时认证地址与认证下发的 Gate 地址都写主机名（客户端 DNS 解析，Fantasy KCP 客户端按主机名连接），远端 `net.env` 的连接地址仍是 IPv4；探测直连 IPv4 并核对下发的 Gate 地址就是该主机名（本机 DNS 可能被代理改写）。部署配置含入口地址，只放在本机 `~/.dgame-invite/stage/` 和远端。

| 动作 | 做什么 |
|---|---|
| `Upload` | `dotnet publish` linux-x64 自包含（服务与邀请工具）→ 检查 → 带摘要清单上传 → 在主机上解到该版本自己的目录并核对摘要。不改当前版本、环境文件和单元文件，不启停服务；摘要不符不留半份，同名版本不覆盖。最后一行是 `已上传 <版本名>，未安装` |
| `Install -Release <版本名>` | 装主机上已有的版本（刚 `Upload` 的或以前的），不构建、不上传版本。先核对文件摘要，以及版本里的目标发布号和代次与映射相同，不过就失败、线上不变；再建该实例的两个系统用户和独立目录，首次下载官方 MongoDB 并核对 sha256，首次在远端生成该实例的签发材料，切 `current` 后启动数据库、重启游戏单元，等到 `Startup Complete` |
| `Status` | 单元状态、`MainPID`、`MemoryCurrent`、重启次数、本服务端口的绑定范围、主机内存与磁盘 |
| `Invite` / `Revoke` / `Show` `-Account <账号...>` | 调远端邀请工具；`Invite` 的口令由远端工具随机生成，取回后只存本机映射的口令文件，不显示 |
| `Probe -Account <账号> [-Mode read\|merge\|relogin\|revoked\|stale-host] [-Hold <秒>]` | 受控 KCP 探测：认证 → 认证下发的 Gate → 开局（报告映射的 `hostVersion`，打印服务端目标的发布号、代次、最低宿主与处置），`stale-host` 再以空宿主开局，须得 `UpgradeHost`、不建分支、不下发快照，随后原宿主再开局的分支与确认点不变；`merge` 再合成一次并与 Headless（或共享核心）预期比对状态摘要，`relogin` 合成后在线 `Hold` 秒再断开重登比对确认点、状态摘要和完整状态字节；`revoked` 开局后在线等 `Hold` 秒（期间另开窗口 `Revoke` 该账号），再核对既有会话提交、撤销前旧授权进 Gate、同一口令再认证、未开通账号认证和公开注册都被拒；逐阶段打印，失败报出阶段，输出不含地址与凭据 |
| `Backup` / `RestoreCheck -Archive <归档名>` | 导出内测库到备份目录；恢复到临时隔离实例的 `dgame_restore_*`，新旧游戏库（`SAVE_DATABASES`）逐个与备份时的存档确认点比对，有一个对不上就失败，备份里没有的库写明跳过，然后删除临时实例 |
| `Stop` / `Start` / `Withdraw` | `Stop` 停止游戏单元（SIGTERM 走完整关闭）；`Withdraw` 先备份内测库（数据库在运行时，备份失败即停止撤回），再停用游戏与数据库单元，保留版本、数据与备份；`Start` 重新启用并启动两者，等到 `Startup Complete` |
| `GameplayAdmit -Candidate <候选目录>` / `GameplayActivate -Candidate <候选名>` / `GameplayWithdraw -Generation <新代次>` / `GameplayStatus` | 不重启地切换同规则的玩法实现（映射须有 `patchChannel` 和 `patchEnvironment`，照客户端补丁的渠道与环境填）：上传候选到准入目录 / 激活 / 以更高代次撤回到上一版本 / 当前路由。打印服务端写的结果，没有执行时非零退出，实际版本以结果里的 `current` 为准（已放行没补完的批次会先补完）；60 秒没有结果时先查状态，不直接重放。激活后由指针决定重启装哪一版，`Install` 的版本代次高于激活过的代次才换成它自带的玩法 |
| `GameplaySwitch -Generation <新代次> [-Candidate <候选名>] -SettleRelease <发布号,...> [-Absent <角色,...>]` / `GameplayRelease -Generation <代次> -ClientRelease <release.json>` / `GameplayCancel -Generation <代次>` | 换规则：发起一批并先结清旧分支（不给候选名就是撤回到上一次切换之前的规则）/ 两端就绪后放行 / 放行前取消。步骤见下方「换规则的步骤」 |
| `Block -Port <UDP 端口>` / `Unblock` | 演练用：在除回环外的网卡上临时丢弃一个 UDP 端口，验证该段 KCP 断开时探测在对应阶段失败 |

#### 换规则的步骤

1. **备齐两端**：先看 `GameplayStatus`，`current.candidate` 为空说明执行的是随程序的玩法，不能发起切换：把当前规则用 `Build-GameplayCandidate.ps1` 打成代次高于 `current.generation` 的候选，`GameplayAdmit`、`GameplayActivate`。再 `GameplayAdmit` 目标候选；客户端补丁 Upload、Verify，先不切入口。两套规则的候选都留在准入目录，直到没有存档停在它上面（`GameplayStatus` 的 `oldRules`）；从发起到生效不 `Install`。
2. **发起**：`GameplaySwitch`。暂停时 `reason` 写明是哪些角色；确认没登录、不必等的，取消后放进 `-Absent` 以更高代次重发。被标记的角色之后上线时才切换，本机没补交的旧操作作废。
3. **等结清**：`GameplayStatus` 的 `switch.batch.state` 到 `AllSettled`。
4. **放行**：客户端入口切到目标发布，再 `GameplayRelease`。客户端没发成就 `GameplayCancel`，两端都留在原规则。
5. **看结论**：成功为 `effective`；`cancelled`（3）是有角色的存档换不过去或途中被撤销，整批已取消，消息写明是谁，这时把客户端入口也撤回；`interrupted`（4，发起和取消也可能返回）是写到一半出错，服务自动按数据库接着做，先看 `GameplayStatus` 再决定：`switch.batch.state` 是 `Committed` 就等它补完，看到 `current` 变成目标代次才算完成；是 `AllSettled` 说明没有放行，重新执行第 4 步；没有这一批说明已经生效、取消或没有写成，以 `current` 为准。
6. **撤回规则**：同样的步骤，`GameplaySwitch` 不给候选名、代次更高，客户端用旧规则的发布。`GameplayWithdraw` 只撤回同规则的实现。报“要先做专门迁移”时不能撤回，留在当前规则。

切换过规则之后，代次更高的版本执行它自带的规则，必须和当前生效的相同：先切换、后安装，否则服务不就绪。代次低于换规则那一批的版本，启动时执行当前规则的候选，自带的是换之前的规则也能就绪；换规则后要退回旧程序就靠它，步骤见[出包检查清单](../../../docs/design/系统/热更与出包/出包检查清单.md#6-android-补丁发布)第 6 节“安装失败怎么退”。部署的代次高于激活过的代次时，执行的又是随程序的玩法；这时要撤回，先按第 1 步把当前规则补成候选并激活（切换时用过的那份代次已过期，要重新打包），再做第 6 步。撤回目标取自切换前激活的候选，不受部署影响；撤回生效后按指针执行旧规则，用同一份部署重启也不变。

存档格式变了、旧档读不进新规则时不能切换，改用新的游戏库：在拓扑里换 `GameWorld` 的库名，再以高于激活过的代次 `Upload`、`Install`。账号库沿用，玩家从头开始，旧库原样保留；库名打在安装包里，装回旧包就连回旧库，同样要用高于激活过的代次。

### 内测 Android 包

```powershell
pwsh.exe -NoProfile -File Tools/BuildTools/Build-InviteAndroid.ps1 -Mapping <部署映射> -PackageVersion <版本> -Output <apk 路径>
```

客户端包与服务端用同一套源表和注入白名单：Luban `--variant default=invite` 导出客户端 Binary，`InviteDeploy client-config` 核对其余客户端 Binary 与本提交逐字节相同，只注入认证地址（映射的 `entryHost`，没有时为连接地址）与拓扑里的认证端口，写回后按白名单读回比对。脚本把这一份功能参数表放进 `GameUnity/Assets/BundleAssets/Configs/Binary/`，经项目 CLI 在本线 Editor 里以 Release 调 `ReleaseTools.BuildAll`（Android、隔离输出），切 Android 后等 Editor 稳定空闲，GenerateAll 与 BuildAll 在同一次脚本调用里完成（单独调菜单会被随后的脚本重载打断 CLI 连接）。结束后（含失败）先把活动平台切回 StandaloneWindows64（Android 活动平台下 PlayMode 布局用例会误报；切平台会再改写图集排序），再用 `git checkout` 还原该文件和构建前干净的构建副产物（`BundleAssets/DLL` 的 bytes、图集排序、构建期注入的 `UpdateSettings.asset`、`GameEntry.prefab`、`ProjectSettings.asset`）并刷新资源库，构建后出现新改动即失败。映射的可选字段 `fantasy` 指定拓扑（相对 `Tools/BuildTools`，默认 B1 的 `Invite/Fantasy.invite.jsonc`），认证端口按它注入。能收补丁的底包（`-PatchEnvironment`、`-Keystore`、`-Smoke`）与补丁 AB（`-AssetBundlesOnly`）见[出包检查清单](../../../docs/design/系统/热更与出包/出包检查清单.md#5-android-内测包)第 5、6 节。入口地址不进仓库与输出；包内调试器只在开发包打开（`GameEntry` 的 `DebuggerDriver` 为 `OnlyOpenWhenDevelopment`），定位调试页只编进 Editor 与开发包。

## Unity 离线与联机 PlayMode

准备 .NET 10 SDK 与 MongoDB，确认 [项目 Unity CLI](../../../.agents/skills/unity-cli/references/operations.md#安装与验收) 可用。在本检出打开 `GameUnity` 的 Editor，从仓库根目录运行：

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity
```

`-Mode` 选运行范围，非法取值或 `-ExpectCodeLoadCount` 用法不对时打印 `用法错误：…` 并以退出码 2 结束，不建运行目录：

| 模式 | 做什么 |
|---|---|
| `Full`（缺省） | 预检 → 编译并等域重载 → 编译后核对 → 服务启动 → PlayMode |
| `CompileOnly` | 预检 → 编译并等域重载 → 编译后核对，打印 `Unity 编译通过：codeLoadCount=<n>` 后退出；编译有错时（`Full` 同样）先在标准输出打印 `Unity 编译未通过（N 个错误）：` 和最多 20 条错误，门槛从这里取详情，再以退出码 1 结束 |
| `PrecheckOnly` | 只预检（工程、Editor ready、测试空闲、场景已保存、夹具），打印 `Unity 预检通过` 后退出 |
| `SkipCompile` | 仅供门槛内部使用，须带 `-ExpectCodeLoadCount <n>`：不调 `script recompile`，只读核对 `editor status` 的 `codeLoadCount` 等于 n 且不在编译，`recompile_status` 为 completed 或 up_to_date、`errors` 为空、`compilationFailed` 为 false（短暂残留按规则重查）；任一项不符 blocked 并提示先以 `CompileOnly` 编译，核对通过后接着服务启动与 PlayMode |

预检还读一次活动平台（`build get_settings`）：不是 `StandaloneWindows64` 时界面用例可能误报，后三种模式 blocked，`Full` 只打印一行 `提醒：…` 后继续。

`mongod.exe` 的查找顺序与退出码同上；只有 `Full` 与 `SkipCompile` 查找，且在触碰 Editor 之前完成，`CompileOnly`、`PrecheckOnly` 不查找也不启动隔离库和服务。

`-TimeoutSeconds` 是整次运行的总期限，省略时取规则文件的 `onlineDeadlineSeconds`。每次等待（含测试状态文件的等待）只用剩余时间，用尽时 blocked，`blocked:` 行报出所在阶段与等待名。

脚本在编译前、编译重载后、服务启动后和 PlayMode 启动前各核对一次：`-ProjectPath` 和 Editor 的 `projectPath` 都是本检出的 `GameUnity`，Editor 为 `ready`，`test status` 空闲，`scene list_open` 的每条记录都有布尔 `isDirty` 且都为 false（含未命名场景），没有另一次运行占用的联机夹具（前面几项都符合后，没人占用的夹具按中断残留自动清掉）。上一轮已结束的结果（含失败）只表示空闲，不当作本轮结果。任一项不符、响应为空或无法解析、查询断连或超时，都以退出码 2 结束，不保存或丢弃场景，不重发编译或测试，不取消测试，不重启 Editor。编译前失败时不启动隔离库和服务；之后失败时只按原流程收尾本次自建的夹具和进程，失败轮数据库照常保留。编译重载期间只读查询允许连续失败若干次，`compilationFailed` 短暂残留时只有限重查只读状态。`script recompile` 非零退出且回 `failed`、编译确认有错时退出码 1，其余无法识别的非零响应退出码 2。

忙 / 空闲测试状态清单（`busyTestStatuses`、`idleTestStatuses`，不在清单里的为未知）、连续查询失败上限（`maxQueryFailures`）、轮询间隔（`pollSeconds`）、`compilationFailed` 重查次数与间隔（`compileFailedRechecks`、`compileFailedRecheckSeconds`）和联机总期限（`onlineDeadlineSeconds`）读自同目录的 `EditorRules.json`，门槛与 `editor-wait` 共读同一份；文件缺失、无法解析或缺项时在预检阶段 blocked（退出码 2）并报出文件路径。

输出首行是 `运行目录：<路径>`：给了 `-RunDirectory` 就用它，否则新建 `.agents/runs/merge-authority-<32 位十六进制>/`；服务日志、`database/`、`diagnostics.json` 和 `results-1.json`（本次 `test status` 的逐例结果与耗时，未通过时另有 `--detail failures`）都在这里。首个 `blocked:` 行是 `blocked: [阶段] 原因。已知状态：…。下一步：…`，阶段为预检、编译、编译后核对、服务启动、服务启动后核对或 PlayMode，下一步列出要核对的 Editor 路径、测试状态、场景、夹具和保留目录。之后一行 `阶段诊断：` 每个阶段四项，依次是耗时、轮询数、查询失败数（只读查询非零退出或输出无法解析，含场景响应）、到期数（某次等待超过期限，含状态文件等待），零值照列；通过和失败时也打印。同样的数连同结局（`passed`、`failed`、`blocked`）、运行模式（`mode`）、`script recompile` 调用次数（`scriptRecompileCalls`，`SkipCompile` 与 `PrecheckOnly` 为 0）、编译完成后的 `codeLoadCount`（`PrecheckOnly` 为 null）和最后一次失败查询（查询名、退出码、CLI 错误首行）写进运行目录的 `diagnostics.json`，三种结局都写。输出与诊断文件都不含 CLI 命令行和原始输出。

票内迭代只跑单个用例时加 `-TestFilter <用例名片段>`（按用例全名不区分大小写的部分匹配，如 `-TestFilter PlayerCompletesDayOneByProductionAlone`），同样要求匹配到的用例全部通过且不为零；多个用例用 `|` 分隔并加引号（`-TestFilter "A|B"`），合成一次运行：按全量的顺序跑，片段重叠时每条也只跑一次；要让每组都从新的 Play 开始，就分开跑多次。编译后、起服务前先核对每一段，有零匹配的段就以退出码 1 失败并列出全部写错的段（`[Explicit]` 用例不算匹配）；合并门槛不加此参数。不带过滤时，取图目录 `GameUnity/Library/DGame.MergeBoard.Screenshots` 存在就先改名挪开、结束时挪回；进程被强行终止时来不及挪回，按打印的路径自己改回。过滤只匹配 Unity PlayMode 用例，MergeAuthority 演练里的场景（如 `ProductionOnlyThreeDays`）在 `Run-Isolated.ps1` 里跑。

### 弱网、切网与断网

`WeakNet` 用例让认证和 Gate 都经过测试程序集里的 UDP 中转（`WeakNetRelay.cs`），模拟延迟、抖动、丢包、断网和切网，不装软件、不改系统网络；随机种子固定。三档参数在 `WeakNetProfile.Of`，合格线见 spec #520，`WeakNet` 用例只量不判；`NetworkSwitchRecoversQuietly` 每档各切一次网，总是核对自动恢复、不打断、不丢不重，切网合格线只在下面的满次数目录存在时判。

- **单次模式**（缺省，约 5 分钟）：每项各跑 1 次，用来确认用例可用，数据只打 `[WeakNet]` 日志（本线 Editor 的 `-logFile`）。
- **满次数**：先建目录 `GameUnity/Library/DGame.MergeBoard.WeakNet/`，每档跑 100 步操作、5 次登录、授权有效与过期各 5 次切网（Mid 授权有效跑 60 次，只量 5 次的中位数跳得太大）；另有不加弱网的本机对照（`Local`，同样经过中转），只量操作和登录，不设合格线。预计约 17 分钟（推算），在缺省总期限内，不用带 `-TimeoutSeconds`。机器上有别的门槛或构建在跑时量出的延迟不可信。

```powershell
New-Item -ItemType Directory -Force GameUnity/Library/DGame.MergeBoard.WeakNet | Out-Null
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity -TestFilter "WeakNet"
# 判切网合格线
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity -TestFilter "NetworkSwitchRecoversQuietly("
# 只重量一档（Local、Good、Mid、Poor，后三档各约 4 分钟）；只重量一项时写 "StepTimings(Poor)" 等
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity -TestFilter "Timings(Poor)"
```

每个指标、每个档位各一个文件，重量只覆盖自己那一份：`<指标>-<档位>.txt` 首行是次数、中位数、95 分位、最大值（秒）和量取期间的整机 CPU 平均占用（含其他进程），之后是全部样本和备注；每得到一个样本写一次。指标有 `steps`（落子到确认）、`login`（点“进入游戏”到棋盘可操作）、`switch` 与 `switch-expired`（更换端口并报告网络类型改变，到积压全部确认，授权有效与过期）、`backlog`（首条确认丢失时的积压峰值条数，备注写不点重试多久清空）。量完移走数据并删掉该目录，否则之后的全量门槛也会跑满次数。

联机用例都经中转，`PlayOnline(场景, 档位)` 不传档位时不延迟、不丢包。断网和切网用 `online.Net`：`GoOffline()` 保持断网，`GoOnline()` 放行，`SwitchNetwork()` 更换端口。断线后立即重连，所以断网期间要做操作时先 `online.HoldOffline()`（断开并保持断网），做完再放行。`online.Network` 是客户端看到的网络类型，改了就是切网信号；`online.ClockSkew` 拨快系统时间，配合 `SimulatePause` 模拟后台时长。登录各步的回包：`online.Sending` 在每条消息发出前回调；中转的 `HoldReplies` 扣住全部下行，`LoseReplies()` 让现有连接只收得到断开通知；`online.UseHostName` 改用主机名并替换解析。强退用 `Kill(online)`：丢掉会话，只留那一刻磁盘上的文件（在隔离目录 `online.SaveRoot`），再 `online.Relogin()`；换账号用 `online.UseAccount()`，写档一直失败用 `online.SavesDown`；另一台设备登录并开局两次（可再走一步）用 `online.PlayOnAnotherDevice`，不经中转、不计入收发记录。

换规则的用例（`OnlineMergeBoardTests.Switch`，#307）向真实 Game 交运维命令：`Run-Isolated.ps1` 带 `-Exercise` 时备好玩法目录、候选 `unity-1` 到 `unity-8` 和客户端清单 `unity-next`、`unity-base`，另把原规则打成候选 `unity-base`、放好激活命令，服务一启动就执行它，夹具文件第三行是这个目录。用例写成 `PlayOnline(online => Switching(online, gameplay => ...))`：`gameplay.Begin` 发起只等本用例角色的一批，`Cancel`、`Release` 取消和放行，`Repair` 在放行后再激活同规则的下一个候选，结束或失败时自动撤回原规则。`online.Receipts` 是发出的结清回执，`TamperReceipt`、`TamperRuling`、`LoseRulings` 改写或丢掉它和答复。

### 覆盖范围

该入口复用同一套回环 Fantasy 和 MongoDB 夹具，只跑演练阶段，以 `-m Develop` 启动，GM 联机用例照常可用。编译 Editor 后执行 `DGame.MergeBoard.PlayModeTests`，覆盖 GM 本地存档、首次登录校验与超时重试、断网续玩与重连批量补发，在线、断网续玩和 GM 离线各完成一天订单并领取日奖励换天（领取表现播完前棋盘不可操作，播完后显示新订单与解开的遮罩），以及自动补位：GM 离线棋盘空闲时补满八邻格、拿着棋子时不补、9 与 10 级珠宝盒图标，联机自动补位与点击自动发射器经服务器确认，没有分歧的重连不显示恢复提示；以及棋盘页表现：满级标、发射器角标粒子（手动与自动）、发射器产物落地光环、新棋子图标落地同帧、价格钻石图标（TMP 内嵌精灵）、GM 快捷区文字完整，来源特效：订单可交付特效与按钮跳动（`OrderCardGlowsWhenItBecomesDeliverable`）、礼包发光（`CompleteDayAndClaim`，随换天用例运行）、资源满级光效（`CellMarksAndEmitterEffectsFollowTheBoard`）、奖励弹窗 Timeline 入场、`touch-close` 关闭与播放中被打断（`RewardPopupEntersWithTheSourceTimeline`、`RewardPopupClosesWithTouchClose`、`InterruptingTheRewardTimelineLeavesNothingBehind`）、领取后收起、奖励飞行与遮罩翻开同时播放及飞行中被打断（`ClaimFlightsOverlapTheTouchClose`、`InterruptingClaimFlightsLeavesNothing`）、奖励弹窗按来源 1080 宽适配与日历天数来源 TMP（`RewardPopupMatchesTheSourceLayout`、`RewardPopupCalendarDayIsSourceTmp`）、奖励飞行弹出停顿再沿弧线飞、奖励棋子飞向临时奖励仓（`RewardFlightPopsHoldsThenArcs`、`PieceRewardFliesToTheDepot`）、遮罩翻开帧动画与换天多格同时翻开（`MaskUnlockPlaysTheTableclothFrames`、`DayAdvanceFlipsTheMasksTogether`），以及截图辅助 `CaptureSettled` 等补间与帧动画播完再取帧、超时报出仍在播的目标。联机场景各是一个协程，共用登录、对时与清理的联机夹具。表现兑现、锁格、计时、自动补位时机，订单卡与进度卡的落地时机、处置的兑现，各指令入口的拒绝提示与快照恢复提示的清除，恢复后重建的界面逻辑，以及确认账本由 `GameClientTests` 脱离 Unity 覆盖。所有发现的用例须通过。运行后清理本次夹具并停止隔离进程；MongoDB 数据目录同上（「日志」一条）。服务日志位于 `.agents/runs/merge-authority-*`，Unity 编译和测试结果直接输出到终端：通过时打印“通过 N/N”，带 `-TestFilter` 时再列出全部用例耗时，不带时列最慢 5 条；未通过时先逐行打印 `FAIL <全名>: <首行消息>`（取自 `test status --detail failures`），下面缩进两格跟最多 6 行消息续行（含 Expected / But was，超出时加一行“（另 N 行）”并写出完整结果 `results-1.json` 的路径）和堆栈里前两条 `Assets/` 或 `Assets\` 栈帧，再以一句话的异常结束，可直接用 `-TestFilter` 重跑这些用例。中途 blocked 时不打印 `FAIL` 行：Play 被停掉时已跑完的失败详情在 `results-1.json`；超时、断连或测试状态未知时没有这个文件，Editor 还连得上就用 Unity CLI `test status --detail failures` 看。

## 客户端协议

- 通过 Gate 登录后，`C2G_OpenMergeRequest` 发送实际加载的 `PlayVersion`。首次开局将 `PreviousBranch` 留空。恢复已有会话时，填入需关闭的旧分支。成功响应含分支及完整快照；版本不匹配时只回目标与处置（见下一条）。
- 成功的开局响应另带 `ServerTime`（服务器当前 Unix 秒），供客户端作逻辑时间锚点。
- 版本协商（#291）：开局与续接另报实际装载的 `ReleaseId`、`HostVersion`、`ProtocolVersion`，已下载的候选不算。两种响应的 `PlayVersion` 是实际执行或装载的版本，确认结果属于它；云端目标放在 `Target`（`CSMergeVersionTarget`：目标 `PlayVersion`、`ReleaseId`、`MinHostVersion`、`Generation` 和处置 `Action`）。`Target` 为空或 `Action` 为 `Unknown` 时暂停新开局并提示重试，不当作放行；整版补丁包还要求 `ReleaseId` 非空且 `Generation > 0`，否则同样暂停。规则切换的 `G2C_MergeSwitchNotify`（Game 以 `Game2G_MergeSwitchNotify` 发给 Gate Scene 再转发）与结清回执 `C2G_MergeSettleRequest` 共用 `CSMergeSwitchState`；回执里的确认点和待补上界只是客户端声明，结清与否只看响应的 `MergeSettleDisposition`（个人结清 `SettledAwaitBatch` 与整批放行 `TargetEffective` 分开）。
- 客户端在内存里保留原始序号和指令，同时存在本机（见下面「强退后接着同步」）。第一个序号是快照 `ConfirmedSequence + 1`。在线提交和补发共用 `C2G_MergeCommandRequest` 的 `Commands` 列表，每条 `CSMergeOperation` 带序号、逻辑时间 `LogicalTime`、类型 `Kind`（共享核心 `MergeCommandType` 的整数值）和三个整数参数 `A`、`B`、`C`，参数含义与个数由共享核心按类型定义，客户端编码、Gate、Game 原样透传；签名日的拍照指令另在 `Ink` 带笔迹字节（`ScheduleInk` 格式，空为不带）；回包按输入顺序返回每条拒绝码、领域事件（`CSMergeEvent`，字段同共享规则 `MergeEvent`）和最后一条之后的确认点与摘要。批次确认的 `CSMergeSnapshot` 只填 `ConfirmedSequence` 和 `Digest`，`State` 留空（#531），客户端按原指令本地重放后核对摘要；只有开局与续接快照的 `State` 带完整玩法状态的字节，用 `MergeGame.Restore` 读取。
- 逻辑时间由客户端用开局锚点加本机单调时钟生成，断网期间照常前进，每次打开玩法重新对时。服务端按指令携带的逻辑时间结算：晚于收到时间加容差（GameConfig `CommandTimeToleranceSeconds`）返回 `LogicalTimeAhead`，早于上一条已生效指令返回 `LogicalTimeRegressed`；两者都确认序号、状态不变，客户端重放对不上，按数据不一致走快照恢复。
- 已有规则实现的指令：`Drag`、`TapEmitter`、`SkipCharge`、`ReleaseBubble`、`PopBubble`、`CollectResource`、`Sell`、`Delete`、`Undo`、`StoreToBag`、`TakeFromBag`、`ExpandBag`、`ClaimReward`、`DeliverOrder`、`ClaimDayReward`、`AutoEmit`（无参数）、`BuyStamina`（体力商品 ID）、`SettleShop`（无参数）、`BuyShelfPiece`（货架版本、格下标）、`RefreshShelf`（货架版本）、`RecordSchedulePhoto`（经营日、选项，签名日另带 `Ink`）、`ClaimAssistBox`（无参数），以及 GM 指令 `GmPutPiece`、`GmStoreReward`、`GmAddAssistStars`（颗数）。参数按 `MergeCommand` 工厂方法依次放在 `A`、`B`、`C`：`TakeFromBag` 为背包位置、目标格（`-1` 为行优先第一个空格），`DeliverOrder` 为订单 ID，`GmPutPiece` 为格子（`-1` 为行优先第一个空格）、棋子 ID、是否气泡（0 或 1），`GmStoreReward` 为棋子 ID，其余见共享核心工厂方法。一批最多 `MergeGame.MaxCommandsPerBatch` 条，超出返回 `InvalidSequence`；一批至多 `ScheduleInk.MaxPerBatch`（1）条带笔迹的指令，客户端取批时遇到下一条就截断，Game 按 `ScheduleInk.FitsBatch` 准入，不满足时返回 `UnsupportedCommand`，不确认序号、不改存档。
- GM 生成是普通的批同步指令：客户端本地照常执行并上报，服务端只在开发环境的回环服务（启动参数 `-m Develop`，`Host.CommandLineOptions.RuntimeMode`，且 `TbFuncParamConfig.InviteOnly` 为 false）用同一套规则结算；其余环境返回 `GmNotAllowed` 并确认序号，客户端重放对不上，按数据不一致走快照恢复。客户端入口是 GM 面板的快捷项（GM 配置表 `merge_put`、`merge_store`、`merge_put_orders`、`merge_assist`），所有包都注册：登录页与离线棋盘的 GM 入口由 `ClientGM.EntryEnabled` 控制，在线棋盘只在 `ClientGM.OnlineAllowed`（开发包且非内测）时接受。未知类型、带了多余参数或笔迹不合法（`MergeCommand.TryCreate` 不通过）时返回 `UnsupportedCommand`，不确认序号、不改存档。
- `SequenceGap` 返回 `ExpectedSequence`。规则拒绝也会持久化并确认序号。一批只写一次存档，写档失败返回 `SaveUnavailable` 且整批不确认，客户端用原序号重发。同一分支内最近 `MaxCommandsPerBatch`（64）条已确认序号重发会返回原确认，批次内已确认的前缀也可安全重发；更早的序号返回 `BranchClosed`，客户端握手后按快照恢复。客户端按分支与确认序号关联待确认记录，忽略迟到的确认。
- `MergeGame.ComputeStateDigest(confirmedSequence)` 将确认序号、玩法版本和完整玩法状态（存档字节）一起写入摘要。断线后已有棋盘可继续接收本地操作。恢复时校验服务器完整快照，丢失响应可以用同一旧分支重试。客户端先核对已确认前缀，再补发余下原序号。发生逻辑分歧时以服务器快照恢复，从其确认序号的下一号继续。
- Fantasy 的 `ErrorCode` 表示 RPC 层错误。成功传输后检查业务 `Status`，业务成功时开局与续接读取快照，批次确认读取确认点和摘要。旧分支提交返回 `BranchClosed`。数据库读写失败或 Gate 转发超时、断开时返回 `SaveUnavailable`，客户端保留当前原始待确认指令。
- 客户端自动续传（#523），都用原序号，期间新操作照常排队：第一次确认超时（8 秒）立即在原连接上重发，同一连接再次超时则断开重连；回错误、`SaveUnavailable` 或确认不完整时按 1、2、4、8、15 秒（之后固定 15 秒）重发，确认成功或点“重试”后从头算；`UnsupportedCommand`、`InvalidSequence` 不重发，重新开局、按快照恢复并提示重做；局内重新开局失败继续自动重连。离线期间别的设备开局过两次以上时，带旧分支的续接回 `BranchClosed`，客户端立即改以空分支开局，照样核对前缀：对得上接着发，对不上按快照恢复并提示重做；开局回 `NotAuthenticated` 时断开并重新认证。版本处置、授权被拒和顶号不自动重试。
- 安静重连（#524）：客户端每 0.5 秒看一次系统网络类型，Wi-Fi 与移动网络互变、从无网变为有网，或后台满 5 秒回来时，断开旧连接立即重连。断线后第一轮不等间隔（局内重新开局途中断线也一样），之后每轮隔 3 秒；重连途中又有信号时放弃这一轮立即重来。握手后已确认前缀一致就接着补发，界面不重建；前缀对不上或有分歧才按快照恢复。
- 强退后接着同步（#526）：有待确认指令时，`MergeBacklogStore` 把已确认状态、确认点、摘要、玩法版本和指令原文写到 `<persistentDataPath>/Backlog/`，按环境、账号（摘要）和区服分文件，每 0.5 秒合并写一次，切后台和会话释放时立即写完，全部确认后删除。冷登录（`PreviousBranch` 为空）取得快照后先读这个文件，再走和重连相同的前缀核对，余下的在新分支上按原序号发送；对不上、玩法版本不同或文件损坏时放弃。文件一时读不出（被占用、没有权限）时约 1 秒内重试几次；仍读不出就按服务器进度进入并提示重做，文件留着，有新操作后才覆盖，没有新操作就退出时下次登录再读。本次登录成功过的口令重新认证又被明确拒绝时删除该账号的文件。
