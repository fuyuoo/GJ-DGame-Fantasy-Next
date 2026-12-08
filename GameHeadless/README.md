# 二合玩法 Headless 验证

使用 .NET 10 SDK，从仓库根目录执行。摘要写入标准错误流，JSON 写入标准输出流。

```powershell
dotnet build GameHeadless --nologo
dotnet run --project GameHeadless --no-build > merge-report.json
dotnet run --project GameHeadless --no-build -- --replay merge-report.json > merge-replay.json
```

预设场景以初始棋盘表的 7×9 棋盘开局，按格子下标取前两对有合成结果的同 ID 棋子。第一对提交两次：第一次清空源格并在目标格产生棋子表配置的合成结果，第二次返回 `EmptySource`；随后合成第二对。报告按操作顺序记录三次棋盘和领域事件，以及每个棋子的合成结果（`mergeResults`）。格子状态的操作开关尚未接入规则。

规则配置由 `MergeRuleTables` 从服务端 Luban 生成代码和 `GameServer/Configs/Binary` 的 bin 产物转换成共享核心的 `MergeRules`，与服务端编译同一份转换文件。缺表、行数不对、缺字段或坏引用时逐条打印缺项（如 `MissingTable TbGameConfig`）并以退出码 `2` 停止装配。每次运行还会执行 `config-*` 固定用例，用受控输入核对这些缺项，结果写入报告的 `configurationCases`，不一致时作为首条差异。

`--replay` 使用报告里的初始棋盘、种子和带逻辑时间的指令重新执行，并比较版本、逐条结果、棋盘、事件和场景指标。通过退出码为 `0`，首条差异退出码为 `1`，参数或报告无法读取时退出码为 `2`。

规则位于 Unity 自动加载的内嵌包 `GameUnity/Packages/com.dgame.shared-gameplay`。Headless 通过 `GameShared/GameShared.csproj` 编译同一批源文件。宿主通过 `MergeGame.Submit` 执行，通过注册在 `MergeGame.Board` 的 `IMergeBoardQuery` 查询，通过 `MergeGame.ItemMerged` 接收提交后的合成事件。
