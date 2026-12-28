using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DGame.AOT;
using Cysharp.Threading.Tasks;
using DGame;
using DGame.Patch;
using UnityEngine;

#if ENABLE_HYBRIDCLR
using HybridCLR;
#endif

#if ENABLE_OBFUZ
using Obfuz;
using Obfuz.EncryptionVM;
#endif

namespace Procedure
{
    /// <summary>
    /// 10-加载DLL
    /// </summary>
    public sealed class LoadAssemblyProcedure : ProcedureBase
    {
        public override bool UseNativeDialog => true;
        private bool m_enableAddressable;
        private int m_loadAssetCnt;
        private int m_loadMetadataAssetCnt;
        private bool m_loadAssemblyComplete;
        private bool m_loadMetadataAssemblyComplete;
        private bool m_loadAssemblyWait;
        private bool m_loadMetadataAssetWait;
        private Assembly m_mainLogicAssembly;
        private List<Assembly> m_hotfixAssemblyList;
        private UpdateSettings m_updateSettings;
        // 本次启动已失败：停在本流程，不进入热更入口
        private bool m_failed;

        public override void OnCreate(IFsm<IProcedureModule> fsm)
        {
            base.OnCreate(fsm);
            m_updateSettings = Settings.UpdateSettings;
            m_enableAddressable = m_updateSettings.EnableAddressable;
        }

        public override void OnEnter()
        {
            m_failed = false;
            SetUpStaticSecretKey();

#if ENABLE_HYBRIDCLR
            // 开始加载DLL之前先执行一下优化
            HybridCLROptimizer.OptimizeHybridCLR();
#endif

            m_hotfixAssemblyList = new List<Assembly>();
#if UNITY_EDITOR
            // 编辑器内热更程序集已随工程编译进当前域，与资源模式无关，不读 DLL 字节、不加载 AOT 元数据。
            m_mainLogicAssembly = CollectHotfixAssembliesFromDomain();
            m_loadMetadataAssemblyComplete = true;
            m_loadAssemblyComplete = true;
#else
            LoadAssembly().Forget();
#endif
        }

        private async UniTaskVoid LoadAssembly()
        {
            m_loadAssemblyComplete = false;

            if (m_updateSettings.Enable)
            {
                m_loadMetadataAssemblyComplete = false;
                LoadMetadataForAotAssembly();

                foreach (var hotfixDllName in m_updateSettings.HotUpdateAssemblies)
                {
                    // 已有一项失败：不再装载后面的程序集，等玩家重开
                    if (m_failed)
                    {
                        return;
                    }
                    var assetLocation = GetAssetLocation(hotfixDllName);
                    DLogger.Log($"======== 加载DLL资源: {assetLocation} ========");
                    m_loadAssetCnt++;
                    var result = await m_resourceModule.LoadAssetAsync<TextAsset>(assetLocation);
                    LoadAssetSuccess(result, hotfixDllName);
                }
                m_loadAssemblyWait = true;
            }
            else
            {
                m_loadMetadataAssemblyComplete = true;
                m_mainLogicAssembly = CollectHotfixAssembliesFromDomain();
            }

            if (m_loadAssetCnt == 0)
            {
                m_loadAssemblyComplete = true;
            }
        }

        /// <summary>
        /// 装载一个热更 DLL。缺失或装载异常都算本次启动失败（#298）：已装载的部分留在本进程，不再装另一套，下次启动退回。
        /// </summary>
        private void LoadAssetSuccess(TextAsset textAsset, string dllName)
        {
            m_loadAssetCnt--;

            try
            {
                if (textAsset == null)
                {
                    Fail(PatchStage.Assembly, $"缺少热更 DLL {dllName}");
                    return;
                }
                var assetName = textAsset.name;
                DLogger.Log($"加载热更DLL资源成功: [{assetName}]");

                var assembly = Assembly.Load(textAsset.bytes);

                if (string.Equals(m_updateSettings.LogicMainDllName, assetName, StringComparison.Ordinal))
                {
                    m_mainLogicAssembly = assembly;
                }
                m_hotfixAssemblyList.Add(assembly);
                DLogger.Log($"热更DLL加载成功: [{assembly.GetName().Name}]");
            }
            catch (Exception e)
            {
                DLogger.Error(e);
                Fail(PatchStage.Assembly, $"{dllName} 装载失败：{e.Message}");
            }
            finally
            {
                m_loadAssemblyComplete = m_loadAssemblyWait && m_loadAssetCnt == 0;
                if (textAsset != null)
                {
                    m_resourceModule.UnloadAsset(textAsset);
                }
            }
        }

        /// <summary>报告启动失败，只报第一次。之前记异常用 <c>DLogger.Error</c>：<c>DLogger.Fatal</c> 打完日志会再抛异常，走不到这里。</summary>
        private void Fail(PatchStage stage, string detail)
        {
            if (m_failed)
            {
                return;
            }
            m_failed = true;
            BootGuard.Fail(stage, detail);
        }

        /// <summary>
        /// 清单条目（如 GameLogic.dll）的资源地址：可寻址时就是条目名，否则是 Assets/AssemblyTextAssetPath/条目名+扩展名。
        /// </summary>
        private string GetAssetLocation(string dllName)
        {
            if (m_enableAddressable)
            {
                return dllName;
            }

            return Utility.PathUtil.GetRegularPath(
                Path.Combine("Assets", m_updateSettings.AssemblyTextAssetPath, $"{dllName}{m_updateSettings.AssemblyTextAssetExtension}"));
        }

        /// <summary>
        /// 从当前域按热更清单顺序收集热更程序集，返回主业务逻辑程序集。
        /// </summary>
        private Assembly CollectHotfixAssembliesFromDomain()
        {
            m_hotfixAssemblyList.Clear();
            var loadedAssemblies = new Dictionary<string, Assembly>(StringComparer.Ordinal);

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                loadedAssemblies[$"{assembly.GetName().Name}.dll"] = assembly;
            }

            foreach (var hotfixDllName in m_updateSettings.HotUpdateAssemblies)
            {
                if (loadedAssemblies.TryGetValue(hotfixDllName, out var assembly))
                {
                    m_hotfixAssemblyList.Add(assembly);
                }
            }

            loadedAssemblies.TryGetValue(m_updateSettings.LogicMainDllName, out var mainLogicAssembly);
            return mainLogicAssembly;
        }

        /// <summary>
        /// 为Aot Assembly加载原始metadata， 这个代码放Aot或者热更新都行。
        /// 一旦加载后，如果AOT泛型函数对应native实现不存在，则自动替换为解释模式执行。
        /// </summary>
        private void LoadMetadataForAotAssembly()
        {
            // 可以加载任意aot assembly的对应的dll。但要求dll必须与unity build过程中生成的裁剪后的dll一致，而不能直接使用原始dll。
            // HybridCLR 9 在打包时将裁剪后的 DLL 复制到 {项目目录}/Library/HybridCLR/AssembliesPostIl2CppStrip/{Target} 目录。

            // 注意，补充元数据是给AOT dll补充元数据，而不是给热更新dll补充元数据。
            // 热更新dll不缺元数据，不需要补充，如果调用LoadMetadataForAOTAssembly会返回错误
            if (m_updateSettings.AOTMetaAssemblies.Count == 0)
            {
                m_loadMetadataAssemblyComplete = true;
                return;
            }

            foreach (var aotDllName in m_updateSettings.AOTMetaAssemblies)
            {
                var assetLocation = GetAssetLocation(aotDllName);
                DLogger.Log($"加载AOT程序集: [{assetLocation}]");
                m_loadMetadataAssetCnt++;
                m_resourceModule.LoadAssetAsync<TextAsset>(assetLocation, asset => LoadMetadataAssetSuccess(asset, aotDllName));
            }

            m_loadMetadataAssetWait = true;
        }

        /// <summary>补充一份 AOT 元数据。缺失或与本安装包不配套（HybridCLR 返回错误）都算本次启动失败（#298）。</summary>
        private void LoadMetadataAssetSuccess(TextAsset textAsset, string dllName)
        {
            m_loadMetadataAssetCnt--;

            try
            {
                if (textAsset == null)
                {
                    Fail(PatchStage.Metadata, $"缺少 AOT 元数据 {dllName}");
                    return;
                }
                string assetName = textAsset.name;
                DLogger.Log($"LoadMetadataAssetSuccess: 加载元数据资源成功: [{assetName}]");

                byte[] bytes = textAsset.bytes;

#if ENABLE_HYBRIDCLR

                var mode = HomologousImageMode.SuperSet;
                var err = (LoadImageErrorCode)HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(bytes, mode);
                DLogger.Log($"LoadMetadataAssetSuccess: [{assetName}] mode:{mode} err:{err}");
                if (err != LoadImageErrorCode.OK)
                {
                    Fail(PatchStage.Metadata, $"{dllName} 补充元数据失败：{err}");
                }

#endif
            }
            catch (Exception e)
            {
                DLogger.Error(e);
                Fail(PatchStage.Metadata, $"{dllName} 补充元数据失败：{e.Message}");
            }
            finally
            {
                m_loadMetadataAssemblyComplete = m_loadMetadataAssetWait && m_loadMetadataAssetCnt == 0;
                if (textAsset != null)
                {
                    m_resourceModule.UnloadAsset(textAsset);
                }
            }
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
            if (m_failed)
            {
                return;
            }

            if (!m_loadAssemblyComplete)
            {
                return;
            }

            if (!m_loadMetadataAssemblyComplete)
            {
                return;
            }

            AllAssemblyLoadComplete();
        }

        /// <summary>
        /// 进入热更入口。入口缺失或抛异常都算本次启动失败（#298）；之后的登录页与规则装配由 GameStart 报告提交或失败。
        /// </summary>
        private void AllAssemblyLoadComplete()
        {
            if (m_mainLogicAssembly == null)
            {
                Fail(PatchStage.Assembly, $"主业务逻辑DLL丢失 请检查 UpdateSettings 的 LogicMainDllName 与 HotUpdateAssemblies；Player 另查宏 'ENABLE_HYBRIDCLR' 和是否存在文件=>{m_updateSettings.LogicMainDllName}.bytes");
                return;
            }

            var entryMethod = m_mainLogicAssembly.GetType("GameStart")?.GetMethod("Entrance", BindingFlags.Static | BindingFlags.Public);
            if (entryMethod == null)
            {
                Fail(PatchStage.Startup, "游戏主入口方法 'GameStart.Entrance' 丢失");
                return;
            }

            SwitchState<StartGameProcedure>();
            EnterGame(entryMethod);
        }

        internal void EnterGame(MethodInfo entryMethod)
        {
            try
            {
                entryMethod.Invoke(null, new object[] { new object[] { m_hotfixAssemblyList } });
            }
            catch (TargetInvocationException e)
            {
                DLogger.Error(e.InnerException ?? e);
                Fail(PatchStage.Startup, (e.InnerException ?? e).Message);
            }
        }

        private void SetUpStaticSecretKey()
        {
#if ENABLE_OBFUZ
            DLogger.Info("Enable Obfuz");
            DLogger.Info("SetUpStaticSecret begin");
            EncryptionService<DefaultStaticEncryptionScope>.Encryptor =
                new GeneratedEncryptionVirtualMachine(Resources.Load<TextAsset>("Obfuz/defaultStaticSecretKey").bytes);
            DLogger.Info("SetUpStaticSecret end");
#else
            DLogger.Info("Disable Obfuz");
#endif
        }
    }
}
