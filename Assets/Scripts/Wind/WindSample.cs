namespace Weather
{
    using UnityEngine;

    /// <summary>Wind at one place and time. Velocity is the air's motion relative to the ground, in m/s.</summary>
    public struct WindSample
    {
        /// <summary>Air velocity in the planet frame (same axes as <c>INode.Position</c>), m/s.</summary>
        public Vector3d Velocity;

        /// <summary>Horizontal wind speed, m/s.</summary>
        public double HorizontalSpeed;

        /// <summary>Compass direction the wind comes FROM, degrees (0 = north, 90 = east, 270 = west).</summary>
        public double FromDegrees;

        /// <summary>Vertical air motion, m/s; positive = rising air (lift), negative = sinking.</summary>
        public double Vertical;

        /// <summary>The part of <see cref="Vertical"/> caused by hills: + on the windward slope, − in the lee. m/s.</summary>
        public double TerrainLift;

        /// <summary>The part of <see cref="Vertical"/> from thermals (rising columns over sunny land, gentle sink between), m/s; 0 with Thermals Off.</summary>
        public double Thermal;

        /// <summary>Ground slope along the wind used for <see cref="TerrainLift"/> (0.1 = 10 % uphill downwind; negative = downhill).</summary>
        public double Slope;

        /// <summary>Turbulence strength here, m/s (one standard deviation of the random air motion); 0 = smooth air.</summary>
        public double TurbulenceSigma;

        /// <summary>How much of <see cref="TurbulenceSigma"/> is low-level (1 near the ground, 0 above ~1.3 km); sets gust size.</summary>
        public double TurbulenceLowWeight;

        public static WindSample Calm => new WindSample { Velocity = Vector3d.zero };
    }
}
