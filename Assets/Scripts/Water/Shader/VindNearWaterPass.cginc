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

        return edgeLength * _ScreenParams.y / (_TessellationEdgeLength * viewDistance);
    }

    TessellationFactors MyPatchConstantFunction(InputPatch<TessellationControlPoint, 3> patch) {

        float3 p0 = mul(unity_ObjectToWorld, patch[0].vertex).xyz;
        float3 p1 = mul(unity_ObjectToWorld, patch[1].vertex).xyz;
        float3 p2 = mul(unity_ObjectToWorld, patch[2].vertex).xyz;

        TessellationFactors f;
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

    float2 VindTurn(float2 v, float a)
    {
        float c = cos(a), s = sin(a);
        return float2(c * v.x - s * v.y, s * v.x + c * v.y);
    }

    // One wind tile, sampled twice: as it is and turned 26 degrees at 1.37x the size, mixed by slow noise, so the tile repeat
    // does not show (user: "the pattern is too repetitive"). The turned sample's sideways vector is turned back.
    float3 VindWindTile(sampler2D tex, float2 xy, float len, float mixer)
    {
        float3 a = tex2Dlod(tex, float4(xy / len, 0, 0)).xyz;
        float3 b = tex2Dlod(tex, float4(VindTurn(xy, -0.45) / (1.37 * len) + 0.31, 0, 0)).xyz;
        b.xz = VindTurn(b.xz, 0.45);
        return (a * (1 - mixer) + b * mixer) / sqrt((1 - mixer) * (1 - mixer) + mixer * mixer);
    }

    // Vind's wave displacement at a world point, world metres. windHeight: the wind waves' height alone (crest foam).
    float3 VindDisplacement(float3 worldPos, out float windHeight)
    {
        float2 xy = mul(_VindWorldToAnchor, float4(worldPos, 1)).xy;
        float T = _VindSwell.w;
        float mixer = smoothstep(0.3, 0.7, VindNoise(float3(xy / 230, 5, T / 400)));
        float3 wind = VindWindTile(_VindDisp0, xy, _VindLen.x, mixer) + VindWindTile(_VindDisp1, xy, _VindLen.y, mixer);   // (east, height, north)

        // Lee and fetch like the sea layer's wind sea, swell shadow behind land; swell delay (coast bending) from the coast map.
        float windScale = 1, swellScale = 1, D = 0;
        float2 gD = 0;
        [branch] if (_VindCoast.w > 0.5)
        {
            float2 cuv = (xy - _VindCoast.xy) / _VindCoast.z;
            float wMap = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
            float2 f = tex2Dlod(_VindCoastFetch, float4(cuv, 0, 0)).rg * 1000;
            float fetch = lerp(1e9, f.x, wMap), shelter = lerp(1e9, f.y, wMap);
            windScale = sqrt(saturate(fetch / max(_VindLee.x, 1))) * smoothstep(50, 400, fetch);
            swellScale = 0.35 + 0.65 * smoothstep(150, max(_VindLee.y, 200), shelter);
            float4 cm = tex2Dlod(_VindCoastMap, float4(cuv, 0, 0));
            D = cm.y * wMap * _VindSea.z;
            gD = cm.zw * wMap * _VindSea.z;
        }

        float3 d = float3(wind.x * _VindLen.z, wind.y, wind.z * _VindLen.z) * windScale;
        windHeight = d.y;

        // Swell: the sea layer's three swell trains (WaveSet, swell branch) with the same phase - crest speed, bends, slow
        // curves, sets - as height a sin(phase) (the layer shades their slope a cos(phase)), Gerstner sideways shift on top.
        // The drawn swell lines then sit on the real crests, so they can stay on near the camera (no hard edge, user).
        static const float angles[3] = { 0, 0.06, -0.09 };
        static const float lengths[3] = { 1, 0.82, 0.68 };
        static const float amps[3] = { 1, 0.85, 0.6 };
        float chop = saturate(_VindSea.x);
        bool realistic = _VindSea.y > 0.5;
        [unroll] for (int t = 0; t < 3; t++)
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
        }

        return _VindEast.xyz * d.x + _VindNorth.xyz * d.z + _VindUp.xyz * d.y;
    }

    float3 VindDisplacement(float3 worldPos)
    {
        float windHeight;
        return VindDisplacement(worldPos, windHeight);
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

        // Vind's waves near the camera, Juno's sine waves faded in towards the edge of the swapped tiles (no seam there).
        float vindW = _VindFade.z * (1 - smoothstep(_VindFade.x, _VindFade.y, distToVertex)) * waterDepthReduction;
        waveOffset *= 1 - vindW;
        v.vertex += float4(normalize(v.normal) * waveOffset, 0);
        [branch] if (vindW > 0.001)
        {
            // Normal of the displaced surface from two neighbours 1 m east and north (lighting and normal maps follow the waves).
            float3 p0 = OUT.worldPosition.xyz;
            float3 d0 = VindDisplacement(p0) * vindW;
            float3 pe = p0 + _VindEast.xyz, pn = p0 + _VindNorth.xyz;
            float3 de = VindDisplacement(pe) * vindW, dn = VindDisplacement(pn) * vindW;
            float3 nrm = normalize(cross((pe + de) - (p0 + d0), (pn + dn) - (p0 + d0)));
            nrm *= sign(dot(nrm, OUT.worldNormal));
            OUT.worldNormal = normalize(lerp(OUT.worldNormal, nrm, vindW));
            float3 bitangentGen = float3(1, 0, TangentEpsilon * (sign(1 - abs(OUT.worldNormal.x) - TangentEpsilon) - 1));
            OUT.bitangentDir = float4(normalize(cross(OUT.worldNormal, bitangentGen)), 0);
            OUT.tangentDir = float4(normalize(cross(OUT.worldNormal, OUT.bitangentDir)), 0);
            v.vertex.xyz += mul((float3x3)unity_WorldToObject, d0);
            waveOffset += dot(d0, _VindUp.xyz);   // for the water depth below (shallows / foam)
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

    fixed3 tangentSpaceWaveNormal = fixed3(0, 0, 1);
    #if DISTANCE_BLENDED_TEXTURES

        #if DISTANCE_BLENDED_TEXTURES_FAST

            // Unpack the blend strengths from the tangent and bitanget.
            float2 blendStrengths = float2(INPUT.tangentDir.w, INPUT.bitangentDir.w);

            // Upack the specularity from the ambient light.
            specularity = INPUT.ambient.w;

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
        // small waves (user: 3D waves hard to see, compare SFS2). Full out to the end of the wave fade, gone ~0.8 km later,
        // where the sea layer's own wind-sea shading is back.
        float2 vindAnchor = mul(_VindWorldToAnchor, float4(INPUT.worldPosition.xyz, 1)).xy;
        float2 vindXY = vindAnchor / _VindLen.x;
        float2 vindXY2 = VindTurn(vindAnchor, -0.45) / (1.37 * _VindLen.x) + 0.31;
        float2 vindDX = ddx(vindXY), vindDY = ddy(vindXY), vindDX2 = ddx(vindXY2), vindDY2 = ddy(vindXY2);
        float vindFoam = 0;
        [branch] if (_VindFade.z > 0.5)
        {
            float detailFade = (1 - smoothstep(_VindFade.y, _VindFade.y + 800, pixelDist)) * _VindDetail;
            float mixer = smoothstep(0.3, 0.7, VindNoise(float3(vindAnchor / 230, 5, _VindSwell.w / 400)));
            float3 c1 = tex2Dgrad(_VindNorm0, vindXY, vindDX, vindDY).agb * 2 - 1;
            float3 c2 = tex2Dgrad(_VindNorm0, vindXY2, vindDX2, vindDY2).agb * 2 - 1;
            float2 s1 = -c1.xy / max(c1.z, 0.3), s2 = VindTurn(-c2.xy / max(c2.z, 0.3), 0.45);
            float2 sl = (s1 * (1 - mixer) + s2 * mixer) / sqrt((1 - mixer) * (1 - mixer) + mixer * mixer) * detailFade;
            INPUT.worldNormal = normalize(INPUT.worldNormal - _VindEast.xyz * sl.x - _VindNorth.xyz * sl.y);

            // Whitecaps on the real crests (user: flat whitecap specks looked silly on 3D waves): where the wind waves are high,
            // broken into small flecks that move with the crest, faded out with the waves.
            [branch] if (_VindFoam.x > 0.001 && pixelDist < _VindFade.y)
            {
                // Wind-wave height only (four look-ups; the swell part is not needed here).
                float hW = VindWindTile(_VindDisp0, vindAnchor, _VindLen.x, mixer).y + VindWindTile(_VindDisp1, vindAnchor, _VindLen.y, mixer).y;
                float crest = smoothstep(0.45, 0.9, hW / max(_VindFoam.y, 0.05));
                float fleck = smoothstep(0.45, 0.7, VindFbm2(vindAnchor / 1.7, 61 + _VindSwell.w * 0.5));
                vindFoam = crest * lerp(0.4, 1, fleck) * _VindFoam.x * (1 - smoothstep(_VindFade.x, _VindFade.y, pixelDist));
            }
        }
    #endif

    // Apply reflection and reflection if applicable
    half3 indirectSpecular = 0;
    fragColor = ApplyWaterEffects(INPUT, tangentSpaceWaveNormal, fragColor, pixelDir, pixelDist, indirectSpecular);

    // Get the material properties
    half smoothness = INPUT.uv2.x * specularity;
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