// Shadow-only receiver for the tabletop Taj. Draws nothing but the main light's shadow, as a
// black (_ShadowColor) alpha-blended quad with a soft radial edge, so there is never a visible
// border. It has no ShadowCaster pass, so it does not cast. Transparent surface type is declared
// below so URP's screen-space shadow keyword falls back to a real shadow-map lookup.
Shader "Smarak/ShadowCatcher"
{
    Properties
    {
        _ShadowColor("Shadow Colour", Color) = (0, 0, 0, 1)
        _ShadowStrength("Shadow Strength", Range(0, 1)) = 0.6
        _EdgeFadeStart("Edge Fade Start (0..1 of radius)", Range(0, 0.99)) = 0.7
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ShadowCatcher"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite Off
            Cull Off
            // Colour blends over the scene; destination alpha is left alone, so the shadow never makes
            // the framebuffer translucent (it read as pale ghost outlines in readbacks).
            Blend SrcAlpha OneMinusSrcAlpha, Zero One

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            // Same main-light shadow keyword set as URP's Lit forward pass.
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_instancing

            // Transparent receivers must sample the shadow map, not the opaque screen-space texture.
            #define _SURFACE_TYPE_TRANSPARENT 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
                half _ShadowStrength;
                half _EdgeFadeStart;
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
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs vp = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = vp.positionCS;
                output.positionWS = vp.positionWS;
                output.uv = input.uv;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                // 1 = lit, 0 = shadowed. Includes URP's fade to "lit" beyond the shadow distance.
                half atten = MainLightShadow(shadowCoord, input.positionWS, half4(1, 1, 1, 1), half4(0, 0, 0, 0));

                // Radial edge fade from the UV centre: opaque inside _EdgeFadeStart, 0 at the quad edge.
                float r = length(input.uv - 0.5) * 2.0;
                half edge = 1.0 - smoothstep(_EdgeFadeStart, 1.0, r);

                half alpha = (1.0 - atten) * _ShadowStrength * edge;
                return half4(_ShadowColor.rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
