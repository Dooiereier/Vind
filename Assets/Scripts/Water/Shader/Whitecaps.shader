// Whitecap layer, drawn over each of Juno's sea tiles right after the water (see WhitecapLayer.cs).
// Specks (breaking crests), wave lines and wind patches. A close-up sun-lit wave texture with foam on its crests was tried and
// removed (user: did not like the close-up waves). No overall paler tone (user: that looked wrong).
// Coordinates: metres in a tangent frame (east, north, up) at an anchor point fixed to the planet surface near the camera,
// so the pattern stays put on the sea. The wind direction picks two of 12 fixed pattern directions and cross-fades them,
// so a turning wind never slides the pattern. Far away the specks grow so they stay a few pixels wide.
Shader "Weather/Whitecaps"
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

        // Pass 1: swell and wind patches as a darker / lighter version of Juno's own water colour underneath
        // (multiply x2: output 0.5 = unchanged). Painted light and dark colours looked like brush strokes (user).
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            Blend DstColor SrcColor

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragSeaD
            #pragma target 5.0
            ENDCG
        }

        // Pass 2: specks (whitecaps) over it, normal see-through blending.
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragD
            #pragma target 5.0
            ENDCG
        }

        // Pass 3: half-res wave pattern (Graphics.Blit into a half-size texture before each camera renders). Utility passes
        // carry their own LightMode and are switched off on the drawing material: Graphics.DrawMesh draws every pass, and
        // these painted the sea tiles solid yellow (user).
        Pass
        {
            Tags { "LightMode" = "VindUtility" }
            ZWrite Off
            ZTest Always
            Cull Off
            Blend Off

            CGPROGRAM
            #pragma vertex vertPattern
            #pragma fragment fragPattern
            #pragma target 4.0
            ENDCG
        }

        // Pass 4: roughness cache bake (Graphics.Blit into the near / far roughness maps).
        Pass
        {
            Tags { "LightMode" = "VindUtility" }
            ZWrite Off
            ZTest Always
            Cull Off
            Blend Off

            CGPROGRAM
            #pragma vertex vertPattern
            #pragma fragment fragBake
            #pragma target 4.0
            ENDCG
        }
    }
}
