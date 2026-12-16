using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DGame.SharedGameplay;
using Fantasy;
using Fantasy.Network;
using Fantasy.Tasks;
using GameLogic;

/// <summary>
/// 二合 KCP 请求与 Headless 回放读取：云端探测（InviteDeploy probe）与准入验收（MergeAuthority InviteCheck）链接同一份文件。
/// 指令编码与客户端同源（MergeCommandEncoder）。
/// </summary>
static class MergeRpc
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>从存档生成一次可行操作的 Headless 回放；摘要写到存档旁的 .headless.log，不混进输出。</summary>
    public static Replay Headless(string headless, string openingPath)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in new[] { headless, "--from-state", openingPath })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Headless");
        var summary = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        File.WriteAllText(Path.ChangeExtension(openingPath, ".headless.log"), summary.Result);
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Headless 退出码 {process.ExitCode}");
        return JsonSerializer.Deserialize<Replay>(output, Json) ?? throw new InvalidOperationException("Headless 报告为空");
    }

    public static C2A_RegisterRequest Register(string user, string password)
    {
        var request = C2A_RegisterRequest.Create();
        request.UserName = user;
        request.Password = password;
        return request;
    }

    public static C2A_LoginRequest Login(string user, string password)
    {
        var request = C2A_LoginRequest.Create();
        request.UserName = user;
        request.Password = password;
        return request;
    }

    public static C2G_LoginRequest GateLogin(string token, int zone)
    {
        var request = C2G_LoginRequest.Create();
        request.Token = token;
        request.ServerID = zone;
        return request;
    }

    /// <summary>认证服务回复后会关闭会话，每次请求另连一次。</summary>
    public static async FTask<IResponse> Call<T>(string address, T request) where T : IRequest
    {
        var session = await Session.Connect(address, NetworkProtocolType.KCP);
        return await session.Call(request);
    }

    /// <summary>KCP 验收客户端报告的发布号：不是安装包，固定一个可辨认的标识。</summary>
    public const string ProbeRelease = "kcp-probe";

    /// <summary>开局与恢复，报告探测客户端的发布号、宿主与客户端协议版本（MergeVersionCheck）。</summary>
    public static async FTask<G2C_OpenMergeResponse> Open(Session gate, string version, string previousBranch = "",
        string release = ProbeRelease, string host = "", int protocol = MergeVersionCheck.ProtocolVersion)
    {
        var request = C2G_OpenMergeRequest.Create();
        request.PlayVersion = version;
        request.PreviousBranch = previousBranch;
        request.ReleaseId = release;
        request.HostVersion = host;
        request.ProtocolVersion = protocol;
        var response = (G2C_OpenMergeResponse)await gate.Call(request);
        if (response.ErrorCode == 0)
            return response;
        var code = response.ErrorCode;
        response.Dispose();
        throw new InvalidOperationException($"开局 RPC 返回 {code}");
    }

    public static FTask<G2C_MergeCommandResponse> Submit(Session gate, string version, string branch, Operation operation)
        => SubmitBatch(gate, version, branch, operation);

    public static async FTask<G2C_MergeCommandResponse> SubmitBatch(Session gate, string version, string branch,
        params Operation[] operations)
    {
        var request = C2G_MergeCommandRequest.Create();
        request.PlayVersion = version;
        request.Branch = branch;
        foreach (var operation in operations)
            request.Commands.Add(MergeCommandEncoder.Encode(operation.Sequence, operation.LogicalTime,
                MergeCommand.Create(operation.Kind, operation.A, operation.B, operation.C, operation.Ink)));
        var response = (G2C_MergeCommandResponse)await gate.Call(request);
        if (response.ErrorCode == 0)
            return response;
        var code = response.ErrorCode;
        response.Dispose();
        throw new InvalidOperationException($"指令 RPC 返回 {code}");
    }
}

// Headless 回放报告（GameHeadless 的 ReplayReport 只读需要的字段）。
sealed record Replay(ReplayVersion Version, ReplayInput Input, ReplayState Initial, ReplayStep[] Steps,
    Playthrough Playthrough, string? FirstDifference);
sealed record Playthrough(string Scenario, string InitialState, Operation[] Operations, PlaythroughStep[] Steps,
    PlaythroughEnd End);
sealed record PlaythroughStep(MergeRejection Rejection, ReplayEvent[] Events, string Digest);
sealed record PlaythroughEnd(int Day);
sealed record ReplayVersion(string PlayVersion);
sealed record ReplayInput(Operation[] Operations);
sealed record ReplayStep(MergeRejection Rejection, ReplayState State, ReplayEvent[] Events);
sealed record ReplayState(long LogicalTime, int Stamina, int[] RewardDepot, string Saved, string Digest);
sealed record ReplayEvent(MergeEventKind Kind, int Source, int Target, int Piece, int Value);
readonly record struct Operation(long Sequence, long LogicalTime, MergeCommandType Kind, int A, int B, int C = 0, byte[]? Ink = null);
