namespace Weather
{
    using System;
    using UnityEngine;

    /// <summary>
    /// "Quick weather" on the Wind panel: named sets of the two wind speeds and two turbulence levels. The direction stays.
    /// All values fit the normal slider limits (no Strong wind needed).
    /// </summary>
    public static class QuickWeather
    {
        public const string Custom = "Custom";

        /// <summary>Dropdown entries; Custom is shown when the sliders match no preset (choosing it changes nothing).</summary>
        public static readonly string[] Names = { "Calm", "Normal", "Breezy", "Stormy", Custom };

        // Per preset: surface wind m/s, high-altitude wind m/s (multiple of 5), low and high turbulence (0–3). Normal = defaults.
        private static readonly float[,] Values =
        {
            { 1, 15, 0.3f, 0.5f },
            { 3, 30, 1, 1 },
            { 7, 40, 1.5f, 1 },
            { 15, 60, 2.5f, 1.8f },
        };

        /// <summary>Name of the preset the settings match, or <see cref="Custom"/>.</summary>
        public static string Current()
        {
            var s = WeatherSettings.Instance;
            for (int i = 0; i < Values.GetLength(0); i++)
            {
                if (Mathf.Abs(s.SurfaceWindSpeed.Value - Values[i, 0]) < 0.05f && s.HighAltitudeWindSpeed.Value == (int)Values[i, 1]
                    && Mathf.Abs(s.LowTurbulence.Value - Values[i, 2]) < 0.005f && Mathf.Abs(s.HighTurbulence.Value - Values[i, 3]) < 0.005f)
                {
                    return Names[i];
                }
            }

            return Custom;
        }

        /// <summary>Sets the named preset; false for Custom or an unknown name.</summary>
        public static bool Apply(string name)
        {
            int i = Array.IndexOf(Names, name);
            if (i < 0 || i >= Values.GetLength(0))
            {
                return false;
            }

            var s = WeatherSettings.Instance;
            s.SetAndSave(s.SurfaceWindSpeed, Values[i, 0]);
            s.SetAndSave(s.HighAltitudeWindSpeed, (int)Values[i, 1]);
            s.SetAndSave(s.LowTurbulence, Values[i, 2]);
            s.SetAndSave(s.HighTurbulence, Values[i, 3]);
            return true;
        }
    }
}
