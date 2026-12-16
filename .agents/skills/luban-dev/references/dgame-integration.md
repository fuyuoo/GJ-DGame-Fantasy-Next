# DGame Luban 集成速查

## 目录

```text
GameConfig/
├── Datas/                  # Excel 源数据；注册文件在 Datas/Defines/
├── Defines/                # Luban schema 与外部类型映射
├── CustomTemplate/         # ConfigSystem、ExternalTypeUtil、LazyLoad 模板
├── GenerateTool_Binary/    # bin/json 导表脚本
├── Tools/                  # Luban 工具与 split_sheets.py
└── luban.conf
```

Unity 输出：

```text
GameUnity/Assets/Scripts/HotFix/GameProto/
├── ConfigSystem.cs
├── ExternalTypeUtil.cs
└── LubanConfig/            # 自动生成代码，不手改

GameUnity/Assets/BundleAssets/Configs/Binary/  # 二进制配置数据
GameUnity/Configs/Json/                         # Windows 和 shell 脚本 Json 输出
GameUnity/Assets/Scripts/HotFix/GameLogic/ConfigMgr/  # 业务配置管理器
```

服务端输出：

```text
GameServer/Server/Entity/Generate/
├── ConfigSystem.cs         # 来自 CustomTemplate/Server/Bin/
└── Config/                 # 自动生成代码，不手改

GameServer/Configs/Binary/  # 二进制配置数据
GameServer/Configs/Json/    # Json 输出
```

## luban.conf

- `groups`：`c`、`s`、`e`，当前均为默认组。
- `schemaFiles`：`Defines`、`Datas/Defines/__tables__.xlsx`、`Datas/Defines/__beans__.xlsx`、`Datas/Defines/__enums__.xlsx`。
- `dataDir`：`Datas`。
- `targets`：`server`、`client`、`all`。
- 客户端 target：`manager=Tables`、`groups=["c"]`、`topModule=GameProto`。

## Workflow 导表

本节是 Workflow 导表行为的唯一说明，其他文档链接到这里。命令为 `python .agents/scripts/workflow.py luban <validate|test|preview|apply>`，审批用 `workflow.py approve`。

- **目标**：`validate`、`test`、`preview` 的 `--target` 取 `all`（默认，先客户端后服务端）、`client` 或 `server`；`apply` 的目标取自 plan。`preview --mode` 取 `lazyload`（默认）或 `standard`，两者不自动互相回退。
- **隔离**：`validate`、`test` 和 preview 在 `.agents/runs/<run-id>/` 下只复制 `GameConfig/`，副本的 `path_define.*` 用已跟踪的 `path_define_tmp.*` 覆盖，其余与生产相同：同一个 `gen_bin` 脚本、同一份文本，不预放桥接文件，产物不落在隔离目录之外。两端共用同一份副本，各自按 Workflow 的 `Side` 声明核对清单，脚本产物（含桥接文件）不在声明路径即失败并列出缺失路径；`test` 每种模式导两次并比较。
- **审批指纹**：preview 记录隔离产物清单、按目标列出的写入目录和指纹。指纹是导表输入（`GameConfig/`）与本次目标生产输出（输出目录与桥接文件）的逐文件哈希，不含 `.meta`、缓存目录和 Excel 打开源表时生成的 `~$*` 锁文件，不含 `HEAD` 和仓库其他路径。approve、apply 时不一致即 blocked，列出前 10 条变化路径及新增、删除、修改，需重新 preview。
- **文件差异**：preview 结果的 `fileDiff` 按端（`client` / `server`）列出隔离产物相对生产目录的 `added`、`modified`、`deleted` 完整路径，写在 `report.json` 的 `luban-preview` 步骤结果里；终端只打印每端计数和前 20 条（修改、删除在前）。生产侧取审批指纹里该端输出路径下的文件，不含 `.meta`，桥接文件计入；生产目录缺失或为空时全部记新增。`fileDiff` 不进 plan，不影响指纹和 apply；approve 前据此确认影响面，计数不为 0 而本次没改表时先查生产产物是否漏导。
- **审批**：`approve --plan --by --reason` 三项必填。`--by` 写触发审批的入口名，不写登录名：`feature-build`（调用入口即授权的导表）或 `对话`（用户在对话里逐次确认；repo-maintain 中经用户在对话里确认的导表、调度代用户确认的导表也写 `对话 #<号>`，后者在 issue 里注明“调度代用户确认”），可带 ` #<issue号>`，如 `feature-build #156`、`对话 #59`，其他值 blocked。`--reason` 写授权来源（Git Bash 会把以 `/` 开头的值改写成 Git 安装路径，写成 `feature-build #<spec>` 这样不带前导斜杠；`--by` 或 `--reason` 以盘符路径开头时 blocked）；一份 plan 的审批只能被 apply 消费一次，再次 apply 即 blocked。plan 格式变化后旧 plan 一律 blocked，重新 preview。
- **apply**：按目标逐端运行生产脚本，产物与隔离清单逐文件比对。任一端失败即停止，消息写明失败端本身是否已写入、另一端是否已写入；不自动回滚或重试。通过即退出码 0，随后按输出的下一步提示刷新并编译 Unity Editor，再跑 `verify --profile code`。
- **超时**：先核对真实状态，不自动重放。

## 导表脚本

已明确授权直接运行脚本时，两端用 `gen_bin_all_lazyload`，Windows 非交互调用设置 `AUTO_CONTINUE`：

```powershell
cmd /c "set AI_MODE=1 && set AUTO_CONTINUE=1 && GameConfig\GenerateTool_Binary\gen_bin_all_lazyload.bat"
```

脚本：每平台一个参数化脚本 `gen_bin.{bat,sh} <client|server|all> <standard|lazyload>`，`lazyload` 使用对应 LazyLoad 模板，非法参数打印用法并非零退出。两端 Luban 调用带 `--strict`：引用、主键、范围等校验错误时非零退出，但报错前产物可能已写出，生产目录以 Workflow preview → approve → apply 拦截为准。`gen_bin_{client,server,all}_lazyload.{bat,sh}` 是一行薄入口，供 Unity 菜单、`Tools/BuildTools/build_*` 和 `GameConfig/` 根目录三个 `*转表工具_Bin.bat` 调用；Workflow 直接调 `gen_bin`。

脚本行为：

1. 用脚本所在目录的绝对路径调用 `path_define.*`，不依赖当前目录，设了 `NoDefaultCurrentDirectoryInExePath=1` 也可运行。`path_define.*` 不入库，从已跟踪的 `path_define_tmp.*` 复制得到；缺失时立即非零退出，不调用 Luban。
2. 复制桥接文件：先建目标目录再非交互复制单个文件，复制失败该端即失败。客户端 `ConfigSystem.cs`、`ExternalTypeUtil.cs` 到 `GameProto/`，服务端 `ConfigSystem.cs` 到 `GameServer/Server/Entity/Generate/`，来源为 `CustomTemplate/{Client,Server}/Bin/`。
3. 调用 Luban：`-t client|server -c cs-bin -d bin -d json -x code.lineEnding=lf -x data.lineEnding=lf`，输出目录取自 `path_define.*`。生成代码与 JSON 都是 LF，手工运行与 Workflow 结果一致。
4. 单端退出码为该端结果；`all` 先客户端后服务端，两端都会执行，任一端失败即非零退出。
5. `.sh` 不暂停。`.bat` 设置 `AUTO_CONTINUE` 时不暂停；未设置时只在结束时暂停一次。
6. `Tools\split_sheets.py` 的前置拆表与后置清理已注释；需要 Sheet 级 `#xxx-xxx` 拆表时手动执行。

内测变体：功能参数配置表的 `EnvironmentId@invite`、`InviteOnly@invite` 只由内测部署与出包脚本经 `--variant default=invite` 导出 Binary 到仓库外暂存目录（代码沿用已生成的），不写生产目录，默认导出不受影响；见 [云端内测部署](../../../../GameServer/Tests/MergeAuthority/README.md#云端内测部署)。

## 运行时加载

`ConfigSystem` 位于 `GameUnity/Assets/Scripts/HotFix/GameProto/ConfigSystem.cs`。

- `ConfigSystem.Instance.Tables` 首次访问时自动 `Load()`。
- `Load()` 构造 `new Tables(LoadByteBuf)`。
- `LoadByteBuf(string file)` 通过 `IResourceModule.LoadAsset<TextAsset>(file)` 加载资源，取 `textAsset.bytes` 后调用 `UnloadAsset(textAsset)`，再包装为 `Luban.ByteBuf`；不长期持有 `TextAsset`。
- `Reload()` 在已初始化后调用 `m_tables.Reload()`。

注意：当前实现通过 `ModuleSystem.GetModule<IResourceModule>()` 取资源模块；若项目规范和实际代码不同，先信任实际代码并标注差异。

## Excel 结构

普通表通常使用以下标记行：

1. `##var`：字段名
2. `##type`：字段类型
3. `##group`：导出分组（可选）
4. `##`：字段说明（可有多行）

这些是标记类型，不是固定行号。实际 Sheet 可能有多行 `##var/##type`、额外注释或纵表结构；修改前必须读取当前 Sheet 的全部标记行并保留原始顺序。

数据从全部结构标记行之后开始。常用分组：

- `c`：客户端
- `s`：服务端
- `e`：扩展分组，按项目约定使用

## 表定义

DGame 当前支持三种表来源；默认仍推荐 `__tables__.xlsx` 显式注册：

1. `__tables__.xlsx` 显式注册：推荐方式，适合需要 `mode`、`index`、`tags` 等明确控制的表。
2. 文件级自动导入：`GameConfig/Datas/#<value_type>-<comment>.xlsx`，Luban 自动生成 `Tb<value_type>`，不需要注册；DGame 支持但不默认推荐。
3. Sheet 级拆表扩展：任意业务 Excel 中的 sheet 命名为 `#<value_type>-<comment>`，手动执行 `GameConfig/Tools/split_sheets.py` 后会生成临时 `#<value_type>-<comment>.xlsx`，再交给 Luban 自动导入；当前默认导表脚本不会自动调用该拆表步骤，DGame 支持但仍按自动导入场景谨慎使用。

`__tables__.xlsx` 常用字段：

- `full_name`：表类名，如 `TbItemConfig`
- `value_type`：行类型，如 `ItemConfig`
- `input`：业务 Excel 文件
- `index`：主键字段
- `mode`：`map`、`one`、`list` 等
- `tags`：额外行为，如 `group_by:GroupID`

`group_by` 优先写在 `__tables__.xlsx` 的 `tags` 里，不要手改生成代码补索引。

### 按 GroupId 快速访问

在需要按组查询的表对应的 `__tables__.xlsx` 行，将 `tags` 设置为 `group_by:GroupId`（字段名必须与业务表中的字段完全一致）。导表后会生成按组索引，例如：

```csharp
var steps = TbGuideStepConfig.GetListByGroupId(groupId);
var groups = TbGuideStepConfig.GroupedDataMap;
```

生成代码中对应 `_groupedDataMap`、`GroupedDataMap` 和 `GetListByGroupId(int)`，不要手动修改 `GameProto` 生成文件。

### `read_schema_from_file` 注意事项

`__tables__.xlsx` 的 `read_schema_from_file` 必须根据表结构配置为正确的 `true` 或 `false`：`true` 从业务 Excel 的 `##var/##type/##group` 表头读取字段定义，`false` 使用项目 Defines/schema 中的定义。配置错误会导致 schema 读取失败或导表失败；修改后应先校验 `__tables__.xlsx`，再运行导表脚本。

自动导入命名规则：

- 文件：`#SkillCfg-技能表.xlsx` -> `value_type=SkillCfg` -> 生成 `TbSkillCfg`
- Sheet：`#SkillCfg-技能表` -> 导表前拆成临时 `#SkillCfg-技能表.xlsx`
- 若 Datas 根目录已有同名 `#value_type*.xlsx`，Sheet 拆分会跳过，避免重复成表。

## 业务封装

业务层优先通过 `GameLogic/ConfigMgr/XxxConfigMgr` 访问配置；`TbXXX` 只放在管理器内部封装：

```csharp
using GameProto;

namespace GameLogic
{
    public sealed class ItemConfigMgr : Singleton<ItemConfigMgr>
    {
        public ItemConfig GetOrDefault(int itemId) => TbItemConfig.GetOrDefault(itemId);

        public bool TryGetValue(int itemId, out ItemConfig cfg) => TbItemConfig.TryGetValue(itemId, out cfg);

        public bool ContainsKey(int itemId) => TbItemConfig.ContainsKey(itemId);
    }
}
```

这样可以收口默认值、索引、兼容字段和表结构变化。

## 兼容性注意事项

配置结构改动会同时影响热更代码（`GameProto/LubanConfig/` 由 HybridCLR 热更程序集加载）与热更资源（`Binary/` 二进制数据由 YooAsset 分发），改字段前先评估兼容性：

- **新增字段**：不能假设二进制前向兼容；`cs-bin` 按生成的顺序读取字段，应重新导出并成对更新代码和 Binary。
- **删除字段**：不兼容，仍引用该字段的代码会编译报错，旧二进制数据需重新导出。
- **修改字段类型**：不兼容，需同步改数据、重新导表、更新引用代码。
- **重命名字段/表**：不兼容，等价于删除加新增，会影响热更包，需代码与数据同版本更新。
- **代码与数据必须同版本发布**：`GameProto/LubanConfig/` 生成代码与 `Binary/` 数据是一对，只热更其一会导致反序列化错乱。
- 生成代码（`GameProto/LubanConfig/`）不要手改，下次导表会覆盖；`ConfigSystem.cs`、`ExternalTypeUtil.cs` 由 `CustomTemplate/` 模板复制而来，改动应落在模板而非 `GameProto/` 目录。
