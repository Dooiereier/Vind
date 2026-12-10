namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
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
        // Fine 40 m, medium 150-700 m, small 8 m (normals only, near the camera: the finest ripples, user 92). The medium tile is
        // 512 x 512 (1.4 m texels at 700 m): at 256 its 2.7 m texels showed as square mottling near the camera and it held no
        // waves under ~11 m, so crests stayed round (user, 95 / 96).
        private static readonly Tile[] Tiles = { new Tile(N), new Tile(512), new Tile(N) };
        private static readonly Dictionary<int, RenderTexture[]> WorkSets = new Dictionary<int, RenderTexture[]>();
        public const float SmallLength = 8;    // m at Live wave size 100 %
        public const float MediumLength = 500; // m at Live wave size 100 % (1 m texels on 512)
        // m at 100 %: the fine tile holds only waves shorter than this; the medium tile (1 m texels) has the longer ones. With
        // them, the 40 m tile's spectrum peak (capped near 59 m, longer than the tile) piled ~70 % of its height into its two
        // longest waves (40 m along the wind, 28 m at 45 degrees): a regular herringbone lattice at any wind (user, 106 / 107).
        public const float FineCut = 13;
        private const float BlendSeconds = 2;  // a rebuilt spectrum fades in over this
        private static readonly int[] FoamBins = new int[256];
        private const float FoamDecaySeconds = 3;   // e-folding time of the lasting foam (whitecap residue)
        private static ComputeShader _cs;
        private static RenderTexture _far;   // still copy of the fine tile's normals (FarNormals)
        private static bool _farStale = true;
        private static bool _failed, _loggedFormat, _checked;
        private static int _activeFrames;
        private static int _kSpectrum, _kRows, _kColumns, _kNormals, _kDisplace, _kFoam;
        private static float _nextFoamRead;
        private static int _foamSample;
        private static float _nextStats;

        /// <summary>Heights are made only while something uses them (step 2: the debug view).</summary>
        public static bool HeightsWanted => WeatherSettings.Instance.LiveWaveDebug.Value == 1 || NearWaves.Wanted;

        /// <summary>The live waves are drawn as the sea layer's wind sea (Live waves switch), not only computed for 3D waves.</summary>
        public static bool Shading => Active && WeatherSettings.Instance.LiveWaves.Value == 1;

        /// <summary>Height / sideways displacement map of tile 0 or 1 (x = Dx, y = height, z = Dz, metres), or null.</summary>
        public static RenderTexture Displacement(int index) => Active && HeightsWanted ? Tiles[index].Disp : null;

        /// <summary>The 3D water draws each of the fine / medium tiles twice, the second copy turned and 1.37x larger
        /// (VindWindTile). Waves 1.37x longer travel sqrt(1.37)x faster, so the copy's maps run on its own clock (read from the
        /// first copy's maps it ran 17 % fast, user). Same spectrum (its long half: half-resolution maps, ~0.8 ms at full), same rebuilds; own time.</summary>
        public const float CopyScale = 1.37f;

        /// <summary>Whether the copies' own maps are made (test switch "Correct copy speed", with the 3D water).</summary>
        public static bool CopyOn => HeightsWanted && WeatherSettings.Instance.CopyTiming.Value == 1;

        /// <summary>The turned copy's maps (falls back to the tile's own while not made yet).</summary>
        public static RenderTexture DisplacementCopy(int index) => Active && HeightsWanted ? (Tiles[index].Copy?.Disp ?? Tiles[index].Disp) : null;

        public static Texture NormalsCopy(int index) => Active ? (Tiles[index].Copy?.Normals ?? Tiles[index].Normals) : null;

        public static Texture FoamMapCopy(int index) => Active && HeightsWanted ? (Tiles[index].Copy?.FoamNow ?? Tiles[index].FoamNow) : null;

        /// <summary>Grey picture of tile 0 or 1's heights for the debug view, or null.</summary>
        public static RenderTexture HeightView(int index) => Active && HeightsWanted ? Tiles[index].View : null;

        /// <summary>Last read-back statistics of tile 0 or 1: significant height (4 x standard deviation), m; largest sideways
        /// shift, m; and the heights themselves (row by row) for sampling, or null before the first read-back.</summary>
        public static float Hs(int index) => Tiles[index].Hs;

        public static float MaxShift(int index) => Tiles[index].MaxShift;

        /// <summary>Wind the live waves' spectrum was made for, m/s (its heights are scaled to it); fallback when not made.</summary>
        /// <summary>Ripple slopes (normal maps) at the real wind's roughness against the wave wind's (1 in wind, ~0.5 at calm).</summary>
        public static float RoughFactor { get; private set; } = 1;

        /// <summary>How far the real wind supports short ripples: 0 at calm, 1 from 3 m/s (smoothstep).</summary>
        public static float Calm(float windSpeed) => Mathf.SmoothStep(0, 1, Mathf.Clamp01(windSpeed / 3f));

        /// <summary>The live waves' own clock, s: game time run at 0.5-1x by the real wind with "Calm sea look" on (WaveSpeed),
        /// added up per frame so a speed change makes no jump. Both copies and the boat probes (they read these maps) follow it;
        /// the swell keeps true time.</summary>
        public static double WaveClock { get; private set; }

        /// <summary>Calm sea look: 0.5x at 0 real wind, true speed from 3 m/s (the leftover waves' short crests changed shape
        /// in ~1 s and the calm sea looked to boil, user 2026-12-09).</summary>
        public static float WaveSpeed(float windSpeed) => WeatherSettings.Instance.RippleFade.Value == 1 ? Mathf.Lerp(0.5f, 1, Calm(windSpeed)) : 1;

        public static float SpectrumWind(float fallback) => Tiles[1].Speed > 0 ? Tiles[1].Speed : fallback;

        /// <summary>Share of the wind sea's height variance (Hs^2) in the medium tile (the rest in the fine tile).</summary>
        public static float MediumShare => Tiles[1].HeightShare > 0 ? Tiles[1].HeightShare : 0.9f;

        /// <summary>
        /// Share of the sea's height variance in waves shorter than fineLength (m): Pierson-Moskowitz, deep water,
        /// 1 - exp(-1.25 (wp / w)^4), wp = 0.877 g / u; u: the peak's wind (WindSea.PeakWind), so a young sea's split follows its peak. A fixed 10 % made the 40 m tile ~2x too high in strong wind (real
        /// share ~2 % at 20 m/s: lumpy sea, folding crests, user 47-49) and too low in light wind (~65 % at 7 m/s).
        /// </summary>
        public static float FineShare(float speed, float fineLength)
        {
            double g = 9.81, wp = 0.877 * g / Math.Max(speed, 0.1), wf = Math.Sqrt(2 * Math.PI * g / Math.Max(fineLength, 1));
            double r = wp / wf;
            return Mathf.Clamp((float)(1 - Math.Exp(-1.25 * r * r * r * r)), 0.02f, 0.8f);
        }

        /// <summary>Height of tile 0 or 1 at anchor-frame position xy (m), from the last read-back (up to ~1 s old); 0 if none.</summary>
        public static float HeightAt(int index, Vector2 xy)
        {
            var tile = Tiles[index];
            var heights = tile.Heights;
            if (heights == null || tile.Length <= 0)
            {
                return 0;
            }

            int n = tile.Size;
            int x = (int)Mathf.Repeat(Mathf.Floor(xy.x / tile.Length * n), n), y = (int)Mathf.Repeat(Mathf.Floor(xy.y / tile.Length * n), n);
            return heights[y * n + x];
        }

        /// <summary>The fine (0) and medium (1) normal maps, or null when off or not available.</summary>
        public static Texture Map(int index) => Shading ? Tiles[index].Normals : null;

        /// <summary>The fine (0) or medium (1) normal map whenever the live waves run (also for 3D waves only), else null.</summary>
        public static Texture Normals(int index) => Active ? Tiles[index].Normals : null;

        /// <summary>Lasting foam of the fine (0) / medium (1) tile, or null: r = foam left where crests broke (fading over a few
        /// seconds), g = breaking now (g > 0.5 covers the bright caps' share, r > FoamLevel the lace's share).</summary>
        public static Texture FoamMap(int index) => Active && HeightsWanted ? Tiles[index].FoamNow : null;

        /// <summary>Level of the lasting foam (r) that leaves the tile's whitecap share above it (UpdateFoam).</summary>
        public static float FoamLevel(int index) => Tiles[index].FoamLevel;

        public static bool Active { get; private set; }

        /// <summary>A still copy of the fine tile's normal map (renewed when the wind changes the spectrum), for the 3D waves' far
        /// wave texture: the live tile, enlarged there many times, changed far too fast; the copy is slid at wind-wave speed.</summary>
        public static Texture FarNormals => Active ? _far : null;

        /// <summary>World size of the fine (0) and medium (1) tile, m.</summary>
        public static float Length(int index) => Tiles[index].Length;

        /// <summary>Every frame while drawing the sea: makes both maps for the wind (speed m/s, angle rad in the tile axes).</summary>
        public static void Update(float windSpeed, float windAngle, Texture junoFine)
        {
            long t0 = VindTiming.Now;
            try
            {
                UpdateMaps(windSpeed, windAngle, junoFine);
            }
            finally
            {
                VindTiming.LiveTicks += VindTiming.Now - t0;
            }
        }

        private static void UpdateMaps(float windSpeed, float windAngle, Texture junoFine)
        {
            Active = false;
            if (_failed || (WeatherSettings.Instance.LiveWaves.Value != 1 && !NearWaves.Wanted) || !SystemInfo.supportsComputeShaders)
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
                    _kFoam = _cs.FindKernel("Foam");
                }

                if (!_loggedFormat && junoFine != null)
                {
                    _loggedFormat = true;
                    Debug.Log(Mod.LogPrefix + "Live waves: Juno's ripple texture format " + (junoFine is Texture2D t2 ? t2.format.ToString() : junoFine.GetType().Name));
                }

                float u = NearWaves.WaveWind(windSpeed, NearWaves.WaveMinWind), size = WeatherSettings.Instance.LiveSize.Value / 100f;   // with the leftover waves here
                // Growth law (WindSea): peak length and height from the wave wind and the fetch at the camera.
                float fetch = NearWaves.WaveFetch, peak = WindSea.PeakWind(u, fetch, windSpeed), hs = WindSea.Hs(u, fetch, windSpeed);
                // Ripples follow the real wind (they die within seconds when it drops; the leftover waves keep their heights):
                // Cox-Munk mean square slope at the real wind against the spectrum's (user: calm sea not glassy, 121 / 122).
                RoughFactor = Mathf.Sqrt((0.003f + 0.00512f * Mathf.Max(windSpeed, 0)) / (0.003f + 0.00512f * u));
                // Calm sea look (test switch, on by default): the leftover spectrum's short waves are kept at half their energy
                // at 0 wind (Build, support 0.5-1); the ripple slopes stay at the Cox-Munk ratio above (~50 % at 0 wind). Removing
                // them (slopes ~10 %) left the calm sea far too glassy (user); the slower clock (WaveSpeed) calms it instead.
                float calm = WeatherSettings.Instance.RippleFade.Value == 1 ? Mathf.Lerp(0.5f, 1, Calm(windSpeed)) : 1;
                // Fine tile 40 m; medium tile grows with the wind (longer wind waves), 150-700 m; both times the size slider.
                _farStale |= Tiles[0].Make(40 * size, u, peak, hs, windAngle, 0.45f, FineCut * size, true, 11, FineCut * size, calm);
                // Fixed size (was 3 u^2, 150-700 m): every rebuild at a new wind rescaled the whole pattern, so the sea visibly jumped
                // ("reframing", user); at a fixed size a rebuild only changes the waves' heights, blended in over 2 s (Run).
                Tiles[1].Make(MediumLength * size, u, peak, hs, windAngle, 0.55f, FineCut * size, false, 23, 0, calm);
                // Small tile: only the ripples shorter than the fine tile shows (~4 of its texels), as a further 15 % of the slope.
                Tiles[2].Make(SmallLength * size, u, peak, hs, windAngle, 0.15f, FineCut * size, false, 37, 4 * 40 * size / N, calm);
                WaveClock += Time.deltaTime * WaveSpeed(windSpeed);
                float time = (float)WaveClock;   // as Time.time was: unwrapped, so no jump
                // Sampled by Vind's sea layer in the anchor frame (the spectrum is laid out along the wind there), so not turned.
                for (int i = 0; i < Tiles.Length; i++)
                {
                    Run(Tiles[i], time, false, i < 2);
                    if (i < 2 && !CopyOn && Tiles[i].Copy != null)
                    {
                        Tiles[i].Copy.Release();   // test switch off: no copy maps at all (their GPU work and memory)
                        Tiles[i].Copy = null;
                    }
                    else if (i < 2 && CopyOn && Tiles[i].H0Half != null)
                    {
                        Tiles[i].Copy = Tiles[i].Copy ?? new Tile(Tiles[i].Size / 2);   // half resolution (user: ~0.8 ms at full)
                        Tiles[i].Copy.MakeNormals();
                        Run(Tiles[i], time / Mathf.Sqrt(CopyScale), false, true, Tiles[i].Copy);
                    }
                }

                UpdateFoam();

                if (_farStale)
                {
                    _farStale = false;
                    CopyFar();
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

            _nextFoamRead = 0;

            foreach (var set in WorkSets.Values)
            {
                foreach (var rt in set)
                {
                    if (rt != null)
                    {
                        rt.Release();
                        UnityEngine.Object.Destroy(rt);
                    }
                }
            }

            WorkSets.Clear();

            if (_far != null)
            {
                _far.Release();
                UnityEngine.Object.Destroy(_far);
                _far = null;
            }

            _farStale = true;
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

                    Debug.Log(Mod.LogPrefix + "Live waves check, " + (index == 0 ? "fine" : index == 1 ? "medium" : "small") + " tile " + tile.Length.ToString("0") + " m at " + windSpeed.ToString("0.0")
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

        // The fine tile's normals as they are now (all mip levels) into the still copy.
        private static void CopyFar()
        {
            var src = Tiles[0].Normals;
            if (src == null)
            {
                return;
            }

            if (_far == null)
            {
                _far = new RenderTexture(N, N, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                {
                    useMipMap = true,
                    autoGenerateMips = false,
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4,
                    name = "Vind live waves far normals",
                    hideFlags = HideFlags.DontSave,
                };
                _far.Create();
            }

            if (SystemInfo.copyTextureSupport != UnityEngine.Rendering.CopyTextureSupport.None)
            {
                Graphics.CopyTexture(src, _far);
            }
            else
            {
                Graphics.Blit(src, _far);
                _far.GenerateMips();
            }
        }

        // FFT work textures per map size: a, b (slopes), c, d (heights, made when first wanted).
        private static RenderTexture[] Work(int n, bool heights)
        {
            if (!WorkSets.TryGetValue(n, out var set))
            {
                set = new RenderTexture[4];
                WorkSets[n] = set;
            }

            for (int i = 0; i < (heights ? 4 : 2); i++)
            {
                if (set[i] == null)
                {
                    set[i] = new RenderTexture(n, n, 0, RenderTextureFormat.ARGBFloat) { enableRandomWrite = true, name = "Vind live waves work " + n + "/" + i, hideFlags = HideFlags.DontSave };
                    set[i].Create();
                }
            }

            return set;
        }

        private static void Run(Tile tile, float time, bool rotate, bool withHeights, Tile output = null)
        {
            var o = output ?? tile;   // the turned copy: the tile's spectrum (its long half) and scales, its own maps
            bool half = o != tile;
            int n = o.Size, groups = n / 8;
            _cs.SetInt("_N", n);
            _cs.SetFloat("_Length", tile.Length);
            _cs.SetFloat("_Time", time);
            var h0 = half ? tile.H0Half : tile.H0;
            _cs.SetTexture(_kSpectrum, "_H0", h0);
            // The previous spectrum, faded out over BlendSeconds after a rebuild (same wave numbers and phases at the fixed size,
            // so only heights change), its scales relative to the new ones.
            bool blending = tile.H0Prev != null && Time.time - tile.BlendStart < BlendSeconds;
            _cs.SetTexture(_kSpectrum, "_H0Prev", blending ? (half ? tile.H0HalfPrev : tile.H0Prev) : h0);
            _cs.SetFloat("_H0Blend", blending ? Mathf.Clamp01((Time.time - tile.BlendStart) / BlendSeconds) : 1);
            _cs.SetFloat("_H0RatioS", blending ? tile.PrevSlopeScale / Mathf.Max(tile.SlopeScale, 1e-12f) : 1);
            _cs.SetFloat("_H0RatioH", blending ? tile.PrevHeightScale / Mathf.Max(tile.HeightScale, 1e-12f) : 1);
            bool heights = HeightsWanted && withHeights;
            var w = Work(n, heights);
            if (heights)
            {
                o.MakeHeightMaps();
            }

            _cs.SetTexture(_kSpectrum, "_Out", w[0]);
            _cs.SetTexture(_kSpectrum, "_Out2", heights ? w[2] : w[1]);   // w[1] is overwritten by the first FFT stage anyway
            _cs.Dispatch(_kSpectrum, groups, groups, 1);

            var src = Fft(w[0], w[1], n);

            _cs.SetInt("_Rotate", rotate ? 1 : 0);
            _cs.SetFloat("_SlopeScale", tile.SlopeScale * RoughFactor * WeatherSettings.Instance.LiveStrength.Value / 100f);
            _cs.SetTexture(_kNormals, "_In", src);
            _cs.SetTexture(_kNormals, "_Out", o.Normals);
            _cs.Dispatch(_kNormals, groups, groups, 1);
            o.Normals.GenerateMips();

            if (heights)
            {
                var src2 = Fft(w[2], w[3], n);
                _cs.SetFloat("_SlopeScale", tile.HeightScale * WeatherSettings.Instance.LiveStrength.Value / 100f);   // physical x the Wind wave strength slider (not the size slider)
                _cs.SetFloat("_ViewRange", Mathf.Max(tile.Hs * 0.75f, 0.05f));
                _cs.SetTexture(_kDisplace, "_In", src2);
                _cs.SetTexture(_kDisplace, "_Out", o.Disp);
                _cs.SetTexture(_kDisplace, "_Out2", o.View);
                _cs.Dispatch(_kDisplace, groups, groups, 1);
            }
        }

        // Lasting foam (user, 92: foam that builds up on breaking crests and lingers): where a tile's surface is squeezed by its
        // sideways movement (Jacobian below a level) foam is made; elsewhere it fades by e every FoamDecaySeconds. The foam
        // stays where the crest broke while the waves move on, so it trails behind them. From a readback (4 a second): the
        // level is steered so that breaking now (g > 0.5) covers the bright caps' third of the whitecap share x this tile's
        // share of the wave height, and FoamLevel is set so the lasting foam above it covers 40 % of it (the near water's
        // lace covers the rest of the faint foam; its bright caps stay noise-placed).
        private static void UpdateFoam()
        {
            if (!HeightsWanted)
            {
                return;
            }

            float decay = Mathf.Exp(-Time.deltaTime / FoamDecaySeconds);
            // Not while the game stands still (paused: the levels kept moving on real time, so foam flecks popped 4 x a second, user).
            bool read = Time.unscaledTime >= _nextFoamRead && Time.deltaTime > 0;
            if (read)
            {
                _nextFoamRead = Time.unscaledTime + 0.25f;
            }

            for (int i = 0; i < 2; i++)
            {
                var tile = Tiles[i];
                int groups = tile.Size / 8;
                if (tile.Disp == null)
                {
                    continue;
                }

                tile.MakeFoamMaps();
                float target = NearWaves.CapShare * tile.HeightShare;
                _cs.SetInt("_N", tile.Size);
                _cs.SetFloat("_Length", tile.Length);
                _cs.SetFloat("_Choppy", NearWaves.ChoppyShare);
                _cs.SetFloat("_FoamBias", target > 1e-5f ? tile.FoamBias : -10);
                _cs.SetFloat("_FoamDecay", decay);
                _cs.SetTexture(_kFoam, "_In", tile.Disp);
                _cs.SetTexture(_kFoam, "_FoamPrev", tile.FoamNow);
                _cs.SetTexture(_kFoam, "_FoamOut", tile.FoamNext);
                _cs.Dispatch(_kFoam, groups, groups, 1);
                var swap = tile.FoamNow;
                tile.FoamNow = tile.FoamNext;
                tile.FoamNext = swap;
                var copy = tile.Copy;
                if (copy?.Disp != null)
                {
                    // The turned copy's own foam, from its own heights at the same level (no readback: it shares the steering).
                    copy.MakeFoamMaps();
                    _cs.SetInt("_N", copy.Size);
                    _cs.SetTexture(_kFoam, "_In", copy.Disp);
                    _cs.SetTexture(_kFoam, "_FoamPrev", copy.FoamNow);
                    _cs.SetTexture(_kFoam, "_FoamOut", copy.FoamNext);
                    _cs.Dispatch(_kFoam, copy.Size / 8, copy.Size / 8, 1);
                    var swapCopy = copy.FoamNow;
                    copy.FoamNow = copy.FoamNext;
                    copy.FoamNext = swapCopy;
                }
                if (read && target > 1e-5f)
                {
                    var t = tile;
                    // A 128 x 128 sample at a moving place (a whole 512 map 4 x a second was 4 MB and a 262k-step loop on the
                    // main thread each time).
                    int part = 128, cells = tile.Size / part;
                    _foamSample++;
                    int ox = _foamSample % cells * part, oy = _foamSample / cells % cells * part;
                    UnityEngine.Rendering.AsyncGPUReadback.Request(tile.FoamNow, 0, ox, part, oy, part, 0, 1, TextureFormat.RGBAFloat, request =>
                    {
                        if (request.hasError)
                        {
                            return;
                        }

                        var data = request.GetData<Vector4>();
                        var bins = FoamBins;
                        Array.Clear(bins, 0, bins.Length);
                        int fresh = 0;
                        for (int k = 0; k < data.Length; k++)
                        {
                            fresh += data[k].y > 0.5f ? 1 : 0;
                            bins[Mathf.Clamp((int)(data[k].x * 256), 0, 255)]++;
                        }

                        float goal = NearWaves.CapShare * t.HeightShare;
                        if (goal > 1e-5f)
                        {
                            // Smoothed over several samples (each a different 128 x 128 part): stepping on each one made the foam
                            // pop (user, pause video).
                            t.FreshCover = Mathf.Lerp(t.FreshCover < 0 ? (float)fresh / data.Length : t.FreshCover, (float)fresh / data.Length, 0.2f);
                            float cover = Mathf.Max(t.FreshCover, 1e-5f);
                            t.FoamBias = Mathf.Clamp(t.FoamBias + 0.015f * Mathf.Clamp(Mathf.Log(0.35f * goal / cover), -2, 2), -2, 2);
                            int above = 0, b = 255;
                            for (; b > 0 && above < 0.4f * goal * data.Length; b--)
                            {
                                above += bins[b];
                            }

                            t.FoamLevel = Mathf.Lerp(t.FoamLevel, Mathf.Clamp((b + 1) / 256f, 0.02f, 0.95f), 0.15f);
                        }
                    });
                }
            }
        }

        // 2 x log2(N) Stockham stages (rows, then columns) ping-ponging between two work textures; returns the one holding the result.
        private static RenderTexture Fft(RenderTexture src, RenderTexture dst, int n)
        {
            int groups = n / 8;
            for (int pass = 0; pass < 2; pass++)
            {
                int kernel = pass == 0 ? _kRows : _kColumns;
                for (int ns = 1; ns < n; ns *= 2)
                {
                    _cs.SetInt("_Ns", ns);
                    _cs.SetTexture(kernel, "_In", src);
                    _cs.SetTexture(kernel, "_Out", dst);
                    _cs.Dispatch(kernel, pass == 0 ? n / 16 : groups, pass == 0 ? groups : n / 16, 1);
                    var swap = src;
                    src = dst;
                    dst = swap;
                }
            }

            return src;
        }

        private sealed class Tile
        {
            public readonly int Size;   // texels per side
            public RenderTexture Normals, Disp, View, FoamNow, FoamNext;
            public Tile Copy;   // the turned 1.37x copy's maps (fine / medium tiles, with the 3D water; CopyScale)

            public Tile(int size)
            {
                Size = size;
            }
            public float FoamBias = 0.3f;   // Jacobian below which foam is made (steered to the bright caps' share)
            public float FoamLevel = 0.5f;  // lasting foam level that leaves the whole whitecap share above it

            public void MakeFoamMaps()
            {
                if (FoamNow != null)
                {
                    return;
                }

                RenderTexture NewMap(string name)
                {
                    var rt = new RenderTexture(Size, Size, 0, RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear)
                    {
                        enableRandomWrite = true,
                        wrapMode = TextureWrapMode.Repeat,
                        filterMode = FilterMode.Bilinear,
                        name = "Vind live waves foam " + name,
                        hideFlags = HideFlags.DontSave,
                    };
                    rt.Create();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    GL.Clear(false, true, Color.clear);
                    RenderTexture.active = prev;
                    return rt;
                }

                FoamNow = NewMap("A");
                FoamNext = NewMap("B");
            }
            public Texture2D H0, H0Prev;
            public Texture2D H0Half, H0HalfPrev;   // the spectrum's long half (|k| below half the tile's limit), for the turned copy
            private Color[] _halfPixels;
            public float Length, SlopeScale, HeightScale, Hs, MaxShift, HeightShare;
            public float PrevSlopeScale, PrevHeightScale, BlendStart = -100, FreshCover = -1;
            private Vector2[] _hBuffer;      // reused by every build (new arrays each rebuild made memory clean-up pauses)
            private Color[] _pixelBuffer;
            public float[] Heights;

            public void MakeHeightMaps()
            {
                if (Disp == null)
                {
                    Disp = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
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
                    View = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        enableRandomWrite = true,
                        name = "Vind live waves height view",
                        hideFlags = HideFlags.DontSave,
                    };
                    View.Create();
                }
            }
            private float _speed = -1, _angle, _share, _fineLength, _support = -1, _peak = -1, _hs = -1;

            public float Speed => _speed;

            /// <summary>The normal map (mipmapped), made once.</summary>
            public void MakeNormals()
            {
                if (Normals == null)
                {
                    Normals = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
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
            }

            /// <summary>Makes the initial spectrum when the wind changed noticeably (Phillips spectrum, wind-aligned); true if it did.
            /// fineLength, fineTile: the longest waves the fine tile holds and whether this is it (height split, FineShare).</summary>
            /// support: how far the real wind carries the short waves (LiveWaves.Calm; 1 = all of them).
            /// speed: wave wind (ripple roughness); peak: WindSea.PeakWind (the spectrum's peak); hs: the wind sea's height, m.
            public bool Make(float length, float speed, float peak, float hs, float angle, float share, float fineLength, bool fineTile, int seed, float longCut = 0, float support = 1)
            {
                MakeNormals();

                // A finished background build: put it in (main thread: textures).
                if (_pending != null)
                {
                    if (!_pending.IsCompleted)
                    {
                        return false;
                    }

                    var done = _pending;
                    _pending = null;
                    if (done.IsFaulted || done.Result == null)
                    {
                        Debug.LogWarning(Mod.LogPrefix + "Live waves: spectrum build failed: " + done.Exception);
                        return false;
                    }

                    Apply(done.Result);
                    return true;
                }

                if (H0 != null && Mathf.Abs(speed - _speed) < 0.5f && Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _angle * Mathf.Rad2Deg)) < 5 && share == _share && fineLength == _fineLength && length == _length && Mathf.Abs(support - _support) < 0.1f && Mathf.Abs(peak - _peak) < 0.25f && Mathf.Abs(hs - _hs) <= 0.05f * _hs + 0.005f)
                {
                    return false;
                }

                VindTiming.SpectrumBuilds++;
                _speed = speed;
                _angle = angle;
                _share = share;
                _fineLength = fineLength;
                _length = length;
                _support = support;
                _peak = peak;
                _hs = hs;
                int size = Size;
                // Built on a worker thread (a 512 x 512 spectrum is ~4x the work; on the main thread each rebuild, every
                // 0.5 m/s or 5 degrees of wave wind, was a hitch: user, stutter); the old maps stay until it is done. The first
                // one is built at once, so the waves are there from the start.
                if (H0 == null)
                {
                    EnsureBuffers();
                    Apply(Build(size, length, speed, peak, hs, angle, share, fineLength, fineTile, seed, longCut, support, _hBuffer, _pixelBuffer));
                    return true;
                }

                EnsureBuffers();
                var hb = _hBuffer;
                var pb = _pixelBuffer;
                _pending = Task.Run(() => Build(size, length, speed, peak, hs, angle, share, fineLength, fineTile, seed, longCut, support, hb, pb));
                return false;
            }

            private Task<Built> _pending;
            private float _length = -1;

            private sealed class Built
            {
                public Color[] Pixels;
                public float Length, SlopeScale, HeightScale, HeightShare;
            }

            private void EnsureBuffers()
            {
                if (_hBuffer == null || _hBuffer.Length != Size * Size)
                {
                    _hBuffer = new Vector2[Size * Size];
                    _pixelBuffer = new Color[Size * Size];
                }
            }

            private void Apply(Built b)
            {
                long t0 = VindTiming.Now;
                if (H0 == null)
                {
                    H0 = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, name = "Vind live waves h0", hideFlags = HideFlags.DontSave };
                    BlendStart = -100;
                }
                else if (b.Length == Length && SystemInfo.copyTextureSupport != UnityEngine.Rendering.CopyTextureSupport.None)
                {
                    // Keep the old spectrum on the GPU to fade from (Run); a new tile size cannot be blended.
                    if (H0Prev == null)
                    {
                        H0Prev = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, name = "Vind live waves h0 previous", hideFlags = HideFlags.DontSave };
                    }

                    Graphics.CopyTexture(H0, H0Prev);
                    if (H0Half != null)
                    {
                        H0HalfPrev = H0HalfPrev ?? new Texture2D(Size / 2, Size / 2, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, name = "Vind live waves h0 half previous", hideFlags = HideFlags.DontSave };
                        Graphics.CopyTexture(H0Half, H0HalfPrev);
                    }

                    PrevSlopeScale = SlopeScale;
                    PrevHeightScale = HeightScale;
                    BlendStart = Time.time;
                }
                else
                {
                    BlendStart = -100;
                }

                H0.SetPixels(b.Pixels);
                H0.Apply(false, false);

                // The long half for the turned copy's half-size maps: wave numbers -m/2 .. m/2-1 of the full grid.
                int m = Size / 2;
                H0Half = H0Half ?? new Texture2D(m, m, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, name = "Vind live waves h0 half", hideFlags = HideFlags.DontSave };
                _halfPixels = _halfPixels ?? new Color[m * m];
                for (int y = 0; y < m; y++)
                {
                    int sy = (y < m / 2 ? y : y - m + Size) % Size;
                    for (int x = 0; x < m; x++)
                    {
                        int sx = (x < m / 2 ? x : x - m + Size) % Size;
                        _halfPixels[y * m + x] = b.Pixels[sy * Size + sx];
                    }
                }

                H0Half.SetPixels(_halfPixels);
                H0Half.Apply(false, false);
                Length = b.Length;
                SlopeScale = b.SlopeScale;
                HeightScale = b.HeightScale;
                HeightShare = b.HeightShare;
                VindTiming.SpectrumTicks += VindTiming.Now - t0;
            }

            // Pure arithmetic (any thread): the initial spectrum and its scales.
            private static Built Build(int n, float length, float speed, float peakWind, float seaHs, float angle, float share, float fineLength, bool fineTile, int seed, float longCut, float support, Vector2[] h, Color[] pixels)
            {
                var random = new System.Random(seed);
                // small: waves shorter than ~4 texels are cut (exp(-10) at the 2-texel limit; with 0.5 texel the slopes were mostly
                // texel-sized noise, enlarged near the camera into square blocks and plus shapes, user); on the 512 medium tile
                // 1.5 texels, so its height is smooth inside a texel (bilinear in the vertex stage: square mottling, user 96).
                // Cox-Munk scaling below keeps the total slope.
                double g = 9.81, lw = Math.Min(peakWind * peakWind / g, length / 6),   // peak from the growth law (WindSea; lw = U^2 / g in calm)
                        small = length / n * (n > N ? 1.5 : 1);
                double wx = Math.Cos(angle), wy = Math.Sin(angle);
                // Calm ripple fade: waves shorter than half the peak (Phillips peak k = 1 / (sqrt 2 lw)) fade unless the real
                // wind carries them (support); the scales below use the unfaded spectrum, so the long waves keep their size.
                double kHalf = 2 / (Math.Sqrt(2) * Math.Max(lw, 1e-4));
                double meanSquareSlope = 0, meanSquareHeight = 0;
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double mx = x < n / 2 ? x : x - n, my = y < n / 2 ? y : y - n;
                        double kx = 2 * Math.PI * mx / length, ky = 2 * Math.PI * my / length, k = Math.Sqrt(kx * kx + ky * ky);
                        double p = 0;
                        if (k > 1e-6)
                        {
                            double kw = (kx * wx + ky * wy) / k;
                            // Narrow spread (cos^4) and nothing against the wind: cos^2 with 7 % backwards gave no visible
                            // wave direction (user: mottled, smoke-like glitter).
                            p = kw > 0 ? Math.Exp(-1 / (k * lw * k * lw)) / (k * k * k * k) * Math.Pow(kw, 4) * Math.Exp(-k * k * small * small) : 0;
                            // longCut: only waves shorter than this (the small tile adds what the fine tile cannot show).
                            double kc = longCut > 0 ? k * longCut / (2 * Math.PI) : 1e9;
                            p *= longCut > 0 ? 1 - Math.Exp(-kc * kc * kc * kc) : 1;
                        }

                        double kr = k / kHalf;
                        double s = Math.Sqrt(p / 2 * (support >= 1 ? 1 : support + (1 - support) * Math.Exp(-kr * kr * kr * kr)));
                        double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
                        double r = Math.Sqrt(-2 * Math.Log(u1)), a = 2 * Math.PI * u2;
                        h[y * n + x] = new Vector2((float)(r * Math.Cos(a) * s), (float)(r * Math.Sin(a) * s));
                        meanSquareSlope += 2 * p * k * k;
                        meanSquareHeight += 2 * p;
                    }
                }

                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        var a = h[y * n + x];
                        var b = h[((n - y) % n) * n + (n - x) % n];
                        pixels[y * n + x] = new Color(a.x, a.y, b.x, -b.y);
                    }
                }

                // Mean square slope of the real sea at this wind (Cox-Munk), this tile's share of it.
                double target = (0.003 + 0.00512 * speed) * share;
                // Heights scaled on their own: scaled like the slopes they grew with the tile size (400 %: Hs 2.5 m against
                // 1.14 m fully grown at 7.3 m/s, user's debug panel). Target: the fully grown wind sea, Hs = 0.21 u^2 / g
                // (Pierson-Moskowitz), split over the tiles as the spectrum splits it (FineShare; variances add). Only on a
                // rebuild, so the split moves in the same 0.5 m/s steps as the spectrum.
                double hs = seaHs;   // WindSea.Hs (0.21 U^2 / g in calm)
                float fine = FineShare(peakWind, fineLength);
                float heightShare = fineTile ? fine : 1 - fine;
                return new Built
                {
                    Pixels = pixels,
                    Length = length,
                    SlopeScale = (float)Math.Sqrt(target / Math.Max(meanSquareSlope, 1e-30)),
                    HeightShare = heightShare,
                    HeightScale = (float)Math.Sqrt(hs * hs / 16 * heightShare / Math.Max(meanSquareHeight, 1e-30)),
                };
            }

            public void Release()
            {
                Copy?.Release();
                Copy = null;
                if (Normals != null)
                {
                    Normals.Release();
                    UnityEngine.Object.Destroy(Normals);
                    Normals = null;
                }

                foreach (var tex in new[] { H0, H0Prev, H0Half, H0HalfPrev })
                {
                    if (tex != null)
                    {
                        UnityEngine.Object.Destroy(tex);
                    }
                }

                H0 = H0Prev = H0Half = H0HalfPrev = null;
                BlendStart = -100;
                FreshCover = -1;

                foreach (var rt in new[] { Disp, View, FoamNow, FoamNext })
                {
                    if (rt != null)
                    {
                        rt.Release();
                        UnityEngine.Object.Destroy(rt);
                    }
                }

                Disp = View = FoamNow = FoamNext = null;
                FoamBias = 0.3f;
                FoamLevel = 0.5f;
                Heights = null;
                Hs = MaxShift = 0;

                _speed = -1;
                _length = -1;
                _pending = null;
            }
        }
    }
}
