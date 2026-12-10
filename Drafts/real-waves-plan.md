# Plan: real 3D waves near the camera, with matching floating physics (not built)

Goal: up close, the sea has real swells with height that hide the water behind them, like SFS2, KSA and most modern
ocean games (FFT ocean on a camera-following mesh). Craft float, pitch and roll on those same waves. From high up
nothing changes: the far sea stays Juno's water with Vind's shading layer on top.

## What Juno already has (read from the game DLL)

- **Stock waves are real geometry already.** Juno's water shader raises tessellated tiles into waves near the camera
  (Water quality setting "Waves"; `WaterMaterialModifier.UpdateWaterWaveOffset` / `UpdateWaterWaveFadeOutDist`).
  Vind's layer already lifts itself above those crests (`WhitecapsCommon.cginc`). The shape is a fixed sum of sines
  (amplitude, length and speed from `PlanetWaterConfig`, which Vind's "Waves follow wind" already scales). So they look
  regular, with no direction, groups or steep crests.
- **Physics already follows those waves, partly.** `ReferenceFrame.GetWaterWaveOffset` evaluates the same sine waves
  on the CPU. It's used for parts in precision buoyancy mode (`CraftScript.GetSpanSubmergedPercent` /
  `GetColliderSubmergedPercent`), the camera-under-water check and the reflection plane. Body-level buoyancy
  (`BodyWaterPhysics.ApplyBuoyancy`), the non-precision part path (`PartWaterPhysics.CalculateUnderwaterPercent`) and
  `BodyScript.IsWaterReachable` use the flat sea level (`GetAltitudeAboveSeaLevel`).
- **Juno's water shader source isn't available**, so its wave formula can only be tuned through its values, not replaced.

## Approach

Vind takes over the water only within a few km of the camera. One wave function drives both the picture and the physics.

1. **Wave heights on the GPU (extend Live waves).** `LiveWaves.compute` already runs a Tessendorf FFT for normals
   (~0.3 ms). Add height and sideways (choppy) displacement outputs for two or three tile sizes (about 40 m, 250 m and
   1 km, growing with the wind). Add Vind's swell trains (with lee, fetch and coast bending) as a few analytic Gerstner
   waves. Expected extra cost is about 0.1–0.2 ms.
2. **Near-sea mesh: swap the material on near tiles.** Juno draws its sea as separate quad tiles. Tiles within about
   3–5 km of the camera get a Vind water material whose vertex shader moves the tile vertices by the wave displacement;
   farther tiles keep Juno's material. Vind's existing shading layer keeps drawing on top everywhere, so the look matches.
   The swap edge must be invisible (step 1 showed hard, square tile edges):
   - Waves fade by camera distance, not per tile: the swap reaches at least one whole tile (~1 km) beyond the end of the
     wave fade, so every tile at the fade's edge is already Vind's and flat there.
   - Juno's stock sine waves: inside the fade zone either matched by Vind's material or set flat (their height to 0 near the
     camera), so near and far water are the same height and shape where they meet.
   - The Vind material must look exactly like Juno's at zero wave height (no brightness step): "Copy, unchanged" in step 1
     was slightly lighter than Juno's own water although every material setting matched; find and fix that first.
   - **Fallback if tile swapping can't be done cleanly:** Vind draws its own camera-centred ring mesh (dense near, coarse
     out to ~5 km) and Juno's stock waves are set to height 0 there. The risk is Juno's flat water showing through the
     troughs, so this is second choice.
   - What the Vind material must cover that Juno's did: see-through shallow water, coast foam, the planar reflection
     (`WaterReflectionPlaneScript`) and the underwater view. Plan to copy their look roughly, not exactly; the far tiles
     stay Juno's.
3. **Physics on the same waves (Harmony).**
   - Replace `ReferenceFrame.GetWaterWaveOffset` (both overloads) with Vind's wave height at that spot. That makes
     precision buoyancy, the camera check and the reflection plane follow Vind's waves.
   - Transpile the flat-sea calls in `BodyWaterPhysics.ApplyBuoyancy` and `PartWaterPhysics.CalculateUnderwaterPercent`
     to the with-wave height, so normal (non-precision) craft also ride the waves. Leave `GetAltitudeAboveSeaLevel`
     itself alone: flight data and cameras read it.
   - CPU wave height: the swell trains are analytic, so they're exact and cheap. For the FFT part, either read back a
     small height map from the GPU asynchronously (one frame late, invisible at sea speeds) or evaluate only its
     longest few waves on the CPU. Waves shorter than ~10 m hardly move a craft, so they can stay picture-only.
   - Cost: a few height lookups per part per physics frame. Far below 0.1 ms for normal craft.
   - Optional later: wave orbital water velocity in water drag, so waves push boats sideways and surf carries them.
4. **Settings.** One switch, "3D waves near camera" (off by default at first), and maybe one range slider. Height
   follows Vind's existing wind, swell and lee settings, with no new wave sliders.

## Frame rate

Target: within about 1 ms of stock water. Juno already tessellates and displaces its near tiles, so moving the vertices
by a texture look-up instead of sines costs about the same. The new cost is the extra FFT outputs (about 0.1–0.2 ms) and
any duplicate draw where Vind's layer sits on a Vind tile. Can be merged later, as with "One-pass drawing".

## Risks and unknowns (check in this order)

1. ~~Can a mod give single Juno sea tiles a different material, and keep it through Juno's tile rebuilds?~~ Yes (step 1,
   2026-11-27): swapped per draw in Vind's DrawQuads hook, it follows the camera, stays when flying low, drops away
   higher up, and costs no visible fps. Open: hard tile edges (see Approach 2) and the slight lightening of a copy.
2. Juno's tessellation density on near tiles: 25 × 25 vertices per 476–951 m tile, ~20–40 m apart before Juno's GPU
   tessellation. Not dense enough for 2–5 m: the Vind material needs its own tessellation stage.
3. Matching Juno's see-through water, reflection plane and underwater view closely enough at the near/far edge.
4. Volken fog and clouds read the depth buffer; displaced water must write depth like Juno's does.
5. Physics warp with big waves: craft may bounce. Scale the waves down above 2× physics warp.
6. Landed craft on beaches, and splash and impact effects still using the flat sea level.

## Steps (each tested in Juno before the next)

1. ~~Near-tile material swap test (no waves). Go / no-go for the approach.~~ Go (Stock water "Near-sea tile test").
2. FFT height and sideways displacement plus swell Gerstner waves; show heights in a debug view. Built (Stock water "Live wave heights (debug)"): heights for the two live-wave tiles (40 m and 150-700 m; no 1 km tile: the wind sea peaks well below that, and the swell is analytic), swell Gerstner waves in C# (`SwellWaves`, shared later with the physics). Done (2026-11-27, 7.3 m/s): fine tile Hs 0.36 m, medium 1.09 m against 1.14 m fully grown (heights scaled to Hs = 0.21 u²/g, 10 / 90 % by variance, independent of the strength and size sliders); swell 0.92 m; heights under the camera swing as expected; waves travel with the wind.
3. Vind near-water material: displacement, edge fade and basic shading; Vind layer on top. Built, compiles, not yet tested in Juno (Stock water "3D waves near camera"): Juno's own water shader recompiled as Vind/NearWater with Vind's displacement, so reflections, see-through and lighting are Juno's; fade 0.7-1.5 km, swap to 2.5 km, tessellation edge 12.
4. Physics: `GetWaterWaveOffset` patch first (precision parts), then body and non-precision buoyancy. Test with a small
   boat and a seaplane at several wind speeds.
5. Matching the see-through, reflection and underwater look; frame-rate comparison against stock water.
6. Optional: wave orbital velocity in water drag.

## Ideas from another Juno ocean mod (not decided; ideas only, no code taken)

Seen in "The Dawn Environment" (decompiled C#, shaders unreadable). Weighed against what Vind already has:

- **Already covered:** seabed depth map (Vind's `CoastMap`, 640 x 640, built off the main thread with a staged upload),
  wave height pinned to Hs = 0.21 u²/g (Vind scales its spectrum on the CPU, no GPU read-back needed).
- **Worth trying, cheap:** a few slow pattern layers (about 0.5, 3, 9 and 37 km) drifting with the wind, nudging sea
  state about ±20 % and gust patches about ±40 %, so the sea isn't the same everywhere; could feed the roughness
  patches and wind wakes. Live-wave map size by Water quality (256 px below High) and dropping tiles that shrink below a
  few pixels as the camera climbs: candidates if the in-game bench shows the live waves cost much.
- **Later, look:** lace foam from cell edges (Voronoi F2-F1, ~6 m tiles), close to surf design 1, only if the user
  picks a lace look. A gentler far glare from the sea's roughness (slope variance) above 100-200 km, as a refinement of
  the far sheen. A small sky and cloud map for rough-water reflections: only if Juno's reflection plane looks wrong on
  the 3D waves.
- **Not for Vind:** drawing only on Juno's own tiles with a swapped shader (cheap, but no real 3D waves up close; Vind
  already swaps per tile and adds its own tessellation, which is where its extra cost comes from).

## Reference clip comparison (user's Blender-style ocean clip; not decided)

The clip: one tile close up, strong sea, steep sharp crests and wide troughs (heavy choppy displacement, ~1/7 steep),
big white sun glints on every wave face. Vind today: wind waves sideways share `NearWaves.Choppy` = 0.6 (Blender's
default choppiness is about 1), swell Gerstner steepness capped at 0.8 summed over its three trains, but swell height is
low for its length (~1/150), so it reads as gentle bumps. Levers if the user wants it: choppy share 1-1.5 in strong
wind (watch crest folding), a steeper short swell, stronger glints on the 3D waves. Compare first with an in-game shot
from 20-30 m in strong wind at a similar angle; 1/7 is breaking steepness, real seas are mostly 1/20-1/30.
In-game shots from 13 m (46-49) diagnosed from code, fixes ranked: (1) height split fixed at 10 % fine / 90 % medium
tile: at 20 m/s the real share below 40 m is ~2 %, so the fine tile is ~2x too high (lumpy, folding); take the split
from the spectrum. (2) Juno's PBR lights the water diffusely (N·L on the reflection/refraction colour): steep wave and
fine-detail normals shade it like rock; diffuse from a smoother normal, the detail only in Fresnel and glint.
(3) Folded crests (choppy + `nrm *= sign(...)` flip) give the thin black lines: fade the sideways push where the
surface folds (Jacobian from the neighbour points already computed). (4) Whitecaps on crests from the same fold
measure. (5) Test whether the lifted sea layer (swell lines, glint) over the 3D tiles adds to
the mottle. Glints: compare with the sun ahead; heavy swell is mostly masked by the wind sea and the matte shading.
Raster (50): the fine tile's two copies (40 m, 1.37x turned 26°) blended by a 230 m mixer leave wide single-copy
zones that show the 40 m lattice; keep both copies always mixed, a third copy at an odd ratio, per-copy slow drift.
Close-up caps (51) are the 3D water's (frag `vindFoam`, after lighting, flat white, narrow edge): shade them, softer
edge with a bright core, foam trailing downwind, larger and fewer pieces with the wave length. Pale sea from altitude
(52-53): far tiles keep the Vind material (far wave texture at Cox-Munk slopes, Toksvig Fresnel tilt, far cap sheen)
under Juno's diffuse lighting, plus the sea layer; split by test (Water quality Off, whitecaps off), then weaken the
far texture / tilt and use fix (2).
KSA shot from a few km up (59, inspiration only): deep slate-blue sea, dense small sharp white flecks everywhere (not only
in the sun path), stretched across the wind in short rows, fading smoothly into blue haze. Closest Vind piece: the far
whitecap flecks of Water quality Off (56); levers: flecks instead of the far cap sheen on 3D tiles (size-capped), streak
shape stretched along the crests, darker far colour (Fresnel tilt `vindTilt`), haze fade left to Juno / Volken.

Difficulty overall: **hard**, about the size of the coast-swell work plus a water shader. Step 1 is cheap and decides
whether it's worth starting.
