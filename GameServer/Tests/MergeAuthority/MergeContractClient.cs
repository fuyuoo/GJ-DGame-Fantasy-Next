using Fantasy;
using LightProto;

/// <summary>
/// 版本协商契约的客户端一侧：用客户端（Unity）生成的 Outer 类型编码请求、解码 MergeContract 写回的响应。
/// </summary>
public static class MergeContractClient
{
    public static void Encode(string dir)
    {
        Directory.CreateDirectory(dir);
        Write(dir, MergeContractFiles.OpenRequest, MergeContractFixture.Encode(MergeContractFixture.OpenRequest()));
        Write(dir, MergeContractFiles.CommandRequest, MergeContractFixture.Encode(MergeContractFixture.CommandRequest()));
        Write(dir, MergeContractFiles.SettleRequest, MergeContractFixture.Encode(MergeContractFixture.SettleRequest()));
        Console.WriteLine("PASS [版本协商契约] 客户端编码开局、批次和结清回执请求");
    }

    public static void Decode(string dir)
    {
        MergeContractFixture.CheckOpenResponse(Read<G2C_OpenMergeResponse>(dir, MergeContractFiles.OpenResponse), true, "客户端解码开局响应");
        Console.WriteLine("PASS [版本协商契约] 客户端解码开局响应：执行版本、分支、确认点、快照与目标分离");
        MergeContractFixture.CheckOpenResponse(Read<G2C_OpenMergeResponse>(dir, MergeContractFiles.OpenWithoutTarget), false, "客户端解码缺目标开局响应");
        MergeContractFixture.CheckDefaults("客户端缺省值");
        Console.WriteLine("PASS [版本协商契约] 缺目标或缺省处置读作 Unknown，不是放行");
        MergeContractFixture.CheckCommandResponse(Read<G2C_MergeCommandResponse>(dir, MergeContractFiles.CommandResponse), "客户端解码批次响应");
        Console.WriteLine("PASS [版本协商契约] 客户端解码批次响应：序号、拒绝码、事件、快照与目标不串值");
        MergeContractFixture.CheckNotify(Read<G2C_MergeSwitchNotify>(dir, MergeContractFiles.Notify), "客户端解码切换通知");
        Console.WriteLine("PASS [版本协商契约] 客户端解码 Game → Gate 切换通知");
        for (var attempt = 0; attempt < MergeContractFixture.SettleSequence.Length; attempt++)
        {
            var disposition = MergeContractFixture.SettleSequence[attempt];
            MergeContractFixture.CheckSettleResponse(Read<G2C_MergeSettleResponse>(dir, MergeContractFiles.SettleResponse(attempt)),
                disposition, $"客户端解码第 {attempt + 1} 次回执响应");
            Console.WriteLine($"PASS [版本协商契约] 第 {attempt + 1} 次回执得到 {disposition}，状态取服务器记录");
        }
    }

    private static void Write(string dir, string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(dir, name), bytes);

    private static T Read<T>(string dir, string name) where T : IProtoParser<T>
        => MergeContractFixture.Decode<T>(File.ReadAllBytes(Path.Combine(dir, name)));
}
