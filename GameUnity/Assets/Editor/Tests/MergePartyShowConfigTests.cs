using System.IO;
using GameLogic;
using GameProto;
using Luban;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DGame.Tests
{
    /// <summary>
    /// #595 升级派对时长单例：单个字段的范围由导表校验，字段之间、与动效参数（<see cref="MergePartyShowSettings"/>）之间的约束在这里校验，
    /// 两边任何一处改坏了都会失败。
    /// </summary>
    public class MergePartyShowConfigTests
    {
        private static MergePartyShowSettings Settings => AssetDatabase.LoadAssetAtPath<MergePartyShowSettings>("Assets/BundleAssets/UI/MergePartyShowSettings.asset");

        [Test]
        public void MergePartyShowConfigProductionTimesFitTheShow()
        {
            string path = Path.Combine(Application.dataPath, "BundleAssets/Configs/Binary/tbmergepartyshowconfig.bytes");
            Assert.That(Problem(new TbMergePartyShowConfig(new ByteBuf(File.ReadAllBytes(path))).Data, Settings), Is.Null);
        }

        // 动效参数用类型里的初值；第一组合法，其余各改坏一个字段。
        [TestCase(0f, 4f, 1.2f, 1.5f, 0.6f, null)]
        [TestCase(-0.1f, 4f, 1.2f, 1.5f, 0.6f, "StartDelaySeconds")]
        [TestCase(0f, 4f, 1.2f, 0f, 0.6f, "WaveSeconds")]
        [TestCase(0f, 4f, 1.1f, 1.5f, 0.6f, "WaveStartSeconds")]
        [TestCase(0f, 4f, 1.2f, 1.5f, 0.64f, "SwapDelaySeconds")]
        [TestCase(0f, 4f, 1.2f, 1.5f, -0.1f, "SwapDelaySeconds")]
        [TestCase(0f, 3.6f, 1.2f, 1.5f, 0.6f, "TotalSeconds")]
        public void MergePartyShowConfigRejectsTimesThatBreakTheShow(float startDelay, float total, float waveStart, float wave, float swapDelay,
            string field)
        {
            var settings = ScriptableObject.CreateInstance<MergePartyShowSettings>();
            try
            {
                var config = new MergePartyShowConfig
                {
                    StartDelaySeconds = startDelay, TotalSeconds = total, WaveStartSeconds = waveStart, WaveSeconds = wave,
                    SwapDelaySeconds = swapDelay
                };
                Assert.That(Problem(config, settings), field == null ? Is.Null : Does.StartWith(field));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        /// <summary>第一处不合法的字段和原因，都合法时为空。</summary>
        private static string Problem(MergePartyShowConfig config, MergePartyShowSettings settings)
        {
            if (config.StartDelaySeconds < 0)
                return "StartDelaySeconds 不能为负";
            if (config.WaveSeconds <= 0)
                return "WaveSeconds 要大于 0";
            if (config.WaveStartSeconds < settings.BankLead)
                return $"WaveStartSeconds 不能小于 {settings.BankLead}：横幅在声波出发前这么久开始移到订单区，光束随后从话筒落下";
            if (config.SwapDelaySeconds < 0 || config.SwapDelaySeconds >= settings.SettleSeconds)
                return $"SwapDelaySeconds 要在 0 到 {settings.SettleSeconds} 之间：棋子落回格子前要换好图";
            float last = config.WaveStartSeconds + config.WaveSeconds + settings.ResponseSeconds;
            if (config.TotalSeconds < last)
                return $"TotalSeconds 不能小于 {last}：声波走到最远一件后，它的效果要播完";
            return null;
        }
    }
}
