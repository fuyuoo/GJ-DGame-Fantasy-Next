using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// 账号实体
/// </summary>
[EntitySerialize(Database = true)]
public sealed class Account : Entity
{
    /// <summary>
    /// 用户名
    /// </summary>
    public string Username { get; set; }

    /// <summary>
    /// 口令哈希：每个账号独立的盐加 PBKDF2，格式见 Hotfix.PasswordHash。
    /// </summary>
    public string PasswordHash { get; set; }

    /// <summary>
    /// 受控邀请流程开通的账号。内测环境（TbFuncParamConfig.InviteOnly）只接纳受邀账号。
    /// </summary>
    public bool Invited { get; set; }

    /// <summary>
    /// 账号创建时间
    /// </summary>
    public long CreateTime { get; set; }

    /// <summary>
    /// 账号上次登陆时间
    /// </summary>
    public long LastLoginTime { get; set; }

    /// <summary>
    /// 最近登录的服务器列表ID
    /// </summary>
    public List<int> RecentServerList { get; set; } = new List<int>();
}
