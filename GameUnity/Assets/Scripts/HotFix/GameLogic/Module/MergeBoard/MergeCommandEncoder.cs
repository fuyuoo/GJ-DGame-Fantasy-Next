using DGame.SharedGameplay;
using Fantasy;

namespace GameLogic
{
    /// <summary>
    /// 把一条共享玩法指令编码成外网批同步的一条指令消息。
    /// 本文件只引用协议生成类型和共享玩法，MergeAuthority 验收直接链接这份源文件；pre-merge 会编译 MergeAuthority 检查这一点。
    /// </summary>
    internal static class MergeCommandEncoder
    {
        // 类型和 A/B/C 原样写入，参数含义由共享核心按类型定义。
        public static CSMergeOperation Encode(long sequence, long logicalTime, MergeCommand command)
        {
            var item = CSMergeOperation.Create();
            item.Sequence = sequence;
            item.LogicalTime = logicalTime;
            item.Kind = (int)command.Kind;
            item.A = command.A;
            item.B = command.B;
            item.C = command.C;
            item.Ink = command.Ink?.Copy();
            return item;
        }
    }
}
