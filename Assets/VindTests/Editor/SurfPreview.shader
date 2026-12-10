// Editor-only preview of candidate surf designs (WaterBench -benchSurf): Vind/NearWater's first pass with the surf replaced by
// SurfDesigns.cginc (_VindSurfDesign 1-3; 0 = the current surf). Not part of the mod; delete with VindTests.
Shader "Hidden/Vind/NearWaterSurfPreview"
{
    Properties
    {
        [NoScaleOffset] _WaveNormalMap("Wave Normal Map", 2D) = "bump" {}
        [NoScaleOffset] _WaveNormalMap2("Wave Normal Map 2", 2D) = "bump" {}
        _MaxTransparencyDepth("Max Transparency Depth", Float) = 15
        _RefractionDistortionStrength("Refraction Distortion Strength", Range(0.0, 4.0)) = 2
        _ReflectionDistortionStrength("Reflection Distortion Strength", Range(0.0, 100.0)) = 20
        _FresnelBias("Fresnel Bias", Range(0.0, 1.0)) = 0.2
        _FoamColor("Foam Color", Color) = (1,1,1,1)
        _FoamDepthInverse("Foam Depth Inverse", Float) = 0.5
        _TessellationEdgeLength("Tessellation Edge Length", Range(2, 100)) = 50
        _WaveAmplitude("Wave Amplitude", Range(0, 100)) = 0
        _WaveLength("Wave Length", Range(1, 1000)) = 25
        _WaveSpeed("Wave Speed", Range(0, 100)) = 1
        _MaxDisplacementDist("MaxDisplacementDist", Range(0, 100000)) = 2000
        _WaveTime("WaveTime", Range(-50, 50)) = 0
        _WaveOffset("_WaveOffset", Vector) = (0, 0, 0)
        _VindSurfDesign("Surf design", Float) = 0
    }

    SubShader
    {
        Tags { "IgnoreProjector" = "True" "Queue" = "Transparent-50" "RenderType" = "Transparent" }

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            Blend Off
            ZWrite On
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vertTess
            #pragma fragment frag
            #pragma hull hull
            #pragma domain domain
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #pragma target 4.6
            #pragma only_renderers d3d11
            #define WATER_NORMAL_MAPS_BLENDED 1
            #define WATER_MOVEMENT_BI_DIRECTIONAL 1
            #define SR_LIGHTING_HIGH 1
            #define UNITY_PASS_FORWARDBASE 1
            #define REFRACTION 1
            #define REFLECTION 1
            #define WAVES 1
            #define VIND_SURF_PREVIEW 1
            #include "Assets/Scripts/Water/Shader/VindNearWaterPass.cginc"
            ENDCG
        }
    }
}
