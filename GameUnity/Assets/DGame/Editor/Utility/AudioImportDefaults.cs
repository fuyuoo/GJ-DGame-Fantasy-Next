using UnityEditor;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// 第一次导入的音频自动设成统一的压缩格式和质量；已有 .meta 的不动。
    /// 导入前不知道时长，该不该流式由 BundleAssetTests 检查。约定见 .agents/skills/dgame-dev/references/asset-import.md。
    /// </summary>
    public class AudioImportDefaults : AssetPostprocessor
    {
        public const string AUDIO_FOLDER = "Assets/BundleAssets/Audios";
        public const AudioCompressionFormat COMPRESSION_FORMAT = AudioCompressionFormat.Vorbis;

        /// <summary>全部音频的压缩质量，用户试听三档后定（#765）。</summary>
        public const float QUALITY = 0.7f;

        private void OnPreprocessAudio()
        {
            if (!assetImporter.importSettingsMissing || !assetPath.StartsWith(AUDIO_FOLDER + "/")) return;
            var importer = (AudioImporter)assetImporter;
            var settings = importer.defaultSampleSettings;
            settings.compressionFormat = COMPRESSION_FORMAT;
            settings.quality = QUALITY;
            importer.defaultSampleSettings = settings;
        }
    }
}
