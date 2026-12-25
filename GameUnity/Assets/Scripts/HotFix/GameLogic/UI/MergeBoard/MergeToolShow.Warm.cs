using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace GameLogic
{
    // 预热：开棋盘时分帧备好，第一次用道具的那一帧不再加载声音、克隆节点和准备着色器。
    public partial class MergeToolShow
    {
        // 整段缩到看不见：不能缩到 0，否则遮罩为空，风柱不会真的画，着色器仍留到第一次使用时才准备。
        private const float WARM_SCALE = 1e-4f;
        // 把一段满盘的双风走一遍，每帧一步。
        private const int WARM_FRAMES = 30;

        private readonly List<AudioClip> m_clips = new();
        private Vector3 m_stageScale;
        private bool m_warming;

        /// <summary>
        /// 分帧预热；途中真的开始播放时让位，剩下的不再做。声音留到关页才卸载。
        /// </summary>
        /// <param name="tool">造型机的棋子编号，占住全部格子当作卷入的棋子。</param>
        internal async UniTask Warm(int tool, int rows, CancellationToken token)
        {
            var pieces = Enumerable.Range(0, m_columns * rows).Select(cell => new MergeToolPiece(cell, tool)).ToArray();
            m_wind = MergeToolWindPlan.Create(m_columns, rows, pieces.Length / 2, true, m_columns, rows, 1, pieces, pieces);
            m_windTool = tool;
            m_windTime = -1;
            m_windReturning = m_windCalm = null;
            m_warming = true;
            m_rectToolStage.localScale = m_stageScale * WARM_SCALE;
            gameObject.SetActive(true);
            for (int i = 0; i <= WARM_FRAMES && m_warming; i++)
            {
                DrawWind(m_wind.Seconds * i / WARM_FRAMES);
                await UniTask.Yield(token);
            }
            if (m_warming)
                Stop();

            foreach (int sound in new[] { SOUND_WIND, SOUND_TWIN_WIND })
            {
                var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(SoundConfigMgr.Instance.GetOrDefault(sound).Location, token);
                if (clip == null)
                    continue;
                m_clips.Add(clip);
                // 这两段设为后台解码，不占主线程。
                clip.LoadAudioData();
            }
        }

        private void ReleaseClips()
        {
            foreach (var clip in m_clips)
                GameModule.ResourceModule.UnloadAsset(clip);
            m_clips.Clear();
        }
    }
}
