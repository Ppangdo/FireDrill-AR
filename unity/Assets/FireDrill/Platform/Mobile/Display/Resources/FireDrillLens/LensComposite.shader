// Wearable lens composite (SPEC_MOBILE 5.1, STACK 6): the scene texture with the UI texture blended on top, then
// radial pre-distortion per eye. Same formula as LensMath.ScreenToSource. Vertex uv0 = screen pixel, uv1 = that eye's
// lens centre (pixels). Untagged pass: renders in the built-in pipeline and in URP (SRPDefaultUnlit).
Shader "FireDrill/LensComposite"
{
    Properties
    {
        _SceneTex ("Scene", 2D) = "black" {}
        _UiTex ("UI", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            ZWrite Off
            ZTest Always
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _SceneTex;
            sampler2D _UiTex;
            float _PxPerMm;
            float4 _ImageMm;   // xy: eye image size (mm)
            float4 _Dist;      // x: k1, y: k2, z: 1 / radius^2 (mm^-2)
            float _UiPremul;
            float4 _Grid;      // x: lines across the image, y: alpha

            struct appdata { float4 vertex : POSITION; float2 px : TEXCOORD0; float2 center : TEXCOORD1; };
            struct v2f { float4 pos : SV_POSITION; float2 px : TEXCOORD0; float2 center : TEXCOORD1; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.px = v.px;
                o.center = v.center;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float2 d = (i.px - i.center) / _PxPerMm;
                float r2 = dot(d, d) * _Dist.z;
                float f = 1 + _Dist.x * r2 + _Dist.y * r2 * r2;
                float2 uv = 0.5 + d * f / _ImageMm.xy;
                if (uv.x < 0 || uv.y < 0 || uv.x > 1 || uv.y > 1) return fixed4(0, 0, 0, 1);
                fixed4 s = tex2D(_SceneTex, uv);
                fixed4 u = tex2D(_UiTex, uv);
                fixed3 col = _UiPremul > 0.5 ? s.rgb * (1 - u.a) + u.rgb : lerp(s.rgb, u.rgb, u.a);
                if (_Grid.y > 0)
                {
                    float2 g = uv * _Grid.x;
                    float2 w = abs(frac(g + 0.5) - 0.5) / max(fwidth(g), 1e-5);
                    float lineMask = 1 - saturate(min(w.x, w.y));
                    col = lerp(col, fixed3(0, 1, 0), lineMask * _Grid.y);
                }
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
