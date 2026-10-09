// Brings a static flame photo to life: bright (flame) pixels ripple upward with scrolling noise
// and pulse gently in brightness, while dark pixels (logs, firebox) stay still. Unlit, so the fire
// always reads as the brightest thing in the room. Cheap enough for Quest: two texture samples.
Shader "TherapistVR/AnimatedFlames"
{
    Properties
    {
        _BaseMap ("Flame Texture", 2D) = "white" {}
        _Intensity ("Intensity", Range(0, 4)) = 1.4
        _Distortion ("Distortion", Range(0, 0.03)) = 0.008
        _Speed ("Speed", Range(0, 4)) = 1.2
        _Flicker ("Brightness Flicker", Range(0, 0.5)) = 0.18
        // UV rectangle of the flame area in the texture (xMin, yMin, xMax, yMax).
        _FlameRect ("Flame UV Rect", Vector) = (0, 0, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "AnimatedFlames"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half _Intensity;
                half _Distortion;
                half _Speed;
                half _Flicker;
                float4 _FlameRect;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float t = _Time.y * _Speed;
                float2 uv = input.uv;

                // 0 at the base of the flames, 1 at the tips: tips move most, the base barely.
                float2 local = (uv - _FlameRect.xy) / max(_FlameRect.zw - _FlameRect.xy, 1e-4);
                float height = saturate(local.y);

                float2 flow = float2(local.x * 18.0, local.y * 6.0 - t * 2.5);
                float2 offset;
                offset.x = Noise(flow) - 0.5;
                offset.y = Noise(flow * 1.7 + 11.0) - 0.5;
                offset *= _Distortion * (0.25 + height);

                half4 still = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
                half4 moving = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv + offset);

                // Only bright (flame) pixels move; logs and the dark firebox stay put.
                half flameMask = saturate((max(still.r, moving.r) - 0.35) * 2.5);
                half3 color = lerp(still.rgb, moving.rgb, flameMask);

                // Slow, gentle brightness breathing, varying across the burner.
                half pulse = Noise(float2(local.x * 3.0, t * 1.3)) * 0.6 + Noise(float2(t * 2.7, 5.0)) * 0.4;
                color *= 1.0 + (pulse - 0.5) * 2.0 * _Flicker * flameMask;

                return half4(color * _Intensity, 1.0);
            }
            ENDHLSL
        }
    }
}
