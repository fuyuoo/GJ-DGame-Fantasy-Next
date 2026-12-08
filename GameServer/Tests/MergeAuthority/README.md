# 在线合成权威验收

在仓库根目录使用 PowerShell 7、.NET 10 和本地 MongoDB 8 可执行文件运行。

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-Isolated.ps1 -MongoExe C:/path/to/mongod.exe
```

脚本生成固定 Headless 报告，使用回环地址、临时端口和独立 MongoDB 数据目录启动真实 Fantasy。客户端走 Authentication 注册与认证、Gate 登录及玩家玩法 RPC，按 Headless 报告比较合法合成和空源格拒绝的结果、棋盘和事件。测试丢弃首次确认作为应用层丢包模拟，并在 Fantasy 重启后通过正式登录和握手验证持久化状态。日志与报告位于 `.agents/runs/merge-authority-*`。

## Unity 离线与联机 PlayMode

准备 Python 3.11+、[Workflow 依赖](../../../.agents/scripts/requirements.txt)，确认 [项目 Unity CLI](../../../.agents/skills/unity-cli/references/operations.md#安装与验收) 可用。在本检出打开 `GameUnity` 的 Editor，从仓库根目录运行：

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-UnityOnline.ps1 -ProjectPath GameUnity -MongoExe C:/path/to/mongod.exe
```

该入口复用同一套回环 Fantasy 和 MongoDB 夹具。编译 Editor 后执行 `DGame.MergeBoard.PlayModeTests`，当前包含离线、在线及重连三个场景，所有发现的用例须通过。运行后清理本次夹具并停止隔离进程。服务日志位于 `.agents/runs/merge-authority-*`，Unity 编译和测试报告路径由 Workflow 输出。缺少 Editor、依赖或结果身份时返回非零。

## 客户端协议

- 通过 Gate 登录后，`C2G_OpenMergeRequest` 发送实际加载的 `PlayVersion`。首次开局将 `PreviousBranch` 留空。恢复已有会话时，填入需关闭的旧分支。版本不匹配时响应含服务端目标 `PlayVersion`。成功响应含分支及完整快照。
- 客户端保留分支、序号、源格和目标格作为原始待确认指令。第一个序号是快照 `ConfirmedSequence + 1`。服务端从该序号派生逻辑时间。与共享规则在同一版本下比对时，使用 `MergeSample.LogicalTickForSequence`。
- `SequenceGap` 返回 `ExpectedSequence`，待缺号补齐后重发。规则拒绝也会持久化并确认该序号。相同分支和序号重发会返回原确认、原序号的快照及事件。客户端以请求时的分支和回包序号关联待确认记录，忽略旧分支或已处理序号的迟到确认，事件仅按对应序号消费一次。
- `MergeGame.ComputeStateDigest(confirmedSequence)` 将确认序号、玩法版本、种子、棋盘尺寸和全部格子一起写入摘要。恢复期间暂停输入，校验服务器已保存的完整快照。响应丢失时可用同一旧分支重试。普通重连只在本地已确认状态及待确认前缀能重放到相同序号和摘要时续发其余指令，保留原序号。确认结果发生逻辑分歧或无法补齐相同状态时，换入服务器快照并清理旧分支预测，从快照序号的下一号继续。
- Fantasy 的 `ErrorCode` 表示 RPC 层错误。成功传输后检查业务 `Status`，并在业务成功时读取快照。旧分支提交返回 `BranchClosed`。数据库读写失败或 Gate 转发超时、断开时返回 `SaveUnavailable`，保留当前原始待确认指令以便重试。
