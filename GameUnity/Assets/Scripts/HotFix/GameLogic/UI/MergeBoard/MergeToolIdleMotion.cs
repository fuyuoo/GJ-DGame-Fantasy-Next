using System;
using System.Collections.Generic;
using DGame.SharedGameplay;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GameLogic
{
    /// <summary>道具棋子待机的样子。</summary>
    internal enum MergeToolIdleKind
    {
        None,
        Butterfly,
        Magnet,
        Styler,

        /// <summary>拿在手里的造型机：机身不晃，只有闪星在转。</summary>
        HeldStyler
    }

    /// <summary>
    /// 三种道具棋子的待机动效（策划版 <c>butterfly-motion.js</c> 的 <c>token</c>、<c>magnet-motion.js</c> 的 <c>special</c>、
    /// <c>v3/motion.js</c> 的 <c>windMachine</c>）。策划版按同一个时钟画，同种道具的画面处处相同，所以每种每帧只画一份网格，
    /// 盘上有几件都共用（<see cref="MergeToolIdle"/>）；盘上没有的种类不画。
    /// 棋盘页每帧推进：被全屏窗口盖住或切后台时不推进，画面随之停下。棋盘格持有，关页时销毁网格、归还参数。
    /// </summary>
    internal sealed class MergeToolIdleMotion : IDisposable
    {
        private const float CELL = MergeToolWindPlan.CELL;
        private const float TAU = Mathf.PI * 2;
        // 策划版盘上发夹、磁铁和造型机的大小；拿起时比盘上大多少（策划版 main.js 的 draw：1.14 倍，造型机画成 1.08）。
        private const float TOKEN = 0.91f, STYLER = 0.93f;
        private const float TOKEN_LIFT = 1.14f, STYLER_LIFT = 1.08f / STYLER;

        private static readonly Color32 s_white = new(255, 255, 255, 255);
        private static readonly Color32 s_gold = new(255, 208, 40, 255);
        private static readonly Color32 s_wingRing = new(255, 152, 48, 255), s_wingLine = new(255, 246, 170, 255);
        private static readonly Color32 s_wingArc = new(255, 251, 225, 255), s_wingStar = new(255, 251, 209, 255);
        private static readonly Color32 s_magnetRing = new(255, 152, 51, 255), s_magnetLine = new(255, 244, 170, 255);
        private static readonly Color32 s_magnetArc = new(255, 252, 255, 255), s_magnetGlow = new(255, 246, 116, 255);
        private static readonly Color32 s_tileTop = new(44, 166, 156, 255), s_tileBottom = new(16, 80, 116, 255);
        private static readonly Color32 s_tileLine = new(255, 244, 186, 255), s_tileGlow = new(255, 246, 188, 255);
        private static readonly Color32 s_orbit = new(255, 255, 226, 255);

        private sealed class Look
        {
            public readonly List<MergeToolIdle> Shown = new();
            public Mesh Back, Icon, Front;
            // 转动的光环画在底层，它不变的部分只画一次；造型机的底层整张不变，没有画笔。
            public MergeToolPaint Ring;
            public MergeToolWings IconPaint;
        }

        private readonly MergeToolSettings m_rules;
        // 按 MergeToolIdleKind 排，盘上没有出现过的种类为空。
        private readonly Look[] m_looks = new Look[(int)MergeToolIdleKind.HeldStyler + 1];
        private readonly MergeCellEffects m_templates;
        private readonly MergeIconCache m_icons;
        private readonly List<Mesh> m_meshes = new();
        private MergeToolIdleSettings m_settings;
        // 每帧整张重画的小图形共用的画笔。
        private MergeToolPaint m_scratch;
        private float m_time;

        /// <param name="templates">待机画面和画笔的模板。</param>
        public MergeToolIdleMotion(MergeToolSettings rules, MergeCellEffects templates, MergeIconCache icons)
        {
            m_rules = rules;
            m_templates = templates;
            m_icons = icons;
        }

        /// <summary>待机画面（Widget <see cref="MergeToolIdle"/>）的模板。</summary>
        public GameObject Template => m_templates.ToolIdle;

        /// <param name="held">拿在手里。</param>
        public MergeToolIdleKind KindOf(int piece, bool held)
        {
            if (piece == 0)
                return MergeToolIdleKind.None;
            if (piece == m_rules.Butterfly.PieceId)
                return MergeToolIdleKind.Butterfly;
            if (piece == m_rules.MagnetPieceId)
                return MergeToolIdleKind.Magnet;
            return piece != m_rules.StylerPieceId ? MergeToolIdleKind.None : held ? MergeToolIdleKind.HeldStyler : MergeToolIdleKind.Styler;
        }

        /// <summary>拿在手里时是盘上的几倍大。</summary>
        public static float LiftOf(MergeToolIdleKind kind) => kind == MergeToolIdleKind.HeldStyler ? STYLER_LIFT : TOKEN_LIFT;

        /// <summary>每帧推进：重画盘上有的种类。</summary>
        public void Tick(float time)
        {
            m_time = time;
            for (int kind = 1; kind < m_looks.Length; kind++)
            {
                if (m_looks[kind] is not { } look || look.Shown.Count == 0)
                    continue;
                Draw((MergeToolIdleKind)kind, look);
                foreach (var idle in look.Shown)
                    idle.Refresh(look.Ring != null, kind != (int)MergeToolIdleKind.Butterfly);
            }
        }

        internal void Add(MergeToolIdle idle, MergeToolIdleKind kind, MergeToolIdleLayer back, MergeToolIdleLayer icon,
            MergeToolIdleLayer front)
        {
            var look = m_looks[(int)kind] ??= Create(kind);
            // 这一种刚出现在盘上：网格还停在上次收起时。
            if (look.Shown.Count == 0)
                Draw(kind, look);
            look.Shown.Add(idle);
            var sheet = m_scratch.mainTexture;
            back.Use(look.Back, sheet);
            icon.Use(look.Icon, look.IconPaint.mainTexture);
            front.Use(look.Front, sheet);
        }

        internal void Remove(MergeToolIdle idle, MergeToolIdleKind kind) => m_looks[(int)kind]?.Shown.Remove(idle);

        public void Dispose()
        {
            foreach (var mesh in m_meshes)
                Object.Destroy(mesh);
            m_meshes.Clear();
            Array.Clear(m_looks, 0, m_looks.Length);
            if (m_settings != null)
                GameModule.ResourceModule.UnloadAsset(m_settings);
            m_settings = null;
        }

        private Look Create(MergeToolIdleKind kind)
        {
            if (m_settings == null)
            {
                m_settings = GameModule.ResourceModule.LoadAsset<MergeToolIdleSettings>(nameof(MergeToolIdleSettings));
                m_scratch = Brush(m_templates.IdlePaint);
            }
            var look = new Look { Back = NewMesh(), Icon = NewMesh(), Front = NewMesh(), IconPaint = Brush(m_templates.IdleWings) };
            int piece = kind switch
            {
                MergeToolIdleKind.Butterfly => m_rules.Butterfly.PieceId,
                MergeToolIdleKind.Magnet => m_rules.MagnetPieceId,
                _ => m_rules.StylerPieceId
            };
            look.IconPaint.Show(m_icons.Get(MergeIcons.Piece(piece)));
            if (kind is MergeToolIdleKind.Butterfly or MergeToolIdleKind.Magnet)
            {
                look.Ring = Brush(m_templates.IdlePaint);
                bool magnet = kind == MergeToolIdleKind.Magnet;
                const float unit = CELL * TOKEN;
                look.Ring.Glow(0, 0, (magnet ? 0.93f : 0.82f) * unit, s_gold, magnet ? 0.95f : 0.92f);
                float ring = (magnet ? 0.532f : 0.52f) * unit, line = (magnet ? 0.516f : 0.514f) * unit;
                look.Ring.Ellipse(0, 0, ring, ring, 0, (magnet ? 0.067f : 0.062f) * unit, magnet ? s_magnetRing : s_wingRing, 1);
                look.Ring.Ellipse(0, 0, line, line, 0, (magnet ? 0.046f : 0.043f) * unit, magnet ? s_magnetLine : s_wingLine, 1);
                look.Ring.Keep();
            }
            else
            {
                m_scratch.Begin();
                m_scratch.Panel(-70 * STYLER, -70 * STYLER, 140 * STYLER, 140 * STYLER, 23 * STYLER, s_tileTop, s_tileBottom, 1);
                m_scratch.Frame(-70 * STYLER, -70 * STYLER, 140 * STYLER, 140 * STYLER, 23 * STYLER, 6 * STYLER, s_tileLine, 1);
                m_scratch.SoftGlow(0, 0, 116 * STYLER, s_tileGlow, 0.79f);
                m_scratch.Ellipse(0, 4 * STYLER, 89 * STYLER, 44 * STYLER, -0.52f, 5 * STYLER, s_orbit, 1);
                m_scratch.Write(look.Back);
            }
            return look;
        }

        private static T Brush<T>(T template) where T : Component => Object.Instantiate(template, template.transform.parent, false);

        private Mesh NewMesh()
        {
            var mesh = new Mesh { name = nameof(MergeToolIdle), hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            m_meshes.Add(mesh);
            return mesh;
        }

        private void Draw(MergeToolIdleKind kind, Look look)
        {
            look.IconPaint.Begin();
            switch (kind)
            {
                case MergeToolIdleKind.Butterfly:
                    DrawButterfly(look);
                    break;
                case MergeToolIdleKind.Magnet:
                    DrawMagnet(look);
                    break;
                default:
                    DrawStyler(look, kind == MergeToolIdleKind.HeldStyler);
                    break;
            }
            look.IconPaint.Write(look.Icon);
        }

        private void DrawButterfly(Look look)
        {
            const float unit = CELL * TOKEN;
            float turn = m_time * m_settings.RingSpeed;
            look.Ring.Begin();
            for (int i = 0; i < 3; i++)
            {
                float angle = turn + i * TAU / 3;
                look.Ring.Ring(0, 0, 0.55f * unit, 0.033f * unit, s_wingArc, 0.94f, angle, 0.67f);
                look.Ring.Star(Mathf.Cos(angle) * 0.546f * unit, Mathf.Sin(angle) * 0.546f * unit,
                    (0.087f + 0.025f * Mathf.Cos(m_time * m_settings.WingStarSpeed + i)) * unit, s_wingStar, 1);
            }
            look.Ring.Write(look.Back);
            look.IconPaint.Draw(0, 0, 1.06f * TOKEN, -0.1f + m_settings.WingSway * Mathf.Sin(m_time * m_settings.WingSwaySpeed),
                m_time * m_settings.FlapSpeed, 1, m_settings.FlapAmount);
        }

        private void DrawMagnet(Look look)
        {
            const float unit = CELL * TOKEN;
            float turn = m_time * m_settings.RingSpeed;
            look.Ring.Begin();
            for (int i = 0; i < 3; i++)
                look.Ring.Ring(0, 0, 0.568f * unit, 0.045f * unit, s_magnetArc, 0.86f, turn + i * TAU / 3, 0.67f);
            look.Ring.Write(look.Back);
            look.IconPaint.Plain(0, 0, (0.985f + m_settings.MagnetBreath * Mathf.Sin(m_time * m_settings.MagnetBreathSpeed)) * TOKEN,
                -0.08f + m_settings.MagnetSway * Mathf.Sin(m_time * m_settings.MagnetSwaySpeed));
            m_scratch.Begin();
            for (int i = 0; i < 4; i++)
            {
                float angle = i * 1.56f + m_time * m_settings.MagnetStarOrbit;
                float x = Mathf.Cos(angle) * 0.545f * unit, y = Mathf.Sin(angle) * 0.545f * unit;
                m_scratch.Glow(x, y, 0.16f * unit, s_magnetGlow, 1);
                m_scratch.Star(x, y, (0.09f + 0.04f * Mathf.Sin(m_time * m_settings.MagnetStarSpeed + i)) * unit, s_white, 1);
            }
            m_scratch.Write(look.Front);
        }

        private void DrawStyler(Look look, bool held)
        {
            float lift = held ? 0 : Mathf.Sin(m_time * m_settings.StylerSpeed);
            look.IconPaint.Plain(0, (-5 + lift * m_settings.StylerLift) * STYLER, 141 / CELL * STYLER, -0.13f + lift * m_settings.StylerSway);
            m_scratch.Begin();
            m_scratch.Twinkle(m_settings.StylerStarReach * lift * STYLER, -58 * STYLER, 0.65f * STYLER, 0.92f, m_time * m_settings.StylerStarSpin);
            m_scratch.Write(look.Front);
        }
    }
}
