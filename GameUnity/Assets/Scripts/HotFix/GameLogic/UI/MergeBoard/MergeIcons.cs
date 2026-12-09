using DGame.SharedGameplay;
using GameProto;

namespace GameLogic
{
    /// <summary>奖励和资源在界面上用的图标。</summary>
    internal static class MergeIcons
    {
        /// <summary>资源配置表的一行；<paramref name="type"/> 是事件和奖励里的 <see cref="RewardType"/>。</summary>
        public static MergeResourceConfig Resource(RewardType type) => TbMergeResourceConfig.DataMap[(MergeRewardType)type];

        /// <summary>一条奖励的图标：棋子取棋子表，资源取资源配置表。</summary>
        public static string Of(RewardEntry reward) => reward.Type == RewardType.Piece
            ? TbMergePieceConfig.DataMap[reward.PieceId].Icon
            : Resource(reward.Type).Icon;
    }
}
