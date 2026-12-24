# 来源工程棋盘页：显隐与状态规则清单

来源：`D:\Games\Client\GameClient`（Unity 2022.3.62f3），2026-12-09 实际运行（Editor Play，自动无引导离线进入，Game 视图 1220×2656）取证。
代码路径均相对 `Assets/Scripts/CyStarRoad/`，行号为取证时的文件行号。对照截图在本目录（下称「图 NN」= `src-NN-*.jpg`，入库时由 PNG 转成 JPEG），运行态层级导出为本目录 `dump-*.txt`。订单栏与奖励弹窗的基准见 [订单栏与奖励弹窗-取图说明](订单栏与奖励弹窗-取图说明.md)。文中节点路径是来源路径；本工程代码要绑定的节点已改成带前缀的名字（[#126](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/126)），对照见[节点改名对照](节点改名对照.md)。

## 0. 画布与缩放

| 规则 | 依据 |
|---|---|
| 页面根节点运行时宽 **1080**（1220×2656 屏幕下为 1080×2351.2，画布缩放 1.1296）。Prefab 里按 1220 宽摆放的区块（`BottomPart`、`OrderPart`、背包 `Root`、顶栏各 Part）自带 `scale 0.885` 和 `-0.06~1.06` 锚点，正好铺满 1080。 | `dump-01-initial.txt` 第 2–6 行；`dump-16-backpack-open.txt` Root |
| 棋盘 `BoardPart`：运行时缩放 = Prefab 缩放 1.077 × `宽/1220`（=0.953），顶部位置在短屏标记与标准构图间插值，放不下才继续缩小；订单栏、窗框、窗景跟随棋盘顶部。 | `UILogic/UI_ItemBoard/UI_ItemBoard_Logic.cs:3549-3609`（`RefreshBoardScale`），`:3619` 起（`TryAlignBoardOrdersAndWindow`）；常量 `:46`、`:48` |

## 1. 顶栏（UI_TopBar）

| 节点 | 显示条件 | 依据 |
|---|---|---|
| `BigBg_level_1`（左上日历）及其数字 | 常显；数字是**经营日**（不是等级），`ApplyDayProgress(day, …)` 写入；点击打开进度页 `UI_PopTodayProgress`（本工程 `m_btnDay` 打开进度弹窗，[#216](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/216)） | `UILogic/UI_TopBar/UI_TopBar_Logic.cs:756-762`；图 01 |
| `LevelPart`（圆形等级徽章） | 运行时始终隐藏（Prefab 默认隐藏，代码只写文字不打开） | `dump-23-topbar.txt` |
| `EnergyPart/…/EnergyGrowthBG`（体力恢复倒计时） | 体力 < 恢复上限时显示并每秒刷新 `mm:ss`；体力 ≥ 上限（含 GM 加到超上限）隐藏 | `UI_TopBar_Logic.cs:836-851`；图 01（满，隐藏）、图 10（99，显示）、图 18（118，隐藏） |
| `EnergyAddBtn`、`DiamondAddBtn` | 常显。本工程体力“+”（`m_btnStaminaAdd`）常显，点击进店或在店内停止滚动并回到舞台，钻石“+”隐藏（#191 无钻石页） | `UI_TopBar_Logic.cs:150-164`。图 01 |
| `CoinAddBtn` | 始终隐藏（Prefab 默认隐藏） | `dump-23-topbar.txt` |
| `Shop_Button` | 由商城开闭状态驱动 `SetShopEntryVisible`。离线第 1 天为显示。本工程 `m_btnShop` 商城关着时显示、打开期间隐藏，点击进入商城（#349） | `UI_TopBar_Logic.cs:226-231`。图 01 和 `dump-shop-01b-topbar-shop-open.txt` |
| 体力为 0 时点发射器 | 弹「体力不足」窗口（UI_Energy_Recharge），本工程见 #197 | 图 20 |

## 2. 棋盘格（Slot，`Game/Slot/SlotViewMono.cs`）

格子数据由 `Game/Board/FeatureRoot/BoardPresenter.cs:718-727` 生成，由 `SlotViewMono.cs:356-373`（`ApplyViewData`）应用。

| 节点 | 显示条件 | 依据 |
|---|---|---|
| `Mask`（粉色桌布，盖住整格与棋子） | 格子状态带锁定位：`(Status & SlotLockedMask) != 0`（经营日遮罩、普通遮罩、奖励遮罩） | `BoardPresenter.cs:720`；`SlotViewMono.cs:325`（`SetMask`） |
| `Mask/LevelMask` + `Level` 数字 | 状态 = 经营日遮罩 **且** `解锁日 > 当前经营日`；数字 = 解锁日。已到日的格子只剩粉色桌布 | `BoardPresenter.cs:721`；`SlotViewMono.cs:363-366` |
| `Mask/BonusMask`（气泡 + 锁） | 状态 = 奖励遮罩且奖励数据 ≥ 3 项 | `BoardPresenter.cs:722`；`SlotViewMono.cs:367` |
| `BonusMask/BonusImg` | 图标 = 奖励配置第 2 项（图标道具 ID）的图标，不是按资源类型取。初始棋盘实测：体力 `ci_s_energy_big`，钻石 2 → `i_s_diamond1`，钻石 4 → `i_s_diamond2`，(1,1) 金币 1 → 宝箱 `i_s_orderscrazebox_base2_2` | `BoardPresenter.cs:724`；`SlotViewMono.cs:375-397`（`LoadRewardIcon`）；`dump-01-initial.txt` 的 BonusImg 行 |
| `BonusMask/BonusTxt` | 数量 > 1 才显示；位置 (0,-40)，实际字号约 34.5（自动缩小） | `SlotViewMono.cs:368-369`；`dump-01-initial.txt` |
| `Background/bgImage`（订单底板） | 格内棋子未锁、非气泡且被订单需要：全部满足显示绿色 `p_s_game_order_finish`，部分满足显示 `p_s_game_order_undone`；否则隐藏 | `BoardPresenter.cs:718`、`:747` 起；`Game/Board/BoardInteractionPresentation.cs:56-67`；`SlotViewMono.cs:399-427`（`ApplyOrderBadge`）；图 21 |
| `MaskAnim`（16 帧桌布 `tablecloth_01`，25 fps） | 任一种遮罩解开时播一次，播完隐藏；烟雾 `PlayUnlockSmokeAnimation` 没有调用方，不播 | `SlotViewMono.cs:198-222`（`PlayDayMaskUnlockAnimation`、`PlaySpriteAnimOnce`） |
| 未锁格底色 | 蓝色棋盘格（清空棋盘后全盘为蓝）；遮罩格由 `Mask` 盖成粉色 | 图 17 |
| 点击遮罩格 | 只出选中框和信息栏提示，不显示棋子信息：经营日遮罩「经营到 N 天解锁此棋子」，奖励遮罩「在周边进行合成以解锁此奖励」 | `UILogic/UICom/InfoPart_Logic.cs:118-145`；图 04、05 |

## 3. 棋子（Item，`Game/Item/ItemViewMono.cs`）

棋子数据由 `BoardPresenter.cs:898-911`（`BuildItemViewData`）生成。

| 节点 | 显示条件 | 依据 |
|---|---|---|
| `GameImage`（图标） | 有棋子即显示；**半遮罩（Locked）时颜色乘 0.666 变暗** | `ItemViewMono.cs:3972-3982`（`SetStatus`）；图 07 |
| `LockImage`（半遮罩的桌布角） | `Locked` 为真 | `ItemViewMono.cs:3982`；图 07、23 |
| `GameImage/BubbleMask`（气泡） | `IsBubble` 为真；出现和消失带渐变与呼吸动画 | `ItemViewMono.cs:570`、`:4150-4166`；图 15 |
| `Superscript/Transmitter`（右下体力角标 + 星星粒子） | 棋子是发射器且未锁，或是体力宝箱；充能中隐藏。前置物（1–3 级食品摊）没有角标。角标是粒子 `BoardItemTransmitterHintEffect`：`lizi` 星星常在，`dianli` 体力闪电只给非自动发射器，自动发射器只有星星。本工程没有体力宝箱 | `ItemViewMono.cs:591-606`、`:4131`；图 08（3 级无角标）、图 10（4 级有角标） |
| `Superscript/CDImg` + `CDMask`（充能遮罩） | 发射器未锁、`IsCharging` 且当前层有冷却结束时间；`fillAmount = 剩余/总时长`，每帧按服务器时间刷新 | `ItemViewMono.cs:4103-4131`。#275 已取到（`src-47-07`），4 级食品摊慢速连发 127 次未进入充能（图 19）的原因见第 8 节 |
| `Superscript/IsMax`（满级标，图 `i_s_chipsinfo_max`） | 产品或资源棋子处在链顶，且未锁（非半遮罩）、非气泡；发射器链顶不显示。资源链顶另有满级光效 `BoardItemMaxResourceFront/RearEffect`（`IsMaxLevelResourceItem`），与满级标各自判定、同时显示；已迁入（#140，挂 `m_goMaxResourceFront/Rear`） | `ItemViewMono.cs:573`、`:756-758`；`BoardPresenter.cs:908`、`:911`；图 33（资源）、图 34（产品） |
| `RearFX` 落地光环（`BoardItemEmitterLandingRingEffect`） | 发射器产物（点击发射器、自动补位）飞到落点格的那一刻在棋子后层播一次，播完收起；合成掉落、GM 生成、领取不播 | `ItemViewMono.cs:2716`、`:3838-3840`；图 35 |
| `RearFX/HighTierLandingAnchor` 高档粒子（`BoardItemHighTierLandingEffect`） | 发射器产物落地命中特殊落地组合时在普通落地光环之外追加，1 秒后隐藏；实例只激活 `lizi`、`star`、`glow_ap`，均不循环；本工程首次显示时从 `MergeCellEffects` 创建并复用（`m_goHighTierLanding`，#279、#543） | `ItemViewMono.cs:2722`、`:2825`；[棋盘反馈-取图说明](棋盘反馈-取图说明.md)第 2 节 |
| 订单需求棋子 | 见第 2 节 `Background/bgImage` | 图 21 |

## 4. 选中框与信息栏

| 节点 | 显示条件 | 依据 |
|---|---|---|
| `TempEffect/ChooseKuang`（绿色四角框） | 点击任意棋子或遮罩格后移到该格显示；开局不显示；拖动中隐藏；棋子被出售、收取后隐藏 | `UI_ItemBoard_Logic.cs:421`、`:3338` 起；`Game/Board/BoardPresentation.cs:2063-2075`；图 01、02、14、27 |
| 选中框层级与动效 | 运行时 `TempEffect` 排在 `BoardPart` 最后（格子、FX 之上）；选中后先贴到目标格再挂回 `TempEffect`，基础缩放 1.5，在 1.0↔1.15 倍之间循环呼吸 | `UILogic/UI_ItemBoard/ItemBoardChooseFrame.cs`（`SetTarget`、`PlayScaleAnim`）；`dump-12-*.txt` 第 6884–6885 行 |
| 重复点击已选中的棋子 | 触发激活：发射器发射、资源棋子收取；不是双击。双击（0.3 秒内两次）只用于戳破气泡和提交订单 | `BoardPresentation.cs:2063-2090`；`BoardPresenter.cs:23`、`:1245-1262` |
| 信息栏底板 `InfoBg` | 常显 | 图 01 |
| `InfoTitle`（标题行：`Info` 图标 + `TitleTxt`）、`InfoParent`（说明行） | 没有选中时两者都隐藏（信息栏是空的，没有提示语）；选中棋子后显示名称与说明 | `InfoPart_Logic.cs:354-358`、`:240-242`；图 01、02 |
| `Info`（标题左侧 i 按钮） | `CanOpenCatalog` 为真才显示 | `InfoPart_Logic.cs:244`；`Game/ItemDetail/FeatureRoot/ItemDetailPresenter.cs:395` |
| `BtnParent/Sell`（蓝底 $） | 没有气泡操作、没有可撤销处置，且 `CanSell` | `InfoPart_Logic.cs:262-266`；图 12 |
| `BtnParent/Delete`（垃圾桶） | 同上且 `CanDelete`（售价为 0 的棋子） | `InfoPart_Logic.cs:265`；图 13 |
| `BtnParent/Revert`（撤销） | `CanRecreate`：刚出售或删除后；说明行变为「撤销出售，花费 N 金币」（售价 0 时为另一条文案）。此时标题仍是被处置棋子的名称，选中框隐藏 | `InfoPart_Logic.cs:255-261`；图 14 |
| `BtnParent/PopBubble`（戳破）、`PopByDiamond`（钻石释放，价格 0 显示「免费」） | 选中气泡棋子；说明行固定为「此棋子未解锁，等待或立即解锁」 | `InfoPart_Logic.cs:246-254`；图 15 |
| `BtnParent/CDSkip`（跳过充能） | 没有气泡操作且 `CanSkipCharge`；价格 0 显示「免费」 | `InfoPart_Logic.cs:268-271` |
| `BtnParent` 整组 | 上述任一按钮可见时才显示 | `InfoPart_Logic.cs:273` |
| `AdButton` | 始终隐藏 | `InfoPart_Logic.cs:336-346`；各 dump |
| `buffGroup`（发射器 Buff 图标组） | 选中发射器且有生效 Buff；本批无 Buff，隐藏 | `InfoPart_Logic.cs:408-452` |

## 5. 底部按钮

| 节点 | 显示条件 | 依据 |
|---|---|---|
| `BagPart/BtnBag` | 常显；点击打开背包；棋子可拖到按钮上入包。本工程 [#382](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/382) 起柜门两态：背包打开或拖着棋子悬停时开门，其余关门；悬停时循环光效 `m_goBagDropReady`，入包成功播一次 `m_goBagStore`；背包打开时压暗层上有开门替身 `m_btnBagEntry`，点它关闭背包 | 图 01、22；[Melody Merge 界面换皮](../../Melody%20Merge%20界面换皮/设计.md#背包入口状态与光效) |
| `MatePart/BtnMate`（地图）与 `BtnBuildUp` | 二选一：建造入口可见时显示 `BtnBuildUp`，否则显示 `BtnMate`；离线第 1 天为 `BtnMate` | `UI_ItemBoard_Logic.cs:617-618`；图 01 |
| `fx_boarditem_Bingo`、`fx_bag_ready` | 特效节点，默认隐藏 | `dump-12-*.txt` |

## 6. 订单栏（OrderPart，Spec #5 使用）

订单栏是横向滚动列表，每个单元是同一个 `TaskItem` 模板，模板内六个子节点同一时间只开一个：

| 子节点 | 显示条件 | 依据 |
|---|---|---|
| `RewardDepot`（临时奖励仓入口） | 仓内有货或有奖励正在飞入时出现，排在最左；空仓整格隐藏 | `UILogic/UICom/TaskItem_Logic.cs:267-290`；图 09、24 |
| `TodayReward`（今日礼包 0/3） | 常驻，开局排第一；本工程为进度卡 `m_goProgressCard`，排在临时奖励仓入口之后、订单卡之前（[#216](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/216)） | `TaskItem_Logic.cs:100-101`；图 01 |
| `OrdeItem`（订单卡） | 每个进行中的订单一张 | `TaskItem_Logic.cs:129` |
| `SmileEvent`、`DailyChallenge`、`BuildingEntry` | 对应活动或入口开启时；离线第 1 天都没有 | `TaskItem_Logic.cs:87-88`、`:300-343` |

临时奖励仓入口（`UILogic/UICom/RewardDepot_Logic.cs`）：

| 节点 | 规则 | 依据 |
|---|---|---|
| `Reward`（图标） | 显示栈顶，即**最后放入**的那一个；点一下领一个到棋盘，再显示下一个 | `TaskItem_Logic.cs:273`；`RewardDepot_Logic.cs:79-107`；图 24、25 |
| `RedDot/GameText`（角标） | 仓内总件数，1 件也显示 | `RewardDepot_Logic.cs:111-112`；图 09 |
| `ArrowImg`（右下白箭头） | 常显 | 图 09 |
| `CountdownTimeTxt` | 栈顶条目有限时秒数才显示 | `RewardDepot_Logic.cs:113-118` |

订单卡（`UILogic/UICom/OrdeItem_Logic.cs`）：

| 节点 | 规则 | 依据 |
|---|---|---|
| `role`（Spine 顾客，站在窗台后） | 订单卡绑定后显示 | `OrdeItem_Logic.cs:844`、`:1004`；图 01 |
| `Requirements/RequirementItem` ×2 | 按需求数量显示 1 或 2 个；需求满足时底板变绿 | `OrdeItem_Logic.cs:638`、`:670`；图 01、21 |
| `GameButton`（绿色对勾，卡片上方） | 订单全部需求满足时显示 | `OrdeItem_Logic.cs:1226`；图 21 |
| `Rewards/reward` ×2 | 按奖励数量显示，文字 `+N` | `OrdeItem_Logic.cs:565-600` |
| `Fire` + 数字、`Smile`、`buffGroup`、`stargeReward`、`OrderTpye`、`OrderShopBadge` | 人气、好评、Buff、阶段奖励离线第 1 天隐藏；可购买标记 `OrderShopBadge`（本工程 `m_goShopBadge`）在需求棋子正在货架出售、该项还缺且整单未齐时显示（视图数据“在售”只看货架，已够与整单已齐的隐藏在需求项显示时判定，[#501](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/501)；[#214](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/214)） | `OrdeItem_Logic.cs:1163-1165`、`:1177-1182`、`:1482`、`:1508`、`:242`；`dump-19-*.txt` |
| `dingdanwancheng`、`fx_guesscolor_correct`、`lihua` | 完成特效，默认隐藏 | `OrdeItem_Logic.cs:195-197` |

## 7. 背包（UI_Backpack）

下表保留来源工程的取图记录。当前五列柜架及格内详情入口见 [#342 仓库背包](../../Melody%20Merge%20界面换皮/设计.md#仓库背包与详情入口)。

| 节点 | 规则 | 依据 |
|---|---|---|
| 格子总数 | 已解锁格 + **全部未解锁格**一起列出，4 列，可上下滚动（开局 8 格已解锁，其余为虚线格） | 图 16；`dump-16-backpack-open.txt` |
| `bgunLocked` / `bgLocked` | 已解锁显示实底，未解锁显示虚线底 | `UILogic/UICom/BackpackItem_Logic.cs:199-200` |
| `UnLockSlotButton`（绿色价格按钮）+ 价格文字 | 只在**下一个可解锁格**（预览格）显示，价格取扩容表 | `BackpackItem_Logic.cs:196-197`、`:201`、`:208`；图 16 |
| `UnLockSlotButton/GameImage`、`LockText`「解锁」 | 扩容消耗配置了道具 ID 时才显示；实测钻石价格直接写在按钮里，这两个都不显示 | `BackpackItem_Logic.cs:197`、`:202`、`:207` |
| `Item`（棋子图标）、`Info`（右上 i 按钮） | 已解锁格内有棋子时显示 | `BackpackItem_Logic.cs:195`、`:203-204`；图 22 |
| `CountText` | 普通背包恒为空 | `BackpackItem_Logic.cs:206` |
| 底部页签（物品 / 工具） | 常显，默认选中「物品」 | `UILogic/UI_Backpack/UI_Backpack_Logic.cs:337-348`、`:505-510`；图 16 |
| 打开背包时 | 半透明黑底盖住棋盘页与顶栏数值 | 图 16 |

## 8. 运行中未能到达的状态

- 发射器充能中、跳过充能按钮：4 级食品摊连续发射 127 次（中途用 GM 补体力、清盘）仍未进入充能，规则见第 3、4 节的代码依据。每层冷却从该层首次发射起算，慢速连点时冷却先到期，所以没进入充能。#275 用 9 级冰淇淋车快速连发约 40 秒进入充能，取到充能中提示和时钟，见[棋盘反馈-取图说明](棋盘反馈-取图说明.md)第 3 节。
- 发射器 Buff 图标组、订单人气与好评标记：离线第 1 天没有对应数据。
- 棋子满级标与发射器落地光环已用 GM 补取（图 33–35），见[棋盘页表现补齐-取图说明](棋盘页表现补齐-取图说明.md)。
