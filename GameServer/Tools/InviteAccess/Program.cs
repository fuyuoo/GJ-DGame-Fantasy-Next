// 内测邀请工具：开通、撤销与核验受邀账号。连接取自部署的 Fantasy.jsonc，连接串里的 ${变量} 从运行环境读取。
// 口令只从标准输入读一行，不进命令行和输出。退出码：0 成功；1 失败（账号已存在、不存在、确认超时等）；2 用法错误。
const string usage = "用法：InviteAccess --fantasy <Fantasy.jsonc> add <账号>（口令从标准输入读一行）\n" +
                     "      InviteAccess --fantasy <Fantasy.jsonc> revoke <账号> [--wait-seconds <秒，默认 30>]\n" +
                     "      InviteAccess --fantasy <Fantasy.jsonc> show <账号>";

if (args is not ["--fantasy", var fantasy, var command and ("add" or "revoke" or "show"), var username, .. var rest] ||
    (rest.Length > 0 && rest is not ["--wait-seconds", _]) || (rest.Length > 0 && command != "revoke"))
{
    Console.Error.WriteLine(usage);
    return 2;
}

int waitSeconds = 30;
if (rest.Length > 0 && (!int.TryParse(rest[1], out waitSeconds) || waitSeconds <= 0))
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    var store = InviteStore.FromFantasyConfig(fantasy);
    switch (command)
    {
        case "add":
        {
            var password = Console.In.ReadLine() ?? "";
            var id = await store.Add(username, password);
            Console.WriteLine($"已开通受邀账号 {username}（账号 {id}）");
            return 0;
        }
        case "revoke":
        {
            var id = await store.Revoke(username);
            Console.WriteLine($"已写入撤销：{username}（账号 {id}），认证、Gate 与 Game 即时拒绝；等待 Game 在玩家锁内确认");
            var confirmed = await store.WaitConfirmed(id, TimeSpan.FromSeconds(waitSeconds));
            if (confirmed == 0)
            {
                Console.WriteLine($"FAIL {waitSeconds} 秒内 Game 未确认撤销；撤销记录已生效，Game 恢复后补确认，可用 show 核验");
                return 1;
            }

            Console.WriteLine($"撤销已确认：{DateTimeOffset.FromUnixTimeMilliseconds(confirmed):O}，此后该账号不再推进序号或写档");
            return 0;
        }
        default:
        {
            var state = await store.Find(username);
            if (state == null)
            {
                Console.WriteLine($"FAIL 账号不存在：{username}");
                return 1;
            }

            static string Time(long value) => value == 0 ? "无" : DateTimeOffset.FromUnixTimeMilliseconds(value).ToString("O");
            Console.WriteLine($"账号 {username}（{state.AccountId}）受邀 {state.Invited}，账号库撤销 {Time(state.AuthRevokedAt)}，" +
                              $"玩家库撤销 {Time(state.GameRevokedAt)}，Game 确认 {Time(state.ConfirmedAt)}");
            return 0;
        }
    }
}
catch (InviteException error)
{
    Console.WriteLine($"FAIL {error.Message}");
    return 1;
}
