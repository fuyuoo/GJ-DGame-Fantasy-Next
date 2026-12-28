using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

/// <summary>弱网档位（spec #520「弱网怎么重复模拟」）。</summary>
public enum WeakNetGrade
{
    /// <summary>对照：同样经过中转，不加延迟、抖动和丢包。</summary>
    Local,
    Good,
    Mid,
    Poor
}

/// <summary>一条链路的参数：单向延迟、抖动比例、各方向丢包率。</summary>
internal sealed class WeakNetProfile
{
    /// <summary>不延迟、不丢包，只提供断网和切网开关。</summary>
    public static readonly WeakNetProfile Clean = new(0, 0, 0, 0);

    public readonly int OneWayMs;
    public readonly double Jitter;
    public readonly double UpLoss;
    public readonly double DownLoss;

    public WeakNetProfile(int oneWayMs, double jitter, double upLoss, double downLoss)
        => (OneWayMs, Jitter, UpLoss, DownLoss) = (oneWayMs, jitter, upLoss, downLoss);

    public int RoundTripMs => OneWayMs * 2;

    public static WeakNetProfile Of(WeakNetGrade grade) => grade switch
    {
        WeakNetGrade.Local => Clean,
        WeakNetGrade.Good => new(50, 0.2, 0.01, 0.01),
        WeakNetGrade.Mid => new(100, 0.2, 0.03, 0.03),
        WeakNetGrade.Poor => new(150, 0.2, 0.05, 0.05),
        _ => throw new ArgumentOutOfRangeException(nameof(grade))
    };
}

/// <summary>手机到服务端的整条网络：认证和 Gate 各一个中转，断网、恢复、切网时一起动作。</summary>
internal sealed class WeakNetLink : IDisposable
{
    public WeakNetRelay Auth { get; }
    public WeakNetRelay Gate { get; }

    public WeakNetLink(int authPort, int gatePort, WeakNetProfile profile)
    {
        Auth = new WeakNetRelay(authPort, profile, seed: 521);
        Gate = new WeakNetRelay(gatePort, profile, seed: 522);
    }

    /// <summary>保持断网：两个方向全部丢弃，直到 <see cref="GoOnline"/> 放行。</summary>
    public void GoOffline()
    {
        Auth.GoOffline();
        Gate.GoOffline();
    }

    public void GoOnline()
    {
        Auth.GoOnline();
        Gate.GoOnline();
    }

    /// <summary>更换连向服务端的端口，服务端从此看到新地址，等同手机切网。</summary>
    public void SwitchNetwork()
    {
        Auth.Rebind();
        Gate.Rebind();
    }

    public void Dispose()
    {
        Auth.Dispose();
        Gate.Dispose();
    }
}

/// <summary>
/// 回环 UDP 中转：客户端发到 <see cref="Port"/>，经延迟、抖动、丢包后转给服务端，回包同样处理。
/// 只用 .NET 套接字，不改系统网络。每个方向按包的先后顺序取随机数，种子相同时第 N 个包的去留和延迟相同；
/// 同一方向保持先后顺序，不制造乱序。
/// </summary>
internal sealed class WeakNetRelay : IDisposable
{
    private sealed class Flow
    {
        public EndPoint Client;
        public Socket Upstream;
        /// <summary>切网前就存在的连接。</summary>
        public bool BeforeRebind;
        /// <summary>服务端发来的数据全部丢失，断开通知仍送到。</summary>
        public bool LosesReplies;
        /// <summary>服务端最近一个包的 5 字节包头：类型和连接编号。</summary>
        public byte[] Header;
    }

    private sealed class Direction
    {
        private readonly Random m_random;
        private readonly double m_loss;
        private readonly WeakNetProfile m_profile;
        private readonly Queue<(double Due, Flow Flow, byte[] Data)> m_inFlight = new();
        private double m_lastDue;

        public Direction(int seed, double loss, WeakNetProfile profile)
            => (m_random, m_loss, m_profile) = (new Random(seed), loss, profile);

        public void Accept(Flow flow, byte[] data, double now)
        {
            // 每个包固定取两个随机数，去留与延迟只取决于它是第几个包。
            bool lost = m_random.NextDouble() < m_loss;
            double delay = m_profile.OneWayMs * (1 + m_profile.Jitter * (m_random.NextDouble() * 2 - 1));
            if (lost)
                return;
            m_lastDue = Math.Max(m_lastDue, now + delay);
            m_inFlight.Enqueue((m_lastDue, flow, data));
        }

        public bool TryTake(double now, out Flow flow, out byte[] data)
        {
            (flow, data) = (null, null);
            if (m_inFlight.Count == 0 || m_inFlight.Peek().Due > now)
                return false;
            (_, flow, data) = m_inFlight.Dequeue();
            return true;
        }

        public void Clear() => m_inFlight.Clear();
    }

    /// <summary>请求建立连接的首字节（KcpHeader.RequestConnection）。</summary>
    private const byte KCP_REQUEST = 0x01;
    /// <summary>KCP 数据包的首字节（框架的 KcpHeader.ReceiveData）；握手和断开通知用别的首字节。</summary>
    private const byte KCP_DATA = 0x06;
    /// <summary>断开通知的首字节（KcpHeader.Disconnect），后面只有 4 字节连接编号。</summary>
    private const byte KCP_DISCONNECT = 0x07;
    private const int KCP_HEADER_BYTES = 5;

    private readonly object m_gate = new();
    private readonly EndPoint m_server;
    private readonly Socket m_listener;
    private readonly Dictionary<EndPoint, Flow> m_flows = new();
    // 切网前的端口：仍然收着，但收到的一律丢弃，等同发往旧地址的包无人接收。
    private readonly List<Socket> m_abandoned = new();
    private readonly Direction m_up;
    private readonly Direction m_down;
    private readonly byte[] m_buffer = new byte[ushort.MaxValue];
    private readonly Stopwatch m_clock = Stopwatch.StartNew();
    private readonly Thread m_thread;
    private bool m_offline;
    private bool m_holdingReplies;
    private bool m_disposed;
    private int m_repliesToOldFlows;
    private int m_repliesToOldAddress;

    /// <summary>客户端连接的本机端口。</summary>
    public int Port { get; }

    /// <summary>切网后仍送到旧连接的回包数。</summary>
    public int RepliesToOldFlows { get { lock (m_gate) return m_repliesToOldFlows; } }

    /// <summary>切网后服务端仍发往旧地址、因此丢失的包数。</summary>
    public int RepliesToOldAddress { get { lock (m_gate) return m_repliesToOldAddress; } }

    public WeakNetRelay(int serverPort, WeakNetProfile profile, int seed)
    {
        m_server = new IPEndPoint(IPAddress.Loopback, serverPort);
        m_up = new Direction(seed * 2, profile.UpLoss, profile);
        m_down = new Direction(seed * 2 + 1, profile.DownLoss, profile);
        m_listener = OpenSocket();
        Port = ((IPEndPoint)m_listener.LocalEndPoint).Port;
        // 高优先级：测试帧率或机器繁忙时，中转自身不额外增加延迟。
        m_thread = new Thread(Loop) { IsBackground = true, Name = "WeakNetRelay", Priority = System.Threading.ThreadPriority.Highest };
        m_thread.Start();
    }

    public void GoOffline()
    {
        lock (m_gate)
        {
            m_offline = true;
            m_up.Clear();
            m_down.Clear();
        }
    }

    public void GoOnline()
    {
        lock (m_gate)
            m_offline = false;
    }

    /// <summary>为 true 时服务端发来的包都扣在中转里，放开后按原顺序送到；上行照常。</summary>
    public bool HoldReplies { set { lock (m_gate) m_holdingReplies = value; } }

    /// <summary>现有连接从此收不到服务端的数据，但仍收得到断开通知；之后新建的连接不受影响。</summary>
    public void LoseReplies()
    {
        lock (m_gate)
        {
            foreach (var flow in m_flows.Values)
                flow.LosesReplies = true;
        }
    }

    /// <summary>立即替服务端给现有连接发断开通知，扣着回包时也送到。心跳断线的时刻在 6–9 秒之间浮动，要固定时刻断线时用它。</summary>
    public void DropClients()
    {
        lock (m_gate)
        {
            foreach (var flow in m_flows.Values)
            {
                if (flow.Header == null)
                    continue;
                var notice = (byte[])flow.Header.Clone();
                notice[0] = KCP_DISCONNECT;
                Send(m_listener, notice, flow.Client);
            }
        }
    }

    public void Rebind()
    {
        lock (m_gate)
        {
            m_up.Clear();
            m_down.Clear();
            foreach (var flow in m_flows.Values)
            {
                m_abandoned.Add(flow.Upstream);
                flow.Upstream = OpenSocket();
                flow.BeforeRebind = true;
            }
        }
    }

    public void Dispose()
    {
        lock (m_gate)
            m_disposed = true;
        m_thread.Join();
        m_listener.Dispose();
        foreach (var flow in m_flows.Values)
            flow.Upstream.Dispose();
        foreach (var socket in m_abandoned)
            socket.Dispose();
    }

    private static Socket OpenSocket()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }

    private void Loop()
    {
        while (true)
        {
            lock (m_gate)
            {
                if (m_disposed)
                    return;
                Pump();
            }
            Thread.Sleep(1);
        }
    }

    private void Pump()
    {
        double now = m_clock.Elapsed.TotalMilliseconds;
        while (TryReceive(m_listener, out var client, out var data))
        {
            if (!m_flows.TryGetValue(client, out var flow))
                m_flows.Add(client, flow = new Flow { Client = client, Upstream = OpenSocket() });
            // 系统会把放掉的端口再分给新连接：旧连接的标记不能带过来（#466）。
            if (data[0] == KCP_REQUEST)
                flow.LosesReplies = flow.BeforeRebind = false;
            if (!m_offline)
                m_up.Accept(flow, data, now);
        }
        foreach (var flow in m_flows.Values)
        {
            while (TryReceive(flow.Upstream, out _, out var data))
            {
                if (data.Length >= KCP_HEADER_BYTES)
                    flow.Header = data[..KCP_HEADER_BYTES];
                if (!m_offline)
                    m_down.Accept(flow, data, now);
            }
        }
        foreach (var socket in m_abandoned)
        {
            while (TryReceive(socket, out _, out _))
                m_repliesToOldAddress++;
        }
        while (m_up.TryTake(now, out var flow, out var data))
            Send(flow.Upstream, data, m_server);
        while (!m_holdingReplies && m_down.TryTake(now, out var flow, out var data))
        {
            if (flow.LosesReplies && data[0] == KCP_DATA)
                continue;
            Send(m_listener, data, flow.Client);
            if (flow.BeforeRebind)
                m_repliesToOldFlows++;
        }
    }

    private bool TryReceive(Socket socket, out EndPoint from, out byte[] data)
    {
        from = new IPEndPoint(IPAddress.Any, 0);
        data = null;
        while (socket.Available > 0)
        {
            try
            {
                int count = socket.ReceiveFrom(m_buffer, ref from);
                data = new byte[count];
                Buffer.BlockCopy(m_buffer, 0, data, 0, count);
                return true;
            }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionReset or SocketError.WouldBlock)
            {
                // Windows 把“对端端口已关闭”记在发送方套接字上：客户端换连接后属正常，继续收下一个包。
            }
        }
        return false;
    }

    private static void Send(Socket socket, byte[] data, EndPoint to)
    {
        try
        {
            socket.SendTo(data, to);
        }
        catch (SocketException error) when (error.SocketErrorCode is SocketError.ConnectionReset or SocketError.WouldBlock)
        {
            // 同上；发送缓冲已满时等同丢包。
        }
    }
}
