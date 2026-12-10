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
            Stencil { Ref 128 ReadMask 128 Comp [_VindStencilComp] }   // 3D-water tiles: only where that water drew (VindNearWater.shader)

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragSeaD
            #pragma target 5.0
            ENDCG
        }
    }
}
