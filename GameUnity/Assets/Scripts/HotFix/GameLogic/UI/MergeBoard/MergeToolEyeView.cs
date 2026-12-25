namespace GameLogic
{
    /// <summary>
    /// 一股风：风柱后半、后半里的棋子、风柱前半、前半里的棋子，从下到上叠好，棋子绕到前面时换到前面的层。
    /// 节点引用来自 <c>MergeToolEyeView_Gen.g.cs</c>。
    /// </summary>
    public partial class MergeToolEyeView
    {
        private MergeToolCyclone m_back;
        private MergeToolCyclone m_front;

        /// <summary>后半棋子的柔光，画在后半风柱上、棋子下。</summary>
        internal MergeToolPaint BackGlow { get; private set; }

        internal MergeToolPieceLayer BackPieces { get; private set; }

        /// <summary>前半棋子的柔光和拖尾，画在前半风柱上、棋子下。</summary>
        internal MergeToolPaint FrontGlow { get; private set; }

        internal MergeToolPieceLayer FrontPieces { get; private set; }

        /// <summary>棋子上的闪光。</summary>
        internal MergeToolPaint Sparkle { get; private set; }

        /// <summary>风眼的高度位置，向下为正；叠放次序按它排。</summary>
        internal float Y { get; private set; }

        internal int VertexCount => gameObject.activeSelf
            ? m_back.VertexCount + m_front.VertexCount + BackGlow.VertexCount + FrontGlow.VertexCount + Sparkle.VertexCount
            : 0;

        protected override void OnCreate()
        {
            m_back = m_rectCycloneBack.GetComponent<MergeToolCyclone>();
            m_front = m_rectCycloneFront.GetComponent<MergeToolCyclone>();
            BackGlow = m_rectEyeGlowBack.GetComponent<MergeToolPaint>();
            FrontGlow = m_rectEyeGlowFront.GetComponent<MergeToolPaint>();
            Sparkle = m_rectEyeSparkle.GetComponent<MergeToolPaint>();
        }

        internal void Initialize(UnityEngine.UI.Image template, MergeIconCache icons)
        {
            BackPieces = new MergeToolPieceLayer(m_rectEyePiecesBack, template, icons);
            FrontPieces = new MergeToolPieceLayer(m_rectEyePiecesFront, template, icons);
        }

        /// <summary>显示这一帧的风柱并开始画它里面的棋子，画完调 <see cref="End"/>。</summary>
        internal void Begin(MergeToolEye eye, float time, float spin, bool pink, float holeTurn)
        {
            gameObject.SetActive(true);
            Y = eye.Y;
            m_back.Show(eye, time, spin, pink, holeTurn);
            m_front.Show(eye, time, spin, pink, holeTurn);
            BackGlow.Begin();
            FrontGlow.Begin();
            Sparkle.Begin();
            BackPieces.Begin();
            FrontPieces.Begin();
        }

        internal void End()
        {
            BackGlow.End();
            FrontGlow.End();
            Sparkle.End();
            BackPieces.End();
            FrontPieces.End();
        }

        internal void Hide() => gameObject.SetActive(false);
    }
}
