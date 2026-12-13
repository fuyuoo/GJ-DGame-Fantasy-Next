namespace GameLogic
{
    /// <summary>
    /// 认证入口：只取本批导出的功能参数表（环境标识、认证地址和端口），不合法时报出字段，不回落到其他地址。
    /// 客户端、GameClientTests 和配置预检（MergeAuthority）编译同一份文件，所以这里不引用 Unity、Luban 生成类型或框架。
    /// </summary>
    public readonly struct AuthEntry
    {
        public readonly string EnvironmentId;
        public readonly string Address;
        public readonly int Port;

        private AuthEntry(string environmentId, string address, int port)
        {
            EnvironmentId = environmentId;
            Address = address;
            Port = port;
        }

        /// <summary>校验并返回认证入口；不合法时 <paramref name="error"/> 写明 TbFuncParamConfig 的字段。</summary>
        public static bool TryResolve(string environmentId, string address, int port, out AuthEntry entry, out string error)
        {
            entry = default;
            if (string.IsNullOrWhiteSpace(environmentId))
                error = "TbFuncParamConfig.EnvironmentId 为空";
            else if (string.IsNullOrWhiteSpace(address))
                error = "TbFuncParamConfig.AuthenticationAddress 为空";
            else if (port < 1 || port > 65535)
                error = $"TbFuncParamConfig.AuthenticationPort {port} 不在 1–65535";
            else
            {
                error = null;
                entry = new AuthEntry(environmentId, address, port);
                return true;
            }

            return false;
        }
    }
}
