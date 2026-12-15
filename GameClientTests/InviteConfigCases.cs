using GameLogic;
using GameProto;
using Luban;

/// <summary>
/// 客户端认证入口（spec #282「两套入口配置」）：只取功能参数表 Binary 里的环境标识、认证地址和端口，
/// 不经 PlayMode 夹具的地址覆盖；两组受控值各写成一份 Binary 再读回解析，非法值报出字段且不给出任何入口。
/// </summary>
internal static class InviteConfigCases
{
    public static (string Name, Action Run)[] All() =>
    [
        (nameof(InviteConfigResolvesTheExportedLoopbackEntry), InviteConfigResolvesTheExportedLoopbackEntry),
        (nameof(InviteConfigResolvesEachControlledSetFromItsBinary), InviteConfigResolvesEachControlledSetFromItsBinary),
        (nameof(InviteConfigRejectsInvalidEntriesWithoutFallback), InviteConfigRejectsInvalidEntriesWithoutFallback)
    ];

    private static FuncParamConfig Exported()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "../../../../GameServer/Configs/Binary");
        return new TbFuncParamConfig(new ByteBuf(File.ReadAllBytes(Path.Combine(directory, "tbfuncparamconfig.bytes")))).Data;
    }

    private static AuthEntry Resolve(FuncParamConfig param)
    {
        Check.True(AuthEntry.TryResolve(param.EnvironmentId, param.AuthenticationAddress, param.AuthenticationPort,
            out var entry, out var error), $"解析认证入口：{error}");
        return entry;
    }

    /// <summary>本批导出（回环数据）：环境 loopback、非内测，入口就是表里的地址和端口。</summary>
    private static void InviteConfigResolvesTheExportedLoopbackEntry()
    {
        var param = Exported();
        var entry = Resolve(param);
        Check.Equal("loopback", entry.EnvironmentId, "回环环境标识");
        Check.Equal(false, param.InviteOnly, "回环不是内测");
        Check.Equal(param.AuthenticationAddress, entry.Address, "认证地址取自功能参数表");
        Check.Equal(param.AuthenticationPort, entry.Port, "认证端口取自功能参数表");
    }

    /// <summary>两组受控值分别写成 Binary 再读回：各自解析出自己的认证入口，互不串用。</summary>
    private static void InviteConfigResolvesEachControlledSetFromItsBinary()
    {
        var sets = new[]
        {
            (Environment: "loopback-check", InviteOnly: false, Address: "auth.loopback-check.invalid", Port: 21001),
            (Environment: "invite-check", InviteOnly: true, Address: "auth.invite-check.invalid", Port: 22001)
        };
        foreach (var set in sets)
        {
            var param = Exported();
            param.EnvironmentId = set.Environment;
            param.InviteOnly = set.InviteOnly;
            param.AuthenticationAddress = set.Address;
            param.AuthenticationPort = set.Port;
            var bytes = LubanRowWriter.One(param, FuncParamConfig.DeserializeFuncParamConfig);
            var loaded = new TbFuncParamConfig(new ByteBuf(bytes)).Data;
            var entry = Resolve(loaded);
            Check.Equal(set.Environment, entry.EnvironmentId, $"{set.Environment} 的环境标识");
            Check.Equal(set.InviteOnly, loaded.InviteOnly, $"{set.Environment} 的内测开关");
            Check.Equal(set.Address, entry.Address, $"{set.Environment} 的认证地址");
            Check.Equal(set.Port, entry.Port, $"{set.Environment} 的认证端口");
        }
    }

    /// <summary>空环境标识、空入口、端口越界都报出 TbFuncParamConfig 的字段，且不给出任何地址。</summary>
    private static void InviteConfigRejectsInvalidEntriesWithoutFallback()
    {
        var cases = new[]
        {
            (Environment: "", Address: "127.0.0.1", Port: 20001, Error: "TbFuncParamConfig.EnvironmentId 为空"),
            (Environment: " ", Address: "127.0.0.1", Port: 20001, Error: "TbFuncParamConfig.EnvironmentId 为空"),
            (Environment: "loopback", Address: "", Port: 20001, Error: "TbFuncParamConfig.AuthenticationAddress 为空"),
            (Environment: "loopback", Address: "127.0.0.1", Port: 0, Error: "TbFuncParamConfig.AuthenticationPort 0 不在 1–65535"),
            (Environment: "loopback", Address: "127.0.0.1", Port: 65536, Error: "TbFuncParamConfig.AuthenticationPort 65536 不在 1–65535")
        };
        foreach (var item in cases)
        {
            Check.Equal(false, AuthEntry.TryResolve(item.Environment, item.Address, item.Port, out var entry, out var error),
                $"拒绝 {item.Error}");
            Check.Equal(item.Error, error, "诊断字段");
            Check.Equal(null, entry.Address, $"{item.Error} 时不给出入口");
        }
    }
}
