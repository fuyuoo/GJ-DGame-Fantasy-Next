# 设计文档

功能设计从想法到交付的文档，由 [feature-design](../../.agents/skills/feature-design/SKILL.md) 和 [feature-build](../../.agents/skills/feature-build/SKILL.md) 维护，约定见 [matt-workflow](../agents/matt-workflow.md)。框架层教程在 `Books/`，不放在这里。

## 结构

| 位置 | 内容 |
|---|---|
| `想法/<名>.md` | 想法笔记。frontmatter 含 `status`（草稿 / 打磨中 / 已立项）和 `issue`（spec issue 号），grill 结论写在正文 |
| `系统/<系统名>/设计.md` | 系统当前生效的设计。spec 发布后建立或更新，实现与 spec 不一致时由设计对齐回写 |

spec 和 tickets 的正文只放在 GitHub Issues，这里只记链接。

## 目录

状态：**规划**（spec 已发布）→ **已验收**（整局验收与设计对齐完成，随 PR 合入 `main`）；删减的功能记 **已删除** 并写明原因。

| 系统 | 设计 | spec | 状态 |
|---|---|---|---|
| 二合玩法 | [设计](系统/二合玩法/设计.md) | [#62](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/62)、[#86](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/86) | 已验收 |
| 棋盘与生产 | [设计](系统/棋盘与生产/设计.md) | [#73](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/73)、[#86](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/86)、[#100](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/100)、[#109](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/109)、[#118](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/118)、[#135](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/135)、[#167](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/167) | 已验收 |
| 订单与经营日 | [设计](系统/订单与经营日/设计.md) | [#5](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/5)、[#135](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/135)、[#167](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/167)、[#216](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/216) | 已验收 |
| 界面绑定 | [设计](系统/界面绑定/设计.md) | [#126](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/126) | 已验收 |
| 开发工具链 | [设计](系统/开发工具链/设计.md) | [#147](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/147)、[#156](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/156)、[#167](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/167) | 已验收 |
| 热更与出包 | [设计](系统/热更与出包/设计.md) | [#180](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/180) | 已验收 |
| 商城 | [设计](系统/商城/设计.md) | [#191](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/191)；[#200](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/200) | 已验收 |
| 合成链详情 | [设计](系统/合成链详情/设计.md) | [#208](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/208) | 已验收 |
| Melody Merge · 棋子详情与公共弹窗素材 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#棋子详情与公共弹窗素材) | [#234](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/234) | 已验收 |
| Melody Merge · 登录与进入棋盘 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#登录与进入棋盘) | [#240](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/240) | 已验收 |
| Melody Merge · 棋盘主界面 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#棋盘主界面) | [#247](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/247) | 已验收 |
| Melody Merge · 戳破气泡确认 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#戳破气泡确认) | [#254](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/254) | 已验收 |
| 棋盘与生产 · 棋盘操作手感与棋子动效 | [设计](系统/棋盘与生产/设计.md#棋盘操作手感与声震反馈) | [#266](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/266) | 已验收 |
| 棋盘与生产 · 棋盘音效、Android 触感与特殊落地 | [设计](系统/棋盘与生产/设计.md#棋盘操作手感与声震反馈) | [#274](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/274) | 已验收 |
| 热更与出包 · Android 内测首包与受邀云登录 | [设计](系统/热更与出包/设计.md#android-内测首包) | [#282](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/282) | 已验收 |
| 热更与出包 · Android 同包整版热更与回退 | [设计](系统/热更与出包/设计.md#android-内测与双端热更规划) | [#291](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/291) | 已验收 |
| 热更与出包 · COS 补丁源与新底包 | [设计](系统/热更与出包/设计.md#android-内测与双端热更规划) | [#301](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/301) 第一段 | 已验收 |
| 热更与出包 · Game 玩法同进程热更与规则切换 | [设计](系统/热更与出包/设计.md#android-内测与双端热更规划) | [#301](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/301) 第二段 | 规划 |
| 热更与出包 · 图集整矩形、删旧图与内存定位 | [设计](系统/热更与出包/设计.md#图集整矩形与内存日志715) | [#715](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/715) | 已验收 |
| 热更与出包 · 新安装包（更新下载、启动提示、桌面名） | [设计](系统/热更与出包/设计.md#规划新安装包721) | [#721](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/721) | 规划（用户 2026-12-27 同意开工，先只开发不合入，见[顺序](系统/热更与出包/设计.md#规划新安装包721)） |
| 热更与出包 · 换规则途中不许换实现，部署拆成上传和安装 | [设计](系统/热更与出包/设计.md#换规则防护与部署两步747) | [#747](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/747) | 已验收 |
| 订单与经营日 · 订单角色 Spine | [设计](系统/订单与经营日/设计.md#表现) | [#312](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/312) | 已验收 |
| 界面绑定 · 绑定检查与工具修复 | [设计](系统/界面绑定/设计.md#状态) | [#318](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/318) | 已验收 |
| 合成链详情 · 直购状态集中管理 | [设计](系统/合成链详情/设计.md#状态) | [#326](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/326) | 已验收 |
| Melody Merge · 仓库背包与详情入口 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#仓库背包与详情入口) | [#342](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/342) | 已验收 |
| Melody Merge · 体力舞台与棋子货架 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#体力舞台与棋子货架) | [#349](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/349) | 已验收 |
| Melody Merge · 体力不足弹窗 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#体力不足弹窗) | [#356](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/356) | 已验收 |
| 开发工具链 · D1 导表与工具脚本 | [设计](系统/开发工具链/设计.md#规则369) | [#369](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/369) | 已验收 |
| Melody Merge · 背包入口状态与光效 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#背包入口状态与光效) | [#382](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/382) | 已验收 |
| 开发工具链 · D2 导表缺陷与 Editor 工具 | [设计](系统/开发工具链/设计.md#规则388) | [#388](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/388) | 已验收 |
| 开发工具链 · D3 门槛与联机脚本 | [设计](系统/开发工具链/设计.md#规则398) | [#398](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/398) | 已验收 |
| 开发工具链 · D4 PlayMode 用例 | [设计](系统/开发工具链/设计.md#规则406) | [#406](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/406) | 已验收 |
| 明星日程 · 第 1～4 天（合入 PR #433） | [设计](系统/明星日程/设计.md) | [#434](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/434) | 已验收（小修 [#654](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/654)、结构整理 [#658](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/658) 已验收；性能归 [#530](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/530)，资源归 [#529](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/529)） |
| 开发工具链 · F 调度技能与开发流程规则 | [设计](系统/开发工具链/设计.md#规则460) | [#460](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/460) | 已验收 |
| 开场视频 · 新玩家开场视频与登录页游客进入 | [设计](系统/开场视频/设计.md) | [#472](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/472) | 已验收 |
| 开场视频 · 转场无缝化（棋盘开局入场与视频裁短淡出） | [设计](系统/开场视频/设计.md#状态) | [#481](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/481) | 已验收 |
| 棋盘与生产 · 合成吸引 | [设计](系统/棋盘与生产/设计.md#合成吸引) | [#495](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/495) | 已验收 |
| Melody Merge · 订单卡换皮 | [设计](系统/Melody%20Merge%20界面换皮/设计.md#订单卡换皮) | [#501](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/501) | 已验收 |
| 玩家体验小修 · 订单底板、被拒提示音、商城入口与短屏背包 | [棋盘与生产](系统/棋盘与生产/设计.md#棋盘操作手感与声震反馈)、[合成链详情](系统/合成链详情/设计.md#内容)、[界面换皮](系统/Melody%20Merge%20界面换皮/设计.md#背包入口状态与光效) | [#513](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/513) | 已验收 |
| 二合玩法 · 公网续玩（自动续传、切网恢复、登录不中断、强退不丢进度） | [设计](系统/二合玩法/设计.md#正常游玩) | [#520](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/520) | 已验收 |
| 二合玩法 · 服务端减负（确认不带整份棋盘、回执只存摘要、一批只写一次） | [设计](系统/二合玩法/设计.md#协议与服务端确认) | [#528](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/528) | 已验收 |
| 棋盘与生产 · 流畅（性能记录按钮、去掉重复计算） | [设计](系统/棋盘与生产/设计.md#流畅530) | [#530](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/530) | 已验收 |
| 开场视频、明星日程等 · 素材瘦身（大图、视频、长音乐、图片分包） | [开场视频](系统/开场视频/设计.md#表现)、[明星日程](系统/明星日程/设计.md#表现)、[热更与出包](系统/热更与出包/设计.md#规则180) | [#529](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/529) | 已验收 |
| 策划先行版 S1 · 前六天订单与规则底座 | [订单与经营日](系统/订单与经营日/设计.md#玩法)、[棋盘与生产](系统/棋盘与生产/设计.md#玩法) | [#553](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/553) | 已验收 |
| 策划先行版 S2 · 第 5、6 天演出与相册外观 | [明星日程](系统/明星日程/设计.md) | [#562](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/562) | 已验收（与策划版的其余差异转 [#625](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/625)） |
| 策划先行版 S3 · 棋盘新手引导 | [新手引导](系统/新手引导/设计.md) | [#570](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/570) | 已验收 |
| 策划先行版 S4 · 星风造型机与爱心磁铁 | [道具棋子](系统/道具棋子/设计.md) | [#579](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/579) | 已验收 |
| 策划先行版 S5 · 粉丝应援礼盒 | [粉丝应援](系统/粉丝应援/设计.md) | [#588](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/588) | 已验收 |
| 策划先行版 S6 · 升级派对 | [棋盘与生产](系统/棋盘与生产/设计.md#升级派对) | [#595](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/595) | 已验收 |
| 策划先行版 S7 · 蝴蝶发夹 | [道具棋子](系统/道具棋子/设计.md) | [#607](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/607) | 已验收 |
| 策划先行版 S8 · 应援教学、道具教学与常驻提示 | [新手引导](系统/新手引导/设计.md) | [#615](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/615) | 已验收 |
| 策划先行版 · 第 1～4 天演出、结算与相册对齐 | [明星日程](系统/明星日程/设计.md) | [#625](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/625) | 已验收（3 条英文对白超出气泡，转维护） |
| 体验小修 · 返回键关闭棋子详情、长提示显示更久 | [合成链详情](系统/合成链详情/设计.md#内容)、[界面换皮](系统/Melody%20Merge%20界面换皮/设计.md#通用提示) | [#692](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/692) | 已验收 |
| 开发工具链 · 配表工具防写错与新部件绑定顺序 | [开发工具链](系统/开发工具链/设计.md#状态)、[界面绑定](系统/界面绑定/设计.md#状态) | [#697](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/697) | 已验收 |
| 棋盘代码整理 · 订单栏与信息栏拆出、窗口显隐回调、订单角色加载 | [棋盘与生产](系统/棋盘与生产/设计.md)、[新手引导](系统/新手引导/设计.md) | [#708](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/708) | 已验收 |
| 开发工具链 · 门槛少跑整轮，测试脚本少误判 | [开发工具链](系统/开发工具链/设计.md#状态) | [#734](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/734) | 已验收 |
| 二合玩法 · 登录失败提示收成一处，断线重连的安排可单独测 | [设计](系统/二合玩法/设计.md#正常游玩) | [#751](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/751) | 已验收 |
| 订单角色 · 骨骼换二进制 | [设计](系统/订单与经营日/设计.md#角色骨骼758) | [#758](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/758) | 已验收（设备上未验证，投补丁后复核） |
| 热更与出包 · 操作日志、字体裁字与音频压缩 | [设计](系统/热更与出包/设计.md#规划操作日志字体裁字与音频压缩765) | [#765](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/765) | 规划 |
