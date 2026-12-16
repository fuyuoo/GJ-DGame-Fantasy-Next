# 共享玩法红线

修改 `GameUnity/Packages/com.dgame.shared-gameplay`、`GameShared/`、`GameHeadless/` 或任何共享核心代码前读取本页。共享核心由 Unity、Fantasy、Headless 三端执行同一份源码，任何一端结果不同都会触发快照恢复。

- 不用 `float`、`double`、`decimal`，不引入定点数库。比例、概率用整数万分比（`10000` = 100%），中间值用 `long`，默认向下取整；需要向上取整时在 spec 写明。多个加成先相加再乘一次。
- 时间只取指令携带的逻辑时间，随机只用存档种子与指令序号派生的整数 PRNG；不读系统时间、`Guid`、`System.Random` 或任何 Unity API（程序集 `noEngineReferences`）。
- 遍历字典和集合先按确定键排序；事件按发生顺序发出；状态摘要覆盖全部玩法状态。
- 规则配置使用共享核心自有的只读类型，由宿主从 Luban 生成表转换；共享核心不引用 Luban、Fantasy 或 UnityEngine。
- 每条规则至少有一组成功和一组拒绝的 Headless 固定用例，进入 `verify --profile pre-merge` 回放比较。
