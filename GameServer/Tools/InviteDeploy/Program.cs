// 云端内测部署工具：部署配置生成（服务端目录、客户端功能参数表）、部署检查、玩法候选打包与受控 KCP 探测。
// 输出不含入口地址、口令和签发材料。退出码：0 通过；1 检查不通过或探测失败；2 用法错误；3 探测阶段超时；
// candidate 被拒绝时取 CandidateFailure（10–18）。
using Fantasy;

switch (args)
{
    case ["server-config", .. var rest]:
        return DeployConfig.Server(rest);
    case ["client-config", .. var rest]:
        return DeployConfig.Client(rest);
    case ["check", .. var rest]:
        return DeployConfig.Check(rest);
    case ["config-compare", .. var rest]:
        return ConfigCompare.Run(rest);
    case ["play-version", var root]:
        return DeployConfig.PlayVersion(root);
    case ["candidate", .. var rest]:
        return CandidateCommand.Run(rest);
    case ["probe", .. var rest]:
        Client.Run(async () => await InviteProbe.Run(rest));
        return 0;
    default:
        Console.Error.WriteLine(string.Join(Environment.NewLine,
            DeployConfig.ServerUsage, DeployConfig.ClientUsage, DeployConfig.CheckUsage, ConfigCompare.Usage, DeployConfig.PlayVersionUsage,
            CandidateCommand.Usage, InviteProbe.Usage));
        return 2;
}
