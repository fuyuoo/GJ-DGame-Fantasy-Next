---
status: 草稿
issue:
---

# 二合经营玩法需求清单

参考来源：
- 客户端：`D:\Games\Client\GameClient`
- 数据表：`D:\Games\cqproject\Public\Tables\Excel`
- 服务器：`D:\Games\cqproject\Server`（Go liteframe + C# BattleServer）

**目标**：在本仓库（Luban + Fantasy + 共享玩法 + ViewLogic）上按需求重新开发同等玩法，不复原来源代码。来源只用来对照规则、数值和素材。

## 开发约定

- 玩法规则写进共享玩法处理器，由 Unity、Fantasy、Headless 三端共用。服务端按指令权威结算，见 `Books/5-指令同步与客户端表现框架.md`。
- 共享玩法必须确定：不用 `float`/`double`，比例和概率用整数万分比，价格用整数分；随机用存档种子的整数 PRNG；集合遍历先排序；时间由指令或服务端提供。不引入定点数库。
- 百分比加成：配表填万分比整数（`10000` = 100%），中间值用 `long`，默认向下取整。多个加成先相加万分比再乘一次。需要保留零头的收益把余数存进玩家状态，下次结算时并入。概率判定用 `rng.Next(10000) < chanceBp`。各功能 spec 写明取整方式和叠加方式。
- 表结构按需求重新设计成 Luban 表，数值从来源 Excel 导入。只迁移当前需求用到的字段。
- 每个功能先走 `/feature-design` 出 spec，再走 `/feature-build` 实现。本清单只负责拆分和排序。
- 详细规则参考来源文档：`GameClient/docs/今日人气与经营策略-逻辑层设计提案.md`、`GameClient/docs/design/*.md`、`Shared/GameLogic/GLOSSARY.md`。

## 一、功能需求

### P0 · 棋盘核心

| 功能 | 需求 | 来源表 |
|---|---|---|
| 物品与合成链 | 物品分类型、系列、等级。同系列同等级合成为下一级，链顶不能再合。物品有出售价（0 丢弃、-1 不可售）、稀有度、限时、详情说明 | ItemData、ItemResource |
| 棋盘与格子状态 | 固定尺寸棋盘，初始布局读表。格子状态包括空格、普通、气泡、未解锁、等级封印遮罩等。每种状态有能否移动、合成、点击、拖拽、作为目标、交付订单的规则 | FirstBoard、ItemStatus |
| 拖拽 | 同物合成，异物交换，拖到空格移动。合成可解除相邻遮罩，也可触发合成后掉落（AfterMergeDrop） | ItemData.MergeGroup |
| 发射器 | 点击消耗体力产出，按掉落池加权随机。有堆叠次数、充能层数和充能时间，耗尽后变成指定物品。可用钻石加速或跳过充能。体力倍率有 X1–X16 档 | ItemData、TransmitterEffect |
| 宝箱与气泡 | 宝箱分三种：固定物品、按订单需求随机、Spine 宝箱。气泡棋子可花钻石释放，也可以戳破 | TreasureBoxConfig |
| 出售、删除、撤销 | 出售得金币，删除，误操作可撤销重建 | ItemData.SellPrice |
| 临时奖励仓 | 棋盘满时奖励进临时仓，有空格后再领取 | — |
| 玩家资源 | 体力、金币、钻石。体力随时间恢复，有上限，有免费补充次数 | GameConfig（体力相关） |

### P0 · 背包

| 功能 | 需求 | 来源表 |
|---|---|---|
| 背包 | 有多种背包类型，配置初始格数和上限。支持付费或等级扩容、堆叠、跨包交付订单。入包可以冻结状态。棋盘和背包之间可以互拖 | BackpackConfig、ItemBackpackExpandConfig |

### P1 · 经营循环

| 功能 | 需求 | 来源表 |
|---|---|---|
| 订单 | 订单分单需求和双需求，交付后得奖励。每个经营日有固定订单序列，订单顾客用 Spine 表现 | OrderData |
| 经营日 | 完成当日服务目标后推进到下一天，发日奖励。有今日进度弹窗和新一天弹窗 | DayReward |
| 建筑与大地图 | 建筑分多级，消耗资源升级并获得奖励。有前置建筑和解锁天数，升级后外观和剧情跟着变化 | BuildingConfig |
| 条件解锁 | 条件可组合（等级区间、持有某物、合成某物、满盘等），驱动引导、功能开放和弹窗 | ConditionUnlock |

### P2 · 经营策略（界面里叫「肉鸽」）

| 功能 | 需求 | 来源表 |
|---|---|---|
| 今日人气 | 合成和交付订单都积累人气，人气按节点触发选策略 | BusinessStrategyConfig |
| 策略选卡与升级 | 从候选卡中按权重抽取，选中后策略升级（LV1–LV5）。重复卡累计成长，满级后转化为奖励。有图鉴和升级弹窗 | BusinessStrategySkillConfig |
| 当日策略工具 | 六种工具：万能食材、磁石、连线、黑洞、指定送达、回收车。每种有各自的拖拽交互和作用规则，有取消使用区 | BusinessStrategySkillConfig、ItemData.EnergyValue |
| 升级派对 | 首次真正获得高等级棋子时触发派对 | UpgradePartyConfig |

### P2 · 成长与引导

| 功能 | 需求 | 来源表 |
|---|---|---|
| 成就墙 | 按分类收录棋子，单个棋子和整个系列都有奖励，入口按经营日开放 | AchievementWall、ItemData |
| 新手引导 | 共 28 段引导，由条件触发，有优先级、遮罩高亮和弱引导（空闲提示） | TutorialConfig、GameConfig |
| 剧情对话 | 开场剧情、建筑剧情、角色对话和剧情 Loading | RoleInfo、StoryDialogueConfig |

### P3 · 运营与付费

| 功能 | 需求 | 来源表 |
|---|---|---|
| 活动框架 | 活动有开关、解锁等级、周期，部分需要玩家接受后才开始，登录时可自动弹出 | ActivityConfig |
| 微笑活动 | 提交笑脸累计轮次奖励，可循环，到期按笑脸数结算 | SmileActivityConfig |
| 每日挑战 | 按等级段从内容池抽取每日任务，完成规定数量后领取总奖励 | DailyChallengeConfig、DailyChallengeRewardContentConfig |
| 商城 | 板块按天数解锁。包括体力格（免费次数和阶梯价）、棋子货架（自动刷新、付费刷新、折扣、命中订单加价）、限时礼包 | ShopSection/Energy/PieceShelf/LimitedBundle |
| 钻石充值、等级礼包 | 充值有档位。等级礼包按经营日触发，按付费分组和档位展示，有时限 | DiamondRechargeTierConfig、LevelGift* |

### 横切

| 功能 | 需求 |
|---|---|
| 登录与区服 | 账号登录、区服列表、断线重连、弱网提示、后台切回超时回登录（参数在 GameConfig 网络段） |
| 断网续玩 | 本地预测、待确认队列、重连补发、快照纠正（本仓库二合首期已有） |
| GM | 发资源、跳天、加 Buff、清棋盘但保留发射器、发气泡、GM 离线棋盘 |
| 弹窗优先级 | 多个弹窗排队显示 |

## 二、服务端需求

来源服务端由两部分组成：Go 网关和逻辑服，加上 C# BattleServer。BattleServer 跑共享玩法，玩家整份存档（Board、Backpack、Order、Activity、Tutorial）作为一个整体保存。本仓库统一用 Fantasy 实现。

| 功能 | 需求 | 来源 | 建议 |
|---|---|---|---|
| 玩法指令权威结算 | 每个玩法指令由服务端执行并存档 | BattleServer | 必做，随每个玩法一起做 |
| 账号、区服、登录排队 | — | gateway、serverlist、charlist | 必做 |
| 邮件 | 模板邮件、带奖励、过期 | mail 模块、MailTemplateConfig | 建议做 |
| 公告 | 登录公告 | announcement | 建议做 |
| 定时任务 | 按玩家时区每日刷新 | SchedulerConfig | 随经营日做 |
| 支付 | 下单、回调、发货 | payserver | 接 SDK 时做 |
| 敏感词 | — | textdetect | 待确认 |
| 好友、聊天、排行、组队、公会 | 客户端无对应界面 | friend、chat、rank、teamCenter | 不做（旧模板遗留） |

## 三、配置表

来源共 60 张表。按上面的功能在本仓库重建为 Luban 表，开发到对应功能时才建表。

| 处理 | 表 |
|---|---|
| 随功能重建 | 第一节各功能列出的表 |
| 表现与音频 | Asset、EffectRes、SpineRes、ItemResource、UIFont*、Sound*，改成本仓库资源和音效配置 |
| 本地化 | Language*（CN/EN/DE/ID/JA/RU）、LocaleKeys、ErrorCode，合并进本仓库文本表 |
| 只取需要的参数 | GameConfig 有 204 行，大部分是旧模板参数（战斗、抽卡、公会、好友）。只迁移网络、体力、气泡、加速、弱引导相关的参数 |
| 不迁移 | UILogicManager（本仓库 UI 有自己的注册方式）、ServerList（本仓库服务器配置表）、AFConfig（埋点，待确认）、UnicodeRegex |
| 本仓库现有表 | 关卡、怪物、模型、武器、章节、地图：删除，清单见「已定决策」 |

## 四、素材资源

来源位置：`GameClient/Assets/GameResource`，约 850 MB，素材归用户所有，可直接使用。按功能开发进度分批引入，放进本仓库 YooAsset 资源分组。

| 类型 | 大小 | 用途 |
|---|---|---|
| ItemSprite | 174 MB | 棋子、建筑、大场景、策略卡图标（P0 起） |
| UIResource | 248 MB | 界面图集、字体（随界面引入） |
| Spine | 88 MB | 订单顾客、剧情角色、宝箱、建筑、成就墙 |
| Sound | 86 MB | 音乐、音效、配音 |
| Effect、vfx_folder | 32 MB | 合成和发射特效 |
| StoryDialogue、Fonts 等 | 约 45 MB | 剧情、字体 |

## 五、补充方向

1. **界面与交互**：来源约 55 个界面。每个功能的 spec 自带界面需求，不单独排期。
2. **本地化**：6 种语言，先做中文和英文。
3. **音频**：音乐、音效、配音，以及弹窗打开音效。
4. **第三方插件与 SDK**：Spine、DOTween、视频播放、支付、崩溃上报、埋点。付费插件需要单独授权。
5. **编辑器工具**：引导、剧情、棋盘布局编辑器。配置量大的时候再做。
6. **Headless 验证**：每个玩法用 Headless 跑固定指令，校验状态和事件。

## 六、开发顺序

| 批次 | 内容 | 完成标志 |
|---|---|---|
| 1 | 物品链、棋盘状态、拖拽、发射器、体力、出售、临时仓、背包（扩展现有二合首期） | 能产出、合成、存取背包，服务端存档一致 |
| 2 | 订单、经营日、宝箱、气泡、条件解锁 | 核心循环可玩 |
| 3 | 建筑与大地图、剧情、新手引导 | 新玩家完整开局 |
| 4 | 今日人气、策略选卡、六种工具、升级派对、成就墙 | 中期玩法 |
| 5 | 活动、商城、充值礼包、邮件、公告 | 运营功能 |

## 已定决策（2026-12-08）

1. **不做**：找耳环、涂鸦、视频、推送、兑换码、GM 后台。
2. **删除本仓库旧玩法**（关卡、怪物、模型、武器，以及房间、帧同步战斗示例）：
   - 表：`关卡/`、`模型/` 两个目录，`__tables__.xlsx` 对应登记行，专用 Bean，系统开放表的 `OpenChapter` 字段。
   - 服务端：`Room/`、`FrameSync/`、Gate 的房间和战斗处理器、`BattleMessage.proto`、`GateToGame.proto`、`GameToGate.proto`、房间错误码。
   - 客户端：房间和战斗的网络、数据、事件管理器，主界面房间控件，Level/Model/Monster ConfigMgr，序列帧模块 `FrameAnimModule`、`UIFrameWidget` 及其导入工具。
   - 文档：`Books/3-9`。
3. **素材**：归用户所有，可以直接迁入本仓库。
4. **第 1 批**：暂不开 spec，先确认整体范围。

5. **服务端**：首版只做登录、区服和玩法存档；邮件、公告、支付、敏感词先不做。
6. **多语言**：文本全部走多语言表，首版填中文和英文。
7. **第三方 SDK**：首版都不接（支付、埋点、崩溃上报），AFConfig 不迁移。

## 待确认

1. `GameBattle`（ECS）、`DGame/FixedPoint`（定点库）、`BundleAssets/Actor`、`BundleAssets/FrameSprite` 是否删除？
