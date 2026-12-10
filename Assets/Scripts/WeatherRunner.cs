namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using Assets.Scripts;
    using ModApi.Common;
    using ModApi.Flight.Sim;
    using UnityEngine;
    using Debug = UnityEngine.Debug;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// Per-frame driver in flight. Test build: times terrain-height lookups once per planet
    /// and logs the player's <see cref="CraftWind"/> every few seconds.
    /// </summary>
    public class WeatherRunner : MonoBehaviour
    {
        private const float WindLogInterval = 10f; // Real seconds between wind log lines.
        private const int TimedCalls = 200;

        private readonly HashSet<string> _timedPlanets = new HashSet<string>();
        private float _nextWindLog;
        private bool _errorLogged;
        private bool _wasInFlight;
        private float _dialCheckAt; // real time of the one late wind-indicator check after leaving flight; 0 = none

        private static void Safe(Action cleanup)
        {
            try
            {
                cleanup();
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Cleanup after flight failed: " + e);
            }
        }

        /// <summary>Keeps the player craft's hill-lift smoothing running every physics step.</summary>
        private void FixedUpdate()
        {
            if (!Game.InFlightScene)
            {
                return;
            }

            try
            {
                var craft = Game.Instance.FlightScene?.CraftNode;
                if (craft != null)
                {
                    CraftWind.Get(craft);
                }
            }
            catch (Exception e)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Debug.LogError(Mod.LogPrefix + "Error in physics update (shown once): " + e);
                }
            }
        }

        private void Update()
        {
            WindPanel.TryRegister();
            if (!Game.InFlightScene)
            {
                if (_dialCheckAt > 0 && Time.unscaledTime >= _dialCheckAt)
                {
                    _dialCheckAt = 0; // one late check, 2 s after leaving: the indicator must not outlive the flight scene
                    Safe(WindDial.Clear);
                }

                if (_wasInFlight)
                {
                    _wasInFlight = false;
                    _dialCheckAt = Time.unscaledTime + 2;
                    Safe(WindDial.Clear);
                    Safe(Vario.Clear);
                    // Each step on its own: one failing must not leave the others (e.g. on-screen UI) behind.
                    Safe(CraftWind.Clear);
                    Safe(StockWater.Restore);
                    Safe(CoastMap.Clear);
                    Safe(WhitecapLayer.ReleasePatterns);
                    Safe(LandMask.Clear);
                    Safe(JunoRipples.Restore);
                    Safe(LiveWaves.Release);
                    Safe(NearTileTest.Clear);
                    Safe(LiveWaveDebug.Clear);
                    Safe(NearWaves.Clear);
                    Safe(CloudShadowLink.Clear);
                    Safe(WindPanel.Forget);
                    Safe(PanelOrder.Forget);
                }

                return;
            }

            _wasInFlight = true;
            PanelOrder.Update();
            WindPanel.Update();
            WindDial.Update();
            Vario.Tick();
            NearTileTest.Update();
            LiveWaveDebug.Update();
            NearWaves.Update();
            CloudShadowLink.Update();
            if (WeatherSettings.Instance.SeaOn)
            {
                StockWater.Update();
            }

            try
            {
                var craft = Game.Instance.FlightScene?.CraftNode;
                var planet = craft?.Parent as IPlanetNode;
                if (planet == null)
                {
                    return;
                }

                if (_timedPlanets.Add(planet.PlanetData.Name))
                {
                    TimeTerrainHeight(planet, craft.Position);
                }

                if (Time.unscaledTime >= _nextWindLog)
                {
                    _nextWindLog = Time.unscaledTime + WindLogInterval;
                    CraftWind.Cleanup();
                    LogWind(planet, craft);
                }
            }
            catch (Exception e)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    Debug.LogError(Mod.LogPrefix + "Error in flight update (shown once): " + e);
                }
            }
        }

        /// <summary>Measures TerrainGenerator.GetHeight near the craft and anywhere on the planet; logs average and worst time.</summary>
        private static void TimeTerrainHeight(IPlanetNode planet, Vector3d craftPosition)
        {
            var terrain = planet.TerrainGenerator;
            if (terrain == null || !planet.PlanetData.HasTerrainPhysics)
            {
                Debug.Log(Mod.LogPrefix + "Terrain timing: " + planet.PlanetData.Name + " has no terrain; skipped.");
                return;
            }

            Vector3d here = planet.PlanetVectorToSurfaceVector(craftPosition).normalized;
            var random = new System.Random(12345);
            double sink = 0;

            // Warm-up, so first-call setup cost is not counted.
            for (int i = 0; i < 20; i++)
            {
                sink += terrain.GetHeight(here);
            }

            // Near the craft: points within about 5 km, like the slope-lift sampling will use.
            double nearSpread = 5000 / planet.PlanetData.Radius;
            Measure(TimedCalls, () => (here + RandomVector(random) * nearSpread).normalized, terrain, ref sink, out double nearAvg, out double nearMax);

            // Anywhere on the planet.
            Measure(TimedCalls, () => RandomVector(random).normalized, terrain, ref sink, out double farAvg, out double farMax);

            Debug.Log(string.Format(
                "{0}Terrain timing on {1}: near craft avg {2:F1} µs, worst {3:F1} µs; anywhere avg {4:F1} µs, worst {5:F1} µs ({6} calls each, check {7:F0}).",
                Mod.LogPrefix, planet.PlanetData.Name, nearAvg, nearMax, farAvg, farMax, TimedCalls, sink % 1000));
        }

        private static void Measure(int count, Func<Vector3d> nextDirection, ModApi.Planet.ITerrainGenerator terrain, ref double sink, out double avgMicros, out double maxMicros)
        {
            var directions = new Vector3d[count];
            for (int i = 0; i < count; i++)
            {
                directions[i] = nextDirection();
            }

            double tickMicros = 1e6 / Stopwatch.Frequency;
            long total = 0, worst = 0;
            var watch = new Stopwatch();
            for (int i = 0; i < count; i++)
            {
                watch.Restart();
                sink += terrain.GetHeight(directions[i]);
                watch.Stop();
                total += watch.ElapsedTicks;
                worst = Math.Max(worst, watch.ElapsedTicks);
            }

            avgMicros = total * tickMicros / count;
            maxMicros = worst * tickMicros;
        }

        private static Vector3d RandomVector(System.Random random)
        {
            Vector3d v;
            do
            {
                v = new Vector3d(random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1);
            }
            while (v.sqrMagnitude > 1 || v.sqrMagnitude < 1e-6);

            return v;
        }

        private static void LogWind(IPlanetNode planet, ModApi.Craft.ICraftNode craft)
        {
            double agl = Math.Max(0, craft.AltitudeAgl);
            var wind = CraftWind.Get(craft);
            Debug.Log(string.Format(
                "{0}Wind at craft on {1}, {2:F1} km up, {3:F1} km above ground{4}: {5:F1} m/s from {6:F0}°, vertical {7:+0.0;-0.0} m/s (hills {8:+0.0;-0.0}).",
                Mod.LogPrefix, planet.PlanetData.Name, craft.Altitude / 1000, agl / 1000, craft.InContactWithPlanet ? ", landed" : string.Empty,
                wind.HorizontalSpeed, wind.FromDegrees, wind.Vertical, wind.TerrainLift) + " Local weather: " + CraftWind.LocalFactors(craft) + ". Whitecaps: " + WhitecapLayer.Status + ".");
        }
    }
}
