namespace Weather
{
    using System;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Link for other mods (Volken's clouds), found by reflection only: no compile-time reference either way, and each mod
    /// works alone. Volken looks up this type by its full name "Weather.WeatherApi", reads the wind, and registers its local
    /// weather. Change <see cref="Version"/> only for a breaking change, and tell the Volken side.
    /// </summary>
    public static class WeatherApi
    {
        /// <summary>Contract version; bump on any breaking change.</summary>
        public const int Version = 1;

        private const double ReferenceLatitude = 40;

        /// <summary>Slots in the array a weather source fills: look weights (any scale, ≥ 0), the preset's turbulence factor,
        /// then the share (0–1) of the weights that comes from the player's own preset around the craft, where the sliders apply.</summary>
        public const int Clear = 0, Fair = 1, Broken = 2, Overcast = 3, Hazy = 4, Stormy = 5, PresetFactor = 6, PresetArea = 7, SlotCount = 8;

        /// <summary>
        /// Steady wind (no 400 m gusts, no turbulence) at <paramref name="planetPosition"/> (planet frame, as INode.Position) at
        /// game time <paramref name="time"/>: the same model and settings the craft feel, without thermals. Never asks the linked weather source (no feedback loop).
        /// <paramref name="velocity"/>: air motion relative to the ground in planet-frame axes, m/s (includes hill lift, small at
        /// cloud height). <paramref name="eastSpeed"/> / <paramref name="northSpeed"/>: horizontal part, m/s, east = the way
        /// the ground turns, north = Juno's compass north. False (and zero wind) without a planet or atmosphere, or with the link switched off in Weather's Advanced Settings window.
        /// </summary>
        public static bool TryGetWind(IPlanetNode planet, Vector3d planetPosition, double time, out Vector3d velocity, out double eastSpeed, out double northSpeed)
        {
            velocity = Vector3d.zero;
            eastSpeed = northSpeed = 0;
            var data = planet?.PlanetData;
            if (!LocalWeather.LinkOn || data?.AtmosphereData == null || !data.AtmosphereData.HasPhysicsAtmosphere)
            {
                return false;
            }

            try
            {
                double radius = planetPosition.magnitude;
                double ground = data.HasWater ? data.SeaLevel : double.MinValue;
                if (data.HasTerrainPhysics && planet.TerrainGenerator != null && radius > 0)
                {
                    Vector3d surface = planet.PlanetVectorToSurfaceVector(planetPosition);
                    ground = Math.Max(ground, planet.TerrainGenerator.GetHeight(surface / radius));
                }

                double agl = Math.Max(0, radius - data.Radius - (ground == double.MinValue ? 0 : ground));
                var s = WeatherSettings.Instance;
                var sample = WindModel.WindAt(
                    planet, planetPosition, time, agl, s.SurfaceWindSpeed.Value, s.HighAltitudeWindSpeed.Value, s.WindDirection.Value, 0, 0, 0);
                double r = sample.FromDegrees * (Math.PI / 180);
                velocity = sample.Velocity;
                eastSpeed = -sample.HorizontalSpeed * Math.Sin(r);
                northSpeed = -sample.HorizontalSpeed * Math.Cos(r);
                return true;
            }
            catch (Exception e)
            {
                LocalWeather.LogOnce("TryGetWind failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// (For a later latitude-varying map drift; Volken uses <see cref="TryGetPrevailingRotation"/> for now.)
        /// Large-scale drift of weather systems at <paramref name="latitudeDegrees"/> (+ = north, see <see cref="LatitudeOf"/>),
        /// m/s, for moving a weather map: depends on latitude and the Wind panel speeds only, never on time or the
        /// random weather, so offset = speed × game time is save- and warp-stable while the settings stay. Natural direction:
        /// purely east/west (westerlies mid latitudes, easterlies near the equator). With a fixed panel direction: the same
        /// speed (as a magnitude) toward where that wind blows. False without a physics atmosphere or with the link switched off in Weather's Advanced Settings window.
        /// </summary>
        public static bool TryGetPrevailingDrift(IPlanetNode planet, double latitudeDegrees, out double eastSpeed, out double northSpeed)
        {
            eastSpeed = northSpeed = 0;
            var data = planet?.PlanetData;
            if (!LocalWeather.LinkOn || data?.AtmosphereData == null || !data.AtmosphereData.HasPhysicsAtmosphere)
            {
                return false;
            }

            var s = WeatherSettings.Instance;
            eastSpeed = WindModel.PrevailingDriftEast(latitudeDegrees, s.SurfaceWindSpeed.Value, s.HighAltitudeWindSpeed.Value);
            int from = s.WindDirection.Value;
            if (from >= 0)
            {
                double speed = Math.Abs(eastSpeed), r = from * (Math.PI / 180);
                eastSpeed = -speed * Math.Sin(r);
                northSpeed = -speed * Math.Cos(r);
            }

            return true;
        }

        /// <summary>
        /// One planet-wide prevailing drift for a rigidly rotating weather map: <paramref name="angularSpeed"/> in rad/s about
        /// the planet's spin axis, + = east (the way the ground turns), so angle = angularSpeed × game time is save- and
        /// warp-stable. Set by the prevailing drift at the reference latitude 40° (where weather systems mostly travel;
        /// ~12 m/s there with default settings); <paramref name="equatorSpeed"/> = angularSpeed × radius, m/s. Depends only
        /// on the planet and the two Wind panel speeds, never on the craft, the fixed direction or the linked weather source.
        /// False without a physics atmosphere or with the link switched off in Weather's Advanced Settings window.
        /// </summary>
        public static bool TryGetPrevailingRotation(IPlanetNode planet, out double angularSpeed, out double equatorSpeed)
        {
            angularSpeed = equatorSpeed = 0;
            var data = planet?.PlanetData;
            if (!LocalWeather.LinkOn || data?.AtmosphereData == null || !data.AtmosphereData.HasPhysicsAtmosphere || data.Radius <= 0)
            {
                return false;
            }

            var s = WeatherSettings.Instance;
            double atReference = WindModel.PrevailingDriftEast(ReferenceLatitude, s.SurfaceWindSpeed.Value, s.HighAltitudeWindSpeed.Value);
            equatorSpeed = atReference / Math.Cos(ReferenceLatitude * (Math.PI / 180));
            angularSpeed = equatorSpeed / data.Radius;
            return true;
        }

        /// <summary>Latitude in degrees (+ = north, Juno's compass) of a planet-frame position, as Weather counts it.</summary>
        public static double LatitudeOf(IPlanetNode planet, Vector3d planetPosition) => planet == null ? 0 : WindModel.LatitudeOf(planet, planetPosition);

        /// <summary>
        /// Registers the source of local weather (Volken's regional weather). The source gets planet, planet-frame position,
        /// game time and an array of <see cref="SlotCount"/> floats (zeroed, preset factor 1); it fills the look weights and
        /// optionally the preset's wind factor, and returns false where it has no regional weather (Weather then uses its
        /// sliders alone). Must be a pure function of position and time. Called on the main thread, a few times per frame.
        /// A later call replaces the source; null removes it.
        /// </summary>
        public static void RegisterWeatherSource(Func<IPlanetNode, Vector3d, double, float[], bool> source, string name) => LocalWeather.Register(source, name);

        /// <summary>Doubles per cell in the <see cref="RegisterCumulusSource"/> buffer.</summary>
        public const int CumulusStride = Thermals.CumulusStride;

        /// <summary>
        /// Optional (Version 1 still; found by name): registers the source of cumulus cells, so Vind's thermals sit under
        /// the clouds. Vind calls <c>source(planet, planetPosition, radius, time, buffer)</c> on the main thread about every 2 s
        /// per craft, only while Thermals is on and the link is on. The source fills up to buffer.Length / <see cref="CumulusStride"/>
        /// cells within <c>radius</c> m and returns how many. Per cell: base centre x, y, z (planet frame, as INode.Position),
        /// base height (m above the planet's radius), radius (m), growth stage (0 forming, 0.5 mature, 1 decaying), seconds
        /// to the next change. It must not call into Weather. Where it reports none, Vind's own "blue" thermals fill in.
        /// A later call replaces the source; null removes it.
        /// </summary>
        public static void RegisterCumulusSource(Func<IPlanetNode, Vector3d, double, double, double[], int> source, string name) => Thermals.RegisterCumulus(source, name);

        /// <summary>
        /// Optional (found by name): registers Volken's cloud-shadow map (contract v1, only <paramref name="version"/> 1 accepted).
        /// Vind calls <c>setWanted(true)</c> on the main thread while its water uses the map ("Dim sun reflection in cloud shadows" on, Vind
        /// water drawn) and <c>setWanted(false)</c> when it stops or the flight ends. The source then sets the
        /// <c>_VolkenCloudShadow*</c> shader globals; Vind dims only its sun glint by R. Null removes it.
        /// </summary>
        public static void RegisterCloudShadowSource(Action<bool> setWanted, int version, string name) => CloudShadowLink.Register(setWanted, version, name);

        /// <summary>
        /// Contract v1.1 (Volken looks for this overload first, else the one above; <paramref name="version"/> stays 1): as above,
        /// plus <paramref name="seaGlintHandled"/>, which Vind calls with <c>Time.frameCount</c> in Update (before the frame renders)
        /// every frame its 3D water drew the sea and dims the glint by R, with the maps valid; Volken then skips its own glint
        /// dimming that frame (its sea darkening stays). Null: Volken dims as before.
        /// </summary>
        public static void RegisterCloudShadowSource(Action<bool> setWanted, Action<int> seaGlintHandled, int version, string name) =>
            CloudShadowLink.Register(setWanted, seaGlintHandled, version, name);
    }
}
