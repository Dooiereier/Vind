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
    sampler2D _VindDisp0;
    sampler2D _VindDisp1;
    sampler2D _VindCoastFetch;     // Vind coast map: R wind fetch, G swell shelter, km
    sampler2D _VindNorm0;          // live-wave normal map of the fine tile (a = x, g = y, b = z): fine detail on the moving surface
    float _VindDetail;             // strength of that detail (Live wave strength)
    sampler3D _VindNoiseTex;       // the sea layer's noise texture
    sampler2D _VindCoastMap;       // coast map: G swell delay, BA its gradient
    float4 _VindSea;               // x: sea shape (choppy), y: 1 = realistic speeds, z: coast effect, w: calm drift (m)
    float4 _VindFoam;              // x: crest foam strength (wind), y: fully grown wind-sea Hs, m
    float4x4 _VindWorldToAnchor;
    float4 _VindEast, _VindNorth, _VindUp;   // anchor axes in world
    float4 _VindLen;               // x, y: wind tile sizes, m; z: sideways (choppy) share of the wind waves
    float4 _VindFade;              // x: full waves up to, y: flat from (m from the camera); z: 1 = Vind waves on
    float4 _VindSwell;             // x: travel angle (rad, anchor frame), y: length, m; z: amplitude per unit strength, m; w: time, s
    float4 _VindCoast;             // xy: coast map origin, z: size, m; w: 1 = coast map on
    float4 _VindLee;               // x: grown fetch, m; y: swell shadow end, m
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


#include "Assets/ModTools/Content/Shaders/SrStandardConstants.cginc"
#include "Assets/ModTools/Content/Shaders/SrStandardShaderData.cginc"
#include "Assets/ModTools/Content/Shaders/Sr2ShaderStructures.cginc"
#include "Assets/ModTools/Content/Shaders/SrStandardEffects.cginc"
#include "Assets/ModTools/Content/Shaders/Utils.cginc"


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
                // depth to the sea floor kept per vertex (raised with the waves) is the floor for both.
                [branch] if (_VindFade.z > 0.5)
                {
                    minDepth = max(minDepth, INPUT.vertColor.a);
                    undistortedDepth = max(undistortedDepth, INPUT.vertColor.a);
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
                depth = _VindFade.z > 0.5 ? max(depth, INPUT.vertColor.a) : depth;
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
            float4 reflectionDistortionUVs = float4(screenPos.xy + reflectionDistortion, screenPos.zw);

            // Sample the reflection texture
            half3 reflection = tex2Dproj(_WaterReflectionTexture, UNITY_PROJ_COORD(reflectionDistortionUVs)).rgb;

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

    // Apply standard lighting and atmospheric effects
    fragColor = ApplyStandardLightingAndAtmosphere(fragColor, metallic, smoothness, emission, pixelDir, pixelDist, 1, INPUT, indirectSpecular);

    // Dither
    //fragColor.xyz = Dither(fragColor, float4(INPUT.worldPosition.xyz, 0), .05);

    #if WAVES
        fragColor.rgb = lerp(fragColor.rgb, float3(0.9, 0.93, 0.95) * saturate(INPUT.lightColor.rgb + 0.15), saturate(vindFoam));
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