using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using DGame;
using Fantasy;
using Fantasy.Assembly;
using Fantasy.Network;
using Fantasy.Tasks;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 网络客户端状态。
    /// </summary>
    public enum GameClientStatus
    {
        /// <summary>
        /// 初始化
        /// </summary>
        StatusInit,

        /// <summary>
        /// 连接成功服务器
        /// </summary>
        StatusConnected,

        /// <summary>
        /// 重新连接
        /// </summary>
        StatusReconnect,

        /// <summary>
        /// 断开连接
        /// </summary>
        StatusClose,

        /// <summary>
        /// 登录中
        /// </summary>
        StatusLogin,

        /// <summary>
        /// 注册
        /// </summary>
        StatusRegister,

        /// <summary>
        /// AccountLogin成功，进入服务器了
        /// </summary>
        StatusEnter,
    }

    public sealed class GameClient : Singleton<GameClient>, IUpdate
    {
        /// <summary>等一个回包的期限（毫秒）；登录的一步（连接加等回包）也按它算。</summary>
        internal const long RPC_TIMEOUT = 8000;
        /// <summary>设备没有可用网络时的连接失败提示：网络不可用，请联网后重试。</summary>
        private const uint TEXT_NETWORK_UNAVAILABLE = 51000401;
        private const NetworkProtocolType ProtocolType = NetworkProtocolType.KCP;

        /// <summary>
        /// 心跳间隔 3秒（小于服务器检测间隔 5 秒）
        /// </summary>
        internal const int HeartBeatInterval = 3000;

        /// <summary>
        /// 心跳超时 3秒，实际超时 = 3000 + 3000 = 6000ms（6 秒），小于服务器的 8 秒
        /// </summary>
        private const int HeartBeatTimeOut = 3000;

        private ClientConnectWatcher m_clientConnectWatcher;
        private string m_lastAddress = string.Empty;
        private int m_lastPort;
        private float m_lastLogDisconnectErrTime;
        private Session m_session;
        private Session m_unansweredRpcSession;
        // 正在进行的连接；断开时立即以空结束等待，迟到的会话由连接流程释放。
        private FTask<(Session Session, Exception Error)> m_connecting;
        private int m_connectionGeneration;

        /// <summary>
        /// 网络连接状态
        /// </summary>
        public GameClientStatus Status { get; set; } = GameClientStatus.StatusInit;

        /// <summary>
        /// 网络连接是否正常
        /// </summary>
        public bool IsStatusEnter => Status == GameClientStatus.StatusEnter;

        /// <summary>
        /// 最后一次返回的网络错误码
        /// </summary>
        public int LastNetErrorCode { get; private set; }

        /// <summary>
        /// 是否打印每条收发消息的内容，只在 Debug 包和编辑器里生效。
        /// </summary>
        public bool EnableLogMessage { get; set; } = true;

        protected override void OnInit()
        {
            m_clientConnectWatcher = new ClientConnectWatcher(this);
            MessageLogger.OnSendMessage += OnSendMessage;
            MessageLogger.OnReceiveMessage += OnReceiveMessage;
        }

        private void OnSendMessage(Session session, IMessage message)
        {
            if (message != null && !IgnoreLogMessage())
            {
                DLogger.Log($"[{DateTime.Now:HH:mm:ss}][c-s] Send {message.GetType().Name}\n{GetMessageLogContent(message)}");
            }
        }

        private void OnReceiveMessage(Session session, IMessage message)
        {
            if (message != null && !IgnoreLogMessage())
            {
                DLogger.Log($"[{DateTime.Now:HH:mm:ss}][s-c] Recv {message.GetType().Name}\n{GetMessageLogContent(message)}");
            }
        }

        /// <summary>
        /// 消息内容日志只在 Debug 包和编辑器里、并且打开了开关时才打印。
        /// </summary>
        private bool IgnoreLogMessage()
            => !UnityEngine.Debug.isDebugBuild || !EnableLogMessage;

        private static string GetMessageLogContent(IMessage message)
        {
            // 同步请求可含签名，开局和确认快照也包含相册，调试日志只保留消息名。
            if (message is C2G_MergeCommandRequest or G2C_MergeCommandResponse or G2C_OpenMergeResponse)
                return "[merge data redacted]";
            if (message is C2A_RegisterRequest or C2A_LoginRequest or C2G_LoginRequest or A2C_LoginResponse)
                return "[credentials redacted]";

            try
            {
                return DGame.Utility.JsonUtil.ToJson(message);
            }
            catch (Exception e)
            {
                return $"<ToJson Failed> {e.Message}";
            }
        }

        /// <summary>
        /// 异步初始化 Fantasy 网络框架
        /// </summary>
        /// <param name="assemblies">已加载的热更程序集。编辑器下为空时按热更配置查找。</param>
        public async FTask InitAsync(List<Assembly> assemblies)
        {
            DLogger.Info($"热更测试");
            DLogger.Info(TbItemConfig.Instance.dataList.Count);
            await RegisterAssemblies(assemblies);

            // 框架日志转给 DLogger，和项目日志共用同一套开关。
            Client.Start(new DGameFantasyLog());
            DLogger.Info($"Fantasy 初始化完成! 已注册程序集数量：{AssemblyManifest.Manifests.Count}");
        }

        /// <summary>
        /// 自动注册热更业务程序集中的 Fantasy 源生成器初始化类。
        /// </summary>
        private static async Task RegisterAssemblies(List<Assembly> assemblies)
        {
#if UNITY_EDITOR
            if (assemblies == null || assemblies.Count == 0)
            {
                var hotUpdateAssemblies = new HashSet<string>(Settings.UpdateSettings.HotUpdateAssemblies);
                assemblies = new List<Assembly>();
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (hotUpdateAssemblies.Remove($"{assembly.GetName().Name}.dll"))
                        assemblies.Add(assembly);
                }
            }
#endif

            foreach (var assembly in assemblies)
            {
                // 框架本身无需作为业务程序集注册。
                if (assembly == typeof(Client).Assembly)
                    continue;

                var assemblyName = assembly.GetName().Name;
                // 与 Fantasy 源生成器的命名规则一致，仅查找一个类型，不扫描程序集中的全部类型。
                var initializerName = "Fantasy.Generated." + assemblyName.Replace('-', '_').Replace('.', '_') + "_AssemblyInitializer";
                var type = assembly.GetType(initializerName);
                if (type == null)
                    continue;

                await ((IAssemblyInitializer)Activator.CreateInstance(type)).Initialize();
                DLogger.Info($"Fantasy 注册程序集：{assemblyName}");
            }
        }

        /// <summary>
        /// 同步连接网络
        /// </summary>
        /// <param name="address">ip地址</param>
        /// <param name="port">端口号</param>
        /// <param name="reconnect">是否重连</param>
        public void Connect(string address, int port, bool reconnect = false)
        {
            ConnectAsync(address, port, reconnect).Coroutine();
        }

        /// <summary>
        /// 异步连接网络
        /// </summary>
        /// <param name="address">ip地址</param>
        /// <param name="port">端口号</param>
        /// <param name="reconnect">是否重连</param>
        /// <param name="showProgress">是否提示连接失败；reconnect 时还显示等待界面，登录的等待界面由登录流程管理</param>
        /// <returns>连接成功返回 true</returns>
        public async FTask<bool> ConnectAsync(string address, int port, bool reconnect = false, bool showProgress = true)
        {
            // 防止重复多次连接
            if (m_connecting != null)
            {
                DLogger.Warning("Connecting... Please do not initiate the connection again.");
                return false;
            }

            if (Status == GameClientStatus.StatusConnected || Status == GameClientStatus.StatusLogin ||
                Status == GameClientStatus.StatusEnter)
            {
                return true;
            }

            // 关闭重连监控
            if (!reconnect)
            {
                SetWatchReconnect(false);
            }

            if (showProgress && reconnect)
            {
                GameEvent.Get<ICommonUI>().ShowWaitingUI(WaitingUISeq.LOGINWORLD_SEQID, G.R("正在重连"));
            }

            m_lastAddress = address;
            m_lastPort = port;
            Status = reconnect ? GameClientStatus.StatusReconnect : GameClientStatus.StatusInit;
            int generation = m_connectionGeneration;
            var connecting = FTask<(Session, Exception)>.Create();
            m_connecting = connecting;
            OpenSessionAsync().Coroutine();
            var (session, error) = await connecting;
            // 等待期间已断开：收尾由断开的一方做完。
            if (generation != m_connectionGeneration)
                return false;

            m_connecting = null;
            if (error != null)
            {
                DLogger.Info($"[GameClient] Connected to server fail: {error.Message}");
                OnConnectFail(showProgress, ConnectFailure.IsNetworkUnavailable(
                    Application.internetReachability == NetworkReachability.NotReachable, error));
                return false;
            }

            m_session = session;
            session.Disconnected += OnConnectDisconnect;
            OnConnectComplete();
            return true;

            async FTask OpenSessionAsync()
            {
                Session opened = null;
                Exception failure = null;
                try
                {
                    // 解析或连接失败、连接超时会抛出异常
                    string endPoint = await ServerAddress.ResolveAsync(address, port);
                    if (generation != m_connectionGeneration)
                        return;
                    opened = await Session.Connect(endPoint, ProtocolType, heartbeatInterval: HeartBeatInterval, heartbeatTimeout: HeartBeatInterval + HeartBeatTimeOut);
                }
                catch (Exception e)
                {
                    failure = e;
                }

                if (generation != m_connectionGeneration)
                {
                    opened?.Dispose();
                    return;
                }

                // 解析过的地址连不上，下次重新解析。
                if (failure != null)
                    ServerAddress.Forget(address);
                connecting.SetResult((opened, failure));
            }
        }

        /// <summary>
        /// 开启心跳检测
        /// <remarks>心跳在连接时已经由框架启动，这里只保留给原有调用方。</remarks>
        /// </summary>
        public void StartHeartbeat()
        {
        }

        /// <summary>
        /// 断开当前网络连接
        /// </summary>
        public void Disconnect()
        {
            m_connectionGeneration++;
            var connecting = m_connecting;
            m_connecting = null;
            if (Status == GameClientStatus.StatusReconnect)
            {
                GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
            }
            bool wasInGame = IsStatusEnter;
            SetWatchReconnect(false);
            m_unansweredRpcSession = null;
            if (m_session != null)
            {
                m_session.Disconnected -= OnConnectDisconnect;
                m_session.Dispose();
                m_session = null;
            }
            Status = GameClientStatus.StatusClose;
            if (wasInGame)
                GameEvent.Get<IGameClientEvent>().OnGameConnectionClosed();
            connecting?.SetResult(default);
        }

        /// <summary>
        /// 网络重连
        /// </summary>
        public void Reconnect()
        {
            if (string.IsNullOrEmpty(m_lastAddress) || m_lastPort <= 0)
            {
                GameModule.UIModule.ShowTipsUI("Invalid reconnect param");
                return;
            }

            Disconnect();
            m_clientConnectWatcher.Reconnect();
            ConnectAsync(m_lastAddress, m_lastPort, true).Coroutine();
        }

        /// <summary>
        /// 重连前的版本检查，与自动重连走同一处：沿用当前联机会话的版本处置。
        /// </summary>
        public void CheckClientVersion()
        {
            m_clientConnectWatcher.CheckClientVersion();
        }

        /// <summary>
        /// 设置是否监控网络重连
        /// 登录成功后 开启监控 可以自动重连或者提示玩家重连
        /// </summary>
        /// <param name="needWatch">是否需要监控</param>
        public void SetWatchReconnect(bool needWatch)
        {
            m_clientConnectWatcher.Enabled = needWatch;
        }

        private void OnConnectComplete()
        {
            // 如果是重连，直接进入 Enter 状态
            if (Status == GameClientStatus.StatusReconnect)
            {
                GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
                Status = GameClientStatus.StatusEnter;
            }
            else
            {
                Status = GameClientStatus.StatusConnected;
            }

            DLogger.Info("[GameClient] Connected to server success");
        }

        private void OnConnectFail(bool showProgress, bool networkUnavailable)
        {
            if (showProgress)
            {
                if (networkUnavailable)
                    GameModule.UIModule.ShowTipsUI(TEXT_NETWORK_UNAVAILABLE);
                else
                    ShowEnterFailed();
            }
            if (Status == GameClientStatus.StatusReconnect)
                GameEvent.Get<ICommonUI>().FinishWaiting(WaitingUISeq.LOGINWORLD_SEQID);
            Status = GameClientStatus.StatusClose;
        }

        /// <summary>提示进入服务器失败。</summary>
        internal static void ShowEnterFailed() => GameModule.UIModule.ShowTipsUI(G.R("进入服务器失败，请重试"));

        private void OnConnectDisconnect(Session session, SessionDisconnectReason reason)
        {
            if (reason == SessionDisconnectReason.Local || !ReferenceEquals(m_session, session))
            {
                return;
            }

            m_session = null;
            m_unansweredRpcSession = null;

            // 这里不提示：登录途中断开时等待中的请求先以空结果返回，由登录流程处理；局内断线由联机会话处理。
            bool wasInGame = IsStatusEnter;
            GameEvent.Get<ICommonUI>().FinishWaiting();
            Status = GameClientStatus.StatusClose;
            if (wasInGame)
                GameEvent.Get<IGameClientEvent>().OnGameConnectionClosed();
            DLogger.Info($"[GameClient] Disconnected to server, reason: {reason}");
        }

        /// <summary>
        /// 网络状态是否可以发送消息给服务器
        /// </summary>
        /// <param name="protocolCode">网络协议码</param>
        /// <returns>可以发送返回 true</returns>
        public bool IsStatusCanSendMsg(uint protocolCode)
        {
            bool canSend = false;

            if (Status == GameClientStatus.StatusLogin)
            {
                canSend = protocolCode == OuterOpcode.C2A_LoginRequest
                    || protocolCode == OuterOpcode.C2G_LoginRequest;
            }

            if (Status == GameClientStatus.StatusRegister)
            {
                canSend = protocolCode == OuterOpcode.C2A_RegisterRequest;
            }

            if (Status == GameClientStatus.StatusEnter)
            {
                canSend = true;
            }

            if (!canSend)
            {
                float nowTime = GameTime.UnscaledTime;
                if (m_lastLogDisconnectErrTime + 5f < nowTime)
                {
                    DLogger.Error($"[GameClient] GameClient disconnect, send msg failed, protocolCode[{protocolCode}]");
                    m_lastLogDisconnectErrTime = nowTime;
                }
            }

            return canSend;
        }

        /// <summary>
        /// 发送消息到服务器（不需要响应）
        /// </summary>
        /// <typeparam name="T">消息类型，必须实现 IMessage 接口</typeparam>
        /// <param name="message">要发送的消息实例</param>
        public void Send<T>(T message) where T : IMessage
        {
            if (!CheckSessionIsValid())
            {
                DLogger.Error("Send Message Failed Because Session Is Null");
                return;
            }

            if (IsStatusCanSendMsg(message.OpCode()))
            {
                m_session.Send(message);
            }
        }

        /// <summary>
        /// 发送 RPC 请求到服务器并等待响应
        /// </summary>
        /// <typeparam name="T">请求类型，必须实现 IRequest 接口</typeparam>
        /// <param name="request">请求实例</param>
        /// <returns>调用方负责 Dispose 的服务器响应；无法发送时返回 null。</returns>
        public async FTask<IResponse> Call<T>(T request) where T : IRequest
        {
            if (!CheckSessionIsValid())
            {
                return null;
            }

            if (IsStatusCanSendMsg(request.OpCode()))
            {
                return await m_session.Call(request);
            }

            return null;
        }

        /// <returns>没有回包时 Response 为空：到期为 TimedOut，否则是连接断开。</returns>
        internal async FTask<(IResponse Response, bool TimedOut)> CallWithDeadlineAsync<T>(T request,
            bool disconnectOnTimeout, long timeout = RPC_TIMEOUT) where T : IRequest
        {
            var session = m_session;
            var timer = Client.TimerScheduler;
            var completion = FTask<IResponse>.Create();
            bool timedOut = false;
            long timerId = timer.OnceTimer(timeout, () =>
            {
                timedOut = true;
                // 同一连接最多留下一个待回收的超时 RPC。
                if (session != null && ReferenceEquals(m_session, session))
                {
                    if (disconnectOnTimeout || ReferenceEquals(m_unansweredRpcSession, session))
                        Disconnect();
                    else
                        m_unansweredRpcSession = session;
                }
                completion.SetResult(null);
            });

            ReceiveAsync().Coroutine();
            var response = await completion;
            return (response, timedOut);

            async FTask ReceiveAsync()
            {
                IResponse result = null;
                try
                {
                    result = await Call(request);
                }
                catch (Exception error) when (error is ObjectDisposedException or SocketException)
                {
                    // 连接关闭后，由调用方决定是否重试。
                }

                if (timedOut)
                {
                    if (ReferenceEquals(m_unansweredRpcSession, session))
                        m_unansweredRpcSession = null;
                    result?.Dispose();
                    return;
                }

                if (!ReferenceEquals(m_session, session))
                {
                    result?.Dispose();
                    result = null;
                }

                timer.Remove(timerId);
                completion.SetResult(result);
            }
        }

        private bool CheckSessionIsValid()
        {
            return m_session != null && !m_session.IsDisposed;
        }

        protected override void OnDestroy()
        {
            Disconnect();
            MessageLogger.OnSendMessage -= OnSendMessage;
            MessageLogger.OnReceiveMessage -= OnReceiveMessage;
            Client.ClearMsgHandlers();
        }

        /// <summary>
        /// 注册服务器推送消息的处理回调
        /// </summary>
        /// <typeparam name="T">推送消息的类型</typeparam>
        /// <param name="handler">消息处理回调。回调执行完后消息会被框架回收，不要保存传进来的消息对象。</param>
        public void RegisterMsgHandler<T>(Action<T> handler) where T : IMessage
        {
            Client.RegisterMsgHandler(handler);
        }

        /// <summary>
        /// 每帧更新，用于处理网络重连监控
        /// </summary>
        public void OnUpdate()
        {
            m_clientConnectWatcher.Update();
        }
    }
}
