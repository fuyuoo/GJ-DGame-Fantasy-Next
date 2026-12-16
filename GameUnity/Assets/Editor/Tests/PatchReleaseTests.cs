using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using YooAsset.Editor;

namespace DGame.Tests
{
    /// <summary>
    /// 补丁发布（#295）在 Editor 侧的两条约束：DLL 只按加载清单收集；构建复制不得清空补丁发布目录。
    /// </summary>
    public class PatchReleaseTests
    {
        [Test]
        public void DllCollectorCollectsOnlyLoadedAssemblies()
        {
            var settings = Settings.UpdateSettings;
            var package = AssetBundleCollectorSettingData.Setting.Packages.Single(p => p.PackageName == settings.PackageName);
            var group = package.Groups.Single(g => g.GroupName == "DLL");
            var command = new CollectCommand(package.PackageName, new NormalIgnoreRule()) { EnableAddressable = package.EnableAddressable };

            var collected = group.GetAllCollectAssets(command).Select(asset => Path.GetFileName(asset.AssetInfo.AssetPath))
                .OrderBy(name => name, StringComparer.Ordinal).ToList();
            var expected = settings.HotUpdateAssemblies.Concat(settings.AOTMetaAssemblies)
                .Select(entry => entry + settings.AssemblyTextAssetExtension).OrderBy(name => name, StringComparer.Ordinal).ToList();

            Assert.That(collected, Is.EqualTo(expected), "DLL 收集组应只收 UpdateSettings 的热更与 AOT 清单（FilterRule CollectLoadedAssemblies）");
            Assert.That(collected, Has.None.StartsWith("Assembly-CSharp.").And.None.StartsWith("YooAsset."));
        }

        [Test]
        public void BuildAddressInsideOrAroundPatchStoreIsRefused()
        {
            string root = Path.Combine(Path.GetTempPath(), "dgame-patch-store-test-" + Guid.NewGuid().ToString("N"));
            string store = Path.Combine(root, "store");
            try
            {
                Directory.CreateDirectory(Path.Combine(store, "Demo", "Android"));
                Assert.That(ReleaseTools.IsPatchStore(store), Is.False, "没有标记的目录不算发布目录");

                File.WriteAllText(Path.Combine(store, ReleaseTools.PATCH_STORE_MARKER), "");
                Assert.That(ReleaseTools.IsPatchStore(store), Is.True, "发布目录本身");
                Assert.That(ReleaseTools.IsPatchStore(Path.Combine(store, "Demo", "Android")), Is.True, "发布目录里面");
                Assert.That(ReleaseTools.IsPatchStore(root), Is.True, "包含发布目录");
                Assert.That(ReleaseTools.IsPatchStore(Path.Combine(root, "other")), Is.False, "旁边的目录不受影响");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }
    }
}
