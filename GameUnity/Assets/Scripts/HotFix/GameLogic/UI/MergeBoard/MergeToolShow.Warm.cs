using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DGame.SharedGameplay;
using GameProto;
using UnityEngine;

namespace GameLogic
{
    // 预热：开棋盘时分帧备好，第一次用道具的那一帧不再加载声音、克隆节点和准备着色器。
    public partial class MergeToolShow
    {
        // 整段缩到看不见：不能缩到 0，否则遮罩为空，风柱不会真的画，着色器仍留到第一次使用时才准备。
        private const float WARM_SCALE = 1e-4f;
        // 满盘的双风、磁力龙卷、双蝶和蝶加造型机各走一遍，每帧一步。
        private const int WARM_FRAMES = 30;

        // 要提前载入的音效；命中音和破空声各占连着的几个编号，与 PlayCues 的取法一致。
        private static readonly int[] s_sounds = new[]
            {
                SOUND_WIND, SOUND_TWIN_WIND, SOUND_CHARGE, SOUND_CHIME, SOUND_STORM_SPIN, SOUND_STORM_BLAST, SOUND_STORM_TICK
            }
            .Concat(Enumerable.Range(SOUND_HIT, MergeToolMagnetPlan.HIT_PITCHES))
            .Concat(Enumerable.Range(SOUND_SWISH, MergeToolMagnetPlan.SWISH_LENGTHS))
            .Concat(Enumerable.Range(SOUND_BUTTERFLY_START, SOUND_BUTTERFLY_COUNT)).ToArray();

        private readonly List<AudioClip> m_clips = new();
        private Vector3 m_stageScale;
        private bool m_warming;

        /// <summary>
        /// 分帧预热；途中真的开始播放时让位，剩下的不再做。声音留到关页才卸载。
        /// </summary>
        /// <param name="styler">造型机的棋子编号，占住全部格子当作卷入的棋子。</param>
        /// <param name="magnet">磁铁的棋子编号，没有登记时为 0，不走龙卷。</param>
        /// <param name="butterfly">蝴蝶发夹的棋子编号，没有登记时为 0，不走蝴蝶。</param>
        internal async UniTask Warm(int styler, int magnet, int butterfly, CancellationToken token)
        {
            var pieces = Enumerable.Range(0, m_columns * m_rows).Select(cell => new MergeToolPiece(cell, styler)).ToArray();
            m_wind = MergeToolWindPlan.Create(m_columns, new MergeToolArea(m_columns, m_rows, pieces.Length / 2, m_columns, m_rows),
                pieces.Length / 2, true, 1, pieces, pieces);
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
            if (m_warming && butterfly != 0)
            {
                // 双蝶补三件：三只蝴蝶、三句飘字；飘字的字形也在这里进字体图集。
                var events = new List<MergeEvent>
                {
                    new(MergeEventKind.ToolUsed, 0, 1, butterfly, (int)MergeToolEffect.TwinButterfly),
                    new(MergeEventKind.SecondToolUsed, 1, 1, butterfly, 0)
                };
                for (int row = 1; row <= 3; row++)
                    events.Add(new MergeEvent(MergeEventKind.ButterflyFilled, row * 2 * m_columns, row * 2 * m_columns, styler, 0));
                PrepareButterfly(MergeToolButterflyPlan.Of(m_columns, m_rows, events, _ => styler, _ => styler, TbMergeToolConfig.ShowSpeed),
                    butterfly);
                await Walk(m_butterfly.Seconds, DrawButterfly);
            }
            if (m_warming && butterfly != 0)
            {
                PrepareButterfly(WarmCyclone(styler, butterfly), butterfly);
                await Walk(m_butterfly.Seconds, DrawButterfly);
            }
            if (m_warming)
                Stop();

            foreach (int sound in s_sounds)
            {
                token.ThrowIfCancellationRequested();
                if (SoundConfigMgr.Instance.GetOrDefault(sound) is not { } config)
                    continue;
                var clip = await GameModule.ResourceModule.LoadAssetAsync<AudioClip>(config.Location, token);
                if (clip == null)
                    continue;
                // 已在资源池里的声音照样取到、不看取消：等待期间关了页，ReleaseClips 已经走过，这一条当场归还。
                if (IsDestroyed)
                {
                    GameModule.ResourceModule.UnloadAsset(clip);
                    return;
                }
                m_clips.Add(clip);
                // 都设为后台解码，不占主线程。
                clip.LoadAudioData();
            }
            // 播放的路径也走一遍：同一帧就停，听不到。
            SoundConfigMgr.Instance.Play(SOUND_BUTTERFLY_START, DGame.AudioType.UISound, false)?.Stop();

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
