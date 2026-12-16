using System;
using System.IO;
using System.Linq;
using YooAsset.Editor;

namespace DGame
{
    /// <summary>
    /// DLL 收集组只收运行时实际加载的 bytes：UpdateSettings 的热更清单与 AOT 补充元数据清单。
    /// 目录里不在清单的旧 bytes（Assembly-CSharp、YooAsset）留在原处，不打进 AB，补丁清单也按同一份清单核对。
    /// </summary>
    [YooAsset.Editor.DisplayName("收集加载清单里的程序集")]
    public class CollectLoadedAssemblies : IFilterRule
    {
        public string FindAssetType => EAssetSearchType.All.ToString();

        public bool IsCollectAsset(FilterRuleData data)
        {
            UpdateSettings settings = Settings.UpdateSettings;
            if (!data.AssetPath.EndsWith(settings.AssemblyTextAssetExtension, StringComparison.Ordinal))
            {
                return false;
            }

            string entry = Path.GetFileNameWithoutExtension(data.AssetPath);
            return settings.HotUpdateAssemblies.Concat(settings.AOTMetaAssemblies).Contains(entry);
        }
    }
}
