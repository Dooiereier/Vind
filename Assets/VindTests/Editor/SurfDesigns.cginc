// Candidate surf designs for the user to pick from (Drafts/Reference_Surf_*), previewed by WaterBench -benchSurf through
// SurfPreview.shader. Included by VindNearWaterPass.cginc only when VIND_SURF_PREVIEW is defined. Returns white 0..1.
// Every design breaks two crest families, each weighted by its share of the breaking height: the swell (long, few rows)
// and the wind waves (short, several rows close in: light surf, ref 39). Both run along the shore (coast-bent phase).
//   1 Lines and lace     - thin bright breaker lines on every broken crest, torn lace trailing behind, a foam line at the
//                          waterline (refs 39-41 light, 42 strong: more rows as the breaking zone widens with wave height).
//   2 Shore sheet        - one thin broken line where the waves first break, then a wide lacy foam sheet over the
//                          shallows, laid down by each bore and draining to holes until the next (refs 37, 40).
//   3 Rolling whitewater - broad white rollers behind each broken crest, crisp front, puffy back, spray streaks trailing
//                          seaward (refs 38, 42).
float _VindSurfDesign;

// One crest family: shoreward coordinate s (m), crest spacing L (m), time phase (crests passed since 0), seed.
float VindSurfFamily(float2 anchor, float s, float acrossL, float L, float timePhase, float dep, float H, float bd, float exposed, float capPixel, float seed)
{
    float cyc = s / L - timePhase - 0.25;
    float crestId = floor(cyc + 0.5);
    float ph = frac(cyc + 0.5) - 0.5;               // 0 on the crest, > 0 shoreward of it, < 0 seaward (behind)
    float m = ph * L;                               // metres from the crest
    float aa = 0.5 * capPixel;                      // antialias width, m
    float far = saturate(capPixel / 2);             // fine pattern averaged where a pixel is large
    float broken = smoothstep(1.1 * bd, 0.9 * bd, dep) * exposed;    // the waves have broken here (on to the shore)
    float strong = saturate((H - 0.5) / 3);          // 0 light (<= 0.5 m) .. 1 strong (>= 3.5 m)
    float lace = lerp(smoothstep(0.42, 0.58, VindFbm2(anchor / 2.5 + crestId * 3.1 + seed, 41)), 0.5, far);
    float white = 0;

    if (_VindSurfDesign < 1.5)
    {
        // 1 Lines and lace.
        float halfW = 0.5 + 0.5 * H;                                         // line half width, m
        float crestLine = smoothstep(halfW + aa, 0.4 * halfW, abs(m + 0.3 * halfW));
        float pieces = smoothstep(0.55 - 0.2 * strong, 0.65 - 0.2 * strong, VindFbm2(float2(acrossL / (20 + L / 3), crestId * 1.7 + seed), 21));
        float trail = m < 0 ? exp(m / (3 + 4 * H)) : 0;
        white = max(0.95 * crestLine * pieces, 0.5 * trail * lace * pieces) * broken;
    }
    else if (_VindSurfDesign < 2.5)
    {
        // 2 Shore sheet.
        float firstBreak = smoothstep(1.15 * bd, 1.0 * bd, dep) * smoothstep(0.65 * bd, 0.85 * bd, dep) * exposed;
        float halfW = 0.4 + 0.35 * H;
        float pieces = smoothstep(0.6, 0.68, VindFbm2(float2(acrossL / (15 + L / 4), crestId * 1.7 + seed), 21));
        float crestLine = smoothstep(halfW + aa, 0.3 * halfW, abs(m)) * pieces * firstBreak;
        float inner = smoothstep(0.9 * bd, 0.6 * bd, dep) * exposed;
        float age = frac(-ph);                                              // share of a wave period since the last bore
        float keep = exp(-2.2 * age);                                       // share of the sheet still white
        float sheet = lerp(smoothstep(1 - keep - 0.08, 1 - keep + 0.08, VindFbm2(anchor / 3 + crestId * 2.3 + seed, 51)), keep, far);
        float edge = smoothstep(halfW + aa, 0, abs(m));
        white = max(0.95 * crestLine, inner * max(0.7 * sheet, 0.9 * edge));
    }
    else if (_VindSurfDesign > 5.5)
    {
        // 6 Realistic (refs 37-42): seabed bars and rip channels move the break depth along the shore, so whole stretches
        // break early or late and rips stay open; each crest breaks from points that spread sideways (peeling: pieces
        // taper instead of ending square); a crisp lip seaward, a dense whitewater bore tumbling shoreward with a puffy
        // ragged front; behind it streaky lace with holes, stretched across the crest; strong surf leaves the whole zone
        // mottled with old foam.
        float bar = VindFbm2(float2(acrossL / (70 + 2 * L), s / 500 + seed), 81);
        float setBig = VindNoise(float3(crestId * 0.61, seed + 3.3, 7));
        float bdl = bd * (0.55 + 0.9 * bar) * (0.8 + 0.4 * setBig);
        float past = saturate((1.1 * bdl - dep) / (0.45 * bdl)) * exposed;           // 0 not yet breaking .. 1 well broken
        float spreadN = VindFbm2(float2(acrossL / (25 + L / 4) + crestId * 4.1, crestId * 2.3 + seed), 21);
        float piece = smoothstep(0.25, 0.75, past + 0.9 * (spreadN - 0.5));          // tapers at the ends
        float wob = (VindFbm2(float2(acrossL / (40 + L), crestId * 3.7 + seed), 71) - 0.5) * 0.25 * L;
        float rag = (VindFbm2(anchor / (2 + H) + crestId * 1.7, 91) - 0.5) * (1 + 1.5 * H);
        float mr = m + wob + rag;
        float wb = (1.5 + 4 * H) * piece;                                             // bore width, m
        float puff = VindFbm2(anchor / (2.5 + 1.5 * H) + crestId * 1.3 + seed, 31);
        float lip = smoothstep(-aa - 0.4, 0, mr);
        float front = smoothstep(wb + aa, 0.45 * wb, mr + (puff - 0.5) * 0.9 * wb);
        float body = 0.55 + 0.45 * smoothstep(0, wb, mr);                            // densest at the tumbling front
        float bore = lip * front * lerp(body * (0.75 + 0.25 * puff), 0.8, far) * step(0.02, piece);
        // Lace: a vein network (ridged noise, cells ~3-6 m, stretched 2x across the crest) in patches, holes between.
        float2 streakQ = float2(acrossL / (2.5 + 1.5 * H), s / (5 + 3 * H)) + crestId * 1.9;
        float vein = 1 - abs(2 * VindFbm2(streakQ, 101) - 1);
        float patch = smoothstep(0.35, 0.6, VindFbm2(anchor / (8 + 4 * H) + crestId * 0.7, 107));
        float lace = lerp(smoothstep(0.6, 0.8, vein) * patch, 0.3, far);
        float trail = mr < 0 ? exp(mr / (8 + 12 * H)) : 0;
        float inner = smoothstep(bdl, 0.35 * bdl, dep) * exposed;
        float oldFoam = VindFbm2(anchor / (30 + 10 * H) + seed, 111);
        float cover = inner * strong * lerp(smoothstep(0.45, 0.7, oldFoam) * smoothstep(0.55, 0.8, 1 - abs(2 * VindFbm2(anchor / (3 + 2 * H) + 5.1, 121) - 1)), 0.25, far);
        white = max(0.97 * bore, 0.6 * trail * lace * saturate(2 * piece));
        white = max(white, 0.45 * cover);
    }
    else if (_VindSurfDesign > 3.5)
    {
        // 4 = 3 mirrored: the roller on the shoreward side of the crest, crisp on its seaward edge, puffy shoreward.
        // 5 = mix: 1's broken lines (rows wobbled and gaps not lined up) with the mirrored roller in the same pieces,
        //     1's lace trailing seaward, and 2's shallow-water sheet at a third of its strength.
        bool mix = _VindSurfDesign > 4.5;
        float wob = mix ? (VindFbm2(float2(acrossL / (40 + L), crestId * 3.7 + seed), 71) - 0.5) * 0.3 * L : 0;
        float mc = m + wob;
        float width = 1.5 + 3 * H;
        float body = smoothstep(-aa - 0.5, 0, mc) * smoothstep(width + aa, 0.3 * width, mc);
        float puff = VindFbm2(anchor / (3 + 2 * H) + crestId * 1.3 + seed, 31);
        float roller = smoothstep(0.75 - 0.6 * body - 0.05, 0.75 - 0.6 * body + 0.05 + 0.2 * far, puff) * step(0.001, body);
        if (!mix)
        {
            float streak = 1 - abs(2 * VindFbm2(float2(acrossL / 3, mc / 25 + crestId * 5 + seed), 61) - 1);
            float spray = lerp(smoothstep(0.75, 0.9, streak), 0.3, far) * (mc > 0.3 * width ? exp(-(mc - 0.3 * width) / (8 + 6 * H)) : 0);
            white = max(0.95 * roller, 0.45 * spray) * broken;
        }
        else
        {
            float pieces = smoothstep(0.5 - 0.15 * strong, 0.6 - 0.15 * strong, VindFbm2(float2(acrossL / (20 + L / 3) + crestId * 5.3, crestId * 2.9 + seed), 21));
            float halfW = 0.5 + 0.5 * H;
            float crestLine = smoothstep(halfW + aa, 0.4 * halfW, abs(mc + 0.3 * halfW));
            float trail = mc < 0 ? exp(mc / (3 + 4 * H)) : 0;
            float inner = smoothstep(0.9 * bd, 0.6 * bd, dep) * exposed;
            float keep = exp(-2.2 * frac(-ph));
            float sheet = lerp(smoothstep(1 - keep - 0.08, 1 - keep + 0.08, VindFbm2(anchor / 3 + crestId * 2.3 + seed, 51)), keep, far);
            white = max(max(0.95 * crestLine, 0.85 * roller) * pieces, 0.45 * trail * lace * pieces) * broken;
            white = max(white, 0.3 * inner * sheet);
        }
    }
    else
    {
        // 3 Rolling whitewater.
        float width = 1.5 + 3 * H;                                          // roller width, m
        float body = smoothstep(aa + 0.5, 0, m) * smoothstep(-width - aa, -0.3 * width, m);
        float puff = VindFbm2(anchor / (3 + 2 * H) + crestId * 1.3 + seed, 31);
        float roller = smoothstep(0.75 - 0.6 * body - 0.05, 0.75 - 0.6 * body + 0.05 + 0.2 * far, puff) * step(0.001, body);
        float streak = 1 - abs(2 * VindFbm2(float2(acrossL / 3, m / 25 + crestId * 5 + seed), 61) - 1);
        float spray = lerp(smoothstep(0.75, 0.9, streak), 0.3, far) * (m < -0.3 * width ? exp((m + 0.3 * width) / (8 + 6 * H)) : 0);
        white = max(0.95 * roller, 0.45 * spray) * broken;
    }

    return white;
}

float VindSurfPreview(float2 anchor, float dep, float4 coast, float wN, float exposed, float capPixel)
{
    float H = max(_VindSurf.y, 0.2);               // breaking height, m
    float bd = 1.3 * H;                             // depth where the waves break
    float shore = smoothstep(0.35 * H, 0.05, dep) * smoothstep(0.0, 0.04, dep);
    float broken = smoothstep(2.0 * bd, 1.8 * bd, dep);   // design 6 breaks up to ~1.75 bd over bars
    [branch] if (broken + shore < 0.01)
    {
        return 0;
    }

    float L = max(_VindSwell.y, 10), T = _VindSwell.w;
    float2 dir = float2(cos(_VindSwell.x), sin(_VindSwell.x));
    float2 dl = normalize(dir + coast.zw * wN * _VindSea.z + 1e-5);   // local travel direction, bent by the coast
    float along = dot(anchor, dir), acrossL = dot(anchor, float2(-dl.y, dl.x));
    float bend = VindNoise(float3(along / (5 * L), dot(anchor, float2(-dir.y, dir.x)) / (8 * L), 40 + T / 900)) - 0.5;
    float s = along + coast.y * wN * _VindSea.z;    // shoreward distance along the bent crests, m
    // Swell crests (speed 1.25 sqrt(L)) and wind-wave crests (peak length ~0.6 u^2, from the wind-sea height).
    float Lw = max(0.6 * 9.81 * _VindFoam.y / 0.21, 6);   // u^2 = g Hs / 0.21
    float swell = VindSurfFamily(anchor, s + 0.5 * L * bend, acrossL, L, 1.25 * sqrt(L) * T / L, dep, H, bd, exposed, capPixel, 0);
    float windSea = VindSurfFamily(anchor, s + 0.35 * Lw * bend, acrossL, Lw, 1.25 * sqrt(Lw) * T / Lw, dep, H, bd, exposed, capPixel, 17);
    float white = max(swell * saturate(1.5 * _VindSurf.z), windSea * saturate(1.5 * _VindSurf.w));
    float lace = lerp(smoothstep(0.42, 0.58, VindFbm2(anchor / 2.5, 43)), 0.5, saturate(capPixel / 2));
    return max(white, 0.8 * shore * lace);
}
