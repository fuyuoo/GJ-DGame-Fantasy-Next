# 二合玩法 Headless 验证

使用 .NET 10 SDK，从仓库根目录执行。摘要写入标准错误流，JSON 写入标准输出流。

```powershell
dotnet build GameHeadless --nologo
dotnet run --project GameHeadless --no-build > merge-report.json
dotnet run --project GameHeadless --no-build -- --replay merge-report.json > merge-replay.json
```

预设场景以 2×2 棋盘 `[A, A, A, A]` 开局。两次从第 0 格向第 1 格提交合成。第一次清空源格并在目标格产生 B，第二次返回 `EmptySource`。报告按操作顺序记录两次棋盘和领域事件，预期只有第一次产生合成事件。

`--replay` 使用报告里的初始棋盘、种子和带逻辑时间的指令重新执行，并比较版本、逐条结果、棋盘、事件和场景指标。通过退出码为 `0`，首条差异退出码为 `1`，参数或报告无法读取时退出码为 `2`。

规则位于 Unity 自动加载的内嵌包 `GameUnity/Packages/com.dgame.shared-gameplay`。Headless 通过 `GameShared/GameShared.csproj` 编译同一批源文件。宿主通过 `MergeGame.Submit` 执行，通过注册在 `MergeGame.Board` 的 `IMergeBoardQuery` 查询，通过 `MergeGame.ItemMerged` 接收提交后的合成事件。
