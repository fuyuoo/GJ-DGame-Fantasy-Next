using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using static GameLogic.MergeToolWindPlan;
using AudioType = DGame.AudioType;

namespace GameLogic
{
    // 爱心磁铁：单磁铁、双磁铁的起手、逐轮吸合和收尾。画法照策划版 magnet-motion.js 的 renderRun，磁力龙卷由 #586 接上。
    public partial class MergeToolShow
    {
        private const int SOUND_CHARGE = 1100302;
        private const int SOUND_HIT = 1100303;
        private const int SOUND_CHIME = 1100310;
        private const int SOUND_SWISH = 1100311;
        private const int TEXT_COMBO = 51000800;

        // 连击数飘起的时长，每次命中重来。
        private const float COMBO_SECONDS = 0.7f;

        private static readonly Color32 s_shade = new(36, 7, 71, 255);
        private static readonly Color32 s_auraRing = new(255, 153, 51, 255);
        private static readonly Color32 s_auraInner = new(255, 244, 170, 255);
        private static readonly Color32 s_auraSweep = new(255, 252, 255, 255);
        private static readonly Color32 s_auraSpark = new(255, 246, 116, 255);
        private static readonly Color32 s_finishRay = new(255, 241, 164, 255);
        private static readonly Color32 s_finishStar = new(255, 255, 224, 255);
        private static readonly Color32[] s_pairColors = { s_pink, s_blue, s_purple, s_gold };

        private MergeToolMagnetPlan m_magnet;
        private int m_dragged;
        private int m_dropped;
        private int m_nextCue;
        private float m_magnetTime;
        private int m_combo;

        /// <summary>
        /// 播完单磁铁或双磁铁。<paramref name="show"/> 收到要改的格子和棋子（0 为清空）：每轮开始时这一轮的各对离开棋盘，
        /// 下一轮开始或收尾时放回合成结果；道具所在的格子由调用方在起播前清空。
        /// </summary>
        /// <param name="dragged">被拖的道具棋子编号。</param>
        /// <param name="dropped">落点上的棋子编号。</param>
        internal UniTask PlayMagnet(MergeToolMagnetPlan plan, int dragged, int dropped, Action<int, int> show, CancellationToken token)
        {
            Stop();
            m_magnet = plan;
            m_dragged = dragged;
            m_dropped = dropped;
            m_nextCue = 0;
            m_magnetTime = -1;
            m_combo = 0;
            for (int i = 0; i < plan.Rounds.Count; i++)
            {
                if (i > 0)
                    AddResults(plan.Rounds[i - 1], plan.Rounds[i].Begin);
                var round = plan.Rounds[i];
                for (int j = round.First; j < round.First + round.Count; j++)
                {
                    m_steps.Add(new Step(round.Begin, plan.Moves[j].Pair.Source, 0));
                    m_steps.Add(new Step(round.Begin, plan.Moves[j].Pair.Target, 0));
                }
            }
            AddResults(plan.Rounds[^1], plan.Finish);
            return Run(plan.Seconds, DrawMagnet, show, token);

            void AddResults(MergeToolMagnetPlan.Round round, float time)
            {
                for (int j = round.First; j < round.First + round.Count; j++)
                    m_steps.Add(new Step(time, plan.Moves[j].Pair.Target, plan.Moves[j].Pair.Result));
            }
        }

        private void DrawMagnet(float t)
        {
            var plan = m_magnet;
            AdvanceSteps(t);
            PlayCues(t);
            BeginFrame();

            float shake = 0, lastHit = -1;
            int hits = 0;
            foreach (var move in plan.Moves)
            {
                if (t < move.End)
                    continue;
                hits++;
                lastHit = Mathf.Max(lastHit, move.End);
                shake = Mathf.Max(shake, 0.072f * Mathf.Exp((move.End - t) * 22));
                if (m_magnetTime < move.End)
                {
                    var center = Center(move.Pair.Target);
                    m_sparks.Burst(center.x, center.y, PairColor(move), false, move.Pair.Source);
                }
            }
            if (plan.Dual && t >= MergeToolMagnetPlan.CLASH_SECONDS)
            {
                shake = Mathf.Max(shake, 0.15f * Mathf.Exp((MergeToolMagnetPlan.CLASH_SECONDS - t) * 17));
                if (m_magnetTime < MergeToolMagnetPlan.CLASH_SECONDS)
                    m_sparks.Burst(Hub.x, Hub.y, s_gold, true, 0);
            }
            m_rectToolStage.anchoredPosition = m_stageHome +
                new Vector2(Mathf.Sin(t * 113), -Mathf.Cos(t * 86)) * (shake * CELL * m_rectToolStage.localScale.x);

            float shade = t < plan.Rounds[0].Begin
                ? 0.42f * Out(Step(0, 0.24f, t))
                : 0.32f * (1 - Step(plan.Rounds[^1].End, plan.Rounds[^1].End + 0.14f, t));
            m_under.Panel(0, 0, 7 * CELL, 9 * CELL, 0.24f * CELL, s_shade, shade);
            if (t < plan.Rounds[0].Begin)
            {
                if (plan.Dual)
                    DrawTwinIntro(t);
                else
                    DrawSingleIntro(t);
            }
            else if (t < plan.Finish)
            {
                DrawRound(t);
            }
            if (t >= plan.Finish)
                DrawFinish(t - plan.Finish);
            DrawCombo(hits, t - lastHit + 0.08f);
            // 收尾的光和棋子盖过连击数。
            var combo = m_textToolCombo.transform;
            if (m_magnetTime < 0)
                combo.SetAsLastSibling();
            if (m_magnetTime < plan.Finish && t >= plan.Finish)
                combo.SetSiblingIndex(m_rectToolGlow.GetSiblingIndex());
            m_magnetTime = t;
            EndFrame();
        }

        private void PlayCues(float t)
        {
            while (m_nextCue < m_magnet.Cues.Count && m_magnet.Cues[m_nextCue].Time <= t)
            {
                var cue = m_magnet.Cues[m_nextCue++];
                int id = cue.Sound switch
                {
                    MergeToolSound.Charge => SOUND_CHARGE,
                    MergeToolSound.Hit => SOUND_HIT + cue.Index,
                    MergeToolSound.Swish => SOUND_SWISH + cue.Index,
                    _ => SOUND_CHIME
                };
                var agent = SoundConfigMgr.Instance.Play(id, AudioType.UISound, false);
                if (agent != null && cue.Volume < 1)
                    agent.Volume *= cue.Volume;
            }
        }

        // 两件道具相撞的位置：落点往里收，光圈不出棋盘。
        private Vector2 Hub
        {
            get
            {
                var center = Center(m_magnet.Target) / CELL;
                return new Vector2(Mathf.Clamp(center.x, 1.66f, 5.34f), Mathf.Clamp(center.y, 1.5f, 7.5f)) * CELL;
            }
        }

        // 磁铁从落点弹起，与同款之间拉出电弧。
        private void DrawSingleIntro(float t)
        {
            var target = Center(m_magnet.Target);
            float k = Step(0, m_magnet.Intro, t);
            int seed = Mathf.FloorToInt(t * 26);
            var round = m_magnet.Rounds[0];
            for (int i = round.First; i < round.First + round.Count; i++)
            {
                var pair = m_magnet.Moves[i].Pair;
                Charge(pair.Source);
                Charge(pair.Target);
            }
            float x = target.x + (0.52f - target.x / CELL / 7) * k * CELL, y = target.y + (target.y < CELL ? 1 : -1) * 0.94f * Out(k) * CELL;
            m_glow.Rays(x, y, 1.46f * CELL, 12, t, s_auraInner, 0.32f * k);
            float fade = Step(0.72f, 1, k);
            DrawAura(-1, m_dragged, x, y, (1 + 0.38f * k) * (1 - fade * fade * (3 - 2 * fade)), -0.31f * k + 0.07f * Mathf.Sin(k * 49), t);

            void Charge(int cell)
            {
                var center = Center(cell);
                m_glow.Glow(center.x, center.y, 0.82f * CELL, s_gold, 1);
                m_glow.Ring(center.x, center.y, 0.47f * CELL, 0.04f * CELL, s_auraInner, 1);
                if (cell != m_magnet.Target)
                    DrawArc(target, center, s_pink, seed + cell, Step(0, 0.13f, t) * 0.9f);
                m_pieces.Draw(cell, m_dropped, center.x, center.y, 1 + 0.1f * k, 0.075f * k * Mathf.Sin(65 * t + cell));
            }
        }

        // 两件道具绕开、相吸、撞在一起。
        private void DrawTwinIntro(float t)
        {
            var hub = Hub;
            float k = Step(0, MergeToolMagnetPlan.CLASH_SECONDS, t);
            if (k < 1)
            {
                var center = Vector2.Lerp(Center(m_magnet.Target), hub, Out(k));
                float gap = 1.23f * Mathf.Sin(k * Mathf.PI) * CELL, angle = 1.1f * k * k;
                var offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * gap;
                DrawArc(center - offset, center + offset, s_pink, Mathf.FloorToInt(t * 26), 1);
                DrawAura(-1, m_dragged, center.x - offset.x, center.y - offset.y, 1 + 0.35f * k, -k * 0.65f, t);
                DrawAura(-2, m_dropped, center.x + offset.x, center.y + offset.y, 1 + 0.35f * k, k * 0.62f, t);
                return;
            }
            float f = Step(0, 0.4f, t - MergeToolMagnetPlan.CLASH_SECONDS), cube = f * f * f;
            m_glow.Ring(hub.x, hub.y, 5 * Out(f) * CELL, 0.14f * (1 - f) * CELL, s_pink, 1 - f);
            m_glow.Rays(hub.x, hub.y, 3.7f * CELL, 16, t * 1.2f, s_pink, 0.48f * (1 - f));
            m_glow.Glow(hub.x, hub.y, 2.5f * CELL, s_white, 1 - f);
            // 撞击的迸发在磁铁下面。
            DrawAura(-1, m_dragged, hub.x, hub.y, 1.64f * (1 - cube), Mathf.Sin(f * 3) * -0.52f, t, m_finish);
        }

        // 道具发光的样子：光晕、双环、转动的高光和四颗绕行的星。<paramref name="layer"/> 是道具画在哪层，默认飞行层。
        private void DrawAura(int key, int tool, float x, float y, float size, float angle, float t, MergeToolPieceLayer layer = null)
        {
            if (size <= 0)
                return;
            float unit = size * CELL;
            m_glow.Glow(x, y, 0.93f * unit, s_gold, 0.95f);
            m_glow.Ring(x, y, 0.532f * unit, 0.067f * unit, s_auraRing, 1);
            m_glow.Ring(x, y, 0.516f * unit, 0.046f * unit, s_auraInner, 1);
            for (int i = 0; i < 3; i++)
                m_glow.Ring(x, y, 0.568f * unit, 0.045f * unit, s_auraSweep, 0.86f, angle + t * 2 + i * TAU / 3, 0.67f);
            (layer ?? m_movers).Draw(key, tool, x, y, size * (0.985f + 0.04f * Mathf.Sin(5 * t)) * TOOL_ART, angle - 0.08f + 0.05f * Mathf.Sin(t * 4));
            for (int i = 0; i < 4; i++)
            {
                float turn = angle + i * 1.56f + t * 0.93f;
                float sx = x + Mathf.Cos(turn) * 0.545f * unit, sy = y + Mathf.Sin(turn) * 0.545f * unit;
                m_top.Glow(sx, sy, 0.16f * unit, s_auraSpark, 1);
                m_top.Star(sx, sy, (0.09f + 0.04f * Mathf.Sin(t * 7 + i)) * unit, s_white, 1, angle);
            }
        }

        private Color32 PairColor(MergeToolMagnetPlan.Move move) => m_magnet.Dual
            ? s_pairColors[move.Pair.Target % s_pairColors.Length]
            : move.Round % 2 == 1 ? s_purple : s_pink;

        private void DrawRound(float t)
        {
            int current = 0;
            while (current + 1 < m_magnet.Rounds.Count && m_magnet.Rounds[current + 1].Begin <= t)
                current++;
            var round = m_magnet.Rounds[current];
            for (int i = round.First; i < round.First + round.Count; i++)
            {
                var move = m_magnet.Moves[i];
                if (t < move.End)
                    DrawPull(move, i, t);
                else
                    DrawMerged(move, i, t - move.End);
            }
        }

        // 先往后一缩再沿弧线飞向目标，电弧牵着，身后带拖尾。
        private void DrawPull(MergeToolMagnetPlan.Move move, int key, float t)
        {
            Vector2 a = Center(move.Pair.Source), b = Center(move.Pair.Target), way = b - a;
            float distance = Mathf.Max(CELL, way.magnitude), k = Step(move.Begin, move.End, t);
            var side = new Vector2(-way.y, way.x) / distance;
            float back = 0.14f * CELL * Mathf.Sin(Mathf.PI * Step(0, 0.38f, k)) / distance;
            float bend = (move.Pair.Source % 2 == 1 ? 1 : -1) * Mathf.Min(0.56f * CELL, 0.16f * distance);
            Vector2 Point(float h) => a + way * (h - back) + side * (bend * Mathf.Sin(h * Mathf.PI));
            float f = Mathf.Pow(Step(0.23f, 1, k), 2.24f);
            var at = Point(f);
            if (k > 0)
            {
                var color = PairColor(move);
                DrawArc(at, b, color, Mathf.FloorToInt(t * 31) + move.Pair.Source, 0.9f * (1 - f));
                m_glow.Glow(b.x, b.y, 0.72f * CELL, color, 0.83f);
                m_glow.Glow(at.x, at.y, 0.69f * CELL, color, 0.88f);
                // 拖尾一头粗一头细，越靠近棋子越亮。
                m_glow.Lift();
                m_glow.LineTo(at.x, at.y, 0.27f * CELL, color, 0.72f);
                for (int i = 1; i <= 6; i++)
                {
                    var past = Point(Mathf.Max(0, f - i * 0.057f));
                    m_glow.LineTo(past.x, past.y, (6.5f - i) * 0.042f * CELL, color, 0.72f * (1 - i / 7f));
                }
            }
            m_pieces.Draw(key, move.Pair.Piece, b.x, b.y, 0.99f + 0.09f * Mathf.Sin(k * 4), Mathf.Sin(k * 24) * 0.05f);
            m_movers.Draw(key, move.Pair.Piece, at.x, at.y, 1 + 0.17f * Mathf.Sin(k * 4), 0.21f * Mathf.Sin(k * 5) * (way.x > 0 ? 1 : -1));
        }

        // 压扁、弹大再落稳。
        private void DrawMerged(MergeToolMagnetPlan.Move move, int key, float age)
        {
            var center = Center(move.Pair.Target);
            float u = Step(0.035f, 0.29f, age);
            float size = age < 0.035f ? 0.8f : 1 + 0.43f * Mathf.Sin(u * Mathf.PI * 1.38f) * Mathf.Exp(-1.74f * u);
            m_glow.Glow(center.x, center.y, 1.03f * CELL, PairColor(move), 1 - u);
            m_movers.Draw(key, move.Pair.Result, center.x, center.y, size, 0.12f * Mathf.Sin(u * TAU) * (1 - u), 1,
                1 - 0.33f * (1 - Step(0.02f, 0.106f, age)));
        }

        // 最后一件再亮一次，全盘星光闪过。
        private void DrawFinish(float age)
        {
            float k = Step(0, MergeToolMagnetPlan.FINISH_SECONDS, age);
            var middle = new Vector2(3.5f, 4.5f) * CELL;
            for (int i = 0; i < 18; i++)
            {
                float angle = i * 2.396f, reach = (1.5f + i * 0.112f) * CELL;
                m_top.Star(middle.x + Mathf.Cos(angle) * reach, middle.y + Mathf.Sin(angle) * reach * 1.28f,
                    (0.065f + 0.08f * Mathf.Sin(age * 5)) * Mathf.Sin(k * Mathf.PI) * CELL, i % 3 == 0 ? s_gold : s_finishStar, 0.92f, i + age * 2);
            }
            var last = m_magnet.Moves[m_magnet.Rounds[^1].First].Pair;
            var center = Center(last.Target);
            m_glow.Glow(center.x, center.y, 1.66f * CELL, s_gold, 0.76f * (1 - k));
            m_glow.Rays(center.x, center.y, 1.8f * CELL, 12, k * 0.72f, s_finishRay, 0.52f * (1 - k));
            m_glow.Ring(center.x, center.y, (0.54f + 0.42f * Out(k)) * CELL, 0.044f * CELL, s_gold, 1 - k, k * 4, 5.86f);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * TAU / 8 + k * 0.7f, reach = (0.48f + 0.63f * Out(k)) * CELL;
                m_glow.Star(center.x + Mathf.Cos(angle) * reach, center.y + Mathf.Sin(angle) * reach, 0.146f * (1 - k) * CELL,
                    i % 2 == 0 ? s_gold : s_white, 1 - k);
            }
            m_finish.Draw(0, last.Result, center.x, center.y, 1 + 0.29f * Mathf.Sin(Mathf.PI * Out(k)), 0.06f * Mathf.Sin(k * TAU));
        }

        // 抖动的电弧：外圈柔光一条、白芯一条。
        private void DrawArc(Vector2 from, Vector2 to, Color32 color, float seed, float alpha)
        {
            if (alpha <= 0)
                return;
            int steps = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(from, to) / CELL * 6));
            Stroke(0.156f, color, MergeToolSprite.Arc);
            Stroke(0.034f, s_white, MergeToolSprite.Line);

            void Stroke(float width, Color32 tint, MergeToolSprite profile)
            {
                m_glow.Lift();
                m_glow.LineTo(from.x, from.y, width * CELL, tint, alpha, profile);
                for (int i = 1; i < steps; i++)
                {
                    var point = Vector2.Lerp(from, to, i / (float)steps);
                    m_glow.LineTo(point.x + 0.072f * CELL * Mathf.Sin(17 * i + seed), point.y + 0.085f * CELL * Mathf.Cos(31.7f * i - seed),
                        width * CELL, tint, alpha, profile);
                }
                m_glow.LineTo(to.x, to.y, width * CELL, tint, alpha, profile);
            }
        }

        private void DrawCombo(int hits, float age)
        {
            bool shown = hits > 0 && age <= COMBO_SECONDS;
            if (m_textToolCombo.gameObject.activeSelf != shown)
                m_textToolCombo.gameObject.SetActive(shown);
            if (!shown)
                return;
            if (m_combo != hits)
            {
                m_combo = hits;
                m_textToolCombo.text = G.R(TEXT_COMBO, hits);
            }
            var target = Center(m_magnet.Target) / CELL;
            var place = m_magnet.Dual ? new Vector2(3.5f, 4.98f)
                : new Vector2(Mathf.Clamp(target.x, 1.3f, 5.7f), target.y < 1.6f ? target.y + 1.72f : target.y - 0.14f);
            float u = age / COMBO_SECONDS;
            var rect = m_textToolCombo.rectTransform;
            rect.anchoredPosition = new Vector2(place.x, -(place.y - 0.49f - u * 0.52f)) * CELL;
            // 模板字号按双磁铁的大小。
            rect.localScale = Vector3.one * ((m_magnet.Dual ? 1 : 0.48f / 0.61f) * Mathf.Min(1, u * 12) *
                                             (1 + 0.19f * Mathf.Sin(Mathf.Min(1, u * 3) * Mathf.PI)));
            // 描边是叠了好几层的字，按立方淡出才不会最后剩一团底色。
            m_textToolCombo.canvasRenderer.SetAlpha(Mathf.Pow(1 - Step(0.57f, 1, u), 3));
        }
    }
}
