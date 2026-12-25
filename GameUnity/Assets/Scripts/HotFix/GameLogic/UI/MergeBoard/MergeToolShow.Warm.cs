using System;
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
        // 满盘的双风和磁力龙卷各走一遍，每帧一步。
        private const int WARM_FRAMES = 30;

        private readonly List<AudioClip> m_clips = new();
        private Vector3 m_stageScale;
        private bool m_warming;

        /// <summary>
        /// 分帧预热；途中真的开始播放时让位，剩下的不再做。声音留到关页才卸载。
        /// </summary>
        /// <param name="styler">造型机的棋子编号，占住全部格子当作卷入的棋子。</param>
        /// <param name="magnet">磁铁的棋子编号，没有登记时为 0，不走龙卷。</param>
        internal async UniTask Warm(int styler, int magnet, int rows, CancellationToken token)
        {
            var pieces = Enumerable.Range(0, m_columns * rows).Select(cell => new MergeToolPiece(cell, styler)).ToArray();
            m_wind = MergeToolWindPlan.Create(m_columns, rows, pieces.Length / 2, true, m_columns, rows, 1, pieces, pieces);
            m_windTool = styler;
            m_windTime = -1;
            m_windReturning = m_windCalm = null;
            m_warming = true;
            m_rectToolStage.localScale = m_stageScale * WARM_SCALE;
            gameObject.SetActive(true);
            await Walk(m_wind.Seconds, DrawWind);
            if (m_warming && magnet != 0)
            {
                // 每两格一对吸合一轮，再满盘卷入、飞回。
                var pairs = Enumerable.Range(0, pieces.Length / 2).Select(i => new MergeToolPair(i * 2, i * 2 + 1, styler, styler)).ToArray();
                PrepareMagnet(MergeToolMagnetPlan.Create(pieces.Length / 2, true, new[] { pairs }, new MergeToolSweep(pieces, pieces, pieces.Length)),
                    magnet, magnet, styler);
                await Walk(m_magnet.Seconds, DrawMagnet);
            }
            if (m_warming)
                Stop();

            // 道具的音效编号是连着的一段。
            for (int sound = SOUND_WIND; sound <= SOUND_STORM_TICK; sound++)
            {
                var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(SoundConfigMgr.Instance.GetOrDefault(sound).Location, token);
                if (clip == null)
                    continue;
                m_clips.Add(clip);
                // 都设为后台解码，不占主线程。
                clip.LoadAudioData();
            }

            async UniTask Walk(float seconds, Action<float> draw)
            {
                for (int i = 0; i <= WARM_FRAMES && m_warming; i++)
                {
                    draw(seconds * i / WARM_FRAMES);
                    await UniTask.Yield(token);
                }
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
