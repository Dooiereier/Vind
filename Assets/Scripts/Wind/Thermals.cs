namespace Weather
{
    using System;
    using System.Collections.Generic;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Thermals (Drafts/thermals-plan.md): rising columns of warm air over sunny land, felt by craft through
    /// <see cref="CraftWind"/>. Hot spots stay fixed on the ground and come back cycle after cycle; each column leans with the
    /// wind, has a weak sink ring and a gentle sink between columns so the air balances out. Off costs nothing: <see cref="Sample"/>
    /// returns before any grid, sun or Volken lookup. Not part of the wind given to Volken (no feedback through its clouds).
    /// </summary>
    public static class Thermals
    {
        public static readonly string[] LevelNames = { "Off", "Weak", "Normal", "Strong" };
        private static readonly double[] Levels = { 0, 0.6, 1, 1.5 };

        /// <summary>Doubles per cumulus cell in a <see cref="WeatherApi.RegisterCumulusSource"/> buffer.</summary>
        public const int CumulusStride = 7;
        private const int MaxCumulus = 64;
        private const double CumulusReach = 5000;     // m around the craft asked from Volken
        private const double CumulusRefresh = 2;      // game s between asks
        private const double CumulusMove = 1000;      // m the craft may move before asking again

        private static readonly Dictionary<IPlanetNode, ThermalField> Fields = new Dictionary<IPlanetNode, ThermalField>();
        private static Func<IPlanetNode, Vector3d, double, double, double[], int> _cumulusSource;
        private static string _cumulusName;
        private static readonly double[] CumulusBuffer = new double[MaxCumulus * CumulusStride];
        private static bool _busy;

        /// <summary>True while Volken (or another mod) reports cumulus cells.</summary>
        public static bool CumulusLinked => _cumulusSource != null;

        /// <summary>Level factor of a setting (0 Off, 0.6 Weak, 1 Normal, 1.5 Strong).</summary>
        public static double LevelFactor(int setting) => Levels[Mathf.Clamp(setting, 0, Levels.Length - 1)];

        /// <summary>
        /// Thermal air motion at a craft: <paramref name="vertical"/> m/s (+ up) and extra turbulence strength
        /// <paramref name="sigma"/> m/s at the column edges (already × <paramref name="turbulenceScale"/>). <paramref name="surfaceWind"/>:
        /// the 10 m wind setting (columns break up above ~8 m/s); <paramref name="cloudFactor"/>: 0–1 from the local weather
        /// look; <paramref name="leanWind"/>: steady horizontal wind at the craft in surface-frame axes (columns lean with it).
        /// False (zeros) with Thermals Off, without sun or atmosphere, or in strong wind / storms.
        /// </summary>
        public static bool Sample(IPlanetNode planet, Vector3d planetPosition, double time, double surfaceWind, double cloudFactor, Vector3d leanWind, double turbulenceScale, out double vertical, out double sigma)
        {
            vertical = sigma = 0;
            int setting = WeatherSettings.Instance.Thermals.Value;
            if (setting <= 0)
            {
                return false; // Off: nothing else runs
            }

            double windFactor = 1 - SunAngle.SmoothStep(7, 13, surfaceWind);
            double strength = LevelFactor(setting) * windFactor * Math.Max(0, cloudFactor);
            var data = planet?.PlanetData;
            if (strength <= 0 || data?.AtmosphereData == null || !data.AtmosphereData.HasPhysicsAtmosphere)
            {
                return false;
            }

            if (!SunAngle.TryGet(planet, time, out var sun))
            {
                return false;
            }

            if (!Fields.TryGetValue(planet, out var field))
            {
                if (Fields.Count > 8)
                {
                    Fields.Clear();
                }

                field = ThermalField.ForPlanet(planet);
                Fields[planet] = field;
            }

            Vector3d surface = planet.PlanetVectorToSurfaceVector(planetPosition);
            AskCumulus(planet, field, planetPosition, surface, time);
            return field.Evaluate(surface, time, sun, strength, surfaceWind, leanWind, turbulenceScale, out vertical, out sigma);
        }

        /// <summary>Forgets cached hot spots and cumulus (leaving flight).</summary>
        public static void Clear()
        {
            Fields.Clear();
            SunAngle.Clear();
        }

        internal static void RegisterCumulus(Func<IPlanetNode, Vector3d, double, double, double[], int> source, string name)
        {
            _cumulusSource = source;
            _cumulusName = string.IsNullOrEmpty(name) ? "unnamed" : name;
            foreach (var field in Fields.Values)
            {
                field.ClearCumulus();
            }

            Debug.Log(Mod.LogPrefix + (source == null ? "Cumulus link removed." : "Thermals linked to cumulus cells from " + _cumulusName + "."));
        }

        /// <summary>Asks the linked cumulus source now and then (Thermals on and "Link with Volken" on only).</summary>
        private static void AskCumulus(IPlanetNode planet, ThermalField field, Vector3d planetPosition, Vector3d surface, double time)
        {
            var source = _cumulusSource;
            if (source == null || !LocalWeather.LinkOn || _busy)
            {
                if (field.CumulusCount > 0 && (source == null || !LocalWeather.LinkOn))
                {
                    field.ClearCumulus();
                }

                return;
            }

            if (!field.NeedsCumulus(surface, time, CumulusRefresh, CumulusMove))
            {
                return;
            }

            _busy = true;
            try
            {
                int count = source(planet, planetPosition, CumulusReach, time, CumulusBuffer);
                count = Mathf.Clamp(count, 0, MaxCumulus);
                field.SetCumulus(planet, CumulusBuffer, count, surface, time);
            }
            catch (Exception e)
            {
                LocalWeather.LogOnce("cumulus source '" + _cumulusName + "' failed, link dropped: " + e.Message);
                _cumulusSource = null;
                field.ClearCumulus();
            }
            finally
            {
                _busy = false;
            }
        }
    }

    /// <summary>
    /// The thermal field of one planet: hot-spot grid, its per-cycle cache and the cumulus cells from Volken. Pure math apart
    /// from the caches; the ground comes from a delegate, so the editor test can run it without the game.
    /// </summary>
    public sealed class ThermalField
    {
        // Tuning (Drafts/thermals-plan.md §2). Metres, seconds, m/s.
        public const double CellSize = 1500;           // D: hot-spot grid spacing
        private const double ExistChance = 0.7;
        private const double Jitter = 0.35;            // × D around the cell centre
        private const double CycleShift = 150;         // m the spot moves per cycle
        private const double CycleMin = 720, CycleMax = 1200;   // 12–20 min
        private const double LifeShare = 0.75;         // rising part of a cycle
        private const double CoreScale = 3.0;          // w0 = 3 · k · T · g
        public const double MaxCore = 5;               // Strong is capped here
        private const double MinTop = 800, DayTop = 1200;   // zi = 800 + 1200 · S_day
        private const double MinRadius = 15;
        private const double MeanProfile = 0.6;       // p_mean for the lean
        private const double RingOffset = 2, RingWidth = 0.7;
        // Mass balance: the sink ring takes RingShare of a column's rising air, the gentle sink between columns EnvShare.
        // (The plan's ring factor 0.35 would sink 1.7× the core's air; the ring height follows from the share instead.)
        private const double RingShare = 0.4, EnvShare = 0.6;
        private const double EnvSpread = 0.45 * CellSize;   // Gaussian spread of the between-column sink around each column
        private const double SlopeStep = 150;          // m between ground samples for the sun-facing slope
        private const double MinLandHeight = 2;        // m above sea level
        private const double EdgeShare = 0.25;         // turbulence at the column edge: × |w0 p|

        private static readonly double RingAmplitude = RingShare / (2 * RingIntegral());
        private static readonly double EnvNorm = 1 / (2 * Math.PI * EnvSpread * EnvSpread);

        private readonly double _radius;
        private readonly int _seed;
        private readonly bool _hasWater;
        private readonly double _seaLevel;
        private readonly Func<Vector3d, double> _ground;   // unit surface direction → ground height above radius, m
        private readonly Dictionary<CellKey, Spot> _spots = new Dictionary<CellKey, Spot>();
        private readonly Cumulus[] _cumulus = new Cumulus[64];
        private int _cumulusCount;
        private double _cumulusAsked = double.NaN;
        private Vector3d _cumulusAskedAt;

        public ThermalField(double radius, int seed, bool hasWater, double seaLevel, Func<Vector3d, double> ground)
        {
            _radius = radius;
            _seed = seed;
            _hasWater = hasWater;
            _seaLevel = seaLevel;
            _ground = ground;
        }

        /// <summary>Cumulus cells currently known.</summary>
        public int CumulusCount => _cumulusCount;

        /// <summary>Hot spots cached (cells × cycles seen).</summary>
        public int CachedSpots => _spots.Count;

        internal static ThermalField ForPlanet(IPlanetNode planet)
        {
            var data = planet.PlanetData;
            var terrain = data.HasTerrainPhysics ? planet.TerrainGenerator : null;
            Func<Vector3d, double> ground = terrain != null ? (Func<Vector3d, double>)(d => terrain.GetHeight(d)) : (d => 0.0);
            return new ThermalField(data.Radius, WindModel.PlanetSeed(data.Name) ^ 0x5EED7, data.HasWater, data.SeaLevel, ground);
        }

        /// <summary>
        /// Vertical air and edge turbulence at <paramref name="surface"/> (surface frame, metres from the planet centre).
        /// <paramref name="sun"/>: lagged sun directions (<see cref="SunAngle"/>); <paramref name="strength"/>: level × wind
        /// factor × cloud factor (0–1.5).
        /// </summary>
        public bool Evaluate(Vector3d surface, double time, Vector3d[] sun, double strength, double surfaceWind, Vector3d leanWind, double turbulenceScale, out double vertical, out double sigma)
        {
            vertical = sigma = 0;
            double r = surface.magnitude;
            if (r <= 0 || strength <= 0)
            {
                return false;
            }

            Vector3d up = surface / r;
            Vector3d lean = leanWind - up * Vector3d.Dot(leanWind, up);
            double chopFade = SunAngle.SmoothStep(7, 10, surfaceWind);
            double rising = 0, envSum = 0, edge = 0;

            // Cumulus cells from Volken: a thermal under each, its top at the cloud base.
            for (int c = 0; c < _cumulusCount; c++)
            {
                ref var cell = ref _cumulus[c];
                if (!cell.Land)
                {
                    continue;
                }

                double g = StageEnvelope(cell.Stage);
                double heat = SunHeat(cell.Dir, sun, out double dayHeat);
                double w0 = Math.Min(MaxCore, CoreScale * strength * heat * g);
                double zi = cell.Base - cell.Ground;
                if (Math.Abs(w0) < 1e-4 || zi < 200)
                {
                    continue;
                }

                Vector3d drifted = cell.Dir * _radius + lean * (time - cell.Time);   // clouds drift with the wind
                double z = r - _radius - cell.Ground;
                double leanTime = 1 / Math.Max(Math.Abs(w0) * MeanProfile, 1);
                Vector3d axis = drifted - lean * ((zi - Math.Max(0, z)) * leanTime);   // the column leans up into the cloud
                AddColumn(surface, up, axis, z, zi, w0, 1, ref rising, ref envSum, ref edge);
            }

            // Fixed hot spots ("blue" thermals): 3 × 3 cells around the craft, skipped under reported cumulus.
            double rowStep = CellSize / _radius;
            double lat = -Math.Asin(Clamp(up.y, -1, 1));
            double lon = Math.Atan2(up.z, up.x);
            int row = (int)Math.Floor(lat / rowStep);
            for (int j = row - 1; j <= row + 1; j++)
            {
                double rowLat = (j + 0.5) * rowStep;
                if (Math.Abs(rowLat) > Math.PI / 2)
                {
                    continue;
                }

                int columns = Columns(rowLat);
                int col = (int)Math.Floor(Wrap(lon) / (2 * Math.PI) * columns);
                int first = columns >= 3 ? col - 1 : 0, last = columns >= 3 ? col + 1 : columns - 1;
                for (int i = first; i <= last; i++)
                {
                    int ci = ((i % columns) + columns) % columns;
                    if (!TryGetSpot(j, ci, columns, rowLat, time, out var spot, out double age, out double period, out double k))
                    {
                        continue;
                    }

                    double g = age < LifeShare * period ? Square(Math.Sin(Math.PI * age / (LifeShare * period))) : 0;
                    if (g <= 0 || !spot.Land || UnderCumulus(spot.Dir))
                    {
                        continue;
                    }

                    double heat = SunHeat(spot.Dir, sun, out double dayHeat);
                    if (heat <= 0)
                    {
                        continue;
                    }

                    // Sun-facing slopes heat more.
                    double sinElevation = Vector3d.Dot(spot.Dir, sun[0]);
                    double facing = Clamp(Vector3d.Dot(spot.Normal, sun[0]) / Math.Max(sinElevation, 0.2), 0.6, 1.5);
                    double w0 = Math.Min(MaxCore, CoreScale * k * strength * heat * facing * g);
                    double zi = MinTop + DayTop * dayHeat;
                    double z = r - _radius - spot.Ground;
                    double chop = 1;
                    if (chopFade > 0 && z > 0)
                    {
                        double n = 0.5 + 0.5 * Noise.Value3(z / 150, age / 60, j * 7.31 + ci * 3.17, _seed + 11);
                        chop = 1 - chopFade * (1 - SunAngle.SmoothStep(0.3, 0.6, n));
                    }

                    double leanTime = Math.Max(0, z) / Math.Max(w0 * MeanProfile, 1);
                    Vector3d axis = spot.Dir * _radius + lean * leanTime;
                    AddColumn(surface, up, axis, z, zi, w0, chop, ref rising, ref envSum, ref edge);
                }
            }

            vertical = rising - EnvShare * envSum;
            sigma = EdgeShare * edge * Math.Max(0, turbulenceScale);
            return true;
        }

        /// <summary>One column at its axis point (surface frame, metres; the height part is ignored).</summary>
        private static void AddColumn(Vector3d surface, Vector3d up, Vector3d axis, double z, double zi, double w0, double chop, ref double rising, ref double envSum, ref double edge)
        {
            if (z <= 0 || zi <= 0)
            {
                return;
            }

            double profile = Profile(z / zi, zi, out double radius);
            double wp = w0 * profile * chop;
            if (wp == 0)
            {
                return;
            }

            Vector3d offset = surface - axis * (surface.magnitude / Math.Max(axis.magnitude, 1));
            offset -= up * Vector3d.Dot(offset, up);
            double d = offset.magnitude;
            double q = d / radius;
            double ring = (d - RingOffset * radius) / (RingWidth * radius);
            rising += wp * (Math.Exp(-q * q) - RingAmplitude * Math.Exp(-ring * ring));
            envSum += wp * Math.PI * radius * radius * EnvNorm * Math.Exp(-d * d / (2 * EnvSpread * EnvSpread));
            double edgeRing = (d - 1.2 * radius) / (0.5 * radius);
            edge += Math.Abs(wp) * Math.Exp(-edgeRing * edgeRing);
        }

        /// <summary>Allen-type height profile p (peak 1 at x ≈ 0.23, 0 from x = 0.9) at x = z / zi, and the core radius there, m.</summary>
        public static double Profile(double x, double zi, out double radius)
        {
            radius = MinRadius;
            if (x <= 0 || x >= 0.9)
            {
                return 0;
            }

            double cube = Math.Pow(x, 1.0 / 3);
            radius = Math.Max(0.102 * cube * (1 - 0.25 * x) * zi, MinRadius);
            return 2.18 * cube * (1 - 1.1 * x);
        }

        /// <summary>Sun heating S at a ground direction (lagged) and its mean over the hour before (for the column top).</summary>
        private static double SunHeat(Vector3d dir, Vector3d[] sun, out double dayHeat)
        {
            double sum = 0;
            for (int i = 0; i < SunAngle.Samples; i++)
            {
                sum += SunAngle.Heating(Vector3d.Dot(dir, sun[i]));
            }

            dayHeat = sum / SunAngle.Samples;
            return SunAngle.Heating(Vector3d.Dot(dir, sun[0]));
        }

        /// <summary>Growth stage 0–1 → strength: full while forming, fading through mature, light sink while decaying.</summary>
        private static double StageEnvelope(double stage)
        {
            if (stage <= 0.4)
            {
                return 1;
            }

            if (stage <= 0.7)
            {
                return 1 - (stage - 0.4) / 0.3;
            }

            return -0.3 * SunAngle.SmoothStep(0.7, 0.85, stage);
        }

        private int Columns(double rowLat) => Math.Max(1, (int)Math.Round(2 * Math.PI * _radius * Math.Cos(rowLat) / CellSize));

        /// <summary>Hot spot of one cell in its current cycle; terrain is sampled only when a cell or cycle is new.</summary>
        private bool TryGetSpot(int j, int i, int columns, double rowLat, double time, out Spot spot, out double age, out double period, out double k)
        {
            spot = default;
            age = period = k = 0;
            if (Hash(j, i, 0, 1) >= ExistChance)
            {
                return false;
            }

            period = CycleMin + (CycleMax - CycleMin) * Hash(j, i, 0, 2);
            double u = time / period + Hash(j, i, 0, 3);
            long cycle = (long)Math.Floor(u);
            age = (u - cycle) * period;
            k = 0.5 + 0.8 * Hash(j, i, 0, 4);
            var key = new CellKey(j, i, cycle);
            if (_spots.TryGetValue(key, out spot))
            {
                return true;
            }

            if (_spots.Count > 4000)
            {
                _spots.Clear();
            }

            double rowStep = CellSize / _radius;
            double cos = Math.Max(Math.Cos(rowLat), 0.01);
            double north = (2 * Hash(j, i, 0, 5) - 1) * Jitter * CellSize + (2 * Hash(j, i, cycle, 6) - 1) * CycleShift;
            double east = (2 * Hash(j, i, 0, 7) - 1) * Jitter * CellSize + (2 * Hash(j, i, cycle, 8) - 1) * CycleShift;
            double lat = Clamp(rowLat + north / _radius, -Math.PI / 2, Math.PI / 2);
            double lon = (i + 0.5) / columns * 2 * Math.PI + east / (_radius * cos);
            spot.Dir = FromLatLon(lat, lon);
            spot.Ground = _ground(spot.Dir);
            spot.Land = !_hasWater || spot.Ground >= _seaLevel + MinLandHeight;
            spot.Normal = spot.Dir;
            if (spot.Land)
            {
                // Ground normal from 4 heights ±150 m.
                Vector3d eastDir = new Vector3d(-Math.Sin(lon), 0, Math.Cos(lon));
                Vector3d northDir = Vector3d.Cross(spot.Dir, eastDir);   // any consistent pair works for the normal
                double step = SlopeStep / _radius;
                double dEast = (_ground((spot.Dir + eastDir * step).normalized) - _ground((spot.Dir - eastDir * step).normalized)) / (2 * SlopeStep);
                double dNorth = (_ground((spot.Dir + northDir * step).normalized) - _ground((spot.Dir - northDir * step).normalized)) / (2 * SlopeStep);
                spot.Normal = (spot.Dir - eastDir * dEast - northDir * dNorth).normalized;
            }

            _spots[key] = spot;
            return true;
        }

        private bool UnderCumulus(Vector3d dir)
        {
            for (int c = 0; c < _cumulusCount; c++)
            {
                double reach = (_cumulus[c].Radius + 0.5 * CellSize) / _radius;
                if ((dir - _cumulus[c].Dir).sqrMagnitude < reach * reach)
                {
                    return true;
                }
            }

            return false;
        }

        internal bool NeedsCumulus(Vector3d surface, double time, double refresh, double move) =>
            double.IsNaN(_cumulusAsked) || Math.Abs(time - _cumulusAsked) >= refresh || (surface - _cumulusAskedAt).sqrMagnitude > move * move;

        /// <summary>Takes a cumulus answer (planet-frame centres, see <see cref="WeatherApi.RegisterCumulusSource"/>).</summary>
        internal void SetCumulus(IPlanetNode planet, double[] buffer, int count, Vector3d surface, double time)
        {
            _cumulusAsked = time;
            _cumulusAskedAt = surface;
            _cumulusCount = 0;
            for (int c = 0; c < count && _cumulusCount < _cumulus.Length; c++)
            {
                int b = c * Thermals.CumulusStride;
                var centre = new Vector3d(buffer[b], buffer[b + 1], buffer[b + 2]);
                if (centre.sqrMagnitude < 1 || double.IsNaN(centre.x) || !(buffer[b + 4] > 0))
                {
                    continue;
                }

                SetCumulusCell(planet.PlanetVectorToSurfaceVector(centre).normalized, buffer[b + 3], buffer[b + 4], Clamp(buffer[b + 5], 0, 1), time);
            }
        }

        /// <summary>Adds one cumulus cell: surface direction of its base centre, base height above the radius, radius, stage 0–1.</summary>
        public void SetCumulusCell(Vector3d dir, double baseHeight, double radius, double stage, double time)
        {
            double ground = _ground(dir);
            _cumulus[_cumulusCount++] = new Cumulus
            {
                Dir = dir,
                Base = baseHeight,
                Radius = radius,
                Stage = stage,
                Time = time,
                Ground = ground,
                Land = !_hasWater || ground >= _seaLevel + MinLandHeight,
            };
        }

        public void ClearCumulus()
        {
            _cumulusCount = 0;
            _cumulusAsked = double.NaN;
        }

        private static Vector3d FromLatLon(double lat, double lon) =>
            new Vector3d(Math.Cos(lat) * Math.Cos(lon), -Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));

        private static double Wrap(double lon) => lon < 0 ? lon + 2 * Math.PI : lon;

        private double Hash(long j, long i, long cycle, int salt)
        {
            unchecked
            {
                ulong h = (ulong)(_seed + salt * 7919) * 0x9E3779B97F4A7C15UL;
                h ^= (ulong)j * 0xBF58476D1CE4E5B9UL;
                h ^= (ulong)i * 0x94D049BB133111EBUL;
                h ^= (ulong)cycle * 0xD6E8FEB86659FD93UL;
                h ^= h >> 31; h *= 0x7FB5D329728EA185UL;
                h ^= h >> 27; h *= 0x81DADEF4BC2DD44DUL;
                h ^= h >> 33;
                return (h >> 11) * (1.0 / (1UL << 53));
            }
        }

        /// <summary>∫ exp(−((ρ − 2)/0.7)²) ρ dρ over ρ ≥ 0: the ring's area factor (× 2πR²).</summary>
        private static double RingIntegral()
        {
            double sum = 0, step = 0.001;
            for (double rho = step / 2; rho < 8; rho += step)
            {
                double t = (rho - RingOffset) / RingWidth;
                sum += Math.Exp(-t * t) * rho * step;
            }

            return sum;
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        private static double Square(double v) => v * v;

        private struct Spot
        {
            public Vector3d Dir;
            public Vector3d Normal;
            public double Ground;
            public bool Land;
        }

        private struct Cumulus
        {
            public Vector3d Dir;
            public double Base, Radius, Stage, Time, Ground;
            public bool Land;
        }

        private readonly struct CellKey : IEquatable<CellKey>
        {
            private readonly int _j, _i;
            private readonly long _cycle;

            public CellKey(int j, int i, long cycle)
            {
                _j = j;
                _i = i;
                _cycle = cycle;
            }

            public bool Equals(CellKey o) => _j == o._j && _i == o._i && _cycle == o._cycle;

            public override bool Equals(object obj) => obj is CellKey o && Equals(o);

            public override int GetHashCode() => unchecked((_j * 73856093) ^ (_i * 19349663) ^ (int)(_cycle * 83492791));
        }
    }
}
