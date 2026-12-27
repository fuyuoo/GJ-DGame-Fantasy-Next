# 热更代码工作流

> **适用场景**：HybridCLR、`GameStart`、热更 DLL、AOT metadata、程序集边界 | **关联文档**：[architecture.md](architecture.md)、[hotpatch-workflow.md](hotpatch-workflow.md)

## 程序集边界

| 程序集 | 是否热更 | 说明 |
|--------|----------|------|
| `DGame.AOT` | 否 | 启动流程、DLL 加载、AOT metadata |
| `DGame.Runtime` | 否 | 框架运行时、模块接口与二次封装 |
| `Fantasy-Next.Unity` | 是 | Fantasy 客户端框架热更源码副本 |
| `DGame.SharedGameplay` | 是 | 三端共享玩法核心（内嵌包 `com.dgame.shared-gameplay`），不引用引擎和其他热更程序集，先于 `GameProto`、`GameLogic` 加载 |
| `GameProto` | 是 | Luban 生成代码和协议配置 |
| `GameBattle` | 是 | 战斗逻辑 |
| `GameLogic` | 是 | 主业务入口、UI、模块实现 |

`GameUnity/Assets/DGame/Runtime/Setting/UpdateSettings.asset` 当前配置：

| 字段 | 当前值 |
|------|--------|
| `HotUpdateAssemblies` | `Fantasy-Next.Unity.dll`、`DGame.SharedGameplay.dll`、`GameProto.dll`、`GameBattle.dll`、`GameLogic.dll` |
| `LogicMainDllName` | `GameLogic.dll` |
| `AssemblyTextAssetPath` | `BundleAssets/DLL` |
| `AssemblyTextAssetExtension` | `.bytes` |
| `AOTMetaAssemblies` | 11 项，与 Generate/All 生成的 `PatchedAOTAssemblyList` 取同一集合：`mscorlib.dll`、`System.dll`、`System.Core.dll`、`DGame.Runtime.dll`、`UniTask.dll`、`UnityEngine.CoreModule.dll`、`System.Runtime.CompilerServices.Unsafe.dll`、`DOTween.dll`、`Newtonsoft.Json.dll`、`Unity.InputSystem.dll`、`UnityEngine.UI.dll`。迁入 Spine（#192）后未重跑 Generate/All，是否要补 Spine 程序集未验证 |

**新增或删除热更程序集**要同步 4 处：`GameLogic.asmdef` 的引用、`ProjectSettings/HybridCLRSettings.asset` 的 `hotUpdateAssemblies`、`ProjectSettings/Obfuz.asset` 的 `assembliesToObfuscate`（当前含 `DGame.SharedGameplay`、`GameProto`、`GameBattle`、`GameLogic`）、`UpdateSettings.asset` 的 `HotUpdateAssemblies`，然后执行 `HybridCLR/Generate/All`。后三处属于设置修改，按仓库授权边界先说明变更并取得确认；有已注册的 Unity 命令就用命令，不直接改文本。

**当前状态**（[#180](https://github.com/fuyuoo/GJ-DGame-Fantasy-Next/issues/180)）：Windows 64 已按 IL2CPP + HybridCLR 配置。

- 设置：Standalone 脚本后端 IL2CPP，API 兼容 `NET_Unity_4_8`；`ENABLE_HYBRIDCLR` 加在 Standalone、iOS、Android、WSA、WebGL 五个平台组；`HybridCLRSettings.enable` 为 1。
- 数据目录：HybridCLR 9.1.0 用 `GameUnity/Library/HybridCLR`（不入库）。换机器或清 `Library` 后先在 `HybridCLR/Installer` 核对已装版本等于包版本，不一致时安装会 git clone 下载，先取得授权。
- 生成：`HybridCLR/Generate/All` 可在本机运行，裁剪后 AOT DLL 在 `Library/HybridCLR/AssembliesPostIl2CppStrip/StandaloneWindows64`。只被 AB 资源引用的 AOT 类型对裁剪器不可见，由手写入库的 `GameUnity/Assets/link.xml` 保留（Timeline、Spine、视频）。同一文件还多留了粒子、动画、音频、UI、TextMeshPro、DOTween、`DGame.Runtime` 和 CoreModule 的常用绘制类型给以后的热更用（#721，1.1 安装包起生效）；清单以文件为准。
- Spine：spine-unity 4.3.115 与 spine-csharp 4.3.41 以内嵌包放在 `GameUnity/Packages/`（#192），`GameLogic`、`DGame.Editor` 的 `versionDefines` 按包名定义 `SPINE_UNITY`、`SPINE_CSHARP`，`UISpineWidget` 与 `SpineModelHelper` 参与编译。
- 产物：`BundleAssets/DLL` 有与两份清单一一对应的 bytes，`DGame.Tooling.Editor.Tests` 的 `HotUpdateAssemblyTests` 检查它们的元数据与地址。另有不在清单的旧 `YooAsset.dll.bytes`、`Assembly-CSharp.dll.bytes`，是否删除待定。
- 混淆：不启用。`Obfuz.asset` 的 `buildPipelineSettings.enable` 为 0，与 `ENABLE_OBFUZ` 一起开关（`ProjectObfuzPipelineSwitchesWithDefine` 检查）。`HybridCLR/ObfuzExtension/CompileAndObfuscateDll` 检测要求 error 为 0；保留规则在 `Assets/Obfuz/PreserveConfigEnumNames.xml`，含 `GameLogic.GameMainBtnType` 的枚举成员名。该菜单会改写 `Assets/Obfuz/SymbolObfus/`，运行后还原，不提交。

Player 内加载、AOT 泛型、包内表现与体积只能真实出包验证。IL2CPP 模块的安装方式（本机编辑器为独立安装，用组件安装器）、出包顺序与包内检查见[出包检查清单](../../../../docs/design/系统/热更与出包/出包检查清单.md)；装模块、出包都要用户授权。

---

## 热更入口

入口文件：`GameUnity/Assets/Scripts/HotFix/GameLogic/GameStart.cs`。

```csharp
public static void Entrance(object[] objects)
{
    m_hotfixAssembly = (List<Assembly>)objects[0];
    GameEventLauncher.Init();
    DGame.Utility.UnityUtil.AddDestroyListener(OnDestroy);
    InitLanguageSettings();
    StartGame();
}
```

约束：

- 主入口类型名必须是 `GameStart`。
- 入口方法必须是 public static `Entrance(object[] objects)`。
- `GameEventLauncher.Init()` 是 DGame 接口事件初始化入口。

> **热更层无 Procedure**。启动状态机（`XxxProcedure`）位于 `DGame.AOT`。`GameStart.StartGame()` 启动 `OpenOnlineLogin()`：先装配本地规则（`MergeBoardTables.Rules`；失败按 Config 阶段报启动失败，不开登录页），再等待 `InitializeOnline()` 初始化 Fantasy 客户端并激活数据模块，然后用 `await GameModule.UIModule.ShowWindowAsyncAwait<MainLoginUI>()` 打开登录首屏，成功后 `BootGuard.Commit()`。

---

## 日常开发步骤

| 场景 | 步骤 |
|------|------|
| Editor 内开发 | 直接改热更代码 Play，DLL 随工程编译，无需打包 |
| 模拟热更验证 | HybridCLR Generate → `DGame Tools/Build/Build Dll And CopyTo AssemblyTextAssetPath` 拷 DLL → ReleaseTools 打资源包。编辑器内只做 bytes 元数据检查（`DGame.Tooling.Editor.Tests`），字节加载只在 Player 验证 |
| Android 真机整版补丁 | 冻结底包（`Build-InviteAndroid.ps1 -PatchEnvironment`）→ 补丁 AB（`-AssetBundlesOnly`）→ `Publish-AndroidPatch.ps1` 发布并切换入口 → 启动页下载候选并登记待试 → 下次冷启动试用（详见 [hotpatch-workflow.md](hotpatch-workflow.md)） |

首包构建或 AOT 程序集/泛型引用变动时，如果启用了 HybridCLR 热更新（`ENABLE_HYBRIDCLR` / `UpdateSettings.Enable` 为 true），必须先执行一次 `HybridCLR/Generate/All`（GenerateAll 等价入口），再执行 BuildPlayer、`BuildDllCommand.BuildAndCopyDlls()` 和 AB 构建。

新功能落位顺序：事件接口 `IEvent/` → UI（`GameLogic/UI`）→ 业务模块（`GameLogic/Module`）→ 在 `GameStart` 或对应模块初始化处接入，不新增 AOT 层 Procedure。

---

## DLL 加载流程

`LoadAssemblyProcedure` 位于 `GameUnity/Assets/DGame.AOT/Procedure/LoadAssemblyProcedure.cs`。Editor 内（不论资源模式）和未启用 HybridCLR 的 Player 从当前域按 `HotUpdateAssemblies` 顺序收集，直接到第 7 步；启用 HybridCLR 的 Player：

1. 先加载 `AOTMetaAssemblies` 对应 `.dll.bytes`。
2. 按 `HotUpdateAssemblies` 加载热更 DLL TextAsset。
3. 对每个热更 DLL 执行 `Assembly.Load(textAsset.bytes)`。
4. DLL 名等于 `LogicMainDllName` 时作为主业务程序集。
5. 所有热更程序集加入 `m_hotfixAssemblyList`。
6. TextAsset 加载完后调用 `m_resourceModule.UnloadAsset(textAsset)`。
7. 加载完成后反射调用 `GameStart.Entrance(object[] objects)`。

当 `UpdateSettings.EnableAddressable` 为 true 时，DLL location 可直接是 `GameLogic.dll`；否则拼接为 `Assets/BundleAssets/DLL/GameLogic.dll.bytes`。

---

## AOT metadata

运行时加载：

```csharp
HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(
    bytes,
    HomologousImageMode.SuperSet);
```

注意：

- metadata 是给 AOT DLL 补充元数据，不是给热更 DLL 补充元数据。
- 加载的 DLL 必须来自 Unity Build 过程中生成的裁剪后 AOT DLL，即 `GameUnity/Library/HybridCLR/AssembliesPostIl2CppStrip/{Target}`。
- `BuildDllCommand.CopyAotAssembliesToAssetPath` 明确要求先 BuildPlayer，再复制 AOT 裁剪 DLL。完整构建入口先复制 DLL 再 BuildPlayer，复制的是上一次裁剪结果，出包后按[出包检查清单](../../../../docs/design/系统/热更与出包/出包检查清单.md#2-出包)重跑核对。

---

## AOT 泛型补充步骤

当真机出现 AOT 泛型缺失、`ExecutionEngineException` 或 Editor 正常但 IL2CPP 异常时，按这个顺序处理：

1. 启用 HybridCLR 热更新时，先执行 `HybridCLR/Generate/All`，刷新 HybridCLR 生成产物和泛型引用。
2. 执行一次目标平台 BuildPlayer，生成裁剪后的 AOT DLL。
3. 使用菜单 `DGame Tools/Build/Build Dll And CopyTo AssemblyTextAssetPath` 编译并复制热更 DLL 与 AOT metadata。
4. 确认 DLL 已复制到 `GameUnity/Assets/BundleAssets/DLL/*.dll.bytes`。
5. 重新构建 YooAsset 资源包，保证 DLL bytes 进入包体或远端资源。
6. 真机运行时由 `LoadAssemblyProcedure` 先加载 AOT metadata，再按 `HotUpdateAssemblies` 的顺序加载热更 DLL。

如果仍缺失泛型，补显式泛型引用或生成对应 AOTGenericReferences，再重复上述步骤。

常见需要补充的泛型（AOT 未实例化、热更侧首次用到时易缺失）：

- `List<自定义类型>`、`Dictionary<自定义, 自定义>` 等容器
- `UniTask<自定义类型>` 异步返回值
- `Action<自定义类型>` / `Func<自定义类型>` 委托
- `MemoryPool.Spawn<自定义类型>()` 等泛型方法调用

处理办法：在 AOT 层（如 `AOTGenericReferences` 或任意 AOT 程序集）显式写出这些封闭泛型的引用，让 IL2CPP 预先实例化。

---

## HybridCLR 限制清单

热更代码中避免或谨慎使用：

| 限制点 | 处理建议 |
|--------|----------|
| AOT 程序集 internal 类型或 internal 成员 | 不从热更层依赖 AOT internal；通过 public API 或 DGame 封装暴露 |
| `dynamic` | 避免使用，优先静态类型 |
| 运行时 Emit | IL2CPP/HybridCLR 场景不可依赖 |
| 表达式树 `Compile()` | 不要依赖运行时代码生成 |
| 复杂反射创建泛型 | 补 AOT metadata 和显式泛型引用 |
| Marshal/PInvoke | 热更层谨慎使用，优先 AOT 层封装 |
| `[RuntimeInitializeOnLoadMethod]` | 热更侧不会按 Unity AOT 启动流程自然执行，放到 `GameStart` 显式调用 |
| `[RequireComponent]` | 热更侧自动收集有限制，必要时使用项目 collector 或运行时显式校验 |

`HybRidCLRNoSupportAttributeCollector.cs` 已处理部分热更侧不支持特性收集，但业务代码不要假设所有 Unity Attribute 都会自动生效。

---

## 常见错误

| 错误 | 正确做法 |
|------|---------|
| `Entrance(Assembly[] assemblies)` | `Entrance(object[] objects)` |
| 忘记 `GameEventLauncher.Init()` | 在 `GameStart.Entrance` 早期调用 |
| 热更 DLL TextAsset 加载后不释放 | `LoadAssemblyProcedure` 中 `UnloadAsset(textAsset)` |
| 在 `GameProto` 写业务逻辑 | 放到 `GameLogic` 或 `GameBattle` |
| 用 `dynamic`/Emit 绕过 AOT 泛型问题 | 补 AOT metadata 和显式泛型引用 |
| 首包或 AOT 变动后未跑 GenerateAll | 启用 HybridCLR 热更新时先执行 `HybridCLR/Generate/All` |
| 手工复制原始 AOT DLL | 复制 BuildPlayer 后裁剪 DLL |
| 资源路径写 `BundleAssets/DLL` | DGame 使用 `BundleAssets/DLL` |

## 交叉引用

Host 模式下热更 DLL 随整版补丁由 `DGame.Patch` 下载与校验，见 [hotpatch-workflow.md](hotpatch-workflow.md) 的 Host 表。下列 YooAsset 方法在 Host 下只读本地清单，远端下载只用于 WebGL：

- `GameModule.ResourceModule.RequestPackageVersionAsync(...)`：请求最新包版本
- `GameModule.ResourceModule.UpdatePackageManifestAsync(...)`：更新资源清单
- `GameModule.ResourceModule.CreateResourceDownloader(...)`：创建下载器
- `GameModule.ResourceModule.GetPackageVersion(...)`：读取本地包版本

| 关联主题 | 文档 |
|---------|------|
| 资源包下载与缓存清理 | [hotpatch-workflow.md](hotpatch-workflow.md) |
| 整包 / AB 构建 | [build-pipeline.md](build-pipeline.md) |
| 程序集分层与落位 | [architecture.md](architecture.md) |
