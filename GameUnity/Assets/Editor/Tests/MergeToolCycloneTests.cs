using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using YooAsset.Editor;

namespace DGame.Tests
{
    /// <summary>道具风柱的着色器和网格随界面 Prefab 进热更资源包，Android 上能编译（#585）。不切平台、不打包。</summary>
    public class MergeToolCycloneTests
    {
        private const string PREFAB = "Assets/BundleAssets/UI/MergeToolShow.prefab";
        private const string SHADER = "Assets/AssetArt/Effects/Shaders/MergeToolCyclone.shader";

        /// <summary>Prefab 在收集范围内，着色器、两张网格、两份材质和图集都是它的依赖，会一起打包。</summary>
        [Test]
        public void ToolShowBringsTheCycloneIntoTheBundle()
        {
            Assert.That(AssetBundleCollectorSettingData.Setting.Packages.SelectMany(BundleAssetTests.CollectedPaths), Does.Contain(PREFAB));
            Assert.That(new[]
            {
                SHADER,
                "Assets/AssetArt/Effects/Meshes/MergeToolCycloneBack.asset",
                "Assets/AssetArt/Effects/Meshes/MergeToolCycloneFront.asset",
                "Assets/AssetArt/Effects/Materials/MergeToolCyclone.mat",
                "Assets/AssetArt/Effects/Materials/MergeToolSpark.mat",
                "Assets/AssetArt/Effects/Textures/MergeToolFx.png"
            }, Is.SubsetOf(AssetDatabase.GetDependencies(PREFAB, true)));
        }

        /// <summary>
        /// 带与不带矩形裁剪的两个变体，在 Vulkan 与 GLES3 上都能编译。这两种平台的顶点、片元编进同一份程序，由顶点阶段返回，单独取片元是空的。
        /// </summary>
        [Test]
        public void CycloneShaderCompilesForAndroid([Values(ShaderCompilerPlatform.Vulkan, ShaderCompilerPlatform.GLES3x)] ShaderCompilerPlatform platform,
            [Values("", "UNITY_UI_CLIP_RECT")] string keyword)
        {
            var pass = ShaderUtil.GetShaderData(AssetDatabase.LoadAssetAtPath<Shader>(SHADER)).GetSubshader(0).GetPass(0);
            var keywords = keyword == "" ? new string[0] : new[] { keyword };
            var result = pass.CompileVariant(ShaderType.Vertex, keywords, platform, BuildTarget.Android);
            Assert.That(result.Messages.Where(message => message.severity == ShaderCompilerMessageSeverity.Error).Select(message => message.message),
                Is.Empty);
            Assert.That(result.Success, Is.True);
            Assert.That(result.ShaderData, Is.Not.Empty, "编译出了代码");
        }
    }
}
