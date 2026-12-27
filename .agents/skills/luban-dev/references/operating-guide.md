# Luban 配置表操作指南

本文档是 `luban_helper.py` 脚本的完整命令说明，包含所有命令的参数详解、Excel 结构说明、数据填写格式和注释约定。

## 基础参数

**执行方式**：
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas <command>
```

**注意**：`--data-dir` 必须放在子命令之前。PowerShell 中使用分号 `;` 作为命令分隔符，不要使用 `&&`。

helper 依赖 `openpyxl`，依赖定义见 [requirements.txt](../scripts/requirements.txt)。不写字段分组时的结果见 [分组不写时](#分组不写时)。编译后的结构和最终校验使用 [官方工具](official-ai.md)。

PowerShell 中传递 JSON 前先查相应子命令的 `--help`；仅在该命令支持 `--file` 时从文件读取，例如 `bean add --file`。不要将它当作所有写入命令的通用参数。

表尾空白行警告先用 `cleanup blank-rows TABLE` 预览，确认 `last_data_row` 后再加 `--apply`；只清理尾部全空行，不删除中间空行或含业务数据的行。

### 退出码

全部命令相同，只看退出码就能判断成败；失败时都会打印原因。

| 退出码 | 含义 |
|---|---|
| 0 | 成功。包括幂等跳过（重复登记同样内容、重复禁用或启用、主键和内容都相同的行）、列表结果为空、`diff` 有差异 |
| 1 | 失败。包括找不到表、Sheet 或文件，查询没找到（`get`、`query`、`resolve`、`ref`、`type info` / `search`、`variant list`），`validate` 有错误，`type validate` 无效，`batch` 或 `import` 有任一项失败（其余项已写入），JSON 内容写坏，要更新却一项都没给，删除时没有确认（非交互运行要加 `--force`） |
| 2 | 参数用法错误：缺少子命令或必填参数，选项互相冲突（如行索引与 `--key`、`--data` 与 `--file` 同给），取值不支持（如 `import --mode replace`、负的 `--limit`） |

### 数据位置与 `--sheet`

带表名的命令（`field`、`row`、`export`、`import`、`batch`、`table get`、`tag`、`validate` 等）按同一规则找文件和 Sheet：

- 不给 `--sheet`：用缺省位置（`validate`、`row get` 和 `--key` 查全部位置）。input 带 `@Sheet` 时取该 Sheet，否则取文件的活动 Sheet；多文件表（input 逗号分隔，如 TbTextConfig）的缺省位置落在最后一个文件。
- `--sheet <名>`：在表的全部 input 文件里找这个 Sheet，例如 `field list TbTextConfig --sheet 道具表文本` 找到 `通用/文本配置表.xlsx`。
  - 多个文件里有同名 Sheet 时拒绝，退出 1，并按 `<相对路径>@Sheet` 列出候选；只有 `row add`、`batch rows` 能用 `--target` 指定其中一个。
  - 哪个文件都没有时报 `Sheet '<名>' 不存在`。
- `--target`：只有 `row add`、`batch rows` 有，见 [row add](#row-add---添加数据行)；与 `--sheet` 同给是用法错误，退出 2。

### 参数类型说明

本工具参数分为两类：

| 类型 | 格式 | 说明 | 示例 |
|------|------|------|------|
| **位置参数** | 大写显示（如 `NAME`、`TABLE`） | 不带 `--` 前缀，按位置顺序传值 | `table get TbItemConfig` |
| **可选参数** | `--参数名 值` | 带 `--` 前缀，可省略 | `--comment "道具表"` |

**常见错误**：
```bash
# 错误 — 位置参数不能加 -- 前缀
python .agents/skills/luban-dev/scripts/luban_helper.py table get --name TbItemConfig

# 正确 — 位置参数直接传值
python .agents/skills/luban-dev/scripts/luban_helper.py table get TbItemConfig
```

---

## 枚举操作

### enum list - 列出所有枚举
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum list
```

### enum get - 查询枚举详情
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum get test.ETestQuality
```

**参数**：`name`（位置参数）— 枚举名称

### enum add - 新增枚举
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum add test.EWeaponType --sheet 通用 --values "SWORD=1:剑,BOW=2:弓,STAFF=3:法杖" --comment "武器类型"
```

**参数**：
- `name`（位置参数）— 枚举全名（包含模块，如 `test.EWeaponType`）
- `--sheet`: 必填，写入 `__enums__.xlsx` 的哪一页（如二合玩法的枚举写 `二合`）；页不存在时报错并列出可选页
- `--values`: 枚举值，格式 `name=value:alias,name2=value2:alias2`
- `--comment`: 枚举注释
- `--flags`: 是否为标志枚举（可选）

### enum delete - 删除枚举
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum delete test.EWeaponType
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum delete test.EWeaponType --force  # 强制删除
```

**参数**：
- `name`（位置参数）— 枚举名称
- `--force`: 强制删除，忽略引用检查

### enum update - 更新枚举属性
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum update test.EWeaponType --comment "武器类型枚举"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum update test.EWeaponType --flags
```

**参数**：
- `name`（位置参数）— 枚举名称
- `--comment`: 注释
- `--flags`: 是否为标志枚举

### enum add-item - 给已有枚举加一项
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas enum add-item test.EWeaponType SPEAR --value 4 --alias 长枪 --comment "长柄武器"
```

插在该枚举最后一项之后，原有注释和各行顺序不变；不要为加一项删掉枚举重建。

**参数**：
- `name`、`item`（位置参数）— 枚举名称、新项名称
- `--value`: 必填，整数；项名或值已存在时报错、不写入、退出码 1
- `--alias`、`--comment`: 新项的别名、注释（可选）

---

## Bean 操作

### bean list - 列出所有 Bean
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean list
```

### bean get - 查询 Bean 详情
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean get test.TestBean1
```

**参数**：`name`（位置参数）— Bean 名称

### bean add - 新增 Bean
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean add test.Weapon --fields "attack:int:攻击力,speed:float:攻击速度" --parent Item --comment "武器"
```

**参数**：
- `name`（位置参数）— Bean 全名（包含模块）
- `--fields`: 字段定义，格式 `name:type:comment:group,name2:type2:comment2`（comment、group 可选）或 JSON 数组；只在方括号、圆括号外的逗号处切分，`int#range=[0,255]` 可直接写，`list,int` 这类括号外带逗号的类型用 JSON。要建空 Bean 时写 `--fields "[]"`
- `--file`: 从 JSON 文件读取字段定义
- `--parent`: 父类名称（可选）
- `--comment`: Bean 注释（可选）
- `--value-type`: 是否为值类型（0=普通类，1=值类型/struct）
- `--sep`: 分隔符（用于 list 类型元素分隔）
- `--group`: Bean 的分组（如 `c`、`c,s`），不填时两端都导；字段的分组见 [分组不写时](#分组不写时)

**字段参数写坏时**（`bean add`、`table add`、`batch fields`、`auto create` 相同）：解析失败、没有字段、字段缺名字或类型、名字重复，都不写任何文件，退出 1。

### bean delete - 删除 Bean
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean delete test.Weapon
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean delete test.Weapon --force  # 强制删除
```

**参数**：
- `name`（位置参数）— Bean 名称
- `--force`: 强制删除，忽略引用检查

### bean update - 更新 Bean 属性
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean update test.ItemList --sep "|"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean update test.ItemList --comment "道具列表"
```

**参数**：
- `name`（位置参数）— Bean 名称
- `--sep`: 分隔符（用于 list 类型元素分隔）
- `--comment`: 注释
- `--alias`: 别名
- `--parent`: 父类名称
- `--value-type`: 是否为值类型
- `--group`: 分组，`""` 表示两端都导

**分隔符说明**：

| 分隔符 | 数据格式示例 | 说明 |
|--------|-------------|------|
| 默认 `;` | `1001,10;2003,50;5003,10` | 默认分隔符 |
| `|` | `1001,10|2003,50|5003,10` | 更清晰（推荐） |
| `#` | `1001,10#2003,50#5003,10` | 自定义分隔符 |

### bean field add / update / delete - Bean 字段的增改删
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean field add test.Weapon range float --comment "射程"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean field update test.Weapon range --new-name distance --type int --group c --comment "距离"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas bean field delete test.Weapon distance --force
```

**参数**：
- `bean`、`name`（位置参数）— Bean 名称、字段名；`add` 还有位置参数 `type`，`list,int` 可直接写
- `add`：`--comment`、`--alias`、`--group`。加在最后一个字段之后；分组见 [分组不写时](#分组不写时)
- `update`：`--new-name`、`--type`、`--comment`、`--group`，只改给出的几项；注释和分组给 `""` 表示清空
- `delete`：`--force` 跳过确认

字段顺序就是单元格里的填写顺序。增删已被引用的 Bean 的字段后，用 `ref` 找到引用处，改表数据并跑官方校验。

---

## 表操作

### table list - 列出所有表
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table list
```

### table get - 查询表详情
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table get TbItemConfig
```

**参数**：`name`（位置参数）— 表名称

### table add - 新增配置表
```bash
# 默认在 __tables__.xlsx 中显式注册（DGame 推荐）
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table add TbItemConfig --fields "id:int:道具ID,name:string:道具名称" --comment "道具表"

# 使用 # 前缀自动导入格式（DGame 支持但不默认推荐）
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table add TbItemConfig --fields "id:int:道具ID,name:string:道具名称" --auto-import
```

**参数**：
- `name`（位置参数）— 表全名（包含模块，如 `TbItemConfig`）
- `--fields`: 字段定义，格式 `name:type:comment:group`（group 可选）
- `--value-type`: 值类型
- `--input`: 数据文件名
- `--sheet`: Sheet名称。单 Sheet 表不要传，传了会登记成 `<目录>/<sheet>@<文件>`，与同目录其他表的纯路径不一致
- `--mode`: 模式
- `--comment`: 表注释
- `--index`: 主键定义（如 `id` 或 `id1+id2`）
- `--read-schema-from-file` / `--schema-in-defines`: 明确指定 schema 来自业务 Excel 标记行或 Defines；不建议省略，工具会根据实际输入表头记录布尔值。
- `--groups`: 没写分组的字段统一用的分组（如 `c,s`）；不填时见 [分组不写时](#分组不写时)
- `--output`: 登记行 K 列输出文件名
- `--auto-import`: 使用 `#` 前缀自动导入格式（DGame 支持但不默认推荐，默认在 `__tables__.xlsx` 显式注册）
- `--vertical`: 生成工程现有版式的纵表（A1 `##column#var`，见下方「纵表（单例表）」）

**显式注册方式**（默认，DGame 推荐）：
- 创建对应的数据 xlsx 文件，并按 `table register` 的写入规则在 `__tables__.xlsx` 加登记行。H 列只在全部字段都写了分组且相同时写入，否则留空；`--input` 指向已有表头的 Sheet 时，以 Sheet 里的字段分组为准
- 表名已登记时拒绝；只改登记用 `table register <全名> --update`

### table register / unregister - 只登记或注销表（不建、不改源表）
```bash
# 登记：同名同内容跳过（退出 0，文件不变）；同名不同内容报错并逐列列出差异（退出 1）
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table register TbMergeShopConfig --value-type MergeShopConfig --read-schema-from-file true --input "二合/商城配置表.xlsx" --index "" --mode one --group "" --comment "商城配置表" --tags "" --output ""

# 只覆盖给出的列，其余列不变
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table register TbMergeShopConfig --group c --update

# 只删登记行，源表文件保留
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table unregister TbMergeShopConfig
```

- 列参数对应 `__tables__.xlsx` 的 C–K 列：`--value-type`、`--read-schema-from-file true|false`、`--input`、`--index`、`--mode`、`--group`、`--comment`、`--tags`、`--output`。
- “同内容”按全部列比较，没给出的列按空值算；所以票证据记完整一行、重放时全部列都给出，变基后在 `main` 的表上原样重跑即可。
- `--update` 只覆盖给出的列，要清空某列就给空串（如 `--tags ""`）。新登记必须给出 `--value-type` 与 `--input`。
- 新行写在最后一个非空行之后（表尾空白格式行不影响）。A 列为 `##` 的行和只有 B 列有值的分区标题行（如“二合玩法”）不算登记行，查重与 `table list` 都跳过它们。

**自动导入格式**（`--auto-import`，支持但不默认推荐）：
- 文件名格式：`#表名-注释.xlsx`
- Luban 自动识别，无需在 `__tables__.xlsx` 中声明
- DGame 还支持 sheet 名 `#表名-注释`，需要手动运行 `GameConfig/Tools/split_sheets.py` 拆成临时 `#` 文件后再导表

### table delete - 删除配置表
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table delete TbItemConfig
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table delete TbItemConfig --delete-data  # 同时删除数据文件
```

**参数**：
- `name`（位置参数）— 表名称
- `--delete-data`: 同时删除数据文件

### table update - 更新表属性
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table update TbItemConfig --comment "道具配置表"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table update TbItemConfig --input "道具配置表_v2.xlsx"
```

**参数**：
- `name`（位置参数）— 表名称
- `--comment`: 注释
- `--input`: 输入文件名
- `--mode`: 模式
- `--value-type`: 值类型

### table check-legacy - 列出显式注册表及可选自动导入文件名
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table check-legacy
```

### table migrate-auto - 禁用：DGame 默认不迁移到自动导入格式
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table migrate-auto
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table migrate-auto TbItemConfig  # 迁移指定表
```

**参数**：`name`（位置参数，可选）— 表名称，不指定则迁移所有

### 纵表（单例表）
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas table add TbGlobalConfig --fields "GuildOpenLevel:int:公会开启等级,BagInitSize:int:初始格子数" --input "二合/全局配置表.xlsx" --comment "全局配置" --vertical
```

生成的版式与工程现有竖表一致（见 [excel-format.md](excel-format.md#纵表vertical-table)），Sheet 名取文件名，登记 `mode=one`、input 只写文件路径。值列按类型给默认值（数值 0、bool false，其余留空）。类型里带逗号（如 `(list#sep=;),int`）时 `--fields` 用 JSON 数组。纵表上的命令：
- `field list` / `row get <表> --field <字段名> --value -`：读字段、类型、值、分组、注释
- `row update <表> --key <字段名> --data '{"value": 120}'`（或 `{"<字段名>": 120}`）：只改值列
- `field add` / `field update` / `field delete`：加、改、删一个字段行；`row add` / `row delete` 拒绝

---

## 字段操作

### field list - 列出表的所有字段
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field list TbItemConfig
```

**参数**：`table`（位置参数）— 表名称

有横向续列的数组字段（见 [excel-format.md](excel-format.md#数组横向续列)）多出两项，`--lang` 的索引和语言名都从这里取：
```json
{"name": "Content", "type": "array,string", "column": 4, "columns": "E:F", "langs": ["中国", "欧美"]}
```

### field add - 添加字段
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field add TbItemConfig desc --type "string" --comment "道具描述"
```

**参数**：
- `table`（位置参数）— 表名称
- `name`（位置参数）— 字段名
- `--type`: 字段类型，必须给出；不给时拒绝，退出 1
- `--comment`: 字段注释，用 `|` 依次写进各行 `##` 注释，空段跳过那一行（`"|说明"` 只写第二行）；段数超过表头现有注释行数时拒绝，不加行
- `--group`: 字段分组（可选），见 [分组不写时](#分组不写时)
- `--sheet`: Sheet名称
- `--position N`: 插到 `field list` 的第 N 个字段之前（从 0 开始，备注列和多列字段的续列不计数）；-1 或超出范围表示末尾

**横表表头**（`field`、`variant add`、`multirow`、`batch fields` 相同）：
- 一个字段占的列是 `##var` 行里盖住它的合并区，没有合并区就是一列，所以占多列的字段（文本表 `Content`、引导表 `StepParam` 和各 `Pos`）必须在 `##var` 行把它的列合并。插列、删列时表头合并区跟着平移，不会插进多列字段中间；写入时顺带删掉没有内容的列。
- 保存前先写临时文件再读回。除本次改的字段外，其余字段的名字、类型、分组、列数有任何变化就列出差异、退出 1，不动原文件。
- 只保证表头合并区；列宽、条件格式、数据验证和公式里引用的列不随之调整。
- 文件里已有字段名被合并区盖住时，`validate` 报错，任何写命令都拒绝并点出字段；先改好合并区再写。要写的格子被别处的合并区盖住（如注释跨字段合并）时同样拒绝，并点出格子和合并区。
- 改名、启用、禁用的结果与已有字段重名时拒绝。

纵表上加的是一个字段行（字段、类型、分组、注释），值列留空，再用 `row update --key <字段名>` 填；`field delete` 删该字段行。

#### 分组不写时

横表、纵表、`batch fields` 和 Bean 字段相同，不看字段名：
- 该 Sheet（Bean）现有字段的分组全部相同就沿用，否则留空；`--group ""`（JSON 里 `"group": ""`）是明确留空。`batch fields` 按加之前的表决定。新建的表和 Bean 没有现有字段，留空。`variant add` 的列沿用原字段的分组。
- 留空表示客户端和服务端都导；表登记（或 Bean 自己）的 `group` 只有一端时，字段也只到那一端。
- 写入后打印“导出到: …”，与预期不符就用 `field update --group` 改。
- 表头没有 `##group` 行（纵表为列）时，给出分组会被拒绝，退出 1。

### field update - 修改字段
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field update TbItemConfig desc --new-name "description" --comment "详细描述"
```

**参数**：
- `table`（位置参数）— 表名称
- `name`（位置参数）— 原字段名
- `--new-name`: 新字段名
- `--type`: 新类型；多行 `##type` 按行使用 `|` 分隔，例如 `Bean?|int`。只传一个类型会清空该字段的所有续行；类型段数量超过现有 `##type` 行数会拒绝修改。
- `--comment`: 新注释，规则同 `field add`；整组替换，没给到的注释行清空（文本表 `Content` 的首个语言名在第二行注释里）
- `--group`: 新分组，`--group ""` 清空；改完打印“导出到: …”
- `--sheet`: Sheet名称

纵表按字段名定位行，参数相同，只改给出的列；改值用 `row update`。

### field delete - 删除字段（危险操作）
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field delete TbItemConfig desc
```

**参数**：
- `table`（位置参数）— 表名称
- `name`（位置参数）— 字段名
- `--sheet`: Sheet名称
- `--force`: 强制删除，跳过确认

占多列的字段连同全部续列和合并区一起删除。

**警告**：删除字段会同时删除该字段的所有数据。

### field disable / enable - 禁用/启用字段
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field disable TbItemConfig desc
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas field enable TbItemConfig desc
```

**参数**：
- `table`（位置参数）— 表名称
- `name`（位置参数）— 字段名
- `--sheet`: Sheet名称

禁用字段通过在字段名前添加 `##` 前缀实现，Luban 导表时会忽略该字段，但数据保留。

---

## 数据行操作

### row list - 列出数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row list TbItemConfig
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row list TbItemConfig --start 10 --limit 20
```

**参数**：`table`（位置参数）— 表名称

数据区里 A 列以 `##` 开头的注释行和字段列全空的行不算数据（`row get`、`row query`、`export`、`validate` 相同），`_index` 按其余的行从 0 连续编号。多行 `##type` 的表，字段类型取父字段（第一行）的类型。

默认只返回 100 行（`row query` 相同）。截断时 stderr 提示“共 N 行，只显示前 M 行”，用 `--limit` 调大。

有横向续列的数组字段只输出首列（`row query`、`export` 相同），要全部语言列用 `row get`。

### row get - 按字段值查询数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row get TbItemConfig --field id --value 1004
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row get TbItemConfig --field name --value "屠龙刀"
```

**参数**：
- `table`（位置参数）— 表名称
- `--field`: 字段名
- `--value`: 字段值
- `--sheet`: Sheet名称；不给时遍历表的全部 input 文件和 Sheet

**返回示例**：
```json
{"id": 1004, "name": "烈焰剑", "type": "Weapon", "quality": 4}
{"ID": 51000001, "ArgNum": null, "Content": ["仓库背包", "Backpack"]}
```

有横向续列的数组字段返回全部语言列（空列为 `null`）；纵表返回 `{"name", "type", "comment", "group", "value"}`，`--value` 不参与查找。

### row query - 多条件查询
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row query TbItemConfig --conditions '{"type":"Weapon","quality":5}'
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row query TbItemConfig --conditions '{"type":"Consumable"}' --limit 10
```

**参数**：
- `table`（位置参数）— 表名称
- `--conditions`: 查询条件 JSON
- `--sheet`: Sheet名称
- `--limit`: 返回行数限制

### row add - 添加数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row add TbItemConfig --data '{"id":1001,"name":"宝剑","count":1}'
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row add TbTextConfig --data '{"ID":51000100,"Content":["背包","Bag"]}' --target 二合/界面文本表.xlsx@界面文本
```

**参数**：
- `table`（位置参数）— 表名称
- `--data`: 数据 JSON 格式
- `--file`: 从 JSON 文件读取数据（推荐用于 PowerShell）
- `--sheet`: Sheet名称
- `--update`: 同主键不同内容时覆盖给出的字段
- `--target <相对路径>[@Sheet]`: 写入位置，路径相对 `--data-dir`；也接受 `__tables__.xlsx` input 列的 `Sheet@<相对路径>`（以 `.xlsx` / `.xlsm` 结尾的一侧是文件）；所在文件有多个 Sheet 时必须带 Sheet，不能与 `--sheet` 同给
- `--lang <索引|语言名>`: 有横向续列的数组字段只写一列（取值见 `field list` 的 `langs`）

**数组横向续列**（`row add` / `row update` 相同）：JSON 数组只写给出的前几列，其余语言列不变；`--lang` 只写那一列，值给单个；单值不带 `--lang` 只写首列（旧行为）。数组长度超过续列数、`--lang` 越界或不认识时拒绝，不写任何格。

**备注列**（`row add` / `row update` / `batch rows` / `import` 相同）：键写它在 `##var` 行里的名字，如 `{"ID":51000100,"##备注":"背包标题"}`；没给出的备注列不参与同内容比较。键既不是字段也不是备注列时拒绝，退出 1，不写任何格（批量时一行都不写）。

**按主键幂等**：主键是登记的 `index` 字段，缺省为首个字段；`a+b` 联合主键各列都相等才算同一行，`a,b` 多主键任一列相等即算；`mode=one` 的表，以及 `mode=list` 且没有 `index` 的表不查重。查重遍历表的全部 input 文件和 Sheet（不带 `@` 的文件取全部 `##` 开头的 Sheet，`#` 开头的 Sheet 属于另一张表）：
- 同主键同内容 → 跳过，退出 0；没给出的字段按空值比较
- 同主键不同内容 → 报错并逐字段列出差异，退出 1；加 `--update` 只覆盖给出的字段（值为 `null` 的清空该格），写在原行所在位置
- 主键已出现在多处 → 报错列出位置，先修数据
- 数组续列与写入口径一致：给数组时只比给出的那几列（差异写成 `Content[欧美]`），`--lang` 只比那一列，单值只比首列；票证据记 `row get` 得到的整组数组，重放时就覆盖全部语言列
- 纵表（`mode=one`）没有数据行，`row add` 拒绝，加字段用 `field add`

**写入位置**：多文件或多 Sheet 的表（如 TbTextConfig）不给 `--target` 时仍写 helper 缺省解析到的位置，并提示可用 `--target`（`batch rows`、`import` 只提示一次；`import` 没有 `--target`，要指定位置改用 `batch rows`）。这类表的票证据里，重放命令必须带 `--target`：行在 `main` 上还不存在时，不带就会落进缺省位置。

**智能插入**：数据行按横表模型认定（`##` 注释行与空行不算），存在数值 `id` 字段时按升序插入到合适位置。操作遵循最小改动原则，只修改目标表和目标行。
- ID 在中间 → 插到第一条 ID 更大的数据行之前
- ID 最大或没有数值 ID → 写在最后一个非空行（含 `##` 注释行）之后，表尾预格式化的空白行不算

### row update - 更新数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row update TbItemConfig 0 --data '{"name":"神剑"}'
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row update TbTextConfig --key 51000001 --lang 欧美 --data '{"Content":"Backpack"}'
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row update TbMergeShopConfig --key StaminaPerPurchase --data '{"value":120}'
```

**参数**：
- `table`（位置参数）— 表名称
- `index`（位置参数）— 行索引，即 `row list` 的 `_index`；与 `--key` 只给一个，规则见下方「按行索引」
- `--key`: 主键值，遍历全部 input 文件和 Sheet 定位；联合 / 多主键表拒绝，主键出现在多处时报错。纵表上是字段名，`--data` 写 `{"value": 值}` 或 `{"<字段名>": 值}`，只改值列；纵表不接受行索引
- `--data`: 更新数据 JSON 格式；带 `--key` 时值为 `null` 的字段清空该格，按行索引时 `null` 不写（旧行为）
- `--file`: 从 JSON 文件读取数据
- `--sheet`: Sheet名称（与 `--key` 同给时只在该 Sheet 中找）
- `--lang <索引|语言名>`: 数组横向续列只写一列，规则同 `row add`

### row delete - 删除数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row delete TbItemConfig 0
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row delete TbItemConfig 0 --force
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas row delete TbTextConfig --key 51000001 --force
```

**参数**：
- `table`（位置参数）— 表名称
- `index`（位置参数）— 行索引，即 `row list` 的 `_index`；与 `--key` 只给一个
- `--key`: 主键值，规则同 `row update`；纵表拒绝，删字段用 `field delete`
- `--sheet`: Sheet名称
- `--force`: 强制删除，跳过确认

**按行索引**（`row update`、`row delete`、`tag add`、`tag remove` 相同）：
- 行索引与 `row list` 的 `_index` 同源：取第 index 条数据行，`##` 注释行和空行不计。
- 越界（负数或不小于数据行数）时拒绝：退出 1，输出有效范围，不写文件。
- 变基重放仍优先用 `--key`：别的线增删行后，同一行的索引会变。

---

## 批量操作

### batch fields - 批量添加字段
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas batch fields TbItemConfig --data '[{"name":"price","type":"int","comment":"价格"},{"name":"quality","type":"int","comment":"品质"}]'
```

### batch rows - 批量添加数据行
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas batch rows TbItemConfig --data '[{"id":1001,"name":"宝剑"},{"id":1002,"name":"铁剑"}]'
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas batch rows TbTextConfig --data '[{"ID":51000100,"Content":["背包","Bag"]}]' --target 二合/界面文本表.xlsx@界面文本
```

**参数**：
- `table`（位置参数）— 表名称
- `--data`: JSON 数组数据
- `--sheet`: Sheet名称
- `--target`: 写入位置，同 `row add`；`--update`、`--lang` 不支持

---

## 导入导出

### export - 导出表数据为 JSON
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas export TbItemConfig
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas export TbItemConfig --output item_backup.json
```

**参数**：
- `table`（位置参数）— 表名称
- `--output`: 输出文件路径（默认打印到控制台）
- `--sheet`: Sheet名称

### import - 从 JSON 导入数据
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas import TbItemConfig item_backup.json
```

**参数**：
- `table`（位置参数）— 表名称
- `file`（位置参数）— 输入 JSON 文件路径
- `--sheet`: Sheet名称
- `--mode`: 当前仅实现 `append` 追加。`replace` 参数会被明确拒绝，不会降级为追加；需要替换时先使用 `row update/delete` 明确指定行，或补齐并验证真正的替换实现。

---

## 验证功能

### validate - 验证表数据
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas validate TbItemConfig
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas validate --all
```

**参数**：
- `table`（位置参数，可选）— 表名称，不指定则验证所有表
- `--sheet`: 只验证这个 Sheet；不给时验证表的全部 input 文件和 Sheet，多于一个位置时每条写明 `<相对路径>@Sheet`
- `--all`: 验证所有表

**验证内容**：
- 表结构完整性（##var、##type 行，字段名是否被表头合并区盖住）
- 字段定义检查
- 数据类型验证

---

## 其他命令

### ref - 引用完整性检查
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas ref test.RewardItem
```

**参数**：`type`（位置参数）— 类型名称（枚举或 Bean）

### template - 配置模板
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas template list
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas template create item TbEquip --module test
```

**参数**（template create）：
- `template`（位置参数）— 模板名称
- `table`（位置参数）— 表名称（不含模块）
- `--module`: 模块名
- `--input`: 输入文件名

### rename - 重命名表
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas rename TbItemConfig TbItemConfigNew
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas rename TbItemConfig TbItemConfigNew --migrate-data
```

**参数**：
- `old_name`（位置参数）— 原表名
- `new_name`（位置参数）— 新表名
- `--migrate-data`: 迁移数据文件

### copy - 复制表
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas copy TbItemConfig TbItemConfigCopy
```

**参数**：
- `source`（位置参数）— 源表名
- `target`（位置参数）— 目标表名
- `--copy-data`: 复制数据文件

### diff - 差异对比
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas diff TbItemConfig TbItemConfigV2
```

**参数**：
- `table1`（位置参数）— 表1名称
- `table2`（位置参数）— 表2名称或 JSON 文件
- `--json`: table2 是 JSON 文件路径

### auto - 自动导入表操作（支持但不默认推荐）
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas auto list
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas auto create #ItemConfig --fields "id:int:ID,name:string:名称"
```

**参数**（auto create）：
- `name`（位置参数）— 表名（如 `#ItemConfig` 或 `#ItemConfig-道具表`）
- `--fields`: 字段定义（必填），格式 `name:type:comment:group`（comment、group 可选）或 JSON 数组

### alias - 常量别名操作
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas alias list
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas alias add MAX_LEVEL 100 --comment "最大等级"
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas alias delete MAX_LEVEL
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas alias resolve MAX_LEVEL
```

**参数**（alias add）：
- `name`（位置参数）— 别名名
- `value`（位置参数）— 别名值
- `--comment`: 注释

### tag - 数据标签操作
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas tag list TbItemConfig
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas tag add TbItemConfig 0 TEST_TAG
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas tag remove TbItemConfig 0
```

**参数**（tag add）：
- `table`（位置参数）— 表名称
- `index`（位置参数）— 行索引，即 `row list` 的 `_index`，规则同 `row delete` 的「按行索引」；`tag list` 的 `row` 同此编号
- `tag`（位置参数）— 标签名
- `--sheet`: Sheet名称

### variant - 字段变体操作
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas variant list TbItemConfig name
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas variant add TbItemConfig name zh
```

**参数**（variant add）：
- `table`（位置参数）— 表名称
- `field`（位置参数）— 字段名
- `variant`（位置参数）— 变体名（如 zh, en）
- `--sheet`: Sheet名称

### multirow - 多行结构列表操作
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas multirow TbItemConfig rewards
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas multirow TbItemConfig rewards --disable
```

**参数**：
- `table`（位置参数）— 表名称
- `field`（位置参数）— 字段名
- `--disable`: 禁用多行结构
- `--sheet`: Sheet名称

### cache - 缓存操作
```bash
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas cache build
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas cache clear
```

---

## Excel 结构说明

### 数据表结构
```
| ##var   | id  | name   | count   |
| ##type  | int | string | int     |
| ##      | 道具ID | 道具名称 | 堆叠数量  |
| ##group | c   | c      | c       |  ← 可选
```

### 纵表结构（单例表）
见 [excel-format.md](excel-format.md#纵表vertical-table)；生成用 `table add <表> --fields ... --vertical`。

### __enums__.xlsx 结构
- `full_name` 有值 = 枚举定义开始
- `full_name` 为空 = 上一枚举的枚举项
- `*items` 列（H列开始）= 枚举项数据

```
| ##var | full_name          | flags | unique | group | comment | tags | *items              |
|-------|-------------------|-------|--------|-------|---------|------|---------------------|
| ##var | name              | alias | value  | comment | tags  |      |                     |
| ##    | 全名              | 是否标志| 是否唯一 |       |         |      | 枚举名              |
|       | test.ETestQuality | False | True   |       |         |      | A | 白 | 1 | 最高品质 |
|       |                   |       |        |       |         |      | B | 黑 | 2 | 黑色的   |
```

### __beans__.xlsx 结构
- `full_name` 有值 = Bean 定义开始
- `full_name` 为空 = 上一 Bean 的字段
- `*fields` 列（J列开始）= 字段数据

```
| ##var | full_name      | parent | valueType  | sep    | alias | comment  | group | tags | *fields |       |        |       |          |      |          |
|-------|----------------|--------|------------|--------|-------|----------|-------|------|---------|-------|--------|-------|----------|------|----------|
| ##var |                |        |            |        |       |          |       |      | name    | alias | type   | group | comment  | tags | variants |
| ##    | 全名           | 父类   | 是否值类型 | 分隔符 | 别名  | 注释     | 分组  | 标签 | 字段名  | 别名  | 类型   | 分组  | 注释     | 标签 | 字段变体 |
|       | test.TestBean1 |        | 0          |        |       | 测试Bean | c     |      | x1      |       | int    |       | 最高品质 |      |          |
|       |                |        |            |        |       |          |       |      | x2      |       | string |       | 黑色的   |      |          |
```

---

## 数据填写格式

### 基本类型
| 类型 | 格式示例 |
|------|---------|
| int | `100` |
| string | `道具名称` |
| bool | `true` 或 `false` |
| float | `1.5` |

### 枚举类型
```
Weapon      # 枚举名
1           # 数值
```

### List 类型
```
# list<int>
1;2;3;4;5

# list<RewardItem> 简写格式（推荐）
1001,100;1002,20
```

### Map 类型
```
# map<int,string>
1,金币;2,钻石;3,体力
```

---

## 注释约定规范

在 Luban Excel 表格中，`##` 开头的行是注释行，会被 Luban 忽略。约定：

**`##var` 行和数据起始行之间的所有 `##` 开头的行，作为字段注释。**

```
行号 | A列   | B列      | C列       | D列
-----|------|----------|----------|-----------
1    | ##var| id       | name     | count      ← 字段名行
2    | ##type| int     | string   | int        ← 类型行
3    | ##   | 道具ID   | 道具名称  | 堆叠数量    ← 注释行1
4    | ##   | 唯一标识 |          |            ← 注释行2（可多行）
5    | ##group| c      | c        | c          ← 分组行（可选）
6    |      | 1        | 道具1    | 10         ← 数据起始行
```

**优点**：
- **零改动**：完全兼容现有 Luban，`##` 本来就是注释
- **向后兼容**：现有表格无需修改
- **灵活**：支持多行注释


## 带宏 `.xlsm` 配置表

带宏工作簿不能使用普通 `openpyxl` 写入流程。`keep_vba=True` 只能保留宏二进制，保存时仍可能重建工作簿并改变空字符串、格式或其他内容。

在 Windows 且安装 Excel 时，使用安全副本命令：

```powershell
python .agents/skills/luban-dev/scripts/luban_helper.py xlsm edit GameConfig/Datas/业务配置表.xlsm `
  --output GameConfig/Datas/业务配置表__edit_test.xlsm `
  --file changes.json
```

`changes.json` 格式：

```json
[
  {"sheet":"业务数据", "cell":"C10", "value":"示例值"},
  {"sheet":"业务数据", "cell":"F10", "value":1001}
]
```

命令会复制源文件、禁用宏自动执行、通过 Excel COM 写入、保存后重新打开并校验目标单元格。源文件不会被覆盖；确认输出文件和差异报告安全后，再人工替换正式文件。该流程依赖 Windows Excel，Linux/macOS 不支持。 示例中的文件名、工作表名和单元格仅用于说明格式，必须替换为实际配置表内容；`Card_卡牌总表.xlsm` 仅是本次安全性测试样例。


### 配置表修改安全约束

- 修改前先定位唯一的文件、Sheet、字段和数据行，禁止凭文件名猜测位置。
- 只写入用户要求的字段；未要求的字段保持原值，不用空值覆盖。
- 新增数据行不得制造空白间隔，不得删除或重排无关数据。
- 修改后必须重新读取并校验目标值、主键唯一性、数据连续性；失败时保留原文件不动。
- `.xlsm` 必须使用 `xlsm edit` 的 Excel COM 副本流程，禁止普通 row/field 写入命令直接保存。


## 导表空白行警告

Luban 如果提示某张表存在大量表尾空白数据，先执行预览：

```powershell
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas cleanup blank-rows TbItemConfig
```

确认输出的 `last_data_row`、`max_row` 和 `trailing_blank_rows` 后，再执行：

```powershell
python .agents/skills/luban-dev/scripts/luban_helper.py --data-dir GameConfig/Datas cleanup blank-rows TbItemConfig --apply
```

清理规则只删除最后一个非空行（数据行、`##` 注释行或任何有值的行）之后、各列都为空的连续行；不会删除中间空行、表头、注释行或任何含数据的行。`.xlsm` 不走此命令，必须使用 Excel COM 流程。清理后应重新运行 `validate --all` 和导表脚本。

## 多线共用表

界面文本、音效等多条开发线都会加行的表，各线只用 spec「开发线」分到的 ID 区段。源表是 xlsx，git 合并不了，后合入的线以 `main` 的表为准：

1. 每张票的证据按表列出本票加的登记行与数据行，统一写“主键 + JSON”；多文件或多 Sheet 的表（如 TbTextConfig）还要写 `--target`，否则重放会落进缺省位置。
2. 同步 `main` 后，在 `main` 的表上用 `table register` / `row add` 原样重放（同内容跳过，冲突会列出差异，见 [row add](#row-add---添加数据行)）。
3. 生成产物不手工合并，重放后重新走 preview → approve → apply。
