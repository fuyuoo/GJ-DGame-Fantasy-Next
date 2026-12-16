using Fantasy;
using GameLogic;
using NUnit.Framework;

namespace DGame.Tests
{
    /// <summary>
    /// 版本协商的客户端判定（#291、#293）：整版补丁包遇到目标发布号为空或代次不是正整数时按目标未知暂停新开局，
    /// 不把缺省读成放行；目标完整时照常继续。编辑器资源模式没有发布身份，不要求发布号与代次。
    /// 真实服务器未绑定与已绑定两种目标由 MergeAuthority（Run-Isolated.ps1）核对。
    /// </summary>
    public class MergeVersionCheckTests
    {
        private const string Play = "merge-test-play";

        private static CSMergeVersionTarget Target(string release, long generation) => new CSMergeVersionTarget
        {
            PlayVersion = Play,
            ReleaseId = release,
            MinHostVersion = string.Empty,
            Generation = generation,
            Action = MergeVersionAction.Continue,
        };

        [TestCase("", 3, TestName = "空发布号")]
        [TestCase(null, 3, TestName = "缺发布号")]
        [TestCase("release-b", 0, TestName = "代次0")]
        [TestCase("release-b", -1, TestName = "代次为负")]
        public void PatchedHostPausesWhenTheTargetReleaseIsIncomplete(string release, long generation)
        {
            Assert.That(MergeVersionCheck.Read(Play, Target(release, generation), requireRelease: true),
                Is.EqualTo(EMergeVersionVerdict.Unknown));
        }

        [Test]
        public void PatchedHostContinuesOnACompleteTarget()
        {
            Assert.That(MergeVersionCheck.Read(Play, Target("release-b", 3), requireRelease: true),
                Is.EqualTo(EMergeVersionVerdict.Continue));
        }

        [Test]
        public void EditorClientDoesNotRequireARelease()
        {
            Assert.That(MergeVersionCheck.Read(Play, Target("", 0), requireRelease: false),
                Is.EqualTo(EMergeVersionVerdict.Continue));
        }
    }
}
