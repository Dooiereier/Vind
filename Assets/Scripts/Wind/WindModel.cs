namespace Weather
{
    using System;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// The shared wind function. Pure math: no state, same answer for the same place and time,
    /// so every craft (and later Volken's clouds) sees the same wind.
    /// </summary>
    public static class WindModel
    {
        // All tuning lives here. Speeds in m/s, heights in m, times in game seconds.
        private const double PrevailingSpeed = 4.0;       // Latitude-band winds (trade winds / westerlies); sets low-level DIRECTION only.
        private const double WeatherSpeed = 6.0;          // Large drifting weather systems; sets low-level DIRECTION only.
        private const double SpeedVariation = 0.5;        // Low-level speed varies by place/weather as setting × (1 ± this × noise); about ±20 %.
        private const double LightWindIncrease = 2.5;     // Wind at 1 km ÷ wind at the surface in light wind (≤ 3 m/s).
        private const double StrongWindIncrease = 1.3;    // Same ratio in strong wind (≥ 20 m/s): well-mixed air, little increase.
        private const double WeatherScale = 2.5;          // Weather-system cells per planet radius (bigger = smaller cells).
        private const double WeatherDriftTime = 6 * 3600; // Time for the weather pattern to drift one cell.
        private const double JetPeakMax = 10000;          // Jet peak height cap; lower on planets with a thin atmosphere.
        private const double JetLatitude = 40;            // Jet core latitude, degrees (both hemispheres).
        private const double JetMeander = 12;             // How far the jet core wanders north/south, degrees.
        private const double JetBandWidth = 15;           // Half-width of the jet band, degrees of latitude.
        private const double JetBackground = 0.2;         // Westerly wind aloft outside the jet band, as a fraction of the core speed.
        private const double TropicalEasterly = 0.3;      // Easterly wind aloft over the equator, as a fraction of the core speed.
        private const double UpperWeather = 0.2;          // Slow troughs/ridges aloft, as a fraction of the core speed; keeps upper air from ever being dead calm.
        private const double JetMeanderScale = 1.5;       // Meander waves around the planet (bigger = more, shorter waves).
        private const double SurfaceLayerTop = 10;        // m: the surface wind setting is the wind at this height
        private const double SurfaceRoughness = 0.05;     // m: roughness length of the log profile below it
        private const double GroundLayer = 1000;          // Height above ground where the low-level wind stops increasing.
        private const double GustSize = 400;              // Size of a gust in metres.
        private const double GustTime = 5;                // Rough length of one gust in seconds.
        private const double GustIntensitySea = 0.08;     // Gust spread / mean wind near the surface over water (3 s gust factor ≈ 1.25, WMO at-sea).
        private const double GustIntensityLand = 0.17;    // Same over land (gust factor ≈ 1.5–1.65, WMO off-land / in-land).
        private const double GustFloor = 0.3;             // m/s of spread even in light wind (eddies, thermals): light wind is relatively gustier (gone at 0 wind setting).
        private const double GustNoiseStd = 0.30;         // Standard deviation of Noise.Fractal3 with 2 octaves.
        private const double SlopeSpacing = 750;          // Distance between ground samples for the slope, high above ground.
        private const double MinSlopeSpacing = 150;       // Same, close to the ground (spacing = height above ground, within these limits).
        private const double MaxSlope = 1.0;              // Steeper ground counts as this (100 % = 45°): lift at most the wind speed.
        private const double LiftFadeHeight = 1500;       // Hill lift falls to about a third at this height above ground.
        private const double LeeSinkFactor = 1.3;         // Sinking air in the lee is a bit stronger than the lift.
        private const double MaxSink = 10;                // Cap on lee sink, m/s. Lift is only limited by MaxSlope × wind speed.
        private const double TurbLayerBottom = 700;       // Low → high turbulence layer blend, metres above ground ...
        private const double TurbLayerTop = 1300;         // ... (so "low" is below about 1 km).
        private const double TurbLowBase = 0.3;           // Low-layer turbulence at Moderate in calm air, m/s.
        private const double TurbLowPerWind = 0.12;       // Extra low-layer turbulence per m/s of wind (Moderate).
        private const double TurbWaterFactor = 0.6;       // Water is smoother than land.
        private const double TurbLeeBoost = 1.5;          // Behind ridges (downhill along the wind) up to 1 + this times stronger.
        private const double TurbHighBase = 0.4;          // High-layer turbulence at Moderate in smooth air aloft, m/s.
        private const double TurbShear = 2.0;             // Extra high-layer turbulence in the wind-shear bands, m/s per 30 m/s of jet (Moderate).

        /// <summary>
        /// Wind at <paramref name="planetPosition"/> (planet frame, as <c>INode.Position</c>) at game time <paramref name="time"/>.
        /// <paramref name="heightAboveGround"/> is the height above terrain or water in metres. Two layers blend with height:
        /// low-level weather averaging <paramref name="surfaceAverage"/> m/s at the surface, and a jet stream with core speed
        /// <paramref name="jetCore"/> m/s. <paramref name="fixedFromDegrees"/> ≥ 0 makes all wind come from that compass
        /// direction (speeds unchanged); negative keeps the natural directions. <paramref name="turbLow"/> / <paramref name="turbHigh"/>
        /// scale turbulence below / above about 1 km (see <see cref="Turbulence.Factor"/>). <paramref name="gustScale"/> scales the 400 m
        /// gusts (0 = steady wind for whole cloud layers); <paramref name="squall"/> adds storm gust spread in m/s. Returns calm without an atmosphere.
        /// </summary>
        public static WindSample WindAt(IPlanetNode planet, Vector3d planetPosition, double time, double heightAboveGround, double surfaceAverage, double jetCore, double fixedFromDegrees = -1, double turbLow = 0, double turbHigh = 0, double gustScale = 1, double squall = 0)
        {
            var data = planet?.PlanetData;
            var atmosphere = data?.AtmosphereData;
            if (atmosphere == null || !atmosphere.HasPhysicsAtmosphere || atmosphere.Height <= 0)
            {
                return WindSample.Calm;
            }

            double radius = planetPosition.magnitude;
            double altitude = radius - data.Radius;
            double top = atmosphere.Height;
            if (radius <= 0 || altitude >= top)
            {
                return WindSample.Calm;
            }

            // Work in surface coordinates (they turn with the planet). The pole axis is Y; north is -Y (checked against Juno's compass in game).
            Vector3d surface = planet.PlanetVectorToSurfaceVector(planetPosition);
            Vector3d up = surface / radius;
            Vector3d east = new Vector3d(up.z, 0, -up.x);
            if (east.sqrMagnitude < 1e-12)
            {
                east = Vector3d.right; // At a pole any direction is "east".
            }

            east = east.normalized;
            if (data.AngularVelocity < 0)
            {
                east = -east; // East is the way the ground turns.
            }

            Vector3d north = Vector3d.Cross(east, up); // Cross(up, east) pointed south in game.
            int seed = PlanetSeed(data.Name);

            double latitude = -Math.Asin(Clamp(up.y, -1, 1)); // Positive = north.
            double drift = time / WeatherDriftTime;
            double jetPeak = Math.Min(JetPeakMax, 0.35 * top);
            double topFade = 1 - SmoothStep(0.5 * top, top, altitude);

            // LOW LAYER (ground to a few km): what "Surface wind speed" controls.
            // Direction: prevailing wind by latitude (from the east near the equator, from the west at mid latitudes)
            // turned by large weather systems that slowly drift across the planet.
            double wx = up.x * WeatherScale + drift * 0.7, wy = up.y * WeatherScale + drift * 0.3, wz = up.z * WeatherScale + drift * 0.5;
            double dirEast = -PrevailingSpeed * Math.Cos(3 * latitude) + WeatherSpeed * Noise.Fractal3(wx, wy, wz, seed, 3);
            double dirNorth = WeatherSpeed * Noise.Fractal3(wx, wy, wz, seed + 77, 3);
            double dirLength = Math.Sqrt(dirEast * dirEast + dirNorth * dirNorth);
            if (dirLength < 1e-6)
            {
                dirEast = 1;
                dirLength = 1;
            }

            // Speed: the setting, ±about 20 % by place and weather, so the setting is what you actually get.
            double surfaceSpeed = surfaceAverage * Math.Max(0, 1 + SpeedVariation * Noise.Fractal3(wx, wy, wz, seed + 700, 3));

            // Height that sets the wind profile: above the SMOOTHED ground (about 1 km around, weighted upwind), not the
            // ground right below. Air flowing off a cliff keeps its speed and adjusts over distance, so there is no jump at
            // the edge; small bumps don't make the wind flicker. Peaks sit above the average (windier), valleys below (calmer).
            double profileHeight = heightAboveGround;
            if (data.HasTerrainPhysics && planet.TerrainGenerator != null)
            {
                Vector3d downwind = east * dirEast / dirLength + north * dirNorth / dirLength;
                if (fixedFromDegrees >= 0)
                {
                    double r = fixedFromDegrees * (Math.PI / 180);
                    downwind = east * -Math.Sin(r) + north * -Math.Cos(r);
                }

                profileHeight = Math.Max(0, altitude - SmoothedGround(planet, up, downwind));
            }

            // Increase with height up to 1 km: large in light wind, small in strong wind. Fades out above
            // ~0.15–0.6 of the jet height (1.5–6 km on Droo).
            double increase = LightWindIncrease + (StrongWindIncrease - LightWindIncrease) * SmoothStep(3, 20, surfaceAverage);
            double height = 1 + (increase - 1) * SmoothStep(0, GroundLayer, profileHeight);
            double lowFade = 1 - SmoothStep(0.15 * jetPeak, 0.6 * jetPeak, altitude);
            // Surface layer: the setting is the wind at 10 m (the standard measuring height); below that it drops with a log
            // profile (roughness 5 cm): ~70 % at 2 m, ~45 % at 0.5 m (user: landed craft turned with the wind far too easily).
            double surfaceLayer = heightAboveGround >= SurfaceLayerTop ? 1
                : Math.Max(0.3, Math.Log(Math.Max(heightAboveGround, 0.3) / SurfaceRoughness) / Math.Log(SurfaceLayerTop / SurfaceRoughness));
            double lowSpeed = surfaceSpeed * height * lowFade * topFade * surfaceLayer;
            double eastward = dirEast / dirLength * lowSpeed;
            double northward = dirNorth / dirLength * lowSpeed;

            // UPPER LAYER: jet stream, what "High-altitude wind speed" controls.
            // A westerly band near ±40° that meanders slowly north/south, a weaker westerly aloft outside it,
            // easterlies over the equator, and slow troughs/ridges everywhere so the upper air is never dead calm.
            double meander = Noise.Fractal3(up.x * JetMeanderScale + drift * 0.2, up.z * JetMeanderScale, drift * 0.1, seed + 500, 2);
            double absLatDeg = Math.Abs(latitude) * (180 / Math.PI);
            double band = Math.Exp(-Square((absLatDeg - (JetLatitude + JetMeander * meander)) / JetBandWidth));
            double westerly = Math.Max(band, JetBackground * SmoothStep(15, 30, absLatDeg));
            double tropics = Math.Exp(-Square(absLatDeg / 12));
            double ux = up.x * WeatherScale + drift * 0.3, uy = up.y * WeatherScale, uz = up.z * WeatherScale + drift * 0.2;
            double jetEast = jetCore * (westerly - TropicalEasterly * tropics + UpperWeather * Noise.Fractal3(ux, uy, uz, seed + 600, 2));
            double jetNorth = jetCore * (band * 0.3 * Noise.Fractal3(up.x * JetMeanderScale, up.z * JetMeanderScale, drift * 0.1, seed + 501, 2)
                + UpperWeather * Noise.Fractal3(ux, uy, uz, seed + 601, 2));

            // Strongest at the jet height; rises slowly from below, falls off above, gone at the top of the atmosphere.
            double jetWidth = altitude < jetPeak ? 0.45 * jetPeak : 0.6 * jetPeak;
            double jetProfile = Math.Exp(-Square((altitude - jetPeak) / jetWidth)) * topFade;
            eastward += jetEast * jetProfile;
            northward += jetNorth * jetProfile;

            // Player-chosen direction: keep the speed, turn it to blow from that compass direction. Gusts still wobble it below.
            if (fixedFromDegrees >= 0)
            {
                double steady = Math.Sqrt(eastward * eastward + northward * northward);
                double radians = fixedFromDegrees * (Math.PI / 180);
                eastward = -steady * Math.Sin(radians);
                northward = -steady * Math.Cos(radians);
            }

            // 4. Gusts: wide (400 m), slow, mostly along the wind; sideways part kept small so craft do not mainly yaw.
            //    Spread = intensity × mean wind + a small floor, so light wind is relatively gustier (gone at 0 wind setting).(real gust factors fall
            //    with wind speed and height); rougher over land than water. Storm squalls add on top. Fine bumps come from Turbulence.
            bool overWater = data.HasWater && data.HasTerrainPhysics && planet.TerrainGenerator != null
                && (gustScale > 0 || turbLow > 0) && planet.TerrainGenerator.GetHeight(up) <= data.SeaLevel;
            double meanSpeed = Math.Sqrt(eastward * eastward + northward * northward);
            double nearGround = 1 - 0.5 * SmoothStep(0, 2 * GroundLayer, profileHeight);
            double intensity = (overWater ? GustIntensitySea : GustIntensityLand) * nearGround;
            double gx = surface.x / GustSize, gy = surface.y / GustSize, gz = surface.z / GustSize + time / GustTime;
            double spread = (intensity * meanSpeed + GustFloor * Math.Min(1, surfaceAverage / 2) * nearGround * topFade) * Math.Max(0, gustScale) + Math.Max(0, squall) * nearGround * topFade;
            double gustAmount = spread / GustNoiseStd;
            if (gustAmount > 0)
            {
                double alongE = meanSpeed > 1e-6 ? eastward / meanSpeed : 1, alongN = meanSpeed > 1e-6 ? northward / meanSpeed : 0;
                double along = gustAmount * Noise.Fractal3(gx, gy, gz, seed + 301, 2);
                double across = 0.4 * gustAmount * Noise.Fractal3(gx, gy, gz, seed + 302, 2);
                eastward += along * alongE - across * alongN;
                northward += along * alongN + across * alongE;
            }
            double vertical = 0.6 * gustAmount * Noise.Fractal3(gx, gy, gz, seed + 303, 2);

            // 5. Hills: air blowing up a slope rises, air coming down the far side sinks.
            double speed = Math.Sqrt(eastward * eastward + northward * northward);
            double terrainLift = 0, slope = 0;
            if (speed > 0.1 && data.HasTerrainPhysics && planet.TerrainGenerator != null)
            {
                Vector3d downwind = (east * eastward + north * northward) / speed;
                terrainLift = TerrainLift(planet, up, downwind, speed, heightAboveGround, out slope); // Hill lift: real ground under the craft.
                vertical += terrainLift;
            }

            // 6. Turbulence strength. The bumps themselves are made per part in Turbulence.At.
            // Low layer: grows with wind, smoother over water, much rougher behind ridges.
            // High layer: light everywhere, patchy rough zones in the shear bands below and above the jet core.
            double lowWeight = 1 - SmoothStep(TurbLayerBottom, TurbLayerTop, profileHeight);
            double lowSigma = 0, highSigma = 0;
            if (turbLow > 0 && lowWeight > 0)
            {
                double lee = Clamp(-slope / 0.3, 0, 1);
                lowSigma = turbLow * (TurbLowBase + TurbLowPerWind * speed) * (overWater ? TurbWaterFactor : 1) * (1 + TurbLeeBoost * lee);
            }

            if (turbHigh > 0 && lowWeight < 1)
            {
                double shear = Math.Exp(-Square((altitude - 0.45 * jetPeak) / (0.15 * jetPeak)))
                    + 0.6 * Math.Exp(-Square((altitude - 1.3 * jetPeak) / (0.15 * jetPeak)));
                double patch = SmoothStep(-0.1, 0.3, Noise.Fractal3(up.x * 8 + drift * 2, up.y * 8, up.z * 8 + drift * 1.3, seed + 900, 2));
                highSigma = turbHigh * topFade * (TurbHighBase + TurbShear * (jetCore / 30) * shear * patch);
            }

            Vector3d surfaceWind = east * eastward + north * northward + up * vertical;
            double from = Math.Atan2(-eastward, -northward) * (180 / Math.PI);
            return new WindSample
            {
                Velocity = planet.SurfaceVectorToPlanetVector(surfaceWind),
                HorizontalSpeed = speed,
                FromDegrees = from < 0 ? from + 360 : from,
                Vertical = vertical,
                TerrainLift = terrainLift,
                Slope = slope,
                TurbulenceSigma = lowWeight * lowSigma + (1 - lowWeight) * highSigma,
                TurbulenceLowWeight = lowWeight,
            };
        }

        /// <summary>
        /// Speed weather systems drift east (m/s, negative = west) at <paramref name="latitudeDegrees"/> (+ = north): the
        /// latitude-band part of this model with the random weather left out, so it depends on latitude and the two speed
        /// settings only, never on time. About 40 % of the jet-stream band wind plus 60 % of the low-level prevailing wind:
        /// westerly at mid latitudes (~12 m/s with default settings), easterly near the equator (~-4 m/s).
        /// </summary>
        public static double PrevailingDriftEast(double latitudeDegrees, double surfaceAverage, double jetCore)
        {
            double absLat = Math.Abs(latitudeDegrees);
            double latitude = latitudeDegrees * (Math.PI / 180);
            double band = Math.Exp(-Square((absLat - JetLatitude) / JetBandWidth));
            double westerly = Math.Max(band, JetBackground * SmoothStep(15, 30, absLat));
            double upper = jetCore * (westerly - TropicalEasterly * Math.Exp(-Square(absLat / 12)));
            double low = -surfaceAverage * 0.5 * Math.Cos(3 * latitude); // Prevailing share of the low-level direction (weather noise left out).
            return 0.4 * upper + 0.6 * low;
        }

        /// <summary>Latitude in degrees (+ = north, Juno's compass) of a planet-frame position.</summary>
        public static double LatitudeOf(IPlanetNode planet, Vector3d planetPosition)
        {
            Vector3d up = planet.PlanetVectorToSurfaceVector(planetPosition).normalized;
            return -Math.Asin(Clamp(up.y, -1, 1)) * (180 / Math.PI);
        }

        /// <summary>
        /// Slope lift: wind speed × ground slope along the wind, fading with height above ground.
        /// Slope is measured over ±spacing and ±2× spacing; spacing follows height above ground
        /// (<see cref="MinSlopeSpacing"/>–<see cref="SlopeSpacing"/>), so low over a short steep cliff the cliff itself counts,
        /// while higher up the broad hill shape counts and small bumps are smoothed away.
        /// </summary>
        private static double TerrainLift(IPlanetNode planet, Vector3d up, Vector3d downwind, double windSpeed, double heightAboveGround, out double slope)
        {
            var data = planet.PlanetData;
            double spacing = Clamp(heightAboveGround, MinSlopeSpacing, SlopeSpacing);
            double step = spacing / data.Radius;
            double near = (Ground(planet, up + downwind * step) - Ground(planet, up - downwind * step)) / (2 * spacing);
            double far = (Ground(planet, up + downwind * 2 * step) - Ground(planet, up - downwind * 2 * step)) / (4 * spacing);
            slope = Clamp(0.5 * (near + far), -MaxSlope, MaxSlope);

            double lift = windSpeed * slope * Math.Exp(-Math.Max(0, heightAboveGround) / LiftFadeHeight);
            if (lift < 0)
            {
                lift *= LeeSinkFactor;
            }

            return Math.Max(lift, -MaxSink);
        }

        /// <summary>
        /// Average ground height (m above planet radius) around <paramref name="up"/>: here, 250 / 500 / 1000 m upwind
        /// and 500 m to each side (half weight). Water counts as ground.
        /// </summary>
        private static double SmoothedGround(IPlanetNode planet, Vector3d up, Vector3d downwind)
        {
            double perMetre = 1 / planet.PlanetData.Radius;
            Vector3d side = Vector3d.Cross(up, downwind);
            double sum = Ground(planet, up)
                + Ground(planet, up - downwind * (250 * perMetre))
                + Ground(planet, up - downwind * (500 * perMetre))
                + Ground(planet, up - downwind * (1000 * perMetre))
                + 0.5 * Ground(planet, up + side * (500 * perMetre))
                + 0.5 * Ground(planet, up - side * (500 * perMetre));
            return sum / 5;
        }

        /// <summary>Ground height (m above planet radius) in a surface direction; water counts as ground.</summary>
        private static double Ground(IPlanetNode planet, Vector3d surfaceDirection)
        {
            double height = planet.TerrainGenerator.GetHeight(surfaceDirection.normalized);
            return planet.PlanetData.HasWater ? Math.Max(height, planet.PlanetData.SeaLevel) : height;
        }

        /// <summary>Stable per-planet seed (FNV-1a of the name), so each planet has its own weather.</summary>
        internal static int PlanetSeed(string name)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in name ?? string.Empty)
                {
                    h = (h ^ c) * 16777619;
                }

                return (int)h;
            }
        }

        private static double SmoothStep(double a, double b, double x)
        {
            double t = Clamp((x - a) / (b - a), 0, 1);
            return t * t * (3 - 2 * t);
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        private static double Square(double v) => v * v;
    }
}
