// Vind sea pass and whitecaps in one draw (Settings > Performance "One-pass drawing", experimental). Code: WhitecapsCommon.cginc.
Shader "Weather/WhitecapsOne"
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
            Blend One SrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragOneD
            #pragma target 5.0
            ENDCG
        }
    }
}
