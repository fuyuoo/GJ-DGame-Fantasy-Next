using System.Collections.Generic;
using DGame;
using DGame.SharedGameplay;

namespace GameLogic
{
    public class GmCmdHandler
    {
        private const int TEXT_GUIDE_ON = 51000532;
        private const int TEXT_GUIDE_OFF = 51000533;

        public void Init()
        {
            RegisterGmCmd("gc", Gc);
            // 二合命令在内测包里也要用（登录页 GM 入口进离线棋盘）；在线棋盘是否接受见 OpenBoardSession。
            RegisterGmCmd("merge_offline", _ => GameModule.OpenOfflineMergeBoard());
            // 开场视频只播一次（标记存在登录存档里，跨 Play 保留）；复测时用它清掉标记，下次进入离线棋盘再播。
            RegisterGmCmd("opening_video_reset", ResetOpeningVideo);
            RegisterGmCmd("merge_put", PutMergePiece);
            RegisterGmCmd("merge_store", StoreMergeReward);
            RegisterGmCmd("merge_put_orders", PutOrderPieces);
            RegisterGmCmd("merge_assist", AddAssistStars);
            RegisterGmCmd("perf_record", _ => PerfRecordUI.Open());
            RegisterGmCmd("board_guide", SwitchBoardGuide);
            RegisterGmCmd("board_guide_replay", ReplayBoardGuide);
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

        private static void ResetOpeningVideo(List<string> parameters)
        {
            var save = LoginSaveData.Get;
            save.OpeningVideoPlayed = 0;
            save.Save();
        }

        /// <summary>board_guide：开关棋盘引导，存本机；开着的棋盘下一帧生效。</summary>
        private static void SwitchBoardGuide(List<string> parameters)
        {
            var save = BoardGuideSaveData.Get;
            save.GuideOn = !save.GuideOn;
            save.Save();
            GameModule.UIModule.ShowTipsUI(G.R(save.GuideOn ? TEXT_GUIDE_ON : TEXT_GUIDE_OFF));
        }

        /// <summary>
        /// board_guide_replay：清掉当前打开的棋盘的引导记录，让引导重新判断。只动本机记录、不发玩法指令，所以内测在线也能用；没有打开棋盘时不做。
        /// </summary>
        private static void ReplayBoardGuide(List<string> parameters)
        {
            var ui = GameModule.UIModule;
            ((ui.GetWindow<GmMergeBoardUI>() ?? ui.GetWindow<MergeBoardUI>()) as MergeBoardUI)?.ReplayGuide();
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
        /// merge_put 棋子ID [是否气泡] [格子]：在空格上生成棋子，是否气泡填 1 时带气泡，不填或 0 不带；不给格子时取行优先第一个空格。
        /// 和玩家操作一样是一条玩法指令：本地立即执行，在线时随批同步上报，服务器只在开发环境接受。
        /// 参数不是整数时不提交。
        /// </summary>
        private void PutMergePiece(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State == null || parameters.Count == 0 || !int.TryParse(parameters[0], out int piece))
                return;

            int bubble = 0;
            if (parameters.Count > 1 && !int.TryParse(parameters[1], out bubble))
                return;
            int cell = MergeCommand.FirstEmptyCell;
            if (parameters.Count > 2 && !int.TryParse(parameters[2], out cell))
                return;
            session.TrySubmit(MergeCommand.GmPutPiece(cell, piece, bubble), out _);
        }

        /// <summary>
        /// merge_put_orders：按订单顺序，在空格上摆出在场订单还缺的棋子（候场订单的不摆），每个一条 merge_put 指令；空格用完即停，交付后可再执行。
        /// 用来在触屏设备上走完一天并领取日奖励。
        /// </summary>
        private void PutOrderPieces(List<string> parameters)
        {
            var session = OpenBoardSession();
            var state = session?.State;
            if (state == null)
                return;

            var orderIds = session.Rules.Days[state.Day - 1].OrderIds;
            foreach (int index in MergeOrders.Active(session.Rules, state))
            {
                var needs = MergeOrders.Needs(session.Rules, state, orderIds[index]);
                var owned = MergeGame.OrderProgress(session.Rules, session.State, orderIds[index]).Owned;
                for (int i = 0; i < needs.Count; i++)
                {
                    for (int gap = needs[i].Count - owned[i]; gap > 0; gap--)
                    {
                        var put = MergeCommand.GmPutPiece(MergeCommand.FirstEmptyCell, needs[i].PieceId, 0);
                        if (!session.TrySubmit(put, out var rejection) || rejection != MergeRejection.None)
                            return;
                    }
                }
            }
        }

        /// <summary>merge_store 棋子ID：往临时奖励仓放一个棋子。</summary>
        private void StoreMergeReward(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State != null && parameters.Count > 0 && int.TryParse(parameters[0], out int piece))
                session.TrySubmit(MergeCommand.GmStoreReward(piece), out _);
        }

        /// <summary>merge_assist 颗数：加应援星，加满为止；应援未解锁时没有效果。</summary>
        private void AddAssistStars(List<string> parameters)
        {
            var session = OpenBoardSession();
            if (session?.State != null && parameters.Count > 0 && int.TryParse(parameters[0], out int count))
                session.TrySubmit(MergeCommand.GmAddAssistStars(count), out _);
        }
    }
}
