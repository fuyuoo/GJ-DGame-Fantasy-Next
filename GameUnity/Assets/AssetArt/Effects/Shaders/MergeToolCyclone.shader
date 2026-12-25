// 星风造型机的风柱：缎带、薄纱、风眼、星屑和底部涡流都在一张静态网格里，形状按时间在顶点着色器里算。
// 顶点通道由 Assets/Editor/MergeToolCycloneMesh.cs 写入，两边的类型编号须一致；坐标向下为正，输出时翻转。
Shader "DGame/UI/MergeToolCyclone"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sheet", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _ToolTime ("Time", Float) = 0
        _Spin ("Spin", Float) = 0
        _Pink ("Pink", Float) = 0
        _HoleTurn ("Hole Turn", Float) = 8
        _Front ("Front", Float) = 1
        _Size ("Size", Vector) = (1,1,0,0)

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #define PI 3.14159265
            #define TAU 6.2831853

            sampler2D _MainTex;
            fixed4 _Color;
            float4 _ClipRect;
            float _ToolTime, _Spin, _Pink, _HoleTurn, _Front;
            float4 _Size;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float4 a : TEXCOORD0;   // x 类型，其余按类型
                float4 b : TEXCOORD1;
                float4 c : TEXCOORD2;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float4 uv : TEXCOORD0;      // xy 图集坐标，z 前后（负的一侧裁掉），w 未用
                float4 edge : TEXCOORD1;    // x 截面位置（像素），y 截面全高，z 上沿线宽，w 下沿线宽
                fixed3 upper : TEXCOORD2;
                fixed3 lower : TEXCOORD3;
                float4 world : TEXCOORD4;
            };

            // 漏斗上高度 u、转角 angle 的点；z 大于 0 在前面。
            // 系数与 MergeToolShow.Wind.cs 的 Inward 相同，要一起改，否则棋子离开风柱。
            float3 Funnel(float u, float angle, float extra)
            {
                float t = _ToolTime;
                float radius = 26 + 103 * u + 132 * u * u + extra;
                float sway = u * (39 * sin(4.2 * t - 3 * u) - 32 * u);
                float depth = sin(angle);
                return float3(sway + radius * cos(angle), 46 - 505 * u + depth * 0.24 * radius + u * 12 * sin(2 * angle + t), depth);
            }

            float2 Turn(float2 p, float angle)
            {
                float s = sin(angle), c = cos(angle);
                return float2(p.x * c - p.y * s, p.x * s + p.y * c);
            }

            // 图集第 cell 格，corner 取 -1～1，向下为正。
            float2 Cell(float cell, float2 corner)
            {
                float2 at = float2(fmod(cell, 4), floor(cell / 4));
                at += corner * 0.5 + 0.5;
                return float2(at.x / 4, 1 - at.y / 4);
            }

            // 图集底部的横向渐变，第 row 行。
            float2 Ramp(float row, float x)
            {
                return float2(lerp(0.004, 0.996, saturate(x)), 0.25 - (row + 0.5) / 32);
            }

            v2f vert(appdata v)
            {
                v2f o;
                float type = v.a.x, t = _ToolTime;
                float2 p = 0;
                float squash = 1, depth = 1;
                float2 uv = Cell(8, 0);
                fixed4 color = v.color;
                o.edge = 0;
                o.upper = o.lower = 1;

                if (type < 0.5) // 缎带：a = 高度, 边(-1/1)；b = 圈数, 起始角, 宽, 外扩；c = 青色行, 粉色行, 是否细金线
                {
                    float u = v.a.y, side = v.a.z, width = v.b.z;
                    float angle = v.b.x * TAU * u - 6.65 * _Spin + v.b.y;
                    float3 q = Funnel(u, angle, v.b.w * (0.27 + 0.73 * u));
                    float h = width * (0.41 + 0.59 * u) * (0.79 + 0.21 * sin(2.5 * angle + t)) * (0.84 + 0.16 * abs(q.z)) * min(1, (1 - u) * 23);
                    float grow = h + 1.8;
                    p = q.xy + side * float2(grow * 0.22 * cos(angle), grow);
                    depth = q.z;
                    float row = lerp(v.c.x, v.c.y, _Pink);
                    bool silk = abs(row - 5) < 0.5;
                    uv = Ramp(row, (p.x + 247) / 494);
                    float broad = step(8, width);
                    o.edge = float4((side * 0.5 + 0.5) * grow * 2, grow * 2, broad ? 3.6 : 1.9, broad * step(0, _Front) * 3.4);
                    o.upper = silk ? fixed3(1, 0.922, 0.686) : fixed3(0.937, 1, 1);
                    o.lower = silk ? fixed3(1, 0.882, 0.561) : fixed3(0, 0.671, 0.671);
                    color.a *= _Front > 0 ? (abs(row - 4) < 0.5 ? 0.92 : 0.98) : 0.55;
                }
                else if (type < 1.5) // 流光：a = 点序, 边, 线宽；b = 相位, 角度, 转速, 外扩
                {
                    float u = frac(v.b.x + t * 0.47), angle = v.b.y * TAU - _Spin * (6 + v.b.z * 2.4);
                    float j = v.a.y;
                    float3 head = Funnel(u, angle, v.b.w);
                    float3 q = Funnel(u - j * 0.003, angle + j * 0.08, v.b.w);
                    float3 next = Funnel(u - (j + 1) * 0.003, angle + (j + 1) * 0.08, v.b.w);
                    float2 along = normalize(next.xy - q.xy + float2(1e-4, 0));
                    p = q.xy + v.a.z * float2(-along.y, along.x) * v.a.w * 0.5;
                    if (head.z * _Front < 0) p = head.xy;
                    uv = Cell(9, float2(0, v.a.z));
                    color.a *= sin(PI * u) * (_Front > 0 ? 0.85 : 0.48);
                }
                else if (type < 2.5) // 流光头上的闪光：a = 角；b 同流光；c.x = 大小
                {
                    float u = frac(v.b.x + t * 0.47), angle = v.b.y * TAU - _Spin * (6 + v.b.z * 2.4);
                    float3 head = Funnel(u, angle, v.b.w);
                    p = head.xy;
                    if (head.z * _Front >= 0) p += Turn(v.a.yz * 57 * v.c.x, angle);
                    uv = Cell(4, v.a.yz);
                }
                else if (type < 3.5) // 星屑：a = 角；b = 相位, 上升速度, 转速, 外扩；c = 起始角, 大小, 是否五角星
                {
                    float u = frac(v.b.x + t * v.b.y), angle = v.c.x - _Spin * v.b.z;
                    float3 q = Funnel(u, angle, v.b.w);
                    float2 corner = v.a.yz;
                    float2 offset = v.c.z > 0.5 ? Turn(corner * 14, angle) : corner * float2(4.5 * (0.24 + 0.76 * abs(cos(angle * 2))), 11);
                    p = q.xy;
                    if (q.z * _Front >= 0) p += Turn(offset, angle * 1.1) * v.c.y;
                    uv = Cell(v.c.z > 0.5 ? 3 : 7, corner);
                    color.a *= sin(PI * u);
                }
                else if (type < 4.5) // 薄纱：a = 高度, 横向 0～1, 顶盖
                {
                    float3 left = Funnel(v.a.y, PI, 0), right = Funnel(v.a.y, 0, 0);
                    p = lerp(left.xy, right.xy, v.a.z);
                    p.y -= v.a.w * 256 * v.a.z * (1 - v.a.z);
                    uv = Ramp(_Pink, (p.x + 265) / 530);
                }
                else if (type < 6.5) // 5 风眼：a = 角度, 半径 0～1；6 风眼弧线：a = 序号, 进度, 边
                {
                    float3 top = Funnel(1, 0, 0);
                    float radius, angle;
                    if (type < 5.5)
                    {
                        angle = v.a.y;
                        radius = 261 * v.a.z;
                        uv = Ramp(2 + _Pink, v.a.z);
                    }
                    else
                    {
                        angle = _HoleTurn * _Spin + v.a.y * 1.26 + v.a.z * PI * 1.21;
                        radius = 51 + 32 * v.a.y + v.a.w * 5;
                        uv = Cell(9, float2(0, v.a.w));
                    }
                    p = float2(top.x - 261 + cos(angle) * radius, top.y + sin(angle) * radius * 0.228);
                }
                else if (type < 7.5) // 底部涡流：a = 序号, 进度, 边
                {
                    float angle = v.a.y * PI / 4 - 4.8 * _Spin + v.a.z * PI * 0.81;
                    float2 radius = float2(83 + v.a.y * 24, 31 + v.a.y * 8);
                    float2 normal = normalize(float2(cos(angle) * radius.y, sin(angle) * radius.x));
                    p = Turn(float2(cos(angle), sin(angle)) * radius + normal * v.a.w * (12 - v.a.y) * 0.5, -0.06) + float2(0, 37);
                    uv = Cell(9, float2(0, v.a.w));
                    squash = 0;
                }
                else // 柔光：a = 角, 图集格；b = 中心, 半宽, 半高；c = 粉色, 是否随高度收短
                {
                    p = v.b.xy + v.a.yz * v.b.zw;
                    uv = Cell(v.a.w, v.a.yz);
                    color.rgb = lerp(color.rgb, v.c.rgb, _Pink);
                    squash = v.c.w;
                }

                float4 world = v.vertex;
                world.xy += float2(p.x * _Size.x, -p.y * (squash > 0.5 ? _Size.y : _Size.x));
                o.world = world;
                o.vertex = UnityObjectToClipPos(world);
                o.uv = float4(uv, type < 0.5 ? depth * _Front : 1, 0);
                o.color = color * _Color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                clip(i.uv.z);
                fixed4 color = tex2D(_MainTex, i.uv.xy) * i.color;
                color.rgb = lerp(color.rgb, i.upper, saturate(i.edge.z - i.edge.x + 0.5) * step(0.01, i.edge.z));
                color.rgb = lerp(color.rgb, i.lower, saturate(i.edge.w - (i.edge.y - i.edge.x) + 0.5) * step(0.01, i.edge.w));
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(i.world.xy, _ClipRect);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
