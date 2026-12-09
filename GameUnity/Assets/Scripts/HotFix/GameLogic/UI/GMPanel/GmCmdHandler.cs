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
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            RegisterGmCmd("merge_offline", OpenMergeBoard);
            RegisterGmCmd("merge_put", PutMergePiece);
            RegisterGmCmd("merge_store", StoreMergeReward);
#endif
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

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void OpenMergeBoard(List<string> parameters)
        {
            var ui = GameModule.UIModule;
            if (ui.GetWindow<GmMergeBoardUI>() != null)
                return;
            var session = (OfflineMergeBoardSession)GameModule.OfflineMergeBoard;
            session.Load();
            ui.ShowWindow<GmMergeBoardUI>(session);
        }

        /// <summary>当前打开的棋盘页的会话：GM 离线棋盘或在线棋盘；没有打开棋盘页为空。</summary>
        private static IMergeBoardSession OpenBoardSession()
        {
            var ui = GameModule.UIModule;
            if (ui.GetWindow<GmMergeBoardUI>() != null)
                return GameModule.OfflineMergeBoard;
            return ui.GetWindow<MergeBoardUI>() != null ? GameModule.OnlineMergeBoard : null;
        }

        /// <summary>
        /// merge_put 棋子ID [气泡秒数] [格子]：在空格上生成棋子，气泡秒数大于 0 时是气泡；不给格子时取行优先第一个空格。
        /// 和玩家操作一样是一条玩法指令：本地立即执行，在线时随批同步上报，服务器只在开发环境接受。
        /// </summary>
        private void PutMergePiece(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State == null || parameters.Count == 0 || !int.TryParse(parameters[0], out int piece))
                return;

            int seconds = 0;
            if (parameters.Count > 1)
                int.TryParse(parameters[1], out seconds);
            int cell = -1;
            if (parameters.Count > 2)
            {
                int.TryParse(parameters[2], out cell);
            }
            else
            {
                var states = session.State.States;
                for (int i = 0; i < states.Count && cell < 0; i++)
                {
                    if (states[i] == CellState.Empty)
                        cell = i;
                }
            }
            session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, seconds), out _);
        }

        /// <summary>merge_store 棋子ID：往临时奖励仓放一个棋子。</summary>
        private void StoreMergeReward(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State != null && parameters.Count > 0 && int.TryParse(parameters[0], out int piece))
                session.TrySubmit(MergeCommand.GmStoreReward(piece), out _);
        }
#endif
    }
}
