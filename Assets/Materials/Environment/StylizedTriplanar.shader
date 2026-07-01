// FarmOS/StylizedTriplanar
// URP lit shader for low-poly faceted props (rocks, bark) that may have poor/absent
// UVs after Blender decimate. World-space triplanar sampling means it looks correct
// regardless of UV quality. Adds:
//   - Per-object colour variation (hashed from object world position) so repeated
//     prefab instances don't read as obvious clones.
//   - Fake crevice AO: faces whose normal points more downward/inward read darker,
//     cheap substitute for real baked AO on these procedural meshes.
Shader "FarmOS/StylizedTriplanar"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Tiling ("World Tiling", Float) = 0.35
        _Smoothness ("Smoothness", Range(0,1)) = 0.15
        _ColorVariation ("Per-Instance Colour Variation", Range(0,1)) = 0.12
        _AOStrength ("Fake Crevice AO", Range(0,1)) = 0.35
        _BaseTint ("Base Tint", Color) = (1,1,1,1)
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #pragma instancing_options assumeuniformscaling

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float  _Tiling;
                float  _Smoothness;
                float  _ColorVariation;
                float  _AOStrength;
                float4 _BaseTint;
            CBUFFER_END

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct Varyings
            {
                float4 positionHCS:SV_POSITION;
                float3 positionWS:TEXCOORD0;
                float3 normalWS:TEXCOORD1;
                float  fogCoord:TEXCOORD2;
                float3 objWorldOrigin:TEXCOORD3;
            };

            // Cheap hash → [0,1) from a world position, stable per-object via object origin.
            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            Varyings vert(Attributes IN)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs   n = GetVertexNormalInputs(IN.normalOS);
                o.positionHCS = p.positionCS;
                o.positionWS  = p.positionWS;
                o.normalWS    = n.normalWS;
                o.fogCoord    = ComputeFogFactor(p.positionCS.z);
                o.objWorldOrigin = TransformObjectToWorld(float3(0,0,0));
                return o;
            }

            float3 Triplanar(TEXTURE2D_PARAM(tex, smp), float3 wpos, float3 wn, float scale)
            {
                float3 bw = pow(abs(wn), 4.0);
                bw /= (bw.x + bw.y + bw.z + 1e-4);
                float3 cx = SAMPLE_TEXTURE2D(tex, smp, wpos.yz * scale).rgb;
                float3 cy = SAMPLE_TEXTURE2D(tex, smp, wpos.xz * scale).rgb;
                float3 cz = SAMPLE_TEXTURE2D(tex, smp, wpos.xy * scale).rgb;
                return cx * bw.x + cy * bw.y + cz * bw.z;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 wn  = normalize(IN.normalWS);
                float3 tex = Triplanar(TEXTURE2D_ARGS(_MainTex, sampler_MainTex), IN.positionWS, wn, _Tiling);

                // Per-instance colour variation so cloned prefabs don't read identically.
                float h = Hash13(IN.objWorldOrigin);
                float variance = (h - 0.5) * 2.0 * _ColorVariation;
                float3 tinted = tex * _BaseTint.rgb * (1.0 + variance);

                // Fake crevice AO: downward/inward-facing normals darken slightly.
                float ao = lerp(1.0, 0.55, saturate(-wn.y) * _AOStrength + (1.0 - saturate(wn.y)) * _AOStrength * 0.3);
                float3 albedo = tinted * ao;

                InputData inputData = (InputData)0;
                inputData.positionWS       = IN.positionWS;
                inputData.normalWS         = wn;
                inputData.viewDirectionWS  = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord      = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord         = IN.fogCoord;
                inputData.bakedGI          = SampleSH(wn);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionHCS);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo     = albedo;
                surfaceData.metallic   = 0.0;
                surfaceData.smoothness = _Smoothness;
                surfaceData.occlusion  = 1.0;
                surfaceData.alpha      = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, IN.fogCoord);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct V { float4 positionCS:SV_POSITION; };

            float4 GetShadowPositionHClip(A IN)
            {
                float3 wp = TransformObjectToWorld(IN.positionOS.xyz);
                float3 wn = TransformObjectToWorldNormal(IN.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 ld = normalize(_LightPosition - wp);
            #else
                float3 ld = _LightDirection;
            #endif
                float4 pcs = TransformWorldToHClip(ApplyShadowBias(wp, wn, ld));
            #if UNITY_REVERSED_Z
                pcs.z = min(pcs.z, UNITY_NEAR_CLIP_VALUE);
            #else
                pcs.z = max(pcs.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return pcs;
            }

            V vert(A IN) { V o; o.positionCS = GetShadowPositionHClip(IN); return o; }
            half4 frag(V IN) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask 0

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct A { float4 positionOS:POSITION; };
            struct V { float4 positionCS:SV_POSITION; };

            V vert(A IN) { V o; o.positionCS = TransformObjectToHClip(IN.positionOS.xyz); return o; }
            half4 frag(V IN) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct V { float4 positionCS:SV_POSITION; float3 normalWS:TEXCOORD0; };

            V vert(A IN)
            {
                V o;
                o.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                o.normalWS   = TransformObjectToWorldNormal(IN.normalOS);
                return o;
            }
            half4 frag(V IN) : SV_Target { return half4(normalize(IN.normalWS) * 0.5 + 0.5, 0); }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
