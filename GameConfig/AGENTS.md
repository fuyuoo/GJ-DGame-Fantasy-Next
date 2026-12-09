# GameConfig/AGENTS.md

本文件补充仓库根目录 [AGENTS.md](../AGENTS.md) 的「游戏数据驱动」，适用于 `GameConfig/` 配置源、导表工具，以及玩法设计中的配置决定。编辑 `Datas/`、`Defines/`、`CustomTemplate/`、`luban.conf` 或 `GenerateTool_Binary/` 前读取 [luban-dev](../.agents/skills/luban-dev/SKILL.md)；客户端运行时消费见 `../.agents/skills/dgame-dev/references/luban-config.md`。

## 配什么

- **进表**：玩法数值、初始状态、规则参数、掉落与权重、价格、时长、解锁条件、业务开关、GM 快捷项和资源引用。spec 写明配置源、消费入口和验收。
- **不进表**：算法常量、性能参数和技术约束由代码维护；不为未确认的玩法预建脚本或表达式引擎。
- **状态与配置分离**：配置定义内容，玩家状态单独存档；资源、等级、进度等变化不回写配置。

## 怎么配

- 复合数据先在 Luban 定义 Bean、枚举、集合和引用，运行时消费生成类型。不把复合数据塞进字符串或 JSON 单元格再由业务解析。
- 字段写明类型、单位、合法范围、引用关系和导出端（客户端 / 服务端 / 共享）。二合玩法数据三端都要导出；共享玩法用整数，比例用万分比。
- 从来源工程导入数值时只导入当前需求用到的行和字段；过滤、映射和修正规则写进导表说明或 spec，不在业务代码里兜底。
- 新增配置优先复用现有表；与已有表重名或语义重叠时先说明取舍。

## 交付

- 按「源表 → 生成代码与数据 → 运行时消费 → 可观察行为」全链路核对；只新增表或导表成功不算完成。
- 测试覆盖不同配置下的实际行为、非法值和无效引用，错误能定位到表、行和字段；具体约束见[编码与评审约定](../docs/agents/coding-standards.md#测试约束)。
- 生成产物不手改：客户端 `GameUnity/Assets/Scripts/HotFix/GameProto/LubanConfig/`、`GameUnity/Assets/BundleAssets/Configs/`、`GameUnity/Configs/Json/`，服务端 `GameServer/Server/Entity/Generate/Config/`、`GameServer/Configs/`。
- 生产导表走 `python .agents/scripts/workflow.py luban preview` → `workflow.py approve` → `workflow.py luban apply`（preview 报告的 Next 行给出后两步的完整命令），授权遵循[仓库授权边界](../AGENTS.md#授权边界)。默认客户端与服务端一起导出，行为见 [Workflow 导表](../.agents/skills/luban-dev/references/dgame-integration.md#workflow-导表)。
