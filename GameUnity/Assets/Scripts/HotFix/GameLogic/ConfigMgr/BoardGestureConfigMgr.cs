using GameProto;

namespace GameLogic
{
    /// <summary>棋盘手势与松手收拢的客户端参数；缺值和越界由源表的 Luban 校验在导表时拒绝，这里不兜底。</summary>
    public class BoardGestureConfigMgr : Singleton<BoardGestureConfigMgr>
    {
        public BoardGestureConfig Config => TbBoardGestureConfig.Instance.Data;
    }
}
