using GameProto;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public sealed partial class StarLights
    {
        float m_elapsed, m_switched;

        /// <param name="first">片名气泡的不透明度。</param>
        public void Campaign(MergeShotStage stage, float clock, float elapsed, int choice, Color[] palette, float switched, float first)
        {
            m_elapsed = elapsed;
            m_switched = switched;
            m_index = choice;
            m_palette = palette;
            Sunlight(stage, clock, 0, first, 1);
        }

        void ShadeSwatches(VertexHelper v)
        {
            Shade(v, 1400, 2050, Color.clear, new Color(.12f,.04f,.1f,.74f));
            Shade(v, 2050, 2400, new Color(.12f,.04f,.1f,.74f), Color.clear);
            float pulse = Mathf.Sin(Mathf.PI * Mathf.Clamp01((m_time - m_switched)/.48f));
            for (int i = 0; i < m_palette.Length; i++)
            {
                int x = 240 + i*300;
                float size = i == m_index ? 91 + 5*pulse : 83;
                if (i == m_index) Glow(v, x, 1742, 151, new Color(1,.87f,.52f,.76f));
                Glow(v, x, 1742, size, i == m_index ? new Color(1,.95f,.73f) : new Color(1,1,1,.69f), true, 48);
                Glow(v, x, 1742, size-10, m_palette[i], true, 48);
                Glow(v, x-25, 1702, 43, new Color(1,1,1,.52f));
                if (i != m_index) continue;
                Band(v,x-28,1745,x-5,1769,6,6,Color.white,Color.white);
                Band(v,x-5,1769,x+33,1723,6,6,Color.white,Color.white);
            }
            if (pulse > 0)
                Glow(v, 524 + 187 * Mathf.Clamp01((m_time-m_switched)/.48f), 1060, 49, Alpha(Color.white,pulse));
        }

        void PumpHalo(VertexHelper v)
        {
            for (int n = 0; n < 2; n++)
            {
                float u = Mathf.Repeat(m_time * .86f + n*.5f,1);
                var color = new Color(1,.97f,.8f,1-u);
                int start = v.currentVertCount;
                for (int i = 0; i <= 56; i++)
                {
                    float a = i*Mathf.PI/28;
                    float r = 103+106*u;
                    Vertex(v, 498+Mathf.Cos(a)*r, 987+Mathf.Sin(a)*r, color);
                    Vertex(v, 498+Mathf.Cos(a)*(r+6), 987+Mathf.Sin(a)*(r+6), color);
                    if (i == 0) continue;
                    int j = start + 2*i;
                    v.AddTriangle(j-2,j-1,j);
                    v.AddTriangle(j-1,j,j+1);
                }
            }
        }

        void Perfume(VertexHelper v)
        {
            float t = m_elapsed;
            var cool = new Color(.74f,.98f,1);
            var warm = new Color(1,.85f,.74f);
            Glow(v,443,993,190,Alpha(cool,Mathf.Sin(Mathf.PI*Mathf.Clamp01(t/.43f))));
            for (int i = 0; i < 94; i++)
            {
                float u = Mathf.Clamp01((t - Seed(i+3)*.4f)/1.42f);
                float z = 1-(1-u)*(1-u);
                float theta = -.99f + (Seed(i+62)-.5f)*1.64f;
                float x = 443 + z*(790*theta+(Seed(i+811)-.5f)*1680*u+920*u*u);
                float y = 993 - z*640 + u*u*1850*(Seed(i+101)-.36f);
                Glow(v,x,y,58+u*558,Alpha(i%4==0 ? warm : cool,Mathf.Min(.22f,u*.7f)*(.68f+Seed(i)*.32f)));
            }
            for (int i = 0; i < 475; i++)
            {
                float u = (t-.41f*Seed(i+105))/1.25f;
                if (u < 0 || u > 1) continue;
                float z = 1-Mathf.Pow(1-u,3);
                float angle = Seed(i+80)*1.05f-.08f, length = 140+1020*Seed(i+200);
                float x = 443-z*Mathf.Cos(angle)*length+u*u*820*(.52f+Seed(i+441));
                float y = 993-z*Mathf.Sin(angle)*length+u*u*(Seed(i+330)-.48f)*730;
                Glow(v,x,y,(Seed(i+140)*5+1.6f)*2.3f,Alpha(i%3==0 ? warm : cool,(1-u)*2));
            }
            var fog = Alpha(new Color(.93f,1,1), .72f*Mathf.SmoothStep(0,1,(t-.1f)/1.24f));
            Shade(v, 0, 2400, fog, fog);
            var flash = Alpha(new Color(1,.98f,.92f),Mathf.SmoothStep(0,1,(t-1.02f)/.52f));
            Shade(v, 0, 2400, flash, flash);
        }
    }
}
