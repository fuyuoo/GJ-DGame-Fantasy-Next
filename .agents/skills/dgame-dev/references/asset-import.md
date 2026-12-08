# 来源素材迁入与导入

> **适用场景**：从来源工程迁入图标、界面图集、字体、Spine、特效；图片导入设置与图集 | **关联文档**：[resource-api.md](resource-api.md)、[naming-rules.md](naming-rules.md)、[unity-cli](../../unity-cli/SKILL.md)

来源工程素材位于 `D:\Games\Client\GameClient\Assets\GameResource`，归用户所有，按功能分批迁入；规则见 `GameUnity/AGENTS.md`「界面素材与动效」。所有导入、图集和 meta 由 Unity 资源数据库命令生成，不手写 `.meta`。

## 放哪里

YooAsset 收集配置在 `GameUnity/Assets/Editor/AssetBundleCollector/AssetBundleCollectorSetting.asset`，各组都用 `AddressByFileName`：**资源地址就是文件名，全工程必须唯一**，否则后加载的同名资源会顶替前者。

| 素材 | 目录 | 说明 |
|---|---|---|
| 打进图集的界面切图、棋子图标 | `Assets/BundleAssets/UIRaw/Atlas/<分组>/` | 图集工具按目录生成图集到 `Assets/AssetArt/Atlas`；`Background` 子目录单独成图 |
| 不进图集的大图、单张图 | `Assets/BundleAssets/UIRaw/Raw/<分组>/` | 图集工具排除此目录；**不要把单独加载的切图放进 `UIRaw/Atlas`**，图集工具会按图集规则处理它 |
| 窗口 prefab | `Assets/BundleAssets/UI/` | 窗口 prefab 不嵌进其他 prefab，DGame 按地址单独加载 |
| 字体 | `Assets/BundleAssets/Fonts/` | |
| 特效、Spine | `Assets/BundleAssets/Effects/` 或对应功能目录 | 先核对收集分组再放 |

文件名沿用来源工程命名；与本工程已有资源重名时加功能前缀，并在任务记录里写明映射。

## 导入步骤

1. 用资源导入命令复制源文件，保留源尺寸与 alpha。
2. **读回** TextureImporter 的实际设置，再按来源工程同一资源的设置（纹理类型、过滤、压缩、最大尺寸、mipmap）用 `set_import_settings` 调整；不照搬其他项目的像素风参数。
3. 修改图集或导入设置的序列化字段时，只改要改的字段。整体回写不完整的 `textureSettings` 会把其余字段清零。
4. 触发重新导入后，通过真实 `ResourceModule` 加载一次检查运行时纹理与 Sprite；Inspector 显示的值不证明打包后的结果。
5. 界面截图存到 `.agents/runs/<run-id>/` 或 `Temp/`，不写进 `Assets/`；同步工具在 `Assets/` 下留下的空目录连同 `.meta` 一起删除。

## 检查

- 资源地址唯一、导入设置符合约定由 Editor 测试守护（随二合第 1 批界面还原补齐）；新增素材后运行该测试。
- 静态检查不替代运行时加载和截图证据。
