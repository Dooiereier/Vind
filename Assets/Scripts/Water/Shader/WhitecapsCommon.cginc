// Shared code of the Vind sea shaders (Whitecaps.shader: both passes + utility passes; WhitecapsSea.shader: the sea pass
// alone when there are no whitecaps or surf; WhitecapsOne.shader: both in one draw). See Whitecaps.shader for the overview.
#ifndef VIND_WHITECAPS_COMMON
#define VIND_WHITECAPS_COMMON
            #include "UnityCG.cginc"
            #include "VolkenCloudShadow.cginc"

            float4x4 _WorldToAnchor;   // world -> (east, north, up) metres from the anchor
            float3 _PlanetCenterWorld;
            float3 _SunDirWorld;       // towards the sun
            float3 _SunColor;
            float _WindSpeed;          // m/s at the surface
            float _OnsetSpeed;         // m/s where whitecaps start (9 kts)
            float _FullSpeed;          // m/s where the fade-in is complete (12 kts)
            float _WindAngle;          // downwind direction in the anchor frame, radians from east towards north
            float _FoamTime;           // seconds
            float _FoamDrift;          // metres the crests have moved downwind
            float _Strength;           // overall multiplier (1 = natural look)
            float _WaveShade;          // 1 = near specks shaded like small breaking waves, 0 = flat white (panel switch)
            float _CapsOn;             // 1 = whitecaps on and wind above the onset
            float _PatternStrength;    // swell contrast: 0 off, 1 default (Wave settings slider)
            float _PatternLength;      // m, wind-sea peak length (Pierson-Moskowitz, from the wind)
            float _PatchStrength;      // roughness variation (gust patches, streaks): 0.5 x the Wind patches slider
            // Wave settings sliders (Advanced Settings), 1 = default each. No distance fades (user choice): only the anti-moiré
            // limit of the far wave lines remains.
            float _SpeckBright;        // specks
            float _LineLimit;          // px: a wave train is at half contrast where one wave is this long on screen (anti-raster)
            float _WindSea;            // contrast of the wind-sea waves (Wave settings slider; _PatternStrength = swell contrast)
            float _SwellHeight;        // swell height setting: 0 none, 1 moderate, 3 heavy
            float _SwellLength;        // m, swell crest spacing (setting)
            float _SwellAngle;         // swell travel direction in the anchor frame, radians from east towards north
            float _RealSpeed;          // 1 = realistic wave speeds (Settings), 0 = calm shared drift
            // Speed-ups (Settings > Performance, each 1 = on, for comparing frame rates):
            float _FastSwell;          // one swell field where both wrap fields agree (open sea) instead of two
            float _NarrowBlend;        // cross-fade between two preset directions only in a narrow band (both drawn there)
            float _SkipFaint;          // skip wave trains whose filtered strength is below 3 % (else 1 %)
            float _FastRough;          // whitecap pass: roughness without the drifting gust patches
            float _SlickStrength;      // calm-sea marbled slicks: 0.4 x the Calm slicks slider, more near the surface (C#)
            float _RagReach;           // how far out the torn whitecap edges reach (slider / 250 m; 1 = default)
            float _CapSuppress;        // share of the patches' whitecap suppression kept: 1 low down, 0.5 from 200 km (user)
            float _FarReach;           // Distant whitecaps slider 0..1: how far out the dots last (dim first, then fade out)
            float _SpeckOne;           // one speck size (the small ones, carrying the whole white share) instead of two
            float _FewTrains;          // choppy sea: 1 extra wind-sea train (stronger) instead of 3
            float _FastGlint;          // sea pass: roughness without the drifting gust patches (glint, wind sea)
            float _WakeScale;          // length factor of the calm lee behind land (1 at 8 m/s wind)
            float _Surf;               // surf strength (Surf brightness slider, 1 = default, 0 = off)
            sampler2D _LandMask;       // coarse land map (LandMask.cs): R depth, m (-1 on land)
            float4 _LandOrigin;        // xy corner, z size, anchor-frame metres
            float _LandOn;
            float _Choppy;             // sea shape 0 = parallel swell lines .. 1 = short-crested (auto from the wind or slider)
            sampler2D _CoastMap;       // R depth below sea level m, G swell delay m, BA delay gradient (CoastMap.cs)
            sampler2D _CoastFetch;     // R wind fetch, G swell fetch, km; B wind wake; A distance to land, km
            sampler2D _LiveFine;       // live waves (LiveWaves.cs): tileable normal maps (a = x, g = y, b = z), anchor-frame axes
            sampler2D _LiveMed;
            float4 _LiveLen;           // x fine, y medium tile size, m
            float _LiveOn;             // 1: the wind sea is the live waves instead of the procedural trains
            sampler2D _CoastFetchOld;
            sampler2D _CoastMinus;     // second swell field: R delay m, GB gradient (wraps round the other side of islands)
            sampler2D _CoastMinusOld;
            float4 _CoastOrigin;       // xy = map corner, z = size (anchor-frame m), w = weight of this map vs the old one
            sampler2D _CoastMapOld;    // previous map while it fades out
            float4 _CoastOriginOld;    // as above; w = 1 while there is an old map, 0 otherwise
            float _FetchFull;          // m, fetch at which the wind sea counts as grown (0.1 x 2240 x wind^2 x lee length slider)
            float _LeeLength;          // lee length slider (1 = default): scales how far calm lanes behind land reach
            float _SwellWaveHeight;    // m, swell height (its shoaling stops where it breaks, depth ~1.3 x H)
            float _SurfHeight;         // m, swell and wind waves together (WhitecapLayer.SurfHeight): the surf line breaks at ~1.3 x H
            float _CoastEffect;        // strength of the coast effects on the swell (Wave settings slider, 1 = default)
            float _CoastOn;            // 1 = a map is built
            float4 _MinWave;           // leftover waves: x real wind, y live-wave spectrum wind, z / w least wind near coasts / far out, m/s
            #define OFFSHORE_START 0.5  // km from land: leftover-wave ramp (NearWaves.OffshoreStartKm / OffshoreFullKm)
            #define OFFSHORE_FULL 8
            float _SunWaves;           // sun on the swell (Wave settings slider)
            float _SkyReflect;         // 1: Fresnel sky reflection, 0: the older fixed tilt shading (Wave settings switch)
            float4 _Waves3D;           // x, y: 3D waves full up to / flat from (m from the camera); z: 1 = on (NearWaves.cs)

            struct v2f
            {
                // Centroid: required for the conservative depth output (VindSeaDepth; D3D11 rejected the default
                // interpolation, "Interpolation mode for PS input position must be linear_noperspective_centroid", and the whole
                // layer failed to load); the same position without MSAA.
                noperspective centroid float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;
                float3 world : TEXCOORD1;
                float4 screen : TEXCOORD2;
            };

            float _HalfRes;            // 1 = sea pass looks the pattern up in _SeaPatternTex (Performance: Wave resolution Half / Third)
            sampler2D _SeaPatternTex;  // half-res sea factor for the camera now rendering (pass 3)
            float4 _RayBL, _RayTL, _RayTR, _RayBR;   // that camera's corner view rays, world (pass 3)
            float3 _SeaCamPos;         // that camera's position, world
            float _SeaRadius;          // sea level radius, m
            float _RoughCache;         // 1 = roughness read from the baked maps below (Settings > Performance)
            sampler2D _RoughNear;      // baked roughness: R roughness, G foam rows; 80 km around the camera
            sampler2D _RoughFar;       // the same over 800 km, coarser
            float4 _RoughNearOrigin;   // xy corner, z size, anchor-frame m
            float4 _RoughFarOrigin;
            float4 _BakeOrigin;        // bake pass: xy corner, z size (m), w texels across
            float _ViewFoot;           // m of sea per pixel straight below the camera (bakes: streaks and patches at that scale)

            float _WaveLift;           // m: lift above the flat sea, at least Juno's wave height
            float _WaveLiftDist;       // m: distance out to which Juno moves the water for waves

            v2f vert(appdata_base v)
            {
                v2f o;
                // Juno raises its water into waves near the camera; a flat layer would be hidden under every crest
                // (bands of missing specks). Lift it above the crests there, back to the flat sea further out.
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 up = normalize(world - _PlanetCenterWorld);
                // Full lift over the whole wave range, tapering only at its end (a linear taper let mid-distance crests through).
                float near = 1 - smoothstep(0.85, 1, distance(world, _WorldSpaceCameraPos) / max(_WaveLiftDist, 1));
                world += up * (_WaveLift * near);
                // Juno tessellates its water and bends it onto the round planet; this layer keeps each tile's flat triangles,
                // which sag below the curved surface in their middle (a few m on the km-sized far tiles), so far tiles hid the
                // layer in blocks (user, "Show Vind layer" test). Lift by the sag of a tile about half the distance across:
                // (dist/2)^2 / (8 R), doubled for margin; a few cm within 1 km, ~20 m at 20 km (invisible from there).
                float camDist = distance(world, _WorldSpaceCameraPos);
                float radius = max(distance(world, _PlanetCenterWorld), 1000);
                world += up * min(camDist * camDist / (32 * radius), 12);   // capped: from high up it lifted the layer above low coasts (user)
                o.pos = UnityWorldToClipPos(world);
                o.world = world;
                o.local = mul(_WorldToAnchor, float4(o.world, 1)).xyz;
                o.screen = ComputeScreenPos(o.pos);
                return o;
            }

            // Smooth value noise in 3D, about 0..1: one lookup in a 64^3 texture of random lattice values (made in
            // WhitecapLayer.cs, repeats every 64 cells). Moving the sample point by smoothstep inside the cell makes the
            // hardware's linear filter give the same smooth value noise as computing it (8 hashes) — much faster.
            sampler3D _NoiseTex;

            float Noise(float3 p)
            {
                float3 i = floor(p);
                float3 f = p - i;
                f = f * f * (3 - 2 * f);
                i -= 64 * floor(i / 64);   // keep texture coordinates small (float precision far from the anchor)
                return tex3Dlod(_NoiseTex, float4((i + f + 0.5) / 64, 0)).r;
            }

            // Breaking-crest flecks for one fixed downwind direction: 0..1 field, mean ~0.5. Crests are long across
            // the wind and drift downwind by `drift` (same units as xy). `full` = false skips the fine octave (trail).
            // Rotates a (scaled) noise coordinate so the texture lattice is not lined up with the wind or the screen
            // (lined-up lattices gave blocky, rastered specks with vertical and horizontal edges).
            float2 Turn(float2 v, float a)
            {
                float c = cos(a), s = sin(a);
                return float2(c * v.x - s * v.y, s * v.x + c * v.y);
            }

            float Flecks(float2 xy, float angle, float t, float drift, float squash, bool full, float cutoff)
            {
                float2 dir = float2(cos(angle), sin(angle));
                float along = dot(xy, dir) - drift;
                float across = dot(xy, float2(-dir.y, dir.x)) * squash;   // squash > 1: rounder (distant dots)
                // Time runs through the noise lattice; a local time offset keeps neighbouring specks from all
                // changing at the same moment (otherwise the whole sea regroups at once every few seconds).
                // Crescents about 3x longer across the wind than along it (5x looked like long sideways dashes).
                float offset = Noise(float3(Turn(float2(along / 10, across / 30), 0.3), 7.3)) * 6;
                float main = Noise(float3(Turn(float2(along / 5, across / 15), 0.65), t / 6 + offset));
                if (!full)
                {
                    return main;
                }

                // The fine layer adds at most 0.35: where even that cannot reach the speck threshold, skip it and return the
                // upper bound (still below the threshold, so no speck and no wave shading; review item, no visible change).
                float bound = main * 0.65 + 0.35;
                [branch] if (bound < cutoff)
                {
                    return bound;
                }

                return main * 0.65 + Noise(float3(Turn(float2(along / 2.2, across / 6), -0.9), t / 4 + offset * 1.7 + 17)) * 0.35;
            }

            // One speck size in one fixed direction: x = crest 0..1, y = field minus threshold (> 0 inside; slope for wave shading). Features are `scale` times the natural size.
            float2 Specks(float2 xy, float scale, float angle, float t, float drift, float threshold, float2 downwind, float footprint)
            {
                float2 p = xy / scale;
                float d = drift / scale;
                float slow = t / sqrt(scale) + log2(scale) * 31;   // bigger, distant specks change more slowly
                float squash = 1 + 0.6 * log2(scale);              // distant specks: dots, not long dashes
                float f = Flecks(p, angle, slow, d, squash, true, threshold - 0.06);   // full detail at every distance (skipping it far out made bands, user)
                // Ragged edges up close (user: blobs from nearby, preview Drafts/Whitecaps_foamy.png panel 1): a finer noise eats
                // into the outline, tearing it into frayed shapes with holes near the edge. In the speck's own drifting frame (fixed
                // on the sea, the specks slid through it and changed shape fast, user). Faded by pixel size against the speck
                // size, not by distance (no ring); the finer octave fades first, before it would shimmer.
                float ratio = footprint / (scale * max(_RagReach, 0.05));   // slider: further out = larger ratio still torn
                float ragW = 1 - smoothstep(0.08, 0.3, ratio);
                [branch] if (ragW > 0.01 && f > threshold - 0.05 && f < threshold + 0.3)
                {
                    float2 rd = float2(cos(angle), sin(angle));
                    float ra = dot(p, rd) - d, rc = dot(p, float2(-rd.y, rd.x)) * squash;
                    float fineW = 1 - smoothstep(0.04, 0.12, ratio);
                    float rag = Noise(float3(Turn(float2(ra / 0.3, rc / 0.5), 0.4), 60)) - 0.5
                              + 0.6 * fineW * (Noise(float3(Turn(float2(ra / 0.12, rc / 0.2), 1.1), 64)) - 0.5);   // fine: only the edge frays (coarser made cloud shapes, user)
                    f -= 0.16 * ragW * rag;
                }
                // Edge softness grows when a crest is only about a pixel deep, so tiny specks fade in and out instead of
                // flickering with every small camera movement (analytic: derivatives are not allowed inside branches).
                float edge = clamp(0.35 * footprint / (scale * 2.2), 0.02, 0.3);
                // Near and medium sizes: a wide fade from the outline inward (dense white core, see-through rim; the hard
                // cut-out look was too crisp, user feedback), the outline pushed out a little so the white share stays about
                // the same. Enlarged distant sizes (4+ levels up) keep the narrow edge tuned against flicker.
                float distant = saturate(log2(max(scale, 1)) / 4);
                float soft = lerp(lerp(0.11, 0.05, distant), 0.06, ragW);   // crisp torn edges up close, not a blur over them
                float start = threshold - 0.02 * (1 - distant);
                return float2(smoothstep(start, threshold + max(edge, soft), f), f - threshold);
            }

            // Both speck sizes (many small, a few 2.2x big) for one direction.
            float2 SpecksSizes(float2 xy, float scale, float angle, float t, float thSmall, float thBig, float2 downwind, float footprint)
            {
                float2 small = Specks(xy, scale, angle, t, _FoamDrift, thSmall, downwind, footprint);
                [branch] if (_SpeckOne > 0.5)
                {
                    return small;
                }

                return max(small, Specks(xy + 517, scale * 1.6, angle, t + 9, _FoamDrift, thBig, downwind, footprint));
            }

            // One size level, nearest of the 12 fixed directions; the neighbour is only evaluated near the
            // midpoint between two directions (cost: one direction almost everywhere).
            float2 SpecksLevel(float2 xy, float scale, float k, float wSnap, float sectorStep, float thSmall, float thBig, float2 downwind, float footprint)
            {
                float2 a = 0, b = 0;
                [branch] if (wSnap < 0.999)
                {
                    a = SpecksSizes(xy, scale, k * sectorStep, _FoamTime, thSmall, thBig, downwind, footprint);
                }

                [branch] if (wSnap > 0.001)
                {
                    b = SpecksSizes(xy, scale, (k + 1) * sectorStep, _FoamTime + 50, thSmall, thBig, downwind, footprint);
                }

                return lerp(a, b, wSnap);
            }

            float Threshold(float coverage)
            {
                // `coverage` of the speck field lies above this: fit to the field's measured distribution (offline
                // sample of this exact noise; a normal-curve guess put it above the field's maximum at low wind).
                float c = clamp(coverage, 0.0005, 0.9995);
                float z = log((1 - c) / c);
                return 0.5 + 0.093 * z - 0.00572 * z * abs(z);
            }

            // Three-octave value noise in 2D, about 0..1.
            float Fbm2(float2 q, float seed)
            {
                return Noise(float3(q, seed)) * 0.57 + Noise(float3(q * 2.03, seed + 17)) * 0.29 + Noise(float3(q * 4.1, seed + 34)) * 0.14;
            }

            // ---- Sea (pass 1): two wave systems as in real oceans, shaded like water (faces tilted towards the camera reflect
            // higher, darker sky, faces tilted away the brighter sky near the horizon, stronger at shallow angles; plus a
            // subtle sun). Swell: from distant storms, always there, long (own length setting), low, nearly parallel, own
            // steady direction. Wind sea: made by the local wind, Pierson-Moskowitz peak length 0.83 x wind^2 (3 m at 2 m/s,
            // 83 m at 10 m/s), glassy below 1.5 m/s, more spread and broken crests, turns with the wind. At light wind its
            // short waves are below a pixel from any distance and filter away, leaving the swell (user: calm sea = swell).
            // Coast (swell only): delay D (m) and its gradient bend and shorten the crests (local wave vector dir + grad D,
            // from the refraction map; crests stay continuous); shoal = height factor (steeper over shallow water, 0 in the
            // surf). Far from coasts D = 0, grad = 0, shoal = 1.
            float2 WaveSet(float2 xy, float angle, float L, float2 gx, float2 gy, bool windSea, float strength, float D, float2 gD, float shoal, float maxShorten)
            {
                // Uneven angles and lengths: evenly crossing trains made a diamond raster (user).
                static const float swellAngles[3] = { 0, 0.06, -0.09 };
                static const float swellLengths[3] = { 1, 0.82, 0.68 };
                static const float swellAmps[3] = { 1, 0.85, 0.6 };
                // Wind sea: 3 trains, plus 3 more over a wider spread as the sea gets choppier (short-crested look, user photo).
                static const float seaAngles[6] = { 0.12, -0.35, 0.5, -0.62, 0.78, -0.18 };
                static const float seaLengths[6] = { 1, 0.72, 0.52, 0.42, 0.33, 0.27 };
                static const float seaAmps[6] = { 0.35, 0.28, 0.2, 0.22, 0.2, 0.18 };
                // Sea shape: from clean parallel swell (light wind) to short-crested (strong wind): the swell's directions
                // spread 2.5x wider, its crests break into pieces ~3 wave lengths long and bend more.
                float chop = saturate(_Choppy);
                // Realistic speeds (Settings, default): each train at deep-water crest speed 1.25 x sqrt(length) m/s, its
                // bends and sets (wave groups) at half that; the whitecaps slightly slower than the shortest wind-sea train.
                // Off: the whole pattern drifts at 1/0.9 of the whitecaps' calm speed (foam and waves together).
                bool realistic = _RealSpeed > 0.5;
                if (!realistic)
                {
                    xy -= float2(cos(angle), sin(angle)) * (_FoamDrift / 0.9);
                }

                float2 slope = 0;
                int trains = windSea && chop > 0.01 ? (_FewTrains > 0.5 ? 4 : 6) : 3;
                [loop] for (int t = 0; t < trains; t++)
                {
                    float trainAngle = angle + (windSea ? seaAngles[t] : swellAngles[t] * (1 + 1.5 * chop));
                    float2 dir = float2(cos(trainAngle), sin(trainAngle));
                    float len = L * (windSea ? seaLengths[t] : swellLengths[t]);
                    float2 kvec = dir + gD;                                              // local wave direction x shortening
                    float shorten = clamp(length(kvec), 0.5, 1.8);
                    float2 dirLocal = normalize(kvec + 1e-5);
                    // Swell bent far round (behind islands) carries little energy in reality (diffraction); at full strength
                    // it made dense fans of short crests (user: too much). With the two wrap fields the bending round islands
                    // is wanted (textbook picture), so only crests turned beyond ~80 degrees fade.
                    float turned = windSea ? 1 : lerp(0.4, 1, smoothstep(-0.1, 0.4, dot(dirLocal, dir)));   // at least 40 %: bays round a corner went flat (user)
                    // Smooth anti-raster filter: contrast halves where a wave is _LineLimit pixels long, falls off fast below
                    // (an on/off limit at 1.5-3.5 px aliased into a fine raster in the distance, user). The crest-sharpening
                    // overtone has half the length, so it is filtered 4x as hard (filt^4).
                    float px = abs(dot(gx, dirLocal)) + abs(dot(gy, dirLocal));       // metres per pixel along this train
                    float r = _LineLimit * px * shorten / len;
                    float filt = exp(-0.69 * r * r);
                    float amp = strength * (windSea ? seaAmps[t] * (t < 3 ? 1 : chop * (trains == 4 ? 1.6 : 1)) : swellAmps[t] * shoal * turned);
                    [branch] if (filt * amp > (_SkipFaint > 0.5 ? 0.03 : 0.01))
                    {
                        float along = dot(xy, dir);
                        float across = dot(xy, float2(-dir.y, dir.x));
                        float speed = 1.25 * sqrt(len);
                        float travel = realistic ? frac(speed * _FoamTime / len) : 0;             // crests, in wave lengths
                        float groups = along - (realistic ? 0.5 * speed * _FoamTime : 0);        // bends and sets move at group speed
                        // Swell: long gentle bends, long crests in sets. Wind sea: stronger, shorter bends, broken crests.
                        float bendScale = windSea ? 3 : lerp(6, 4, chop), bendAmount = windSea ? 1.1 : lerp(0.45, 0.6, chop);
                        float seed = (windSea ? 60 : 40) + 5 * t;
                        float bend = Noise(float3(groups / (bendScale * len), across / (bendScale * 1.6 * len), seed + _FoamTime / 900)) - 0.5;
                        float n = Noise(float3(Turn(float2(groups / (2.5 * len), across / ((windSea ? 3 : 8) * len)), 0.3 * t), seed + 7 + _FoamTime / 600));
                        float sets = windSea ? smoothstep(0.25, 0.75, n) : 0.5 + 0.5 * n;
                        float pieceShift = 0;
                        [branch] if (!windSea && chop > 0.01)
                        {
                            // Crests break into pieces mostly by stepping sideways (each piece its own phase), only partly by
                            // fading: fading them to zero left flat dull areas where all trains were low at once (user).
                            float pieces = Noise(float3(Turn(float2(groups / (1.6 * len), across / (3.5 * len)), 0.5 + t), seed + 23 + _FoamTime / 600));
                            sets = lerp(sets, sets * (0.5 + 0.5 * smoothstep(0.25, 0.75, pieces)), chop);
                            // Gentle: 0.5 wave lengths over 1.6 x 3.5 made sharp kinks in the crests (user: "quite rough").
                            pieceShift = 0.3 * chop * (Noise(float3(Turn(float2(groups / (3 * len), across / (7 * len)), 0.5 + t), seed + 29 + _FoamTime / 600)) - 0.5);
                        }
                        float far = 0;
                        if (!windSea)
                        {
                            // Long-range variation (user: too straight over long distances): crests curve gently over tens
                            // of wave lengths (up to ~1.5 wave lengths of phase, a few degrees of turn) and the swell's
                            // strength changes over kilometres. Continuous, so crests never break.
                            far = 3 * (Noise(float3(Turn(float2(groups / (40 * len), across / (60 * len)), 0.2), seed + 90 + _FoamTime / 3000)) - 0.5);
                            // Turned off the crest axes and layered: the plain lattice-aligned noise made long straight lulls (user: "a
                            // diagonal lull" in the parallel sea shape).
                            sets *= 0.65 + 0.7 * Fbm2(Turn(float2(groups / (30 * len), across / (30 * len)), 0.6 + 0.4 * t), seed + 95 + _FoamTime / 2000);
                        }

                        float phase = 6.2831853 * ((along + D) / len - travel + bendAmount * bend + far + pieceShift);
                        float shape = 0.75 * cos(phase) * filt + 0.125 * sin(2 * phase) * filt * filt * filt * filt;
                        // Steeper only as far as the depth really shortens the waves: |dir + grad D| also grew in deep-water bends
                        // (smoothing of the delay field), which stretched and over-darkened crests there (user).
                        // Where the bent field packs the crests closer than the depth allows (bends and joins over deep water), the
                        // swell is also weakened by the same factor: at full height those bunched crests read as higher waves at
                        // every bend (user). Real crowding over shallow water keeps its height (shoaling, as before).
                        float allowed = min(maxShorten, 1.7 / max(shoal, 0.01));   // shortening x shoaling at most 1.7x (review)
                        float squeeze = max(shorten / allowed, 1);
                        slope += dirLocal * (shape * amp * sets * min(shorten, allowed) / squeeze);
                    }
                }

                return slope;
            }

            // One coast map at xy: x depth, y swell delay (field +), zw its gradient (stored per texel, filtered: continuous);
            // minus = delay and gradient of field -; fetch (m) out. Weight 0 outside the map, fading in over its outer 8 % so a
            // moving map never shows an edge.
            float4 CoastSample(sampler2D map, sampler2D minusMap, sampler2D fetchMap, float4 origin, float2 xy, out float2 fetch, out float weight, out float3 minus)
            {
                float2 cuv = (xy - origin.xy) / origin.z;
                weight = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
                fetch = tex2Dlod(fetchMap, float4(cuv, 0, 0)).rg * 1000;  // wind fetch, swell fetch (m)
                minus = tex2Dlod(minusMap, float4(cuv, 0, 0)).rgb;
                return tex2Dlod(map, float4(cuv, 0, 0));
            }


            // Surf (user, reef photo; Drafts/Surf_preview2.png): the swell breaks where the water first gets shallower than
            // ~1.3 x its height, in a band along the reef edge / shore, as white water on the front of each crest. Short,
            // irregular pieces (each breaks a bit earlier or later, with its own width) so they never line up into strokes;
            // thinner foam left behind; patchy old foam on the shallow flat behind. Crest positions from the main swell
            // train exactly as pass 1 draws it (same phase, bends, coast delay), so the white water sits on visible crests.
            // Returns foam cover 0..1.
            // How far offshore (0 near coasts, 1 from ~8 km out) for the leftover waves of the open ocean
            // (NearWaves.WaveMinWind): distance to land from the coast map near shore, else the land map (B).
            float OffshoreRamp(float2 xy)
            {
                float km = 1e4;
                [branch] if (_LandOn > 0.5)
                {
                    float2 l = (xy - _LandOrigin.xy) / _LandOrigin.z;
                    km = all(l > 0) && all(l < 1) ? tex2Dlod(_LandMask, float4(l, 0, 0)).b : km;
                }

                [branch] if (_CoastOn > 0.5)
                {
                    float2 cuv = (xy - _CoastOrigin.xy) / _CoastOrigin.z;
                    float w = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
                    km = min(km, lerp(1e4, tex2Dlod(_CoastFetch, float4(cuv, 0, 0)).a, w));
                }

                return smoothstep(OFFSHORE_START, OFFSHORE_FULL, km);
            }

            float SurfFoam(float2 xy, float footprint)
            {
                float2 fN;
                float wN;
                float3 mN;
                float4 c = CoastSample(_CoastMap, _CoastMinus, _CoastFetch, _CoastOrigin, xy, fN, wN, mN);
                float dep = lerp(10000, c.x, wN);
                // Only where the swell actually arrives (open water upwave): sheltered shallow bays filled with white blocks (user).
                float L0 = max(_SwellLength, 10);
                float2 fetchM = lerp(1e9, fN, wN);   // wind, swell fetch, m
                // Bore lines only near land (as VindNearWaterPass.cginc): over far shallow banks only breaking pieces stay.
                float nearLand = 1 - smoothstep(1.5, 4, lerp(1e4, tex2Dlod(_CoastFetch, float4((xy - _CoastOrigin.xy) / _CoastOrigin.z, 0, 0)).a, wN));
                float exposed = smoothstep(2 * L0, 12 * L0, fetchM.y);
                // Breaking height here, as VindNearWaterPass.cginc (kept in step): swell dimmed in its shadow, wind waves lower
                // at short fetch. Scattered breakers from ~1.3 x it, break line ~0.75-1 x, surf zone from ~1 x to the waterline.
                float hSwell = _SwellWaveHeight * (0.35 + 0.65 * smoothstep(150, 60 * max(_SwellLength, 150) * max(_LeeLength, 0.05), fetchM.y));
                float hWind = sqrt(max(_SurfHeight * _SurfHeight - _SwellWaveHeight * _SwellWaveHeight, 0))
                    * sqrt(saturate(fetchM.x / max(_FetchFull, 1))) * smoothstep(50, 400, fetchM.x);
                float hb = max(sqrt(hSwell * hSwell + hWind * hWind), 0.3);
                float edgeBand = smoothstep(1.3 * hb, 1.0 * hb, dep) * smoothstep(0.55 * hb, 0.75 * hb, dep) * exposed;
                float arrives = saturate(1.5 * (hSwell * exposed + hWind) / hb);   // wind waves need no swell exposure
                float flatZone = smoothstep(1.05 * hb, 0.85 * hb, dep) * smoothstep(0.03, 0.2, dep) * arrives;   // up to the waterline
                [branch] if (edgeBand + flatZone < 0.01)
                {
                    return 0;
                }

                const float sectorStep = 6.2831853 / 12;
                float ang = round(_SwellAngle / sectorStep) * sectorStep;
                float2 dir = float2(cos(ang), sin(ang));
                float2 p = xy;
                bool realistic = _RealSpeed > 0.5;
                if (!realistic)
                {
                    p -= dir * (_FoamDrift / 0.9);
                }

                float L = max(_SwellLength, 10);
                float along = dot(p, dir), across = dot(p, float2(-dir.y, dir.x));
                float2 dl = normalize(dir + c.zw * wN * _CoastEffect + 1e-5);   // local wave direction, bent by the coast
                float acrossL = dot(p, float2(-dl.y, dl.x));                    // along the local crest
                float speed = 1.25 * sqrt(L);
                // Not wrapped (frac): the crest number below must follow each crest, else every wave period all surf pieces
                // jumped to the next crest's pattern at once (user: surf resets after each animation).
                float travel = realistic ? speed * _FoamTime / L : 0;
                float groups = along - (realistic ? 0.5 * speed * _FoamTime : 0);
                float bend = Noise(float3(groups / (6 * L), across / (9.6 * L), 40 + _FoamTime / 900)) - 0.5;
                float far = 3 * (Noise(float3(Turn(float2(groups / (40 * L), across / (60 * L)), 0.2), 130 + _FoamTime / 3000)) - 0.5);
                float cyc = (along + c.y * wN * _CoastEffect) / L - travel + 0.45 * bend + far;
                float crestId = floor(cyc + 0.5);

                // Breaking pieces along each crest: short, irregular, different on every crest.
                float sx = acrossL / 45 + crestId * 3.7, sy = crestId * 1.3;
                float warp = Fbm2(float2(sx * 0.7, sy + 5), 71) - 0.5;
                float sectionArg = Fbm2(float2(sx + 1.5 * warp, sy), 21) + 0.45 * (edgeBand - 0.5);
                float pieceSize = 0.6 + 0.8 * Fbm2(float2(sx * 1.3 + 9, sy), 81);
                float ph = frac(cyc + 0.5) - 0.5 + 0.08 * (Fbm2(float2(sx * 0.8 + 3, sy + 2), 91) - 0.5);   // 0 at the crest
                // At most ~6 m + 4 x the breaking height wide: as a share of the swell length alone, a 170 m swell made bands up to
                // ~100 m wide, and with the wind waves' height in the breaking depth they filled in as flat white slabs (user, 44.png).
                float width = min(0.3 * pieceSize * (0.3 + 1.4 * Fbm2(xy / 18, 101)), (6 + 4 * hb) / L);
                float front = smoothstep(-width, -0.2 * width, ph) * (1 - smoothstep(0.03, 0.12, ph));
                float trail = ph < -width ? exp((ph + width) / 0.18) * 0.6 : 0;
                float body = max(front, trail) * smoothstep(0.55, 0.65, sectionArg) * edgeBand;

                // The original puffy clumps with holes give the outline (user: the rectangular pieces of a lace-only look were
                // too square); inside, the white water is streaky along the crest, moving with it, instead of flat white (user:
                // solid blocks too pronounced). Wider edges, no holes and even texture when a few metres are below a pixel.
                float e = 0.03 + 0.1 * saturate(footprint / 4);
                float t = 0.7 - 0.45 * body;   // holes and gaps stay even in the densest part (0.66 / 0.3: solid slabs)
                float clumps = Fbm2(xy / 18, 31);
                float holes = lerp(smoothstep(0.28 - e, 0.34 + e, Fbm2(xy / 4, 41) + 0.1 * body), 1, saturate(footprint / 3));
                float streak = Fbm2(float2(acrossL / 10, ph * L / 2.5 + crestId * 7), 111);
                float streakTex = lerp(0.55 + 0.45 * smoothstep(0.3, 0.7, streak), 0.85, saturate(footprint / 3));
                float foam = smoothstep(t - e, t + e, clumps) * holes * streakTex * step(0.001, body);

                // Surf zone: past the break line every crest has broken and rolls on to the waterline as a bore of white water
                // that stays white, leaving lace streaks and torn foam that fade but never quite clear before the next bore (user:
                // in high seas only thin bores behind the broken pieces, the beach looked clear). Outside the break line the
                // bores follow only the pieces that broke (with a pattern of their own they ran on behind unbroken stretches, user).
                [branch] if (flatZone > 0.01)
                {
                    float broken = max(smoothstep(0.5, 0.68, sectionArg), smoothstep(0.95 * hb, 0.7 * hb, dep));
                    // Irregular bore pieces thinning as they roll in; denser churned foam in a big sea (user 77: tidy stripes).
                    float piece = Fbm2(float2(acrossL / (25 + 8 * hb), crestId * 2.9 + 0.4), 131);
                    float rolled = saturate((0.95 * hb - dep) / max(0.95 * hb, 0.1));
                    float boreW = clamp((3 + 2 * hb) / L, 0.04, 0.15) * (0.6 + 0.8 * Fbm2(float2(acrossL / 30, crestId * 1.7), 137));
                    float bore = smoothstep(-boreW, -0.3 * boreW, ph) * (1 - smoothstep(0.0, 0.04, ph)) * broken
                               * smoothstep(0.3 + 0.25 * rolled, 0.5 + 0.25 * rolled, piece) * lerp(1, 0.55, rolled) * nearLand;
                    float left = ph < -boreW ? exp((ph + boreW) / 0.3) : 1;   // fades as the bore moves on
                    float threads = 1 - abs(2 * Fbm2(float2(acrossL / 40, ph * L / 6 + crestId * 5), 51) - 1);
                    float streaks = smoothstep(0.78, 0.9, threads) * left * broken * nearLand;
                    float2 q = p - dl * (realistic ? 0.3 * speed * _FoamTime : 0);
                    // Torn lace, not flat sheets (sharp-edged flat patches read as pale glassy discs on the water, user).
                    float bigSea = smoothstep(1.5, 5, hb);
                    float lace = smoothstep(0.42 - 0.12 * bigSea, 0.72 - 0.08 * bigSea, Fbm2(q / 6, 57 + _FoamTime / 60)) * smoothstep(0.3 - 0.1 * bigSea, 0.6, Fbm2(q / 25, 51 + _FoamTime / 120));
                    float bed = lace * (0.25 + 0.5 * left) * broken * lerp(0.4, 1, nearLand);
                    foam = max(foam, max(max(bore * (0.7 + 0.25 * streakTex), streaks * 0.55), bed * (0.6 + 0.2 * bigSea)) * flatZone);
                }

                return foam;
            }

            // Surface roughness (1 = average for the wind; Wind patches slider sets how far it varies), shown through the sun
            // glint, the wind waves and the whitecaps (not painted dark: that looked like cloud shadows, user). It changes with
            // the wind (Drafts/WindRegimes3.png):
            // - light wind (< ~5 m/s): random areas (20-80 km) and drifting gust patches (1-10 km, "cat's paws"), strong
            //   contrast: the surface roughness is most sensitive to the wind there;
            // - from ~5 m/s: wind streaks along the wind, ~1-5 km apart (boundary-layer rolls), irregular and breaking up;
            //   from ~11 m/s the whitecaps gather in them (foamRows > 1 there);
            // - island wind wakes: calm plumes downwind of land, scaled by the land's height (coast map), in fingers.
            // Thin single slick lines were tried and removed (they looked like shipping routes).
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

            // Streaks, gust patches and slicks at their real size only: where a pixel covers more than their width they fade to their
            // average (from orbit the 2.6 km streaks drew pixel-fine brushed lines over the whole ocean, user 103 / zoom video).
            float Roughness(float2 xy, float footprint, out float foamRows, bool cheap)
            {
                float streakSeen = 1 - smoothstep(300, 1500, footprint), patchSeen = 1 - smoothstep(3000, 10000, footprint);
                foamRows = 1;
                float u = max(_WindSpeed, 0);
                float2 dir = float2(cos(_WindAngle), sin(_WindAngle));
                float along = dot(xy, dir), across = dot(xy, float2(-dir.y, dir.x));
                float wake = 0, coastW = 0;
                [branch] if (_CoastOn > 0.5)
                {
                    float2 cuv = (xy - _CoastOrigin.xy) / _CoastOrigin.z;
                    float w = saturate(min(min(cuv.x, 1 - cuv.x), min(cuv.y, 1 - cuv.y)) / 0.08);
                    coastW = w;
                    float4 fm = tex2Dlod(_CoastFetch, float4(cuv, 0, 0));
                    float fingers = smoothstep(0.35, 0.65, Fbm2(float2(across / 4000, along / 20000), 360));
                    wake = fm.b * w * (0.6 + 0.4 * fingers);
                    // Near lee of any land: sheltered wind and young waves over the first ~0.3-2.5 km downwind, whatever the
                    // land's height (low islands' lees kept their whitecaps, user).
                    float windFetch = lerp(1e9, fm.r * 1000, w);
                    wake = max(wake, 0.8 * (1 - smoothstep(300 * _WakeScale, 2500 * _WakeScale, windFetch)));
                }

                // Beyond the 60 km coast map: island wind wakes from the coarse land map (G; 2 km cells over 1000 km), so islands
                // trail their calm plumes in the glint seen from orbit too (user).
                [branch] if (_LandOn > 0.5 && coastW < 0.999)
                {
                    float2 l = (xy - _LandOrigin.xy) / _LandOrigin.z;
                    [branch] if (all(l > 0.01) && all(l < 0.99))
                    {
                        float far = tex2Dlod(_LandMask, float4(l, 0, 0)).g;
                        float fingersFar = smoothstep(0.35, 0.65, Fbm2(float2(across / 6000, along / 40000), 365));
                        wake = lerp(far * (0.6 + 0.4 * fingersFar), wake, coastW);
                    }
                }

                // Island wind wakes are always on (not scaled by the Wind patches slider; at 0 they vanished, user).
                float calm = 1 - 0.85 * wake;
                [branch] if (_PatchStrength < 0.002 && _SlickStrength < 0.002)
                {
                    return max(0.1, calm);
                }

                float patchW = 1 - smoothstep(5, 10, u), streakW = smoothstep(5, 9, u), foamW = smoothstep(11, 14, u);
                // Random areas and gust patches; the patches drift with the wind and change over minutes.
                float areas = Fbm2(float2(across / 45000 + 3, along / 60000), 400) - 0.5;
                float gusts = 0;
                [branch] if (!cheap)
                {
                    float ga = along - 0.8 * u * _FoamTime;
                    float gw = 0.6 * Fbm2(float2(across / 6000 + 0.8 * (Fbm2(float2(across / 15000, ga / 20000), 420) - 0.5), ga / 9000), 410 + _FoamTime / 600)
                             + 0.4 * Fbm2(float2(across / 16000, ga / 24000), 415 + _FoamTime / 900);
                    gusts = (smoothstep(0.48, 0.75, gw) - 0.6 * (1 - smoothstep(0.25, 0.46, gw))) * patchSeen;
                }
                // Weaker in strong wind (the whole sea is rough; user), tuned to the strong-wind look the user liked at slider 0.7.
                // Calm sea (below ~3 m/s): marbled film slicks take over from the gust patches (user liked the preview,
                // Drafts/InternalWaves.png right; satellite sunglint photos of glassy seas): smooth veins and patches of a
                // domain-warped field stirred by currents, changing over about an hour; very calm, so bright in the glint.
                float calmW = 1 - smoothstep(1, 3.5, u);
                float slick = 1;
                float r = (1 + (0.25 + 1.25 * patchW) * areas) * (1 + (0.17 + 0.98 * patchW) * gusts * (1 - 0.8 * calmW));
                [branch] if (calmW > 0.01)
                {
                    float2 q = xy / 20000;
                    float2 warp = float2(Fbm2(q, 500 + _FoamTime / 3600), Fbm2(q + 7, 510 + _FoamTime / 3600)) - 0.5;
                    float m = Fbm2(xy / 8000 + 3 * warp, 520 + _FoamTime / 4000);   // a third of the first size (user: too large)
                    float vein = 1 - abs(2 * m - 1);
                    float smoothed = smoothstep(0.75, 0.95, vein) * 0.8 + smoothstep(0.62, 0.72, m) * 0.5;
                    slick = lerp(1, max(0.15, 1 - smoothed), calmW * patchSeen);
                }
                // Wind streaks: irregular spacing, wandering and breaking up.
                // Cheap (whitecap pass): the streaks only where they gather the foam (strong wind).
                streakW *= streakSeen;
                [branch] if (streakW > 0.01 && (!cheap || foamW > 0.01))
                {
                    float warp = Fbm2(float2(across / 12000, along / 30000), 430) - 0.5;
                    float streak = Fbm2(float2(across / 2600 + 2.5 * warp, along / 40000), 440);
                    float broken = smoothstep(0.3, 0.6, Fbm2(float2(across / 10000, along / 60000), 450));
                    float rows = 0.5 + (smoothstep(0.4, 0.65, streak) - 0.5) * broken;
                    // Patchier (user: too regular, "brushed"): regions of 30-60 km where streaks are strong or weak, and
                    // slightly calmer and rougher bands.
                    float region = Fbm2(float2(across / 30000, along / 60000), 460);
                    float regionW = 0.25 + 1.5 * smoothstep(0.3, 0.7, region);
                    // In strong wind the streaks are mostly foam rows (foamRows below), less a roughness difference.
                    r *= (1 + 0.45 * streakW * (1 - 0.3 * foamW) * (rows - 0.5) * regionW) * (1 + 0.2 * streakW * (region - 0.5));
                    foamRows = max(0, 1 + 1.2 * foamW * (rows - 0.4) * _PatchStrength);
                }

                // The slicks have their own strength (user: slicks at 2, other patches at 0.3).
                return max(0.1, (1 + (r - 1) * _PatchStrength) * calm * max(0.05, 1 + (slick - 1) * _SlickStrength));
            }

            // Roughness from the baked maps (near, else far; blended over their outer 5 %), or worked out here outside them
            // or with the cache off. The baked maps are refreshed every 0.5 s (near) / 2 s (far): the gust patches drift a
            // few metres in that time, well below a texel (78 m near).
            // Smooth (cubic B-spline) sample of a baked map from 4 bilinear reads: plain bilinear showed the far map's 1.6 km
            // texels as blocks and diamonds from high up (user).
            float2 SmoothSample(sampler2D map, float2 uv, float texels)
            {
                float2 p = uv * texels - 0.5;
                float2 f = frac(p), i = p - f;
                float2 w0 = (1 - f) * (1 - f) * (1 - f) / 6, w1 = (4 - 6 * f * f + 3 * f * f * f) / 6;
                float2 w2 = (1 + 3 * f + 3 * f * f - 3 * f * f * f) / 6, w3 = f * f * f / 6;
                float2 g0 = w0 + w1, g1 = w2 + w3;
                float2 h0 = (i - 0.5 + w1 / g0) / texels, h1 = (i + 1.5 + w3 / g1) / texels;
                return g0.y * (g0.x * tex2Dlod(map, float4(h0.x, h0.y, 0, 0)).rg + g1.x * tex2Dlod(map, float4(h1.x, h0.y, 0, 0)).rg)
                     + g1.y * (g0.x * tex2Dlod(map, float4(h0.x, h1.y, 0, 0)).rg + g1.x * tex2Dlod(map, float4(h1.x, h1.y, 0, 0)).rg);
            }

            float RoughnessAt(float2 xy, float footprint, out float foamRows, bool cheap)
            {
                [branch] if (_RoughCache > 0.5)
                {
                    float2 un = (xy - _RoughNearOrigin.xy) / _RoughNearOrigin.z;
                    float2 uf = (xy - _RoughFarOrigin.xy) / _RoughFarOrigin.z;
                    float wn = saturate(min(min(un.x, 1 - un.x), min(un.y, 1 - un.y)) / 0.05);
                    float wf = saturate(min(min(uf.x, 1 - uf.x), min(uf.y, 1 - uf.y)) / 0.05);
                    [branch] if (wf > 0.001)
                    {
                        float2 v = SmoothSample(_RoughFar, uf, max(_RoughFarOrigin.w, 1));
                        [branch] if (wn > 0.001)
                        {
                            v = lerp(v, tex2Dlod(_RoughNear, float4(un, 0, 0)).rg, wn);
                        }

                        foamRows = v.y;
                        return v.x;
                    }
                }

                return Roughness(xy, footprint, foamRows, cheap);
            }

            // Land here per the fine coast map where it covers the point, else the coarse land map (the layer must not show
            // over land: Juno's sea tiles run under it, and low coasts showed the layer in blocks, user).
            bool IsLand(float2 xy)
            {
                [branch] if (_CoastOn > 0.5)
                {
                    float2 c = (xy - _CoastOrigin.xy) / _CoastOrigin.z;
                    [branch] if (all(c > 0.01) && all(c < 0.99))
                    {
                        return tex2Dlod(_CoastMap, float4(c, 0, 0)).r < -0.5;
                    }
                }

                [branch] if (_LandOn > 0.5)
                {
                    float2 l = (xy - _LandOrigin.xy) / _LandOrigin.z;
                    [branch] if (all(l > 0) && all(l < 1))
                    {
                        return tex2Dlod(_LandMask, float4(l, 0, 0)).r < -0.3;
                    }
                }

                return false;
            }

            void Over(inout float3 color, inout float alpha, float3 c, float a)
            {
                float outA = a + alpha * (1 - a);
                color = (c * a + color * alpha * (1 - a)) / max(outA, 1e-4);
                alpha = outA;
            }

            // Pass 1: multiply factor for the water underneath, returned halved (Blend DstColor SrcColor doubles it).
            // The sea pass's multiply factor (1 = unchanged) at a point of the sea, seen from camPos; gx / gy = xy change per pixel.
            float SeaFactor(float3 world, float2 xy, float2 gx, float2 gy, float3 camPos)
            {
                float dist = distance(world, camPos);
                float fade = saturate(dist - 1);      // only the first metre in front of the camera (no near cut-off, user)
                [branch] if (fade < 0.005 || IsLand(xy))
                {
                    return 1;
                }

                float3 up = normalize(world - _PlanetCenterWorld);
                float3x3 toAnchor = (float3x3)_WorldToAnchor;
                float3 sunA = mul(toAnchor, _SunDirWorld);
                float day = saturate(dot(up, _SunDirWorld) * 4);
                float3 viewA = normalize(mul(toAnchor, world - camPos));   // camera -> sea, anchor axes
                float grazing = saturate(-viewA.z);
                float2 rayH = viewA.xy / max(length(viewA.xy), 1e-4);

                const float sectorStep = 6.2831853 / 12;
                float sector = _WindAngle / sectorStep;
                float k = floor(sector);
                float blendLo = _NarrowBlend > 0.5 ? 0.48 : 0.4;
                float wSnap = smoothstep(blendLo, 1 - blendLo, sector - k);
                // Swell: own steady direction (snapped to the 12 directions like the wind), own length and height.
                float swellSector = _SwellAngle / sectorStep;
                float ks = floor(swellSector);
                float wSwell = smoothstep(blendLo, 1 - blendLo, swellSector - ks);
                float swellStrength = _PatternStrength * _SwellHeight;
                // Roughness of the sea surface here (wind wakes, streaks, slick lines; Wind patches slider): scales the wind sea
                // and, below, the sun glint's spread.
                float foamRowsSea;
                float rough = RoughnessAt(xy, max(length(abs(gx) + abs(gy)), 0.001), foamRowsSea, _FastGlint > 0.5);
                // Leftover waves offshore, joined with the real wind as sqrt(u^2 + least^2) (NearWaves.WaveWind): glassy in calm
                // near coasts, a faint wind sea far out (the real wind still sets the whitecaps). uWave: the waves' wind here,
                // against the live waves' spectrum wind (their slopes x sqrt of it).
                float offshore = OffshoreRamp(xy);
                float uSea = sqrt(_WindSpeed * _WindSpeed + _MinWave.w * offshore * _MinWave.w * offshore);
                float uLeast = lerp(_MinWave.z, _MinWave.w, offshore);
                float uWave = sqrt(_WindSpeed * _WindSpeed + uLeast * uLeast);
                float seaStrength = _WindSea * smoothstep(1.5, 4, uSea) * min(rough, 1.2)
                    * (_LiveOn > 0.5 ? sqrt(saturate(uWave / max(_MinWave.y, 0.1))) : 1);   // glassy below the least wave wind
                float Ls = max(_SwellLength, 10), Lw = max(_PatternLength, 1);
                // 3D waves near the camera (real-waves step 3): there the moving surface and its fine detail show the wind sea, so
                // its drawn shading fades out over the same distances. The swell lines stay: the 3D swell uses the same phase, so
                // they sit on its crests (fading them gave a hard line where the 3D waves ended, user).
                float shade3D = _Waves3D.z > 0.5 ? smoothstep(_Waves3D.x, _Waves3D.y, dist) : 1;
                seaStrength *= shade3D;

                // Coast: depth, swell delay and fetch from the coast map (cross-fading from the previous map after a rebuild);
                // deep open sea without a map.
                float depth = 10000, D = 0, Dm = 0, fetch = 1e9, swellFetch = 1e9;
                float2 gD = 0, gDm = 0;
                float heightFactor = 1;   // ray spreading x join dimming, from the coast map
                [branch] if (_CoastOn > 0.5)
                {
                    float2 fNew;
                    float wNew;
                    float3 mNew;
                    float4 cNew = CoastSample(_CoastMap, _CoastMinus, _CoastFetch, _CoastOrigin, xy, fNew, wNew, mNew);
                    float4 cNow = lerp(float4(10000, 0, 0, 0), cNew, wNew);
                    float2 fetchNow = lerp(1e9, fNew, wNew);
                    float3 minusNow = mNew * wNew;
                heightFactor = lerp(1, tex2Dlod(_CoastMinus, float4((xy - _CoastOrigin.xy) / _CoastOrigin.z, 0, 0)).a, wNew);
                    [branch] if (_CoastOriginOld.w > 0.5)
                    {
                        float2 fOld;
                        float wOld;
                        float3 mOld;
                        float4 cOld = CoastSample(_CoastMapOld, _CoastMinusOld, _CoastFetchOld, _CoastOriginOld, xy, fOld, wOld, mOld);
                        cNow = lerp(lerp(float4(10000, 0, 0, 0), cOld, wOld), cNow, _CoastOrigin.w);
                        fetchNow = lerp(lerp(1e9, fOld, wOld), fetchNow, _CoastOrigin.w);
                        minusNow = lerp(mOld * wOld, minusNow, _CoastOrigin.w);
                    }

                    depth = cNow.x;
                    D = cNow.y;
                    gD = cNow.zw;
                    Dm = minusNow.x;
                    gDm = minusNow.yz;
                    fetch = fetchNow.x;
                    swellFetch = fetchNow.y;
                }

                // Land per the coast map: leave Juno's terrain alone (the lifted layer can poke above low coasts).
                [branch] if (depth < -0.5)
                {
                    return 1;
                }

                // Swell height at the coast: steeper over shallow water (shoaling, up to 2.2x), gone in the surf where it
                // breaks (depth below ~1.3 x its height). Wind sea: fetch-limited (JONSWAP): with little open water upwind
                // its waves are shorter (length ~ fetch^(2/3)) and lower (height ~ fetch^0.5); almost calm in the lee of land.
                float breakDepth = 1.3 * max(_SwellWaveHeight, 0.3);
                // Coast effect slider scales the bending and the shoaling together (2.2x shoaling was too much, user).
                D *= _CoastEffect;
                gD *= _CoastEffect;
                Dm *= _CoastEffect;
                gDm *= _CoastEffect;
                // Swell behind land: the two wave fields wrap round either side of each island and cross behind it (user,
                // textbook diffraction picture); diffracted swell is weaker, from 60 % right behind land back to full over
                // ~30 swell lengths x lee length, at least 4.5 km (scaled down with a short swell, a 60 m swell's lee was gone in
                // 0.9 km, user).
                float shadowEnd = 60 * max(_SwellLength, 150) * max(_LeeLength, 0.05);   // 9 km at 150 m: the swell runs on straight but dimmed (user); longer than the wind sea's lee (user, 45.png)
                float shadow = 0.35 + 0.65 * smoothstep(150, shadowEnd, swellFetch);   // 60 % left sheltered bays too lively
                // Lower where refraction spreads the swell (grazing coasts, round headlands, bays; review), higher where it focuses;
                // dimmed where the two wrapped fields join behind an island (knots, user). Scaled with the Coast effect slider.
                shadow *= lerp(1, heightFactor, saturate(_CoastEffect));
                float surf = lerp(1, smoothstep(0.5 * breakDepth, 1.5 * breakDepth, depth) * shadow, saturate(_CoastEffect));
                // Shortening and shoaling from the depth itself (k/k0 = 1/sqrt(tanh(2 k0 h))), not from the bend of the delay field.
                float depthShort = clamp(1 / sqrt(tanh(min(6.2831853 / max(_SwellLength, 10) * max(depth, 0.3), 20))), 1, 1.5);
                // Shallow water far from land (shoals, seamounts) leaves the swell unchanged: shortening and steepening fade out
                // with the distance to real land, like the bending (user); surf on reefs stays.
                float nearLand = 1;
                float landDist = 1e9;
                [branch] if (_CoastOn > 0.5)
                {
                    float2 luv = (xy - _CoastOrigin.xy) / _CoastOrigin.z;
                    float lw = saturate(min(min(luv.x, 1 - luv.x), min(luv.y, 1 - luv.y)) / 0.08);
                    landDist = lerp(1e9, tex2Dlod(_CoastFetch, float4(luv, 0, 0)).a * 1000, lw);
                    float reachS = max(1500, 12.5 * max(_SwellLength, 10));
                    nearLand = 1 - smoothstep(reachS, 2 * reachS, landDist);
                }

                depthShort = lerp(1, depthShort, nearLand);
                float shortSwell = 1 + _CoastEffect * (depthShort - 1);
                // Near land (~5 swell lengths, fading) bent crests also shorten and darken with the bend itself, as before the
                // depth-only limit (that took the visible coast effect off the swell side of steep islands, user). Not further
                // out: deep-water bends behind islands looked stretched and too dark.
                float L5 = max(_SwellLength, 10);
                shortSwell = max(shortSwell, 1 + 0.3 * _CoastEffect * (1 - smoothstep(2.5 * L5, 7.5 * L5, landDist)));   // was 0.8, made bright glint streaks (review)
                float shoal = (1 + _CoastEffect * (min(sqrt(depthShort), 1.4) - 1)) * surf;
                float shoalM = shoal;
                float fetchRatio = max(fetch, 1) / max(_FetchFull, 1);
                // Wave length vs grown (JONSWAP ~ fetch^(2/3)), as three fixed sets (1, 0.5, 0.25 x) cross-faded in log length.
                // Grown at 10 % of the physical fully-developed fetch: at the real 160 km (8 m/s) the lee stayed empty for
                // tens of km, its short waves invisible from above (user).
                float lenLog = log(clamp(pow(min(fetchRatio, 1), 2.0 / 3.0), 0.25, 1));
                float wFull = saturate(1 + lenLog / 0.693);
                float wShort = saturate((-lenLog - 0.693) / 0.693);
                float wMid = 1 - wFull - wShort;
                // Downwind of land the wind sea grows with the open water upwind, like its height (JONSWAP ~ fetch^0.5): a calm
                // band along a lee shore that fills in over the grown fetch (user liked the preview, Drafts/LeeGrowth.png).
                // Before, it was back at full strength 400 m behind land, only shorter and steeper.
                // Its look (short, steep waves: glint, texture) is back at a quarter of the grown fetch (5.6 km at 10 m/s, half
                // at 1.4 km): with the whole fetch the calm wind-sea lee outlasted the swell's shadow (user, 45.png).
                float grow = max(0.05, sqrt(saturate(4 * fetchRatio)));
                float lee = smoothstep(50, 400, fetch) * smoothstep(0.3, 1.5, depth) * grow;
                float seaFull = seaStrength * wFull * lee, seaMid = seaStrength * wMid * lee, seaShort = seaStrength * wShort * lee;

                float factor = 1;
                [branch] if (swellStrength + seaStrength > 0.001)
                {
                    float2 slope = 0;
                    [branch] if (swellStrength > 0.001)
                    {
                        // Both fields at half strength: identical on open water (= one swell), crossing behind islands. Where
                        // they agree, one field at full strength gives the same picture at half the cost (Performance switch).
                        bool oneField = _FastSwell > 0.5 && abs(D - Dm) < 0.5 && all(abs(gD - gDm) < 0.002);
                        [branch] if (wSwell < 0.999)
                        {
                            [branch] if (oneField)
                            {
                                slope += (1 - wSwell) * WaveSet(xy, ks * sectorStep, Ls, gx, gy, false, swellStrength, D, gD, shoal, shortSwell);
                            }
                            else
                            {
                                slope += (1 - wSwell) * 0.5 * (WaveSet(xy, ks * sectorStep, Ls, gx, gy, false, swellStrength, D, gD, shoal, shortSwell)
                                                              + WaveSet(xy, ks * sectorStep, Ls, gx, gy, false, swellStrength, Dm, gDm, shoalM, shortSwell));
                            }
                        }

                        [branch] if (wSwell > 0.001)
                        {
                            [branch] if (oneField)
                            {
                                slope += wSwell * WaveSet(xy, (ks + 1) * sectorStep, Ls, gx, gy, false, swellStrength, D, gD, shoal, shortSwell);
                            }
                            else
                            {
                                slope += wSwell * 0.5 * (WaveSet(xy, (ks + 1) * sectorStep, Ls, gx, gy, false, swellStrength, D, gD, shoal, shortSwell)
                                                        + WaveSet(xy, (ks + 1) * sectorStep, Ls, gx, gy, false, swellStrength, Dm, gDm, shoalM, shortSwell));
                            }
                        }
                    }

                    // Live waves: one look-up per map replaces the wind-sea trains; strength from the same lee, fetch and
                    // roughness as the trains (user: no coast effect while they lived in Juno's water). 1.3: their Cox-Munk
                    // slopes against the trains' shading scale.
                    [branch] if (_LiveOn > 0.5)
                    {
                        float seaAll = seaFull + seaMid + seaShort;
                        [branch] if (seaAll > 0.001)
                        {
                            float2 uv1 = xy / _LiveLen.x, uv2 = xy / _LiveLen.y;
                            float3 n1 = tex2Dgrad(_LiveFine, uv1, gx / _LiveLen.x, gy / _LiveLen.x).agb * 2 - 1;
                            float3 n2 = tex2Dgrad(_LiveMed, uv2, gx / _LiveLen.y, gy / _LiveLen.y).agb * 2 - 1;
                            slope += -(n1.xy / max(n1.z, 0.3) + n2.xy / max(n2.z, 0.3)) * 1.3 * seaAll;
                        }
                    }
                    else
                    {
                    [branch] if (seaMid > 0.001)
                    {
                        [branch] if (wSnap < 0.999)
                        {
                            slope += (1 - wSnap) * WaveSet(xy, k * sectorStep, Lw * 0.5, gx, gy, true, seaMid, 0, 0, 1, 1);
                        }

                        [branch] if (wSnap > 0.001)
                        {
                            slope += wSnap * WaveSet(xy, (k + 1) * sectorStep, Lw * 0.5, gx, gy, true, seaMid, 0, 0, 1, 1);
                        }
                    }

                    // Wind sea: the full-length set where it is fully grown, a short set (0.15 x) where the fetch is short.
                    // Two fixed sets cross-faded, because a wave length that varies from place to place would distort crests.
                    [branch] if (seaFull > 0.001)
                    {
                        [branch] if (wSnap < 0.999)
                        {
                            slope += (1 - wSnap) * WaveSet(xy, k * sectorStep, Lw, gx, gy, true, seaFull, 0, 0, 1, 1);
                        }

                        [branch] if (wSnap > 0.001)
                        {
                            slope += wSnap * WaveSet(xy, (k + 1) * sectorStep, Lw, gx, gy, true, seaFull, 0, 0, 1, 1);
                        }
                    }

                    [branch] if (seaShort > 0.001)
                    {
                        [branch] if (wSnap < 0.999)
                        {
                            slope += (1 - wSnap) * WaveSet(xy, k * sectorStep, Lw * 0.25, gx, gy, true, seaShort, 0, 0, 1, 1);
                        }

                        [branch] if (wSnap > 0.001)
                        {
                            slope += wSnap * WaveSet(xy, (k + 1) * sectorStep, Lw * 0.25, gx, gy, true, seaShort, 0, 0, 1, 1);
                        }
                    }
                    }

                    // Sky reflection with real Fresnel (Schlick, F0 0.02) of a sky whose brightness depends on the reflected
                    // ray's height: bright hazy horizon, darker overhead. Faces tilted towards the camera mirror the darker sky at
                    // a low Fresnel (dark), faces tilted away the bright horizon at a high one (light), so wave detail shows in
                    // every direction, not only into the sun (user; Juno's own water mirrors almost one sky colour, its
                    // _FresnelBias 0.2). This pass multiplies Juno's colour, so it applies the ratio against flat water.
                    // Normal from the shading slope (x0.45 tilt per unit); a faint deep-water body keeps steep faces from black.
                    float3 nW = normalize(float3(slope * 0.45, 1));
                    float3 eye = -viewA;
                    float fr = 0.02 + 0.98 * pow(1 - saturate(dot(eye, nW)), 5);
                    float fr0 = 0.02 + 0.98 * pow(1 - saturate(eye.z), 5);
                    float rz = reflect(viewA, nW).z, rz0 = -viewA.z;
                    float skyN = rz > 0 ? lerp(1.0, 0.42, sqrt(rz)) : 0.35;   // below the horizon: the sea itself
                    float sky0 = lerp(1.0, 0.42, sqrt(saturate(rz0)));
                    float lit = lerp(0.08, skyN, fr), lit0 = lerp(0.08, sky0, fr0);
                    // The mirror slope too: only the difference of the two is kept, so faces go light and dark but the sea
                    // averages to flat water (all of it raised the average: paler, greyer far sea than Water quality Off, user).
                    float3 nM = normalize(float3(-slope * 0.45, 1));
                    float frM = 0.02 + 0.98 * pow(1 - saturate(dot(eye, nM)), 5);
                    float rzM = reflect(viewA, nM).z;
                    float litM = lerp(0.08, rzM > 0 ? lerp(1.0, 0.42, sqrt(rzM)) : 0.35, frM);
                    // Near the horizon the Fresnel term reacts to the tiniest tilt and turned the distant sea into blocky bands
                    // (user; the half-res pattern made them steps): faded out at grazing view, and limited.
                    // Also where a swell wave spans only a few pixels (blocky stair-steps in the middle distance, user: "low res";
                    // worst from the Half / Third resolution pattern, whose pixels are larger).
                    float pxSize = length(abs(gx) + abs(gy));
                    float fine = 1 - smoothstep(0.06, 0.18, pxSize * max(_LineLimit, 1) / Ls);
                    // SEA_SKY_LIFT: share of the full (raised) reflection kept, as VIND_SKY_LIFT in VindNearWaterPass.cginc.
                    #define SEA_SKY_LIFT 0.0
                    float skyFull = pow(lit / max(lit0, 0.01), 0.7) - 1;
                    float skyOdd = lerp(0.5 * (pow(lit / max(lit0, 0.01), 0.7) - pow(litM / max(lit0, 0.01), 0.7)), skyFull, SEA_SKY_LIFT);
                    float skyFresnel = clamp(skyOdd, -0.35, 0.35) * smoothstep(0.03, 0.18, eye.z) * fine;
                    float skyOld = dot(slope, rayH) * (0.08 + 0.11 * (1 - grazing));
                    float sky = _SkyReflect > 0.5 ? skyFresnel : skyOld;
                    float sun = dot(slope, sunA.xy) * 0.04 * _SunWaves * day;
                    factor += sky + sun;
                }

                // Sun glint whose spread follows the roughness (Cox-Munk mean-square slope): calm water mirrors the sun in a
                // sharp, bright spot and is dark around it, rough water spreads it wide. Divided by the glint at average
                // roughness, which Juno's own water already shows, so only the differences are added (satellite photos:
                // wind wakes behind islands and slicks show as dark / light streaks in the glint).
                [branch] if (day > 0.01)
                {
                    float3 h = normalize(sunA - viewA);
                    float hz = max(h.z, 0.05);
                    float tan2 = (1 - hz * hz) / (hz * hz);
                    float s2Avg = 0.003 + 0.00512 * max(_WindSpeed, 1.2);   // some ripples left at 0 wind (swell, last breaths), so calm slicks show
                    // Calm sea: the film slicks (Roughness) half as strong in the glint, fading where the open sea keeps its
                    // leftover waves, and a narrower brightness swing: at 0 wind the glitter path broke into big, contrasty
                    // bright and dark blotches (user, 83 against 85 at 13 km/h).
                    float calmSea = 1 - smoothstep(1, 3.5, _WindSpeed);
                    float roughG = 1 + (rough - 1) * lerp(1, 0.5 * (1 - 0.7 * offshore), calmSea);
                    float s2 = 0.003 + 0.00512 * max(uSea, 1.2) - 0.003;   // spread for the waves here (leftover waves offshore)
                    s2 = 0.003 + s2 * roughG;
                    float gNow = exp(-tan2 / s2) / s2 * 0.012 * day;
                    float gAvg = exp(-tan2 / s2Avg) / s2Avg * 0.012 * day;
                    float glintRatio = clamp((0.35 + gNow) / (0.35 + gAvg), lerp(0.4, 0.75, calmSea), lerp(2.5, 1.35, calmSea));
                    // Under Volken's clouds (VolkenCloudShadow.cginc): no glint to reshape, Juno's water underneath left alone.
                    factor *= lerp(1, glintRatio, VindCloudSun(world));
                }

                return lerp(1, clamp(factor, 0.5, 1.6), fade);
            }

            // Pass 1: multiply factor for the water underneath, returned halved (Blend DstColor SrcColor doubles it). Half-res
            // waves (Settings > Performance): looked up from the pattern pass 3 worked out at a quarter of the pixels.
            float _VindWaterBright;   // Water brightness slider, 0.5-1.5 (global, WhitecapLayer): scales the sea factor

            // Coast rim (user, 299): the layer is lifted above the crests (and the flat tiles' sag, up to 12 m from high up),
            // so over low beaches it lay above the land and brightened a pale rim along every coast (the coast map's land
            // test is too coarse for the strip). Its depth is now that of the true sea sphere along the view ray, lifted only
            // by the crest lift near the camera plus a small margin (0.3 m + 1e-4 x distance for Juno's own tessellated
            // curve), so land above that hides it. Conservative depth (never nearer than the drawn mesh), so the GPU's early
            // depth test still works. Off (raster depth) on 3D-water tiles, where the stencil already limits it to water;
            // and with the camera inside the lifted sphere (low over the sea), where the far exit point would hide it.
            #if UNITY_REVERSED_Z
                #define VIND_SEA_DEPTH SV_DepthLessEqual
            #else
                #define VIND_SEA_DEPTH SV_DepthGreaterEqual
            #endif
            float _VindSeaDepthOff;    // 1 = raster depth (3D-water tiles; WhitecapLayer)

            float VindSeaDepth(v2f i)
            {
                float raster = i.pos.z;
                [branch] if (_VindSeaDepthOff > 0.5)
                {
                    return raster;
                }

                float dist = distance(i.world, _WorldSpaceCameraPos);
                float near = 1 - smoothstep(0.85, 1, dist / max(_WaveLiftDist, 1));
                float radius = _SeaRadius + _WaveLift * near + 0.3 + 1e-4 * dist;
                float3 q = i.world - _PlanetCenterWorld;
                float qLen = length(q);
                float h = qLen - radius;   // the drawn point's height above the lifted sea sphere
                float3 camQ = _WorldSpaceCameraPos - _PlanetCenterWorld;
                [branch] if (h <= 0 || length(camQ) <= radius)
                {
                    return raster;
                }

                // From the drawn point on along the view ray to the sphere: |q + dir s| = radius, nearest root, in the stable
                // form (small h against a radius of ~1e6 m in float).
                float3 dir = normalize(i.world - _WorldSpaceCameraPos);
                float b = dot(dir, q);
                float c = h * (qLen + radius);
                float disc = b * b - c;
                [branch] if (disc < 0 || b >= 0)
                {
                    return raster;   // the ray misses the lifted sphere (grazing, near the horizon): as before
                }

                float s = c / (-b + sqrt(disc));
                float4 clip = UnityWorldToClipPos(i.world + dir * s);
                float d = clip.z / clip.w;
                #if UNITY_REVERSED_Z
                    d = min(d, raster);
                #else
                    d = max(d, raster);
                #endif
                return d == d ? d : raster;
            }

            fixed4 fragSea(v2f i) : SV_Target
            {
                float bright = _VindWaterBright > 0 ? _VindWaterBright : 1;
                float2 xy = i.local.xy;
                float2 gx = ddx(xy), gy = ddy(xy);
                [branch] if (_HalfRes > 0.5)
                {
                    // G = 1 where the pattern pass found the sea; else (rays missing the sea sphere, e.g. a camera whose world
                    // does not match the planet's size far up: the slicks and wave lines vanished high up, user) work it out here.
                    float2 uv = i.screen.xy / i.screen.w;
                    float2 f = tex2Dlod(_SeaPatternTex, float4(uv, 0, 0)).rg;
                    [branch] if (f.y > 0.99)
                    {
                        return fixed4(0.5 * bright * f.xxx, 1);
                    }
                }

                return fixed4(0.5 * bright * SeaFactor(i.world, xy, gx, gy, _WorldSpaceCameraPos).xxx, 1);
            }

            // Pass 3 (Wave resolution Half / Third): a screen-filling pass into a reduced-size texture before the camera renders. Each pixel's
            // view ray (corner rays from C#) meets the sea sphere; the sea factor there is stored for pass 1.
            struct v2fq
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2fq vertPattern(appdata_img v)
            {
                v2fq o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float4 fragPattern(v2fq i) : SV_Target
            {
                float3 dir = normalize(lerp(lerp(_RayBL.xyz, _RayBR.xyz, i.uv.x), lerp(_RayTL.xyz, _RayTR.xyz, i.uv.x), i.uv.y));
                float3 oc = _SeaCamPos - _PlanetCenterWorld;
                float b = dot(oc, dir), c = dot(oc, oc) - _SeaRadius * _SeaRadius;
                float disc = b * b - c;
                float t = c > 0 ? -b - sqrt(max(disc, 0)) : -b + sqrt(max(disc, 0));
                float3 world = _SeaCamPos + dir * max(t, 0);
                float2 xy = mul(_WorldToAnchor, float4(world, 1)).xy;
                float2 gx = ddx(xy), gy = ddy(xy);
                [branch] if (disc < 0 || t <= 0)
                {
                    return float4(1, 0, 0, 0);   // no sea here: G = 0 tells pass 1 to work it out itself
                }

                return float4(SeaFactor(world, xy, gx, gy, _SeaCamPos), 1, 0, 1);
            }

            // Pass 4 (roughness cache): one texel per Blit pixel over the map _BakeOrigin describes.
            float4 fragBake(v2fq i) : SV_Target
            {
                float2 xy = _BakeOrigin.xy + i.uv * _BakeOrigin.z;
                float rows;
                float r = Roughness(xy, max(_BakeOrigin.z / _BakeOrigin.w, _ViewFoot), rows, false);
                return float4(r, rows, 0, 1);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 xy = i.local.xy;
                float dist = distance(i.world, _WorldSpaceCameraPos);
                float2 gx = ddx(xy), gy = ddy(xy);                          // screen derivatives, for pixel sizes inside branches
                float footprint = max(length(abs(gx) + abs(gy)), 0.001);   // metres per pixel (= fwidth)

                // No fades (user): the haze, shallow-angle and near cut-off were removed; only the first metre is skipped.
                float3 up = normalize(i.world - _PlanetCenterWorld);
                float u = max(_WindSpeed, 0);
                float fade = saturate(dist - 1);
                [branch] if (fade < 0.005)
                {
                    return 0;
                }

                // Lighting: sun on a level surface plus some sky light; dark at night. Sun and view also in anchor axes.
                float sunUp = dot(up, _SunDirWorld);
                float3 light = _SunColor * saturate(sunUp) + _SunColor * 0.25 * saturate(sunUp * 3 + 0.4) + 0.02;
                float3x3 toAnchor = (float3x3)_WorldToAnchor;
                float3 sunA = mul(toAnchor, _SunDirWorld);
                float day = saturate(sunUp * 4);

                // Nearest of 12 fixed directions (crests within 15 degrees of the wind), cross-faded only near midpoints.
                const float sectorStep = 6.2831853 / 12;
                float sector = _WindAngle / sectorStep;
                float k = floor(sector);
                float blendLo = _NarrowBlend > 0.5 ? 0.48 : 0.4;
                float wSnap = smoothstep(blendLo, 1 - blendLo, sector - k);
                float2 downwind = float2(cos(_WindAngle), sin(_WindAngle));

                float3 seaColor = 0;    // under the foam: the specks' wave-face shadow
                float seaAlpha = 0;

                // Land: draw nothing (the lifted layer can poke above low coasts).
                [branch] if (IsLand(xy))
                {
                    return 0;
                }

                bool capsHere = _CapsOn > 0.5 && u >= _OnsetSpeed;
                float alpha = 0, shadow = 0, faceLight = 1, shade = 1;
                [branch] if (capsHere)
                {
                    // Share of the sea that is white: Monahan's whitecap formula, varied by large drifting patches of
                    // rougher and calmer water; a small floor (0.3 %) so the first specks show, at most ~12 % (39 kts
                    // looked far too white). A 1 % floor made it build up too fast just above 11 kts.
                    float patch = 0.55 + 0.9 * Noise(float3(xy / 3500, _FoamTime / 900));
                    float foamRows;
                    float roughHere = RoughnessAt(xy, footprint, foamRows, _FastRough > 0.5);
                    // Calm patches thin the whitecaps less from high up (user: keep the shine, halve the suppression at 200 km).
                    roughHere = roughHere < 1 ? 1 - (1 - roughHere) * _CapSuppress : roughHere;
                    // Whitecaps follow the roughness strongly (Monahan ~ U^3.4): in a full island wind wake almost none; with 0.7 + 0.3 x
                    // roughness a wake still kept ~75 % of them (user).
                    float coverage = saturate(3.84e-6 * pow(u, 3.41) * patch * _Strength * pow(min(roughHere, 1.3), 1.5) * foamRows);
                    coverage = clamp(coverage, 0.003 * patch, 0.12);

                    // Stronger wind builds longer waves: crests get bigger and farther apart (0.8x at 12 kts, 1.8x at 39 kts).
                    float waveSize = lerp(0.8, 1.4, smoothstep(6, 20, u));
                    coverage *= smoothstep(_OnsetSpeed, _FullSpeed, u);   // fade in: more and more specks from 9 to 12 kts

                    // Many small crests and a few big ones: 70 % / 35 % of the white share.

                    // Specks only, no blur into haze. They keep their real size until a crest is about one pixel deep;
                    // further away they grow just enough to stay 1-2 pixel dots (from altitude real whitecaps are tiny
                    // points, see user's aerial reference). Two power-of-two sizes blend over most of each band: a narrow
                    // band made specks visibly switch while flying over them (the bands move with the camera).
                    // Base 2.5 m/pixel (was 4): distant crests stay about 2-3 pixels deep instead of ~1, which flickered as
                    // they crossed pixels with any camera movement; they are dimmed below to stay modest.
                    // Past ~10 m of sea per pixel the specks stop growing and hand over, within one size step (to ~20 m), to an
                    // even lit brightening of the same white as the 3D water's caps (VindNearWaterPass.cginc; user, 89 / 90:
                    // specks from orbit stood for hundreds of metres); its strength is the Distant whitecaps slider.
                    float sheenW = smoothstep(3, 5, log2(footprint / 1.2));   // 9.6 -> 38 m per pixel, as the 3D water's caps
                    float level = clamp(log2(footprint / (2.5 * waveSize)), 0, max(log2(13.6 / (2.5 * waveSize)), 0));
                    float l0 = floor(level);
                    float blend = smoothstep(0.1, 0.9, level - l0);   // wide: a narrow band showed two speck sizes with a line between (user)
                    // Far away the enlarged dots first dim to 40 %, then fade out (user: from orbit every pixel's tiny white share
                    // as a dot looked like snow). The slider moves where; gradual with the size level, so no ring.
                    // The fade follows the unclamped size level: with the clamped one (max 7) the whole sea seen from orbit sat
                    // on one level and faded at once, so one slider step switched it on or off (user: 80 -> 85 %). Above 60 %
                    // the reach grows faster, and 95-100 % blends into "never fade" instead of a jump.
                    float farLevel = max(log2(footprint / (2.5 * waveSize)), 0);
                    float reachUp = max(_FarReach - 0.6, 0);
                    float fadeEnd = 3.32 + 5 * _FarReach + 10 * reachUp * reachUp;   // +log2(2.5): 2.5x farther (user)
                    float farDim = lerp(1, 0.4, smoothstep(fadeEnd - 3, fadeEnd - 1, farLevel)) * (1 - smoothstep(fadeEnd - 1, fadeEnd, farLevel));
                    farDim = lerp(farDim, 1, smoothstep(0.95, 1, _FarReach));
                    // Between two sizes each level carries its share of the white (thresholds for coverage x (1 - blend) and
                    // x blend) at full brightness, combined with max: averaging the two at half strength left a band with
                    // hardly any visible specks at every size change, easy to spot near the ground (user).
                    float shareSmall = _SpeckOne > 0.5 ? 1.0 : 0.7;
                    float thSmall0 = Threshold(coverage * shareSmall * (1 - blend)), thBig0 = Threshold(coverage * 0.35 * (1 - blend));
                    float2 fa = float2(0, -1), fb = float2(0, -1);
                    [branch] if (blend < 0.999 && sheenW < 0.999)
                    {
                        fa = SpecksLevel(xy, exp2(l0) * waveSize, k, wSnap, sectorStep, thSmall0, thBig0, downwind, footprint);
                    }

                    [branch] if (blend > 0.001 && sheenW < 0.999)
                    {
                        fb = SpecksLevel(xy, exp2(l0 + 1) * waveSize, k, wSnap, sectorStep, Threshold(coverage * shareSmall * blend), Threshold(coverage * 0.35 * blend), downwind, footprint);
                    }

                    float2 f = float2(max(fa.x, fb.x), blend < 0.5 ? fa.y : fb.y);

                    // Plain crests far out. A foam trail (shifted copies of the crest) and an early lace pattern were
                    // removed: the copies looked like twin bars, the lace striped and flickered (user feedback).
                    float body = f.x;
                    alpha = saturate(body * 0.85 * _SpeckBright) * farDim * (1 - sheenW);   // far fade: Distant whitecaps slider (user asked for it; 100 % = none)
                    // The 3D caps' mean white (0.9 x 35 % + 0.3 x 65 %) as their sub-pixel speckle (VindCapSpeckle), full below 70 %.
                    [branch] if (sheenW > 0.001)
                    {
                        alpha = saturate(alpha + sheenW * 0.51 * coverage * _SpeckBright * saturate(_FarReach / 0.7) * VindCapSpeckle(xy, footprint, 0.56 * coverage, 1120));
                    }

                    // Specks in the 300-700 m blend are shaded like small breaking waves (slope of the speck field along
                    // the wind from one sample a little upwind: bright front half, grey back half, dark face ahead).
                    float nearShade = _WaveShade * (1 - smoothstep(300, 700, dist)) * (l0 < 0.5 ? 1 - blend : 0);
                    [branch] if (nearShade > 0.01 && f.y > -0.06)   // no speck here: nothing to shade (alpha and shadow are 0)
                    {
                        float h = 0.8 * waveSize;
                        float upwind = SpecksLevel(xy - downwind * h, waveSize, k, wSnap, sectorStep, thSmall0, thBig0, downwind, footprint).y;
                        float rise = clamp((f.y - upwind) / 0.04, -1, 1);   // +1 back half, -1 front half
                        float back = saturate(rise);
                        float front = saturate(-rise);
                        shade = lerp(1, 1.15 * (1 - back) + 0.5 * back, nearShade);
                        alpha *= lerp(1, 0.7, back * nearShade);
                        float edgeNear = saturate(1 + f.y / 0.06);          // 1 at the outline, 0 well outside
                        shadow = 0.4 * front * edgeNear * (1 - body) * nearShade;
                        float3 downwindWorld = normalize(mul(transpose((float3x3)_WorldToAnchor), float3(downwind, 0)));
                        faceLight = lerp(1, 0.8 + 0.4 * saturate(dot(downwindWorld, _SunDirWorld) * 0.5 + 0.5), nearShade * front);
                    }
                }

                // Surf on top of the whitecaps (independent of the whitecap switch; needs swell or wind waves and the coast map).
                [branch] if (_Surf > 0.001 && _CoastOn > 0.5 && _SurfHeight > 0.15)
                {
                    float surf = saturate(SurfFoam(xy, footprint) * _Surf);
                    alpha = alpha + surf * 0.85 * (1 - alpha);
                    shade = lerp(shade, 1.05, surf);
                }

                float3 tint = lerp(float3(0.62, 0.78, 0.80), float3(0.90, 0.94, 0.96), saturate(shade)) * shade;
                float3 foam = saturate(saturate(light * faceLight) * tint);
                float3 face = saturate(light) * float3(0.05, 0.09, 0.11);   // shaded water of the wave face (specks)

                // Sea shading, then the speck face shadow, then foam.
                Over(seaColor, seaAlpha, face, shadow);
                Over(seaColor, seaAlpha, foam, alpha);
                return fixed4(seaColor, seaAlpha * fade);
            }

            // Both passes in one draw (Settings > Performance "One-pass drawing"): final = whitecap colour x its alpha + the
            // water x sea factor x (1 - whitecap alpha), with Blend One SrcAlpha. A factor above 1 (brighter wave faces) needs a
            // float colour buffer; otherwise it is clamped to 1 there.
            float4 fragOne(v2f i) : SV_Target
            {
                float4 sea = fragSea(i);
                float4 caps = frag(i);
                return float4(caps.rgb * caps.a, 2 * sea.r * (1 - caps.a));
            }
            // Overlay entry points with the sea-sphere depth (VindSeaDepth, above).
            struct VindSeaOut
            {
                float4 color : SV_Target;
                float depth : VIND_SEA_DEPTH;
            };

            VindSeaOut fragSeaD(v2f i)
            {
                VindSeaOut o;
                o.color = fragSea(i);
                o.depth = VindSeaDepth(i);
                return o;
            }

            VindSeaOut fragD(v2f i)
            {
                VindSeaOut o;
                o.color = frag(i);
                o.depth = VindSeaDepth(i);
                return o;
            }

            VindSeaOut fragOneD(v2f i)
            {
                VindSeaOut o;
                o.color = fragOne(i);
                o.depth = VindSeaDepth(i);
                return o;
            }

#endif
