namespace Weather
{
    using System;
    using System.Collections.Generic;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using ModApi.Planet;
    using ModApi.Ui.Inspector;
    using UnityEngine;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// Juno's own (stock) water: the Advanced Settings window sliders (kept between flights, see the Water* settings) and waves that
    /// follow the surface wind setting. Changes live planet data only; the planet's own values return on leaving the flight.
    /// Shader values (waves, foam reach, reflection blur) apply instantly; per-vertex values need a water rebuild.
    /// </summary>
    public static class StockWater
    {
        private static readonly Dictionary<PlanetWaterConfig, Snapshot> Originals = new Dictionary<PlanetWaterConfig, Snapshot>();

        private static IPlanetNode _appliedPlanet;
        private static float _appliedWind = -1;
        private static bool _rebuildPending, _errorLogged, _removedReset;

        private static WeatherSettings S => WeatherSettings.Instance;

        /// <summary>The stock-water group for the Advanced Settings window.</summary>
        public static GroupModel BuildGroup()
        {
            var s = S;
            var g = new GroupModel("Stock water (Juno's own)");
            g.Add(new ToggleModel(
                "Waves follow wind",
                () => s.WavesFollowWind.Value == 1,
                on => Safe(() => { s.SetAndSave(s.WavesFollowWind, on ? 1 : 0); ApplyInstant(); }),
                "Juno's waves grow and lengthen with the surface wind setting: about the planet's own at 3 m/s, low and smooth in calm, up to 3× higher and 2× longer in a gale. The sliders below scale on top."));
            string[] rippleNames = { "Normal", "Fine off", "All off" };
            var ripples = new DropdownModel(
                "Juno ripples",
                () => rippleNames[s.JunoRipples.Value],
                name => s.SetAndSave(s.JunoRipples, System.Array.IndexOf(rippleNames, name)),
                rippleNames);
            ripples.Tooltip = "Juno's own moving ripple textures (fine 'WaterBump' and medium 'MediumWaves'), which move in a fixed direction. Off leaves only Vind's waves. Restored when leaving the flight.";
            g.Add(ripples);
            g.Add(new ToggleModel(
                "Live waves (test)", () => s.LiveWaves.Value == 1, on => s.SetAndSave(s.LiveWaves, on ? 1 : 0),
                "Test: Vind's wind waves are made on the graphics card every frame from the wind (real wave motion), calm in the lee of land like the normal ones. Juno's own ripples are switched off meanwhile. Off by default."));
            g.Add(new ToggleModel(
                "Live wave heights (debug)", () => s.LiveWaveDebug.Value == 1, on => s.SetAndSave(s.LiveWaveDebug, on ? 1 : 0),
                "Test for real 3D waves later: works out the live waves' heights too and shows them on the left of the screen (grey pictures, mid grey = sea level) with their sizes and the swell's. Needs Live waves on. Off by default."));
            var liveStrength = new SliderModel("Wind wave strength", () => s.LiveStrength.Value, v => s.SetAndSave(s.LiveStrength, Mathf.RoundToInt(v / 5) * 5), 5, 200, false);
            liveStrength.ValueFormatter = v => (Mathf.RoundToInt(v / 5) * 5).ToString("0") + " %";
            liveStrength.Tooltip = "Test: how big and steep the live wind waves are, % of a real sea at this wind: their glitter and, with 3D waves, their height. The swell has its own slider (Swell height, Wave settings). Lower = smoother, less glitter.";
            g.Add(liveStrength);
            g.Add(new ToggleModel(
                "Calm sea look (test)", () => s.RippleFade.Value == 1, on => s.SetAndSave(s.RippleFade, on ? 1 : 0),
                "Test: in little or no wind the small wind waves move at half speed and their shortest ripples are softened, so a calm sea stays textured but no longer flickers; true speed and full ripples from about 3 m/s wind. The swell always keeps its true speed. Off: the earlier look, everything at true speed. On by default."));
            g.Add(new ToggleModel(
                "Correct copy speed (test)", () => s.CopyTiming.Value == 1, on => s.SetAndSave(s.CopyTiming, on ? 1 : 0),
                "Test: the 3D water mixes each wave pattern with a turned, slightly larger copy of itself so it does not repeat. On: the copy gets wave maps of its own so its waves move at the right speed, costing about 0.4 ms per frame on the graphics card. Off: no extra cost, but the copy's waves move about 17 % too fast. On by default."));
            var liveSize = new SliderModel("Live wave size", () => s.LiveSize.Value, v => s.SetAndSave(s.LiveSize, Mathf.RoundToInt(v / 5) * 5), 5, 400, false);
            liveSize.ValueFormatter = v => (Mathf.RoundToInt(v / 5) * 5).ToString("0") + " %";
            liveSize.Tooltip = "Test: how large the live waves look on the water. Higher = bigger, longer waves.";
            g.Add(liveSize);
            string[] nearNames = { "Off", "Copy, unchanged", "Solid colour" };
            var nearTest = new DropdownModel(
                "Near-sea tile test",
                () => nearNames[s.NearTileTest.Value],
                name => s.SetAndSave(s.NearTileTest, System.Math.Max(0, System.Array.IndexOf(nearNames, name))),
                nearNames);
            nearTest.Tooltip = "Test for real 3D waves later, sea tiles within 4 km of the camera drawn with Vind's copy of Juno's water material. Unchanged: should look exactly like Juno's water. Solid colour: those tiles drawn as a plain colour instead of water, to see exactly which tiles are swapped. Logs the differences between the two materials once.";
            g.Add(nearTest);
            // TEMPORARY: finding the calm-sea blotches (user 305 / 308); remove with its shader switch once found.
            string[] blotchNames = { "Off", "No detail patches", "No copy mix", "No medium tile", "No 3D-wave tilt", "No coast distance", "No lee / fetch" };
            var blotchTest = new DropdownModel(
                "Blotch test (dev)",
                () => blotchNames[s.BlotchTest.Value],
                name => s.SetAndSave(s.BlotchTest, System.Math.Max(0, System.Array.IndexOf(blotchNames, name))),
                blotchNames);
            blotchTest.Tooltip = "Temporary test: turns off one part of the 3D water at a time to find what makes soft light and dark patches on calm sea seen from above. No detail patches: the fine ripples' slow strength variation. No copy mix: only one copy of the wave pattern. No medium tile: no 500 m waves. No 3D-wave tilt: the 3D waves still move the surface but do not tilt its shading. No coast distance: the calm-weather leftover waves are as strong everywhere as far offshore. No lee / fetch: the waves ignore shelter behind land and short fetch. Off for normal play.";
            g.Add(blotchTest);
            g.Add(new TextModel("Wind waves", WindWavesText, null, "Wave size from the surface wind setting, times the planet's own (before the sliders below)."));

            g.Add(Slider("Wave height ×", s.WaterWaveHeight, null, 0, 5, true, "Visible wave height, times the planet's own. Instant."));
            g.Add(Slider("Wave length ×", s.WaterWaveLength, null, 0.25f, 4, true, "Distance between wave crests, times the planet's own. Instant."));
            g.Add(Slider("Wave speed ×", s.WaterWaveSpeed, null, 0, 4, true, "How fast the waves move, times the planet's own. Instant."));


            g.Add(new TextButtonModel("Reset to planet's own", b => Safe(ResetAll), null, null));
            return g;
        }

        /// <summary>Every frame in flight: applies the saved values on a new planet and follows the wind setting.</summary>
        public static void Update()
        {
            try
            {
                if (!_removedReset)
                {
                    // Foam, reflection and per-tile (mesh) water settings were removed from the panel (user): back to the
                    // planet's own values for anyone who had changed them.
                    _removedReset = true;
                    var r = S;
                    r.WaterFoamReach.Reset();
                    r.WaterBlur.Reset();
                    r.WaterSmoothness.Reset();
                    r.WaterTexture.Reset();
                    r.WaterReflection.Reset();
                    r.WaterFoam.Reset();
                    r.WaterWaveScale.Reset();
                }

                var planet = Planet();
                if (planet == null || !planet.PlanetData.HasWater)
                {
                    return;
                }

                if (planet != _appliedPlanet)
                {
                    _appliedPlanet = planet;
                    ApplyInstant();
                    // Per-tile (mesh) values are not applied: Juno rebuilds only some tiles, and tiles built before and after a
                    // change mixed into glossy and dull blocks (user); their sliders were removed and the values reset.
                    _rebuildPending = HasVertexOverrides();
                }
                else if (S.WavesFollowWind.Value == 1 && !Mathf.Approximately(S.SurfaceWindSpeed.Value, _appliedWind))
                {
                    ApplyInstant();
                }
            }
            catch (Exception e)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Debug.LogError(Mod.LogPrefix + "Stock water update failed (shown once): " + e);
                }
            }
        }

        /// <summary>Applies the water sliders again on the next frame (after settings were reset or loaded).</summary>
        public static void Reapply()
        {
            _appliedPlanet = null;
        }

        /// <summary>Puts the planet's own water back (leaving the flight scene). The saved slider values stay.</summary>
        public static void Restore()
        {
            foreach (var pair in Originals)
            {
                pair.Value.WriteTo(pair.Key);
            }

            Originals.Clear();
            _appliedPlanet = null;
            _appliedWind = -1;
            _rebuildPending = false;
        }

        /// <summary>Current "Wave height scale" over the planet's own (at least 1): Juno's crests are that much higher than its
        /// material amplitude says, so the whitecap layer lifts itself that much more.</summary>
        public static float WaveScaleRatio
        {
            get
            {
                var config = DefaultConfig();
                if (config == null)
                {
                    return 1;
                }

                int own = Original(config).WaveAmplitudeScale;
                return own > 0 ? Mathf.Max(1, config.WaveAmplitudeScale / (float)own) : 1;
            }
        }

        /// <summary>Wave height, length and speed multipliers for a surface wind (m/s): about 1 at the default 3 m/s.</summary>
        public static void WindWaves(float wind, out float height, out float length, out float speed)
        {
            wind = Mathf.Max(0, wind);
            height = 0.2f + 2.8f * (1 - Mathf.Exp(-wind / 8));
            length = 0.6f + 1.4f * (1 - Mathf.Exp(-wind / 10));
            speed = Mathf.Sqrt(length); // Deep-water waves: crest speed grows with the square root of the length.
        }

        /// <param name="own">For overrides (stored -1 = planet's own): the planet's value shown until moved; null for multipliers.</param>
        private static SliderModel Slider(string label, WeatherSettings.StoredFloat setting, Func<Snapshot, float> own, float min, float max, bool instant, string tooltip)
        {
            var s = new SliderModel(
                label,
                () => setting.Value >= 0 || own == null ? setting.Value : (DefaultConfig() is PlanetWaterConfig c ? own(Original(c)) : 0),
                v => Safe(() =>
                {
                    setting.Value = Mathf.Round(v * 100) / 100;
                    if (instant)
                    {
                        ApplyInstant();
                    }
                    else
                    {
                        _rebuildPending = true;
                    }
                }),
                min, max, false);
            s.ValueFormatter = v => v.ToString("0.00");
            s.Tooltip = tooltip;
            return s;
        }

        private static void ResetAll()
        {
            S.ResetWater();
            Restore();
            UpdateShader();
            Refresh();
            _appliedPlanet = Planet();
            ApplyInstant(); // Waves may still follow the wind.
        }

        private static bool HasVertexOverrides()
        {
            var s = S;
            return s.WaterSmoothness.Value >= 0 || s.WaterTexture.Value >= 0 || s.WaterReflection.Value >= 0 || s.WaterFoam.Value >= 0 || s.WaterWaveScale.Value >= 0;
        }

        private static void Rebuild()
        {
            var s = S;
            foreach (var config in Configs())
            {
                var o = Original(config);
                config.Smoothness = s.WaterSmoothness.Value >= 0 ? s.WaterSmoothness.Value : o.Smoothness;
                config.TextureStrength = s.WaterTexture.Value >= 0 ? s.WaterTexture.Value : o.TextureStrength;
                config.ReflectionStrength = s.WaterReflection.Value >= 0 ? s.WaterReflection.Value : o.ReflectionStrength;
                config.FoamStrength = s.WaterFoam.Value >= 0 ? s.WaterFoam.Value : o.FoamStrength;
                config.WaveAmplitudeScale = s.WaterWaveScale.Value >= 0 ? s.WaterWaveScale.Value : o.WaveAmplitudeScale;
            }

            Refresh();
            _rebuildPending = false;
        }

        private static void ApplyInstant()
        {
            var s = S;
            float height = 1, length = 1, speed = 1;
            _appliedWind = s.SurfaceWindSpeed.Value;
            if (s.WavesFollowWind.Value == 1)
            {
                WindWaves(_appliedWind, out height, out length, out speed);
            }

            foreach (var config in Configs())
            {
                var o = Original(config);
                config.WaveAmplitude = o.WaveAmplitude * height * s.WaterWaveHeight.Value;
                config.WaveLength = o.WaveLength * length * s.WaterWaveLength.Value;
                config.WaveSpeed = o.WaveSpeed * speed * s.WaterWaveSpeed.Value;
                config.FoamDepth = Mathf.Max(0.001f, o.FoamDepth * s.WaterFoamReach.Value);
                config.ReflectionDistortion = s.WaterBlur.Value >= 0 ? s.WaterBlur.Value : o.ReflectionDistortion;
            }

            UpdateShader();
        }

        /// <summary>Re-sends the shader values (waves, foam reach, reflection blur) to the water material.</summary>
        private static void UpdateShader()
        {
            var modifier = Planet()?.TerrainGenerator?.WaterMaterialModifier;
            if (modifier != null)
            {
                HarmonyLib.AccessTools.Method(modifier.GetType(), "UpdateShaderData")?.Invoke(modifier, null); // private in Juno
            }
        }

        /// <summary>Rebuilds all water and terrain tiles so per-vertex values show. May stutter briefly.</summary>
        private static void Refresh()
        {
            Game.Instance?.FlightScene?.ViewManager?.GameView?.Planet?.QuadSphere?.RefreshAllQuads();
        }

        private static string WindWavesText()
        {
            if (S.WavesFollowWind.Value != 1)
            {
                return "Off";
            }

            WindWaves(S.SurfaceWindSpeed.Value, out var h, out var l, out var v);
            return string.Format("h ×{0:0.0} · l ×{1:0.0} · v ×{2:0.0}", h, l, v);   // short: longer text overlapped the next rows (user)
        }

        private static PlanetWaterConfig DefaultConfig()
        {
            var planet = Planet();
            return planet != null && planet.PlanetData.HasWater ? planet.PlanetData.TerrainData?.WaterConfigDefault : null;
        }

        private static IPlanetNode Planet() => Game.Instance?.FlightScene?.CraftNode?.Parent as IPlanetNode;

        /// <summary>The planet's default water settings plus any biome with its own water settings.</summary>
        private static IEnumerable<PlanetWaterConfig> Configs()
        {
            var terrain = Planet()?.PlanetData?.TerrainData;
            if (terrain == null || !Planet().PlanetData.HasWater)
            {
                yield break;
            }

            if (terrain.WaterConfigDefault != null)
            {
                yield return terrain.WaterConfigDefault;
            }

            if (terrain.Biomes == null)
            {
                yield break;
            }

            foreach (var biome in terrain.Biomes)
            {
                var config = biome?.WaterConfig;
                if (config != null && !config.UseDefaultConfig)
                {
                    yield return config;
                }
            }
        }

        /// <summary>The config's values before any change, captured on first use.</summary>
        private static Snapshot Original(PlanetWaterConfig config)
        {
            if (!Originals.TryGetValue(config, out var snapshot))
            {
                snapshot = new Snapshot(config);
                Originals[config] = snapshot;
            }

            return snapshot;
        }

        private static void Safe(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Stock water sliders failed: " + e);
            }
        }

        /// <summary>The water values this class can change.</summary>
        private sealed class Snapshot
        {
            public readonly float WaveAmplitude, WaveLength, WaveSpeed, FoamDepth, ReflectionDistortion, Smoothness;
            public readonly int TextureStrength, ReflectionStrength, FoamStrength, WaveAmplitudeScale;

            public Snapshot(PlanetWaterConfig c)
            {
                WaveAmplitude = c.WaveAmplitude;
                WaveLength = c.WaveLength;
                WaveSpeed = c.WaveSpeed;
                FoamDepth = c.FoamDepth;
                ReflectionDistortion = c.ReflectionDistortion;
                Smoothness = c.Smoothness;
                TextureStrength = c.TextureStrength;
                ReflectionStrength = c.ReflectionStrength;
                FoamStrength = c.FoamStrength;
                WaveAmplitudeScale = c.WaveAmplitudeScale;
            }

            public void WriteTo(PlanetWaterConfig c)
            {
                c.WaveAmplitude = WaveAmplitude;
                c.WaveLength = WaveLength;
                c.WaveSpeed = WaveSpeed;
                c.FoamDepth = FoamDepth;
                c.ReflectionDistortion = ReflectionDistortion;
                c.Smoothness = Smoothness;
                c.TextureStrength = TextureStrength;
                c.ReflectionStrength = ReflectionStrength;
                c.FoamStrength = FoamStrength;
                c.WaveAmplitudeScale = WaveAmplitudeScale;
            }
        }
    }
}
