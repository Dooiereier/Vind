namespace Weather
{
    using UnityEngine;

    /// <summary>The player's speed unit (setting "Speed unit"): 0 m/s, 1 knots (kts), 2 kmh, 3 mph. All internal speeds stay m/s.</summary>
    public static class SpeedUnits
    {
        public static readonly string[] Names = { "m/s", "kts", "kmh", "mph" };
        private static readonly string[] BoxNames = { "M/S", "KTS", "KMH", "MPH" };
        private static readonly double[] PerMetrePerSecond = { 1, 1.943844, 3.6, 2.236936 };

        public static int Current => Mathf.Clamp(WeatherSettings.Instance.SpeedUnit.Value, 0, 3);

        /// <summary>Converts m/s to the chosen unit.</summary>
        public static double Convert(double metresPerSecond) => metresPerSecond * PerMetrePerSecond[Current];

        /// <summary>"12.3 kts" style text, for the Wind panel and settings.</summary>
        public static string Format(double metresPerSecond, string number = "F1") => Convert(metresPerSecond).ToString(number) + " " + Names[Current];

        /// <summary>Signed "+1.2 kts" style text (rising/sinking air).</summary>
        public static string FormatSigned(double metresPerSecond) => Convert(metresPerSecond).ToString("+0.0;-0.0;0.0") + " " + Names[Current];

        /// <summary>Unit label in the style of the speed box under the navball.</summary>
        public static string BoxName => BoxNames[Current];
    }
}
