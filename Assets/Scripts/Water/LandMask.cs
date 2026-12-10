namespace Weather
{
    using System;
    using System.Threading;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Coarse land / sea map for the whole view (1000 x 1000 km, 512 x 512 cells of ~2 km) in the whitecap anchor frame, built
    /// on a background thread (~260,000 terrain heights, ~0.5-1 s). The sea layer draws nothing where it says land: Juno's
    /// sea tiles run under land, and beyond the 60 km coast map low land showed the layer in tile-shaped blocks (user, from
    /// orbit). Texture R = depth below sea level, m, clamped to -1 on land (so a blend never reaches far into the sea).
    /// </summary>
    public static class LandMask
    {
        public const int Cells = 512;
        public const float Size = 1000000;
        private const float RebuildDistance = 250000;

        private static readonly object Lock = new object();
        private static Texture2D _texture;
        private static Vector2 _center, _builtCenter;
        private static IPlanetNode _planet;
        private static int _anchorVersion = -1;
        private static volatile bool _working;
        private static Color[] _result;
        private static Vector2 _resultCenter;
        private static int _generation, _resultGeneration;
        private static bool _forceRebuild;
        private static float _windAngle = float.NaN, _wakeScale;
        private static Color[] _applied;   // the texture's pixels on the CPU (B: distance to land, km), for LandDistanceKm

        public static Texture2D Texture => _texture;

        /// <summary>Distance to land at an anchor-frame point, km (2 km cells); NaN without a map or outside it.</summary>
        public static float LandDistanceKm(Vector2 point)
        {
            var px = _applied;
            if (px == null)
            {
                return float.NaN;
            }

            Vector2 l = (point - Origin) / Size * Cells;
            int x = (int)l.x, y = (int)l.y;
            return x < 0 || y < 0 || x >= Cells || y >= Cells ? float.NaN : px[y * Cells + x].b;
        }

        /// <summary>Lower-left corner of the built map, anchor-frame metres.</summary>
        public static Vector2 Origin => _builtCenter - new Vector2(Size / 2, Size / 2);

        public static void Update(IPlanetNode planet, int anchorVersion, Vector3d anchorUp, Vector3d east, Vector3d north, double seaRadius, Vector2 camera, float windAngle, float wakeScale)
        {
            Color[] done = null;
            Vector2 doneCenter = default;
            lock (Lock)
            {
                if (_result != null)
                {
                    done = _result;
                    doneCenter = _resultCenter;
                    _result = null;
                }
            }

            if (done != null && planet == _planet && anchorVersion == _anchorVersion && _resultGeneration == _generation)
            {
                if (_texture == null)
                {
                    _texture = new Texture2D(Cells, Cells, TextureFormat.RGBAHalf, false, true)
                    {
                        name = "Vind Land Mask",
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear,
                        hideFlags = HideFlags.DontUnloadUnusedAsset,
                    };
                }

                _texture.SetPixels(done);
                _texture.Apply(false, false);
                _builtCenter = doneCenter;
                _applied = done;
            }

            var terrain = planet?.TerrainGenerator;
            if (terrain == null || !planet.PlanetData.HasWater || !planet.PlanetData.HasTerrainPhysics || _working)
            {
                return;
            }

            bool newFrame = planet != _planet || anchorVersion != _anchorVersion || _forceRebuild;
            bool windChanged = Mathf.Abs(Mathf.DeltaAngle(_windAngle * Mathf.Rad2Deg, windAngle * Mathf.Rad2Deg)) > 1 || wakeScale != _wakeScale;
            if (!newFrame && !windChanged && (camera - _center).magnitude <= RebuildDistance)
            {
                return;
            }

            if (planet != _planet || anchorVersion != _anchorVersion)
            {
                _texture = null;
                _applied = null;
            }

            _forceRebuild = false;
            int generation = _generation;

            _planet = planet;
            _anchorVersion = anchorVersion;
            _center = camera;
            _windAngle = windAngle;
            _wakeScale = wakeScale;
            _working = true;
            var cache = terrain.GetCacheData();
            double seaLevel = planet.PlanetData.SeaLevel;
            Vector2 center = camera;
            new Thread(() =>
            {
                try
                {
                    var pixels = new Color[Cells * Cells];
                    var height = new float[Cells * Cells];
                    double step = Size / Cells;
                    for (int y = 0; y < Cells; y++)
                    {
                        for (int x = 0; x < Cells; x++)
                        {
                            double px = center.x - Size / 2 + (x + 0.5) * step, py = center.y - Size / 2 + (y + 0.5) * step;
                            double r2 = seaRadius * seaRadius - px * px - py * py;
                            float depth = 1000;   // beyond the planet's horizon: treat as sea (not drawn there anyway)
                            if (r2 > 0)
                            {
                                var dir = (east * px + north * py + anchorUp * Math.Sqrt(r2)).normalized;
                                double d = seaLevel - terrain.GetHeight(dir, cache);
                                height[y * Cells + x] = (float)Math.Max(0, -d);
                                depth = (float)Math.Max(d, -1);
                            }

                            pixels[y * Cells + x] = new Color(depth, 0, 0, 1);
                        }
                    }

                    var wake = Wake(pixels, height, windAngle, wakeScale, step);
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        pixels[i].g = (float)wake[i];
                    }

                    Distance(pixels, step);

                    lock (Lock)
                    {
                        _result = pixels;
                        _resultCenter = center;
                        _resultGeneration = generation;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Land mask failed: " + e.Message);
                }
                finally
                {
                    cache.ReturnToPool();
                    _working = false;
                }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Vind land mask" }.Start();
        }


        /// <summary>
        /// The whitecap anchor moved to a new frame: keep the built maps, shifted by the old anchor's position in the new frame
        /// (the frames' small rotation ignored), and rebuild; the new map then fades in. Throwing them away made coast effects
        /// and the land mask vanish and pop back from high altitude (user).
        /// </summary>
        public static void Shift(Vector2 delta, int anchorVersion)
        {
            _builtCenter += delta;
            _center += delta;
            _anchorVersion = anchorVersion;
            _generation++;
            _forceRebuild = true;
        }

        /// <summary>Distance to the nearest land cell, km (B; two-pass chamfer, at most 5000 km): how far offshore the sea is,
        /// for the leftover waves of the open ocean (NearWaves.WaveMinWind).</summary>
        private static void Distance(Color[] pixels, double cell)
        {
            int n = Cells;
            var d = new float[n * n];
            for (int i = 0; i < d.Length; i++)
            {
                d[i] = pixels[i].r < 0 ? 0 : 1e9f;
            }

            const float a = 1, b = 1.41421356f;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    float v = d[i];
                    if (x > 0) v = Math.Min(v, d[i - 1] + a);
                    if (y > 0)
                    {
                        v = Math.Min(v, d[i - n] + a);
                        if (x > 0) v = Math.Min(v, d[i - n - 1] + b);
                        if (x < n - 1) v = Math.Min(v, d[i - n + 1] + b);
                    }

                    d[i] = v;
                }
            }

            for (int y = n - 1; y >= 0; y--)
            {
                for (int x = n - 1; x >= 0; x--)
                {
                    int i = y * n + x;
                    float v = d[i];
                    if (x < n - 1) v = Math.Min(v, d[i + 1] + a);
                    if (y < n - 1)
                    {
                        v = Math.Min(v, d[i + n] + a);
                        if (x < n - 1) v = Math.Min(v, d[i + n + 1] + b);
                        if (x > 0) v = Math.Min(v, d[i + n - 1] + b);
                    }

                    d[i] = v;
                }
            }

            for (int i = 0; i < d.Length; i++)
            {
                pixels[i].b = (float)Math.Min(d[i] * cell / 1000, 5000);
            }
        }

        /// <summary>
        /// Island wind wakes for far away (G; beyond the 60 km coast map, user: no plumes behind islands seen from orbit), as the
        /// coast map's: per water cell 5 rays upwind over +-15 degrees; at the first land, strength = min(1, height / 150 m) and
        /// length = max(1 km, 50 x height) x wind scale (at most 100 km x wind scale), strength x (1 - distance / length)^2,
        /// averaged; smoothed (2 passes of 3 x 3).
        /// </summary>
        private static double[] Wake(Color[] pixels, float[] height, float windAngle, float wakeScale, double cell)
        {
            int n = Cells;
            var field = new double[n * n];
            double baseAngle = Math.Atan2(-Math.Sin(windAngle), -Math.Cos(windAngle));
            int maxSteps = (int)(100000 * wakeScale / cell) + 1;
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (pixels[i].r <= 0)
                    {
                        continue;
                    }

                    double sum = 0;
                    for (int r = -2; r <= 2; r++)
                    {
                        double a = baseAngle + r * 0.13, dx = Math.Cos(a), dy = Math.Sin(a), fx = x + 0.5, fy = y + 0.5;
                        for (int k = 1; k <= maxSteps; k++)
                        {
                            fx += dx;
                            fy += dy;
                            int qx = (int)fx, qy = (int)fy;
                            if (qx < 0 || qy < 0 || qx >= n || qy >= n)
                            {
                                break;
                            }

                            int q = qy * n + qx;
                            if (pixels[q].r <= 0)
                            {
                                double h = height[q];
                                int qx2 = (int)(fx + dx), qy2 = (int)(fy + dy);
                                if (qx2 >= 0 && qy2 >= 0 && qx2 < n && qy2 < n)
                                {
                                    h = Math.Max(h, height[qy2 * n + qx2]);
                                }

                                double length = Math.Min(Math.Max(1000, 50 * h), 100000) * wakeScale, dist = k * cell;
                                double t = Math.Max(0, 1 - dist / length);
                                sum += Math.Min(1, h / 150) * t * t;
                                break;
                            }
                        }
                    }

                    field[i] = sum / 5;
                }
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += field[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = field;
                field = smooth;
                smooth = swap;
            }

            return field;
        }

        public static void Clear()
        {
            _texture = null;
            _planet = null;
            _anchorVersion = -1;
        }
    }
}
