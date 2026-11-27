namespace Weather
{
    using System;
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Live wind waves (test; Advanced Settings > Stock water "Live waves"): two tileable surface normal maps made on the GPU
    /// every frame from a wind-driven wave spectrum (Tessendorf FFT ocean, LiveWaves.compute), drawn by Vind's sea layer as its
    /// wind sea (with the lee and fetch effects; in Juno's ripple slots they had none and outshone Vind's waves, user).
    /// Budget ~0.3 ms (user: barely any performance hit): 256 x 256 per tile, 2 x 8 FFT stages each, mip maps.
    /// The initial spectrum is made on the CPU only when the wind changes noticeably.
    /// Real-waves step 2 (Drafts/real-waves-plan.md): with heights wanted (for now only the "Live wave heights (debug)"
    /// view) a second FFT per tile gives height and sideways displacement maps, metres, scaled like the slopes.
    /// </summary>
    public static class LiveWaves
    {
        private const string ComputePath = "Assets/Scripts/Water/Shader/LiveWaves.compute";
        private const int N = 256;
        private static readonly Tile[] Tiles = { new Tile(), new Tile() };
        private static ComputeShader _cs;
        private static RenderTexture _a, _b, _c, _d;
        private static bool _failed, _loggedFormat, _checked;
        private static int _activeFrames;
        private static int _kSpectrum, _kRows, _kColumns, _kNormals, _kDisplace;
        private static float _nextStats;

        /// <summary>Heights are made only while something uses them (step 2: the debug view).</summary>
        public static bool HeightsWanted => WeatherSettings.Instance.LiveWaveDebug.Value == 1 || WeatherSettings.Instance.Waves3D.Value == 1;

        /// <summary>The live waves are drawn as the sea layer's wind sea (Live waves switch), not only computed for 3D waves.</summary>
        public static bool Shading => Active && WeatherSettings.Instance.LiveWaves.Value == 1;

        /// <summary>Height / sideways displacement map of tile 0 or 1 (x = Dx, y = height, z = Dz, metres), or null.</summary>
        public static RenderTexture Displacement(int index) => Active && HeightsWanted ? Tiles[index].Disp : null;

        /// <summary>Grey picture of tile 0 or 1's heights for the debug view, or null.</summary>
        public static RenderTexture HeightView(int index) => Active && HeightsWanted ? Tiles[index].View : null;

        /// <summary>Last read-back statistics of tile 0 or 1: significant height (4 x standard deviation), m; largest sideways
        /// shift, m; and the heights themselves (row by row) for sampling, or null before the first read-back.</summary>
        public static float Hs(int index) => Tiles[index].Hs;

        public static float MaxShift(int index) => Tiles[index].MaxShift;

        /// <summary>Height of tile 0 or 1 at anchor-frame position xy (m), from the last read-back (up to ~1 s old); 0 if none.</summary>
        public static float HeightAt(int index, Vector2 xy)
        {
            var tile = Tiles[index];
            var heights = tile.Heights;
            if (heights == null || tile.Length <= 0)
            {
                return 0;
            }

            int x = (int)Mathf.Repeat(Mathf.Floor(xy.x / tile.Length * N), N), y = (int)Mathf.Repeat(Mathf.Floor(xy.y / tile.Length * N), N);
            return heights[y * N + x];
        }

        /// <summary>The fine (0) and medium (1) normal maps, or null when off or not available.</summary>
        public static Texture Map(int index) => Shading ? Tiles[index].Normals : null;

        /// <summary>The fine (0) or medium (1) normal map whenever the live waves run (also for 3D waves only), else null.</summary>
        public static Texture Normals(int index) => Active ? Tiles[index].Normals : null;

        public static bool Active { get; private set; }

        /// <summary>World size of the fine (0) and medium (1) tile, m.</summary>
        public static float Length(int index) => Tiles[index].Length;

        /// <summary>Every frame while drawing the sea: makes both maps for the wind (speed m/s, angle rad in the tile axes).</summary>
        public static void Update(float windSpeed, float windAngle, Texture junoFine)
        {
            Active = false;
            if (_failed || (WeatherSettings.Instance.LiveWaves.Value != 1 && WeatherSettings.Instance.Waves3D.Value != 1) || !SystemInfo.supportsComputeShaders)
            {
                return;
            }

            try
            {
                if (_cs == null)
                {
                    _cs = Mod.Instance.ResourceLoader.LoadAsset<ComputeShader>(ComputePath);
                    if (_cs == null)
                    {
                        Fail("compute shader not found in the mod (" + ComputePath + ")");
                        return;
                    }

                    _kSpectrum = _cs.FindKernel("Spectrum");
                    _kRows = _cs.FindKernel("FftRows");
                    _kColumns = _cs.FindKernel("FftColumns");
                    _kNormals = _cs.FindKernel("Normals");
                    _kDisplace = _cs.FindKernel("Displace");
                    _a = Work("A");
                    _b = Work("B");
                }

                if (!_loggedFormat && junoFine != null)
                {
                    _loggedFormat = true;
                    Debug.Log(Mod.LogPrefix + "Live waves: Juno's ripple texture format " + (junoFine is Texture2D t2 ? t2.format.ToString() : junoFine.GetType().Name));
                }

                float u = Mathf.Max(windSpeed, 0.5f), size = WeatherSettings.Instance.LiveSize.Value / 100f;
                // Fine tile 40 m; medium tile grows with the wind (longer wind waves), 150-700 m; both times the size slider.
                Tiles[0].Make(40 * size, u, windAngle, 0.45f, 0.1f, 11);
                Tiles[1].Make(Mathf.Clamp(3 * u * u, 150, 700) * size, u, windAngle, 0.55f, 0.9f, 23);
                float time = Time.time;
                // Sampled by Vind's sea layer in the anchor frame (the spectrum is laid out along the wind there), so not turned.
                for (int i = 0; i < Tiles.Length; i++)
                {
                    Run(Tiles[i], time, false);
                }

                Active = true;
                if (HeightsWanted && Time.unscaledTime >= _nextStats)
                {
                    _nextStats = Time.unscaledTime + 1;
                    ReadStats();
                }

                if (!_checked && ++_activeFrames == 120)
                {
                    _checked = true;
                    Check(windSpeed);
                }
            }
            catch (Exception e)
            {
                Fail(e.ToString());
            }
        }

        public static void Release()
        {
            foreach (var tile in Tiles)
            {
                tile.Release();
            }

            foreach (var rt in new[] { _a, _b, _c, _d })
            {
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
            }

            _a = _b = _c = _d = null;
            _cs = null;
            Active = false;
        }

        /// <summary>Once, about 2 s after start: logs what the maps hold (flat = 128 in both slope channels), to check the GPU work.</summary>
        private static void Check(float windSpeed)
        {
            for (int i = 0; i < Tiles.Length; i++)
            {
                var tile = Tiles[i];
                int index = i;
                UnityEngine.Rendering.AsyncGPUReadback.Request(tile.Normals, 0, request =>
                {
                    if (request.hasError)
                    {
                        Debug.LogWarning(Mod.LogPrefix + "Live waves check: readback failed.");
                        return;
                    }

                    var data = request.GetData<Color32>();
                    int minG = 255, maxG = 0, minA = 255, maxA = 0;
                    foreach (var c in data)
                    {
                        minG = Math.Min(minG, c.g);
                        maxG = Math.Max(maxG, c.g);
                        minA = Math.Min(minA, c.a);
                        maxA = Math.Max(maxA, c.a);
                    }

                    Debug.Log(Mod.LogPrefix + "Live waves check, " + (index == 0 ? "fine" : "medium") + " tile " + tile.Length.ToString("0") + " m at " + windSpeed.ToString("0.0")
                        + " m/s: north slope " + minG + "-" + maxG + ", east slope " + minA + "-" + maxA + " (128 = flat), scale " + tile.SlopeScale.ToString("G3") + ".");
                });
            }
        }

        // Once a second while heights are wanted: reads both height maps back (asynchronous, no stall) for the debug numbers.
        private static void ReadStats()
        {
            foreach (var tile in Tiles)
            {
                var t = tile;
                if (t.Disp == null)
                {
                    continue;
                }

                UnityEngine.Rendering.AsyncGPUReadback.Request(t.Disp, 0, TextureFormat.RGBAFloat, request =>
                {
                    if (request.hasError)
                    {
                        return;
                    }

                    var data = request.GetData<Vector4>();
                    var heights = t.Heights != null && t.Heights.Length == data.Length ? t.Heights : new float[data.Length];
                    double sum = 0, sum2 = 0;
                    float shift = 0;
                    for (int i = 0; i < data.Length; i++)
                    {
                        var v = data[i];
                        heights[i] = v.y;
                        sum += v.y;
                        sum2 += v.y * v.y;
                        shift = Mathf.Max(shift, Mathf.Sqrt(v.x * v.x + v.z * v.z));
                    }

                    double mean = sum / data.Length;
                    t.Hs = (float)(4 * Math.Sqrt(Math.Max(sum2 / data.Length - mean * mean, 0)));
                    t.MaxShift = shift;
                    t.Heights = heights;
                });
            }
        }

        private static void Fail(string why)
        {
            _failed = true;
            Active = false;
            Debug.LogWarning(Mod.LogPrefix + "Live waves switched off: " + why);
        }

        private static RenderTexture Work(string name)
        {
            var rt = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBFloat) { enableRandomWrite = true, name = "Vind live waves " + name, hideFlags = HideFlags.DontSave };
            rt.Create();
            return rt;
        }

        private static void Run(Tile tile, float time, bool rotate)
        {
            int groups = N / 8;
            _cs.SetInt("_N", N);
            _cs.SetFloat("_Length", tile.Length);
            _cs.SetFloat("_Time", time);
            _cs.SetTexture(_kSpectrum, "_H0", tile.H0);
            bool heights = HeightsWanted;
            if (heights)
            {
                if (_c == null)
                {
                    _c = Work("C");
                    _d = Work("D");
                }

                tile.MakeHeightMaps();
            }

            _cs.SetTexture(_kSpectrum, "_Out", _a);
            _cs.SetTexture(_kSpectrum, "_Out2", heights ? _c : _b);   // _b is overwritten by the first FFT stage anyway
            _cs.Dispatch(_kSpectrum, groups, groups, 1);

            var src = Fft(_a, _b);

            _cs.SetInt("_Rotate", rotate ? 1 : 0);
            _cs.SetFloat("_SlopeScale", tile.SlopeScale * WeatherSettings.Instance.LiveStrength.Value / 100f);
            _cs.SetTexture(_kNormals, "_In", src);
            _cs.SetTexture(_kNormals, "_Out", tile.Normals);
            _cs.Dispatch(_kNormals, groups, groups, 1);
            tile.Normals.GenerateMips();

            if (heights)
            {
                var src2 = Fft(_c, _d);
                _cs.SetFloat("_SlopeScale", tile.HeightScale);   // own scale: physical, not by the strength or size slider
                _cs.SetFloat("_ViewRange", Mathf.Max(tile.Hs * 0.75f, 0.05f));
                _cs.SetTexture(_kDisplace, "_In", src2);
                _cs.SetTexture(_kDisplace, "_Out", tile.Disp);
                _cs.SetTexture(_kDisplace, "_Out2", tile.View);
                _cs.Dispatch(_kDisplace, groups, groups, 1);
            }
        }

        // 2 x log2(N) Stockham stages (rows, then columns) ping-ponging between two work textures; returns the one holding the result.
        private static RenderTexture Fft(RenderTexture src, RenderTexture dst)
        {
            int groups = N / 8;
            for (int pass = 0; pass < 2; pass++)
            {
                int kernel = pass == 0 ? _kRows : _kColumns;
                for (int ns = 1; ns < N; ns *= 2)
                {
                    _cs.SetInt("_Ns", ns);
                    _cs.SetTexture(kernel, "_In", src);
                    _cs.SetTexture(kernel, "_Out", dst);
                    _cs.Dispatch(kernel, pass == 0 ? N / 16 : groups, pass == 0 ? groups : N / 16, 1);
                    var swap = src;
                    src = dst;
                    dst = swap;
                }
            }

            return src;
        }

        private sealed class Tile
        {
            public RenderTexture Normals, Disp, View;
            public Texture2D H0;
            public float Length, SlopeScale, HeightScale, Hs, MaxShift;
            public float[] Heights;

            public void MakeHeightMaps()
            {
                if (Disp == null)
                {
                    Disp = new RenderTexture(N, N, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                    {
                        enableRandomWrite = true,
                        wrapMode = TextureWrapMode.Repeat,
                        filterMode = FilterMode.Bilinear,
                        name = "Vind live waves heights",
                        hideFlags = HideFlags.DontSave,
                    };
                    Disp.Create();
                }

                if (View == null)
                {
                    View = new RenderTexture(N, N, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        enableRandomWrite = true,
                        name = "Vind live waves height view",
                        hideFlags = HideFlags.DontSave,
                    };
                    View.Create();
                }
            }
            private float _speed = -1, _angle, _share, _heightShare;

            /// <summary>Makes the initial spectrum when the wind changed noticeably (Phillips spectrum, wind-aligned).</summary>
            public void Make(float length, float speed, float angle, float share, float heightShare, int seed)
            {
                if (Normals == null)
                {
                    Normals = new RenderTexture(N, N, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        enableRandomWrite = true,
                        useMipMap = true,
                        autoGenerateMips = false,
                        wrapMode = TextureWrapMode.Repeat,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 4,
                        name = "Vind live waves normals",
                        hideFlags = HideFlags.DontSave,
                    };
                    Normals.Create();
                }

                if (H0 != null && Mathf.Abs(speed - _speed) < 0.5f && Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _angle * Mathf.Rad2Deg)) < 5 && share == _share && heightShare == _heightShare && length == Length)
                {
                    return;
                }

                _speed = speed;
                _angle = angle;
                _share = share;
                _heightShare = heightShare;
                Length = length;
                var random = new System.Random(seed);
                double g = 9.81, lw = Math.Min(speed * speed / g, length / 6), small = length / N * 0.5;
                double wx = Math.Cos(angle), wy = Math.Sin(angle);
                var h = new Vector2[N * N];
                double meanSquareSlope = 0, meanSquareHeight = 0;
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++)
                    {
                        double mx = x < N / 2 ? x : x - N, my = y < N / 2 ? y : y - N;
                        double kx = 2 * Math.PI * mx / length, ky = 2 * Math.PI * my / length, k = Math.Sqrt(kx * kx + ky * ky);
                        double p = 0;
                        if (k > 1e-6)
                        {
                            double kw = (kx * wx + ky * wy) / k;
                            // Narrow spread (cos^4) and nothing against the wind: cos^2 with 7 % backwards gave no visible
                            // wave direction (user: mottled, smoke-like glitter).
                            p = kw > 0 ? Math.Exp(-1 / (k * lw * k * lw)) / (k * k * k * k) * Math.Pow(kw, 4) * Math.Exp(-k * k * small * small) : 0;
                        }

                        double s = Math.Sqrt(p / 2);
                        double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
                        double r = Math.Sqrt(-2 * Math.Log(u1)), a = 2 * Math.PI * u2;
                        h[y * N + x] = new Vector2((float)(r * Math.Cos(a) * s), (float)(r * Math.Sin(a) * s));
                        meanSquareSlope += 2 * p * k * k;
                        meanSquareHeight += 2 * p;
                    }
                }

                var pixels = new Color[N * N];
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++)
                    {
                        var a = h[y * N + x];
                        var b = h[((N - y) % N) * N + (N - x) % N];
                        pixels[y * N + x] = new Color(a.x, a.y, b.x, -b.y);
                    }
                }

                if (H0 == null)
                {
                    H0 = new Texture2D(N, N, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, name = "Vind live waves h0", hideFlags = HideFlags.DontSave };
                }

                H0.SetPixels(pixels);
                H0.Apply(false, false);

                // Mean square slope of the real sea at this wind (Cox-Munk), this tile's share of it.
                double target = (0.003 + 0.00512 * speed) * share;
                SlopeScale = (float)Math.Sqrt(target / Math.Max(meanSquareSlope, 1e-30));

                // Heights scaled on their own: scaled like the slopes they grew with the tile size (400 %: Hs 2.5 m against
                // 1.14 m fully grown at 7.3 m/s, user's debug panel). Target: the fully grown wind sea, Hs = 0.21 u^2 / g
                // (Pierson-Moskowitz), split over the tiles by heightShare (variances add: 10 % fine, 90 % medium, where
                // the long, high waves are). The lee and fetch will scale it by place later (step 3).
                double hs = 0.21 * speed * speed / g;
                HeightScale = (float)Math.Sqrt(hs * hs / 16 * heightShare / Math.Max(meanSquareHeight, 1e-30));
            }

            public void Release()
            {
                if (Normals != null)
                {
                    Normals.Release();
                    UnityEngine.Object.Destroy(Normals);
                    Normals = null;
                }

                if (H0 != null)
                {
                    UnityEngine.Object.Destroy(H0);
                    H0 = null;
                }

                foreach (var rt in new[] { Disp, View })
                {
                    if (rt != null)
                    {
                        rt.Release();
                        UnityEngine.Object.Destroy(rt);
                    }
                }

                Disp = View = null;
                Heights = null;
                Hs = MaxShift = 0;

                _speed = -1;
            }
        }
    }
}
