// Volken's cloud-shadow map, contract v1 (CloudShadowLink.cs): VindCloudSun(world) = sun transmittance R at the sea-level point
// under a world position, 1 = full sun. 1 when Vind's setting is off, Volken is absent or its maps are not valid this frame.
#ifndef VOLKEN_CLOUD_SHADOW_INCLUDED
#define VOLKEN_CLOUD_SHADOW_INCLUDED

float _VindCloudShadow;            // Vind: "Dim sun reflection in cloud shadows" on and the map asked for (CloudShadowLink)
float _VolkenCloudShadowValid;     // Volken: 1 = maps valid this frame (never set without Volken: 0)
Texture2D _VolkenCloudShadowNear;  // RGHalf, R = transmittance
Texture2D _VolkenCloudShadowFar;
float4 _VolkenCloudShadowNearRect; // xy centre, z half size (m on the map plane), w 1/z; z = 0: absent
float4 _VolkenCloudShadowFarRect;
float4 _VolkenCloudShadowCentre;   // xyz planet centre (world), w sea-level radius
float4 _VolkenCloudShadowAxis;
float4 _VolkenCloudShadowEast;
float4 _VolkenCloudShadowNorth;
SamplerState sampler_linear_clamp; // Unity's inline sampler

float VindCloudSun(float3 world)
{
    [branch] if (_VindCloudShadow * _VolkenCloudShadowValid < 0.5)
    {
        return 1;
    }

    // Gnomonic map plane (metres), as Volken's own maps.
    float3 d = normalize(world - _VolkenCloudShadowCentre.xyz);
    float c = dot(d, _VolkenCloudShadowAxis.xyz);
    [branch] if (c <= 0)
    {
        return 1;
    }

    float2 m = _VolkenCloudShadowCentre.w * float2(dot(d, _VolkenCloudShadowEast.xyz), dot(d, _VolkenCloudShadowNorth.xyz)) / c;
    // Far tile (fades to 1 at its own edge, by Volken); outside it or absent: full sun.
    float2 uvF = 0.5 + 0.5 * (m - _VolkenCloudShadowFarRect.xy) * _VolkenCloudShadowFarRect.w;
    bool inF = _VolkenCloudShadowFarRect.z > 0 && all(abs(uvF - 0.5) < 0.5);
    float tFar = inF ? _VolkenCloudShadowFar.SampleLevel(sampler_linear_clamp, uvF, 0).r : 1;
    // Near tile over it, blended in over its outer 10 % (not faded by Volken).
    float2 uvN = 0.5 + 0.5 * (m - _VolkenCloudShadowNearRect.xy) * _VolkenCloudShadowNearRect.w;
    float e = max(abs(uvN.x - 0.5), abs(uvN.y - 0.5)) * 2;
    float w = _VolkenCloudShadowNearRect.z > 0 ? saturate((1 - e) / 0.1) : 0;
    float tNear = w > 0 ? _VolkenCloudShadowNear.SampleLevel(sampler_linear_clamp, uvN, 0).r : 1;
    float t = saturate(lerp(tFar, tNear, w));
    return t == t ? t : 1;   // NaN guard
}

#endif
