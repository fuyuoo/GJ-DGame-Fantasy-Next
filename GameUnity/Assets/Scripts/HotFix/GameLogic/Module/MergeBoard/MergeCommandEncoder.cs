using System;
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
        // 共享规则的指令类型取值与协议的 MergeCommandKind 相同；每种参数形状对应一个参数消息。
        public static CSMergeOperation Encode(long sequence, long logicalTime, MergeCommand command)
        {
            var item = CSMergeOperation.Create();
            item.Sequence = sequence;
            item.LogicalTime = logicalTime;
            item.Kind = (MergeCommandKind)command.Kind;
            var shape = MergeCommand.ShapeOf(command.Kind);
            switch (shape)
            {
                case MergeCommandShape.None:
                    break;
                case MergeCommandShape.Cell:
                    item.Cell = CSMergeCell.Create();
                    item.Cell.Cell = command.A;
                    break;
                case MergeCommandShape.Drag:
                    item.Drag = CSMergeDrag.Create();
                    item.Drag.Source = command.A;
                    item.Drag.Target = command.B;
                    break;
                case MergeCommandShape.TakeFromBag:
                    item.TakeFromBag = CSMergeTakeFromBag.Create();
                    item.TakeFromBag.BagIndex = command.A;
                    item.TakeFromBag.Target = command.B;
                    break;
                case MergeCommandShape.ClaimReward:
                    item.ClaimReward = CSMergeClaimReward.Create();
                    item.ClaimReward.PieceId = command.A;
                    break;
                case MergeCommandShape.GmPutPiece:
                    item.Gm = CSMergeGm.Create();
                    item.Gm.Cell = command.A;
                    item.Gm.PieceId = command.B;
                    item.Gm.BubbleSeconds = command.C;
                    break;
                case MergeCommandShape.GmStoreReward:
                    item.Gm = CSMergeGm.Create();
                    item.Gm.PieceId = command.A;
                    break;
                case MergeCommandShape.DeliverOrder:
                    item.DeliverOrder = CSMergeDeliverOrder.Create();
                    item.DeliverOrder.OrderId = command.A;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command), shape, "未知的参数形状");
            }
            return item;
        }
    }
}
