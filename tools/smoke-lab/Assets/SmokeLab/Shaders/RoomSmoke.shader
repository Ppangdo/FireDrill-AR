// Ray-marched smoke. The idea is Scrawk's SmokeRayCast.shader (MIT); rewritten in metres with Beer-Lambert
// absorption, and cut off by the walls through the camera depth texture.
Shader "SmokeLab/RoomSmoke"
{
    Properties { _SmokeColor ("Color", Color) = (0.12, 0.12, 0.13, 1) }
    SubShader
    {
        Tags { "Queue" = "Transparent" }
        Pass
        {
            Cull Front ZTest Always ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #include "UnityCG.cginc"
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #define SAMPLES 128
            float4 _SmokeColor;
            float3 _BoxMin, _BoxMax, _Size;
            float _Extinction; // 1/m per stored unit
            StructuredBuffer<float> _Density;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float4 screen : TEXCOORD1; };
            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.screen = ComputeScreenPos(o.pos);
                return o;
            }
            float Sample(float3 world)
            {
                // cell centres are at (i + 0.5) * cell size
                float3 p = clamp((world - _BoxMin) / (_BoxMax - _BoxMin) * _Size - 0.5, 0, _Size - 1);
                int3 c = (int3)p; float3 f = p - c; float sum = 0;
                [unroll] for (int k = 0; k < 8; k++)
                {
                    int3 o = int3(k & 1, (k >> 1) & 1, (k >> 2) & 1);
                    int3 q = min(c + o, (int3)_Size - 1);
                    float3 w = lerp(1 - f, f, (float3)o);
                    sum += _Density[q.x + q.y * (int)_Size.x + q.z * (int)_Size.x * (int)_Size.y] * w.x * w.y * w.z;
                }
                return sum;
            }
            float4 frag(v2f i) : SV_Target
            {
                float3 eye = _WorldSpaceCameraPos, dir = normalize(i.world - eye), inv = 1.0 / dir;
                float3 a = (_BoxMin - eye) * inv, b = (_BoxMax - eye) * inv, lo = min(a, b), hi = max(a, b);
                float t0 = max(0, max(lo.x, max(lo.y, lo.z))), t1 = min(hi.x, min(hi.y, hi.z));
                float depth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.screen.xy / i.screen.w));
                t1 = min(t1, depth / max(1e-4, dot(dir, -UNITY_MATRIX_V[2].xyz)));
                if (t1 <= t0) return 0;
                float ds = (t1 - t0) / SAMPLES, tau = 0;
                [loop] for (int s = 0; s < SAMPLES; s++) tau += Sample(eye + dir * (t0 + (s + 0.5) * ds)) * ds;
                return float4(_SmokeColor.rgb, 1 - exp(-tau * _Extinction));
            }
            ENDCG
        }
    }
}
