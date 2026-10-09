// Lightweight foliage shader with wind for Quest: main-light lighting with shadows, ambient (SH),
// fog, optional alpha cutout, and vertex wind — a slow sway that grows with height (so the trunk
// base stays planted) plus a fast leaf flutter. Each tree gets its own phase from its position,
// so a grove never moves in lockstep. Used for both leaves (flutter on) and trunks (flutter off).
// Trees must not be statically batched: the sway uses each object's own origin and height.
// With _Billboard on, a flat card is instead turned to face the camera (the distant tree LOD).
Shader "TherapistVR/FoliageWind"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Alpha Clip", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2

        [Header(Wind)]
        _WindDirection ("Direction (XZ)", Vector) = (1, 0, 0.35, 0)
        _WindStrength ("Sway (m at the top)", Range(0, 1)) = 0.12
        _WindSpeed ("Sway Speed", Range(0, 4)) = 1.1
        _WindHeight ("Model Height (object units)", Float) = 6
        _Flutter ("Leaf Flutter (m)", Range(0, 0.1)) = 0.015
        _FlutterSpeed ("Flutter Speed", Range(0, 20)) = 7
        _Translucency ("Leaf Translucency", Range(0, 1)) = 0.35
        [Header(Billboard)]
        [Toggle] _Billboard ("Camera-Facing Card (distant LOD)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" "DisableBatching" = "True" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            float4 _WindDirection;
            float _WindStrength;
            float _WindSpeed;
            float _WindHeight;
            float _Flutter;
            float _FlutterSpeed;
            half _Translucency;
            float _Billboard;
        CBUFFER_END

        float3 ApplyWind(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            float3 pivot = GetObjectToWorldMatrix()._m03_m13_m23;
            float height = saturate(positionOS.y / max(_WindHeight, 0.01));
            float phase = dot(pivot.xz, float2(0.173, 0.091));
            float t = _Time.y * _WindSpeed;

            // Slow, layered sway; quadratic with height so the base doesn't slide.
            float sway = sin(t + phase) * 0.65 + sin(t * 2.37 + phase * 1.7) * 0.35;
            float2 dir = normalize(_WindDirection.xz + 1e-4);
            positionWS.xz += dir * sway * _WindStrength * height * height;

            // Fast, small per-leaf flutter.
            float leaf = dot(positionWS, float3(1.7, 2.3, 1.1)) * 3.0;
            float flutter = sin(_Time.y * _FlutterSpeed + leaf) * _Flutter * height;
            positionWS += float3(flutter, flutter * 0.6, flutter * 0.8);
            return positionWS;
        }

        // Distant LOD: a flat card (X across, Y up, in object space) turned about the object's vertical
        // axis to face the camera, so it never shows edge-on. No wind: it's far away.
        float3 BillboardWorld(float3 positionOS, out float3 normalWS)
        {
            float3 pivot = GetObjectToWorldMatrix()._m03_m13_m23;
            float scale = length(GetObjectToWorldMatrix()._m00_m10_m20);
            float3 toCamera = _WorldSpaceCameraPos - pivot;
            toCamera.y = 0;
            toCamera = normalize(toCamera + float3(1e-4, 0, 0));
            normalWS = toCamera;
            float3 right = float3(toCamera.z, 0, -toCamera.x);
            return pivot + (right * positionOS.x + float3(0, positionOS.y, 0)) * scale;
        }

        float3 VertexWorld(float3 positionOS, float3 normalOS, out float3 normalWS)
        {
            normalWS = float3(0, 1, 0);
            if (_Billboard > 0.5)
                return BillboardWorld(positionOS, normalWS);
            normalWS = TransformObjectToWorldNormal(normalOS);
            return ApplyWind(positionOS);
        }

        half SampleAlpha(float2 uv)
        {
            return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a * _BaseColor.a;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 normalWS;
                output.positionWS = VertexWorld(input.positionOS.xyz, input.normalOS, normalWS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = normalWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 frag(Varyings input, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                    clip(albedo.a - _Cutoff);
                #endif

                half3 normalWS = normalize(input.normalWS) * (facing > 0 ? 1.0h : -1.0h);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half ndotl = dot(normalWS, mainLight.direction);
                // Leaves let some light through, so their shadowed side isn't black.
                half diffuse = lerp(saturate(ndotl), saturate(ndotl * 0.5 + 0.5), _Translucency);
                half3 light = mainLight.color * diffuse * mainLight.shadowAttenuation + SampleSH(normalWS);

                half3 color = MixFog(albedo.rgb * light, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = ApplyWind(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    clip(SampleAlpha(input.uv) - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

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

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 normalWS;
                output.positionCS = TransformWorldToHClip(VertexWorld(input.positionOS.xyz, float3(0, 1, 0), normalWS));
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                #if defined(_ALPHATEST_ON)
                    clip(SampleAlpha(input.uv) - _Cutoff);
                #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }
}
