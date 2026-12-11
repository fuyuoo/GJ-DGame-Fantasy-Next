using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DGame.AOT;
using Cysharp.Threading.Tasks;
using DGame;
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
        private bool m_enableAddressable = true;
        private int m_loadAssetCnt;
        private int m_loadMetadataAssetCnt;
        private int m_failureAssetCnt;
        private int m_failureMetadataAssetCnt;
        private bool m_loadAssemblyComplete;
        private bool m_loadMetadataAssemblyComplete;
        private bool m_loadAssemblyWait;
        private bool m_loadMetadataAssetWait;
        private Assembly m_mainLogicAssembly;
        private List<Assembly> m_hotfixAssemblyList;
        private UpdateSettings m_updateSettings;

        public override void OnCreate(IFsm<IProcedureModule> fsm)
        {
            base.OnCreate(fsm);
            m_updateSettings = Settings.UpdateSettings;
            m_enableAddressable = m_updateSettings.EnableAddressable;
        }

        public override void OnEnter()
        {
            // DLogger.Info("======== 10-加载DLL流程 ========");
            
            SetUpStaticSecretKey();

#if ENABLE_HYBRIDCLR
            // 开始加载DLL之前先执行一下优化
            HybridCLROptimizer.OptimizeHybridCLR();
#endif

            m_hotfixAssemblyList = new List<Assembly>();
#if UNITY_EDITOR
            // 编辑器内热更程序集已随工程编译进当前域，与资源模式无关，不读 DLL 字节、不加载 AOT 元数据。
            m_mainLogicAssembly = GetMainLogicAssembly();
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
                    var assetLocation = hotfixDllName;
                    if (!m_enableAddressable)
                    {
                        assetLocation = Utility.PathUtil.GetRegularPath(
                            Path.Combine("Assets", m_updateSettings.AssemblyTextAssetPath,
                                $"{hotfixDllName}{m_updateSettings.AssemblyTextAssetExtension}"));
                    }
                    DLogger.Log($"======== 加载DLL资源: {assetLocation} ========");
                    m_loadAssetCnt++;
                    var result = await m_resourceModule.LoadAssetAsync<TextAsset>(assetLocation);
                    LoadAssetSuccess(result);
                }
                m_loadAssemblyWait = true;
            }
            else
            {
                m_loadMetadataAssemblyComplete = true;
                m_mainLogicAssembly = GetMainLogicAssembly();
            }

            if (m_loadAssetCnt == 0)
            {
                m_loadAssemblyComplete = true;
            }
        }

        private void LoadAssetSuccess(TextAsset textAsset)
        {
            m_loadAssetCnt--;

            if (textAsset == null)
            {
                DLogger.Warning("加载热更DLL失败");
                return;
            }
            var assetName = textAsset.name;
            DLogger.Log($"加载热更DLL资源成功: [{assetName}]");

            try
            {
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
                m_failureAssetCnt++;
                DLogger.Fatal(e);
                throw;
            }
            finally
            {
                m_loadAssemblyComplete = m_loadAssemblyWait && m_loadAssetCnt == 0;
            }
            m_resourceModule.UnloadAsset(textAsset);
        }

        /// <summary>
        /// 从当前域按热更清单顺序收集热更程序集，返回主业务逻辑程序集。
        /// </summary>
        private Assembly GetMainLogicAssembly()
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
                var assetLocation = aotDllName;
                if (!m_enableAddressable)
                {
                    assetLocation = Utility.PathUtil.GetRegularPath(
                        Path.Combine("Assets", m_updateSettings.AssemblyTextAssetPath,
                            $"{aotDllName}{m_updateSettings.AssemblyTextAssetExtension}"));
                }
                DLogger.Log($"加载AOT程序集: [{assetLocation}]");
                m_loadMetadataAssetCnt++;
                m_resourceModule.LoadAssetAsync<TextAsset>(assetLocation, LoadMetadataAssetSuccess);
            }

            m_loadMetadataAssetWait = true;
        }

        private void LoadMetadataAssetSuccess(TextAsset textAsset)
        {
            m_loadMetadataAssetCnt--;

            if (textAsset == null)
            {
                DLogger.Log("LoadMetadataAssetSuccess: 加载元数据资源失败");
                return;
            }
            string assetName = textAsset.name;
            DLogger.Log($"LoadMetadataAssetSuccess: 加载元数据资源成功: [{assetName}]");

            try
            {
                byte[] bytes = textAsset.bytes;

#if ENABLE_HYBRIDCLR

                var mode = HomologousImageMode.SuperSet;
                var err = (LoadImageErrorCode)HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(bytes, mode);
                DLogger.Warning($"LoadMetadataAssetSuccess: [{assetName}] mode:{mode} err:{err}");

#endif
            }
            catch (Exception e)
            {
                m_failureMetadataAssetCnt++;
                DLogger.Fatal(e.Message);
                throw;
            }
            finally
            {
                m_loadMetadataAssemblyComplete = m_loadMetadataAssetWait && m_loadMetadataAssetCnt == 0;
            }
            m_resourceModule.UnloadAsset(textAsset);
        }

        public override void OnUpdate(float elapseSeconds, float realElapseSeconds)
        {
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

        private void AllAssemblyLoadComplete()
        {
            SwitchState<StartGameProcedure>();

            if (m_mainLogicAssembly == null)
            {
                DLogger.Fatal($"主业务逻辑DLL丢失 请检查设置里的宏定义 \'ENABLE_HYBRIDCLR\' 和是否存在文件=>{m_updateSettings.LogicMainDllName}.bytes");
                return;
            }

            var entryType = m_mainLogicAssembly.GetType("GameStart");
            if (entryType == null)
            {
                DLogger.Fatal("游戏主入口文件 'GameStart' 丢失");
                return;
            }
            var entryMethod = entryType.GetMethod("Entrance", BindingFlags.Static | BindingFlags.Public);
            if (entryMethod == null)
            {
                DLogger.Fatal("游戏主入口方法 'GameStart.Entrance' 丢失");
                return;
            }
            // await UniTask.Yield();
            object[] objects = new object[] { new object[] { m_hotfixAssemblyList } };
            entryMethod.Invoke(entryType, objects);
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
