# 二合玩法 Headless 验证

使用 .NET 10 SDK，从仓库根目录执行。摘要写入标准错误流，JSON 写入标准输出流。`dotnet run` 不加 `--nologo`，它会被当作程序参数（退出码 2）。

```powershell
dotnet build GameHeadless --nologo
dotnet run --project GameHeadless --no-build > merge-report.json
dotnet run --project GameHeadless --no-build -- --replay merge-report.json > merge-replay.json
```

预设场景 `merge-once` 用正式配置开局：按格子下标取第一对都在普通格、可以合成的同 ID 棋子，提交两次（第二次返回 `EmptySource`），再合成此时棋盘上的下一对，然后提交一条逻辑时间倒退的指令（`LogicalTimeRegressed`，状态不变）。指令序号为 1、2、3、5，序号 4 留给服务端权威验收的“时间超前”用例。之后是生产指令（序号 6 起）：继续合成直到棋盘上有手动发射器（最多 8 步），点它 3 次，再各提交一条跳过充能、收取、释放气泡、戳破气泡和领取；正式配置下这五条被拒绝，用来核对每种指令在各端得到同一结果。然后先合成一次腾出空格，后续 GM、处置、订单步骤都复用这一格（行优先第一个空格）。接着是自动补位：用 `GmPutPiece` 摆出编号最小的自动发射器（正式配置为 804），放在八邻有空格、自身和八邻都不是那一格的空格上（没有时先按格子下标在那一格之后最多合成 3 次腾格，仍没有则报错），提交一次 `AutoEmit` 补满八邻空格（产物来源为发射器格），再提交一次被拒绝 `NothingToEmit`；自动发射器不可处置、不能入包，之后一直占格。再用 GM 指令（`GmPutPiece`、`GmStoreReward`）生成一个气泡和一件临时奖励仓棋子，走通释放、收取、领取的成功路径。然后买两次体力（`BuyStamina`，正式配置下第一次免费、第二次扣第一档钻石价）。结尾是处置与背包：在腾出的那一格用 GM 指令摆出可出售、可删除的棋子，依次出售 → 撤销 → 入包 → 出包 → 扩容、对出售棋子用删除（`CannotDispose`）、再出售，然后入包一个棋子、删除 → 撤销 → 删除，此时背包里留一个棋子、撤销记录是最后一次删除。最后是订单与换天：用 GM 指令摆出第 1 天每单要的棋子（每单最后一个留在棋盘，其余入包），逐单交付后领取日奖励，换天后再交付第 1 天的订单（`OrderNotFound`）、再领取一次（`DayRewardNotReady`），结束时是第 2 天。报告逐步记录棋盘、格子状态、资源、经营日、订单完成情况、临时奖励仓、背包、存档字节、状态摘要和领域事件。`--from-state <文件>` 从宿主给出的开局存档（Base64）生成同一场景，并把脚本试玩换成固定时间变体（见下），供 `GameServer/Tests/MergeAuthority` 逐条比对。

规则配置由 `MergeRuleTables` 从服务端 Luban 生成代码和 `GameServer/Configs/Binary` 的 bin 产物转换成共享核心的 `MergeRules`，与服务端编译同一份取表文件；一行 Luban 到一行规则的转换在 `MergeRuleRows`，客户端、服务端和 Headless 编译同一份。缺表、行数不对、缺行、缺字段、数值超出范围或坏引用时逐条打印缺项（如 `MissingTable TbGameConfig`）并以退出码 `2` 停止装配。

每次运行还会执行两组固定用例，结果写入报告并参与回放比较，不一致时作为首条差异：

| 报告字段 | 内容 | 场景名 |
|---|---|---|
| `ruleCases` | 受控配置的棋盘规则，预期按 spec 手工推导（`RuleCases.cs`） | `drag-move-swap`、`drag-merge`、`drag-bubble`、`mask-unlock`、`reward-mask`、`half-mask-merge`、`day-mask-opening`、`logical-time`、`state-roundtrip`、`random-stream`、`command-parameter-counts` |
| `ruleCases` | 受控配置的生产规则：发射器、体力、气泡、资源棋子、临时奖励仓（`ProductionCases.cs`） | `emitter-tap`、`emitter-reject`、`emitter-bag`、`emitter-layers`、`emitter-depleted`、`skip-charge`、`stamina-recover`、`bubble-drop`、`bubble-release-pop`、`bubble-expire`、`collect-resource`、`claim-reward`、`offline-settle`、`production-roundtrip`、`gm-generate` |
| `ruleCases` | 受控配置的处置与背包规则：出售、删除、撤销、入包、出包、扩容；格子准入按格子状态表（正式表与受控表）放行激活、处置、入包及跳过充能报价，新棋子只落空格（`DisposalCases.cs`） | `dispose-sell-delete`、`dispose-undo`、`bag-store-take`、`bag-expand`、`disposal-roundtrip`、`cell-access-follows-tables`、`placement-only-empty-cells`、`cell-access-skip-charge-delete` |
| `ruleCases` | 受控配置的订单与经营日规则：交付订单、领取日奖励换天、订单进度查询（`OrderCases.cs`） | `order-deliver-board`、`order-deliver-bag`、`order-short`、`order-locked-cells`、`order-repeat`、`day-claim-early`、`day-advance`、`day-last`、`order-roundtrip`、`order-progress` |
| `ruleCases` | 受控配置的明星日程：第 1–4 个日程日各一组成功（订单未完成、未拍照时领取被拒，拍照后可领取，领取换天、照片转收藏，拍照后与领取后存读档往返一致，第 3 天带手写笔迹）；拍照七种拒绝（经营日不是当天、当天没有日程、订单未完成、当天已有照片 → `ScheduleNotReady`；选项不在表里、签名日缺笔迹、非签名日带笔迹 → `InvalidPhotoChoice`）；读档六种照片不一致（缺照片、顺序错、选项不在表、笔迹有无不符、订单未完成却有当天照片、多余照片）；笔迹格式、构造异常文案与规则 / 指令版本（`ScheduleCases.cs`） | `schedule-day1`–`schedule-day4`、`schedule-photo-*`（7 条）、`schedule-restore-*`（6 条）、`schedule-ink-format` |
| `ruleCases` | 受控配置的自动发射器：自动补位（八邻空格按 X、Y 补满与体力、充能与离线、多发射器先后与随机流、格子准入、“有可补位的自动发射器”查询与指令结果一致），点击与跳过充能，发射器耗尽保留格子状态（`AutoEmitterCases.cs`） | `auto-emitter-fill`、`auto-emitter-charge`、`auto-emitter-order`、`auto-emitter-cell-access`、`auto-emitter-query`、`auto-emitter-manual`、`auto-emitter-skip-charge`、`emitter-depleted-keeps-state` |
| `ruleCases` | 受控配置的买体力：首次免费后按阶梯扣钻、末档封顶，业务日重置（开局在负数区），拒绝顺序（商品不存在 → 钻石不足 → 体力已达上限），存档恢复校验，下一个业务日起点查询（`ShopCases.cs`） | `shop-stamina-free-then-steps`、`shop-stamina-daily-reset`、`shop-stamina-cap-rejected`、`shop-stamina-no-diamond-rejected`、`shop-stamina-no-diamond-before-cap`、`shop-stamina-unknown-product-rejected`、`shop-stamina-bad-save-rejected`、`shop-next-business-day-start` |
| `ruleCases` | 受控配置的货架：商城结算的拒绝顺序（货架未解锁 → 无需结算），按订单缺口生成（第 0 格只差一个、互不重复、每格可售、剩余等于限购），卖低一级与低一级不存在或不可售时卖本级，没有缺口时取兜底池，离线跨多个刷新点只生成一次，存档恢复校验；买货架棋子（首购折扣价 `max(1, 原价 × 折扣 / 10000)` 向下取整、第二次原价、棋子进临时奖励仓）与付费刷新（10、20、30、50 末档封顶，版本加 1、刷新点不变）的成功与每种拒绝（货架未解锁 → 货架已变化 → 商品不存在 → 已售罄 → 钻石不足），在售查询；逐格内容是固定种子的实测值（`ShelfCases.cs`） | `shop-shelf-locked-before-unlock-day`、`shop-shelf-generates-from-order-gaps`、`shop-shelf-sells-lower-level`、`shop-shelf-fallback-when-no-gap`、`shop-settle-refreshes-once-after-long-offline`、`shop-settle-nothing-rejected`、`shop-shelf-bad-save-rejected`、`shop-shelf-buy-discount-first-only`、`shop-shelf-sold-out-rejected`、`shop-shelf-stale-revision-rejected`、`shop-shelf-bad-slot-rejected`、`shop-shelf-no-diamond-rejected`、`shop-shelf-buy-and-refresh-locked-before-unlock-day`、`shop-shelf-expired-rejected`、`shop-shelf-never-generated-rejected`、`shop-shelf-paid-refresh-steps`、`shop-shelf-on-sale-query` |
| `configurationCases` | 规则配置装配的缺项报告，含明星日程表缺表与六种行错误（`ConfigurationCases.cs`） | `config-*`（日程表为 `config-schedule-*`） |

报告的 `playthrough` 是脚本试玩 `orders-3days`（`OrderPlaythrough.cs`；选步在 `GameUnity/Assets/Tests/PlayMode/ProductionStepPicker.cs`，与 PlayMode 联机纯生产用例编译同一份）：正式配置、棋盘表的固定种子、不用 GM 指令，按固定优先级（领取日奖励 → 交付 → 合成 → 领取临时奖励仓 → 收取资源 → 点发射器 → 满盘时处置）连续完成前 3 个经营日并领取日奖励。逐步记录拒绝原因、事件（交付扣了哪些格子和背包位、换天解开了哪些遮罩）和状态摘要，`days` 按经营日汇总操作数、体力消耗、合成、产出、交付、逻辑时间和解开的遮罩格，摘要打印在标准错误流。没有完成 3 天、出现任何拒绝或指令里有 GM 类型时作为首条差异。

固定时间变体 `orders-3days-fixed`（`--from-state` 时使用）从给定开局存档出发，全部指令取开局逻辑时间，选步优先级不变；没有可做的事、需要等待充能或体力恢复时停下，把原因（`stalled`）作为首条差异，不推进时间。固定时间的原因：服务器拒绝晚于“收到时间 + 容差”的逻辑时间，原脚本每步推进 1 秒，3 天的指令无法在容差内交给服务端权威验收 `ProductionOnlyThreeDays`。正式配置下它的前 180 条与 `orders-3days` 的指令序列逐条相同（3 天），只有逻辑时间不同；到第 4 个经营日（货架解锁日）后再接两条：商城结算、买货架棋子（当前价最低、下标最小的一格），供服务端权威验收这两条指令。

`--replay` 使用报告里的开局存档和带序号、逻辑时间的指令重新执行，并比较版本、逐条结果、完整状态、事件和场景指标；脚本试玩同样按记录的指令重新执行，比较逐条结果、事件、摘要和每日指标。通过退出码为 `0`，首条差异退出码为 `1`，参数或报告无法读取时退出码为 `2`。

## 候选快测

上面的命令只测本工程编译的默认产物。服务端玩法候选用下面两条，从候选目录装载实际 DLL 和表，经服务端同一个契约（`GameplayContract`）执行；规则与协议以候选为准，任何文件都不会从本工程补：

```powershell
dotnet run --project GameHeadless --no-build -- --candidate <候选目录> --report <报告文件>
dotnet run --project GameHeadless --no-build -- --candidate <同候选目录> --replay <同报告文件>
```

候选由 `Tools/BuildTools/Build-GameplayCandidate.ps1` 打包：不可变目录，含 `gameplay/`（模块）、`config/`（服务端 Binary）和签名清单 `candidate.json`（字段见 `CandidateManifest.cs`，与客户端补丁清单同名同义）。清单沿用补丁的签名信封和密钥，接收方用 `Tools/BuildTools/Patch/patch-signing.public.xml` 验签；候选只走运维本机目录，不经补丁源。

快测先把候选（和基线）全部校验完再装载，然后执行预设场景 `merge-once`：连续执行一次、逐条存档恢复再执行一次，两次必须相同，并要求覆盖合成成功与拒绝、发射、交付与重复交付、领取与重复领取。报告记录候选身份、实际装载的 DLL 摘要与 MVID、规则与配置摘要、输入指纹和逐条结果；重放时逐项核对，只有通过才写报告。它是独立进程，只读候选目录、只写报告，不碰运行中的服务和活动版本。

| 可选参数 | 作用 |
|---|---|
| `--baseline <当前版本的候选目录>` | 两版执行同一输入并做双向恢复：候选读回当前版本每一步存档，从中途接手执行；当前版本读回候选的每一步新进度，再继续执行一条。跨版比较存档字节（完整业务状态），不比摘要。用它写的报告重放时也要给同一基线 |
| `--client-release <release.json>` | 与 B2 客户端签名清单核对渠道、环境、PlayVersion、Outer 协议和最低宿主 |
| `--known-generation <n>` | 已知最高代次，更低的候选按过期拒绝 |
| `--channel`、`--environment`、`--public-key` | 接收方的渠道、环境和验签公钥 |

| 退出码 | 含义（`CandidateFailure`） |
|---|---|
| 0 | 通过 |
| 1 | 结果与报告不同，或固定场景没有覆盖到要求的结果 |
| 2 | 用法错误，或文件读写不了 |
| 10 Content | 缺文件、多文件、长度或摘要不符、清单字段不合法 |
| 11 Source | 验签失败、不是服务端候选、错渠道或环境 |
| 12 Stale | 代次低于已知最高代次 |
| 13 Host | 服务端宿主契约、二合协议或客户端宿主不符 |
| 14 Dependency | 缺依赖、依赖版本或程序集不对 |
| 15 Load | 装载或装配异常，含坏表 |
| 16 Version | 实际执行的 PlayVersion、执行诊断或 DLL 与清单不符，或与客户端规则不同 |
| 17 Restore | 候选不能恢复当前存档，或当前版本不能恢复候选的新进度 |
| 18 Report | 报告不属于这份候选或基线，或报告里的输入被改 |

打包脚本用同一组退出码，失败时不留候选目录。准入、回放和三类样本（兼容修复、规则变更、不能恢复）的用例是 `dotnet run --project GameServer/Tests/GameplayCandidateCheck`，约 50 秒，不需要数据库；同 PlayVersion、实现可辨认的模块用 `dotnet build GameServer/Server/Gameplay -p:GameplayTestVariant=true` 得到。它还把同一批输入写给 Unity 同源回放用例 `GameplayCandidateReplayTests`（EditMode，按类名运行，对照用例应有 `base`、`fix`、`rules` 三条；没有这批输入时不生成，只剩不涉及候选的 `FormalTablesReplayTheSame`）。Editor 域重载后才会重新列出用例，写好输入后先重编译再运行。

## 共享核心接口

规则位于 Unity 自动加载的内嵌包 `GameUnity/Packages/com.dgame.shared-gameplay`。Headless 通过 `GameShared/GameShared.csproj` 编译同一批源文件。宿主用 `MergeGame.Create`（按表开局）或 `MergeGame.Restore`（读存档）得到玩法实例，通过 `MergeGame.Submit(指令, 序号, 逻辑时间, allowGm)` 执行（`allowGm` 默认 false，GM 指令被拒绝为 `GmNotAllowed`；Headless 回放、GM 离线棋盘和开发环境的服务器传 true）并从返回的 `MergeOutcome` 取拒绝原因和事件，通过 `MergeGame.State`（`IMergeQuery`）查询，通过 `MergeGame.Project(逻辑时间)` 取结算到某一时间的只读结果。释放气泡和跳过充能的钻石价用 `MergeGame.BubbleReleasePrice`、`MergeGame.SkipChargePrice` 查询（不可释放、不可跳过时为 -1，跳过充能同样经格子准入），背包扩下一格的钻石价用 `MergeGame.BackpackExpandPrice` 查询，体力商品的当前价、是否免费和划线原价用 `MergeGame.StaminaOffer`（须传结算到当前时间的状态，即 `MergeGame.Project`），业务日序号用 `MergeGame.BusinessDay`，下一个业务日起点（阶梯回第一档的时刻）用 `MergeGame.NextBusinessDayStart`。货架是否已解锁用 `MergeGame.IsShelfUnlocked`，是否过期（需要商城结算 `MergeCommand.SettleShop()`）用 `MergeGame.IsShelfExpired`（同样传 `MergeGame.Project` 的结果），刷新点序号与下一个刷新点用 `MergeGame.ShelfRefreshPoint`、`MergeGame.NextShelfRefreshTime`，6 格内容取 `IMergeQuery.ShelfPieces`、`ShelfRemaining`、`ShelfFirstDiscounts`，每格当前价与是否打折用 `MergeGame.ShelfSlotPrice`，付费刷新当前价用 `MergeGame.ShelfRefreshPrice`，某棋子是否在售（下标最小的一格、当前价、货架版本）用 `MergeGame.TryFindShelfSale`，买和付费刷新提交 `MergeCommand.BuyShelfPiece(货架版本, 格下标)`、`MergeCommand.RefreshShelf(货架版本)`，棋子的低一级用 `MergeRules.LowerLevelOf`。当天的订单序列取 `MergeRules.Days[经营日 - 1].OrderIds`，各单是否完成和日奖励能否领取取 `IMergeQuery.OrderDone`、`DayRewardReady`，订单每个需求项已有多少棋子、够不够交付整单用 `MergeGame.OrderProgress` 查询。一格的棋子现在能做什么用格子准入查询 `MergeCellAccess.CanActivate`、`CanDispose`、`CanDrag`、`CanMerge`（源格拖到目标格会合成）、`CanSubmitOrder`，指令处理器的准入走同一段判定；有没有可补位的自动发射器用 `MergeCellAccess.CanAutoEmit(规则, MergeGame.Project(当前逻辑时间))` 查询，为真 ⇔ 同一状态提交自动补位（`MergeCommand.AutoEmit()`）被接受，否则拒绝 `NothingToEmit`；某种格子状态的单个开关用 `MergeCellAccess.Allows(规则, 格子状态, CellAction)` 查询（读格子状态表）。新棋子只落空格，落点判定是核心内部实现。纯生产选步和局面查找（`FirstMerge`、`FirstManualEmitter`）在 `ProductionStepPicker.cs`，与 PlayMode 用例共用。指令执行前的时间结算入口是 `MergeGame.Settle`，随机流用 `MergeRandom.ForCommand(种子, 序号)` 派生。
