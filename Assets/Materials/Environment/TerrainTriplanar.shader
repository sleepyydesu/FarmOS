// FarmOS/TerrainTriplanar
// URP lit terrain shader. World-space triplanar samples a grass and a sand texture
// and blends between them by the mesh's per-vertex sand mask (vertex colour alpha).
// The vertex colour RGB (biome tint) lightly tints the result so biomes still read.
Shader "FarmOS/TerrainTriplanar"
{
    Properties
    {
        _GrassTex ("Grass", 2D) = "white" {}
        _SandTex  ("Sand", 2D)  = "white" {}
        _Tiling ("World Tiling", Float) = 0.12
        _Smoothness ("Smoothness", Range(0,1)) = 0.05
        _TintStrength ("Biome Tint", Range(0,1)) = 0.55
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        // ───────────────────────────── Forward lit ─────────────────────────────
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
            TEXTURE2D(_SandTex);  SAMPLER(sampler_SandTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _GrassTex_ST;
                float4 _SandTex_ST;
                float  _Tiling;
                float  _Smoothness;
                float  _TintStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float4 color:COLOR; };
            struct Varyings
            {
                float4 positionHCS:SV_POSITION;
                float3 positionWS:TEXCOORD0;
                float3 normalWS:TEXCOORD1;
                float4 color:TEXCOORD2;
                float  fogCoord:TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs   n = GetVertexNormalInputs(IN.normalOS);
                o.positionHCS = p.positionCS;
                o.positionWS  = p.positionWS;
                o.normalWS    = n.normalWS;
                o.color       = IN.color;
                o.fogCoord    = ComputeFogFactor(p.positionCS.z);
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
                float3 wn    = normalize(IN.normalWS);
                float3 grass = Triplanar(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), IN.positionWS, wn, _Tiling);
                float3 sand  = Triplanar(TEXTURE2D_ARGS(_SandTex,  sampler_SandTex),  IN.positionWS, wn, _Tiling);

                float  sandMask = saturate(IN.color.a);
                float3 tex      = lerp(grass, sand, sandMask);
                // Tint grass by the biome colour, but leave sand (mask = 1) untinted so
                // all sand reads as one consistent colour with no biome-boundary seams.
                float3 tint     = lerp(float3(1,1,1), IN.color.rgb * 1.6, _TintStrength * (1.0 - sandMask));
                float3 albedo   = tex * tint;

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

        // ───────────────────────────── Shadow caster ───────────────────────────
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

        // ───────────────────────────── Depth only ──────────────────────────────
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

        // ─────────────────────────── Depth normals ─────────────────────────────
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
