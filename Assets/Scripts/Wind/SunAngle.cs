namespace Weather
{
    using System;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Sun direction for thermals, in the planet's surface frame (turns with the ground), from the star's position
    /// (<c>INode.SolarPosition</c>). Worked out once per game time per planet; the ground heats with a lag, so the values are
    /// for <see cref="Lag"/> ago (peak early afternoon), plus the hour before that for the slowly growing thermal top.
    /// </summary>
    public static class SunAngle
    {
        /// <summary>Lagged sun directions: [0] = now − lag, then 15, 30, 45, 60 min earlier (for the 1 h mean).</summary>
        public const int Samples = 5;
        private const double SampleStep = 900;     // s between the lagged samples
        private const double MaxLag = 3 * 3600;    // cap for very slowly turning planets

        private static readonly Vector3d[] Directions = new Vector3d[Samples];
        private static IPlanetNode _planet;
        private static double _time = double.NaN;
        private static bool _valid;

        /// <summary>Ground-heating lag on a planet: a sixteenth of its day (1.5 h on a 24 h day), at most 3 h.</summary>
        public static double Lag(IPlanetNode planet)
        {
            double spin = Math.Abs(planet.PlanetData.AngularVelocity);
            return spin < 1e-9 ? 0 : Math.Min(MaxLag, 2 * Math.PI / spin / 16);
        }

        /// <summary>
        /// Unit sun directions in the surface frame (see <see cref="Samples"/>); false without a sun (the star itself, or no
        /// solar position). The array is shared: read it before the next call.
        /// </summary>
        public static bool TryGet(IPlanetNode planet, double time, out Vector3d[] directions)
        {
            directions = Directions;
            if (ReferenceEquals(planet, _planet) && time == _time)
            {
                return _valid;
            }

            _planet = planet;
            _time = time;
            _valid = false;
            Vector3d toSun = -planet.SolarPosition;
            if (toSun.sqrMagnitude < 1)
            {
                return false; // the planet is the sun
            }

            toSun = toSun.normalized;
            double lag = Lag(planet);
            for (int i = 0; i < Samples; i++)
            {
                Directions[i] = planet.PlanetVectorToSurfaceVectorAtTime(toSun, time - lag - i * SampleStep).normalized;
            }

            _valid = true;
            return true;
        }

        /// <summary>Sun elevation smoothstep for one ground point: 0 below 6°, 1 above 44° (sin 0.1 .. 0.7).</summary>
        public static double Heating(double sinElevation) => SmoothStep(0.10, 0.70, sinElevation);

        /// <summary>Forgets the cache (leaving flight).</summary>
        public static void Clear()
        {
            _planet = null;
            _time = double.NaN;
        }

        public static double SmoothStep(double a, double b, double x)
        {
            double t = (x - a) / (b - a);
            t = t < 0 ? 0 : (t > 1 ? 1 : t);
            return t * t * (3 - 2 * t);
        }
    }
}
