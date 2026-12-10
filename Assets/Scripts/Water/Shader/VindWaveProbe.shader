// Boat physics (BoatWaves.cs): Vind's 3D wave displacement (VindDisplacement, the same code the near water draws with) on a
// 32 x 32 grid around each floating craft (up to 16 stacked upwards, one block per craft), read back by the CPU. Each texel:
// x height, y east shift, z north shift (m), w 1; blocks past _ProbeCount stay 0.
Shader "Vind/WaveProbe"
{
    SubShader
    {
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off

            CGPROGRAM

            #pragma vertex vertProbe
            #pragma fragment fragProbe
            #pragma target 4.6
            #pragma only_renderers d3d11

            #define WAVES 1
            #define VIND_PROBE 1
            #include "VindNearWaterPass.cginc"

            #define PROBE_N 32
            #define PROBE_SLOTS 16
            float4 _ProbeOrigins[PROBE_SLOTS];   // per craft: world point of texel (0, 0), on the flat sea
            float4 _ProbeStepXs[PROBE_SLOTS];    // world step per texel east
            float4 _ProbeStepYs[PROBE_SLOTS];    // world step per texel north
            float _ProbeCount;                   // craft in this pass

            struct ProbeV2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            ProbeV2f vertProbe(float4 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                ProbeV2f o;
                o.pos = UnityObjectToClipPos(vertex);
                o.uv = uv;
                return o;
            }

            float4 fragProbe(ProbeV2f i) : SV_Target
            {
                float row = floor(i.uv.y * PROBE_N * PROBE_SLOTS);
                int slot = (int)floor(row / PROBE_N);
                [branch] if (slot >= _ProbeCount)
                {
                    return 0;
                }

                float2 cell = float2(floor(i.uv.x * PROBE_N), row - slot * PROBE_N);
                float3 p = _ProbeOrigins[slot].xyz + _ProbeStepXs[slot].xyz * cell.x + _ProbeStepYs[slot].xyz * cell.y;
                float3 pe, pn;
                float3 d = VindDisplacement(p, pe, pn);
                return float4(dot(d, _VindUp.xyz), dot(d, _VindEast.xyz), dot(d, _VindNorth.xyz), 1);
            }

            ENDCG
        }
    }
}
