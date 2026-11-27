// Vind sea pass alone (no whitecaps or surf this frame: one draw per sea tile instead of two). Code: WhitecapsCommon.cginc.
Shader "Weather/WhitecapsSea"
{
    Properties
    {
        _NoiseTex ("Noise lattice (set from code)", 3D) = "" {}
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+101" "RenderType" = "Transparent" "IgnoreProjector" = "True" }

        CGINCLUDE
            #include "WhitecapsCommon.cginc"
        ENDCG

        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            Blend DstColor SrcColor

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragSea
            #pragma target 4.0
            ENDCG
        }
    }
}
