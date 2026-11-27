# Plan: swell bending towards the coast (steps 1-3 built; step 1 checked in game, 2-3 not yet tried)

What happens on real coasts: as swell reaches water shallower than about half its wave length, it slows down
(speed ≈ √(g × depth)). The part of a crest in shallower water lags behind, so crests turn until they run almost
parallel to the shore (refraction). The waves also get shorter and steeper (shoaling), and finally break in a surf line
where the depth is about 1.3 × the wave height.

## Steps

1. **Depth map around the camera (C#)**: built in `Water/CoastMap.cs`, with a log check and the "Show sea depth (test)"
   view.
   - A 256 × 256 grid over 40 × 40 km around the camera, in the whitecap anchor frame, filled from Juno's terrain height.
     The sea floor exists under the water, so the real depth is known.
   - About 65,000 height lookups per rebuild on a background thread, using per-thread cache data at about 4 µs each.
     Rebuilt after 5 km of camera movement.
   - Uploaded as a small texture holding the depth. Distance to the coast comes with step 2.
2. **Phase map (C#)**: built.
   - The swell's travel time across the grid, starting at the upwind map edges, with the shallow-water wave speed from
     the depth (fast sweeping, 25–60 ms). This keeps crests continuous while they turn.
   - Plus the fetch for the wind sea: open water upwind of each cell.
   - Bending each pixel's direction on its own would pinch and tear the crests.
   - Known limit: behind islands the swell wraps around both sides, and a faint seam may show where the two meet.
3. **Shader**: built (bending, shortening, shoaling, surf fade; fetch-limited wind sea).
   - Offshore: the swell as now.
   - Over shallow water: blend into the phase map, so crests turn along the shore.
   - Shorten the wave length and raise the contrast as the depth drops.
4. **Surf line (optional).** White foam lines parallel to the shore, where depth < 1.3 × swell height. Uses the existing
   specks, or a thin band.
5. **Sliders.** Coast effect on/off, and surf strength.

## Risks and questions

- How fast Juno's terrain height lookups are, and whether they may run off the main thread.
- Coasts beyond the 40 km grid get no bending (the open-ocean swell there is unchanged anyway).
- Steep island coasts have deep water right up to the shore: little bending, as in reality.
