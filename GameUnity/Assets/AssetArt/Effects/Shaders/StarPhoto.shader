// 日程照片、试妆镜和水晶星的着色，由 StarPhotoComposer 画到 RenderTexture，每个 Pass 一种画法，没有关键字变体。
// 画法取自策划版首演脚本和 performance.js 的 photo、jewel。工程是 Gamma 颜色空间，算的就是图里存的值。
// 坐标都是图上像素，左上为原点。遮罩和它们的范围由菜单 DGame Tools/日程/生成照片遮罩 写进材质。
Shader "DGame/StarPhoto"
{
	Properties
	{
		_MainTex("底图", 2D) = "white" {}
		[NoScaleOffset] _CrystalMask("第 1 天星棒：R 轮廓，G 亮边", 2D) = "black" {}
		_CrystalArea("星棒遮罩范围", Vector) = (0,0,1,1)
		[NoScaleOffset] _StandsMask("第 6 天看台：R，范围以上都算看台", 2D) = "black" {}
		_StandsArea("看台遮罩范围", Vector) = (0,0,1,1)
		[NoScaleOffset] _LampMask("第 6 天应援棒：R 灯罩，G 描边", 2D) = "black" {}
		_LampArea("应援棒遮罩范围", Vector) = (0,0,1,1)
		[NoScaleOffset] _LipMask("第 4 天大片的嘴唇：R 轮廓，G 7 像素描边，B 3 像素描边", 2D) = "black" {}
		[NoScaleOffset] _MirrorLipMask("第 4 天试妆镜的嘴唇：同上", 2D) = "black" {}
		[NoScaleOffset] _JewelMask("第 1 天选色的水晶星：R 轮廓，G 描边", 2D) = "black" {}
	}

	CGINCLUDE
	#include "UnityCG.cginc"
	#pragma target 3.0

	sampler2D _MainTex;
	sampler2D _CrystalMask, _StandsMask, _LampMask, _LipMask, _MirrorLipMask, _JewelMask, _InkCover;
	float4 _CrystalArea, _StandsArea, _LampArea;
	float4 _Size;               // 画布宽高
	float4 _Tone, _Light, _Deep;

	struct Varyings
	{
		float4 pos : SV_POSITION;
		float2 uv : TEXCOORD0;
	};

	Varyings Full(appdata_img v)
	{
		Varyings o;
		o.pos = UnityObjectToClipPos(v.vertex);
		o.uv = v.texcoord;
		return o;
	}

	// 每一步都取到 8 位再往下算，成片只取决于底图和颜色，与画布精度无关。
	float3 Snap(float3 c) { return floor(saturate(c) * 255 + .5) / 255; }

	float3 Plate(float2 uv) { return Snap(tex2D(_MainTex, uv).rgb); }

	// 没着色的像素原样输出底图，和直接复制底片一模一样。
	float4 Print(float2 uv, float3 painted)
	{
		float3 bare = tex2D(_MainTex, uv).rgb;
		return float4(all(painted == Snap(bare)) ? bare : painted, 1);
	}

	// 像素中心，左上为原点。
	float2 At(float2 uv) { return floor(float2(uv.x, 1 - uv.y) * _Size.xy) + .5; }

	// 范围外为 0。
	float3 Mask(sampler2D mask, float4 area, float2 at)
	{
		float2 uv = (at - area.xy) / area.zw;
		float inside = step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1);
		return tex2D(mask, float2(uv.x, 1 - uv.y)).rgb * inside;
	}

	float Luma(float3 c) { return dot(c, float3(.3, .59, .11)); }

	float3 Screen(float3 below, float3 above) { return 1 - (1 - below) * (1 - above); }

	// 画布的 color 混合：取 hue 的色相和饱和度，明暗用 luma。
	float3 Recolor(float3 hue, float luma)
	{
		float3 c = hue + luma - Luma(hue);
		float low = min(c.r, min(c.g, c.b)), high = max(c.r, max(c.g, c.b));
		if (low < 0) c = lerp(luma.xxx, c, luma / (luma - low));
		if (high > 1) c = lerp(luma.xxx, c, (1 - luma) / (high - luma));
		return c;
	}

	// 水晶上一点换色：换成深色的色相，再压一层主色。
	float3 Stone(float3 plate)
	{
		float3 c = lerp(plate, Recolor(_Deep.rgb, Luma(plate)), .88);
		return lerp(c, c * _Tone.rgb, .67);
	}
	ENDCG

	SubShader
	{
		Cull Off
		ZWrite Off
		ZTest Always

		// 0 第 1 天合影：星棒保留切面明暗换色，描亮边，从中心由白到高光色再到主色发光，四角各一团光晕。
		Pass
		{
			CGPROGRAM
			#pragma vertex Full
			#pragma fragment Frag

			float3 Bloom(float3 c, float2 at, float2 center, float radius)
			{
				float r = length(at - .5 - center) / radius;
				return r < 1 ? Snap(Screen(c, _Tone.rgb * (.5 * (1 - r)))) : c;
			}

			float4 Frag(Varyings i) : SV_Target
			{
				float2 at = At(i.uv);
				float3 c = Plate(i.uv);
				float t = length(at - float2(647, 929)) / 302;
				if (t < 1)
				{
					float2 mask = Mask(_CrystalMask, _CrystalArea, at).rg;
					c = lerp(c, Stone(c), mask.r);
					c = Screen(c, _Light.rgb * (.7 * mask.g));
					float4 core = float4(1, 1, 252.0 / 255, 1), light = float4(_Light.rgb, 1), middle = float4(_Tone.rgb, 170.0 / 255), fade = float4(_Tone.rgb, 0);
					float4 shine = t < .22 ? lerp(core, light, t / .22) : t < .48 ? lerp(light, middle, (t - .22) / .26) : lerp(middle, fade, (t - .48) / .52);
					c = Snap(Screen(c, shine.rgb * (.68 * shine.a)));
				}
				c = Bloom(c, at, float2(0, 1190), 427);
				c = Bloom(c, at, float2(1215, 292), 316);
				c = Bloom(c, at, float2(250, 44), 221);
				c = Bloom(c, at, float2(1194, 1145), 366);
				return Print(i.uv, c);
			}
			ENDCG
		}

		// 1 第 4 天唇色：从 _FromTone 那一色过渡到 _Tone 这一色，_Blend 为进度。
		Pass
		{
			CGPROGRAM
			#pragma vertex Full
			#pragma fragment Frag

			float4 _LipArea;
			float _Mirror; // 1 为试妆镜，0 为品牌大片
			float4 _FromTone, _FromLight;
			// x 叠加的浓度，y 为 1 时用滤色、0 时用正片叠底，z 为 0 时不涂。
			float4 _Layer, _FromLayer;
			float _Blend;

			float Soft(float below, float shade)
			{
				if (shade <= .5) return below - (1 - 2 * shade) * below * (1 - below);
				float glow = below <= .25 ? ((16 * below - 12) * below + 4) * below : sqrt(below);
				return below + (2 * shade - 1) * (glow - below);
			}

			// 先沿唇线描宽窄两道，再填色。mask 是轮廓、宽描边、窄描边各盖住多少。
			float3 Paint(float3 bare, float3 mask, float3 tone, float3 ink, float4 layer)
			{
				float3 edge = lerp(bare, Recolor(ink, Luma(bare)), .13 * mask.g);
				edge = lerp(edge, Recolor(ink, Luma(edge)), .26 * mask.b);
				float3 c = lerp(edge, Recolor(ink, Luma(edge)), .58);
				c = lerp(c, layer.y > .5 ? Screen(c, tone) : c * tone, layer.x);
				float3 soft = float3(Soft(c.r, tone.r), Soft(c.g, tone.g), Soft(c.b, tone.b));
				return layer.z > .5 ? lerp(edge, lerp(c, soft, .25), mask.r) : bare;
			}

			float4 Frag(Varyings i) : SV_Target
			{
				float2 at = At(i.uv);
				float3 mask = _Mirror > .5 ? Mask(_MirrorLipMask, _LipArea, at) : Mask(_LipMask, _LipArea, at);
				float3 c = Plate(i.uv);
				return Print(i.uv, lerp(Paint(c, mask, _FromTone.rgb, _FromLight.rgb, _FromLayer), Paint(c, mask, _Tone.rgb, _Light.rgb, _Layer), _Blend));
			}
			ENDCG
		}

		// 2 第 6 天合影：看台换成主色的色相、保留明暗，前景应援棒点亮。
		Pass
		{
			CGPROGRAM
			#pragma vertex Full
			#pragma fragment Frag

			#define LAMP_ALPHA .85

			float4 Frag(Varyings i) : SV_Target
			{
				float2 at = At(i.uv);
				float3 c = Plate(i.uv);
				float stands = at.y < _StandsArea.y ? 1 : Mask(_StandsMask, _StandsArea, at).r;
				if (stands > 0)
				{
					float luma = floor(dot(floor(c * 255 + .5), float3(77, 151, 28)) / 256) / 255;
					float3 dyed = Recolor(_Tone.rgb, luma);
					dyed = Screen(lerp(dyed, dyed * _Tone.rgb, .59), .09 * _Tone.rgb);
					c = Snap(lerp(c, dyed, stands));
				}
				float2 lamp = Mask(_LampMask, _LampArea, at).rg;
				c = Snap(lerp(c, _Tone.rgb, LAMP_ALPHA * lamp.r));
				c = Snap(lerp(c, _Light.rgb, LAMP_ALPHA * lamp.g));
				// 灯心向外由白到高光色再到主色，滤色叠加。
				float t = (length(at - float2(640, 1010)) - 4) / 170;
				if (t < 1)
				{
					float4 light = float4(_Light.rgb, 1);
					float4 shine = t < .44 ? lerp(float4(1, 1, 1, 1), light, saturate(t / .44)) : lerp(light, float4(_Tone.rgb, 0), (t - .44) / .56);
					c = Snap(Screen(c, shine.rgb * (LAMP_ALPHA * shine.a)));
				}
				return Print(i.uv, c);
			}
			ENDCG
		}

		// 3 第 1 天后台的水晶星：盖在原画上的一小块贴片，只换颜色，保留切面明暗。
		Pass
		{
			CGPROGRAM
			#pragma vertex Full
			#pragma fragment Frag

			float4 _JewelAnchor; // 贴片在原画里的左下角和大小，0～1

			float4 Frag(Varyings i) : SV_Target
			{
				float2 mask = tex2D(_JewelMask, i.uv).rg;
				float cover = mask.r, edge = .7 * mask.g, alpha = cover + (1 - cover) * edge;
				if (alpha <= 0) return 0;
				float3 stone = lerp(Stone(Plate(_JewelAnchor.xy + i.uv * _JewelAnchor.zw)), _Light.rgb, edge);
				return float4(lerp(_Light.rgb, stone, cover / alpha), alpha);
			}
			ENDCG
		}

		// 4、5 笔迹盖住的比例，每个通道一层，重叠处取大。网格每段笔画一个矩形，直接给画布上的像素坐标。
		CGINCLUDE
		float4 _InkRadiusX, _InkRadiusY; // 各层笔尖椭圆的半径，0 为没有这一层

		struct Stroke
		{
			float4 vertex : POSITION;
			float4 ends : TEXCOORD0; // 这一段的起点和终点
		};

		struct Segment
		{
			float4 pos : SV_POSITION;
			float2 at : TEXCOORD0;
			nointerpolation float4 ends : TEXCOORD1;
		};

		Segment Ink(Stroke v)
		{
			Segment o;
			float2 clip = v.vertex.xy / _Size.xy * 2 - 1;
			// 画布总是 RenderTexture：首行在上的平台，裁剪空间的下方是图的上沿。
			#if UNITY_UV_STARTS_AT_TOP
			o.pos = float4(clip, .5, 1);
			#else
			o.pos = float4(clip.x, -clip.y, .5, 1);
			#endif
			o.at = v.vertex.xy;
			o.ends = v.ends;
			return o;
		}
		ENDCG

		// 4 见面会：边缘按盖住的比例平滑。
		Pass
		{
			Blend One One
			BlendOp Max

			CGPROGRAM
			#pragma vertex Ink
			#pragma fragment Frag

			float Cover(float2 at, float4 ends, float2 radius)
			{
				if (radius.x <= 0) return 0;
				// 除以半径后，在笔尖为单位圆的坐标里量距离。
				float2 way = (ends.zw - ends.xy) / radius, p = (at - ends.xy) / radius;
				float span = dot(way, way);
				p -= (span > 0 ? saturate(dot(p, way) / span) : 0) * way;
				float far = length(p), gradient = length(p / radius);
				// 换回像素：到笔画边缘的距离，里正外负，边缘正好盖住一半。
				return gradient > 0 ? saturate((1 - far) * far / gradient + .5) : 1;
			}

			float4 Frag(Segment i) : SV_Target
			{
				float2 at = floor(i.at) + .5;
				return float4(Cover(at, i.ends, float2(_InkRadiusX.x, _InkRadiusY.x)), Cover(at, i.ends, float2(_InkRadiusX.y, _InkRadiusY.y)),
					Cover(at, i.ends, float2(_InkRadiusX.z, _InkRadiusY.z)), Cover(at, i.ends, float2(_InkRadiusX.w, _InkRadiusY.w)));
			}
			ENDCG
		}

		// 5 签售：笔尖沿笔画每隔不到一像素盖一次，落在整像素上，边缘不平滑。
		Pass
		{
			Blend One One
			BlendOp Max

			CGPROGRAM
			#pragma vertex Ink
			#pragma fragment Frag

			// 笔尖最粗约 28 像素。
			#define REACH 32

			float4 Frag(Segment i) : SV_Target
			{
				float2 pixel = floor(i.at), a = i.ends.xy, way = i.ends.zw - a;
				float span = length(way), steps = max(1, ceil(span));
				float wide = max(max(_InkRadiusX.x, _InkRadiusY.x), max(max(_InkRadiusX.y, _InkRadiusY.y), max(max(_InkRadiusX.z, _InkRadiusY.z), max(_InkRadiusX.w, _InkRadiusY.w))));
				// 只看投影附近够得着这个像素的几次落点。
				float middle = span > 0 ? dot(pixel - a, way) / (span * span) * steps : 0, around = span > 0 ? (wide + 1.5) * steps / span : 1;
				float first = max(0, floor(middle - around)), last = min(steps, ceil(middle + around));
				float4 cover = 0;
				for (int k = 0; k < REACH; k++)
				{
					float j = first + k;
					if (j <= last)
					{
						float2 offset = pixel - round(a + way * (j / steps));
						float4 x = offset.x / max(_InkRadiusX, 1e-3), y = offset.y / max(_InkRadiusY, 1e-3);
						// 没有的层半径为 0，不出笔迹。
						cover = max(cover, step(x * x + y * y, 1.00001) * step(1e-3, _InkRadiusX));
					}
				}
				return cover;
			}
			ENDCG
		}

		// 6 按盖住的比例，由外到内一层层把笔迹颜色混到底片上。
		Pass
		{
			CGPROGRAM
			#pragma vertex Full
			#pragma fragment Frag

			float4 _Ink0, _Ink1, _Ink2, _Ink3;

			// 和 Color32.Lerp 一样舍去小数；留一点余量，盖满时正好是笔迹颜色。
			float3 Over(float3 below, float3 ink, float cover) { return floor(lerp(below, ink * 255, cover) + .002); }

			float4 Frag(Varyings i) : SV_Target
			{
				float4 cover = tex2D(_InkCover, i.uv);
				float3 c = Plate(i.uv) * 255;
				c = Over(c, _Ink0.rgb, cover.r);
				c = Over(c, _Ink1.rgb, cover.g);
				c = Over(c, _Ink2.rgb, cover.b);
				c = Over(c, _Ink3.rgb, cover.a);
				return any(cover > 0) ? float4(c / 255, 1) : float4(tex2D(_MainTex, i.uv).rgb, 1);
			}
			ENDCG
		}
	}
}
