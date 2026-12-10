# Thermals plan (built, not tried in game)

Rising columns of warm air over sunny land, felt by craft, shown on the wind dial and optionally heard.
Status (2026-12-09): built, not tried in game. Both projects compile with 0 errors; editor test passed (§10). Design and
decisions approved by the user (§9); the user asked to build the whole plan.

Ownership: the build touches the wind code (`Wind/WindModel.cs`, `Wind/CraftWind.cs`, `Wind/LocalWeather.cs`,
`Wind/WeatherApi.cs`, `UI/WindPanel.cs`). Build it in the wind session, not the water session.

## 1. When thermals exist

All factors are 0–1, multiplied together: `T = S × L × W × C × level`.

| Factor | Formula | Notes |
|---|---|---|
| Sun `S` | `smoothstep(0.10, 0.70, sin(elev(t − lag)))` | elev = sun elevation at the source. lag = day length / 16 (~1.5 h on a 24 h day), so the peak comes early afternoon. 0 at night. |
| Land `L` | 1 if the source's ground is ≥ 2 m above sea level, else 0 | Terrain height as in `WeatherApi.TryGetWind`. Sources are never placed on water, so the sea gets only the gentle sink. |
| Sun-facing slope `A` | `clamp(dot(n, sunDir) / max(sin elev, 0.2), 0.6, 1.5)` | n = ground normal from 4 height samples ±150 m. Multiplies T. |
| Wind `W` | `1 − smoothstep(7, 13, U)` | U = the surface wind setting / local 10 m wind. Above ~8 m/s columns are broken (see §2, chop). |
| Clouds `C` | Volken look weights: Clear 0.8, Fair 1.0, Broken 0.7, Hazy 0.5, Overcast 0.1, Stormy 0 (weighted mean) | Without the Volken link: 1. |
| `level` | Off 0 / Weak 0.6 / Normal 1 / Strong 1.5 | The only setting; Off until tested, then Normal (§9). |

## 2. One thermal

- **Sources.** A jittered grid in the anchor frame (east/north metres), cell size `D = 1500 m`.
  - Each cell hashes (planet seed, cell index): exists if `hash < 0.7`; position = cell centre ± `0.35 D`; strength `k = 0.5–1.3`; phase.
  - Sources stay fixed on the ground (hot spots), so a thermal comes back at the same place cycle after cycle.
- **Life.** Cycle `P = 12–20 min` (hashed per cell).
  - Envelope `g = sin²(π · age / (0.75 P))` while `age < 0.75 P`, then 0 for the rest of the cycle.
  - Each cycle the position moves by up to ±150 m (hash of cell and cycle).
- **Top `zi`** (m above ground): `800 + 1200 · S_day`, where `S_day` is S smoothed over ~1 h (rises through the day). With the Volken link: the cloud base, if lower.
- **Core speed:** `w0 = 3.0 · k · T · g` m/s, capped at 5 m/s.
- **Height profile** (Allen-type), with `x = z / zi`:
  - `p(x) = 2.18 · x^(1/3) · (1 − 1.1 x)` for 0 < x < 0.9; 0 above.
  - Peak 1 at x ≈ 0.23. Weak in the first ~50 m above ground.
- **Radius:** `R(z) = max(0.102 · x^(1/3) · (1 − 0.25 x) · zi, 15)` m. About 90 m at mid height for zi 1.5 km, so the column is 150–300 m across.
- **Horizontal shape**, with r = distance from the leaning axis:
  - `w(r) = w0 · p · [exp(−(r/R)²) − 0.35 · exp(−((r − 2R)/(0.7R))²)] − s_env`
  - The second term is a sink ring at about 2R.
  - `s_env = 0.6 · Σ (w0 · p · πR²) / D²` is gentle sink between thermals, about 0.05–0.2 m/s. Core, ring and background roughly balance the mass over a cell.
- **Lean.** The axis drifts downwind with height: `axis(z) = source + Uvec · z / max(w0 · p_mean, 1)`, with p_mean = 0.6.
  - At 10 m/s wind and a 2 m/s core it leans ~45° by zi / 3. That matches "short and leaning" in wind.
- **Chop in wind.** Above U = 7 m/s the column breaks into bubbles: multiply by `smoothstep(0.3, 0.6, Noise3(z / 150, age / 60, cell))`, faded in over 7–10 m/s.
- **Bumpy edges.** `TurbulenceSigma += 0.25 · |w0 · p| · ring(r)` with `ring = exp(−((r − 1.2R)/(0.5R))²)`. The existing per-part turbulence (`Turbulence.At` via `CraftWind.GustAt`) then shakes one wing at the entry.

## 3. Where it hooks in

| Step | File / method | What |
|---|---|---|
| New | `Wind/Thermals.cs` (static) | `Sample(planet, planetPos, time, agl, windEast, windNorth, out double vertical, out double sigmaAdd)`. Cache per (cell, cycle): source position, ground height, slope factor, k, P. Terrain is only sampled when a new cell or cycle comes into reach. |
| New | `Wind/SunAngle.cs` | Sun direction in the planet frame from the star's position (planet parent); fallback the flight scene's sun light. Elevation and the lagged value, once per frame per planet. |
| Hook | `CraftWind.Update`, after `WindModel.WindAt` | `vertical += th`, `Velocity += up · th`, `TurbulenceSigma += sigmaAdd`. Not smoothed with the hill lift (`LiftSmoothTime`): it is already smooth in space. |
| Hook | `LocalWeather` | Keep the look weights (now folded into gust factors) as `Factors.Thermal` (C above). |
| Not | `WeatherApi.TryGetWind` / `WindModel.WindAt` | Leave thermals out of the wind given to Volken (its clouds would otherwise be pushed by our own thermals: feedback). |
| UI | `UI/WindPanel.cs` | "Thermals" dropdown (Off / Weak / Normal / Strong; Advanced Settings, next to Wind on landed craft). The "Climb sound" slider is its own item (§5a). |
| UI | `UI/WindDial.cs` | Already shows the air's rise / sink; nothing new. |
| New | `UI/Vario.cs` | "Climb sound", separate item (§5a); not part of the thermals step. |

## 4. Interaction with existing wind

- **Ridge lift** (`WindModel.TerrainLift`): adds on top. Thermals peak in light wind, ridge lift in strong wind, so the two rarely compete. No cap on the sum beyond MaxSink (sink side only).
- **Turbulence:** the low-layer sigma gets the edge term above. The turbulence slider at Off still removes the edge bumps (sigmaAdd × the slider's factor > 0 only).
- **Wind on landed craft:** the landed share (`LandedWind` %) scales the vertical part too. Thermals near the ground are weak anyway (x^(1/3)).
- **Gusts / squalls:** unchanged. Stormy weather gives C = 0, so no thermals in storms.
- **Volken link off:** C = 1 and zi from §2. Only Vind's sources (blue thermals).

## 5. How players notice

1. Craft reaction: climb, a bump on entry, one wing lifted at the edge.
2. Wind dial: the existing rising / sinking bar.
3. The "Climb sound", if turned up (§5a).
4. Step 2: cumulus over the strong ones (Volken).

## 5a. Climb sound (separate item, can be built first)

Its own slider, "Climb sound", independent of Thermals (user: useful for slope winds too): far left = Off (shown as
"Off"), the rest of the range the volume up to 100 % (user). Default Off.
Next to it a "Sink tone" switch, default On (user): On = the low tone in clearly sinking air (below −2 m/s); Off =
climb beeps only. No cost of its own; with Climb sound at Off nothing runs at all.
- **What it hears:** any rising or sinking air at the player's craft. That is the same vertical-air value the wind dial's
  climb bar shows: ridge / slope lift, thermals and turbulence.
- **Sound:** a procedural tone (`OnAudioFilterRead`, no asset), in `UI/Vario.cs`, reading `CraftWind.Get(craft).Vertical`.
  - Above +0.3 m/s: beeps at `1 + 2·w` per s, pitch `600 + 150·w` Hz (capped at 1500 Hz).
  - Below −2 m/s, if "Sink tone" is on: a steady low 300 Hz tone, quiet.
  - Silent in between (dead band, so level air and the gentle sink between thermals are quiet).
  - Only under 3 km above ground.
- **Cost:** Off = no audio object and no per-frame work (costs nothing). Above Off: one value read per frame, and the tone made in
  the audio thread with no allocation.
- **Decided (user):** it follows the air's vertical motion at the craft (the climb bar's value), not the craft's own
  climb rate; the sink tone starts below −2 m/s and has its own switch (above).

## 6. Step 2: Volken link

Preferred: Volken owns the cloud layout and Vind puts the thermals under its clouds.

`WeatherApi` Version 2 adds an optional registration:
`RegisterCumulusSource(Func<IPlanetNode, Vector3d centre, double radius, double time, List<Cumulus>, bool> source)`.

Per cell Volken returns:
- the cloud base centre (planet frame);
- the base height above ground (m);
- radius (m);
- growth stage 0–1 (0 forming, 0.5 mature, 1 decaying);
- time to next change (s).

Within 5 km of the craft, every ~2 s.

Vind then uses:
- source = the point under the base, minus the lean;
- zi = the base;
- g = strong while forming (0–0.5), fading through mature, light sink when decaying (w0 × −0.3).

Vind's own grid stays on for "blue" days and fills where Volken reports no cumulus. Without a registration: step 1 only.

The alternative (Vind places thermals, Volken builds clouds on top) needs the reverse API (`TryGetThermals(centre, radius)`).

## 7. Cost

Per craft per physics step:
- 9 cells × (hash + ~4 exp + 1 noise) ≈ 1–2 µs;
- terrain samples only on a new cell or cycle (~5 heights; once per several seconds);
- sun angle once per frame.

Expected: well under 0.01 ms per frame for 20 craft. The climb sound's cost is its own (§5a).

## 8. Test plan

1. **Editor test** (VindTests, no game):
   - log w(z) and R(z) and the 10 × 10 km average w, which should be within ±0.05 m/s of 0;
   - S at noon / 15:00 / evening / night;
   - W at 3 / 9 / 14 m/s;
   - timing for 10⁶ samples.
2. **Game, glider at the launch site:**
   - Midday, 3 m/s wind, Normal: find lift of 1–4 m/s within a few km; climb to ~1–2 km; cores ~200 m wide; sink between.
   - Same place in the evening: weak. At night: none.
   - Fly out over the sea: only light sink, no lift.
   - 9 m/s wind: short, broken, leaning lift. 14 m/s: none.
   - Sun-facing hillside against a shaded one: stronger on the sunny side.
   - Wind dial bar (and the climb sound, if on) agree with the climb; entry bump lifts one wing.
   - Climb sound alone (Thermals Off): beeps on a windward ridge, low tone in strong lee sink (below −2 m/s; none with Sink tone off), quiet in level air; with the
     slider at Off, no audio object (profiler); volume follows the slider.
   - Volken overcast: almost none. Fair: normal. Link off: normal.
   - Landed craft at Wind on landed craft 0 %: no thermal push.
3. **Performance:** fixed-step time with 20 craft, Thermals Off vs Normal; and Off against the wind step without the
   thermals code (should match within noise; no Volken cumulus calls and no allocations with Off, checked in the profiler).

## 9. Decisions (user, 2026-12-09)

1. "Thermals" starts Off until tested, then Normal becomes the default. Off must cost nothing (user): with Thermals Off
   `Thermals.Sample` returns at once, before any grid, sun or Volken lookup; no Volken cumulus calls; nothing is
   allocated. The climb sound is not part of this (§5a).
2. Sound: yes, as its own "Climb sound" slider (far left Off, then volume to 100 %; default Off), independent of
   Thermals, for any rising / sinking air
   (user: useful for slope winds too; §5a); it follows the air's vertical motion, not the craft's climb rate (user).
3. Fixed hot spots that recur and lean with the wind (not drifting bubbles).
4. All planets with an atmosphere and a sun.
5. Step 2: Volken places the clouds; Vind puts the thermals under them (§6, preferred route).
6. Strong is capped at 5 m/s.
7. No thermals over the sea for now; cold air over warm sea is for later.


## 10. As built (differences from the design above)

- **Ring:** height set so the ring takes 40 % of a column's rising air and the between-column sink 60 % (ring factor
  ≈ 0.08 instead of 0.35, which would sink 1.7× the core's air). The between-column sink spreads around each column
  (Gaussian, 0.45 D) instead of a per-cell sum, so it has no steps at cell edges.
- **Grid:** rows of 1.5 km in latitude, each row split into ~1.5 km cells around the planet (seamless, all planets).
- **Lean:** with the craft's wind smoothed over 20 s, so gusts don't shake the columns around.
- **Sun:** `INode.SolarPosition` → surface frame at the lagged times; S_day = mean of S over the lagged hour. No
  fallback to the scene light yet. Lag capped at 3 h for slow planets.
- **Volken link:** `RegisterCumulusSource(Func<IPlanetNode, Vector3d, double radius, double time, double[] buffer, int>)`
  with 7 doubles per cell (plain types, since neither mod references the other), still API Version 1 (optional, found by
  name). Base height is above the planet radius; Vind subtracts its own ground. Volken has no CPU-side cells: it probes
  straight up from a 14 × 14 grid under its lowest layer (existing SunOcclusion pass, shader unchanged), joins cloudy
  points into cells, reports nothing when > 65 % is cloudy (a layer, not cumulus), and gives stage 0.25–0.5 (no life
  cycle in Volken's clouds). Vind drifts the cells with the wind between asks.
- **Climb sound:** `UI/Vario.cs`, Advanced Settings next to Thermals; volume 25 % amplitude at 100 %.

Editor test (`Assets/VindTests/Editor/ThermalsBench.cs`, 2026-12-09, Unity 2022.3.62f3 batch, synthetic flat land, sun overhead):

| Check | Result |
|---|---|
| Profile, zi 1.5 km, w0 3 | 1.6 m/s at 25 m, peak 3.0 at 350 m, 0.7 at 1.2 km, 0 from 1.35 km; radius 40–115 m |
| Balance, 10 × 10 km, 150–1200 m, wind 0 / 3 m/s, 3 times | worst mean ±0.001 m/s (limit 0.05); lift up to 3.2, sink down to −0.24 m/s |
| Strong / sea | strongest lift 4.3 m/s (cap 5); over the sea never above 0 |
| S (24 h day, lag 1.5 h) | 9 h 0.46, 12–15 h 1.00, 17 h 0.94, 18 h 0.46, 21 h and night 0 |
| W | 3–7 m/s 1.00, 9 m/s 0.74, 11 m/s 0.26, 13+ m/s 0 |
| Timing | 1.46 µs per sample (10⁶, 40 km flown); 20 craft 0.031 ms per physics step |
| Off | 6.4 ns per call vs 5.2 ns for an empty call; no GC runs over 10⁶ calls |

Not checked in the editor (needs the game): the sun direction from the star's position, the Volken probe and readback
order, the climb sound itself. In-game checks: §8.2, plus two from the Volken review: the probe grid follows the
player's craft, so thermals under cumulus may hop up to ~400 m every 2 s (if that shows, ask Volken for a fixed surface
lattice); clouds narrower than ~770 m can be missed (no thermal under them).
