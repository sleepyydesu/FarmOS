// FarmOS/WindFoliage
// URP lit shader for foliage that should sway in the wind — tree leaves/branches and
// (later) grass/ferns. Vertex displacement is a two-frequency sine wave driven by
// world position + time, weighted by how far a vertex sits above the mesh's local
// origin (bottom of the trunk/blade stays put, canopy/tip sways). Works on a flat
// _BaseColor (no texture needed) exactly like the placeholder Lit materials it
// replaces, so swapping the shader alone is enough to animate existing leaf meshes.
Shader "FarmOS/WindFoliage"
{
    Properties
    {
        _BaseMap ("Texture (optional)", 2D) = "white" {}
        _BaseColor ("Colour", Color) = (0.3, 0.55, 0.25, 1)
        _Smoothness ("Smoothness", Range(0,1)) = 0.1
        _WindStrength ("Wind Strength", Float) = 0.18
        _WindSpeed ("Wind Speed", Float) = 1.4
        _WindScale ("Wind Wave Scale (world units)", Float) = 0.06
        _HeightFalloff ("Sway Height Falloff", Range(0.1, 5)) = 1.4
        _ColorVariation ("Per-Instance Colour Variation", Range(0,1)) = 0.15
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off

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

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _Smoothness;
                float  _WindStrength;
                float  _WindSpeed;
                float  _WindScale;
                float  _HeightFalloff;
                float  _ColorVariation;
            CBUFFER_END

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct Varyings
            {
                float4 positionHCS:SV_POSITION;
                float3 positionWS:TEXCOORD0;
                float3 normalWS:TEXCOORD1;
                float2 uv:TEXCOORD2;
                float  fogCoord:TEXCOORD3;
                float3 objWorldOrigin:TEXCOORD4;
                float4 vertColor:TEXCOORD5;
            };

            float Hash13(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            Varyings vert(Attributes IN)
            {
                Varyings o;

                float3 posOS = IN.positionOS.xyz;
                float3 worldOrigin = TransformObjectToWorld(float3(0, 0, 0));

                // Sway weight: 0 at the object's local base (y<=0), rising with height.
                // Clamped so a tall mesh doesn't over-sway at the very top.
                float heightWeight = saturate(posOS.y * _HeightFalloff);
                heightWeight = heightWeight * heightWeight; // ease-in, base stays firmly put

                float3 wp = TransformObjectToWorld(posOS);
                float t = _Time.y * _WindSpeed;

                // Two overlapping sine waves (different axes/speeds) = less mechanical than one.
                float wave1 = sin((wp.x + wp.z) * _WindScale + t);
                float wave2 = sin(wp.x * _WindScale * 1.7 - t * 1.3 + wp.z * 0.6);
                float sway  = (wave1 * 0.65 + wave2 * 0.35) * _WindStrength * heightWeight;

                posOS.x += sway;
                posOS.z += sway * 0.6;

                VertexPositionInputs p = GetVertexPositionInputs(posOS);
                VertexNormalInputs   n = GetVertexNormalInputs(IN.normalOS);
                o.positionHCS = p.positionCS;
                o.positionWS  = p.positionWS;
                o.normalWS    = n.normalWS;
                o.uv          = TRANSFORM_TEX(IN.uv, _BaseMap);
                o.fogCoord    = ComputeFogFactor(p.positionCS.z);
                o.objWorldOrigin = worldOrigin;
                o.vertColor   = IN.color;
                return o;
            }

            half4 frag(Varyings IN, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                float3 wn = normalize(IN.normalWS);
                // Two-sided lighting: foliage cards/thin clusters shouldn't go black from behind.
                if (!frontFace) wn = -wn;

                float3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;

                float h = Hash13(IN.objWorldOrigin);
                float variance = (h - 0.5) * 2.0 * _ColorVariation;
                // Vertex colour lets procedurally-generated meshes (grass blade gradients,
                // mushroom caps, pebbles) bake their own per-vertex palette; meshes with no
                // vertex colour stream default to (1,1,1,1) so _BaseColor alone still works.
                float3 albedo = tex * _BaseColor.rgb * IN.vertColor.rgb * (1.0 + variance);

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
                surfaceData.alpha      = _BaseColor.a;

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
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;
            float  _WindStrength;
            float  _WindSpeed;
            float  _WindScale;
            float  _HeightFalloff;

            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct V { float4 positionCS:SV_POSITION; };

            float4 GetShadowPositionHClip(A IN)
            {
                float3 posOS = IN.positionOS.xyz;
                float heightWeight = saturate(posOS.y * _HeightFalloff);
                heightWeight = heightWeight * heightWeight;

                float3 wpPre = TransformObjectToWorld(posOS);
                float t = _Time.y * _WindSpeed;
                float wave1 = sin((wpPre.x + wpPre.z) * _WindScale + t);
                float wave2 = sin(wpPre.x * _WindScale * 1.7 - t * 1.3 + wpPre.z * 0.6);
                float sway  = (wave1 * 0.65 + wave2 * 0.35) * _WindStrength * heightWeight;
                posOS.x += sway;
                posOS.z += sway * 0.6;

                float3 wp = TransformObjectToWorld(posOS);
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
