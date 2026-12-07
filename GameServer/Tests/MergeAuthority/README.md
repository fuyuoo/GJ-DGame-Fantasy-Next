# 在线合成权威验收

在仓库根目录使用 PowerShell 7、.NET 10 和本地 MongoDB 8 可执行文件运行。

```powershell
pwsh.exe -NoProfile -File GameServer/Tests/MergeAuthority/Run-Isolated.ps1 -MongoExe C:/path/to/mongod.exe
```

脚本生成固定 Headless 报告，使用回环地址、临时端口和独立 MongoDB 数据目录启动真实 Fantasy。客户端走 Authentication 注册与认证、Gate 登录及玩家玩法 RPC，按 Headless 报告比较合法合成和空源格拒绝的结果、棋盘和事件。测试丢弃首次确认作为应用层丢包模拟，并在 Fantasy 重启后通过正式登录和握手验证持久化状态。日志与报告位于 `.agents/runs/merge-authority-*`。

## 客户端协议

- 通过 Gate 登录后，`C2G_OpenMergeRequest` 发送实际加载的 `PlayVersion`。首次开局和重新登录后的开局将 `PreviousBranch` 留空。版本不匹配时响应含服务端目标 `PlayVersion`。成功响应含分支及完整快照。
- 客户端保留分支、序号、源格和目标格作为原始待确认指令。第一个序号是快照 `ConfirmedSequence + 1`。服务端从该序号派生逻辑时间。与共享规则在同一版本下比对时，使用 `MergeSample.LogicalTickForSequence`。
- `SequenceGap` 返回 `ExpectedSequence`，待缺号补齐后重发。规则拒绝也会持久化并确认该序号。相同分支和序号重发会返回原确认、原序号的快照及事件。客户端以请求时的分支和回包序号关联待确认记录，忽略旧分支或已处理序号的迟到确认，事件仅按对应序号消费一次。
- 仅对同一确认序号的状态调用 `MergeGame.ComputeStateDigest()` 比较。快照包括确认序号、棋盘尺寸、全部格子、种子和摘要，外层响应附带玩法版本。收到与本地预测不同的已确认摘要时，用 `PreviousBranch` 提交需关闭的旧分支，获取新分支与 MongoDB 已保存快照。响应丢失可用同一旧分支重试。在此期间暂停输入，校验并换入新状态后从快照序号的下一号继续。
- Fantasy 的 `ErrorCode` 表示 RPC 层错误。成功传输后检查业务 `Status`，并在业务成功时读取快照。旧分支提交返回 `BranchClosed`。数据库读写失败返回 `SaveUnavailable`，保留当前原始待确认指令以便重试。
