namespace Weather
{
    using System;
    using UnityEngine;

    /// <summary>
    /// Small, fast random air motion felt per part (wing, fin, body, parachute), so different parts of a craft get
    /// slightly different air and the craft rolls, pitches and bumps through Juno's own aerodynamics.
    /// A smooth noise field (like flight simulators' Dryden model) that drifts with the wind and slowly changes.
    /// Strength comes from <see cref="WindSample.TurbulenceSigma"/>.
    /// </summary>
    public static class Turbulence
    {
        public static readonly string[] LevelNames = { "Off", "Light", "Moderate", "Severe" };

        private const double SmallGust = 60;    // Gust size near the ground, metres.
        private const double LargeGust = 300;   // Gust size high up, metres.
        private const double TinyGust = 15;     // Small up/down patches, about a glider's half-span: makes wingtips and nose/tail differ.
        private const double NoiseStd = 0.30;   // Standard deviation of Noise.Fractal3 with 2 octaves (measured offline).

        /// <summary>
        /// Strength multiplier for a stepless setting 0–3, passing through Off 0, Light 0.5, Moderate 1, Severe 2
        /// at levels 0, 1, 2, 3 and straight in between.
        /// </summary>
        public static double Factor(double level)
        {
            if (level <= 0)
            {
                return 0;
            }

            return level <= 2 ? 0.5 * level : 1 + (Math.Min(level, 3) - 2);
        }

        /// <summary>Level 0–3 of a strength from <see cref="Factor"/> (its inverse).</summary>
        public static double LevelOf(double factor) => factor <= 0 ? 0 : factor <= 1 ? 2 * factor : Math.Min(3, factor + 1);

        /// <summary>
        /// Gust multiplier for a low-turbulence strength from <see cref="Factor"/>: 0 at Off, 1 at Light (the WMO gust factors),
        /// 1.41 at Moderate, 2 at Severe (square root: gust factor ~ 1 + k × turbulence intensity, kept within real ranges).
        /// </summary>
        public static double GustScale(double factor) => Math.Sqrt(Math.Max(0, factor) / 0.5);

        /// <summary>Name of the nearest level ("Off" only at exactly 0), e.g. 1.4 → "Light", 1.6 → "Moderate".</summary>
        public static string LevelName(double level) => level <= 0.001 ? LevelNames[0] : LevelNames[Mathf.Clamp((int)Math.Round(level, MidpointRounding.AwayFromZero), 1, LevelNames.Length - 1)];

        /// <summary>
        /// Random air motion (surface coordinates, m/s) at <paramref name="surfacePosition"/>.
        /// <paramref name="drift"/> is how far the air has moved with the wind (m); <paramref name="phase"/> slowly changes the pattern.
        /// </summary>
        public static Vector3d At(Vector3d surfacePosition, Vector3d up, Vector3d drift, double phase, double sigma, double lowWeight, int seed)
        {
            if (sigma <= 0)
            {
                return Vector3d.zero;
            }

            Vector3d p = surfacePosition - drift;

            // Horizontal: the main field (60 m near the ground, 300 m high up), up component removed.
            Vector3d main = Field(p / SmallGust, phase, seed) * lowWeight + Field(p / LargeGust, phase * 0.5, seed + 50) * (1 - lowWeight);
            Vector3d horizontal = (main - up * Vector3d.Dot(main, up)) * (sigma / NoiseStd);

            // Vertical: half from the main field, half from small patches (TinyGust) that differ between wingtips and
            // between nose and tail, so craft pitch and roll. Real air a few hundred metres up moves vertically almost as much as sideways.
            double verticalShare = 0.75 + 0.1 * (1 - lowWeight);
            double mainUp = Noise.Fractal3(p.x / SmallGust + phase * 0.23, p.y / SmallGust, p.z / SmallGust - phase * 0.41, seed + 4, 2) * lowWeight
                + Noise.Fractal3(p.x / LargeGust - phase * 0.17, p.y / LargeGust, p.z / LargeGust + phase * 0.3, seed + 54, 2) * (1 - lowWeight);
            double tinyUp = Noise.Fractal3(p.x / TinyGust + phase * 0.6, p.y / TinyGust - phase * 0.35, p.z / TinyGust, seed + 5, 2);
            double vertical = (mainUp + tinyUp) * Math.Sqrt(0.5) * (sigma * verticalShare / NoiseStd);
            return horizontal + up * vertical;
        }

        private static Vector3d Field(Vector3d q, double e, int seed)
        {
            return new Vector3d(
                Noise.Fractal3(q.x + e * 0.37, q.y + e * 0.21, q.z + e * 0.53, seed + 1, 2),
                Noise.Fractal3(q.x - e * 0.29, q.y + e * 0.43, q.z + e * 0.17, seed + 2, 2),
                Noise.Fractal3(q.x + e * 0.11, q.y - e * 0.39, q.z + e * 0.31, seed + 3, 2));
        }
    }
}
