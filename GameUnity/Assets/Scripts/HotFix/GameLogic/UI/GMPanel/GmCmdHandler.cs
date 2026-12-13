using System.Collections.Generic;
using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    public class GmCmdHandler
    {
        public void Init()
        {
            RegisterGmCmd("gc", Gc);
            // 二合命令在内测包里也要用（登录页 GM 入口进离线棋盘）；在线棋盘是否接受见 OpenBoardSession。
            RegisterGmCmd("merge_offline", OpenMergeBoard);
            RegisterGmCmd("merge_put", PutMergePiece);
            RegisterGmCmd("merge_store", StoreMergeReward);
        }

        public void RegisterGmCmd(string cmd, HandleGM func)
        {
            ClientGM.Instance.RegisterGmCmd(cmd, func);
        }

        public void ShowText(string format, params object[] args)
        {
            DLogger.Info(format, args);
            string retStr = string.Format(format, args);
            // UIModule.Instance.ShowWindowAsync<GMWindow>(retStr);
        }

        private void Gc(List<string> paras)
        {
            GameModule.ResourceModule.ForceUnloadUnusedAssets(true);
        }

        private void OpenMergeBoard(List<string> parameters)
        {
            var ui = GameModule.UIModule;
            if (ui.GetWindow<GmMergeBoardUI>() != null)
                return;
            var session = (OfflineMergeBoardSession)GameModule.OfflineMergeBoard;
            session.Load();
            ui.ShowWindow<GmMergeBoardUI>(session);
        }

        /// <summary>
        /// 当前打开的棋盘页的会话：GM 离线棋盘，或在线棋盘（仅 <see cref="ClientGM.OnlineAllowed"/>）；没有可用的棋盘为空。
        /// 内测在线时为空：面板快捷项、快捷键和直接分发都不会往确认账本加 GM 指令。
        /// </summary>
        private static IMergeBoardSession OpenBoardSession()
        {
            var ui = GameModule.UIModule;
            if (ui.GetWindow<GmMergeBoardUI>() != null)
                return GameModule.OfflineMergeBoard;
            return ClientGM.OnlineAllowed && ui.GetWindow<MergeBoardUI>() != null ? GameModule.OnlineMergeBoard : null;
        }

        /// <summary>
        /// merge_put 棋子ID [气泡秒数] [格子]：在空格上生成棋子，气泡秒数大于 0 时是气泡；不给格子时取行优先第一个空格。
        /// 和玩家操作一样是一条玩法指令：本地立即执行，在线时随批同步上报，服务器只在开发环境接受。
        /// 参数不是整数时不提交。
        /// </summary>
        private void PutMergePiece(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State == null || parameters.Count == 0 || !int.TryParse(parameters[0], out int piece))
                return;

            int seconds = 0;
            if (parameters.Count > 1 && !int.TryParse(parameters[1], out seconds))
                return;
            int cell = MergeCommand.FirstEmptyCell;
            if (parameters.Count > 2 && !int.TryParse(parameters[2], out cell))
                return;
            session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, seconds), out _);
        }

        /// <summary>merge_store 棋子ID：往临时奖励仓放一个棋子。</summary>
        private void StoreMergeReward(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State != null && parameters.Count > 0 && int.TryParse(parameters[0], out int piece))
                session.TrySubmit(MergeCommand.GmStoreReward(piece), out _);
        }
    }
}
