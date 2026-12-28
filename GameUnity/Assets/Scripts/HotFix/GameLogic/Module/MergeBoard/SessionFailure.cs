using System;
using System.Net.Sockets;
using Fantasy;

namespace GameLogic
{
    /// <summary>登录、进入游戏或首次开局失败的原因；每种原因对应一句提示。</summary>
    public enum ESessionFailure
    {
        None,
        /// <summary>设备没有可用网络。</summary>
        NetworkUnavailable,
        /// <summary>连接超时、中途断网或等太久。</summary>
        TimedOut,
        /// <summary>服务器拒绝连接，或没说明原因就断开。</summary>
        EnterFailed,
        /// <summary>登录授权失效。</summary>
        LoginExpired,
        /// <summary>没有选区服。</summary>
        NoServer,
        /// <summary>服务器读不到进度；存档切不过来还是数据库故障，看服务端日志。</summary>
        ProgressUnavailable,
        /// <summary>服务器给了进度，但和当前版本对不上。</summary>
        ProgressMismatch
    }

    /// <summary>
    /// 失败原因和版本处置的判断与文字，登录页和棋盘页共用（spec #668）。
    /// GameClientTests 编译同一份文件，所以这里不引用 Unity 和文本模块。
    /// </summary>
    public static class SessionFailure
    {
        private const int TEXT_NO_SERVER = 51000228;
        private const int TEXT_LOGIN_EXPIRED = 51000235;
        private const int TEXT_PROGRESS_UNAVAILABLE = 51000236;
        private const int TEXT_NETWORK_UNAVAILABLE = 51000401;
        private const int TEXT_LOGIN_TIMEOUT = 51000402;
        private const int TEXT_ENTER_FAILED = 51000470;
        private const int TEXT_PROGRESS_MISMATCH = 51000472;
        /// <summary>局内断线，第一轮没连上时提示一次。</summary>
        public const int CONNECTION_LOST = 51000471;

        /// <summary>没连上服务器的原因；同时有网络不可达和超时时，按没有可用网络说。</summary>
        /// <param name="deviceOffline">设备报告没有任何可用网络（Unity 的 internetReachability 为 NotReachable）。</param>
        /// <param name="error">连接抛出的异常，沿 InnerException 查找。</param>
        public static ESessionFailure OfConnect(bool deviceOffline, Exception error)
        {
            if (deviceOffline)
                return ESessionFailure.NetworkUnavailable;
            var failure = ESessionFailure.EnterFailed;
            for (var e = error; e != null; e = e.InnerException)
            {
                if (e is SocketException { SocketErrorCode: SocketError.NetworkUnreachable or SocketError.NetworkDown })
                    return ESessionFailure.NetworkUnavailable;
                if (e is TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut })
                    failure = ESessionFailure.TimedOut;
            }

            return failure;
        }

        /// <summary>等回包途中断开是不是因为断网；服务器主动断开和其余情况都不是。</summary>
        /// <param name="reason">连接被动断开的原因，没有记到时为空。</param>
        public static bool IsOutage(SessionDisconnectReason? reason) =>
            reason is SessionDisconnectReason.HeartbeatTimeout or SessionDisconnectReason.NetworkError;

        /// <summary>首次开局没有拿到回包，或拿到时连接已断的原因：服务器主动断开、协议错误是没进去，其余是超时或断网。</summary>
        /// <param name="timedOut">等满了期限，不看断开原因。</param>
        /// <param name="reason">连接被动断开的原因，没有记到时为空。</param>
        public static ESessionFailure OfOpenDrop(bool timedOut, SessionDisconnectReason? reason) =>
            !timedOut && reason is SessionDisconnectReason.RemoteClosed or SessionDisconnectReason.ProtocolError
                ? ESessionFailure.EnterFailed
                : ESessionFailure.TimedOut;

        /// <summary>首次开局拿到回包却没有成功的原因。要停下的版本处置另有会话状态，不走这里。</summary>
        /// <param name="status">回包的状态；成功表示分支或快照用不上。</param>
        public static ESessionFailure OfOpen(uint errorCode, MergePlayStatus status) => status switch
        {
            MergePlayStatus.NotAuthenticated => ESessionFailure.LoginExpired,
            MergePlayStatus.Success when errorCode == 0 => ESessionFailure.ProgressMismatch,
            _ => ESessionFailure.ProgressUnavailable
        };

        /// <summary>原因对应的文本编号，都没有参数；没有给出原因时按没说明原因处理。</summary>
        public static int TextOf(ESessionFailure failure) => failure switch
        {
            ESessionFailure.NetworkUnavailable => TEXT_NETWORK_UNAVAILABLE,
            ESessionFailure.TimedOut => TEXT_LOGIN_TIMEOUT,
            ESessionFailure.LoginExpired => TEXT_LOGIN_EXPIRED,
            ESessionFailure.NoServer => TEXT_NO_SERVER,
            ESessionFailure.ProgressUnavailable => TEXT_PROGRESS_UNAVAILABLE,
            ESessionFailure.ProgressMismatch => TEXT_PROGRESS_MISMATCH,
            _ => TEXT_ENTER_FAILED
        };

        /// <summary>会话停在开局失败或版本处置上时要显示的文字。</summary>
        /// <param name="text">按文本编号和参数取当前语言的文字。</param>
        /// <returns>会话没有停在这些状态上时为空。</returns>
        public static string Describe(IMergeBoardSession session, Func<int, object[], string> text)
        {
            return session.Status switch
            {
                EMergeSessionStatus.OpenFailed => Line(TextOf(session.Failure)),
                EMergeSessionStatus.UpdateRequired => Switch(PatchTexts.UPDATE_RELOGIN),
                EMergeSessionStatus.SwitchSettled => Switch(PatchTexts.SETTLED_AWAIT_BATCH),
                EMergeSessionStatus.HostUpgradeRequired => Line(PatchTexts.UPGRADE_HOST),
                EMergeSessionStatus.VersionUnknown => Line(PatchTexts.VERSION_UNKNOWN),
                // 没有待确认操作时没有东西要保留，只请玩家稍后再来。
                EMergeSessionStatus.ReconnectRequired => session.PendingCount > 0
                    ? Line(PatchTexts.RECONNECT_KEPT, session.PendingCount)
                    : Line(PatchTexts.VERSION_UNKNOWN),
                _ => null
            };

            string Line(int id, params object[] args) => text(id, args);

            string Switch(int next) => string.Join("\n", Array.ConvertAll(PatchTexts.SwitchLines(session, next), id => Line(id)));
        }
    }
}
