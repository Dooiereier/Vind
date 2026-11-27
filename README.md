# Vind

Real wind for Juno: New Origins, as its own mod (separate from the Volken cloud mod). Shown in game as **Vind**;
the project, assembly, namespace (`Weather`) and stored settings ("Weather." keys) keep the old name,
because Volken finds `Weather.WeatherApi` by that name and players keep their settings.
Work in progress: wind is calculated (prevailing winds, drifting weather systems, height profile,
gusts, hill lift and lee sink), logged, and shown in a **Wind** panel opened from a toolbar button
in flight (wind, rising air, ground and air speed, plus sliders for both wind speeds and the wind
direction). Body drag, wings and parachutes
always feel the wind (Harmony patches in `Assets/Scripts/Physics`; set speeds and turbulence to 0/Off for
no wind); wheels, engines and the speed
displays are unchanged. The speed box under the navball gains an **IAS** (indicated airspeed) stop: click
its label to cycle Surface → Orbit → (Target) → IAS. **Speed unit** (m/s, kts, kmh, mph) applies to the Wind
panel, the wind settings and the speed box.

The surface wind setting is the wind at 10 m; below that a log profile (roughness 5 cm, `WindModel.WindAt`) gives ~70 % at 2 m and ~45 % at 0.5 m, at least 30 %. Settings live in the **Vind** panel and its **Advanced Settings** window (toggle at the bottom of the panel; no page under
Settings > Mods; stored in Unity PlayerPrefs, "Weather." keys). The master switches **Wind effects** / **Sea effects** are in
the Vind panel only. Advanced Settings, top to bottom: **Vind settings** (**Wind indicator** (default on, also in the Vind panel: `UI/WindDial.cs`, a top-down dial in the top-right corner on its own screen-overlay canvas, craft heading up (`FlightData.Heading`), a grey triangle across it pointing where the wind at the craft blows to, smoothed ~0.3 s; left of it a thin rising / sinking air gauge, arrow up or down, full length at 3 m/s, smoothed ~0.5 s; under the dial the speed and the vertical air ("↑ 0.4 kts" / "level"); placed 84 / 96 px (1080p reference) from the top-right corner, clear of Juno's time bar and side toolbar; flat UI meshes, no camera), **Wind on landed craft** (default 40 %: share of the wind pushing a craft while `InContactWithPlanet`, applied in `WindPhysics.WindInFrame`; Juno's wheels have little sideways grip, so full wind turned landed craft at once), Link with Volken, Realistic
wave speeds, Strong wind (up to 100 m/s), which raises both wind sliders' limit to 100 m/s), **Wave settings** (swell height and length at the top, then the look sliders), **Performance**
(Whitecaps, Wave shading and the speed-up switches; no quality preset: the switches made little difference), **Presets**,
**Stock water (Juno's own)** (`Water/StockWater.cs`): **Waves follow wind** (default on) scales Juno's waves from the surface
wind setting (height ×0.2 calm, ~×1 at 3 m/s, ×2.2 at 10 m/s, at most ×3; length ×0.6–2; speed = √length; the setting
only, no gusts or Volken weather), sliders for wave height / length / speed on top (instant), Juno ripples, **Reset to
planet's own**. Foam, reflection and per-tile (mesh) water sliders, Rebuild water and Write values to log were removed
(user); their stored values are reset to the planet's own once on loading. Slider values are saved and used on every planet
with water; Juno's own data is restored on leaving the flight.
Wind panel: **Quick weather** (Calm 1 / 15 m/s, Normal = defaults 3 / 30, Breezy 7 / 40, Stormy 15 / 60, plus both
turbulence sliders; direction stays; shows Custom otherwise), then:
**Surface wind speed** (low-level weather, 0–20 m/s in 0.1 steps, average at ground level, ±about 20 % by place and weather; 2.5× stronger at 1 km in light wind, 1.3× in strong wind; default 3) and
**High-altitude wind speed** (jet stream core, 0–80 m/s at about 10 km, ~40° latitude; default 30).
The two layers are independent and blend between roughly 2 and 6 km. **Wind direction**: Natural, or one
compass direction for all wind (speeds stay natural). Wind also acts on landed craft; it is weakest near the ground.

**Low-altitude turbulence** (below ~1 km above ground) and **High-altitude turbulence** (above): Off / Light /
Moderate / Severe as a stepless slider (the label shows the nearest level), default Light, also in the Wind panel. Each wing, fin, body and parachute feels its own
random air motion, so craft roll, pitch and bump through Juno's own aerodynamics (strength 0.5 / 1 / 2 at Light /
Moderate / Severe); slow craft are pushed
around more, fast craft get short jolts. Low: grows with wind, ×0.6 over water, up to ×2.5 behind ridges.
High: light everywhere, patchy rough zones in the shear bands below and above the jet core.
**Gusts** (400 m, ~5 s, no slider): spread = 8 % (sea) / 17 % (land) of the mean wind + 0.3 m/s, halving by 2 km up,
so 3 s gust factors are ~1.25 at sea, ~1.5–1.65 inland, higher in light wind (WMO conversion tables; gust factors fall
with wind speed and height).

**Whitecaps (in progress):** a see-through layer drawn over Juno's sea tiles (Harmony transpiler on
`QuadSphereScript.DrawQuads`, shader `Assets/Scripts/Water/Shader/Whitecaps.shader`, registered in ModData other assets).
White crests only (no streaks, no paler tone, no trails), dense in the middle and fading at the rim: many small and a few larger, about 3x longer across the
wind than along it, drifting downwind faster in stronger wind (realistic speeds: 0.74 × wind; calm setting: about 0.5 m/s at 12 kts, 5 m/s at 39 kts) and fading with distance;
share of white sea from the surface wind setting (Monahan: none below 9 kts, fading in to 12 kts, ~1 % at 20 kts, ~4 % at 30 kts, at most 12 %; crests bigger and farther apart in strong wind),
patchy, lit by the sun. Far away the specks get bigger so they stay a few pixels wide instead of blurring. Within about 300–700 m each speck is shaded like a small breaking wave by the slope of the speck pattern along the wind (bright downwind half, grey-green thinner upwind half, a dark wave face just downwind, sun-facing faces brighter); the Settings window can switch this off. The Settings window switches whitecaps on/off.
A close-up sun-lit wave texture with foam on its crests (dark and light faces, glints, lace) was built and removed
(user: did not like the close-up waves); close up the specks stay, with their wave shading. Previews remain in `Drafts/`.
**Sea waves** (shader pass 1, `Blend DstColor SrcColor`): drawn as a darker / lighter version of Juno's own water colour
underneath (painted colours looked like brush strokes). Two wave systems, as in real oceans, shaded like water (faces
tilted towards the camera reflect darker sky, faces tilted away brighter sky, by real Schlick Fresnel (F0 0.02) of a sky whose brightness follows the reflected ray's height (bright hazy horizon to ~0.42 overhead, the sea below the horizon, a faint deep-water body), applied as a ratio against flat water because the pass multiplies Juno's colour, so wave detail shows away from the sun too, limited to ±35 % and faded out at grazing view and where a swell wave spans only a few pixels (near the horizon and in the middle distance it turned the sea into blocky bands, worst with the Half / Third pattern); Wave settings **Sky reflection** switch, off by default (on today's flat water it looked much too smooth and mirror-like; kept for real 3D waves), off = the older fixed tilt shading; subtle sun):
- **Swell** (Wind panel: **Swell height** Auto or none–heavy, and **Swell length** Auto or 60–400 m, both default Auto; Auto follows the surface wind setting, `WeatherSettings.SwellHeightNow` / `SwellLengthNow`: height ~70 % of a fully developed sea, at least Low (0.6), at most Heavy (3); length 150 m in calm weather, 150 + 10 (U − 5)^1.2 m, at most 400; whitecaps far away stay dots, a Fade option and a fixed whitecap texture were tried and removed): from distant
  storms, always there, also in calm wind; long, low, nearly parallel (±5°), gently bent, in sets. Direction: the fixed
  panel direction, otherwise the prevailing drift at this latitude (east in the westerlies, west in the tropics).
- **Wind sea**: Pierson–Moskowitz peak length 0.83 × wind² (3 m at 2 m/s, 83 m at 10 m/s, at most 350 m), glassy below
  1.5 m/s, more spread (up to ±29°, uneven angles: even ones made a diamond raster) and broken crests; turns with the wind.
  At light wind its short waves are below a pixel from any distance and filter away, leaving only the swell.
Each train is smoothly filtered by its size on screen (**Wave raster filter**, 1–15 px, default 2: half contrast where a
wave is that long; the crest overtone 4× harder), so the swell reaches far without a raster (an on/off limit at 1.5–3.5 px
aliased into a fine raster). Shader code lives in `Water/Shader/WhitecapsCommon.cginc`; `Whitecaps.shader` has both passes plus the utility passes, `WhitecapsSea.shader` the sea pass alone (used on frames without whitecaps or surf: one draw per tile instead of two), `WhitecapsOne.shader` both in one draw (Blend One SrcAlpha; **One-pass drawing**, experimental, off by default; a sea factor above 1 needs a float colour buffer). Whitecaps always keep their finest detail (skipping it at a distance, "Cheaper" / "Simpler distant" switches, made visible bands; removed). Coast map textures are reused across rebuilds and uploaded one per frame (3 frames; all at once made a hitch); the coast map and land mask build on dedicated below-normal-priority threads. Island wind wakes beyond the 60 km coast map come from the land mask's G channel (`LandMask.Wake`: 2 km cells over 1000 km, rays upwind, strength min(1, h/150 m), length max(1 km, 50 h) × wind scale up to 100 km; rebuilt on a wind-sector change), so islands trail calm plumes in the glint seen from orbit. Wind streaks are modulated by 30-60 km regions (0.25-1.75× strength, ±10 % roughness) so they are patchy, not brushed. **Distant whitecaps** (Wave settings slider, default 80 %): far away the enlarged whitecap dots first dim to 40 %, then fade out, ending at size level 3.32 + 5 × slider + 10 × max(slider − 0.6, 0)² (2.5× farther than first tuned; 95–100 % blends into no fade), measured on the unclamped size level (the clamped one put the whole sea seen from orbit on one level, so one slider step switched it on or off), so the sea from orbit is not snow-like. Close-up whitecaps get ragged edges (a finer noise in the specks' drifting frame eats into the outline, faded by pixel size vs speck size, so no ring; reach set by the **Torn whitecaps up to** slider, ~250 m default); whitecaps skip the close-up shading sample and the finest noise layer where no speck can appear (exact). The half-res pattern is worked out only for cameras that drew sea tiles this frame. **Surf pass only near coasts** (Performance, on): without whitecaps, tiles outside the coast map get the sea pass alone. **Cached roughness** is on by default: near map 512² over 80 km every 2 s; far map 1024² over 400 km (390 m texels; 1.6 km smeared the wind streaks into haze from high up) every 7 s, baked as four 512² quarters on four frames into a staging map, never in a frame with a near bake; beyond it roughness is worked out live. A changed wind setting turns the wave direction at once (natural changes still follow over ~30 s). **Wave resolution** (Settings > Performance: Full / Half, default, about 5 fps / Third): before each camera that draws the sea renders, shader pass 3 works out the sea pass pattern into a reduced-size texture (each pixel's view ray meets the sea sphere; corner rays from C#, `WhitecapLayer.RenderPattern`), and pass 1 only looks it up; whitecaps stay full resolution. **Cached roughness** (same group, experimental, off by default): the roughness field (gust patches, streaks, wind wakes, foam rows) is baked by shader pass 4 into an 80 km map around the camera every 0.5 s and an 800 km map every 2 s (`WhitecapLayer.BakeRoughness`, 1024² RGHalf each); the far map is read with a smooth cubic B-spline (4 bilinear reads; plain bilinear showed its 1.6 km texels as blocks from high up); both passes read it instead of ~20 / ~10 noise lookups per pixel, and work it out live only outside the far map. A pre-rendered repeating wave texture was considered and not built: the pattern varies with distance, coasts and time, so it would cover more pixels than the screen. **Performance** (Settings, each on by default, off = the slower original for comparing frame rates; sea shader cost was ~100 -> 60 fps): one swell field where both wrap fields agree, direction blend only over a narrow band, skip wave trains below 3 % filtered strength, whitecaps without the gust patches (whitecap roughness also skips the streaks below foam-row winds); optional, off by default: **One whitecap size**, **Fewer choppy-sea waves** (1 stronger extra train instead of 3), **Simpler sun glint** (sea pass roughness without gust patches). **Realistic wave speeds** (Settings, default on): each train moves at deep-water crest speed
1.25 × √length m/s (150 m swell: 15 m/s), its bends and sets at half that (wave groups), whitecaps at 0.74 × wind
(slightly slower than the shortest wind-sea waves). Off: everything drifts at the calm speed below, waves at 1/0.9 of it. **Wind patches** = roughness variation (Look slider), no longer painted dark (that looked like cloud
shadows): calm wind wakes downwind of islands (always on, also at slider 0), scaled by the land's height (full strength from 150 m, length 50 ×
height, at least 1 km; a fixed 150 km made every coastal bump trail a streak across the map) and by the wind (length × wind/8 m/s,
0.5–2.5), plus a calm strip right behind any land (0.3–2.5 km × the same factor), breaking into fingers; and by wind speed: below ~5 m/s random areas (20–80 km) and drifting gust patches (1–10 km,
"cat's paws") with strong contrast, and below ~3 m/s marbled film slicks instead of the gust patches (a domain-warped field's smooth veins and patches, ~8-20 km (25-60 km looked too large), changing over about an hour; the glint keeps a little roughness at 0 wind, as at 1.2 m/s, so they show; own **Calm slicks** slider, default 1, stronger near the surface: 3 × (1 km / altitude)^0.523, at most ×10 (100 m), ×3 at 1 km, ×1 from ~8 km; preview `Drafts/InternalWaves.png`), from ~5 m/s irregular wind streaks along the wind ~1–5 km apart (boundary-layer
rolls), from ~11 m/s with the whitecaps gathered in them (preview `Drafts/WindRegimes3.png`; thin slick lines were tried
and removed: they looked like shipping routes). Roughness scales the wind sea, the whitecap amount and the spread of a sun glint (Cox–Munk slope,
divided by the glint at average roughness that Juno already shows), so they show mostly in the glint, as in satellite
photos. Previews: `Drafts/Glint_preview2.png`. Specks are pass 2, normal blending. The layer lies on Juno's sea tiles, lifted above Juno's
raised waves (2.2 × wave amplitude × the stock "wave height scale" ratio + 0.5 m over the whole wave range; less let crests
poke through as lighter blobs) and by dist² / (32 R), at most 12 m, with land masked out (coast map nearby, else `Water/LandMask.cs`: a coarse 1000 km land map of ~2 km cells, built in
the background; without it, wind patches and glint showed over low land in blocks, from orbit) (the uncapped lift poked the layer above low
coasts from high up) (Juno tessellates its water onto the round planet while the layer keeps
each tile's flat triangles, which sag a few metres on far, km-sized tiles and hid the layer there in blocks).
**Juno ripples** (Stock water, `Water/JunoRipples.cs`): Juno's water material has no ripple direction or speed setting
(checked once in game: two normal maps `_WaveNormalMap` "WaterBump" and `_WaveNormalMap2` "MediumWaves_norm", `WATER_MOVEMENT` 0,
`_WaveTime`, `_WaveOffset`). **Juno ripples** Normal / Fine off / All off swaps them for a flat normal map. **Live waves (test)** (off by default, `Water/LiveWaves.cs` + `Shader/LiveWaves.compute`): two 256² tileable normal maps (fine 40 m, medium 150-700 m growing with the wind, × Live wave size) made on the GPU every frame from a wind-aligned Phillips spectrum (cos⁴ spread, nothing against the wind: cos² with 7 % backwards gave mottled, directionless glitter; Tessendorf FFT: spectrum kernel, 2 × 8 Stockham stages, normals; slopes scaled to the Cox-Munk mean square slope for the wind; encoded r = 1, g = y, b = z, a = x); initial spectrum made on the CPU only when the wind changes noticeably; time runs as e^{-iωt} so the waves travel with the wind (Tessendorf's e^{+iωt} ran them against it); budget ~0.3 ms. Vind's sea layer draws them as its wind sea, one look-up per map in the anchor frame instead of the procedural trains, with the same lee / fetch / roughness strength (×1.3 to match the trains' shading); meanwhile Juno's own ripples are switched off. They first replaced Juno's ripple textures: Juno tiles those over the whole sea at several distance-blended scales (the second map turned 90°), so they had no coast effects and outshone Vind's waves (user). **Live wave strength** (% of the Cox-Munk slope, default 100) and **Live wave size** (% tile size, 5–400 %, default 100) for tuning. Restored on leaving the flight. A test that
slid their texture offsets along the wind was removed (no use, user). The stock water group shows the wind-wave factors
in one short line (longer text overlapped the rows below); the planet's own values row was removed.
**Coast map** (`Water/CoastMap.cs`, `Drafts/coast-swell-plan.md`): 640 × 640 grid (94 m cells; at 156 m a 1.5 km island's wrapped swell was smoothed away) over 60 × 60 km,
centre snapped to a 10 km grid on the craft (on the camera when it is over 60 km from the craft; following the camera, a view from high above at an angle moved the centre 20 km and a bay near the new edge got a different swell), rebuilt (re-centred) when that point is > 15 km from it; Wave settings **Save coast map (test)** rebuilds the map once and writes its depths and swell to `Vind coast depth.bin` next to Player.log (`CoastMap.SaveNextMap`; header VCD1, cells, size, swell angle / length, wind angle, wake scale, centre, then depths), for previews of a real coast; the snapping grid is fixed to the planet (10 km latitude / longitude, `CoastMap.SnapToPlanetGrid`; a grid in anchor-frame metres moved with every frame shift, so a bay was rebuilt with other map edges and looked different), and after a frame shift the kept centre snaps to the same grid point; swell or wind changes rebuild at the same centre (re-snapping moved it 10 km when the craft sat between grid points, changing a bay near the edge); kept and shifted (not
thrown away) when the whitecap anchor moves to a new frame every 200 km, so nothing pops from high altitude (a 40 km map re-centred every 5 km changed bays
near its edge with each rebuild, since swell enters at the map edge as if open sea lay beyond),
built on a background thread (Juno terrain via GetHeight with per-thread cache data: 2.2 µs per point, 146 ms per map,
identical to the main thread; ~5–9 s per map in all, in the background). Also rebuilt when the swell (direction,
length) or the wind's pattern direction changes; the old map fades out over 3 s. It holds:
- **depth** (checked in game against the coasts; land stored as at most −1 m, since blending a cliff cell's −100 m read
  "land" up to 78 m into the water and left a plain ring without waves along shores);
- **swell refraction and diffraction** as two wave fields (the textbook picture: swell bends round both sides of an island
  and the two families of crests cross behind it). Each field is a travel time from the upwind map edges with the
  slowness 1/√tanh(k₀h) (felt from about half a wave length deep; a quarter took the bending off the swell side of steep islands), with at least a 2 % seabed slope assumed round all land (on steep islands the crests behind the corners spread in circles and seemed to radiate from the island), by free fast sweeping (eikonal) so fronts wrap
  round land; field + may wrap round each island's +side only (a thin wall runs 20 km downwave from its −side edge; only
  for land wholly inside the map and at most 15 km across the swell: for land reaching past the map the "ends" moved with
  every rebuild, and whether big land reached the edge flipped with the map centre, so bays changed after rebuilds), field
  − the other way. On open water both are identical and are drawn at half strength each (= one swell); behind islands
  they cross. A single field met in V-shaped kinks (and a downwave-only sweep left empty lanes). Smoothed (and ~1 km
  either side of the walls, so the wake spreads out gradually), with gradients stored (neighbour-texel gradients made
  straight segments with corners). Kept in the lee up to ~1 km behind land, fading out by ~4 km (kept longer,
  the walls downwave of islands and coast ends left zig-zag seams and bends across open water); smoothed over ~0.8 km
  either side of the walls. Shallows bend the swell fully only within ~1–2 km of a shore and at 10 % farther out (slowness blended towards the assumed-shelf one; a shoal 3–5 km out bent crests long before the coast); rocks under max(600 m, 2 swell lengths) do not count as shore for the reach and bend only within ~3× their size; rocks under max(200 m, 0.75 swell lengths) are left out of the solve and walls entirely, without shelf (a single-cell rock twisted the crests into a swirl), their surf stays. Bending only near real land, as far as the assumed shelf reaches half a wave length of depth (150 m swell: 3.75 km),
  fading out over 1.5× that again (submerged shoals far from coasts bent the open sea into S-shapes; a fixed ~1.3 km cut the
  bending off in sharp kinks), except where the fields differ or land lies upwave (else the crossing stopped after ~2 km, and a seam showed on the centre line). Crests shorten (and steepen) with the bend within ~5 swell lengths of land (fading), further out only as the depth makes
  them, at most 1.8× (deep-water bends behind islands looked stretched and too dark), fade beyond ~80° of turning, are up to 1.4× steeper over shallow water and gone in the surf (depth < ~1.3 ×
  their height); diffracted swell is at 35 % right behind land (open water upwave = the straight ray or 3× the shortest of 5 rays over ±15°,
  whichever is less: averages let the open rays outvote a small island, the shortest ray alone darkened whole bays) (60 % left
  sheltered bays too lively), full again over ~30 wave lengths (at least 4.5 km) × Lee length; behind an island the two fields cross, then join into one set of crests about half an island width (across the swell) downwave, with the swell dimmed where they join (it hid knots) and the crests smoothed across the lee's edges (the walls left a straight break there); each field's wall behind an island runs downwave only 3 island widths (at least 1.5 km) and stops at other land (20 km walls behind islets reached the next coast and closed it off, so the swell there spread out from the beach), and straighten out over the next 1–2.5 widths (near shores and in bays the bending stays); after that the swell runs on straight but dimmed. Crests turned beyond ~80° keep 40 % (bays round a corner went flat). The assumed 2 % shelf applies only within about half the nearest landmass's size (`NearestLandSize`; at least 300 m, fading over as much again), and bending is kept to 0.25 L / slope from land, faded over the same width (a 25-wavelength shelf round every islet bent sideways swell into big fans of arcs). Shortening and steepening from depth fade out with the distance to land (reach max(1.5 km, 12.5 L), over the same again), so shoals far from land leave the swell unchanged; reef surf stays. Swell height also follows ray spreading (`CoastMap.Spreading`: ln A changes by −½ × divergence of the bent wave direction along each ray, integrated in travel-time order, at half strength and clamped 0.35–1.3 (full strength flattened inlets), bays at least 0.6; stored with the join dimming in the minus map's A, scaled by Coast effect); slowness is capped at 1.6 (rising gradually to 2.2 within ~1.5 km of land, so crests turn towards the shore; 3.2 within 600 m was too abrupt for the solver and hooked crests perpendicular to the shore; the solver also sees the shore one cell further inland, land cells next to water as 1 m deep, so its rough last cell lies under the land; not for landmasses under ~3 × 3 cells, which stay solid obstacles), depth shortening at 1.5×, the near-land band at 0.3 × Coast effect and shortening × shoaling at 1.7× (where the bent field packs crests closer than that, e.g. bends and joins over deep water, the swell is weakened by the same factor, so bends no longer read as higher waves); besides, the coast map dims the swell by up to 65 % wherever either field bends sharply over open water (curvature 1/3000–1/800 per m, smoothed ~300 m, not within 0.3–0.8 km of a shore), since bends still read as darker bands (crests packed 2.8× and made tight fans and glint streaks; review `vind-coast-review.md`). Behind mainland (land > ~15 km across the swell) the shadow's open water upwave is measured along the locally bent wave direction (`CoastMap.BayShelter`), so swell bending into bays is not dimmed as if sheltered; behind islands the straight field stays.
  Preview of the two fields round a test island: `Drafts/IslandSwell_test.png`.
- **fetch** (open water upwind along the wind): the wind sea is fetch-limited (JONSWAP; fully developed at 2240 × wind²
  m): shorter (length ~ fetch^(2/3)) and lower (strength ~ √fetch, at least 5 %; before, it was back at full strength 400 m behind land) with little fetch, so a lee shore gets a calm band that fills in; the swell behind mainland (land over ~15 km across the swell, blended from 8 km) starts near 0 and grows back over 30 km × Lee length instead of 35 % growing over 30 wave lengths, applied as a factor in the coast map's swell height factor (`CoastMap.MainlandShadow`, rebuilt when Lee length changes; measured with landmasses under 5 km taken out, so islets lying in the mainland's shadow keep it instead of their own short lee; the shadow field is blurred ~0.8 km, 3 box passes of 17 cells, so its edges fade instead of cutting crests off); the swell shelter the shader's shadow reads is capped at 1.2 × the shadow's end (30 wave lengths × Lee length) and smoothed ~300 m (2 box passes of 5 cells): the open sea counted as ~1000 km, so the GPU blend between cells gave a ~10 m hard edge (three fixed sets of 1, 0.5 and 0.25 × the length, cross-faded in log
  length), counted as grown at 10 % of the physical fully-developed fetch × Lee length (at the real 160 km for 8 m/s the
  lee stayed empty for tens of km), nearly calm in the lee of land and in very shallow water.
The swell also curves gently over tens of wave lengths and varies in strength over kilometres (long-range variation).
**Surf** (Look slider, default 1; in the whitecap pass, `SurfFoam`): the swell breaks where the water first gets shallower
than ~1.3 × its height, in a band along reef edges and shores where swell arrives (open water upwave over 2–12 wave
lengths; sheltered bays filled with white blocks), as white water on the front of each crest of the main swell
train (same phase as pass 1). Short irregular pieces (each breaks a bit earlier or later, with its own width; long even
bands looked like strokes), thinner foam behind; on the shallow flat, up to the waterline, each wave runs on as a white bore on its crest, only behind the stretches that broke (the surf's own pieces, slightly wider), and leaves lace streaks along the crest that fade until the next wave, plus soft faint patches drifting shoreward (steady threads with no wave showed as stray streaks). The white water keeps the original puffy clump outline with holes, filled with streaks along the crest that move with it instead of flat white (solid white looked too pronounced; a lace-only look made square pieces), evened out where a few metres are below a pixel. Holes and fine edges are dropped
when a few metres are below a pixel. Preview: `Drafts/Surf_preview2.png`.
**Sea shape** (Look slider): Auto (default) follows the surface wind: clean parallel swell lines below ~4 m/s,
short-crested from ~10 m/s (swell directions spread 2.5× wider, crests broken into pieces ~3 wave lengths long that step sideways and dim to half at most, so no flat dull areas, 3 extra
wind-sea trains over ±45°; like a windy satellite image); or a fixed mix from Parallel to Short-crested.
**Master switches** (top of the Wind panel's controls and of the Settings window): **Wind effects** (off = calm for
craft forces, IAS and the Volken link) and **Sea effects** (off = no sea layer; Juno's own water sliders and ripples restored).
**Settings presets** (bottom of the Settings window): **Reset to mod defaults**, **Save my settings** (to "Weather.User."
PlayerPrefs keys, one set) and **Load my settings**, for the Settings-window settings only (the Wind panel's wind,
turbulence, swell and speed unit stay). Both panels are rebuilt on the next frame, since slider limits and texts are fixed when a panel is built.
**Wave settings** (Advanced Settings window, each 1 = default, 0 = off): whitecap amount, whitecap brightness, swell contrast,
wind-sea contrast, sun on waves, coast effect (0–3: bending, shoaling, surf, shadow), lee length (0.1–5), surf brightness, wind patches (default 1 = shader strength 0.5, ×1 up to 20 km camera altitude rising to ×2.5 from 200 km; over the same range the calm patches' thinning of whitecaps is halved, `_CapSuppress` 1 → 0.5, so the shine stays but whitecaps are suppressed less from high up), calm slicks (own strength, default 1 = shader strength 0.4), sun on waves (default 2.5) and wave raster filter (no near cut-off: removed, always 0). No distance fades (user choice): the haze,
shallow-angle and distance fade-ins and the dimming of far specks were removed. Swell and patches are drawn in any wind,
also with whitecaps off. Earlier versions: pale 15 % patches looked like fog on Juno's dark sea.

**Link to Volken (optional, API v1, `Assets/Scripts/Wind/WeatherApi.cs`):** Weather owns the air (wind, gusts,
turbulence, craft forces), Volken the sky (clouds, fog, weather areas). Neither references the other; Volken finds
`Weather.WeatherApi` by reflection. `TryGetWind` gives clouds the steady wind (no gusts) at their height;
`TryGetPrevailingRotation` gives one planet-wide map rotation rate (prevailing drift at 40°, settings only).
`RegisterWeatherSource` lets Volken report the local look (Clear … Stormy weights plus a preset factor); `LocalWeather`
turns it into a gust nudge (×0.8 clear / hazy … ×1), storm squalls (2.5 m/s spread) and a low-turbulence level within
the slider's range (Hazy 0.5 … Stormy 3 = Severe), eased over ~3 s. Slot `PresetArea` (Volken: 1 inside the preserved
preset spot) blends back to the slider there. Mean wind
speed and direction stay as set, and nothing Weather gives Volken depends on Volken (no feedback loop). The Wind panel
shows the local factors. Without Volken everything stays as set.

## Build

Unity 2022.3.62f3. Juno ModTools and `Assets/Plugins/0Harmony.dll` are copied from the
Volken2 project. Requires the Juno Harmony mod in game, like Volken.

1. Close Juno. Open this folder in Unity Hub (Add > Add project from disk).
2. Open *SimpleRockets 2 > Mod Builder Window* and save the mod (Debug is fine for testing).
3. Put `Vind.sr2-mod` in Juno's `Mods` folder (remove an old `Weather.sr2-mod` and its `.sr2-mod-info`), start Juno and enable **Vind** in the mod list. The tools name the compiled code after the mod (`Vind.dll`, listed in ModData); the C# assembly and namespace stay `Weather`.

## Check that it loaded

In `Player.log`, look for a line starting with `[Vind] Loaded`, and three lines
`[Vind] Wind patch for … applied.` (body drag, wings, parachutes). A patch that no longer fits
the game code is skipped with a warning instead.
Log lines from this mod always start with `[Vind]`. In flight it logs the terrain-lookup timing
once per planet and the wind at the craft every 10 seconds.
