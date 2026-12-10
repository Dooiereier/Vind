#ifndef SRSTANDARDWATER_INCLUDED
#define SRSTANDARDWATER_INCLUDED


#define SRSTANDARD_WATER 1

#if WATER_NORMAL_MAPS_BLENDED
    #define DISTANCE_BLENDED_TEXTURES 1
    #undef DISTANCE_BLENDED_TEXTURES_FAST
#elif WATER_NORMAL_MAPS_BLENDED_FAST
    #define DISTANCE_BLENDED_TEXTURES 1
    #define DISTANCE_BLENDED_TEXTURES_FAST 1
#else
    #undef DISTANCE_BLENDED_TEXTURES
    #undef DISTANCE_BLENDED_TEXTURES_FAST
#endif

#if !defined(WATER_MOVEMENT_BI_DIRECTIONAL) && \
    !defined(WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL) && \
    !defined(WATER_MOVEMENT_OMNI_DIRECTIONAL)
    #define WATER_MOVEMENT_BI_DIRECTIONAL 1
#endif


static const float TangentEpsilon = 0.0001;

sampler2D _WaveNormalMap;
sampler2D _WaveNormalMap2;

#if REFLECTION || REFRACTION

    half _FresnelBias;

    #if REFLECTION
        sampler2D _WaterReflectionTexture;
        float4 _WaterReflectionTexture_TexelSize;
        half _ReflectionDistortionStrength;
        half _IsUnderWater;
    #endif

    #if REFRACTION
        sampler2D _LastCameraDepthTexture;
        sampler2D _WaterRefractionTexture;
        half _RefractionDistortionStrength;
        half _MaxTransparencyDepth;
        half3 _FoamColor;
        half _FoamDepthInverse;
    #endif

#endif

#if WAVES
    // Vind real-waves step 3 (NearWaves.cs): wind waves from the live-wave height maps (LiveWaves.compute Displace: x = sideways
    // east, y = height, z = sideways north, metres) plus the swell as three Gerstner waves (SwellWaves.cs), in the anchor frame
    // (x east, y north, z up); faded out by distance from the camera, Juno's own sine waves faded in instead.
    // Each wind tile's turned 1.37x copy has maps of its own (B), timed for its size (LiveWaves.CopyTime): read from one tile's
    // maps it ran 17 % fast (user). Shared samplers (16 per stage on d3d11).
    Texture2D _VindDisp0, _VindDisp1, _VindDisp0B, _VindDisp1B;
    SamplerState sampler_linear_repeat;   // Unity's inline sampler (a texture's own sampler failed where the compiler dropped that texture)
    sampler2D _VindCoastFetch;     // Vind coast map: R wind fetch, G swell shelter, km
    // Live-wave normal maps (a = x, g = y, b = z) of the fine / medium tile; one sampler for both (16 per stage on d3d11).
    Texture2D _VindNorm0;
    SamplerState sampler_VindNorm0;
    float _VindDetail;             // strength of that detail (Live wave strength)
    sampler3D _VindNoiseTex;       // the sea layer's noise texture
    sampler2D _VindCoastMap;       // coast map: G swell delay, BA its gradient
    float4 _VindSea;               // x: sea shape (choppy), y: 1 = realistic speeds, z: coast effect, w: calm drift (m)
    float4 _VindFoam;              // x: white share of the sea (the sea layer's Monahan coverage), y: fully grown wind-sea Hs, m; z: wind travel angle (rad, anchor frame)
    float _VindTessNear;           // tessellation edge length near the camera (Juno's own further out)
    float4 _VindQuality;           // Water quality (NearWaves): x max cuts per edge, y fine-tile displacement reach m, z off-screen patch margin m (0 = no culling), w highest crest m (NearWaves.MaxCrest)
    float _VindBlotchTest;         // TEMPORARY Blotch test (dev): 1 no detail patches, 2 no copy mix, 3 no medium tile, 4 no 3D-wave tilt, 5 no coast distance, 6 no lee / fetch
    float4x4 _VindWorldToAnchor;
    float4 _VindEast, _VindNorth, _VindUp;   // anchor axes in world
    float _VindSeaRadius;          // m: sea level's distance from the planet centre (reflection read at the flat sea, ApplyWaterEffects)
    float4 _VindLen;               // x, y: wind tile sizes, m; z: sideways (choppy) share of the wind waves; w: 1 / sqrt(medium tile's height share)
    float4 _VindFade;              // x: full waves up to, y: flat from (m from the camera); z: 1 = Vind waves on; w: 0-1 eased to Juno's glare and sky reflection (hand-over height, NearWaves.VindAtHeight)
    float4 _VindSwell;             // x: travel angle (rad, anchor frame), y: length, m; z: amplitude per unit strength, m; w: time, s
    float4 _VindCoast;             // xy: coast map origin, z: size, m; w: 1 = coast map on
    #define VIND_REFL_DISTORT 20    // reflection distortion x (1 + this x roughness), roughness 0.8 at 7.8 m/s (Juno's: ~5 px per unit slope)
    #define VIND_REFL_STREAK 14     // reflection streak length x roughness, in Juno's distortion units (~5 px each)
    #define VIND_REFL_FADE 0.3      // crisp reflection strength taken off at full roughness
    #define VIND_REFL_SUN_RING 0.40 // mirrored sun under cloud: tan of the ring's radius (~22 degrees, outside its glow) where the sky around it is read
    float4 _VindMinWave;           // leftover waves: x real wind, y live-wave spectrum wind, z / w least wind near coasts / far out, m/s
    sampler2D _VindLandMask;       // Vind land map (LandMask.cs): B distance to land, km
    float4 _VindLandOrigin;        // xy corner, z size (0 = no map), anchor-frame m
    #define VIND_OFFSHORE_START 0.5 // km from land: leftover-wave ramp (NearWaves.OffshoreStartKm / OffshoreFullKm)
    #define VIND_OFFSHORE_FULL 8
    float4 _VindLee;               // x: grown fetch, m; y: swell shadow end, m
    Texture2D _VindNorm1;
    Texture2D _VindNorm0B, _VindNorm1B;   // the turned copies' normal maps (sampler_VindNorm0)
    Texture2D _VindNorm2;          // small tile (8 m, ripples shorter than the fine tile shows; LiveWaves tile 2), near the camera
    float4 _VindSmall;             // x: small tile size, m (0 = none); y: fine foam map size (texels)
    Texture2D _VindFoam0;          // lasting foam of the fine / medium tile (LiveWaves.FoamMap: r lasting, g breaking now)
    Texture2D _VindFoam1, _VindFoam0B, _VindFoam1B;   // B: the turned copies' foam
    float _VindCopyRes;            // B maps' size against the tile's: 0.5 (own half-size maps), 1 (the tile's own, test switch off)
    float4 _VindFoamSim;           // x: 1 = the foam maps are there; y, z: fine / medium lasting-foam level for its share; w: medium map size (texels)
    float4 _VindCaps;              // x: Whitecap brightness slider, y: Distant whitecaps slider 0..1, z: whitecap size factor
    float4 _VindSurf;              // x: Surf slider, y: surf height, m (swell and wind waves); z / w: swell / wind-wave share
    float4 _VindBench;             // frame-time benches only (WaterBenchmark, VindTests): 1 skips x far wave texture, y near whitecaps, z leftover-wave ramp, w surf
    float _VindRipple;             // 1 = Juno's ripples on (Juno ripples setting), 0 = off: how much of their look to stand in for
    // Share of the waves' extra sky reflection kept (0 = averages to flat water, Water quality Off's blue; 1 = the full,
    // greyer raise). Kept in step with SEA_SKY_LIFT (WhitecapsCommon.cginc); user: blue rather than grey, in between at most.
    #define VIND_SKY_LIFT 0.0
    #define VIND_COPY_TURN 0.2     // rad (11.5 deg): the second copy of each wind tile; 26 deg made its crests catch the light
                                   // differently from the first, rough and smooth patches with outlines (user, 100)
#endif

#if WAVES
    half _TessellationEdgeLength;
    half _WaveAmplitude;
    half _WaveLength;
    half _WaveSpeed;
    half _MaxDisplacementDist;
    float _WaveTime;
    float3 _WaveOffset;
#endif


// The lighting-quality keywords are fragment-only (VindNearWater.shader, build time); the other stages get a stand-in so
// Juno's "Lighting Method Not Specified" check passes. Only the fragment stage uses the lighting method.
#if !defined(SR_LIGHTING_NONE) && !defined(SR_LIGHTING_LOW) && !defined(SR_LIGHTING_MEDIUM) && !defined(SR_LIGHTING_HIGH)
    #define SR_LIGHTING_LOW 1
#endif
#include "Assets/ModTools/Content/Shaders/SrStandardConstants.cginc"
#include "Assets/ModTools/Content/Shaders/SrStandardShaderData.cginc"
#include "Assets/ModTools/Content/Shaders/Sr2ShaderStructures.cginc"
#include "Assets/ModTools/Content/Shaders/SrStandardEffects.cginc"
#include "Assets/ModTools/Content/Shaders/Utils.cginc"
#include "VolkenCloudShadow.cginc"


// This combines ComputeNonStereoScreenPos and ComputeGrabScreenPos,
// storing the screenpos.y in the z-component (the original z is lost).
inline float4 ComputeCombinedScreenPosAndGrapPassPos(float4 pos) 
{
    #if UNITY_UV_STARTS_AT_TOP
    float scale = -1.0;
    #else
    float scale = 1.0;
    #endif

    float4 o = pos * 0.5f;
    o.xyz = float3(o.x, o.y * scale, o.y * _ProjectionParams.x) + o.w;
    o.w = pos.w;

    return o;
}

inline float2 RotateUV(float2 value)
{
    return float2(value.y, 1 - value.x);
}

inline fixed2 GetWaveNormal(sampler2D tex, float2 uv)
{
    // Note: This is intentionally not properly unpacking the normal.
    // We ignore the z component and skip the 2x - 1 modification
    // to save some work as this is handled elsewhere and is more optimized.
    #if defined(UNITY_NO_DXT5nm)
        return tex2D(tex, uv).rg;
    #else
        fixed4 n = tex2D(tex, uv);
        n.x *= n.w;
        return n.xy;
    #endif
}

inline half Fresnel(half3 viewVector, half3 worldNormal, half bias)
{
    half facing = saturate(1.0 - dot(viewVector, worldNormal));
    return saturate(bias + ((1.0 - bias) * facing * facing * facing));
}

#if REFRACTION
inline float GetDepth(float4 uvs, float fragDepth, half fade, half maxDepth)
{
    float depth = tex2Dproj(_LastCameraDepthTexture, UNITY_PROJ_COORD(uvs)).r;
    return lerp(LinearEyeDepth(depth) - fragDepth, maxDepth, fade);
}
inline void GetDepths(float4 uv, float4 uvDistorted, float fragDepth, half fade, half maxDepth, out float minDepth, out float undistortedDepth)
{
    float depth1 = tex2Dproj(_LastCameraDepthTexture, UNITY_PROJ_COORD(uv)).r;
    float depth2 = tex2Dproj(_LastCameraDepthTexture, UNITY_PROJ_COORD(uvDistorted)).r;

    #if UNITY_REVERSED_Z
        float depth = max(depth1, depth2);
    #else
        float depth = min(depth1, depth2);
    #endif

    minDepth = lerp(LinearEyeDepth(depth) - fragDepth, maxDepth, fade);
    undistortedDepth = LinearEyeDepth(depth1) - fragDepth;
}
#endif

inline half4 ApplyWaterEffects(v2f INPUT, fixed3 normal, half4 fragColor, float3 pixelDir, float pixelDist, out half3 indirectSpecular)
{
    indirectSpecular = 0;

    #if !REFRACTION && !REFLECTION

        return float4(fragColor.rgb, 1);

    #else 
    
        // Extract values packed in other places... see comments in vertex shader
        float fragDepth = INPUT.worldPosition.w;
        float4 screenPos = float4(INPUT.screenGrabPos.xz, 0, INPUT.screenGrabPos.w);

        #if REFRACTION

            half maxTransparencyDepth = _MaxTransparencyDepth * INPUT.uv3.y;
            half maxTransparencyDepthInverse = 1.0 / maxTransparencyDepth;

            // Calculate the UVs by distorting the screen position based on the fragment normal
            half2 refractionDistortion = normal.xy * _RefractionDistortionStrength;
            float4 refractionDistortionUVs = float4(screenPos.xy + refractionDistortion, screenPos.zw);

            // Calculate the depth fade so we can fade the depth to its maximum value before reaching the near camera far clip plane
            float depthFade = fragDepth * _ProjectionParams.w;

            // Calculate the depth for both the distorted and non-distorted fragment
            float minDepth;
            float undistortedDepth;
            GetDepths(screenPos, refractionDistortionUVs, fragDepth, depthFade, maxTransparencyDepth, minDepth, undistortedDepth);
            #if WAVES
                // Juno's depth texture holds the water flat: above it a raised crest read as very shallow (see-through, shallow
                // foam: pale patches), troughs below it as deep (user: "white shade", dark blobs with sharp edges). The water
                // depth to the sea floor kept per vertex (raised with the waves) is the floor for both, but never more than the
                // highest crest (+ 0.3 m) above Juno's own per-pixel depth: blended between vertices 20-40 m apart, it read the
                // shore strip as metres deep, so the water there was solid and sky-lit instead of Juno's see-through shallows, a
                // pale rim along every coast from high up (user 299 / 304; gone with Water quality Off).
                [branch] if (_VindFade.z > 0.5)
                {
                    float crestAllow = _VindQuality.w + 0.3;
                    minDepth = max(minDepth, min(INPUT.vertColor.a, minDepth + crestAllow));
                    undistortedDepth = max(undistortedDepth, min(INPUT.vertColor.a, undistortedDepth + crestAllow));
                }
            #endif
    
            // Fade the refraction strength as we get closer to the surface
            half2 distortionWithFade = refractionDistortion * saturate(minDepth * maxTransparencyDepthInverse);

            // Calculate the UVs for the refraction and depth textures using the faded distortion
            float4 distortionFadeGrabpassUVs = float4(INPUT.screenGrabPos.xy + distortionWithFade, INPUT.screenGrabPos.zw);
            float4 distortionFadeUVs = float4(screenPos.xy + distortionWithFade, screenPos.zw);
        
            // Sample the grabpass texture to get the refraction color
            half3 refraction = tex2Dproj(_WaterRefractionTexture, UNITY_PROJ_COORD(distortionFadeGrabpassUVs)).rgb;
    
            // Calculate the water depth at this distorted fragment
            float depth = GetDepth(distortionFadeUVs, fragDepth, depthFade, maxTransparencyDepth);
            #if WAVES
                depth = _VindFade.z > 0.5 ? max(depth, min(INPUT.vertColor.a, abs(depth) + _VindQuality.w + 0.3)) : depth;
            #endif

            // Small hack to partially fix depth for water behind craft parts.
            // If craft is above water, distorted UV could sample craft position and get a negative depth.
            // This acts as if the water was at zero depth, making distorted water around above water craft parts look strange.
            // We hack around this by flipping the sign of the depth. 
            // The problem still occurs near the surface but begins to disappear the further above surface the craft parts are. 
            // Increasing the transparency depth will counteract some of this hacky fix.
            // To properly fix the issue, we might need to use 2 depth buffers, one before and one after craft rendering.
            depth *= sign(depth);
    
            // Calculate transparency strength, fading it out based on depth
            half transparencyDepthFade = saturate(depth * maxTransparencyDepthInverse);
            half transparencyStrength = INPUT.uv3.z - (INPUT.uv3.z * transparencyDepthFade * transparencyDepthFade);

            // Calculate the final refraction color
            half3 finalRefraction = lerp(fragColor.rgb, refraction, transparencyStrength).xyz;

        #else

            half3 finalRefraction = fragColor;

        #endif
            
        #if REFLECTION

            // Calculate the UVs by distorting the screen position based on the fragment normal
            half reflectionDistortionStrength = _WaterReflectionTexture_TexelSize.xy * (max(10, fragDepth) * _ReflectionDistortionStrength);
            half2 reflectionDistortion = normal.xy * reflectionDistortionStrength;
            float4 reflectionBase = screenPos;
            #if WAVES
                // Juno's mirror image is made for the flat sea: a crest raised by metres read it at its own raised spot, so the
                // craft's reflection was smeared and shifted away (user, 102). Read where the point lies on the flat sea instead
                // (height from the anchor frame: plain float near the camera, no planet-sized numbers).
                [branch] if (_VindFade.z > 0.5 && _VindSeaRadius > 0)
                {
                    float3 a = mul(_VindWorldToAnchor, float4(INPUT.worldPosition.xyz, 1)).xyz;
                    float h = a.z + dot(a.xy, a.xy) / (2 * _VindSeaRadius);
                    float3 up = normalize(INPUT.worldPosition.xyz - _planetCenter.xyz);
                    float4 flatScreen = ComputeScreenPos(UnityWorldToClipPos(INPUT.worldPosition.xyz - up * h));
                    reflectionBase = float4(flatScreen.xy, screenPos.z, flatScreen.w);
                }
            #endif
            #if WAVES
                // Wind roughens the mirror (user: a craft's reflection stayed a clean mirror image at 28 km/h): from 2 m/s real
                // wind (full from ~4.5) the distortion grows with the Cox-Munk rms slope against 2 m/s', and the reflection is
                // read as a short streak toward the viewer (4 taps averaged), so it breaks into soft streaks instead of sharp,
                // flickering fragments; calm sea as before (one tap). VIND_REFL_*: tuned on WaterBench pictures.
                float reflRough = 0;
                [branch] if (_VindFade.z > 0.5)
                {
                    float rw = max(_VindMinWave.x, 0);
                    reflRough = smoothstep(2, 4.5, rw) * (sqrt((0.003 + 0.00512 * rw) / 0.01324) - 1);   // 0 calm, 0.8 at 7.8 m/s, 1 at 10
                    reflectionDistortion *= 1 + VIND_REFL_DISTORT * reflRough;
                }
            #endif
            float4 reflectionDistortionUVs = float4(reflectionBase.xy + reflectionDistortion, reflectionBase.zw);

            // Sample the reflection texture
            half3 reflection = tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs)).rgb;
            #if WAVES
                [branch] if (reflRough > 0.001)
                {
                    float2 dir = reflectionDistortion / max(length(reflectionDistortion), 1e-6);
                    float2 streak = float2(0.3 * dir.x, 1) * (VIND_REFL_STREAK * reflRough * _WaterReflectionTexture_TexelSize.y * max(10, fragDepth) * _ReflectionDistortionStrength);
                    // Tap spacing jittered per pixel (fixed on screen, so no flicker): 4 even taps showed as stepped ghost copies.
                    float2 pix = reflectionBase.xy / max(reflectionBase.w, 1e-6) * _ScreenParams.xy;
                    float j = 0.5 * (frac(52.9829189 * frac(dot(pix, float2(0.06711056, 0.00583715)))) - 0.5);
                    reflection = 0.25 * (tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs + float4((-0.75 + j) * streak, 0, 0))).rgb
                                       + tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs + float4((-0.25 + j) * streak, 0, 0))).rgb
                                       + tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs + float4((0.25 + j) * streak, 0, 0))).rgb
                                       + tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs + float4((0.75 + j) * streak, 0, 0))).rgb);
                }
            #endif

            // The sun in Juno's mirrored sky (its disc and glow: the reflection camera sees no Volken clouds) under Volken's
            // cloud shadow (VolkenCloudShadow.cginc): within ~12-16 degrees of the sun's mirror direction, the part brighter than
            // the sky around it is blended to that sky's colour, fully below R 0.5, easing to none at R 1. The sky around: the
            // middle two (by brightness) of 4 reads on a ~22 degree ring (VIND_REFL_SUN_RING). Never darker than that sky.
            // Rejected: against the ambient light (black oval, user 307); darkest ring read (it caught the ship's reflection:
            // dark ship copies, user 309); a ring inside the glow and brightness-only scaling (brown disc); a cut of only
            // (1 - R) (the sun's huge excess left white specks).
            #if WAVES
            [branch] if (_VindCloudShadow * _VolkenCloudShadowValid > 0.5)
            {
                float3 sunDir = GetLightDirection(INPUT.worldPosition.xyz);
                float cone = smoothstep(0.9613, 0.9781, dot(reflect(pixelDir, INPUT.worldNormal), sunDir));
                float cut = cone > 0 ? cone * (1 - smoothstep(0.5, 1, VindCloudSun(INPUT.worldPosition.xyz))) : 0;
                [branch] if (cut > 0.001)
                {
                    const float3 lw = float3(0.299, 0.587, 0.114);
                    float2 uv = reflectionDistortionUVs.xy / max(reflectionDistortionUVs.w, 1e-6);
                    float ry = 0.5 * VIND_REFL_SUN_RING * unity_CameraProjection._m11;   // ring radius in UV (half screen heights)
                    float rx = ry * _ScreenParams.y / _ScreenParams.x;
                    float3 c0 = tex2Dlod(_WaterReflectionTexture, float4(uv + float2(rx, 0), 0, 0)).rgb;
                    float3 c1 = tex2Dlod(_WaterReflectionTexture, float4(uv - float2(rx, 0), 0, 0)).rgb;
                    float3 c2 = tex2Dlod(_WaterReflectionTexture, float4(uv + float2(0, ry), 0, 0)).rgb;
                    float3 c3 = tex2Dlod(_WaterReflectionTexture, float4(uv - float2(0, ry), 0, 0)).rgb;
                    float l0 = dot(c0, lw), l1 = dot(c1, lw), l2 = dot(c2, lw), l3 = dot(c3, lw);
                    float3 cLo = c0, cHi = c0;
                    float lLo = l0, lHi = l0;
                    if (l1 < lLo) { lLo = l1; cLo = c1; }
                    if (l2 < lLo) { lLo = l2; cLo = c2; }
                    if (l3 < lLo) { lLo = l3; cLo = c3; }
                    if (l1 > lHi) { lHi = l1; cHi = c1; }
                    if (l2 > lHi) { lHi = l2; cHi = c2; }
                    if (l3 > lHi) { lHi = l3; cHi = c3; }
                    float3 sky = 0.5 * (c0 + c1 + c2 + c3 - cLo - cHi);   // middle two: one odd read (the ship) cannot set it
                    float lum = dot(reflection, lw);
                    reflection = lerp(reflection, sky, cut * saturate((lum - dot(sky, lw)) / max(lum, 1e-4)));
                }
            }
            #endif

            // Hang on to the reflection texture sample. 
            // We will use it as the indirect specular lighting later, rather than using a reflection probe.
            indirectSpecular = reflection;
            #if ATMOSPHERE
                half atmosphereReflectionFade = 1 - saturate((_cameraHeightAtmosPercent - 0.1) * 5);
            #else
                half atmosphereReflectionFade = smoothstep(1.05, 1.02, length(_adjustedCameraPosition));
            #endif

            // Fade the reflection out at a distance
            half reflectionStrength = INPUT.uv3.x * (1 - _IsUnderWater) * (1 - saturate((fragDepth - 50000) * 0.00002)) * atmosphereReflectionFade;
            #if WAVES
                reflectionStrength *= 1 - VIND_REFL_FADE * saturate(reflRough);   // rough water mirrors less crisply (soft smear, not gone)
            #endif
    
            // Fade the reflection out at an angle based on texture strength to emulate waves making the water rough
            reflectionStrength *= pow(saturate(1.2 - Fresnel(-pixelDir, INPUT.worldNormal, 0)), 0.35 * _ReflectionDistortionStrength);
    
            indirectSpecular *= reflectionStrength;

            // Blend the reflection texture based on reflection strength
            half3 finalReflection = lerp(fragColor.rgb, reflection, reflectionStrength).xyz;

        #else

            half3 finalReflection = fragColor;

        #endif

        // Blend between refraction and reflection based on the fresnel (unless we are underwater)
        #if UNDERWATER
            half4 finalColor = half4(finalRefraction, 1);
        #else
            half fresnel = Fresnel(-pixelDir, INPUT.worldNormal, _FresnelBias);
            #if WAVES
                // Energy-conserving: Fresnel is convex in the tilt, so the waves and their detail raised the average reflection
                // and the sea looked paler and greyer than with Water quality Off (user, 67 / 68 against 69; a stand-in tilt for
                // Juno's ripples added more). Only the odd part of the tilt is kept: flat water's Fresnel plus half the
                // difference between this normal and its mirror image about the level normal, so faces still go light and
                // dark but average to flat water at every view angle and height.
                [branch] if (_VindFade.z > 0.5)
                {
                    float3 levelN = normalize(INPUT.worldPosition.xyz - _planetCenter);
                    float3 mirrorN = normalize(2 * dot(INPUT.worldNormal, levelN) * levelN - INPUT.worldNormal);
                    float even = saturate(Fresnel(-pixelDir, levelN, _FresnelBias) + 0.5 * (fresnel - Fresnel(-pixelDir, mirrorN, _FresnelBias)));
                    fresnel = lerp(lerp(even, fresnel, VIND_SKY_LIFT), fresnel, _VindFade.w);
                }
            #endif
            half4 finalColor = half4(lerp(finalRefraction, finalReflection, fresnel), 1);
        #endif
            
        // Apply foam to the final color.
        // We can only do this if refraction is enabled as it gives us the depth information necessary to apply foam.
        #if REFRACTION
            undistortedDepth = max(0, undistortedDepth);
            half foamStrength = undistortedDepth < 0 ? 0 : (INPUT.uv3.w * (1 - saturate(undistortedDepth * _FoamDepthInverse)));
            half3 foam = _FoamColor * ((foamStrength * foamStrength * (1.0 - depthFade)));
            finalColor.rgb += foam;
        #endif

        return finalColor;

    #endif
}

#if WAVES

    float TessellationEdgeFactor(float3 p0, float3 p1) {

        float edgeLength = distance(p0, p1);

        float3 edgeCenter = (p0 + p1) * 0.5;
        float viewDistance = distance(edgeCenter, _WorldSpaceCameraPos);

        // Vind: finer near the camera (2-5 m wave detail), Juno's own edge length beyond the 3D waves.
        float vindEdge = lerp(_VindTessNear, _TessellationEdgeLength, _VindFade.z > 0.5 ? smoothstep(_VindFade.y, _VindFade.y + 1000, viewDistance) : 1);
        // At most _VindQuality.x cuts per edge (higher only cut the patches under the camera finer; same picture, WaterBench).
        // Counting cuts by the edge's length on screen instead was 3-5 ms slower at 2 m and 300 m (WaterBench), not used.
        float factor = edgeLength * _ScreenParams.y / (vindEdge * viewDistance);
        return _VindFade.z > 0.5 ? min(factor, _VindQuality.x) : factor;
    }

    // True when the whole patch, grown by the largest wave movement, lies outside one side of the view (left, right, bottom, top).
    bool VindPatchOffScreen(float3 p0, float3 p1, float3 p2)
    {
        float m = -_VindQuality.z;
        [unroll] for (int i = 0; i < 4; i++)
        {
            float4 pl = unity_CameraWorldClipPlanes[i];
            if (dot(pl.xyz, p0) + pl.w < m && dot(pl.xyz, p1) + pl.w < m && dot(pl.xyz, p2) + pl.w < m)
            {
                return true;
            }
        }

        return false;
    }

    TessellationFactors MyPatchConstantFunction(InputPatch<TessellationControlPoint, 3> patch) {

        float3 p0 = mul(unity_ObjectToWorld, patch[0].vertex).xyz;
        float3 p1 = mul(unity_ObjectToWorld, patch[1].vertex).xyz;
        float3 p2 = mul(unity_ObjectToWorld, patch[2].vertex).xyz;

        TessellationFactors f;
        // Patches off screen are dropped (factor 0) before any vertex is made.
        if (_VindFade.z > 0.5 && _VindQuality.z > 0 && VindPatchOffScreen(p0, p1, p2))
        {
            f.edge[0] = f.edge[1] = f.edge[2] = f.inside = 0;
            return f;
        }

        f.edge[0] = TessellationEdgeFactor(p1, p2);
        f.edge[1] = TessellationEdgeFactor(p2, p0);
        f.edge[2] = TessellationEdgeFactor(p0, p1);
        f.inside = (TessellationEdgeFactor(p1, p2) + TessellationEdgeFactor(p2, p0) + TessellationEdgeFactor(p0, p1)) * (1 / 3.0);

        return f;
    }

    TessellationControlPoint vertTess(vertInput v) {
        return CreateTessellationControlPoint(v);
    }

    float GetWaveOffset(float3 samplePos, float waveReduction)
    {
            const float TwoPI = UNITY_PI * 2;
            float k = TwoPI / _WaveLength; 
            float speedTimesTime = _WaveSpeed * _WaveTime;

            float xOffset = sin(k * (samplePos.x - speedTimesTime));
            float yOffset = sin(k * (samplePos.y - speedTimesTime));
            float zOffset = sin(k * (samplePos.z - speedTimesTime));
            float waveOffset = _WaveAmplitude * (xOffset + yOffset + zOffset);

            waveOffset *= waveReduction;

            return waveOffset;
    }

    float3 GetSamplePos(float3 framePos)
    {
        return framePos - _WaveOffset;
    }

    void AdjustWaveNormals(float waveOffset, float waveReduction, float3 originalWorldVertPos, float3 samplePos, inout float3 worldNormal, inout float4 biTangent, inout float4 tangent)
    {
        // Current issues with this method:
        // 1. For small waves, the normals don't make enough visual difference, and we can't make large waves due to the water reflection plane, and quad seams between differing LOD levels.
        // 2. The lerping between original/modified bi/tangent vectors is visually apparent.

        const float normalOffset = .1;
        
        // Calculate where the new vertex will be in world coordinates.
        float3 worldVert = originalWorldVertPos + worldNormal * waveOffset;

        // Using the original tangent/bitangent, sample two points' wave offsets along those vectors to create approximate vertex neighbors to allow 
        // estimating the correct normal.
        float3 bitangentNeighbor = samplePos + biTangent.xyz * normalOffset;
        waveOffset = GetWaveOffset(bitangentNeighbor, waveReduction);
        bitangentNeighbor += worldNormal * waveOffset;

        float3 tangetNeighbor = samplePos + tangent.xyz * normalOffset;
        waveOffset = GetWaveOffset(tangetNeighbor, waveReduction);
        tangetNeighbor += worldNormal * waveOffset;

        // Calculate the vector from our vertex to the neighbors, which will be the new bi/tangent directions.
        biTangent = lerp(biTangent, float4(normalize(bitangentNeighbor - worldVert), 0), waveReduction);
        tangent = lerp(tangent, float4(normalize(tangetNeighbor - worldVert), 0), waveReduction);

        // Using the bi/tangent vectors, calculate the new normal vec.
        worldNormal = normalize(cross(biTangent, tangent));
    }

#endif

#if WAVES
    // Value noise exactly as the sea layer's (WhitecapsCommon.cginc Noise / Fbm2 / Turn), on the same 64^3 texture, so the swell
    // here has the same bends and sets as the swell lines the sea layer draws on top.
    float VindNoise(float3 p)
    {
        float3 i = floor(p);
        float3 f = p - i;
        f = f * f * (3 - 2 * f);
        i -= 64 * floor(i / 64);
        return tex3Dlod(_VindNoiseTex, float4((i + f + 0.5) / 64, 0)).r;
    }

    float VindFbm2(float2 q, float seed)
    {
        return VindNoise(float3(q, seed)) * 0.57 + VindNoise(float3(q * 2.03, seed + 17)) * 0.29 + VindNoise(float3(q * 4.1, seed + 34)) * 0.14;
    }

    // As VindFbm2, changing with time t (noise-lattice units) with its own timing per place: time runs along the noise's
    // third axis, where the noise stands still at every lattice layer, so with one clock for the whole sea every whitecap
    // faded in and out at once (user). phase shifts that clock from place to place; the layers run at their own rates
    // from fractional offsets, so they never stall together. Same spread as VindFbm2 (the cap levels rely on it).
    float VindFbm2Timed(float2 q, float seed, float t, float phase)
    {
        return VindNoise(float3(q, seed + t + phase)) * 0.57 + VindNoise(float3(q * 2.03, seed + 17.37 + 1.31 * t + 0.7 * phase)) * 0.29
             + VindNoise(float3(q * 4.1, seed + 34.71 + 1.73 * t + 1.3 * phase)) * 0.14;
    }

    // VindFbm2Timed without its finest layer (two lookups less), for whitecap patterns enlarged far away; mean 0.43 and
    // spread 0.112 (against 0.5 / 0.116): (x - 0.43) / 0.116 matches (VindFbm2Timed - 0.5) / 0.12 in its upper tail.
    float VindFbm2TimedCoarse(float2 q, float seed, float t, float phase)
    {
        return VindNoise(float3(q, seed + t + phase)) * 0.57 + VindNoise(float3(q * 2.03, seed + 17.37 + 1.31 * t + 0.7 * phase)) * 0.29;
    }

    // Three random numbers 0..1 for an integer cell (pcg3d; no repeat, unlike the 64^3 noise texture).
    float3 VindHash(float3 p)
    {
        uint3 v = asuint((int3)p) * 1664525u + 1013904223u;
        v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
        v ^= v >> 16u;
        v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
        return float3(v) * (1.0 / 4294967296.0);
    }

    // Level a unit-spread normal value passes with probability `share` (normal quantile, Abramowitz-Stegun 26.2.23).
    float VindLevel(float share)
    {
        float t = sqrt(-2 * log(clamp(share, 1e-4, 0.5)));
        return t - (2.515517 + 0.802853 * t + 0.010328 * t * t) / (1 + 1.432788 * t + 0.189269 * t * t + 0.001308 * t * t * t);
    }

    float2 VindTurn(float2 v, float a)
    {
        float c = cos(a), s = sin(a);
        return float2(c * v.x - s * v.y, s * v.x + c * v.y);
    }

    #ifdef VIND_SURF_PREVIEW
        #include "Assets/VindTests/Editor/SurfDesigns.cginc"   // editor-only surf previews (VindTests)
    #endif

    // Whitecaps smaller than a pixel (beyond the caps' 50 m limit): each pixel shows the white of the caps that fall inside its
    // patch of sea, a random count for that patch (Poisson, mean = cover x area / one cap's area), as a multiplier on their
    // average white (mean 1). Few caps per pixel: some pixels bright, many none; many caps: it calms to the even average.
    // Patches fixed on the sea at the pixel's size (two power-of-two sizes blended), so it does not crawl as the camera moves
    // (user, 101: whitecaps should continue much further, as scattered brighter pixels).
    float VindHash(float2 p, float s)
    {
        float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973) + s * 0.1);
        q += dot(q, q.yzx + 33.33);
        return frac((q.x + q.y) * q.z);
    }

    float VindCapSpeckle(float2 xy, float footprint, float cover, float capArea)
    {
        float level = max(log2(footprint / 16), 0), l0 = floor(level), b = level - l0;
        float m = 0;
        [unroll] for (int k = 0; k < 2; k++)
        {
            float cell = 16 * exp2(l0 + k);
            float2 c = floor(xy / cell);
            float lambda = max(cover * cell * cell / max(capArea, 1), 1e-4);
            float u = VindHash(c, 7.1 + l0 + k), u2 = VindHash(c + 31.7, 3.3 + l0 + k);
            float x;
            [branch] if (lambda < 8)
            {
                // Poisson by inverse transform (at most 24 steps).
                float p = exp(-lambda), f = p;
                x = 0;
                [loop] for (int i = 0; i < 24 && u > f; i++)
                {
                    x += 1;
                    p *= lambda / x;
                    f += p;
                }
            }
            else
            {
                x = max(0, lambda + sqrt(lambda) * sqrt(-2 * log(max(u, 1e-6))) * cos(6.2831853 * u2));
            }

            m += (k == 0 ? 1 - b : b) * x / lambda;
        }

        return m;
    }

    // One wind tile, sampled twice: as it is and turned VIND_COPY_TURN at 1.37x the size, mixed by slow noise (VindTileMixer)
    // and shifted per patch (VindTileWarp), so the tile repeat does not show (user: "the pattern is too repetitive"). The turned sample's sideways vector is turned back.
    // Leftover waves of the open ocean (NearWaves.WaveMinWind / WaveWind): the waves' wind here, sqrt(real^2 + least^2) with
    // the least 1.5 m/s near coasts, 2.5 m/s from ~8 km out (distance to land from the coast map near shore, else the land
    // map), against the wind the live waves were made for: the wind waves' height x this^2, their slopes x sqrt(this); never
    // above 1 (nothing added on top).
    float VindLeftover(float2 xy)
    {
        [branch] if (_VindBench.z > 0.5)
        {
            return 1;
        }

        float km = 1e4;
        float2 l = (xy - _VindLandOrigin.xy) / max(_VindLandOrigin.z, 1);
        [branch] if (_VindLandOrigin.z > 0 && all(l > 0) && all(l < 1))
        {
            km = tex2Dlod(_VindLandMask, float4(l, 0, 0)).b;
        }

        [branch] if (_VindCoast.w > 0.5)
        {
            float2 cuv = (xy - _VindCoast.xy) / _VindCoast.z;
            float wMap = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
            km = min(km, lerp(1e4, tex2Dlod(_VindCoastFetch, float4(cuv, 0, 0)).a, wMap));
        }

        km = _VindBlotchTest == 5 ? 1e4 : km;   // TEMPORARY Blotch test
        float least = lerp(_VindMinWave.z, _VindMinWave.w, smoothstep(VIND_OFFSHORE_START, VIND_OFFSHORE_FULL, km));
        float u = sqrt(_VindMinWave.x * _VindMinWave.x + least * least);
        return saturate(u / max(_VindMinWave.y, 0.1));
    }

    // Each tile's repeat broken up (user, 91: both copies showed as two square grids crossing): a slow offset of up to half a
    // tile, varying over ~4 tiles, so the grid's lines no longer run straight across the view (as the far wave texture's).
    float2 VindTileWarp(float2 xy, float len)
    {
        float2 c = xy / (4 * len);
        return float2(VindNoise(float3(c, 17.3)), VindNoise(float3(c + 5.3, 29.1))) - 0.5;
    }

    // Which copy shows (0 = as is, 1 = turned). Moderately steep: 0.4-0.6 (so the two grids rarely cross, user 91) gave the
    // copies, the turned one 1.37x larger, clear outlines: rough and smooth patches a few hundred m across (user, 100); the
    // per-patch offset (VindTileWarp) breaks the grids up anyway.
    float VindTileMixer(float2 xy, float t)
    {
        return _VindBlotchTest == 2 ? 0 : smoothstep(0.32, 0.68, VindNoise(float3(xy / 230, 5 + t / 400)));
    }

    // Toksvig slope variance of the two copies' mip-averaged normals, mixed with the weights their slopes are mixed with.
    float VindCopyVar(float3 a, float3 b, float mixer)
    {
        float la = clamp(length(a), 0.2, 1), lb = clamp(length(b), 0.2, 1);
        float wa = (1 - mixer) * (1 - mixer), wb = mixer * mixer;
        return (wa * (1 - la) / la + wb * (1 - lb) / lb) / (wa + wb);
    }

    float3 VindWindTile(Texture2D tex, Texture2D texB, float2 xy, float len, float mixer, float2 warp)
    {
        float3 a = tex.SampleLevel(sampler_linear_repeat, xy / len + warp, 0).xyz;
        float3 b = texB.SampleLevel(sampler_linear_repeat, VindTurn(xy, -VIND_COPY_TURN) / (1.37 * len) + 0.31 + warp.yx, 0).xyz;
        b.xz = VindTurn(b.xz, VIND_COPY_TURN);
        return (a * (1 - mixer) + b * mixer) / sqrt((1 - mixer) * (1 - mixer) + mixer * mixer);
    }

    // A tile's lasting foam map sampled as VindWindTile samples the tile (both copies, same offset and mix), so the foam sits
    // where those waves' crests broke.
    // Returned as (lasting, now); lasting 0.5 at level (the lace's share above it).
    // Smooth (cubic B-spline, 4 bilinear lookups) where a texel covers several pixels: plain bilinear showed the map's texels
    // as blurry squares near the camera (user, 95 / 96).
    float2 VindFoamRead(Texture2D tex, float2 uv, float size, bool smooth)
    {
        [branch] if (!smooth)
        {
            return tex.SampleLevel(sampler_linear_repeat, uv, 0).rg;
        }

        float2 x = uv * size - 0.5, i = floor(x), f = x - i, f2 = f * f, f3 = f2 * f;
        float2 w0 = (1 - 3 * f + 3 * f2 - f3) / 6, w1 = (4 - 6 * f2 + 3 * f3) / 6, w2 = (1 + 3 * f + 3 * f2 - 3 * f3) / 6, w3 = f3 / 6;
        float2 g0 = w0 + w1, g1 = w2 + w3;
        float2 h0 = (i - 0.5 + w1 / g0) / size, h1 = (i + 1.5 + w3 / g1) / size;
        return g0.y * (g0.x * tex.SampleLevel(sampler_linear_repeat, h0, 0).rg + g1.x * tex.SampleLevel(sampler_linear_repeat, float2(h1.x, h0.y), 0).rg)
             + g1.y * (g0.x * tex.SampleLevel(sampler_linear_repeat, float2(h0.x, h1.y), 0).rg + g1.x * tex.SampleLevel(sampler_linear_repeat, h1, 0).rg);
    }

    float2 VindFoamTile(Texture2D tex, Texture2D texB, float2 xy, float len, float mixer, float2 warp, float level, float size, bool smooth)
    {
        float2 a = VindFoamRead(tex, xy / len + warp, size, smooth);
        float2 b = VindFoamRead(texB, VindTurn(xy, -VIND_COPY_TURN) / (1.37 * len) + 0.31 + warp.yx, (_VindCopyRes > 0 ? _VindCopyRes : 1) * size, smooth);   // the copy's maps are half size (or the tile's own)
        float2 f = lerp(a, b, mixer);
        return float2(saturate(0.5 * f.x / max(level, 0.02)), f.y);
    }

    // Vind's wave displacement at a world point, world metres, and the displaced points 1 m east / north of it (pe, pn),
    // for the surface normal. One pass: the wind tiles are sampled at all three points, the swell's noise (bends, sets:
    // scales of hundreds of m) once, its phase moved on analytically; three full calls made the vertex stage most of the
    // 3D water's cost near the camera (WaterBench: ~4 of 7 ms at 2 m).
    #ifdef VIND_PROBE
        float4 _ProbeParts;   // VindWaveProbe.shader (boat physics, BoatWaves.cs): x wind waves, y swell (1 = in)
    #endif

    float3 VindDisplacement(float3 worldPos, out float3 pe, out float3 pn)
    {
        float2 xy = mul(_VindWorldToAnchor, float4(worldPos, 1)).xy;
        float T = _VindSwell.w;
        float mixer = VindTileMixer(xy, T);
        float2 warpM = VindTileWarp(xy, _VindLen.y);   // shared by the points 1 m apart (it changes over ~4 tiles)
        float3 wind = VindWindTile(_VindDisp1, _VindDisp1B, xy, _VindLen.y, mixer, warpM);   // (east, height, north)
        float3 windE = VindWindTile(_VindDisp1, _VindDisp1B, xy + float2(1, 0), _VindLen.y, mixer, warpM);
        float3 windN = VindWindTile(_VindDisp1, _VindDisp1B, xy + float2(0, 1), _VindLen.y, mixer, warpM);
        float medOn = _VindBlotchTest == 3 ? 0 : 1;   // TEMPORARY Blotch test
        wind *= medOn; windE *= medOn; windN *= medOn;
        // The fine tile moves the mesh only out to the Water quality's reach (beyond it, shading only: its waves are a few
        // pixels high there); its six lookups are skipped further out.
        float fineW = 1 - smoothstep(0.6 * _VindQuality.y, _VindQuality.y, distance(worldPos, _WorldSpaceCameraPos));
        #ifdef VIND_PROBE
            fineW = 1;   // boats feel the real sea, wherever the camera is
        #endif
        [branch] if (fineW > 0.001)
        {
            float2 warpF = VindTileWarp(xy, _VindLen.x);
            wind += fineW * VindWindTile(_VindDisp0, _VindDisp0B, xy, _VindLen.x, mixer, warpF);
            windE += fineW * VindWindTile(_VindDisp0, _VindDisp0B, xy + float2(1, 0), _VindLen.x, mixer, warpF);
            windN += fineW * VindWindTile(_VindDisp0, _VindDisp0B, xy + float2(0, 1), _VindLen.x, mixer, warpF);
        }

        // Lee and fetch like the sea layer's wind sea, swell shadow behind land; swell delay (coast bending) from the coast map.
        float windScale = 1, swellScale = 1, D = 0;
        float2 gD = 0;
        [branch] if (_VindCoast.w > 0.5)
        {
            float2 cuv = (xy - _VindCoast.xy) / _VindCoast.z;
            float wMap = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
            float2 f = tex2Dlod(_VindCoastFetch, float4(cuv, 0, 0)).rg * 1000;
            float fetch = lerp(1e9, f.x, wMap), shelter = lerp(1e9, f.y, wMap);
            windScale = _VindBlotchTest == 6 ? 1 : sqrt(saturate(fetch / max(_VindLee.x, 1))) * smoothstep(50, 400, fetch);   // TEMPORARY Blotch test
            swellScale = 0.35 + 0.65 * smoothstep(150, max(_VindLee.y, 200), shelter);
            float4 cm = tex2Dlod(_VindCoastMap, float4(cuv, 0, 0));
            D = cm.y * wMap * _VindSea.z;
            gD = cm.zw * wMap * _VindSea.z;
        }

        float leftover = VindLeftover(xy);
        windScale *= leftover * leftover;
        #ifdef VIND_PROBE
            windScale *= _ProbeParts.x;
            swellScale *= _ProbeParts.y;
        #endif
        float3 d = float3(wind.x * _VindLen.z, wind.y, wind.z * _VindLen.z) * windScale;
        float3 dE = float3(windE.x * _VindLen.z, windE.y, windE.z * _VindLen.z) * windScale;
        float3 dN = float3(windN.x * _VindLen.z, windN.y, windN.z * _VindLen.z) * windScale;

        // Swell: the sea layer's three swell trains (WaveSet, swell branch) with the same phase - crest speed, bends, slow
        // curves, sets - as height a sin(phase) (the layer shades their slope a cos(phase)), Gerstner sideways shift on top.
        // The drawn swell lines then sit on the real crests, so they can stay on near the camera (no hard edge, user).
        static const float angles[3] = { 0, 0.06, -0.09 };
        static const float lengths[3] = { 1, 0.82, 0.68 };
        static const float amps[3] = { 1, 0.85, 0.6 };
        float chop = saturate(_VindSea.x);
        bool realistic = _VindSea.y > 0.5;
        [loop] for (int t = 0; t < 3; t++)   // not unrolled: unrolled it made the domain stage slow to build (minutes per pass)
        {
            float trainAngle = _VindSwell.x + angles[t] * (1 + 1.5 * chop);
            float2 dir = float2(cos(trainAngle), sin(trainAngle));
            float len = _VindSwell.y * lengths[t];
            float2 p = realistic ? xy : xy - dir * (_VindSea.w / 0.9);
            float along = dot(p, dir), across = dot(p, float2(-dir.y, dir.x));
            float speed = 1.25 * sqrt(len);
            float travel = realistic ? frac(speed * T / len) : 0;
            float groups = along - (realistic ? 0.5 * speed * T : 0);
            float bendScale = lerp(6, 4, chop), bendAmount = lerp(0.45, 0.6, chop);
            float seed = 40 + 5 * t;
            float bend = VindNoise(float3(groups / (bendScale * len), across / (bendScale * 1.6 * len), seed + T / 900)) - 0.5;
            float n = VindNoise(float3(VindTurn(float2(groups / (2.5 * len), across / (8 * len)), 0.3 * t), seed + 7 + T / 600));
            float sets = 0.5 + 0.5 * n;
            float pieceShift = 0;
            [branch] if (chop > 0.01)
            {
                pieceShift = 0.3 * chop * (VindNoise(float3(VindTurn(float2(groups / (3 * len), across / (7 * len)), 0.5 + t), seed + 29 + T / 600)) - 0.5);
            }
            float far = 3 * (VindNoise(float3(VindTurn(float2(groups / (40 * len), across / (60 * len)), 0.2), seed + 90 + T / 3000)) - 0.5);
            sets *= 0.65 + 0.7 * VindFbm2(VindTurn(float2(groups / (30 * len), across / (30 * len)), 0.6 + 0.4 * t), seed + 95 + T / 2000);
            float phase = 6.2831853 * ((along + D) / len - travel + bendAmount * bend + far + pieceShift);
            float amp = _VindSwell.z * amps[t] * sets * swellScale;
            float2 dirLocal = normalize(dir + gD + 1e-5);
            float k = 6.2831853 / len;
            float q = min(0.8, 0.8 / max(k * amp * 3, 1e-4));
            d += float3(q * amp * dirLocal.x * cos(phase), amp * sin(phase), q * amp * dirLocal.y * cos(phase));
            float2 phaseStep = 6.2831853 * (dir + gD) / len;   // phase change per m east / north
            float phE = phase + phaseStep.x, phN = phase + phaseStep.y;
            dE += float3(q * amp * dirLocal.x * cos(phE), amp * sin(phE), q * amp * dirLocal.y * cos(phE));
            dN += float3(q * amp * dirLocal.x * cos(phN), amp * sin(phN), q * amp * dirLocal.y * cos(phN));
        }

        // Folding: where the sideways push (wind waves and swell together) squeezes the surface past itself (Jacobian of the
        // shift below 0) the crest turns inside out (thin black lines, user 47-49 / 61-63); the push is weakened there just
        // enough (linear in the push) to keep it at 0.1, so crests stay sharp (user, 92: peaked crests with steep fronts; at
        // 0.35 they were rounded) and the shading keeps any face that still turns away lit (frag, after the detail). Same
        // factor at the two neighbours, so the normal stays consistent.
        float ja = dE.x - d.x, jb = dN.x - d.x, jc = dE.z - d.z, je = dN.z - d.z;   // shift per m east / north
        float jac = (1 + ja) * (1 + je) - jb * jc;
        float unfold = jac < 0.1 ? 0.9 / max(1 - jac, 0.9) : 1;
        d.xz *= unfold;
        dE.xz *= unfold;
        dN.xz *= unfold;

        pe = worldPos + _VindEast.xyz * (1 + dE.x) + _VindNorth.xyz * dE.z + _VindUp.xyz * dE.y;
        pn = worldPos + _VindEast.xyz * dN.x + _VindNorth.xyz * (1 + dN.z) + _VindUp.xyz * dN.y;
        return _VindEast.xyz * d.x + _VindNorth.xyz * d.z + _VindUp.xyz * d.y;
    }
#endif

v2f vert(vertInput v)
{
        v2f OUT;
        UNITY_INITIALIZE_OUTPUT(v2f, OUT);
        OUT.worldNormal = NormalizePerVertexNormal(UnityObjectToWorldNormal(v.normal));
        OUT.worldPosition.xyz = mul(unity_ObjectToWorld, v.vertex);
        float3 camToVertex;
        float distToVertex; 

        // Calculate tangent and bitangent for normal mapping.
        // The vector crossed with the world normal to get the bitangent is slightly tweaked if the cross product would be zero.
        float3 bitangentGenerationVector = float3(1, 0, TangentEpsilon * (sign(1 - abs(OUT.worldNormal.x) - TangentEpsilon) - 1));
        OUT.bitangentDir = float4(normalize(cross(OUT.worldNormal, bitangentGenerationVector)), 0);
        OUT.tangentDir = float4(normalize(cross(OUT.worldNormal, OUT.bitangentDir)), 0);

        float waveAmplitudeScale = v.uv2.w * 2.55;
        
        // Unpack uv3 w channel
        half unpackUv3w = round(v.uv3.w * 255);
        v.uv2.w = floor(unpackUv3w * (1.0 / 11.0)) * (1.0 / 10.0);
        v.uv3.w = fmod(unpackUv3w, 11) * (10.0 / 255.0);

        OUT.uv2 = v.uv2;
        OUT.uv3 = v.uv3 * 2.55;

#if WAVES
        camToVertex = OUT.worldPosition.xyz - _worldCameraPosition;
        distToVertex = length(camToVertex);

        float waterDepth = v.vertColor.a;
        float distReduction = saturate(1 - (distToVertex / (min(_MaxDisplacementDist, _ProjectionParams.z))));
        float waterDepthReduction = saturate(v.vertColor.a / 20.0);
        float waveReduction = distReduction * waterDepthReduction;

        // Calculate the vertex offset due to waves, and apply.
        float3 samplePos = GetSamplePos(OUT.worldPosition.xyz);
        float waveOffset = GetWaveOffset(samplePos, waveReduction) * waveAmplitudeScale;

        // Vind's waves near the camera. Juno's sine waves are off on every Vind tile (all sea tiles while 3D waves are on):
        // they shaded far tiles with their own stripes, a hard edge where the swap ended (user). Beyond the 3D waves the sea
        // layer's swell lines and wind sea continue the same pattern.
        // In the shallows the waves stay up until the depth limits them (a wave breaks at about 0.8 x the depth; _VindSurf.y =
        // the breaking height, swell and wind waves), not faded out below 20 m depth like Juno's (user: "the waves settle
        // down near the shore"). Down to 0 at the waterline.
        float depthLimit = saturate(0.8 * waterDepth / max(_VindSurf.y, 0.2)) * saturate(waterDepth / 0.3);
        float vindW = _VindFade.z * (1 - smoothstep(_VindFade.x, _VindFade.y, distToVertex)) * depthLimit;
        waveOffset *= _VindFade.z > 0.5 ? 0 : 1;
        v.vertex += float4(normalize(v.normal) * waveOffset, 0);
        float2 vindShift = 0;   // sideways movement, m (east, north): the fragment reads the detail at the resting point
        [branch] if (vindW > 0.001)
        {
            // Normal of the displaced surface from two neighbours 1 m east and north (lighting and normal maps follow the waves).
            float3 p0 = OUT.worldPosition.xyz;
            float3 pe, pn;
            float3 d0 = VindDisplacement(p0, pe, pn) * vindW;
            pe = lerp(p0 + _VindEast.xyz, pe, vindW);
            pn = lerp(p0 + _VindNorth.xyz, pn, vindW);
            float3 nrm = normalize(cross(pe - (p0 + d0), pn - (p0 + d0)));
            nrm *= sign(dot(nrm, OUT.worldNormal));
            OUT.worldNormal = normalize(lerp(OUT.worldNormal, nrm, _VindBlotchTest == 4 ? 0 : vindW));   // TEMPORARY Blotch test
            float3 bitangentGen = float3(1, 0, TangentEpsilon * (sign(1 - abs(OUT.worldNormal.x) - TangentEpsilon) - 1));
            OUT.bitangentDir = float4(normalize(cross(OUT.worldNormal, bitangentGen)), 0);
            OUT.tangentDir = float4(normalize(cross(OUT.worldNormal, OUT.bitangentDir)), 0);
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, d0);
            waveOffset += dot(d0, _VindUp.xyz);   // for the water depth below (shallows / foam)
            vindShift = float2(dot(d0, _VindEast.xyz), dot(d0, _VindNorth.xyz));
        }

        // AdjustWaveNormals(waveOffset, waveReduction, OUT.worldPosition.xyz, samplePos, OUT.worldNormal, OUT.bitangentDir, OUT.tangentDir);

        // Update the water depth value, which is stored in the alpha channel, and recalculate the world position of the vertex.
        OUT.worldPosition.xyz = mul(unity_ObjectToWorld, v.vertex);
        v.vertColor.a += waveOffset;
#endif

        OUT.pos = UnityObjectToClipPos(v.vertex);

        float3 relativeVertPos = OUT.worldPosition.xyz - _planetCenter;
        float3 relativeVertDir = normalize(relativeVertPos);

        float atten = GetLightingAtten(relativeVertDir, GetLightDirection(OUT.worldPosition.xyz), 0);
        OUT.lightColor = GetLightColor(atten);
        camToVertex = OUT.worldPosition.xyz - _worldCameraPosition;
        distToVertex = length(camToVertex);
        half ambientScale = 1 - saturate(distToVertex * AmbientLightFadeRange);
        OUT.ambient = float4(VertexGI(OUT.worldPosition.xyz, OUT.worldNormal), max(_ambientLightMinFalloff, ambientScale * ambientScale));
        TRANSFER_SHADOW(OUT);
    
        OUT.vertColor = v.vertColor;

    GetAtmosphereDataForVertex(OUT);

    #if DISTANCE_BLENDED_TEXTURES

        #if DISTANCE_BLENDED_TEXTURES_FAST

            // Calculate the tiling levels and strengths
            float4 blendUVs;
            float4 blendStrengths;
            float4 blendData;
            float distToVert = length(OUT.worldPosition.xyz - _WorldSpaceCameraPos);
            CalculateDistanceBlendedTextureData(distToVert, v.uv, blendUVs, blendStrengths, blendData);

            // Pack the blend strength into the tangent and bitangent to avoid another interpolator
            OUT.tangentDir.w = blendStrengths.x;
            OUT.bitangentDir.w = blendStrengths.y;

            // Calculate the specularity and pack it into the ambient color to avoid another interpolator
            OUT.ambient.w = (blendData.z * blendStrengths.z) + (blendData.w * blendStrengths.w);

            // Calculate the wave movement
            float waveMovement1 = blendData.x * fmod(_Time.y, 1.0 / blendData.x);
            float waveMovement2 = blendData.y * fmod(_Time.y, 1.0 / blendData.y);

            // Calculate all 4 sets of UVs
            #if WATER_MOVEMENT_BI_DIRECTIONAL || WATER_MOVEMENT_OMNI_DIRECTIONAL
                OUT.distanceBlendedUVs.xy = waveMovement1 + blendUVs.xy;
                OUT.distanceBlendedRotatedUVs.xy = waveMovement1 + RotateUV(blendUVs.xy);
                OUT.distanceBlendedUVs.zw = waveMovement2 + blendUVs.zw;
                OUT.distanceBlendedRotatedUVs.zw = waveMovement2 + RotateUV(blendUVs.zw);
            #elif WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL
                OUT.distanceBlendedUVs.xy = waveMovement1 + blendUVs.xy;
                OUT.distanceBlendedRotatedUVs.xy = RotateUV(-waveMovement1 + blendUVs.xy);
                OUT.distanceBlendedUVs.zw = waveMovement2 + blendUVs.zw;
                OUT.distanceBlendedRotatedUVs.zw = RotateUV(-waveMovement2 + blendUVs.zw);
            #endif

        #else
            // All the work is done in the fragment shader to avoid artifacts caused by interpolation of UVs.
            OUT.uv = v.uv;
        #endif

    #else

        // Calculate the UVs here for a single lightweight texture lookup.
        float waveMovement = 0.01 * fmod(_Time.y, 100);
        OUT.uv.xy = waveMovement + v.uv.zw * 100;
        
        // Do some very basic fading of the normal map and specularity based on distance.
        float bumpStrength = 1 - saturate(distToVertex * 0.0002); 
        float specularStrength = 1 - saturate(distToVertex * 0.00005);
        OUT.uv.zw = float2(bumpStrength * bumpStrength, specularStrength * specularStrength);

    #endif

    #if WAVES
        // Vind tiles: Juno's ripple blend strengths are unused there (its ripples off), so the slots carry the sideways shift.
        [branch] if (_VindFade.z > 0.5)
        {
            OUT.tangentDir.w = vindShift.x;
            OUT.bitangentDir.w = vindShift.y;
        }
    #endif

    #if REFRACTION || REFLECTION || BLEND_SCALED_SPACE
        // Ok, this part is ugly. We need the screen position and grab pass position but we are maxed out on interpolators.
        // Sometimes I think they are the same thing, but it appears not to be the case on some iOS devices that we've seen so far.
        // What we do is drop the z-component (don't think its used) and store grabpass xyw in xyw and screen position xyw in xzw.
        // Grabpass should be usable in texture projections lookups since its not using z. Screenpos will need to be extracted into
        // its own variable in the fragment shader, using x, z, and w.
        OUT.screenGrabPos = ComputeCombinedScreenPosAndGrapPassPos(OUT.pos);
    #endif

    #if REFRACTION || REFLECTION
        // Since grabpass/screenpos is using the z-component of screenGrabPos, we store the eye depth here instead.
        COMPUTE_EYEDEPTH(OUT.worldPosition.w);
    #endif

    return OUT;
}

half4 frag(v2f INPUT) : SV_Target
{
    // Initialize frag color to the vertex color
    half4 fragColor = INPUT.vertColor;

    float specularity = 0.6;

    float textureStrength = INPUT.uv2.w;

    float3 pixelDir;
    float pixelDist;
    GetPixelDir(INPUT.worldPosition.xyz, pixelDir, pixelDist);
    #if WAVES
        // Juno's tiled ripple normal maps made a diamond grid on the 3D waves (user), and from altitude they average out flat:
        // off on every tile Vind draws; Vind's detail and far wave texture stand in for them at all distances (a hand-over a
        // few km out showed as a sudden fade-in from altitude, user).
        float junoRippleStrength = textureStrength;
        float junoW = _VindFade.z > 0.5 ? 0 : 1;
        textureStrength *= junoW;
    #endif

    #if WAVES
        float3 vindShapeNormal = INPUT.worldNormal;   // the 3D waves' own normal, before any detail
    #endif

    fixed3 tangentSpaceWaveNormal = fixed3(0, 0, 1);
    #if DISTANCE_BLENDED_TEXTURES

        #if DISTANCE_BLENDED_TEXTURES_FAST

            // Unpack the blend strengths from the tangent and bitanget.
            float2 blendStrengths = float2(INPUT.tangentDir.w, INPUT.bitangentDir.w);

            // Upack the specularity from the ambient light.
            specularity = INPUT.ambient.w;

            // Vind: no ripple reads where their strength is 0 (Vind's own tiles: junoW, above): same normal, ~0.1-0.2 ms (WaterBench).
            [branch] if (textureStrength > 0)
            {
            // Sample our normal maps twice for each tiling level. Once normally and once with rotated UVs.
            fixed2 waveTex1 = GetWaveNormal(_WaveNormalMap, INPUT.distanceBlendedUVs.xy);
            fixed2 waveTex1R = GetWaveNormal(_WaveNormalMap2, INPUT.distanceBlendedRotatedUVs.xy);
            fixed2 waveTex2 = GetWaveNormal(_WaveNormalMap, INPUT.distanceBlendedUVs.zw);
            fixed2 waveTex2R = GetWaveNormal(_WaveNormalMap2, INPUT.distanceBlendedRotatedUVs.zw);

            #if WATER_MOVEMENT_OMNI_DIRECTIONAL
                // Mode not supported, but this is here to prevent the shader from breaking.
                fixed2 waveTex1B = waveTex1;
                fixed2 waveTex1RB = waveTex1R;
                fixed2 waveTex2B = waveTex2;
                fixed2 waveTex2RB = waveTex2R;
            #endif

        #else

            float4 blendUVs;
            float4 blendStrengths;
            float4 blendData;
            CalculateDistanceBlendedTextureData(pixelDist, INPUT.uv, blendUVs, blendStrengths, blendData);

            // Calculate the specularity 
            specularity = (blendData.z * blendStrengths.z) + (blendData.w * blendStrengths.w);

            // Vind: no ripple reads where their strength is 0 (Vind's own tiles: junoW, above): same normal, ~0.1-0.2 ms (WaterBench).
            [branch] if (textureStrength > 0)
            {
            // Calculate the wave movement
            float waveMovement1 = blendData.x * fmod(_Time.y, 1.0 / blendData.x);
            float waveMovement2 = blendData.y * fmod(_Time.y, 1.0 / blendData.y);

            // Sample our normal maps twice for each tiling level. Once normally and once with rotated UVs.
            #if WATER_MOVEMENT_BI_DIRECTIONAL
                fixed2 waveTex1 = GetWaveNormal(_WaveNormalMap, waveMovement1 + blendUVs.xy);
                fixed2 waveTex1R = GetWaveNormal(_WaveNormalMap2, waveMovement1 + RotateUV(blendUVs.xy));
                fixed2 waveTex2 = GetWaveNormal(_WaveNormalMap, waveMovement2 + blendUVs.zw);
                fixed2 waveTex2R = GetWaveNormal(_WaveNormalMap2, waveMovement2 + RotateUV(blendUVs.zw));
            #elif WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL
                fixed2 waveTex1 = GetWaveNormal(_WaveNormalMap, waveMovement1 + blendUVs.xy);
                fixed2 waveTex1R = GetWaveNormal(_WaveNormalMap2, RotateUV(-waveMovement1 + blendUVs.xy));
                fixed2 waveTex2 = GetWaveNormal(_WaveNormalMap, waveMovement2 + blendUVs.zw);
                fixed2 waveTex2R = GetWaveNormal(_WaveNormalMap2, RotateUV(-waveMovement2 + blendUVs.zw));
            #elif WATER_MOVEMENT_OMNI_DIRECTIONAL
                fixed2 waveTex1 = GetWaveNormal(_WaveNormalMap, waveMovement1 + blendUVs.xy);
                fixed2 waveTex1R = GetWaveNormal(_WaveNormalMap2, waveMovement1 + RotateUV(blendUVs.xy));
                fixed2 waveTex1B = GetWaveNormal(_WaveNormalMap, -waveMovement1 + blendUVs.xy + float2(0, 0.5));
                fixed2 waveTex1RB = GetWaveNormal(_WaveNormalMap2, -waveMovement1 + RotateUV(blendUVs.xy + float2(0, 0.5)));
                fixed2 waveTex2 = GetWaveNormal(_WaveNormalMap, waveMovement2 + blendUVs.zw);
                fixed2 waveTex2R = GetWaveNormal(_WaveNormalMap2, waveMovement2 + RotateUV(blendUVs.zw));
                fixed2 waveTex2B = GetWaveNormal(_WaveNormalMap, -waveMovement2 + blendUVs.zw + float2(0, 0.5));
                fixed2 waveTex2RB = GetWaveNormal(_WaveNormalMap2, -waveMovement2 + RotateUV(blendUVs.zw + float2(0, 0.5)));
            #endif

        #endif
    
        // Combine our normal maps into a single tangent space normal.
        #if WATER_MOVEMENT_BI_DIRECTIONAL || WATER_MOVEMENT_OPPOSING_BI_DIRECTIONAL
            half2 wave1 = (waveTex1 + waveTex1R - fixed2(1.0, 1.0)) * blendStrengths.x;
            half2 wave2 = (waveTex2 + waveTex2R - fixed2(1.0, 1.0)) * blendStrengths.y;
            tangentSpaceWaveNormal = normalize(float3((wave1 + wave2) * textureStrength, 0.5));
        #elif WATER_MOVEMENT_OMNI_DIRECTIONAL
            half2 wave1 = (waveTex1 + waveTex1R + waveTex1B + waveTex1RB - fixed2(2.0, 2.0)) * blendStrengths.x;
            half2 wave2 = (waveTex2 + waveTex2R + waveTex2B + waveTex2RB - fixed2(2.0, 2.0)) * blendStrengths.y;
            tangentSpaceWaveNormal = normalize(float3((wave1 + wave2) * textureStrength, 1));
        #endif
        }   // strength 0: tangentSpaceWaveNormal stays (0, 0, 1), as the ripples times 0 gave

        // Transform the tangent space normal into world space
        float3x3 tangentTransform = float3x3(INPUT.tangentDir.xyz, INPUT.bitangentDir.xyz, INPUT.worldNormal);
        INPUT.worldNormal = normalize(mul(tangentSpaceWaveNormal, tangentTransform));

    #else
    
        // Do a single normal map lookup and apply it to the world normal.
        float2 bump = (GetWaveNormal(_WaveNormalMap, INPUT.uv.xy) - 0.5) * INPUT.uv.z;
        tangentSpaceWaveNormal = normalize(float3(bump * textureStrength, 0.5));
        float3x3 tangentTransform = float3x3(INPUT.tangentDir.xyz, INPUT.bitangentDir.xyz, INPUT.worldNormal);
        INPUT.worldNormal = normalize(mul(tangentSpaceWaveNormal, tangentTransform));
        
        // Fade the specularity based on distance.
        specularity = 0.5 + (0.5 * INPUT.uv.w);

    #endif

    #if WAVES
        // Fine wind-wave detail on the moving surface (live-wave fine tile, anchor frame), so sky and sun reflections show the
        // small waves (user: 3D waves hard to see, compare SFS2). At all distances; further out the far wave texture below.
        // At the point's resting position, where its 3D height was read: read at the moved position, each tessellated
        // triangle stretched the detail differently, straight seams and squares at its edges (user, 111-113).
        float2 vindAnchor = mul(_VindWorldToAnchor, float4(INPUT.worldPosition.xyz, 1)).xy - float2(INPUT.tangentDir.w, INPUT.bitangentDir.w) * (_VindFade.z > 0.5);
        float2 vindWarpF = VindTileWarp(vindAnchor, _VindLen.x), vindWarpM = VindTileWarp(vindAnchor, _VindLen.y);   // as VindWindTile
        float2 vindXY = vindAnchor / _VindLen.x + vindWarpF;
        float2 vindXY2 = VindTurn(vindAnchor, -VIND_COPY_TURN) / (1.37 * _VindLen.x) + 0.31 + vindWarpF.yx;
        // Medium tile exactly as the 3D height samples it (VindWindTile): a copy turned 40 degrees moved the mid-distance sea
        // off the wind, to the other side of straight ahead (user video: up-right near, up-left halfway).
        float2 vindXYm = vindAnchor / _VindLen.y + vindWarpM;
        float2 vindXYm2 = VindTurn(vindAnchor, -VIND_COPY_TURN) / (1.37 * _VindLen.y) + 0.31 + vindWarpM.yx;
        float2 vindDX = ddx(vindXY), vindDY = ddy(vindXY), vindDX2 = ddx(vindXY2), vindDY2 = ddy(vindXY2), vindDXm = ddx(vindXYm), vindDYm = ddy(vindXYm);
        float2 vindDXm2 = ddx(vindXYm2), vindDYm2 = ddy(vindXYm2);
        float2 vindXYs = vindAnchor / max(_VindSmall.x, 0.01) + 0.53 + 2.3 * vindWarpF;
        float2 vindDXs = ddx(vindXYs), vindDYs = ddy(vindXYs);
        float vindFoam = 0;
        float vindCapCore = 0;   // bright-cap part of vindFoam (its shading, below)
        float vindVar = 0;   // slope variance the drawn normals cannot show (lost in mip levels; Juno's ripples' stand-in)
        [branch] if (_VindFade.z > 0.5)
        {
            float detailFade = (1 - junoW) * _VindDetail;
            // Like the sea layer's wind sea: weaker in the lee / at short fetch (coast map), and in broad patches, so the
            // fine tile does not print the same everywhere (user: "clear pattern").
            float lee = 1;
            [branch] if (_VindCoast.w > 0.5)
            {
                float2 cuv = (vindAnchor - _VindCoast.xy) / _VindCoast.z;
                float wMap = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
                float fetch = lerp(1e9, tex2Dlod(_VindCoastFetch, float4(cuv, 0, 0)).r * 1000, wMap);
                // At least 40 % and over a wider band from the shore: down to 15 % sheltered water turned mirror-like, a glossy
                // silver area with a distinct edge against the rough sea (user, 100).
                lee = max(sqrt(saturate(4 * fetch / max(_VindLee.x, 1))) * smoothstep(50, 800, fetch), 0.4);   // as the sea layer's look
                lee = _VindBlotchTest == 6 ? 1 : lee;   // TEMPORARY Blotch test
            }

            // Broad patches: whitecap share +-20 %; the detail only +-7 % (+-20 % still read as contrasty rough and glossy
            // areas at any wind, user 104; the fine tile's own repeat, which they hid, is gone, LiveWaves FineCut).
            float patchN = _VindBlotchTest == 1 ? 0.5 : VindFbm2(VindTurn(vindAnchor, 0.3) / 450, 83 + _VindSwell.w / 1500);   // TEMPORARY Blotch test
            float patches = 0.8 + 0.4 * patchN, detailPatches = 0.93 + 0.14 * patchN;
            float mixer = VindTileMixer(vindAnchor, _VindSwell.w);
            float3 c1 = _VindNorm0.SampleGrad(sampler_VindNorm0, vindXY, vindDX, vindDY).agb * 2 - 1;
            float3 c2 = _VindNorm0B.SampleGrad(sampler_VindNorm0, vindXY2, vindDX2, vindDY2).agb * 2 - 1;
            float2 s1 = -c1.xy / max(c1.z, 0.3), s2 = VindTurn(-c2.xy / max(c2.z, 0.3), VIND_COPY_TURN);
            float2 sl = (s1 * (1 - mixer) + s2 * mixer) / sqrt((1 - mixer) * (1 - mixer) + mixer * mixer);
            // Small tile (user, 92: very fine detail): the ripples shorter than the fine tile's ~4 texels, faded out while a
            // pixel covers 1-16 of its texels (~6-25 m from sea level; over 1-4 its end showed as a border, user 123).
            float wSmall = _VindSmall.x > 0 ? 1 - smoothstep(1.0 / 256, 16.0 / 256, length(vindDXs) + length(vindDYs)) : 0;
            [branch] if (wSmall > 0.001)
            {
                float3 cs = _VindNorm2.SampleGrad(sampler_VindNorm0, vindXYs, vindDXs, vindDYs).agb * 2 - 1;
                sl += wSmall * (-cs.xy / max(cs.z, 0.3));
            }
            // Medium tile where the 3D waves fade (nearer, the moving surface itself shows it): longer, uneven waves on top.
            float wMed = _VindBlotchTest == 3 ? 0 : smoothstep(_VindFade.x, _VindFade.y, pixelDist);   // TEMPORARY Blotch test
            float3 cm = 0;
            [branch] if (wMed > 0.001)
            {
                float3 cmA = _VindNorm1.SampleGrad(sampler_VindNorm0, vindXYm, vindDXm, vindDYm).agb * 2 - 1;
                float3 cmB = _VindNorm1B.SampleGrad(sampler_VindNorm0, vindXYm2, vindDXm2, vindDYm2).agb * 2 - 1;
                float2 smA = -cmA.xy / max(cmA.z, 0.3), smB = VindTurn(-cmB.xy / max(cmB.z, 0.3), VIND_COPY_TURN);
                sl += wMed * (smA * (1 - mixer) + smB * mixer) / sqrt((1 - mixer) * (1 - mixer) + mixer * mixer);
                cm = float3(VindCopyVar(cmA, cmB, 0.5), 0, 0);
            }
            // No far wave texture any more: it drew the fine tile again at 2^n its size so its texels stayed about a pixel, so
            // the sea kept the same grain at every height and changed kind partway down (user, zoom video). Far away the real
            // tiles (500 m and 40 m) and the swell show at their real size and, once below a pixel, widen the glare (vindVar).
            float leftoverSlope = sqrt(VindLeftover(vindAnchor));   // calmer towards coasts when the spectrum is for offshore
            float strength = detailFade * lee * detailPatches * leftoverSlope;
            sl *= strength;
            // The detail tilts the sky reflection too (balanced Fresnel, ApplyWaterEffects: light and dark faces averaging to
            // flat water), so the wind sea shows from altitude with the sun behind (user, 75).
            INPUT.worldNormal = normalize(INPUT.worldNormal - _VindEast.xyz * sl.x - _VindNorth.xyz * sl.y);
            // Steep crest fronts and their back sides: a normal facing away from the camera reflected the sea below and drew
            // black lines along the crests; bent just far enough to face it (at least ~3 degrees).
            // Not from below the surface (camera under water): there every normal faces away and the bend flipped them all.
            #if !UNDERWATER
                float vindNV = dot(INPUT.worldNormal, -pixelDir);
                INPUT.worldNormal = vindNV < 0.05 ? normalize(INPUT.worldNormal - pixelDir * (0.05 - vindNV)) : INPUT.worldNormal;
            #endif
            // Reflection / refraction distortion from the fine detail only, at half strength (Juno takes it from its ripples;
            // without it the reflections were mirror-smooth: "glossy", user). With the 3D waves' whole tilt the craft's mirror
            // image was smeared, too big and pushed away (user, 102).
            float3 detailTilt = -(_VindEast.xyz * sl.x + _VindNorth.xyz * sl.y);
            tangentSpaceWaveNormal = normalize(float3(tangentSpaceWaveNormal.xy / max(tangentSpaceWaveNormal.z, 0.1) + 0.5 * float2(dot(detailTilt, INPUT.tangentDir.xyz), dot(detailTilt, INPUT.bitangentDir.xyz)), 1));
            // Toksvig: an averaged (mip) normal is shorter the more the slopes varied inside the pixel; that variance goes to
            // the sun glint's roughness instead of being lost (far away the averaged detail was a flat mirror).
            // Without the patch pattern: it may vary the drawn detail and sparkle, not the far sea's brightness (blotches, user 67).
            // Per copy, weighted as their slopes are mixed: the length of both copies' normals averaged together counted
            // their difference as roughness, so the mix areas glared wider (rough patches with outlines, user 100 / 104).
            // Both copies even (0.5), not the mix: the 1.37x copy keeps more slope per pixel, so weighted by the 230 m mix the
            // sheen followed it, soft light and dark regions over identical ripples on calm sea (user 305 / 306).
            float evenStrength = detailFade * lee * leftoverSlope;
            vindVar = min((VindCopyVar(c1, c2, 0.5) + wMed * cm.x) * evenStrength * evenStrength, 0.06);
            float rippleTilt = 0.3 * junoRippleStrength * _VindRipple * (1 - junoW);   // rms slope of Juno's switched-off ripples
            vindVar += 0.5 * rippleTilt * rippleTilt;

            // Whitecaps and surf on the real surface at every distance (user: every effect on the waves, not the floating layer;
            // the layer skips both on tiles drawn here, WhitecapLayer.DrawWater).
            float capPixel = (length(vindDX) + length(vindDY)) * _VindLen.x;   // m per pixel
            float capFoot = length(abs(ddx(vindAnchor)) + abs(ddy(vindAnchor)));   // m of sea per pixel (as the sea layer's)
            float2 windDir = float2(cos(_VindFoam.z), sin(_VindFoam.z));
            float2 q = float2(dot(vindAnchor, windDir), dot(vindAnchor, float2(-windDir.y, windDir.x)));   // along, across the wind
            float hW = 0;          // wind-wave height, m (looked up only where needed)
            bool hWDone = false;
            [branch] if (_VindFoam.x > 0.001 && _VindCaps.x > 0.001)
            {
                // Share of the sea that is white: the sea layer's Monahan share (_VindFoam.x) x the broad patches. Monahan's
                // share counts the bright breaking caps (about a third) and the faint foam they leave (the rest): all of it
                // bright gave whole wave fronts as solid white sheets (user).
                float share = clamp(_VindFoam.x * patches, 1e-4, 0.2);
                float shareA = 0.35 * share, shareR = 0.65 * share;
                float whiteNear = 0, capSheen = 0;
                // Distant whitecaps slider as on the sea layer: dim, then gone, beyond its reach (100 % = to the horizon);
                // worked out first so the far dots are skipped where they are gone.
                float farLevel = max(log2(capPixel / (2.5 * _VindCaps.z)), 0);
                float reachUp = max(_VindCaps.y - 0.6, 0);
                float fadeEnd = 3.32 + 5 * _VindCaps.y + 10 * reachUp * reachUp;
                float farDim = lerp(1, 0.4, smoothstep(fadeEnd - 3, fadeEnd - 1, farLevel)) * (1 - smoothstep(fadeEnd - 1, fadeEnd, farLevel));
                farDim = lerp(farDim, 1, smoothstep(0.95, 1, _VindCaps.y));
                // Past ~10 m of sea per pixel the caps stop growing and hand over, within one size step (to ~20 m), to an even
                // lit brightening of the same white share (user, 89 / 90 from orbit: specks a few pixels wide stood for
                // hundreds of metres and faded out in a band); its strength is the Distant whitecaps slider, no distance fade.
                float capRaw = log2(max(capFoot, 1e-3) / 1.2);
                // Over two size steps (9.6 -> 38 m per pixel; one step ended them in a band, user 101), at the caps' full average
                // (the Distant whitecaps slider only lowers it below 70 %), as the sub-pixel speckle (VindCapSpeckle).
                float sheenW = smoothstep(3, 5, capRaw);
                [branch] if (_VindBench.y < 0.5 && sheenW > 0.001)
                {
                    float capArea = 1120 * _VindLen.x / 40;   // one cap at the 50 m limit (56 x 20 m at Live wave size 100 %)
                    capSheen = sheenW * (0.9 * shareA + 0.3 * shareR) * saturate(_VindCaps.y / 0.7)
                             * VindCapSpeckle(vindAnchor, capFoot, shareA + 0.33 * shareR, capArea);
                }
                [branch] if (_VindBench.y < 0.5 && sheenW < 0.999)
                {
                    // Bright caps in patches ~7 x 2.5 m on the high crests (wave height in standard deviations, lower in the
                    // lee, plus patch noise, so a crest breaks in pieces, not along its whole length), and near the camera
                    // faint torn lace ~1.5 x 0.25 m around them; each white where it passes the level that leaves its share
                    // above it. The same look at every distance (user: the sea layer's far specks looked too different):
                    // where a pixel covers more than ~1.2 m the patch pattern grows in power-of-two steps (two sizes blended,
                    // each carrying its part of the share, as the sea layer's specks), so caps stay ~2-3 pixels, and the
                    // lace's share goes into the caps (same white per area, no even grey sheen).
                    float capLevel = clamp(capRaw, 0, 3.5);   // grows no further (~50 m caps)
                    float l0 = floor(capLevel), lb = smoothstep(0.1, 0.9, capLevel - l0);
                    float farCaps = saturate(capLevel);
                    // The waves' height only while they are resolved (further out its lookups would alias).
                    float hWt = 1 - smoothstep(0.5, 2, capLevel);
                    float hN = 0;
                    [branch] if (hWt > 0.001)
                    {
                        hW = _VindLen.w * VindWindTile(_VindDisp1, _VindDisp1B, vindAnchor, _VindLen.y, mixer, vindWarpM).y;   // medium tile only, scaled up to the whole height spread; half the lookups
                        hWDone = true;
                        hN = 4 * hW * lee / max(_VindFoam.y, 0.05) * hWt;
                    }

                    // Lasting foam from the wave simulation (user, 92) while the waves are resolved, in place of the faint lace:
                    // a marbled patch that stays where a crest of the simulated waves broke and fades over a few seconds, so
                    // foam trails behind the crests. Each tile's map covers the lace's share (two thirds of the whitecap share)
                    // x its part of the wave height at 0.5 (LiveWaves.UpdateFoam); here the level moves with the local share
                    // (patches, lee). Torn edges from a little noise. The bright caps stay the noise-placed ones below (the
                    // simulated breaking alone left the near sea bare: its crests are those of the long waves only).
                    float simW = _VindFoamSim.x * hWt;
                    float whiteSim = 0;
                    [branch] if (simW > 0.001)
                    {
                        float2 f = max(VindFoamTile(_VindFoam1, _VindFoam1B, vindAnchor, _VindLen.y, mixer, vindWarpM, _VindFoamSim.z, _VindFoamSim.w, _VindLen.y / _VindFoamSim.w > capPixel),
                                       VindFoamTile(_VindFoam0, _VindFoam0B, vindAnchor, _VindLen.x, mixer, vindWarpF, _VindFoamSim.y, _VindSmall.y, _VindLen.x / _VindSmall.y > capPixel));
                        float thr = saturate(1 - 0.5 * share / max(_VindFoam.x, 1e-4) * lee);
                        float eF = 0.08 + 0.25 * saturate(capPixel / 2);
                        float torn = 0.3 * (VindNoise(float3(q.x / 2.5, q.y / 0.9, 3 + _VindSwell.w * 0.8)) - 0.5);
                        float lasting = smoothstep(thr - eF, thr + eF, f.x + torn);
                        // Streaks along the wind, crisp near, their average (0.3) where a pixel covers them.
                        float marble = lerp(smoothstep(0.42, 0.58, VindFbm2(float2(q.x / 9, q.y / 1.6), 37)), 0.5, saturate(capPixel / 1.5));
                        whiteSim = lasting * lerp(0.05, 0.55, marble);
                    }

                    // Torn edges near the camera (fine noise; flat cut-out shapes, user 95 / 96), in the spread below.
                    float tornW = saturate(1 - capPixel / 0.3);
                    float tornC = 0;
                    [branch] if (tornW > 0.001)
                    {
                        tornC = 0.35 * tornW * (VindNoise(float3(q.x / 1.1, q.y / 0.45, 11 + _VindSwell.w * 0.9)) - 0.5) / 0.18;
                    }

                    // Mostly on the high crests of the big waves, the patch noise breaking them up (evenly spread caps looked like
                    // confetti from a few hundred m, user 94): height 0.75, noise 0.65 (was 0.6 / 0.8; 0.85 / 0.55 ran caps along
                    // whole crests near the camera, as the solid white wave fronts the user disliked before).
                    float spread = sqrt(0.5625 * hWt * hWt + 0.4225 + 0.1225 * tornW * tornW);
                    // Wave size slider (fine tile 40 m at 100 %): patches grow with its square root, crests with it.
                    float capScale = sqrt(_VindLen.x / 40);
                    float shareCap = lerp(shareA, shareA + 0.33 * shareR, farCaps);   // + the lace's white (0.3 / 0.9 bright)
                    float active = 0, body0 = 0, lace = 0;
                    // Own timing per few cap groups (one lookup for both sizes).
                    float capPhase0 = 3 * VindNoise(float3(float2(q.x / (7 * capScale), q.y / (2.5 * capScale)) * 0.23, 91.5));
                    [unroll] for (int k = 0; k < 2; k++)
                    {
                        float wk = k == 0 ? 1 - lb : lb;
                        [branch] if (wk > 0.001)
                        {
                            float capStep = exp2(l0 + k);
                            float2 cq = float2(q.x / (7 * capScale * capStep), q.y / (2.5 * capScale * capStep)) + 5.3 * (l0 + k);
                            // ~unit spread; enlarged far steps without the finest noise layer (it is below a pixel there)
                            float clusterN = l0 + k < 0.5 ? (VindFbm2Timed(cq, 61, _VindSwell.w * 0.3, capPhase0) - 0.5) / 0.12
                                                          : (VindFbm2TimedCoarse(cq, 61, _VindSwell.w * 0.3, capPhase0) - 0.43) / 0.116;
                            float body = (0.75 * hN + 0.65 * clusterN + tornC) / spread;   // ~unit spread
                            float e = 0.12 + 0.35 * saturate(capPixel / (2 * capStep));
                            float levelK = VindLevel(shareCap * wk);
                            active = max(active, smoothstep(levelK - e, levelK + e, body));
                            body0 = k == 0 ? body : body0;
                        }
                    }

                    // Lace near the camera again (the lasting foam alone left the caps bare, user 95 / 96), with a smaller share
                    // where the lasting foam draws too (LiveWaves: it covers 40 % of the share, the lace the rest).
                    float laceShare = shareR * lerp(1, 0.5, simW);
                    [branch] if (farCaps < 0.999 && l0 < 0.5)
                    {
                        float speckN = 0;   // flecks: only where a pixel is small enough to show them
                        [branch] if (capPixel < 0.3)
                        {
                            speckN = (VindNoise(float3(q.x / 1.5, q.y / 0.25, 7 + _VindSwell.w * 1.5 + 2 * capPhase0)) - 0.5) / 0.18;
                        }

                        float levelR = 1.17 * VindLevel(laceShare);   // body + 0.6 speck: spread 1.17
                        float laceSharp = smoothstep(levelR, levelR + 0.3, body0 + 0.6 * speckN);
                        float laceSoft = 2 * laceShare * saturate(0.5 + 0.35 * body0);
                        lace = lerp(laceSharp, laceSoft, saturate(capPixel / 0.3)) * (1 - farCaps);
                    }

                    // Foamy inside near the camera (bubbly brightness), greyer at the rim (no flat paper cut-outs, user 95 / 96).
                    float capTex = 1;
                    [branch] if (tornW > 0.001 && active > 0.001)
                    {
                        capTex = lerp(1, lerp(0.7, 1, VindNoise(float3(q.x / 0.45, q.y / 0.22, 5 + _VindSwell.w * 1.3))), tornW) * lerp(0.75, 1, smoothstep(0.3, 0.9, active));
                    }

                    whiteNear = max(0.9 * active * capTex, max(0.3 * lace, whiteSim * (1 - farCaps) * simW)) * (1 - sheenW);
                    vindCapCore = active * (1 - sheenW);
                }

                vindFoam = saturate((whiteNear * farDim + capSheen) * _VindCaps.x);
                vindCapCore = max(vindCapCore, sheenW);   // the sheen already holds the lace's dimmer share
            }

            // Surf where the waves break at the coast (the sea layer's SurfFoam, kept in step with WhitecapsCommon.cginc), on the
            // real crests of the main swell train (its phase as VindDisplacement's train 0) and on high wind-wave crests in the
            // same band (user: surf from swell and wind waves). _VindSurf: x Surf slider, y surf height (m), z / w how much of
            // it is swell / wind waves.
            [branch] if (_VindSurf.x > 0.001 && _VindCoast.w > 0.5 && _VindSurf.y > 0.15 && _VindBench.w < 0.5)
            {
                float2 cuv = (vindAnchor - _VindCoast.xy) / _VindCoast.z;
                float wN = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
                float4 c = tex2Dlod(_VindCoastMap, float4(cuv, 0, 0));
                float4 fetchRaw = tex2Dlod(_VindCoastFetch, float4(cuv, 0, 0));
                float2 fetchM = lerp(1e9, fetchRaw.rg * 1000, wN);   // wind, swell fetch, m
                // Bore lines only near land (~1.5-4 km): over shallow banks far out a big sea broke into stripes in open water
                // (user, 78); there only the scattered breaking pieces and some churned foam stay.
                float nearLand = 1 - smoothstep(1.5, 4, lerp(1e4, fetchRaw.a, wN));
                float swellFetch = fetchM.y;
                float dep = lerp(10000, c.x, wN);
                float L = max(_VindSwell.y, 10);
                float exposed = smoothstep(2 * L, 12 * L, swellFetch);   // swell arrives here (sheltered bays filled with white, user)
                // Breaking height here, as the 3D waves' own: swell dimmed in its shadow, wind waves lower at short fetch (the
                // offshore height of both put the surf far out in high seas, user). Breakers start at a depth of ~1.3 x it
                // (scattered: only the bigger waves), the break line sits at ~0.75-1 x, and from ~1 x in to the waterline is the
                // surf zone (the old band at 0.8-1.75 x the offshore height moved out to sea, leaving the beach clear, user).
                float hSwell = _VindSurf.y * _VindSurf.z * (0.35 + 0.65 * smoothstep(150, max(_VindLee.y, 200), swellFetch));
                float hWind = _VindSurf.y * _VindSurf.w * sqrt(saturate(fetchM.x / max(_VindLee.x, 1))) * smoothstep(50, 400, fetchM.x);
                float hb = max(sqrt(hSwell * hSwell + hWind * hWind), 0.3);
                float band = smoothstep(1.3 * hb, 1.0 * hb, dep) * smoothstep(0.55 * hb, 0.75 * hb, dep);
                float edgeBand = band * exposed;
                // The surf zone wherever either kind of wave arrives (wind waves need no swell exposure).
                float arrives = saturate(1.5 * (hSwell * exposed + hWind) / hb);
                float flatZone = smoothstep(1.05 * hb, 0.85 * hb, dep) * smoothstep(0.03, 0.2, dep) * arrives;   // up to the waterline
                float surf = 0;
                [branch] if (edgeBand + flatZone > 0.01)
                {
                    float chop = saturate(_VindSea.x);
                    bool realistic = _VindSea.y > 0.5;
                    float T = _VindSwell.w;
                    float2 dir = float2(cos(_VindSwell.x), sin(_VindSwell.x));
                    float2 p = realistic ? vindAnchor : vindAnchor - dir * (_VindSea.w / 0.9);
                    float along = dot(p, dir), across = dot(p, float2(-dir.y, dir.x));
                    float2 dl = normalize(dir + c.zw * wN * _VindSea.z + 1e-5);   // local wave direction, bent by the coast
                    float acrossL = dot(p, float2(-dl.y, dl.x));                  // along the local crest
                    float speed = 1.25 * sqrt(L);
                    // Not wrapped (frac): the crest number must follow each crest (user: surf reset after each animation).
                    float travel = realistic ? speed * T / L : 0;
                    float groups = along - (realistic ? 0.5 * speed * T : 0);
                    float bendScale = lerp(6, 4, chop);
                    float bend = VindNoise(float3(groups / (bendScale * L), across / (bendScale * 1.6 * L), 40 + T / 900)) - 0.5;
                    float far = 3 * (VindNoise(float3(VindTurn(float2(groups / (40 * L), across / (60 * L)), 0.2), 130 + T / 3000)) - 0.5);
                    float pieceShift = chop > 0.01 ? 0.3 * chop * (VindNoise(float3(VindTurn(float2(groups / (3 * L), across / (7 * L)), 0.5), 69 + T / 600)) - 0.5) : 0;
                    // The height is sin(phase) in VindDisplacement: its crest is a quarter wave before the cos crest.
                    float cyc = (along + c.y * wN * _VindSea.z) / L - travel + lerp(0.45, 0.6, chop) * bend + far + pieceShift - 0.25;
                    float crestId = floor(cyc + 0.5);

                    // Breaking pieces along each crest: short, irregular, different on every crest.
                    float sx = acrossL / 45 + crestId * 3.7, sy = crestId * 1.3;
                    float warp = VindFbm2(float2(sx * 0.7, sy + 5), 71) - 0.5;
                    float sectionArg = VindFbm2(float2(sx + 1.5 * warp, sy), 21) + 0.45 * (edgeBand - 0.5);
                    float pieceSize = 0.6 + 0.8 * VindFbm2(float2(sx * 1.3 + 9, sy), 81);
                    float ph = frac(cyc + 0.5) - 0.5 + 0.08 * (VindFbm2(float2(sx * 0.8 + 3, sy + 2), 91) - 0.5);   // 0 at the crest
                    float width = 0.3 * pieceSize * (0.3 + 1.4 * VindFbm2(vindAnchor / 18, 101));
                    float front = smoothstep(-width, -0.2 * width, ph) * (1 - smoothstep(0.03, 0.12, ph));
                    float trail = ph < -width ? exp((ph + width) / 0.18) * 0.6 : 0;
                    float body = max(front, trail) * smoothstep(0.55, 0.65, sectionArg) * edgeBand;

                    // Puffy clumps with holes for the outline, streaky along the crest inside; even when metres are below a pixel.
                    float e = 0.03 + 0.1 * saturate(capPixel / 4);
                    float tt = 0.7 - 0.66 * body;
                    float clumps = VindFbm2(vindAnchor / 18, 31);
                    float holes = 1, streakTex = 0.85;   // their fine detail only where a pixel is under 3 m
                    [branch] if (capPixel < 3)
                    {
                        holes = lerp(smoothstep(0.28 - e, 0.34 + e, VindFbm2(vindAnchor / 4, 41) + 0.3 * body), 1, saturate(capPixel / 3));
                        float streak = VindFbm2(float2(acrossL / 10, ph * L / 2.5 + crestId * 7), 111);
                        streakTex = lerp(0.55 + 0.45 * smoothstep(0.3, 0.7, streak), 0.85, saturate(capPixel / 3));
                    }
                    surf = smoothstep(tt - e, tt + e, clumps) * holes * streakTex * step(0.001, body);
                    surf *= saturate(1.5 * _VindSurf.z);   // the swell's share of the breaking waves

                    // Surf zone: past the break line every crest has broken and rolls on to the waterline as a bore of white
                    // water that stays white; behind it torn foam fades but never quite clears before the next bore (user: in
                    // high seas only thin bores behind the broken pieces, the beach looked clear).
                    [branch] if (flatZone > 0.01)
                    {
                        float broken = max(smoothstep(0.5, 0.68, sectionArg), smoothstep(0.95 * hb, 0.7 * hb, dep));
                        // Bores in irregular pieces of their own width that thin out as they roll in (one even, fully white
                        // line per crest across a wide storm surf zone read as tidy stripes, user 77).
                        float piece = VindFbm2(float2(acrossL / (25 + 8 * hb), crestId * 2.9 + 0.4), 131);
                        float rolled = saturate((0.95 * hb - dep) / max(0.95 * hb, 0.1));   // 0 at the break line, 1 at the waterline
                        float boreW = clamp((3 + 2 * hb) / L, 0.04, 0.15) * (0.6 + 0.8 * VindFbm2(float2(acrossL / 30, crestId * 1.7), 137));
                        float bore = smoothstep(-boreW, -0.3 * boreW, ph) * (1 - smoothstep(0.0, 0.04, ph)) * broken
                                   * smoothstep(0.3 + 0.25 * rolled, 0.5 + 0.25 * rolled, piece) * lerp(1, 0.55, rolled) * nearLand;
                        float left = ph < -boreW ? exp((ph + boreW) / 0.3) : 1;   // fades as the bore moves on
                        float threads = 1 - abs(2 * VindFbm2(float2(acrossL / 40, ph * L / 6 + crestId * 5), 51) - 1);
                        float streaks = smoothstep(0.78, 0.9, threads) * left * broken * nearLand;
                        float2 qs = p - dl * (realistic ? 0.3 * speed * T : 0);
                        // Torn lace, not flat sheets (sharp-edged flat patches read as pale glassy discs, user); denser in a
                        // big sea, so a storm surf zone reads as churned white water.
                        float bigSea = smoothstep(1.5, 5, hb);
                        float lace = smoothstep(0.42 - 0.12 * bigSea, 0.72 - 0.08 * bigSea, VindFbm2(qs / 6, 57 + T / 60)) * smoothstep(0.3 - 0.1 * bigSea, 0.6, VindFbm2(qs / 25, 51 + T / 120));
                        float bed = lace * (0.25 + 0.5 * left) * broken * lerp(0.4, 1, nearLand);
                        float zone = max(max(bore * (0.7 + 0.25 * streakTex), streaks * 0.55), bed * (0.6 + 0.2 * bigSea)) * flatZone;
                        surf = max(surf, zone);
                    }
                }

                // Wind waves breaking in the same band (any shore the wind blows onto: no swell exposure needed, the lee in
                // their height keeps sheltered shores calm), torn along the wind like the whitecaps.
                [branch] if (band > 0.01 && _VindSurf.w > 0.01)
                {
                    if (!hWDone)
                    {
                        hW = _VindLen.w * VindWindTile(_VindDisp1, _VindDisp1B, vindAnchor, _VindLen.y, mixer, vindWarpM).y;   // medium tile only, scaled up to the whole height spread; half the lookups
                    }

                    // About a fifth of the band breaking at once, in pieces ~3 m along the wind, ~8 m along the crest (every
                    // crest above 0.4 standard deviations, white along its whole length, made solid sheets, user).
                    float hN = 4 * hW * lee / max(_VindFoam.y, 0.05);
                    float tornN = (VindFbm2(float2(q.x, q.y / 2.67) / (3 * sqrt(_VindLen.x / 40)), 121 + _VindSwell.w * 0.4) - 0.5) / 0.12;
                    float levelS = VindLevel(0.2 * band);
                    float eS = 0.12 + 0.35 * saturate(capPixel / 2);
                    float windSurf = smoothstep(levelS - eS, levelS + eS, 0.6 * hN + 0.8 * tornN) * smoothstep(0.01, 0.1, band);
                    surf = max(surf, 0.9 * windSurf * saturate(1.5 * _VindSurf.w));
                }

                #ifdef VIND_SURF_PREVIEW
                    if (_VindSurfDesign > 0.5) surf = VindSurfPreview(vindAnchor, dep, c, wN, exposed, capPixel);   // editor-only surf previews (VindTests)
                #endif
                vindFoam = vindFoam + saturate(surf * _VindSurf.x) * 0.9 * (1 - vindFoam);
                vindCapCore = max(vindCapCore, saturate(surf * _VindSurf.x));   // surf is dense white water: lit as a cap's core
            }
        }
    #endif

    // Apply reflection and reflection if applicable
    half3 indirectSpecular = 0;
    fragColor = ApplyWaterEffects(INPUT, tangentSpaceWaveNormal, fragColor, pixelDir, pixelDist, indirectSpecular);

    // Get the material properties
    half smoothness = INPUT.uv2.x * specularity;
    #if WAVES
        // Slope variance the normals cannot show widens the sun glint (GGX: alpha^2 + 2 x variance; alpha = (1 - smoothness)^2).
        [branch] if (vindVar > 1e-5)
        {
            float a = (1 - smoothness) * (1 - smoothness);
            smoothness = 1 - sqrt(sqrt(a * a + 2 * vindVar));
        }
    #endif
    half metallic = INPUT.uv2.y;
    half emissiveStrength = INPUT.uv2.z;

    // Compute emission and reduce base color based accordingly
    half3 emission = 0;
    if (emissiveStrength > 0)
    {
        emission = fragColor.rgb * emissiveStrength;
        fragColor.rgb *= 1 - saturate(emissiveStrength);
    }

    // Not with the camera under water (Juno's UNDERWATER): Juno draws no glint there, so taking its glint off left negative
    // light towards the sun, black with red / blue noise (user, 110); Juno's own under-water look is kept as it is.
    float cloudSun = 1;   // sun transmittance under Volken's clouds (set below)
    #if WAVES && UNITY_PASS_FORWARDBASE && !UNDERWATER
        // Juno lights the water like a surface (sun x N.L on the reflection / refraction colour): with the steep 3D waves and
        // their fine detail that shaded the sea like rock or snow (user, 47-49). The sun and sky light now use a smoother
        // normal (the 3D waves flattened to 35 %, no detail); the detail keeps its Fresnel (ApplyWaterEffects, above) and its
        // own sun glint, which replaces Juno's (Unity's GGX terms, as Juno's lighting): Juno's broad glint from the smooth
        // normal is taken off and a sharp one on the drawn normals added, so sparkles sit on the facets that face the sun,
        // thin out away from its reflection and leave blue water between (user, 70 / 71: glare across the whole view).
        [branch] if (_VindFade.z > 0.5)
        {
            float3 detailNormal = INPUT.worldNormal;
            float3 up = normalize(INPUT.worldPosition.xyz - _planetCenter);
            float3 smoothNormal = normalize(lerp(up, vindShapeNormal, 0.35));
            float3 lightDir = GetLightDirection(INPUT.worldPosition.xyz);
            float3 toCamera = -pixelDir;
            float3 halfDir = normalize(lightDir + toCamera);
            half3 specColor = lerp(unity_ColorSpaceDielectricSpec.rgb, fragColor.rgb, metallic);
            // Juno's: its roughness as Unity clamps it (0.002); the detail's: smooth water (0.03), widened only by the slopes
            // the drawn normals cannot show (vindVar: far away, where the detail is below a pixel, the smooth glare from
            // altitude). Worked out in float.
            float alphaJ = max(PerceptualRoughnessToRoughness(SmoothnessToPerceptualRoughness(smoothness)), 0.002);
            float alphaD = sqrt(0.03 * 0.03 + 2 * vindVar);
            float termJ = 0, termD = 0;
            [unroll] for (int g = 0; g < 2; g++)
            {
                float3 n = g == 0 ? detailNormal : smoothNormal;
                float a = g == 0 ? alphaD : alphaJ;
                float nl = saturate(dot(n, lightDir)), nv = abs(dot(n, toCamera)), nh = saturate(dot(n, halfDir));
                float term = SmithJointGGXVisibilityTerm(nl, nv, a) * GGXTerm(nh, a) * UNITY_PI;
                #ifdef UNITY_COLORSPACE_GAMMA
                    // As Unity's BRDF1 in gamma colour space (Juno's): square root before N.L. Without it the subtraction
                    // took far more than Juno's highlight and the glitter path showed pure black patches (user, 73 / 74).
                    term = sqrt(max(1e-4, term));
                #endif
                term = max(0, term * nl);
                termD = g == 0 ? term : termD;
                termJ = g == 0 ? termJ : term;
            }

            UNITY_LIGHT_ATTENUATION(vindAtten, INPUT, INPUT.worldPosition.xyz);
            // Balanced (mean: the drawn slopes' own glint, not Juno's on top), with a floor: at most 75 % of Juno's glint is
            // taken off, so the glitter path never turns black (user, 65: a hole where a subtraction went below zero); capped
            // for half precision.
            // Only where the drawn detail is resolved (up to ~1-4 fine-tile texels per pixel): further out our glint is the
            // smooth, wide glare, weaker than Juno's sharp peak at its centre, and the subtraction left a dark oval inside the
            // glitter path (user, 105). There it only adds to Juno's, never takes off.
            float resolved = 1 - smoothstep(1.0 / 256, 4.0 / 256, length(vindDX) + length(vindDY));
            float glint = clamp(termD - termJ, -0.75 * termJ * resolved, 200);
            glint = glint == glint ? glint : 0;   // NaN guard
            glint *= 1 - _VindFade.w;   // Juno's own glint alone just below the hand-over to its water
            // Under Volken's clouds (VolkenCloudShadow.cginc) the sun's glint goes with the cloud's transmittance R, the sun's
            // diffuse light does not (Volken's sea pass darkens the sea): Juno's lighting below gets the sun x R (its glint and
            // diffuse), its diffuse part (Unity's BRDF1 as Juno's: Disney diffuse on the same normal) is added back x (1 - R),
            // and ours and the crest glow are x R. Exact, no estimate of Juno's glint taken off: subtracting it under R ~ 0
            // left a black blob up to the horizon (user, 297 / 298).
            cloudSun = VindCloudSun(INPUT.worldPosition.xyz);
            [branch] if (cloudSun < 1)
            {
                half3 diffColor, specOut;
                half oneMinusRefl;
                diffColor = DiffuseAndSpecularFromMetallic(fragColor.rgb, metallic, specOut, oneMinusRefl);
                float nl = saturate(dot(smoothNormal, lightDir)), nv = abs(dot(smoothNormal, toCamera));
                float lh = saturate(dot(lightDir, halfDir));
                half diffuseTerm = DisneyDiffuse(nv, nl, lh, SmoothnessToPerceptualRoughness(smoothness)) * nl;
                emission += (1 - cloudSun) * diffColor * diffuseTerm * INPUT.lightColor.rgb * vindAtten;
            }
            // Crest glow (user, 92): sunlight through the thin top of a high crest glows blue-green. Only there: crest tops
            // of the big waves (height above ~1 standard deviation) on steep faces turned to the camera, looking within ~30
            // degrees of a sun lower than ~30 degrees, a third of the first strength (it lit whole wave faces azure, 97 / 98).
            float3 sunFlat = lightDir - up * dot(lightDir, up), viewFlat = pixelDir - up * dot(pixelDir, up);
            float toward = saturate(dot(viewFlat, sunFlat) * rsqrt(max(dot(viewFlat, viewFlat) * dot(sunFlat, sunFlat), 1e-8)));
            float sunUp = dot(lightDir, up);
            float glowSun = smoothstep(0, 0.05, sunUp) * (1 - smoothstep(0.3, 0.5, sunUp)) * smoothstep(0.85, 0.97, toward);
            [branch] if (glowSun > 0.001 && pixelDist < 2000)
            {
                float hTop = _VindLen.w * VindWindTile(_VindDisp1, _VindDisp1B, vindAnchor, _VindLen.y, VindTileMixer(vindAnchor, _VindSwell.w), vindWarpM).y;
                float crestTop = smoothstep(0.2, 0.45, hTop / max(_VindFoam.y, 0.05));
                float steep = saturate((1 - dot(vindShapeNormal, up)) * 8) * saturate(dot(vindShapeNormal, toCamera) * 1.5);
                emission += float3(0.04, 0.25, 0.2) * (crestTop * steep * glowSun * cloudSun) * INPUT.lightColor.rgb * vindAtten;
            }
            emission += glint * cloudSun * FresnelTerm(specColor, saturate(dot(lightDir, halfDir))) * INPUT.lightColor.rgb * vindAtten;
            INPUT.worldNormal = smoothNormal;
        }
    #endif

    // Apply standard lighting and atmospheric effects
    v2f litInput = INPUT;
    litInput.lightColor.rgb *= cloudSun;   // the sun under Volken's clouds, for Juno's lighting only (diffuse added back above)
    fragColor = ApplyStandardLightingAndAtmosphere(fragColor, metallic, smoothness, emission, pixelDir, pixelDist, 1, litInput, indirectSpecular);

    // Dither
    //fragColor.xyz = Dither(fragColor, float4(INPUT.worldPosition.xyz, 0), .05);

    #if WAVES
        float3 capColor = float3(0.9, 0.93, 0.95) * saturate(INPUT.lightColor.rgb + 0.15);
        // Foam lit as a rough white surface on the wave (sun x wrapped N.L of the wave shape, with shadows, plus sky light), a
        // bright core and greyer, thinner edges: flat full-white caps read louder than their real share (user, preview
        // Drafts/CapShade).
        [branch] if (vindFoam > 0.001)
        {
            float3 capL = GetLightDirection(INPUT.worldPosition.xyz);
            UNITY_LIGHT_ATTENUATION(capAtten, INPUT, INPUT.worldPosition.xyz);
            float capNL = saturate(dot(vindShapeNormal, capL) * 0.7 + 0.3);
            float capCore = saturate(vindCapCore * 1.2);
            float3 capSky = 0.4 * saturate(INPUT.lightColor.rgb) + 0.06;
            // Foam is partly see-through: lit from behind (looking towards the sun) it glows, so caps stay brighter than the
            // glitter around them (user, 84 / 88: invisible towards the sun, grey wave faces turned away from it).
            float capBack = pow(saturate(dot(pixelDir, capL)), 4);
            capColor = 0.85 * (saturate(INPUT.lightColor.rgb) * (capNL + 0.8 * capBack) * capAtten + capSky) * lerp(0.72, 1.0, capCore);
            vindFoam *= lerp(0.7, 1.0, capCore);
        }

        fragColor.rgb = lerp(fragColor.rgb, capColor, saturate(vindFoam));
    #endif

    #if BLEND_SCALED_SPACE
        // Cameras the grab is not aligned with (e.g. reflection probes) keep the clamped quad color.
        float unaligned = 1 - _sceneCameraRendering;
        half4 scaledSpace = tex2Dproj(_ScaledSpaceTerrainTexture, UNITY_PROJ_COORD(INPUT.screenGrabPos));
        return lerp(scaledSpace, lerp(fragColor, clamp(fragColor, 0, _maxColorValue), unaligned), max(_quadToScaledTransition, unaligned));
    #else
    return clamp(fragColor, 0, _maxColorValue);
    #endif
}

#if WAVES

    [UNITY_domain("tri")]
    [UNITY_outputcontrolpoints(3)]
    [UNITY_outputtopology("triangle_cw")]
    [UNITY_partitioning("fractional_odd")]
    [UNITY_patchconstantfunc("MyPatchConstantFunction")]
    TessellationControlPoint hull(InputPatch<TessellationControlPoint, 3> patch, uint id : SV_OutputControlPointID) {
        return patch[id];
    }

    [UNITY_domain("tri")]
    v2f domain(TessellationFactors factors, OutputPatch<TessellationControlPoint, 3> patch, float3 barycentricCoordinates : SV_DomainLocation) {
        vertInput data;

        #define DOMAIN_INTERPOLATE(fieldName) data.fieldName = \
		    patch[0].fieldName * barycentricCoordinates.x + \
		    patch[1].fieldName * barycentricCoordinates.y + \
		    patch[2].fieldName * barycentricCoordinates.z;

        DOMAIN_INTERPOLATE(vertex)
        DOMAIN_INTERPOLATE(normal)
        DOMAIN_INTERPOLATE(vertColor)
        DOMAIN_INTERPOLATE(uv)
        DOMAIN_INTERPOLATE(uv2)
        DOMAIN_INTERPOLATE(uv3)

        return vert(data);
    }

#endif

#endif