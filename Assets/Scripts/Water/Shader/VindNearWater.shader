// Vind real-waves step 3: Juno's water shader (ModTools content, unchanged apart from this) with Vind's 3D waves near the
// camera, drawn on the near sea tiles only (NearWaves.cs). The passes include VindNearWaterPass.cginc.
// Only Juno's 4 tessellated SubShaders (NearWaves.MatchLod maps its others onto them; global LOD under 510: Juno's water),
// with one lighting level and one ripple mode: ~1,870 fragment variants took ~25 min to build each time the code changed.
Shader "Vind/NearWater" 
{
    Properties
    {
        [Header(Atmosphere Options)]
        [KeywordEnum(None, LOW, HIGH)] TERRAIN_ATMOSPHERE("Atmosphere Quality", Float) = 0

        [Header(Textures)]
        [NoScaleOffset] _WaveNormalMap("Wave Normal Map", 2D) = "bump" {}
        [NoScaleOffset] _WaveNormalMap2("Wave Normal Map 2", 2D) = "bump" {}

        [Header(Water Settings)]
        [KeywordEnum(BASIC, BLENDED_FAST, BLENDED)] WATER_NORMAL_MAPS("Normal Maps Type", Float) = 0
        [KeywordEnum(BI_DIRECTIONAL, OPPOSING_BI_DIRECTIONAL, OMNI_DIRECTIONAL)] WATER_MOVEMENT("Movement Type", Float) = 0
        _MaxTransparencyDepth("Max Transparency Depth", Float) = 15
        _RefractionDistortionStrength("Refraction Distortion Strength", Range(0.0, 4.0)) = 2
        _ReflectionDistortionStrength("Reflection Distortion Strength", Range(0.0, 100.0)) = 20
        _FresnelBias("Fresnel Bias", Range(0.0, 1.0)) = 0.2
        _FoamColor("Foam Color", Color) = (1,1,1,1)
        _FoamDepthInverse("Foam Depth Inverse", Float) = 0.5

        [Header(Wave Settings)]
        _TessellationEdgeLength("Tessellation Edge Length", Range(2, 100)) = 50
        _WaveAmplitude("Wave Amplitude", Range(0, 100)) = .25
        _WaveLength("Wave Length", Range(1, 1000)) = 25
        _WaveSpeed("Wave Speed", Range(0, 100)) = 1
        _MaxDisplacementDist("MaxDisplacementDist", Range(0, 100000)) = 1
        _WaveTime("WaveTime", Range(-50, 50)) = 0
        _WaveOffset("_WaveOffset", Vector) = (0, 0, 0)

        [Space(20)][Header(Light Options)]
        [KeywordEnum(LOW, MEDIUM, HIGH)] SR_LIGHTING("Lighting Quality", Float) = 0
    }

    SubShader
    {
        // Tessellation with Refraction and Reflection
        Lod 540

        Tags
        {
            "IgnoreProjector" = "True"
            "Queue" = "Transparent-50"
            "RenderType" = "Transparent"
        }
        
        // The GrabPass is handled manually with a command buffer.
        // This was done because this GrabPass was causing the SetPass calls to skyrocket.
        ////GrabPass{ "_WaterRefractionTexture" }

        Pass 
        {
            Tags 
            { 
                "LightMode" = "ForwardBase"
            }

            Blend Off
            ZWrite On
            // Marks the pixels the 3D water drew (bit 7; WhitecapsSea shades only those on these tiles, not hulls below its
            // lifted sheet: a second, navy waterline on hulls, user 118-120).
            Stencil { Ref 128 WriteMask 128 Comp Always Pass Replace }
            ZTest LEqual
            Cull Off

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma multi_compile __ TERRAIN_ATMOSPHERE
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDBASE 1
            #define REFRACTION 1
            #define REFLECTION 1
            #define WAVES 1
            #if UNDERWATER
                #undef REFLECTION
            #endif

            #include "VindNearWaterPass.cginc"

            ENDCG
        }

        Pass 
        {
            Tags { "LightMode" = "ForwardAdd" }

            Blend One One
            ZWrite Off
            ZTest LEqual

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdadd
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDADD 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }
    }

    SubShader
    {
        // Tessellation with Refraction but NO Reflection
        Lod 530

        Tags
        {
            "IgnoreProjector" = "True"
            "Queue" = "Transparent-50"
            "RenderType" = "Transparent"
        }

        // The GrabPass is handled manually with a command buffer.
        // This was done because this GrabPass was causing the SetPass calls to skyrocket.
        ////GrabPass{ "_WaterRefractionTexture" }

        Pass 
        {
            Tags 
            { 
                "LightMode" = "ForwardBase"
            }

            Blend Off
            ZWrite On
            // Marks the pixels the 3D water drew (bit 7; WhitecapsSea shades only those on these tiles, not hulls below its
            // lifted sheet: a second, navy waterline on hulls, user 118-120).
            Stencil { Ref 128 WriteMask 128 Comp Always Pass Replace }
            ZTest LEqual
            Cull Off

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma multi_compile __ TERRAIN_ATMOSPHERE
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDBASE 1
            #define REFRACTION 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }

        Pass 
        {
            Tags { "LightMode" = "ForwardAdd" }

            Blend One One
            ZWrite Off
            ZTest LEqual

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdadd
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDADD 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }
    }

    SubShader
    {
        // Tessellation with Reflection but NO Refraction
        Lod 520

        Tags
        {
            "Queue" = "Geometry+100"
            "RenderType" = "Opaque"
        }
            
        Pass 
        {
            Tags 
            { 
                "LightMode" = "ForwardBase"
            }

            Blend Off
            ZWrite On
            // Marks the pixels the 3D water drew (bit 7; WhitecapsSea shades only those on these tiles, not hulls below its
            // lifted sheet: a second, navy waterline on hulls, user 118-120).
            Stencil { Ref 128 WriteMask 128 Comp Always Pass Replace }
            ZTest LEqual
            Cull Off

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma multi_compile __ TERRAIN_ATMOSPHERE
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDBASE 1
            #define REFLECTION 1
            #define WAVES 1
            #if UNDERWATER
                #undef REFLECTION
            #endif

            #include "VindNearWaterPass.cginc"

            ENDCG
        }

        Pass 
        {
            Tags { "LightMode" = "ForwardAdd" }

            Blend One One
            ZWrite Off
            ZTest LEqual

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdadd
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDADD 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }
    }
        
    SubShader
    {
        // Tessellation with NO Refraction OR Reflection
        Lod 510

        Tags
        {
            "Queue" = "Geometry+100"
            "RenderType" = "Opaque"
        }

        Pass 
        {
            Tags 
            { 
                "LightMode" = "ForwardBase"
            }

            Blend Off
            ZWrite On
            // Marks the pixels the 3D water drew (bit 7; WhitecapsSea shades only those on these tiles, not hulls below its
            // lifted sheet: a second, navy waterline on hulls, user 118-120).
            Stencil { Ref 128 WriteMask 128 Comp Always Pass Replace }
            ZTest LEqual
            Cull Off

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma multi_compile __ TERRAIN_ATMOSPHERE
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDBASE 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }

        Pass 
        {
            Tags { "LightMode" = "ForwardAdd" }

            Blend One One
            ZWrite Off
            ZTest LEqual

            CGPROGRAM

            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdadd
            #define WATER_NORMAL_MAPS_BLENDED 1   // build time (user): Juno's full ripple blending only, not its 3 modes
            #pragma multi_compile_fragment __ UNDERWATER
            #pragma shader_feature WATER_MOVEMENT_BI_DIRECTIONAL WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL WATER_MOVEMENT_OMNI_DIRECTIONAL
            #define SR_LIGHTING_HIGH 1   // build time (user): one lighting level, not Juno's 3 (its Low / Medium players get High here)
            //#pragma enable_d3d11_debug_symbols

            #pragma target 4.6
            #pragma only_renderers d3d11   // Windows only: the Mac (Metal) tessellation variants took over 30 min to build; NearWaves stays off where unsupported
            
            #define UNITY_PASS_FORWARDADD 1
            #define WAVES 1

            #include "VindNearWaterPass.cginc"

            ENDCG
        }
    }

    Fallback "VertexLit"
}
