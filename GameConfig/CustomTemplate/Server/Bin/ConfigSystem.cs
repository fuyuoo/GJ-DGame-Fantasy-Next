using Luban;

namespace GameProto
{
    /// <summary>
    /// 配置加载器。部署用环境变量 <see cref="ConfigRootVariable"/> 显式指定本版 Binary 目录；
    /// 未设置时按开发输出目录约定读取 GameServer/Configs/Binary（回环夹具与本机调试）。
    /// </summary>
    public class ConfigSystem
    {
        /// <summary>
        /// 部署绑定：本版配置 Binary 目录。设置后只从该目录读取，不存在即失败，不回落到开发目录。
        /// </summary>
        public const string ConfigRootVariable = "DGAME_CONFIG_ROOT";

        private static ConfigSystem m_instance;

        public static ConfigSystem Instance => m_instance != null ? m_instance : m_instance = new ConfigSystem();

        private bool m_init = false;

        private Tables m_tables;

        public Tables Tables
        {
            get
            {
                if (!m_init)
                {
                    Load();
                }

                return m_tables;
            }
        }

        /// <summary>
        /// 开发输出目录约定：从 bin/Debug/net10.0 上跳到 GameServer/Configs/Binary。
        /// </summary>
        public static string DevelopmentConfigRoot
            => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../Configs/Binary"));

        /// <summary>
        /// 本进程使用的配置目录：部署绑定优先，未绑定时用开发约定。
        /// </summary>
        public static string ResolveConfigRoot()
        {
            var root = Environment.GetEnvironmentVariable(ConfigRootVariable);
            if (root == null)
            {
                return DevelopmentConfigRoot;
            }

            if (!Directory.Exists(root))
            {
                throw new DirectoryNotFoundException($"{ConfigRootVariable} 指定的配置目录不存在：{root}");
            }

            return Path.GetFullPath(root);
        }

        /// <summary>
        /// 从指定目录读取 Binary，缺文件时报出目录与文件名。
        /// </summary>
        public static Func<string, ByteBuf> CreateLoader(string root) => file =>
        {
            var path = Path.Combine(root, file + ".bytes");
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"配置目录 {root} 缺少 {file}.bytes", path);
            }

            return new ByteBuf(File.ReadAllBytes(path));
        };

        /// <summary>
        /// 重载配置。
        /// </summary>
        public void Reload()
        {
            if (m_init)
            {
                m_tables.Reload();
            }
        }

        /// <summary>
        /// 加载配置。
        /// </summary>
        public void Load()
        {
            m_tables = new Tables(CreateLoader(ResolveConfigRoot()));
            m_init = true;
        }
    }
}
