using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using static GameLogic.MergeToolWindPlan;
using AudioType = DGame.AudioType;

namespace GameLogic
{
    // 爱心磁铁：起手、逐轮吸合和收尾。画法照策划版 magnet-motion.js 的 renderRun；磁力龙卷吸合之后的一段在 MergeToolShow.Storm.cs。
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
        private static readonly Color32 s_comboLine = new(255, 139, 25, 255);
        private static readonly Color32 s_finishRay = new(255, 241, 164, 255);
        private static readonly Color32 s_finishStar = new(255, 255, 224, 255);
        private static readonly Color32[] s_pairColors = { s_pink, s_blue, s_purple, s_gold };

        private MergeToolMagnetPlan m_magnet;
        private int m_magnetTool;
        private int m_dragged;
        private int m_dropped;
        private int m_nextCue;
        private float m_magnetTime;
        // 已命中的次数，和连击数文字现在写的次数。
        private int m_hits;
        private int m_combo;
        private Action<int> m_magnetHit;
        private Action m_stormBegan;
        private Action m_stormBlasted;

        /// <summary>
        /// 播完单磁铁、双磁铁或磁力龙卷。<paramref name="show"/> 收到这一刻要改的格子，同一格出现两次时以后面的为准：每轮开始时这一轮的各对离开棋盘，
        /// 下一轮开始、起风或收尾时放回合成结果；龙卷起风时清空卷入的格子，飞回落地时换成新的。
        /// 道具所在的格子由调用方在起播前清空。
        /// </summary>
        /// <param name="magnet">磁铁的棋子编号。</param>
        /// <param name="dragged">被拖的道具棋子编号。</param>
        /// <param name="dropped">落点上的棋子编号。</param>
        /// <param name="hit">合成命中时调一次，参数是累计次数。</param>
        /// <param name="stormBegan">龙卷起风时调一次。</param>
        /// <param name="stormBlasted">龙卷散开、棋子开始飞回时调一次。</param>
        internal UniTask PlayMagnet(MergeToolMagnetPlan plan, int magnet, int dragged, int dropped, Action<MergeStageCell[]> show,
            CancellationToken token, Action<int> hit = null, Action stormBegan = null, Action stormBlasted = null)
        {
            Stop();
            PrepareMagnet(plan, magnet, dragged, dropped);
            m_magnetHit = hit;
            m_stormBegan = stormBegan;
            m_stormBlasted = stormBlasted;
            // 前一轮的结果与下一轮的离格同时发生，步骤按加入的先后执行。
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
            if (plan.Rounds.Count > 0)
                AddResults(plan.Rounds[^1], Mathf.Min(plan.StormBegin, plan.Finish));
            if (plan.Storm != null)
                AddStormSteps();
            return Run(plan.Seconds, DrawMagnet, show, token);

            void AddResults(MergeToolMagnetPlan.Round round, float time)
            {
                for (int j = round.First; j < round.First + round.Count; j++)
                    m_steps.Add(new Step(time, plan.Moves[j].Pair.Target, plan.Moves[j].Pair.Result));
            }
        }

        private void PrepareMagnet(MergeToolMagnetPlan plan, int magnet, int dragged, int dropped)
        {
            m_magnet = plan;
            m_magnetTool = magnet;
            m_dragged = dragged;
            m_dropped = dropped;
            m_nextCue = 0;
            m_magnetTime = -1;
            m_hits = 0;
            m_combo = 0;
            m_magnetHit = null;
            m_stormBegan = m_stormBlasted = null;
            m_textToolCombo.transform.SetAsLastSibling();
        }

        private void DrawMagnet(float seconds)
        {
            var plan = m_magnet;
            float t = plan.At(seconds);
            AdvanceSteps(t);
            if (!m_warming)
                PlayCues(plan.Cues, t);
            BeginFrame();

            // Rounds 和 Moves 是接口，foreach 每帧会分配枚举器，按下标取。
            for (int i = 0; i < plan.Rounds.Count; i++)
            {
                var round = plan.Rounds[i];
                if (round.First > 0 && MagnetReached(round.Begin, t))
                    m_sparks.Gild();
            }
            float shake = 0, lastHit = -1;
            int hits = 0;
            for (int i = 0; i < plan.Moves.Count; i++)
            {
                var move = plan.Moves[i];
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
            if (m_hits != hits)
            {
                m_hits = hits;
                m_magnetHit?.Invoke(hits);
            }
            if (plan.Dual && t >= MergeToolMagnetPlan.CLASH_SECONDS)
            {
                shake = Mathf.Max(shake, 0.15f * Mathf.Exp((MergeToolMagnetPlan.CLASH_SECONDS - t) * 17));
                if (m_magnetTime < MergeToolMagnetPlan.CLASH_SECONDS)
                    m_sparks.Burst(Hub.x, Hub.y, s_gold, true, 0);
            }
            if (t >= plan.StormBlast)
                shake = Mathf.Max(shake, 0.19f * Mathf.Exp((plan.StormBlast - t) * 16));
            m_rectToolStage.anchoredPosition = m_stageHome +
                new Vector2(Mathf.Sin(t * 113), -Mathf.Cos(t * 86)) * (shake * CELL * m_rectToolStage.localScale.x);

            if (t >= plan.StormBegin)
            {
                DrawStorm(t);
            }
            else if (t < plan.IntroEnd)
            {
                DrawShade(0.42f * Out(Step(0, 0.24f, t)));
                if (plan.Dual)
                    DrawTwinIntro(t);
                else
                    DrawSingleIntro(t);
            }
            else
            {
                DrawShade(0.32f * (1 - Step(plan.Rounds[^1].End, plan.Rounds[^1].End + 0.14f, t)));
                if (t < plan.Finish)
                    DrawRound(t);
                else
                    DrawFinish(t - plan.Finish);
                DrawCombo(hits, t - lastHit + 0.08f);
                if (MagnetReached(plan.Finish, t))
                {
                    // 收尾的光和棋子盖过连击数；策划版也盖过最后一下的迸发，粒子在光上面，转成同样的金色。
                    m_textToolCombo.transform.SetSiblingIndex(m_rectToolGlow.GetSiblingIndex());
                    m_sparks.Gild();
                }
            }
            m_magnetTime = t;
            EndFrame();
        }

        // 这一帧刚走到 time。
        private bool MagnetReached(float time, float t) => m_magnetTime < time && t >= time;

        private void DrawShade(float alpha) => m_under.Panel(0, 0, m_columns * CELL, m_rows * CELL, 0.24f * CELL, s_shade, alpha);

        private void PlayCues(IReadOnlyList<MergeToolCue> cues, float t)
        {
            while (m_nextCue < cues.Count && cues[m_nextCue].Time <= t)
            {
                var cue = cues[m_nextCue++];
                int id = cue.Sound switch
                {
                    MergeToolSound.Charge => SOUND_CHARGE,
                    MergeToolSound.Hit => SOUND_HIT + cue.Index,
                    MergeToolSound.Swish => SOUND_SWISH + cue.Index,
                    MergeToolSound.StormSpin => SOUND_STORM_SPIN,
                    MergeToolSound.StormBlast => SOUND_STORM_BLAST,
                    MergeToolSound.StormTick => SOUND_STORM_TICK,
                    MergeToolSound.ButterflyStart => SOUND_BUTTERFLY_START,
                    MergeToolSound.ButterflyTakeOff => SOUND_BUTTERFLY_TAKE_OFF,
                    MergeToolSound.ButterflyAim => SOUND_BUTTERFLY_AIM + cue.Index,
                    MergeToolSound.ButterflyDive => SOUND_BUTTERFLY_DIVE,
                    MergeToolSound.ButterflyFill => SOUND_BUTTERFLY_FILL + cue.Index,
                    MergeToolSound.ButterflyWind => SOUND_BUTTERFLY_WIND,
                    MergeToolSound.ButterflyWindBlast => SOUND_BUTTERFLY_WIND_BLAST,
                    MergeToolSound.ButterflyWindFill => SOUND_BUTTERFLY_WIND_FILL + cue.Index,
                    _ => SOUND_CHIME
                };
                var agent = SoundConfigMgr.Instance.Play(id, AudioType.UISound, false);
                if (agent == null)
                    continue;
                if (cue.Volume < 1)
                    agent.Volume *= cue.Volume;
                if (cue.Sound == MergeToolSound.StormTick)
                    agent.Pitch *= cue.Pitch;
                // 只有卷起的风声较长，中途打断时要停；龙卷散开、旋风的第一件命中时它已放完，声道可能给了别的声音。
                if (cue.Sound is MergeToolSound.StormSpin or MergeToolSound.ButterflyWind)
                    m_sound = agent;
                else if (cue.Sound is MergeToolSound.StormBlast or MergeToolSound.ButterflyWindFill)
                    m_sound = null;
            }
        }

        // 两件道具相撞的位置：落点往里收，光圈不出棋盘。
        private Vector2 Hub
        {
            get
            {
                var center = Center(m_magnet.Target) / CELL;
                return new Vector2(Mathf.Clamp(center.x, 1.66f, m_columns - 1.66f), Mathf.Clamp(center.y, 1.5f, m_rows - 1.5f)) * CELL;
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
            float x = target.x + (0.52f - target.x / CELL / m_columns) * k * CELL, y = target.y + (target.y < CELL ? 1 : -1) * 0.94f * Out(k) * CELL;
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

        // 两件道具绕开、相吸、撞在一起；龙卷撞出蓝光，造型机绕着磁铁甩开。
        private void DrawTwinIntro(float t)
        {
            var hub = Hub;
            bool storm = m_magnet.Storm != null;
            var color = storm ? s_blue : s_pink;
            float k = Step(0, MergeToolMagnetPlan.CLASH_SECONDS, t);
            if (k < 1)
            {
                var center = Vector2.Lerp(Center(m_magnet.Target), hub, Out(k));
                float gap = 1.23f * Mathf.Sin(k * Mathf.PI) * CELL, angle = 1.1f * k * k;
                var offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * gap;
                // 被拖的从左边绕，拖的是造型机时换到右边。
                if (m_dragged != m_magnetTool)
                    offset = -offset;
                DrawArc(center - offset, center + offset, color, Mathf.FloorToInt(t * 26), 1);
                DrawAura(-1, m_dragged, center.x - offset.x, center.y - offset.y, 1 + 0.35f * k, -k * 0.65f, t);
                DrawAura(-2, m_dropped, center.x + offset.x, center.y + offset.y, 1 + 0.35f * k, k * 0.62f, t);
                return;
            }
            float f = Step(0, 0.4f, t - MergeToolMagnetPlan.CLASH_SECONDS), cube = f * f * f;
            m_glow.Ring(hub.x, hub.y, 5 * Out(f) * CELL, 0.14f * (1 - f) * CELL, color, 1 - f);
            m_glow.Rays(hub.x, hub.y, 3.7f * CELL, 16, t * 1.2f, color, 0.48f * (1 - f));
            m_glow.Glow(hub.x, hub.y, 2.5f * CELL, s_white, 1 - f);
            // 撞击的迸发在磁铁下面。
            DrawAura(-1, m_magnetTool, hub.x, hub.y, 1.64f * (1 - cube), Mathf.Sin(f * 3) * -0.52f, t, m_finish);
            if (storm)
            {
                float turn = f * 6;
                m_finish.Draw(-2, StormStyler, hub.x + Mathf.Cos(turn) * 0.83f * CELL, hub.y + Mathf.Sin(turn) * 0.83f * CELL,
                    1.2f * (1 - cube) * TOOL_ART, turn);
            }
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
            DrawFinishStars(age);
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

        private void DrawFinishStars(float age)
        {
            float k = Step(0, MergeToolMagnetPlan.FINISH_SECONDS, age);
            for (int i = 0; i < 18; i++)
            {
                float angle = i * 2.396f, reach = (1.5f + i * 0.112f) * CELL;
                m_top.Star(Middle.x + Mathf.Cos(angle) * reach, Middle.y + Mathf.Sin(angle) * reach * 1.28f,
                    (0.065f + 0.08f * Mathf.Sin(age * 5)) * Mathf.Sin(k * Mathf.PI) * CELL, i % 3 == 0 ? s_gold : s_finishStar, 0.92f, i + age * 2);
            }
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
            var target = Center(m_magnet.Target) / CELL;
            var place = m_magnet.Dual ? Middle / CELL + new Vector2(0, 0.48f)
                : new Vector2(Mathf.Clamp(target.x, 1.3f, m_columns - 1.3f), target.y < 1.6f ? target.y + 1.72f : target.y - 0.14f);
            DrawLabel(TEXT_COMBO, hits, age, place, m_magnet.Dual ? 0.61f : 0.48f, s_comboLine);
        }

        // 弹出后往上飘、淡出的一句，<paramref name="size"/> 是策划版的字号（格）。
        private void DrawLabel(int textId, int count, float age, Vector2 place, float size, Color32 line)
        {
            if (count > 0 && m_combo != count)
            {
                m_combo = count;
                m_textToolCombo.text = G.R(textId, count);
                m_labelLine.effectColor = line;
            }
            FloatLabel(m_textToolCombo, count > 0 ? age : -1, place, size);
        }

        // 一句飘字此刻的样子，没开始（小于 0）或已飘完时收起。
        private static void FloatLabel(Text label, float age, Vector2 place, float size)
        {
            bool shown = age is >= 0 and <= COMBO_SECONDS;
            if (label.gameObject.activeSelf != shown)
                label.gameObject.SetActive(shown);
            if (!shown)
                return;
            float u = age / COMBO_SECONDS;
            var rect = label.rectTransform;
            rect.anchoredPosition = new Vector2(place.x, -(place.y - 0.49f - u * 0.52f)) * CELL;
            // 模板字号按双磁铁的大小。
            rect.localScale = Vector3.one * (size / 0.61f * Mathf.Min(1, u * 12) * (1 + 0.19f * Mathf.Sin(Mathf.Min(1, u * 3) * Mathf.PI)));
            // 描边是叠了好几层的字，按立方淡出才不会最后剩一团底色。
            label.canvasRenderer.SetAlpha(Mathf.Pow(1 - Step(0.57f, 1, u), 3));
        }
    }
}
