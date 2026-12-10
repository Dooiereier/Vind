namespace Weather
{
    using System;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Local weather from a linked mod (Volken's regional weather, see <see cref="WeatherApi.RegisterWeatherSource"/>) turned
    /// into gust nudges, storm squalls and a low-level turbulence level (Weather owns the air, Volken the sky); the mean wind
    /// stays as set. In the player's preserved preset area, and without a link, the turbulence slider applies unchanged.
    /// </summary>
    public static class LocalWeather
    {
        // Per look (order of WeatherApi's slots): gust factor, storm squalls (m/s spread on top of the gusts) and the
        // low-level turbulence level (0 Off .. 3 Severe, the slider's own range) used outside the preset area.
        // Real gust factors depend on the ground and the wind, not the cloud: weather only nudges them (calm clear or hazy
        // air a bit smoother); storms add squalls of about 5–10 m/s peak regardless of the mean wind.
        private static readonly string[] Names = { "Clear", "Fair", "Broken", "Overcast", "Hazy", "Stormy" };
        private static readonly double[] GustFactors = { 0.8, 0.9, 1.0, 1.0, 0.8, 1.0 };
        private static readonly double[] SquallSpread = { 0, 0, 0, 0, 0, 2.5 };
        private static readonly double[] TurbulenceLevels = { 0.7, 1.0, 1.5, 1.3, 0.5, 3.0 };
        // Thermal strength per look (Drafts/thermals-plan.md §1, C): overcast shades the ground, storms have none.
        private static readonly double[] ThermalFactors = { 0.8, 1.0, 0.7, 0.1, 0.5, 0.0 };

        private static readonly float[] Slots = new float[WeatherApi.SlotCount];
        private static Func<IPlanetNode, Vector3d, double, float[], bool> _source;
        private static string _sourceName;
        private static bool _busy;
        private static string _lastError;

        /// <summary>True while a weather source is registered.</summary>
        public static bool Linked => _source != null;

        /// <summary>True when a source is registered and "Link with Volken" is on in the Advanced Settings window.</summary>
        public static bool Active => _source != null && LinkOn;

        /// <summary>"Link with Volken" setting (Advanced Settings window); off = both directions of the link unused.</summary>
        internal static bool LinkOn => WeatherSettings.Instance.LinkVolken.Value == 1 && WeatherSettings.Instance.WindOn;

        /// <summary>Factors at a place and time; calls the source each time (callers cache).</summary>
        public static Factors At(IPlanetNode planet, Vector3d planetPosition, double time)
        {
            var source = _source;
            if (source == null || planet == null || _busy || !LinkOn)
            {
                return Factors.None; // _busy: the source asked us for wind while we asked it for weather.
            }

            _busy = true;
            try
            {
                Array.Clear(Slots, 0, Slots.Length);
                Slots[WeatherApi.PresetFactor] = 1;
                if (!source(planet, planetPosition, time, Slots))
                {
                    return Factors.None;
                }

                double total = 0, gusts = 0, squall = 0, level = 0, thermal = 0, best = 0;
                int dominant = -1;
                for (int i = 0; i < Names.Length; i++)
                {
                    double w = Math.Max(0, Slots[i]);
                    if (float.IsNaN(Slots[i]) || w <= 0)
                    {
                        continue;
                    }

                    total += w;
                    gusts += w * GustFactors[i];
                    squall += w * SquallSpread[i];
                    level += w * TurbulenceLevels[i];
                    thermal += w * ThermalFactors[i];
                    if (w > best)
                    {
                        best = w;
                        dominant = i;
                    }
                }

                if (total <= 0)
                {
                    return Factors.None;
                }

                float preset = Slots[WeatherApi.PresetFactor], area = Slots[WeatherApi.PresetArea];
                double presetFactor = float.IsNaN(preset) || preset <= 0 ? 1 : preset;
                return new Factors
                {
                    Gusts = gusts / total,
                    Squall = squall / total,
                    Turbulence = Weather.Turbulence.Factor(Math.Min(3, level / total * presetFactor)), // within Off..Severe
                    PresetArea = float.IsNaN(area) ? 0 : Mathf.Clamp01(area),
                    Thermal = thermal / total,
                    Look = Names[dominant],
                };
            }
            catch (Exception e)
            {
                LogOnce("weather source '" + _sourceName + "' failed, link dropped: " + e.Message);
                _source = null;
                return Factors.None;
            }
            finally
            {
                _busy = false;
            }
        }

        internal static void Register(Func<IPlanetNode, Vector3d, double, float[], bool> source, string name)
        {
            _source = source;
            _sourceName = string.IsNullOrEmpty(name) ? "unnamed" : name;
            Debug.Log(Mod.LogPrefix + (source == null ? "Local weather link removed." : "Linked to local weather from " + _sourceName + " (API v" + WeatherApi.Version + ")."));
        }

        internal static void LogOnce(string message)
        {
            if (message != _lastError)
            {
                _lastError = message;
                Debug.LogWarning(Mod.LogPrefix + "Link: " + message);
            }
        }

        /// <summary>Local weather effects; <see cref="None"/> = settings unchanged (no link, no data here, or preset area).</summary>
        public struct Factors
        {
            /// <summary>Multiplier on the gusts (0.8–1).</summary>
            public double Gusts;

            /// <summary>Storm squalls: extra gust spread in m/s (peaks about 3×).</summary>
            public double Squall;

            /// <summary>Regional low-level turbulence strength (<see cref="Weather.Turbulence.Factor"/> of a level 0–3).</summary>
            public double Turbulence;

            /// <summary>Share (0–1) of the player's preserved preset here; there the turbulence slider applies.</summary>
            public double PresetArea;

            /// <summary>Thermal strength from the clouds (0 stormy .. 1 fair; 1 without a link).</summary>
            public double Thermal;

            public string Look;

            public static Factors None => new Factors { Gusts = 1, Squall = 0, Turbulence = 0, PresetArea = 1, Thermal = 1, Look = null };

            /// <summary>Low-level turbulence strength: the slider in the preset area, the regional level outside, blended at the edge.</summary>
            public double LowTurbulence(double sliderFactor) => PresetArea * sliderFactor + (1 - PresetArea) * Turbulence;

            /// <summary>Panel text, e.g. "Stormy: gusts ×1.00, squalls 2.5 m/s, turbulence Severe".</summary>
            public override string ToString() => Look == null
                ? (!Linked ? "Not linked (no cloud mod)" : (LinkOn ? "No regional weather here" : "Link switched off"))
                : PresetArea > 0.99 ? Look + ": your preset (sliders apply)"
                : Look + ": gusts ×" + Gusts.ToString("F2") + (Squall > 0.05 ? ", squalls " + Squall.ToString("F1") + " m/s" : "")
                    + ", turbulence " + Weather.Turbulence.LevelName(Weather.Turbulence.LevelOf(Turbulence)) + (PresetArea > 0.01 ? " (edge of your preset)" : "");
        }
    }
}
