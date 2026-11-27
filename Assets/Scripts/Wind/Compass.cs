namespace Weather
{
    using System;

    /// <summary>16-point compass names for "from" directions in degrees (0 = north, 90 = east).</summary>
    public static class Compass
    {
        private static readonly string[] Names =
        {
            "N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW",
        };

        public static string Name(double degrees) => Names[(int)Math.Round(((degrees % 360) + 360) % 360 / 22.5) % 16];
    }
}
