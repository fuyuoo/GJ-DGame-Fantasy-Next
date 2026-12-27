# 二合玩法 Headless 验证

使用 .NET 10 SDK，从仓库根目录执行。摘要写入标准错误流，JSON 写入标准输出流。`dotnet run` 不加 `--nologo`，它会被当作程序参数（退出码 2）。

```powershell
dotnet build GameHeadless --nologo
dotnet run --project GameHeadless --no-build > merge-report.json
dotnet run --project GameHeadless --no-build -- --replay merge-report.json > merge-replay.json
```

预设场景 `merge-once` 用正式配置开局：按格子下标取第一对都在普通格、可以合成的同 ID 棋子，提交两次（第二次返回 `EmptySource`），再合成此时棋盘上的下一对，然后提交一条逻辑时间倒退的指令（`LogicalTimeRegressed`，状态不变）。指令序号为 1、2、3、5，序号 4 留给服务端权威验收的“时间超前”用例。之后是生产指令（序号 6 起）：继续合成直到棋盘上有手动发射器（最多 8 步），点它 3 次，再各提交一条跳过充能、收取、释放气泡、戳破气泡和领取；正式配置下这五条被拒绝，用来核对每种指令在各端得到同一结果。然后先合成一次腾出空格，后续 GM、处置、订单步骤都复用这一格（行优先第一个空格）。接着是自动补位：用 `GmPutPiece` 摆出编号最小的自动发射器（正式配置为 804），放在八邻有空格、自身和八邻都不是那一格的空格上（没有时先按格子下标在那一格之后最多合成 3 次腾格，仍没有则报错），提交一次 `AutoEmit` 补满八邻空格（产物来源为发射器格），再提交一次被拒绝 `NothingToEmit`；自动发射器不可处置、不能入包，之后一直占格。再用 GM 指令（`GmPutPiece`、`GmStoreReward`）生成两个气泡和一件临时奖励仓棋子，走通戳破、释放、收取、领取的成功路径。然后买两次体力（`BuyStamina`，正式配置下第一次免费、第二次扣第一档钻石价）。再各提交一条造型机、磁铁指令，源格不是道具，都被拒绝；然后收掉那一格的资源棋子，用 GM 指令换成造型机，用在第一个有效、且产物正好填满被扣格子的落点（没有则报错）；再换成磁铁，用 GM 指令给棋盘上一件没留给订单的产品配一件同款，吸到原来那件上。结尾是处置与背包：在腾出的那一格用 GM 指令摆出可出售、可删除的棋子，依次出售 → 撤销 → 入包 → 出包 → 扩容、对出售棋子用删除（`CannotDispose`）、再出售，然后入包一个棋子、删除 → 撤销 → 删除，此时背包里留一个棋子、撤销记录是最后一次删除。最后是订单与换天：用 GM 指令摆出第 1 天每单要的棋子（每单最后一个留在棋盘，其余入包），逐单交付后领取日奖励，换天后再交付第 1 天的订单（`OrderNotFound`）、再领取一次（`DayRewardNotReady`），结束时是第 2 天。报告逐步记录棋盘、格子状态、资源、经营日、订单完成情况、临时奖励仓、背包、存档字节、状态摘要和领域事件。`--from-state <文件>` 从宿主给出的开局存档（Base64）生成同一场景，并把脚本试玩换成固定时间变体（见下），供 `GameServer/Tests/MergeAuthority` 逐条比对。

规则配置由 `MergeRuleTables` 从服务端 Luban 生成代码和 `GameServer/Configs/Binary` 的 bin 产物转换成共享核心的 `MergeRules`，与服务端编译同一份取表文件；一行 Luban 到一行规则的转换在 `MergeRuleRows`，客户端、服务端和 Headless 编译同一份。缺表、行数不对、缺行、缺字段、数值超出范围或坏引用时逐条打印缺项（如 `MissingTable TbGameConfig`）并以退出码 `2` 停止装配。

每次运行还会执行两组固定用例，结果写入报告并参与回放比较，不一致时作为首条差异：

| 报告字段 | 内容 | 场景名 |
|---|---|---|
| `ruleCases` | 受控配置的棋盘规则，预期按 spec 手工推导（`RuleCases.cs`） | `drag-move-swap`、`drag-merge`、`drag-bubble`、`mask-unlock`、`reward-mask`、`half-mask-merge`、`day-mask-opening`、`logical-time`、`state-roundtrip`、`random-stream`、`command-parameter-counts` |
| `ruleCases` | 受控配置的生产规则：发射器、体力、气泡、资源棋子、临时奖励仓（`ProductionCases.cs`） | `emitter-tap`、`emitter-reject`、`emitter-bag`、`emitter-layers`、`emitter-depleted`、`skip-charge`、`stamina-recover`、`bubble-drop`、`bubble-release-pop`、`bubble-pop-gold`、`collect-resource`、`claim-reward`、`offline-settle`、`production-roundtrip`、`gm-generate` |
| `ruleCases` | 受控配置的处置与背包规则：出售、删除、撤销、入包、出包、扩容；格子准入按格子状态表（正式表与受控表）放行激活、处置、入包及跳过充能报价，新棋子只落空格；道具棋子（`DisposalCases.cs`） | `dispose-sell-delete`、`dispose-undo`、`bag-store-take`、`bag-expand`、`disposal-roundtrip`、`cell-access-follows-tables`、`placement-only-empty-cells`、`cell-access-skip-charge-delete`、`tool-piece` |
| `ruleCases` | 受控配置的订单与经营日规则：交付订单、领取日奖励换天、订单进度查询（`OrderCases.cs`） | `order-deliver-board`、`order-deliver-bag`、`order-short`、`order-locked-cells`、`order-repeat`、`day-claim-early`、`day-advance`、`day-last`、`order-roundtrip`、`order-progress` |
| `ruleCases` | 受控配置的在场与候场、追加单、可变需求、按等级算金币、订单保留（`OrderRuleCases.cs`） | `order-active-window`、`order-after`、`order-first-need`、`order-gold-by-level`、`order-reservation` |
| `ruleCases` | 受控配置的最后一天：有日程和没有日程各一组，领取后全部完成、存读档往返、之后哪些操作照常或被拒（`FinalDayCases.cs`） | `day-final-claim` |
| `ruleCases` | 受控配置的教学保底：开局教学合成反向、首件固定（`TeachingCases.cs`） | `opening-merge-reverse`、`first-emission` |
| `ruleCases` | 受控配置的明星日程：第 1–4 个日程日各一组成功（订单未完成、未拍照时领取被拒，拍照后可领取，领取换天、照片转收藏，拍照后与领取后存读档往返一致，第 3 天带手写笔迹）；拍照七种拒绝（经营日不是当天、当天没有日程、订单未完成、当天已有照片 → `ScheduleNotReady`；选项不在表里、签名日缺笔迹、非签名日带笔迹 → `InvalidPhotoChoice`）；读档六种照片不一致（缺照片、顺序错、选项不在表、笔迹有无不符、订单未完成却有当天照片、多余照片）；笔迹格式、构造异常文案与规则 / 指令版本（`ScheduleCases.cs`） | `schedule-day1`–`schedule-day4`、`schedule-photo-*`（7 条）、`schedule-restore-*`（6 条）、`schedule-ink-format` |
| `ruleCases` | 受控配置的自动发射器：自动补位（八邻空格按 X、Y 补满与体力、充能与离线、多发射器先后与随机流、格子准入、“有可补位的自动发射器”查询与指令结果一致），点击与跳过充能，发射器耗尽保留格子状态（`AutoEmitterCases.cs`） | `auto-emitter-fill`、`auto-emitter-charge`、`auto-emitter-order`、`auto-emitter-cell-access`、`auto-emitter-query`、`auto-emitter-manual`、`auto-emitter-skip-charge`、`emitter-depleted-keeps-state` |
| `ruleCases` | 受控配置的买体力：首次免费后按阶梯扣钻、末档封顶，业务日重置（开局在负数区），拒绝顺序（商品不存在 → 钻石不足 → 体力已达上限），存档恢复校验，下一个业务日起点查询（`ShopCases.cs`） | `shop-stamina-free-then-steps`、`shop-stamina-daily-reset`、`shop-stamina-cap-rejected`、`shop-stamina-no-diamond-rejected`、`shop-stamina-no-diamond-before-cap`、`shop-stamina-unknown-product-rejected`、`shop-stamina-bad-save-rejected`、`shop-next-business-day-start` |
| `ruleCases` | 受控配置的货架：商城结算的拒绝顺序（货架未解锁 → 无需结算），按订单缺口生成（第 0 格只差一个、互不重复、每格可售、剩余等于限购），卖低一级与低一级不存在或不可售时卖本级，没有缺口时取兜底池，离线跨多个刷新点只生成一次，存档恢复校验；买货架棋子（首购折扣价 `max(1, 原价 × 折扣 / 10000)` 向下取整、第二次原价、棋子进临时奖励仓）与付费刷新（10、20、30、50 末档封顶，版本加 1、刷新点不变）的成功与每种拒绝（货架未解锁 → 货架已变化 → 商品不存在 → 已售罄 → 钻石不足），在售查询；逐格内容是固定种子的实测值（`ShelfCases.cs`） | `shop-shelf-locked-before-unlock-day`、`shop-shelf-generates-from-order-gaps`、`shop-shelf-sells-lower-level`、`shop-shelf-fallback-when-no-gap`、`shop-settle-refreshes-once-after-long-offline`、`shop-settle-nothing-rejected`、`shop-shelf-bad-save-rejected`、`shop-shelf-buy-discount-first-only`、`shop-shelf-sold-out-rejected`、`shop-shelf-stale-revision-rejected`、`shop-shelf-bad-slot-rejected`、`shop-shelf-no-diamond-rejected`、`shop-shelf-buy-and-refresh-locked-before-unlock-day`、`shop-shelf-expired-rejected`、`shop-shelf-never-generated-rejected`、`shop-shelf-paid-refresh-steps`、`shop-shelf-on-sale-query` |
| `ruleCases` | 受控配置的道具棋子：不能移动、交换、合成，别的棋子能与它交换（`ToolCases.cs`） | `tool-not-draggable` |
| `ruleCases` | 受控配置的星风造型机：范围裁切、订单保留与不吸入的棋子、预算与降级、扣件、溢出落位和拒绝；每一步先预览再执行，两者须一致（`ToolWindCases.cs`） | `tool-wind-area`、`tool-wind-reserve`、`tool-wind-budget`、`tool-wind-cost`、`tool-wind-rejected`、`tool-wind-overflow` |
| `ruleCases` | 受控配置的爱心磁铁：单磁铁、双磁铁、磁力龙卷的逐轮配对与订单保留、奇数留件、两种叠放、等距时的先后、不解遮罩不掉落和拒绝；同样先预览再执行（`ToolMagnetCases.cs`） | `tool-magnet-single`、`tool-magnet-double`、`tool-magnet-storm`、`tool-magnet-quiet`、`tool-magnet-order`、`tool-magnet-rejected` |
| `ruleCases` | 受控配置的蝴蝶发夹：选单次序、跨级上限、指定订单与材料，双蝶的名额、整单回退与落点分散，蝶加造型机的选区与落位，蝶加磁铁的选材与合成，补出触发等级也不开升级派对，哪些棋子不能用，各种拒绝原因；同样先预览再执行（`ToolButterflyCases.cs`） | `tool-butterfly-single`、`tool-butterfly-double`、`tool-butterfly-wind`、`tool-butterfly-magnet`、`tool-butterfly-no-party`、`tool-butterfly-protected`、`tool-butterfly-rejected` |
| `ruleCases` | 受控配置的升级派对：触发等级取两组、每级一次、跨天和存读档保留，不触发的操作（含磁铁合出、造型机换来触发等级），升级范围与订单保留、短链封顶、没有目标，先掉落后派对，存档恢复校验（`PartyCases.cs`） | `party-trigger`、`party-quiet`、`party-tools-quiet`、`party-upgrade`、`party-after-drop`、`party-bad-save-rejected` |
| `ruleCases` | 道具预览的内容：造型机、磁铁、蝴蝶的九种效果各一例，预览的逐轮配对、补件、卷入、扣件、产物和总价值与执行后的事件分别写死，预览不改状态；无效时哪些字段为空（`ToolPreviewCases.cs`） | `tool-preview-details` |
| `ruleCases` | 受控配置的粉丝应援：攒星与换天、首盒、发射器的链、后续礼盒、发放次序（满盘、剩 2 格、充足）、四类拒绝、GM 加星（`AssistCases.cs`） | `assist-stars`、`assist-first-box`、`assist-chains`、`assist-later-box`、`assist-placement`、`assist-rejected`、`assist-gm` |
| `ruleCases` | 与策划版逐项比对，预期来自导出的数据，见[策划版规则对照](#策划版规则对照)（`PlannerParity/PlannerParityCases.cs`） | `planner-random-stream`、`order-planner-parity`、`planner-parity-finds-cell`、`tool-planner-parity`、`tool-butterfly-parity`、`party-planner-parity`、`assist-planner-parity` |
| `configurationCases` | 规则配置装配的缺项报告，含明星日程表缺表与六种行错误、应援配置表的字段错误与配置版本（`ConfigurationCases.cs`） | `config-*`（日程表为 `config-schedule-*`，应援配置表为 `config-assist-*`） |

报告的 `playthrough` 是脚本试玩 `orders-6days`（`OrderPlaythrough.cs`；选步在 `GameUnity/Assets/Tests/PlayMode/ProductionStepPicker.cs`，与 PlayMode 联机纯生产用例编译同一份）：正式配置、棋盘表的固定种子、不用 GM 指令，按固定优先级（领取日奖励 → 交付在场订单 → 合成 → 领取临时奖励仓 → 收取资源 → 点发射器 → 满盘时处置）完成全部 6 个经营日并领取日奖励，最后一天领取后全部完成。留给在场订单的棋子不拿去合成，发射器先点能补上缺件的（`MergeOrders.Reserve`）：双需求订单靠这两条凑齐。没有可做的事时等到下一次充能或体力恢复。逐步记录拒绝原因、事件（交付扣了哪些格子和背包位、换天解开了哪些遮罩）和状态摘要，`days` 按经营日汇总操作数、体力消耗、合成、产出、交付、逻辑时间、解开的遮罩格和触发升级派对的等级，摘要打印在标准错误流。没有完成 6 天、出现任何拒绝或指令里有 GM 类型时作为首条差异。

固定时间变体 `orders-3days-fixed`（`--from-state` 时使用）从给定开局存档出发，全部指令取开局逻辑时间，选步优先级不变；没有可做的事、需要等待充能或体力恢复时停下，把原因（`stalled`）作为首条差异，不推进时间。固定时间的原因：服务器拒绝晚于“收到时间 + 容差”的逻辑时间，原脚本每步推进 1 秒，3 天的指令无法在容差内交给服务端权威验收 `ProductionOnlyThreeDays`。只打 3 天是因为第 4 天体力用完，要等恢复。正式配置下它前 3 天的指令与 `orders-6days` 逐条相同，只有逻辑时间不同；到第 4 个经营日（货架解锁日）后再接三条：商城结算、买货架棋子（当前价最低、下标最小的一格）、领取应援礼盒（第 3 天交单已攒满首盒），供服务端权威验收这三条指令。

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

`GameplayCandidateCheck` 不在 pre-merge 和合并门槛里。改了玩法候选（`GameServer/Server/GameplayCandidate/`、`GameHeadless/CandidateRun.cs`）、玩法模块（`GameServer/Server/Gameplay/`、`GameServer/Server/GameplayContract/`）或候选打包脚本（`Tools/BuildTools/Build-GameplayCandidate.ps1`）时，整局验收要跑它；机器忙时会明显超过 50 秒。

## 共享核心接口

规则位于 Unity 自动加载的内嵌包 `GameUnity/Packages/com.dgame.shared-gameplay`。Headless 通过 `GameShared/GameShared.csproj` 编译同一批源文件。宿主用 `MergeGame.Create`（按表开局）或 `MergeGame.Restore`（读存档）得到玩法实例，通过 `MergeGame.Submit(指令, 序号, 逻辑时间, allowGm)` 执行（`allowGm` 默认 false，GM 指令被拒绝为 `GmNotAllowed`；Headless 回放、GM 离线棋盘和开发环境的服务器传 true）并从返回的 `MergeOutcome` 取拒绝原因和事件，通过 `MergeGame.State`（`IMergeQuery`）查询，通过 `MergeGame.Project(逻辑时间)` 取结算到某一时间的只读结果。释放气泡和跳过充能的钻石价用 `MergeGame.BubbleReleasePrice`、`MergeGame.SkipChargePrice` 查询（不可释放、不可跳过时为 -1，跳过充能同样经格子准入），背包扩下一格的钻石价用 `MergeGame.BackpackExpandPrice` 查询，体力商品的当前价、是否免费和划线原价用 `MergeGame.StaminaOffer`（须传结算到当前时间的状态，即 `MergeGame.Project`），业务日序号用 `MergeGame.BusinessDay`，下一个业务日起点（阶梯回第一档的时刻）用 `MergeGame.NextBusinessDayStart`。货架是否已解锁用 `MergeGame.IsShelfUnlocked`，是否过期（需要商城结算 `MergeCommand.SettleShop()`）用 `MergeGame.IsShelfExpired`（同样传 `MergeGame.Project` 的结果），刷新点序号与下一个刷新点用 `MergeGame.ShelfRefreshPoint`、`MergeGame.NextShelfRefreshTime`，6 格内容取 `IMergeQuery.ShelfPieces`、`ShelfRemaining`、`ShelfFirstDiscounts`，每格当前价与是否打折用 `MergeGame.ShelfSlotPrice`，付费刷新当前价用 `MergeGame.ShelfRefreshPrice`，某棋子是否在售（下标最小的一格、当前价、货架版本）用 `MergeGame.TryFindShelfSale`，买和付费刷新提交 `MergeCommand.BuyShelfPiece(货架版本, 格下标)`、`MergeCommand.RefreshShelf(货架版本)`，棋子的低一级用 `MergeRules.LowerLevelOf`。当天的订单序列取 `MergeRules.Days[经营日 - 1].OrderIds`，各单是否完成和日奖励能否领取取 `IMergeQuery.OrderDone`、`DayRewardReady`，订单每个需求项已有多少棋子、够不够交付整单用 `MergeGame.OrderProgress` 查询。哪些订单在场用 `MergeOrders.Active`（当天订单序列的下标），一张单当前要什么用 `MergeOrders.Needs`（可变需求已换成定下的棋子，不直接读订单表），交付金币用 `MergeOrders.Gold`，留给在场订单的格子、背包下标和缺件用 `MergeOrders.Reserve`（可以另给一份虚拟棋盘和取格子的先后）。造型机用下去的范围、涉及的格子、产物和总价值，以及会不会被拒绝，用 `MergeTools.PlanStyler` 预览；磁铁的效果种类、逐轮配对和磁力龙卷的卷入、产物用 `MergeTools.PlanMagnet` 预览；蝴蝶用 `MergeTools.PlanButterfly` 预览（补上的各件在 `Fills`，蝶加磁铁的合成在 `Rounds`，蝶加造型机的范围和卷入在 `Wind`）；指令执行都用同一份结果。应援进度取 `IMergeQuery.AssistStars`、`AssistBoxes`、`AssistBoxesToday`，是否解锁、当前目标、交单会不会加星、今天是否到上限用 `MergeAssist.IsUnlocked`、`Target`、`EarnsStar`、`IsDayLimitReached`，能不能领和不能领的原因用 `MergeAssist.CheckClaim`（与领取指令 `MergeCommand.ClaimAssistBox()` 同一套判定）。一格的棋子现在能做什么用格子准入查询 `MergeCellAccess.CanActivate`、`CanDispose`、`CanDrag`、`CanMerge`（源格拖到目标格会合成）、`CanSubmitOrder`，指令处理器的准入走同一段判定；有没有可补位的自动发射器用 `MergeCellAccess.CanAutoEmit(规则, MergeGame.Project(当前逻辑时间))` 查询，为真 ⇔ 同一状态提交自动补位（`MergeCommand.AutoEmit()`）被接受，否则拒绝 `NothingToEmit`；某种格子状态的单个开关用 `MergeCellAccess.Allows(规则, 格子状态, CellAction)` 查询（读格子状态表）。新棋子只落空格，落点判定是核心内部实现。纯生产选步和局面查找（`FirstMerge`、`FirstManualEmitter`）在 `ProductionStepPicker.cs`，与 PlayMode 用例共用。指令执行前的时间结算入口是 `MergeGame.Settle`，随机流用 `MergeRandom.ForCommand(种子, 序号)` 派生。

## 策划版规则对照

`PlannerParity/export.mjs` 只读运行策划先行版的 `src/model.js`，把一批局面执行一条操作前后的状态导出成 JSON；`PlannerParity.cs` 用同一份数据摆出同一局、执行同一条操作，逐项比对。数据随用例提交，平时跑 Headless 不需要策划版目录和 Node，只有重新导出时需要（Node 22）：

```powershell
node GameHeadless/PlannerParity/export.mjs --planner <策划版目录> --scenes GameHeadless/PlannerParity/order-scenes.mjs --out GameHeadless/PlannerParity/order.json
```

- 策划版目录是含 `src/`、`config/` 的那一层，工具不往里写文件。`model.js` 在没有 `require`、`process` 的独立上下文里运行；它的 `stream` 随机流在内存里换成 `MergeRandom.ForCommand` 的算法，找不到这个函数时报错停止。
- 道具编号在进出策划版时互换：dryer ↔ 1601，butterfly ↔ 1602，magnet ↔ 1603。局面模块和导出的数据一律写工程编号。
- 局面由固定种子生成，重跑得到相同的文件。每个局面通过还是拒绝、策划版的拒绝原因打印在标准错误流。
- 数据里任何一项对不上时，用例那一行列出局面名、操作前或操作后、哪一项、策划版的值和工程的值；格子写成 `(列,行)`，从 0 起。

已知差异：两条教学保底的触发条件比策划版宽，用户 2026-12-24 决定按 spec #553 保留。新增局面碰到这两处时，对不上不算缺陷：

| 规则 | 策划版 | 工程 |
|---|---|---|
| 开局配对（反向拖动按正向结算；第三组目标格解成半遮罩） | 第 1 天当天还没发射过；反向拖动还要求当天已合成次数正好轮到那一组 | 第 1 天一直有效 |
| 首件固定（第 2 天首次点没用过的 405 必出 901） | 还要求没发现过 901 | 不看是否发现过 901 |

新增一组对照：

1. 写 `PlannerParity/<名>-scenes.mjs`，默认导出 `({ config, plan, stream, attempt }) => 局面[]`。`config`、`plan` 是策划版配置在内存里的一份，可以直接改（如清空合成后掉落），改后的内容一起导出；`stream(种子, 序号)` 用来生成随机棋盘；`attempt(局面)` 先试跑并返回导出的样子，用来挑出满足条件的随机棋盘。可选导出 `random`（要核对的数列）和 `extra(S)`（返回策划版状态里还要导出的字段，写进操作前后的 `extra`）。
2. 局面的字段：`name`、`seed`、`sequence`、`time`、`day`、`board`（每行一串格子，写法同固定用例：`303N`、`0E`）、`operation`（`type` 加策划版的参数）；可选 `bag`、`depot`、`done`（已交付的订单）、`firstNeeds`（第 5 天必填，两张可变需求单定下的棋子）、`days`（自己的订单）、`plan`（换掉的参数，会写进数据；`plan.assist` 给整份应援参数）、`assist`（应援进度：`stars`、`boxes`、当天已领 `today`）、`prepare(S)`（操作前直接改策划版状态）。
3. 导出后在 `PlannerParityCases.cs` 加一条用例，把操作换成指令，并按需比对事件。棋盘、背包、临时奖励仓、资源、订单、订单保留、已触发派对的等级和应援进度由 `Differences` 统一比对，给了 `rejection` 时拒绝原因也比；`extra` 和新的 `plan` 参数要在 `PlannerParity.cs` 的记录类型里加字段才会读取。

`order.json`（`order-scenes.mjs`）覆盖交付、领取第 4 天奖励时定下可变需求和点发射器。`planner-parity-finds-cell` 改掉每个局面操作前、操作后的每一格，确认都会报出这一格。

`tool.json`（`tool-scenes.mjs`）覆盖道具棋子：单风、双风、单磁铁、双磁铁、磁力龙卷各 20 个成功的随机棋盘，另加几个拒绝的。局面名列出它覆盖到的情况（订单保留、背包里有件、奇数留件、多轮、降级、同值扣件、溢出和满盘入仓等），含义写在 `tool-scenes.mjs` 开头。

`butterfly.json`（`butterfly-scenes.mjs`）覆盖蝴蝶发夹：单蝶自动选、指定材料、指定订单、双蝶、蝶加造型机和蝶加磁铁各 20 个成功的随机棋盘，另加几个拒绝的；覆盖到的情况写在 `butterfly-scenes.mjs` 开头。双蝶的件数、参考格和分散，蝶加造型机的评分权重写死在策划版的 `butterflyPlan` 里，导不出来，由 `PlannerParity.cs` 照抄。

`party.json`（`party-scenes.mjs`）覆盖拖动合成触发升级派对：第 2–6 天、普通产品与发射器、两组触发等级和目标等级、触发过的等级；合成后掉落全部清空，两边掉落表不同不影响比对。

`assist.json`（`assist-scenes.mjs`）覆盖领取首盒、第二盒、第三盒起的礼盒和各种拒绝，以及交付加星。
