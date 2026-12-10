namespace Weather.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using UnityEditor;
    using UnityEngine;
    using Stopwatch = System.Diagnostics.Stopwatch;

    /// <summary>
    /// Editor-only frame-time bench for Vind/NearWater (batch mode, no game): the real shader on Juno-like sea tiles (25 x 25
    /// vertices, 476 m and up) with the sea layer's pass over each, Juno's per-vertex atmosphere on (stand-in values: they wash
    /// the pictures out, -benchAtmosphere 0 for true colours), an island 3 km ahead, synthetic wave maps and noise, fixed views,
    /// strong wind; states run in alternating order over -benchPasses passes. Each state switches one part off through
    /// the bench-only uniform _VindBench; also Juno's own water shader on the same mesh. GPU wall-clock between 1-pixel
    /// read-backs (same-machine relative numbers only), PNGs and summary.csv under .utmp/water-bench/. Uniform values are a
    /// copy of NearWaves.Refresh for the bench wind: keep them in step when that changes.
    /// Run with the Weather project closed in the editor:
    ///   Unity.exe -batchmode -projectPath . -executeMethod Weather.Tests.WaterBench.Run -logFile .utmp/water-bench/run.log
    /// Options: -benchViews 2m,300m,5km,15km  -benchSizes 100,200  -benchWidth 1920 -benchHeight 1080  -benchBatch 6
    ///          -benchRepeats 8  -benchPasses 4  -benchWind 15  -benchSwell 1.2  -benchOut dir  -benchStates all_on,surf_off,...
    ///          -benchSunBehind 1: sun behind the camera  -benchSunHeight 10: sun elevation, degrees (35)
    ///          -benchViews 13m,60km,13mOff,3km,3kmOff: extra views (colour / offshore checks)
    ///          -benchChoppy 1.3: share of the wind waves' sideways movement (NearWaves.Choppy)
    ///          -benchRealWind 0: real wind below the wave wind (leftover waves offshore; -benchWind = the camera's least wind)
    ///          -benchSurf 1: surf design previews instead (SurfPreview.shader, designs 0 = current .. 3) at coast views,
    ///          light (6 m/s, 0.6 m swell) and strong (15 m/s, 2.5 m swell) sea.
    /// </summary>
    public static class WaterBench
    {
        private const string ShaderPath = "Assets/Scripts/Water/Shader/VindNearWater.shader";
        private const string JunoShader = "Jundroo/SR Standard/SrStandardWaterShader";
        private const string PreviewShader = "Assets/VindTests/Editor/SurfPreview.shader";
        private const string OverlayShader = "Assets/Scripts/Water/Shader/WhitecapsSea.shader";   // the sea layer's pass over every tile
        private const float PlanetRadius = 1274200;   // Droo, m
        private const int N = 256;
        private static float _swellAngle = 0.3f;   // swell travel, rad from east (surf previews: pi/2, straight onshore)
        private static bool _onshore;              // surf previews: the wind waves also run onshore (+z)
        private static float _realWind = -1;       // -benchRealWind: the real wind for the leftover-wave ramp (-1 = the wave wind)
        private static Texture2D _landMask;        // stand-in land map: B distance to the island, km, over 400 km
        private const float IslandZ = 3000, IslandRadius = 1500;

        private sealed class View
        {
            public string Name;
            public float Height, Pitch, Z;
        }

        private sealed class State
        {
            public string Name;
            public Vector4 Skip;   // _VindBench
            public bool Juno, CoarseTess, NoOverlay, NoAtmosphere;
            public float Design = -1;   // surf preview design (SurfPreview.shader), -1 = the real shader
            // Water quality knobs (NearWaves.Refresh): edge target px, max cuts, fine-tile reach m, 3D fade m, off-screen
            // margin m (0 = no culling). Defaults = the water before these options.
            public float Tess = 12, TessMax = 64, FineReach = 2500, FadeStart = 1000, FadeEnd = 2500, CullMargin;
        }

        private static readonly View[] Views =
        {
            new View { Name = "2m", Height = 2, Pitch = 4 },
            new View { Name = "300m", Height = 300, Pitch = 12 },
            new View { Name = "5km", Height = 5000, Pitch = 30 },
            new View { Name = "15km", Height = 15000, Pitch = 35 },
        };

        // Only when named in -benchViews (colour checks from high up, not in the default timing set).
        private static readonly View[] ExtraViews =
        {
            new View { Name = "60km", Height = 60000, Pitch = 40 },
            new View { Name = "13m", Height = 13, Pitch = 8 },
            new View { Name = "13mOff", Height = 13, Pitch = 8, Z = -150000 },     // ~150 km off the island: open ocean
            new View { Name = "3km", Height = 3000, Pitch = 25, Z = -6000 },        // island ahead and the sea out to sea
            new View { Name = "3kmOff", Height = 3000, Pitch = 25, Z = -150000 },
            new View { Name = "900mOff", Height = 900, Pitch = 14, Z = -150000 },
            new View { Name = "40mOff", Height = 40, Pitch = 14, Z = -150000 },     // crest shape check
            new View { Name = "orbit", Height = 400000, Pitch = 60, Z = -150000 },   // real-size patterns: from high up
            new View { Name = "10km", Height = 10000, Pitch = 30, Z = -150000 },
            new View { Name = "1km", Height = 1000, Pitch = 20, Z = -150000 },
            new View { Name = "100m", Height = 100, Pitch = 12, Z = -150000 },
            new View { Name = "500mDown", Height = 500, Pitch = 89, Z = -150000 },   // straight down: tile repeat check
        };

        // Surf previews: 600 m off the island's beach, low and from above.
        private static readonly View[] CoastViews =
        {
            new View { Name = "coast60m", Height = 60, Pitch = 7, Z = 900 },
            new View { Name = "coast400m", Height = 400, Pitch = 55, Z = 1150 },
        };

        private static readonly State[] States =
        {
            new State { Name = "all_on" },
            new State { Name = "far_texture_off", Skip = new Vector4(1, 0, 0, 0) },
            new State { Name = "near_whitecaps_off", Skip = new Vector4(0, 1, 0, 0) },
            new State { Name = "leftover_off", Skip = new Vector4(0, 0, 1, 0) },
            new State { Name = "surf_off", Skip = new Vector4(0, 0, 0, 1) },
            new State { Name = "all_four_off", Skip = new Vector4(1, 1, 1, 1) },
            new State { Name = "coarse_tessellation", CoarseTess = true },
            new State { Name = "juno_water", Juno = true },
            new State { Name = "no_overlay", NoOverlay = true },
            new State { Name = "no_atmosphere", NoAtmosphere = true },
            new State { Name = "cull_patches", CullMargin = 15 },
            new State { Name = "cap_32", TessMax = 32 },
            new State { Name = "fine_reach_300", FineReach = 300 },
            // The Water quality levels as NearWaves sets them (keep in step with NearWaves.Levels).
            new State { Name = "quality_high", CullMargin = 15, TessMax = 32 },
            new State { Name = "quality_medium", CullMargin = 15, Tess = 20, TessMax = 32, FineReach = 300, FadeEnd = 2000 },
            new State { Name = "quality_low", CullMargin = 15, Tess = 32, TessMax = 16, FineReach = 1, FadeStart = 600, FadeEnd = 1200 },
        };

        // Wind-sea growth check (WindSea + LiveWaves' own spectrum build, by reflection): for each wind / fetch builds the
        // spectrum on a tile 24 peak lengths wide (1024 texels), peak from a parabola through the smoothed bins and logs the frequency-spectrum peak (length, phase speed) and Hs from it.
        // -executeMethod Weather.Tests.WaterBench.Growth
        public static void Growth()
        {
            try
            {
                var tile = typeof(LiveWaves).GetNestedType("Tile", System.Reflection.BindingFlags.NonPublic);
                var build = tile.GetMethod("Build", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                const int n = 1024;   // texel cut 1.5 texels above LiveWaves.N: ~5 % at the peak
                var cases = new[] { (0f, 1.5f, float.NaN), (0f, 2.5f, float.NaN), (15 / 3.6f, 0f, float.NaN), (36 / 3.6f, 0f, float.NaN), (72 / 3.6f, 0f, float.NaN), (36 / 3.6f, 0f, 5000f), (2.5f, 1.5f, float.NaN) };
                foreach (var (wind, least, fetch) in cases)
                {
                    float u = WindSea.Wind(wind, least), lp = WindSea.PeakLength(u, fetch, wind), hs = WindSea.Hs(u, fetch, wind);
                    float length = 24 * lp;   // 24 peak lengths: ~2 % frequency steps
                    var h = new Vector2[n * n];
                    var px = new Color[n * n];
                    var built = build.Invoke(null, new object[] { n, length, u, WindSea.PeakWind(u, fetch, wind), hs, 0f, 1f, 1e-3f, false, 7, 0f, 1f, h, px });
                    var bt = built.GetType();
                    float heightScale = (float)bt.GetField("HeightScale").GetValue(built), share = (float)bt.GetField("HeightShare").GetValue(built);
                    // Frequency spectrum: |h|^2 binned in omega = sqrt(g k), 3-bin smoothed; its peak.
                    const int bins = 100;
                    var e = new double[bins];
                    double wMax = Math.Sqrt(9.81 * 2 * Math.PI / lp) * 4, sum = 0;
                    for (int y = 0; y < n; y++)
                    {
                        for (int x = 0; x < n; x++)
                        {
                            double mx = x < n / 2 ? x : x - n, my = y < n / 2 ? y : y - n;
                            double k = 2 * Math.PI * Math.Sqrt(mx * mx + my * my) / length;
                            double a2 = h[y * n + x].sqrMagnitude;
                            sum += a2;
                            int b = (int)(Math.Sqrt(9.81 * k) / wMax * bins);
                            if (k > 0 && b < bins)
                            {
                                e[b] += a2;
                            }
                        }
                    }

                    int best = 1;
                    for (int b = 1; b < bins - 1; b++)
                    {
                        if (e[b - 1] + e[b] + e[b + 1] > e[best - 1] + e[best] + e[best + 1])
                        {
                            best = b;
                        }
                    }

                    double s0 = e[best - 1] + e[best] + (best > 1 ? e[best - 2] : 0), s1 = e[best - 1] + e[best] + e[best + 1], s2 = e[best] + e[best + 1] + (best + 2 < bins ? e[best + 2] : 0);
                    double shift = 0.5 * (s0 - s2) / Math.Max(s0 - 2 * s1 + s2, -1e300) ;
                    shift = double.IsNaN(shift) || Math.Abs(shift) > 1 ? 0 : shift;
                    double wp = (best + 0.5 + shift) / bins * wMax, cp = 9.81 / wp, lpMeasured = 2 * Math.PI * 9.81 / (wp * wp);
                    double hsMeasured = 4 * Math.Sqrt(2 * sum) * heightScale / Math.Sqrt(share);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "WaterBench growth: wind {0:0.0} m/s ({1:0} km/h), floor {2:0.0}, fetch {3}: U {4:0.00}; law: peak {5:0.0} m, {6:0.00} m/s, Hs {7:0.00} m; built spectrum: peak {8:0.0} m, {9:0.00} m/s, Hs {10:0.00} m",
                        wind, wind * 3.6f, least, float.IsNaN(fetch) ? "open" : (fetch / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " km", u, lp, WindSea.Age(u, fetch, wind) * u, hs, lpMeasured, cp, hsMeasured));
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("WaterBench growth failed: " + ex);
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }

        // -benchReflect 1: a reflection texture with a sky gradient and a dark craft (hull and mast) below the horizon line, to see how
        // the water breaks its mirror image up.
        private static Texture2D CraftReflection(int w, int h)
        {
            var t = new Texture2D(w / 4, h / 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[t.width * t.height];
            for (int y = 0; y < t.height; y++)
            {
                for (int x = 0; x < t.width; x++)
                {
                    float u = (x + 0.5f) / t.width, v = (y + 0.5f) / t.height;
                    var c = Color.Lerp(new Color(0.75f, 0.82f, 0.92f), new Color(0.35f, 0.55f, 0.85f), v);
                    bool hull = u > 0.4f && u < 0.6f && v > 0.3f && v < 0.38f, mast = u > 0.49f && u < 0.51f && v > 0.05f && v < 0.38f;
                    px[y * t.width + x] = hull || mast ? new Color(0.08f, 0.08f, 0.1f) : c;
                }
            }

            t.SetPixels(px);
            t.Apply();
            return t;
        }

        public static void Run()
        {
            int code = 0;
            try
            {
                RunBench();
            }
            catch (Exception e)
            {
                Debug.LogError("WaterBench failed: " + e);
                code = 1;
            }

            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        [MenuItem("Vind/Water Bench")]
        public static void RunFromMenu()
        {
            try
            {
                RunBench();
            }
            catch (Exception e)
            {
                Debug.LogError("WaterBench failed: " + e);
            }
        }

        private static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        private static void RunBench()
        {
            ShaderUtil.allowAsyncCompilation = false;
            int w = int.Parse(Arg("-benchWidth", "1920"), CultureInfo.InvariantCulture);
            int h = int.Parse(Arg("-benchHeight", "1080"), CultureInfo.InvariantCulture);
            int batch = int.Parse(Arg("-benchBatch", "6"), CultureInfo.InvariantCulture);
            int repeats = int.Parse(Arg("-benchRepeats", "8"), CultureInfo.InvariantCulture);
            int passes = int.Parse(Arg("-benchPasses", "4"), CultureInfo.InvariantCulture);
            bool atmosphere = Arg("-benchAtmosphere", "1") == "1";   // 0: pictures with true colours (the stand-in atmosphere values wash them out)
            float wind = float.Parse(Arg("-benchWind", "15"), CultureInfo.InvariantCulture);
            float swell = float.Parse(Arg("-benchSwell", "1.2"), CultureInfo.InvariantCulture);
            bool surfMode = Arg("-benchSurf", "0") == "1";
            _onshore = surfMode;
            _realWind = float.Parse(Arg("-benchRealWind", "-1"), CultureInfo.InvariantCulture);
            string isolate = Arg("-benchIsolate", "");   // diagnostics: "swell" = no wind waves, "wind" = no swell
            _swellAngle = surfMode ? Mathf.PI / 2 : 0.3f;
            var viewNames = Arg("-benchViews", string.Join(",", Views.Select(v => v.Name))).Split(',');
            var sizes = Arg("-benchSizes", "100,200").Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture) / 100f).ToArray();
            var stateNames = Arg("-benchStates", string.Join(",", States.Select(s => s.Name))).Split(',');
            string outDir = Arg("-benchOut", Path.Combine(".utmp", "water-bench", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            Directory.CreateDirectory(outDir);

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            var preview = AssetDatabase.LoadAssetAtPath<Shader>(PreviewShader);
            var juno = Shader.Find(JunoShader);
            if (shader == null || !shader.isSupported)
            {
                throw new Exception(ShaderPath + " missing or not supported on " + SystemInfo.graphicsDeviceType);
            }

            var created = new List<UnityEngine.Object>();
            T Keep<T>(T o) where T : UnityEngine.Object
            {
                o.hideFlags = HideFlags.HideAndDontSave;
                created.Add(o);
                return o;
            }

            var rt = Keep(new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "WaterBench" });
            rt.Create();
            var sync = Keep(new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true));
            var camGo = Keep(new GameObject("WaterBenchCamera"));
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.targetTexture = rt;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.45f, 0.6f, 0.8f, 1);
            cam.fieldOfView = 60;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 400000;
            cam.depthTextureMode = DepthTextureMode.None;
            // Towards the sun: 35 degrees up, ahead and right; -benchSunBehind 1: behind and left (looking away from it).
            float sunUp = float.Parse(Arg("-benchSunHeight", "35"), CultureInfo.InvariantCulture);   // degrees above the horizon
            var sunDir = Quaternion.Euler(-sunUp, Arg("-benchSunBehind", "0") == "1" ? 200 : 20, 0) * Vector3.forward;
            var lightGo = Keep(new GameObject("WaterBenchSun"));
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1;
            light.transform.rotation = Quaternion.LookRotation(-sunDir);

            var tileCache = new Dictionary<Vector2, List<Mesh>>();
            var overlayShader = AssetDatabase.LoadAssetAtPath<Shader>(OverlayShader);
            foreach (string layerShader in new[] { "Assets/Scripts/Water/Shader/Whitecaps.shader", "Assets/Scripts/Water/Shader/WhitecapsOne.shader", OverlayShader })
            {
                var ls = AssetDatabase.LoadAssetAtPath<Shader>(layerShader);
                if (ls != null)
                {
                    Keep(new Material(ls));   // compiles the variant
                    Debug.Log("WaterBench: " + layerShader + (ShaderUtil.ShaderHasError(ls) ? " HAS ERRORS" : " compiles"));
                }
            }

            var liveCs = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Scripts/Water/Shader/LiveWaves.compute");
            if (liveCs != null)
            {
                var msgs = ShaderUtil.GetComputeShaderMessages(liveCs);
                Debug.Log("WaterBench: LiveWaves.compute " + (liveCs.HasKernel("Foam") ? "has" : "LACKS") + " the Foam kernel, " + msgs.Count(mm => mm.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) + " errors"
                    + string.Concat(msgs.Select(mm => "; " + mm.message)));
                ChopCheck(liveCs);
                CopyCost(liveCs);
            }

            var overlay = overlayShader != null ? Keep(new Material(overlayShader)) : null;
            var land = Keep(BuildIsland());
            var sand = Keep(new Material(Shader.Find("Unlit/Color")) { color = new Color(0.78f, 0.72f, 0.58f, 1), renderQueue = 2000 });
            var noise = Keep(MakeNoise());
            var coast = Keep(MakeCoast(out var fetch, out Vector4 coastRect));
            Keep(fetch);
            var flat = Keep(Solid(new Color(0.5f, 0.5f, 1, 1), true));
            var zeroDisp = Keep(Solid(new Color(0, 0, 0, 0), true));
            var flatNorm = Keep(Solid(new Color(0.5f, 0.5f, 1, 0.5f), true));
            var refraction = Keep(Solid(new Color(0.02f, 0.12f, 0.2f, 1), false));
            var reflection = Keep(Arg("-benchReflect", "0") == "1" ? CraftReflection(w, h) : Solid(new Color(0.55f, 0.7f, 0.9f, 1), false));
            Shader.SetGlobalTexture("_LastCameraDepthTexture", Texture2D.blackTexture);
            Shader.SetGlobalTexture("_WaterRefractionTexture", refraction);
            Shader.SetGlobalTexture("_WaterReflectionTexture", reflection);
            Shader.SetGlobalVector("_WaterReflectionTexture_TexelSize", new Vector4(1f / w, 1f / h, w, h));
            Shader.SetGlobalVector("_planetCenter", new Vector4(0, -PlanetRadius, 0, 0));
            Shader.SetGlobalVector("_lightDir", sunDir);
            Shader.SetGlobalVector("_sunLightColor", Color.white);
            Shader.SetGlobalVector("_nightToDayLerpValue", Vector4.one);
            Shader.SetGlobalFloat("_seaLevelWorldRadius", PlanetRadius);
            Shader.SetGlobalFloat("_maxColorValue", 100);
            Shader.SetGlobalFloat("_ambientLightMinFalloff", 0.3f);
            Shader.SetGlobalFloat("_minimumReflectivity", 0.02f);
            Shader.SetGlobalVector("_VindBench", Vector4.zero);
            Shader.SetGlobalVector("_noonColor", new Vector4(1, 0.97f, 0.92f, 1));
            Shader.SetGlobalVector("_duskColor", new Vector4(1, 0.55f, 0.35f, 1));
            Shader.SetGlobalVector("_adjustedCameraPosition", Vector4.zero);
            // Juno's per-vertex atmosphere (TERRAIN_ATMOSPHERE): plausible scaled-planet values, so the scattering loop runs
            // as in game (sample count unknown there: 4 assumed).
            float inner = 1, outer = 1.025f, scaleDepth = 0.25f;
            Shader.SetGlobalFloat("_samples", 4);
            Shader.SetGlobalFloat("_innerRadius", inner);
            Shader.SetGlobalFloat("_innerRadius2", inner * inner);
            Shader.SetGlobalFloat("_outerRadius", outer);
            Shader.SetGlobalFloat("_outerRadius2", outer * outer);
            Shader.SetGlobalFloat("_worldPositionScale", PlanetRadius);
            Shader.SetGlobalFloat("_scale", 1 / (outer - inner));
            Shader.SetGlobalFloat("_scaleDepth", scaleDepth);
            Shader.SetGlobalFloat("_scaleDepthLn", Mathf.Log(scaleDepth));
            Shader.SetGlobalFloat("_scaleOverScaleDepth", 1 / (outer - inner) / scaleDepth);
            Shader.SetGlobalFloat("_atmosScale", 1);
            Shader.SetGlobalFloat("_atmosSizeScale", 1);
            Shader.SetGlobalFloat("_invAtmosSizeScale", 1);
            Shader.SetGlobalFloat("_kr4PI", 0.0025f * 4 * Mathf.PI);
            Shader.SetGlobalFloat("_km4PI", 0.001f * 4 * Mathf.PI);
            Shader.SetGlobalFloat("_krESun", 0.0025f * 15);
            Shader.SetGlobalFloat("_kmESun", 0.001f * 15);
            Shader.SetGlobalVector("_invWaveLength", new Vector4(5.6f, 9.5f, 19.6f, 1));
            Shader.SetGlobalFloat("_cameraHeight2", 1);

            var lookup = new Vector4[21];
            lookup[0] = new Vector4(1, 0, 0, 0);
            for (int i = 1; i < lookup.Length; i++)
            {
                lookup[i] = new Vector4(1f / Mathf.Pow(2, i), 1, 0.01f, 0.6f);
            }

            var csv = new StringBuilder("gpu,shader_hash,view,wave_size,state,ms_avg,ms_p50,ms_min,saved_vs_all_on_ms\n");
            string gpu = SystemInfo.graphicsDeviceName.Replace(",", " ");
            string hash = Hash(File.ReadAllText("Assets/Scripts/Water/Shader/VindNearWaterPass.cginc"));
            float syncMs = SyncOverhead(rt, sync);
            Debug.Log("WaterBench: " + gpu + ", " + w + "x" + h + ", sync " + syncMs.ToString("0.000", CultureInfo.InvariantCulture) + " ms, out " + outDir);

            var seas = surfMode
                ? new[] { ("light", 6f, 0.6f, 1f), ("strong", 15f, 2.5f, 1f) }
                : sizes.Select(z => ((z * 100).ToString("0", CultureInfo.InvariantCulture), wind, swell, z)).ToArray();
            var states = surfMode
                ? Enumerable.Range(0, 7).Select(d => new State { Name = "design" + d, Design = d }).Concat(new[] { new State { Name = "surf_off", Skip = new Vector4(0, 0, 0, 1) } }).ToArray()
                : States.Where(st => stateNames.Contains(st.Name)).ToArray();
            var views = surfMode ? CoastViews : Views.Concat(ExtraViews).Where(v => viewNames.Contains(v.Name)).ToArray();
            foreach (var (seaName, seaWind, seaSwell, size) in seas)
            {
                var disp0 = Keep(MakeWaves(40 * size, seaWind, LiveWaves.FineShare(seaWind, LiveWaves.FineCut * size), 0.45f, 11, out var norm0, 40 / LiveWaves.FineCut));
                var disp1 = Keep(MakeWaves(LiveWaves.MediumLength * size, seaWind, 1 - LiveWaves.FineShare(seaWind, LiveWaves.FineCut * size), 0.55f, 23, out var norm1));
                Keep(norm0);
                Keep(norm1);
                // Small tile and lasting foam (LiveWaves tile 2 / UpdateFoam): foam simulated on the CPU over the 9 s before
                // the drawn moment, its level found for the whitecap share (-benchFoamSim 0: the noise-placed caps instead).
                float choppy = float.Parse(Arg("-benchChoppy", "1.3"), CultureInfo.InvariantCulture);
                float capShare = Mathf.Clamp(3.84e-6f * Mathf.Pow(seaWind, 3.41f), 0.003f, 0.12f) * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(4.6f, 6.2f, seaWind));
                float fineShare = LiveWaves.FineShare(seaWind, LiveWaves.FineCut * size);
                Keep(MakeWaves(40 * size, seaWind, fineShare, 0.45f, 11, out _, 40 / LiveWaves.FineCut));
                var foam0 = Keep(FoamSim(_lastWaves, _lastHScale, 40 * size, choppy, capShare * fineShare));
                _benchLevel0 = _lastFoamLevel;
                Keep(MakeWaves(LiveWaves.MediumLength * size, seaWind, 1 - fineShare, 0.55f, 23, out _));
                var foam1 = Keep(FoamSim(_lastWaves, _lastHScale, LiveWaves.MediumLength * size, choppy, capShare * (1 - fineShare)));
                _benchLevel1 = _lastFoamLevel;
                Keep(MakeWaves(LiveWaves.SmallLength * size, seaWind, 0.01f, 0.15f, 37, out var norm2));
                Keep(norm2);
                _benchNorm2 = norm2;
                _benchSmall = Arg("-benchSmall", "1") == "1" ? LiveWaves.SmallLength * size : 0;
                _benchFoam0 = foam0;
                _benchFoam1 = foam1;
                _benchFoamSim = Arg("-benchFoamSim", "1") == "1";
                foreach (var view in views)
                {
                    // On the sphere: far along z the sea curves down (150 km: ~9 km), so height and pitch are local.
                    float tilt = Mathf.Asin(view.Z / PlanetRadius), sag = PlanetRadius - Mathf.Sqrt(PlanetRadius * PlanetRadius - view.Z * view.Z);
                    var pos = new Vector3(0, view.Height * Mathf.Cos(tilt) - sag, view.Z + view.Height * Mathf.Sin(tilt));
                    var key = new Vector2(0, view.Z);
                    if (!tileCache.TryGetValue(key, out var tiles))
                    {
                        tiles = BuildOceanTiles(key);
                        tiles.ForEach(t => Keep(t));
                        tileCache[key] = tiles;
                        Debug.Log("WaterBench: " + tiles.Count + " sea tiles for view " + view.Name);
                    }

                    cam.transform.SetPositionAndRotation(pos, Quaternion.Euler(view.Pitch + tilt * Mathf.Rad2Deg, 0, 0));
                    Shader.SetGlobalVector("_worldCameraPosition", pos);
                    float baseMs = float.NaN;
                    // One material per state; then -benchPasses passes over the states, every other pass in reverse order (ABBA),
                    // so clock and heat drift falls on all states alike; the samples of all passes are averaged.
                    var mats = new List<Material>();
                    foreach (var state in states)
                    {
                        var mat = Keep(new Material(state.Juno && juno != null ? juno : state.Design >= 0 && preview != null ? preview : shader));
                        mat.SetFloat("_VindSurfDesign", Mathf.Max(state.Design, 0));
                        mat.EnableKeyword("WATER_NORMAL_MAPS_BLENDED");
                        mat.EnableKeyword("WATER_MOVEMENT_BI_DIRECTIONAL");
                        mat.EnableKeyword("SR_LIGHTING_HIGH");
                        if (!state.NoAtmosphere && atmosphere)
                        {
                            mat.EnableKeyword("TERRAIN_ATMOSPHERE");
                        }

                        mat.SetFloat("_ReflectionDistortionStrength", 5);   // Juno's default
                        mat.SetTexture("_WaveNormalMap", flat);
                        mat.SetTexture("_WaveNormalMap2", flat);
                        mat.SetVectorArray("_distanceBlendLookup", lookup);
                        mat.SetFloat("_TessellationEdgeLength", 50);
                        mat.SetFloat("_WaveAmplitude", state.Juno ? 0.25f : 0);
                        mat.SetFloat("_MaxDisplacementDist", 2000);
                        mat.renderQueue = 2950;
                        bool noWind = isolate == "swell";
                        SetVind(mat, seaWind, isolate == "wind" ? 0 : seaSwell, size, state, noWind ? zeroDisp : disp0, noWind ? zeroDisp : disp1, noWind ? flatNorm : norm0, noWind ? flatNorm : norm1, noise, coast, fetch, coastRect);
                        mats.Add(mat);
                    }
                    if (view == views[0] && mats.Count > 0)
                    {
                        ProbeCheck(mats[0]);
                    }

                    if (overlay != null)
                    {
                        SetOverlay(overlay, seaWind, seaSwell);
                    }

                    var allSamples = states.Select(_ => new List<double>()).ToArray();
                    for (int pass = 0; pass < passes; pass++)
                    {
                        for (int idx = 0; idx < states.Length; idx++)
                        {
                            int si = pass % 2 == 0 ? idx : states.Length - 1 - idx;
                            var state = states[si];
                            var mat = mats[si];

                            void Frame()
                            {
                                foreach (var tile in tiles)
                                {
                                    Graphics.DrawMesh(tile, Matrix4x4.identity, mat, 0, cam);
                                    if (overlay != null && !state.NoOverlay)
                                    {
                                        Graphics.DrawMesh(tile, Matrix4x4.identity, overlay, 0, cam);
                                    }
                                }

                                Graphics.DrawMesh(land, Matrix4x4.identity, sand, 0, cam);
                                cam.Render();
                            }

                            for (int k = 0; k < 2; k++)
                            {
                                Frame();
                            }

                            if (pass == 0 && shader != null && ShaderUtil.ShaderHasError(mat.shader))
                            {
                                Debug.LogError("WaterBench: shader errors in " + mat.shader.name);
                            }

                            var sw = new Stopwatch();
                            for (int s = 0; s < repeats + 2; s++)
                            {
                                Sync(rt, sync);
                                sw.Restart();
                                for (int k = 0; k < batch; k++)
                                {
                                    Frame();
                                }

                                Sync(rt, sync);
                                if (s >= 2)
                                {
                                    allSamples[si].Add((sw.Elapsed.TotalMilliseconds - syncMs) / batch);
                                }
                            }

                            if (pass == 0)
                            {
                                WritePng(rt, Path.Combine(outDir, view.Name + "_" + seaName + "_" + state.Name + ".png"));
                            }
                        }
                    }

                    for (int si = 0; si < states.Length; si++)
                    {
                        var state = states[si];
                        var samples = allSamples[si];
                        samples.Sort();
                        float avg = (float)samples.Average(), p50 = (float)samples[samples.Count / 2], min = (float)samples[0];
                        if (state.Name == "all_on" || state.Name == "surf_off")
                        {
                            baseMs = avg;
                        }

                        string label = view.Name + "_" + seaName + "_" + state.Name;
                        csv.Append(string.Join(",", gpu, hash, view.Name, seaName, state.Name, F(avg), F(p50), F(min),
                            float.IsNaN(baseMs) || state.Name == "all_on" || state.Name == "surf_off" ? "" : F(baseMs - avg))).Append('\n');
                        Debug.Log("WaterBench " + label + ": " + F(avg) + " ms (p50 " + F(p50) + ")");
                    }
                }
            }

            File.WriteAllText(Path.Combine(outDir, "summary.csv"), csv.ToString(), new UTF8Encoding(false));
            Debug.Log("WaterBench done: " + Path.GetFullPath(outDir));
            foreach (var o in created)
            {
                if (o != null)
                {
                    UnityEngine.Object.DestroyImmediate(o);
                }
            }
        }

        // Copy of NearWaves.Refresh for the bench wind (u m/s, wave size factor), Whitecap amount 1, default sliders.
        private static void SetVind(Material m, float u, float swellHs, float size, State state, Texture d0, Texture d1, Texture n0, Texture n1, Texture noise, Texture coast, Texture fetch, Vector4 coastRect)
        {
            m.SetFloat("_VindTessNear", state.CoarseTess ? 50 : state.Tess);
            m.SetVector("_VindQuality", new Vector4(state.TessMax, state.FineReach, state.CullMargin, 0));
            m.SetTexture("_VindDisp0", d0);
            m.SetTexture("_VindDisp1", d1);
            m.SetTexture("_VindNorm0", n0);
            m.SetTexture("_VindNorm1", n1);
            m.SetTexture("_VindDisp0B", d0);   // the turned copies' own maps in game (LiveWaves.CopyScale); the same here
            m.SetTexture("_VindDisp1B", d1);
            m.SetTexture("_VindNorm0B", n0);
            m.SetTexture("_VindNorm1B", n1);
            m.SetFloat("_VindCopyRes", 1);
            m.SetTexture("_VindNormFar", n0);
            m.SetTexture("_VindNorm2", _benchNorm2);
            m.SetVector("_VindSmall", new Vector4(_benchSmall, 128, 0, 0));
            m.SetTexture("_VindFoam0", _benchFoam0);
            m.SetTexture("_VindFoam1", _benchFoam1);
            m.SetTexture("_VindFoam0B", _benchFoam0);
            m.SetTexture("_VindFoam1B", _benchFoam1);
            m.SetVector("_VindFoamSim", new Vector4(_benchFoamSim ? 1 : 0, _benchLevel0, _benchLevel1, 128));
            m.SetFloat("_VindDetail", 1);
            m.SetFloat("_VindRipple", 1);
            m.SetVector("_VindLen", new Vector4(40 * size, LiveWaves.MediumLength * size, float.Parse(Arg("-benchChoppy", "1.3"), CultureInfo.InvariantCulture), 1 / Mathf.Sqrt(1 - LiveWaves.FineShare(u, LiveWaves.FineCut * size))));
            m.SetVector("_VindFade", new Vector4(state.FadeStart, state.FadeEnd, state.Juno ? 0 : 1, 0));
            m.SetMatrix("_VindWorldToAnchor", new Matrix4x4(new Vector4(1, 0, 0, 0), new Vector4(0, 0, 1, 0), new Vector4(0, 1, 0, 0), new Vector4(0, 0, 0, 1)));
            m.SetVector("_VindEast", new Vector4(1, 0, 0, 0));
            m.SetVector("_VindNorth", new Vector4(0, 0, 1, 0));
            m.SetVector("_VindUp", new Vector4(0, 1, 0, 0));
            m.SetFloat("_VindSeaRadius", PlanetRadius);
            float ampScale = swellHs / (4 * Mathf.Sqrt((1 + 0.85f * 0.85f + 0.6f * 0.6f) / 2)) / 0.75f;
            m.SetVector("_VindSwell", new Vector4(_swellAngle, 170, ampScale, 1234.5f));
            m.SetFloat("_VindSurfDesign", Mathf.Max(state.Design, 0));
            m.SetVector("_VindCoast", coastRect);
            m.SetTexture("_VindCoastFetch", fetch);
            m.SetTexture("_VindCoastMap", coast);
            m.SetTexture("_VindNoiseTex", noise);
            m.SetVector("_VindSea", new Vector4(0.5f, 1, 1, 0));
            float foam = Mathf.Clamp(3.84e-6f * Mathf.Pow(u, 3.41f), 0.003f, 0.12f) * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(4.6f, 6.2f, u));
            m.SetVector("_VindFoam", new Vector4(foam, WindSea.Hs(u, float.NaN, u), 0, 0));   // open sea (NearWaves: camera fetch)
            m.SetVector("_VindCaps", new Vector4(1, 0.7f, Mathf.Lerp(0.8f, 1.4f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(6, 20, u))), 0));
            float windHs = WindSea.Hs(u, float.NaN, u), surfHeight = Mathf.Sqrt(windHs * windHs + swellHs * swellHs);
            m.SetVector("_VindSurf", new Vector4(1, surfHeight, swellHs / surfHeight, windHs / surfHeight));
            m.SetVector("_VindLee", new Vector4(WindSea.ScaleFetch(u, float.NaN, u, 1), 30 * 170, 0, 0));
            m.SetVector("_VindBench", state.Skip);
            // Leftover waves: the wave maps are made for u (the camera's least wind); the real wind may be lower.
            m.SetVector("_VindMinWave", new Vector4(_realWind >= 0 ? _realWind : u, u, 2.4f, 5f));
            if (_landMask == null)
            {
                const int n = 128;
                const float extent = 400000;
                _landMask = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                var px = new Color[n * n];
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        float wx = -extent / 2 + (x + 0.5f) / n * extent, wz = IslandZ - extent / 2 + (y + 0.5f) / n * extent;
                        px[y * n + x] = new Color(100, 0, Mathf.Max(0, Mathf.Sqrt(wx * wx + (wz - IslandZ) * (wz - IslandZ)) - IslandRadius) / 1000, 1);
                    }
                }

                _landMask.SetPixels(px);
                _landMask.Apply(false);
            }

            m.SetTexture("_VindLandMask", _landMask);
            m.SetVector("_VindLandOrigin", new Vector4(-200000, IslandZ - 200000, 400000, 0));
        }

        // The sea layer's sea pass (WhitecapLayer, Wave resolution Half): one pattern lookup per pixel, multiplied in; a white
        // pattern texture (factor 1) keeps the look. Lifted above the crests like in game.
        // Crest vs squeeze of a displaced grid (v = (height, east shift, north shift), n x n, step m): real wind sea and swell
        // squeeze their crests (sideways stretch 1 + div below 1) and stretch the troughs; the sign was wrong once (user 114).
        private static string Squeeze(int n, float step, Func<int, int, Vector4> v)
        {
            var hs = new List<float>();
            var js = new List<float>();
            for (int y = 1; y < n - 1; y++)
            {
                for (int x = 1; x < n - 1; x++)
                {
                    hs.Add(v(x, y).x);
                    js.Add(1 + (v(x + 1, y).y - v(x - 1, y).y + v(x, y + 1).z - v(x, y - 1).z) / (2 * step));
                }
            }

            float mh = hs.Average(), mj = js.Average(), cov = 0, vh = 0, vj = 0;
            for (int i = 0; i < hs.Count; i++)
            {
                cov += (hs[i] - mh) * (js[i] - mj);
                vh += (hs[i] - mh) * (hs[i] - mh);
                vj += (js[i] - mj) * (js[i] - mj);
            }

            var order = Enumerable.Range(0, hs.Count).OrderBy(i => hs[i]).ToArray();
            int tenth = Mathf.Max(1, hs.Count / 10);
            float troughs = order.Take(tenth).Average(i => js[i]), crests = order.Skip(hs.Count - tenth).Average(i => js[i]);
            float corr = cov / Mathf.Max(Mathf.Sqrt(vh * vj), 1e-12f);
            return string.Format(CultureInfo.InvariantCulture, "stretch at highest tenth {0:F3}, lowest tenth {1:F3}, height-stretch correlation {2:F2} ({3})",
                crests, troughs, corr, corr < -0.05f ? "crests squeezed: RIGHT" : corr > 0.05f ? "troughs squeezed: INVERTED" : "no clear shape");
        }

        // The game's own wind-wave kernels (LiveWaves.compute: Spectrum, FFT, Displace, Foam) on a test spectrum of waves round
        // +x: crest vs squeeze of the height / sideways map, and whether the foam forms on high or on low water.
        // GPU time of one frame's maps for the turned copies (LiveWaves.CopyScale), at half resolution: fine 128 and medium 256, each
        // spectrum, normals FFT + mips, heights FFT + displacement and foam, as LiveWaves.Run / UpdateFoam do them.
        private static void CopyCost(ComputeShader cs)
        {
            int kS = cs.FindKernel("Spectrum"), kR = cs.FindKernel("FftRows"), kC = cs.FindKernel("FftColumns"), kN = cs.FindKernel("Normals"), kD = cs.FindKernel("Displace"), kF = cs.FindKernel("Foam");
            var made = new List<UnityEngine.Object>();
            Func<int, RenderTextureFormat, bool, RenderTexture> make = (n, f, mips) =>
            {
                var r = new RenderTexture(n, n, 0, f, RenderTextureReadWrite.Linear) { enableRandomWrite = true, useMipMap = mips, autoGenerateMips = false };
                r.Create();
                made.Add(r);
                return r;
            };
            var sets = new[] { 128, 256 }.Select(n =>
            {
                var h0 = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true);
                made.Add(h0);
                return new { n, h0, w = Enumerable.Range(0, 4).Select(_ => make(n, RenderTextureFormat.ARGBFloat, false)).ToArray(), norm = make(n, RenderTextureFormat.ARGB32, true),
                             disp = make(n, RenderTextureFormat.ARGBHalf, false), view = make(n, RenderTextureFormat.ARGB32, false), fa = make(n, RenderTextureFormat.RGHalf, false), fb = make(n, RenderTextureFormat.RGHalf, false) };
            }).ToArray();
            RenderTexture Fft(int n, RenderTexture src, RenderTexture dst)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    int kernel = pass == 0 ? kR : kC;
                    for (int ns = 1; ns < n; ns *= 2)
                    {
                        cs.SetInt("_Ns", ns);
                        cs.SetTexture(kernel, "_In", src);
                        cs.SetTexture(kernel, "_Out", dst);
                        cs.Dispatch(kernel, pass == 0 ? n / 16 : n / 8, pass == 0 ? n / 8 : n / 16, 1);
                        (src, dst) = (dst, src);
                    }
                }

                return src;
            }

            double Frames(int frames, bool work)
            {
                var sw = Stopwatch.StartNew();
                for (int f = 0; f < frames; f++)
                {
                    foreach (var t in work ? sets : sets.Take(0).ToArray())
                    {
                        int g = t.n / 8;
                        cs.SetInt("_N", t.n);
                        cs.SetFloat("_Length", t.n);
                        cs.SetFloat("_Time", f * 0.016f);
                        cs.SetFloat("_H0Blend", 1);
                        cs.SetFloat("_H0RatioS", 1);
                        cs.SetFloat("_H0RatioH", 1);
                        cs.SetTexture(kS, "_H0", t.h0);
                        cs.SetTexture(kS, "_H0Prev", t.h0);
                        cs.SetTexture(kS, "_Out", t.w[0]);
                        cs.SetTexture(kS, "_Out2", t.w[2]);
                        cs.Dispatch(kS, g, g, 1);
                        var src = Fft(t.n, t.w[0], t.w[1]);
                        cs.SetInt("_Rotate", 0);
                        cs.SetFloat("_SlopeScale", 1);
                        cs.SetTexture(kN, "_In", src);
                        cs.SetTexture(kN, "_Out", t.norm);
                        cs.Dispatch(kN, g, g, 1);
                        t.norm.GenerateMips();
                        var src2 = Fft(t.n, t.w[2], t.w[3]);
                        cs.SetFloat("_ViewRange", 1);
                        cs.SetTexture(kD, "_In", src2);
                        cs.SetTexture(kD, "_Out", t.disp);
                        cs.SetTexture(kD, "_Out2", t.view);
                        cs.Dispatch(kD, g, g, 1);
                        cs.SetFloat("_Choppy", 1.3f);
                        cs.SetFloat("_FoamBias", 0.3f);
                        cs.SetFloat("_FoamDecay", 0.99f);
                        cs.SetTexture(kF, "_In", t.disp);
                        cs.SetTexture(kF, "_FoamPrev", t.fa);
                        cs.SetTexture(kF, "_FoamOut", t.fb);
                        cs.Dispatch(kF, g, g, 1);
                    }
                }

                UnityEngine.Rendering.AsyncGPUReadback.Request(sets[0].view, 0, 0, 1, 0, 1, 0, 1, TextureFormat.RGBA32).WaitForCompletion();
                return sw.Elapsed.TotalMilliseconds;
            }

            Frames(10, true);   // warm-up
            var ms = new List<double>();
            for (int r = 0; r < 5; r++)
            {
                ms.Add((Frames(200, true) - Frames(200, false)) / 200);
            }

            ms.Sort();
            Debug.Log("WaterBench: turned-copy maps (half resolution: fine 128 + medium 256, normals + heights + foam) " + F((float)ms[2]) + " ms per frame (median of 5, min " + F((float)ms[0]) + ")");
            foreach (var o in made)
            {
                UnityEngine.Object.DestroyImmediate(o);
            }
        }

        private static void ChopCheck(ComputeShader cs)
        {
            const int n = 64;
            const float length = 64;
            var rnd = new System.Random(5);
            var h0 = new Color[n * n];
            for (int i = 0; i < 40; i++)
            {
                int mx = rnd.Next(2, 9), my = rnd.Next(-3, 4);
                float a = 0.04f / mx, ph = (float)(rnd.NextDouble() * 2 * Math.PI);
                int ix = mx, iy = (my + n) % n, jx = n - mx, jy = (n - my) % n;
                h0[iy * n + ix].r += a * Mathf.Cos(ph);
                h0[iy * n + ix].g += a * Mathf.Sin(ph);
                h0[jy * n + jx].b += a * Mathf.Cos(ph);    // conj(h0(k)) stored at -k
                h0[jy * n + jx].a -= a * Mathf.Sin(ph);
            }

            var h0Tex = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            h0Tex.SetPixels(h0);
            h0Tex.Apply(false);
            Func<RenderTextureFormat, RenderTexture> make = f => { var r = new RenderTexture(n, n, 0, f, RenderTextureReadWrite.Linear) { enableRandomWrite = true }; r.Create(); return r; };
            var w = Enumerable.Range(0, 4).Select(_ => make(RenderTextureFormat.ARGBFloat)).ToArray();
            var disp = make(RenderTextureFormat.ARGBFloat);
            var view = make(RenderTextureFormat.ARGB32);
            var foam = make(RenderTextureFormat.RGFloat);
            var prev = make(RenderTextureFormat.ARGBFloat);
            int kS = cs.FindKernel("Spectrum"), kR = cs.FindKernel("FftRows"), kC = cs.FindKernel("FftColumns"), kD = cs.FindKernel("Displace"), kF = cs.FindKernel("Foam");
            cs.SetInt("_N", n);
            cs.SetFloat("_Length", length);
            cs.SetFloat("_Time", 0);
            cs.SetFloat("_H0Blend", 1);
            cs.SetFloat("_H0RatioS", 1);
            cs.SetFloat("_H0RatioH", 1);
            cs.SetTexture(kS, "_H0", h0Tex);
            cs.SetTexture(kS, "_H0Prev", h0Tex);
            cs.SetTexture(kS, "_Out", w[0]);
            cs.SetTexture(kS, "_Out2", w[2]);
            cs.Dispatch(kS, n / 8, n / 8, 1);
            RenderTexture src = w[2], dst = w[3];
            for (int pass = 0; pass < 2; pass++)
            {
                int kernel = pass == 0 ? kR : kC;
                for (int ns = 1; ns < n; ns *= 2)
                {
                    cs.SetInt("_Ns", ns);
                    cs.SetTexture(kernel, "_In", src);
                    cs.SetTexture(kernel, "_Out", dst);
                    cs.Dispatch(kernel, pass == 0 ? n / 16 : n / 8, pass == 0 ? n / 8 : n / 16, 1);
                    (src, dst) = (dst, src);
                }
            }

            cs.SetFloat("_SlopeScale", 1);
            cs.SetFloat("_ViewRange", 1);
            cs.SetTexture(kD, "_In", src);
            cs.SetTexture(kD, "_Out", disp);
            cs.SetTexture(kD, "_Out2", view);
            cs.Dispatch(kD, n / 8, n / 8, 1);
            var dr = UnityEngine.Rendering.AsyncGPUReadback.Request(disp, 0, TextureFormat.RGBAFloat);
            dr.WaitForCompletion();
            var d = dr.GetData<Vector4>().ToArray();
            float step = length / n;
            // Map is (east shift, height, north shift): reordered to (height, east, north), wrapping round the tile.
            Func<int, int, Vector4> at = (x, y) => { var c = d[((y + n) % n) * n + (x + n) % n]; return new Vector4(c.y, c.x, c.z, 0); };
            Debug.Log("WaterBench: wind-wave kernels (LiveWaves.compute), sideways share 1.3: " + Squeeze(n + 2, step, (x, y) => { var c = at(x - 1, y - 1); return new Vector4(c.x, 1.3f * c.y, 1.3f * c.z, 0); }));

            // Foam: level set so about a tenth of the tile is making foam now; mean height under it vs the whole tile.
            float k = 1.3f * n / (2 * length);
            var jac = new List<float>();
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float jxx = k * (at(x + 1, y).y - at(x - 1, y).y), jyy = k * (at(x, y + 1).z - at(x, y - 1).z);
                    float jxy = k * (at(x, y + 1).y - at(x, y - 1).y), jyx = k * (at(x + 1, y).z - at(x - 1, y).z);
                    jac.Add((1 + jxx) * (1 + jyy) - jxy * jyx);
                }
            }

            cs.SetFloat("_Choppy", 1.3f);
            cs.SetFloat("_FoamBias", jac.OrderBy(j => j).ElementAt(jac.Count / 10) + 0.075f);
            cs.SetFloat("_FoamDecay", 0);
            cs.SetTexture(kF, "_In", disp);
            cs.SetTexture(kF, "_FoamPrev", prev);
            cs.SetTexture(kF, "_FoamOut", foam);
            cs.Dispatch(kF, n / 8, n / 8, 1);
            var fr = UnityEngine.Rendering.AsyncGPUReadback.Request(foam, 0, TextureFormat.RGFloat);
            fr.WaitForCompletion();
            var f = fr.GetData<Vector2>().ToArray();
            var heights = d.Select(c => c.y).ToArray();
            float mean = heights.Average(), sd = Mathf.Sqrt(heights.Average(hh => (hh - mean) * (hh - mean)));
            var under = Enumerable.Range(0, n * n).Where(i => f[i].y > 0.5f).ToArray();
            float foamH = under.Length > 0 ? (under.Average(i => heights[i]) - mean) / Mathf.Max(sd, 1e-6f) : 0;
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "WaterBench: wind-wave foam (Foam kernel): {0:F1} % of the tile making foam, its mean height {1:+0.00;-0.00} x the height spread ({2})",
                under.Length * 100f / (n * n), foamH, foamH > 0.3f ? "on high water: RIGHT" : foamH < -0.3f ? "on low water: INVERTED" : "unclear"));

            foreach (var r in w.Concat(new[] { disp, view, foam, prev }))
            {
                r.Release();
                UnityEngine.Object.DestroyImmediate(r);
            }

            UnityEngine.Object.DestroyImmediate(h0Tex);
        }

        // Boat physics probe (BoatWaves): heights round the origin from the near water's own displacement, per part; grid
        // orientation and slot layout (a block moved one texel north / east must match its neighbour rows / columns); cost.
        private static void ProbeCheck(Material near)
        {
            var ps = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Scripts/Water/Shader/VindWaveProbe.shader");
            if (ps == null || ShaderUtil.ShaderHasError(ps))
            {
                Debug.Log("WaterBench: VindWaveProbe.shader " + (ps == null ? "MISSING" : "HAS ERRORS"));
                return;
            }

            const int n = Weather.BoatWaves.N, slots = Weather.BoatWaves.Slots;
            var pm = new Material(ps);
            var rt = new RenderTexture(n, n * slots, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point };
            float step = 400f / (n - 1);
            var o = new Vector4(-200, 0, -200, 0);
            var origins = new Vector4[slots];
            var sx = Enumerable.Repeat(new Vector4(step, 0, 0, n), slots).ToArray();
            var sy = Enumerable.Repeat(new Vector4(0, 0, step, n), slots).ToArray();
            origins[0] = o;
            origins[1] = o + new Vector4(0, 0, step, 0);   // one texel north
            origins[2] = o + new Vector4(step, 0, 0, 0);   // one texel east
            foreach (var parts in new[] { new Vector4(1, 1, 0, 0), new Vector4(0, 1, 0, 0), new Vector4(1, 0, 0, 0), Vector4.zero })
            {
                pm.CopyPropertiesFromMaterial(near);
                pm.SetVectorArray("_ProbeOrigins", origins);
                pm.SetVectorArray("_ProbeStepXs", sx);
                pm.SetVectorArray("_ProbeStepYs", sy);
                pm.SetFloat("_ProbeCount", 3);
                pm.SetVector("_ProbeParts", parts);
                Graphics.Blit(null, rt, pm, 0);
                var req = UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, 0, n, 0, n * 3, 0, 1, TextureFormat.RGBAFloat);
                req.WaitForCompletion();
                var px = req.GetData<Vector4>().ToArray();
                Func<int, int, int, float> h = (slot, x, y) => px[slot * n * n + y * n + x].x;
                float lo = float.MaxValue, hi = float.MinValue, shift = 0, jump = 0, north = 0, flipped = 0, east = 0, west = 0;
                for (int y = 1; y < n - 1; y++)
                {
                    for (int x = 1; x < n - 1; x++)
                    {
                        var v = px[y * n + x];
                        lo = Mathf.Min(lo, v.x);
                        hi = Mathf.Max(hi, v.x);
                        shift = Mathf.Max(shift, Mathf.Sqrt(v.y * v.y + v.z * v.z));
                        jump = Mathf.Max(jump, Mathf.Abs(v.x - h(0, x - 1, y)));
                        north += Mathf.Abs(h(1, x, y) - h(0, x, y + 1));
                        flipped += Mathf.Abs(h(1, x, y) - h(0, x, y - 1));
                        east += Mathf.Abs(h(2, x, y) - h(0, x + 1, y));
                        west += Mathf.Abs(h(2, x, y) - h(0, x - 1, y));
                    }
                }

                float cells = (n - 2) * (n - 2);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "WaterBench: probe waves {0} swell {1}: height {2:F2} .. {3:F2} m, shift up to {4:F2} m, biggest step between 13 m points {5:F2} m; "
                    + "block moved north vs row above {6:F4} m / row below {7:F4} m, moved east vs column right {8:F4} m / left {9:F4} m (mean differences; first ~0 = right way round)",
                    parts.x, parts.y, lo, hi, shift, jump, north / cells, flipped / cells, east / cells, west / cells));
                if (parts.x + parts.y > 0)
                {
                    foreach (float fine in new[] { 1f, 6f })   // grid spacing, m: the short wind waves / the long ones and the swell
                    {
                        var fo = new Vector4[slots];
                        fo[0] = new Vector4(-fine * (n - 1) / 2, 0, -fine * (n - 1) / 2, 0);
                        pm.SetVectorArray("_ProbeOrigins", fo);
                        pm.SetVectorArray("_ProbeStepXs", Enumerable.Repeat(new Vector4(fine, 0, 0, n), slots).ToArray());
                        pm.SetVectorArray("_ProbeStepYs", Enumerable.Repeat(new Vector4(0, 0, fine, n), slots).ToArray());
                        pm.SetFloat("_ProbeCount", 1);
                        Graphics.Blit(null, rt, pm, 0);
                        var fr = UnityEngine.Rendering.AsyncGPUReadback.Request(rt, 0, 0, n, 0, n, 0, 1, TextureFormat.RGBAFloat);
                        fr.WaitForCompletion();
                        var fp = fr.GetData<Vector4>().ToArray();
                        Debug.Log("WaterBench: probe waves " + parts.x + " swell " + parts.y + ", " + fine + " m grid: " + Squeeze(n, fine, (x, y) => fp[y * n + x]));
                    }
                }
            }

            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(pm);
            var anchor = new Matrix4x4(new Vector4(1, 0, 0, 0), new Vector4(0, 0, 1, 0), new Vector4(0, 1, 0, 0), new Vector4(0, 0, 0, 1));
            foreach (int craft in new[] { 1, 5, 20 })
            {
                foreach (int parts in new[] { 20, 100 })
                {
                    Debug.Log("WaterBench: boat cost " + Weather.BoatWaves.BenchCost(ps, near, anchor, craft, parts));
                }
            }
        }

        private static void SetOverlay(Material m, float u, float swellHs)
        {
            m.SetFloat("_HalfRes", 1);
            m.SetTexture("_SeaPatternTex", Texture2D.whiteTexture);
            m.SetFloat("_WaveLift", 0.21f * u * u / 9.81f + 1.5f * swellHs + 0.5f);
            m.SetFloat("_WaveLiftDist", 2400);
            m.SetVector("_PlanetCenterWorld", new Vector4(0, -PlanetRadius, 0, 0));
            m.SetMatrix("_WorldToAnchor", new Matrix4x4(new Vector4(1, 0, 0, 0), new Vector4(0, 0, 1, 0), new Vector4(0, 1, 0, 0), new Vector4(0, 0, 0, 1)));
            m.renderQueue = 2960;
        }

        // Juno-like sea tiles round the camera: a quadtree of square tiles of 25 x 25 vertices, the smallest 476 m (~20 m
        // apart; logged in game: 476-951 m near tiles), split while the camera is closer than one tile size; on the planet's
        // sphere, vertex alpha = water depth (island 3 km ahead), uv3.w packed as Juno's tiles. One mesh per tile with real
        // bounds, so Unity drops tiles out of view as in game.
        private static List<Mesh> BuildOceanTiles(Vector2 camera)
        {
            const float smallest = 476, rootHalf = smallest * 512;
            var tiles = new List<Mesh>();
            void Node(float cx, float cz, float size)
            {
                float dx = Mathf.Max(Mathf.Abs(camera.x - cx) - size / 2, 0), dz = Mathf.Max(Mathf.Abs(camera.y - cz) - size / 2, 0);
                if (size > smallest * 1.5f && Mathf.Sqrt(dx * dx + dz * dz) < size)
                {
                    float q = size / 4;
                    Node(cx - q, cz - q, size / 2);
                    Node(cx + q, cz - q, size / 2);
                    Node(cx - q, cz + q, size / 2);
                    Node(cx + q, cz + q, size / 2);
                    return;
                }

                var t = BuildTile(cx, cz, size);
                if (t != null)
                {
                    tiles.Add(t);
                }
            }

            Node(0, 0, 2 * rootHalf);
            return tiles;
        }

        private static Mesh BuildTile(float cx, float cz, float size)
        {
            const int n = 25;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var uv = new List<Vector4>();
            var uv2 = new List<Vector4>();
            var uv3 = new List<Vector4>();
            var land = new List<bool>();
            var center = new Vector3(0, -PlanetRadius, 0);
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    float x = cx + size * (i / (n - 1f) - 0.5f), z = cz + size * (j / (n - 1f) - 0.5f);
                    var p = center + new Vector3(x, PlanetRadius, z).normalized * PlanetRadius;
                    verts.Add(p);
                    normals.Add((p - center).normalized);
                    colors.Add(new Color(0.03f, 0.15f, 0.25f, Mathf.Max(Depth(x, z), 0.3f)));
                    land.Add(Depth(x, z) < -1);
                    uv.Add(new Vector4(x / 100, z / 100, x / 1000, z / 1000));
                    uv2.Add(new Vector4(0, 0, 0, 1 / 2.55f));
                    uv3.Add(new Vector4(1 / 2.55f, 1 / 2.55f, 0.6f / 2.55f, 115 / 255f));   // reflection, transparency depth, transparency
                }
            }

            var tris = new List<int>();
            for (int j = 0; j + 1 < n; j++)
            {
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                    if (land[a] && land[b] && land[c] && land[d])
                    {
                        continue;
                    }

                    tris.AddRange(new[] { a, c, b, b, c, d });
                }
            }

            if (tris.Count == 0)
            {
                return null;
            }

            var mesh = new Mesh { name = "WaterBenchTile" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, uv2);
            mesh.SetUVs(2, uv3);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var bounds = mesh.bounds;
            bounds.Expand(80);   // waves move the surface up to tens of m
            mesh.bounds = bounds;
            return mesh;
        }

        // The island: sand rising 3 % from the waterline, on the planet's sphere like the ocean.
        private static Mesh BuildIsland()
        {
            const int rings = 60, seg = 128;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var center = new Vector3(0, -PlanetRadius, 0);
            for (int i = 0; i <= rings; i++)
            {
                float r = (IslandRadius + 20) * i / rings;
                for (int s = 0; s < seg; s++)
                {
                    float a = 2 * Mathf.PI * s / seg, x = r * Mathf.Cos(a), z = IslandZ + r * Mathf.Sin(a);
                    var p = center + new Vector3(x, PlanetRadius, z).normalized * (PlanetRadius - Depth(x, z) + 0.1f);
                    verts.Add(p);
                }
            }

            for (int i = 0; i < rings; i++)
            {
                for (int s = 0; s < seg; s++)
                {
                    int a = i * seg + s, b = i * seg + (s + 1) % seg, c = a + seg, d = b + seg;
                    tris.AddRange(new[] { a, b, c, b, d, c });
                }
            }

            var mesh = new Mesh { name = "WaterBenchIsland", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            return mesh;
        }

        // Swell delay (coast map G, m): near the island the crests bend round to run along the beach, as CoastMap's delay
        // makes them in game; open sea straight (swell travel angle _swellAngle, as SetVind).
        private static float Delay(float x, float z)
        {
            float along = x * Mathf.Cos(_swellAngle) + z * Mathf.Sin(_swellAngle);
            float toShore = Mathf.Sqrt(x * x + (z - IslandZ) * (z - IslandZ)) - IslandRadius;
            float w = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(90, 10, Depth(x, z)));
            return w * (-toShore - along);
        }

        // Water depth, m: 400 m open sea, a beach sloping 3 % around a round island 3 km ahead.
        private static float Depth(float x, float z)
        {
            float d = Mathf.Sqrt(x * x + (z - IslandZ) * (z - IslandZ)) - IslandRadius;
            return Mathf.Clamp(d * 0.03f, -5, 400);
        }

        // Coast map (R depth m, G swell delay, BA its gradient) and fetch map (R wind fetch km, G swell shelter km) over 12 km.
        private static Texture2D MakeCoast(out Texture2D fetch, out Vector4 rect)
        {
            const int n = 512;
            const float extent = 12000;
            rect = new Vector4(-extent / 2, IslandZ - extent / 2, extent, 1);
            var c = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            fetch = new Texture2D(n, n, TextureFormat.RGBAFloat, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var cp = new Color[n * n];
            var fp = new Color[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    float wx = rect.x + (x + 0.5f) / n * extent, wz = rect.y + (y + 0.5f) / n * extent;
                    float dD = Delay(wx, wz);
                    cp[y * n + x] = new Color(Depth(wx, wz), dD, Delay(wx + 1, wz) - dD, Delay(wx, wz + 1) - dD);
                    fp[y * n + x] = new Color(100, 100, 0, Mathf.Max(0, Mathf.Sqrt(wx * wx + (wz - IslandZ) * (wz - IslandZ)) - IslandRadius) / 1000);   // A: distance to land, km
                }
            }

            c.SetPixels(cp);
            c.Apply(false);
            fetch.SetPixels(fp);
            fetch.Apply(false);
            return c;
        }

        // The sea layer's 64^3 lattice of random values (WhitecapLayer makes the real one).
        private static Texture3D MakeNoise()
        {
            var t = new Texture3D(64, 64, 64, TextureFormat.R8, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var rnd = new System.Random(7);
            var px = new Color32[64 * 64 * 64];
            for (int i = 0; i < px.Length; i++)
            {
                px[i] = new Color32((byte)rnd.Next(256), 0, 0, 255);
            }

            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        // A tileable wind sea of 40 random waves (integer wave numbers, mostly downwind, k^-2.5 amplitudes): displacement map
        // (x east shift, y height, z north shift, m; heightShare of Pierson-Moskowitz Hs) and the normal map (a = x, g = y,
        // b = z, slopes scaled to slopeShare of Cox-Munk), like LiveWaves' tiles.
        private static Texture _benchNorm2, _benchFoam0, _benchFoam1;
        private static float _benchSmall, _lastFoamLevel, _benchLevel0, _benchLevel1;
        private static bool _benchFoamSim;
        private static List<Vector4> _lastWaves;
        private static float _lastHScale;

        // Lasting foam as LiveWaves.UpdateFoam makes it (Jacobian of the sideways movement, made below a level, fading by e in
        // 3 s), for the waves of the last MakeWaves over the 9 s before t = 0 (the drawn moment), on 128 x 128; the level is
        // found so the foam (r > 0.5) covers target, as the game steers it.
        private static Texture2D FoamSim(List<Vector4> waves, float hScale, float length, float choppy, float target)
        {
            const int M = 128, Steps = 60;
            const float Dt = 0.15f;
            var jac = new float[Steps][];
            for (int st = 0; st < Steps; st++)
            {
                float t = -(Steps - 1 - st) * Dt;
                var j = jac[st] = new float[M * M];
                for (int y = 0; y < M; y++)
                {
                    for (int x = 0; x < M; x++)
                    {
                        float px = (float)x / M * length, py = (float)y / M * length, dxx = 0, dyy = 0, dxy = 0;
                        foreach (var wv in waves)
                        {
                            float k = Mathf.Sqrt(wv.x * wv.x + wv.y * wv.y);
                            float sn = -Mathf.Sin(wv.x * px + wv.y * py + wv.w - Mathf.Sqrt(9.81f * k) * t) * wv.z / k;   // squeezed at crests
                            dxx += wv.x * wv.x * sn;
                            dyy += wv.y * wv.y * sn;
                            dxy += wv.x * wv.y * sn;
                        }

                        float c = choppy * hScale;
                        j[y * M + x] = (1 + c * dxx) * (1 + c * dyy) - c * c * dxy * dxy;
                    }
                }
            }

            float decay = Mathf.Exp(-Dt / 3), lo = -2, hi = 2;
            float[] last = new float[M * M], made = new float[M * M];
            void Simulate(float bias)
            {
                Array.Clear(last, 0, last.Length);
                for (int st = 0; st < Steps; st++)
                {
                    for (int i = 0; i < last.Length; i++)
                    {
                        made[i] = Mathf.Clamp01((bias - jac[st][i]) / 0.15f);
                        last[i] = Mathf.Max(last[i] * decay, made[i]);
                    }
                }
            }

            for (int it = 0; it < 24 && target > 1e-5f; it++)
            {
                float mid = 0.5f * (lo + hi);
                Simulate(mid);
                float cover = made.Count(v => v > 0.5f) / (float)made.Length;
                if (cover < 0.35f * target)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            Simulate(target > 1e-5f ? 0.5f * (lo + hi) : -10);
            var sorted = last.OrderByDescending(v => v).ToArray();
            float level = Mathf.Clamp(sorted[Mathf.Clamp((int)(0.4f * target * sorted.Length), 0, sorted.Length - 1)], 0.02f, 0.95f);
            _lastFoamLevel = level;
            Debug.Log("WaterBench: foam bias " + (0.5f * (lo + hi)).ToString("F3") + ", lasting level " + level.ToString("F3") + " for " + (target * 100).ToString("F2") + " % on a "
                + length.ToString("F0") + " m tile; breaking now " + (made.Count(v => v > 0.5f) * 100f / made.Length).ToString("F2") + " %, lasting " + (last.Count(v => v > level) * 100f / last.Length).ToString("F2") + " %");
            var tex = new Texture2D(M, M, TextureFormat.RGBAHalf, false, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            tex.SetPixels(Enumerable.Range(0, M * M).Select(i => new Color(last[i], made[i], 0, 0)).ToArray());
            tex.Apply(false);
            return tex;
        }

        // minMode: the longest wave, in waves per tile (the fine tile: LiveWaves.FineCut).
        private static Texture2D MakeWaves(float length, float u, float heightShare, float slopeShare, int seed, out Texture2D normals, float minMode = 2)
        {
            var rnd = new System.Random(seed);
            var waves = new List<Vector4>();   // kx, ky (rad/m), amplitude, phase
            // Directions spread round the wind (cos^2, within 35 degrees) like the game's spectrum: a square spread up to 45
            // degrees let a few long waves far off the wind dominate (crests running onshore in the surf previews).
            while (waves.Count < 80)
            {
                float m = minMode + (40 - minMode) * (float)rnd.NextDouble(), th = 0.6f * (2 * (float)rnd.NextDouble() - 1);
                int mx = Mathf.RoundToInt(m * Mathf.Cos(th)), my = Mathf.RoundToInt(m * Mathf.Sin(th));
                float a = Mathf.Atan2(my, mx);
                if (mx < 1 || Mathf.Abs(a) > 0.6f)
                {
                    continue;
                }

                float spread = Mathf.Cos(a) * Mathf.Cos(a);
                float kx = 2 * Mathf.PI * (_onshore ? my : mx) / length, ky = 2 * Mathf.PI * (_onshore ? mx : my) / length, k = Mathf.Sqrt(kx * kx + ky * ky);
                waves.Add(new Vector4(kx, ky, Mathf.Pow(k, -2.5f) * spread * (float)rnd.NextDouble(), (float)(rnd.NextDouble() * 2 * Math.PI)));
            }

            double var = 0, slopeVar = 0;
            foreach (var wv in waves)
            {
                var += wv.z * wv.z / 2;
                slopeVar += wv.z * wv.z * (wv.x * wv.x + wv.y * wv.y) / 2;
            }

            float hs = 0.21f * u * u / 9.81f;
            float hScale = Mathf.Sqrt(hs * hs / 16 * heightShare / (float)var);
            float sScale = Mathf.Sqrt((0.003f + 0.00512f * u) * slopeShare / (float)slopeVar);
            var disp = new Texture2D(N, N, TextureFormat.RGBAHalf, false, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            normals = new Texture2D(N, N, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var dp = new Color[N * N];
            var np = new Color32[N * N];
            for (int y = 0; y < N; y++)
            {
                for (int x = 0; x < N; x++)
                {
                    float px = (float)x / N * length, py = (float)y / N * length;
                    float hgt = 0, dx = 0, dy = 0, sx = 0, sy = 0;
                    foreach (var wv in waves)
                    {
                        float k = Mathf.Sqrt(wv.x * wv.x + wv.y * wv.y), ph = wv.x * px + wv.y * py + wv.w;
                        float s = Mathf.Sin(ph), c = Mathf.Cos(ph);
                        hgt += wv.z * s;
                        dx += wv.z * wv.x / k * c;   // toward the crests (h = sin: shift +k/|k| cos), as LiveWaves.compute
                        dy += wv.z * wv.y / k * c;
                        sx += wv.z * wv.x * c;
                        sy += wv.z * wv.y * c;
                    }

                    dp[y * N + x] = new Color(dx * hScale, hgt * hScale, dy * hScale, 0);
                    var nrm = new Vector3(-sx * sScale, -sy * sScale, 1).normalized;
                    np[y * N + x] = new Color32(128, (byte)(nrm.y * 127.5f + 127.5f), (byte)(nrm.z * 127.5f + 127.5f), (byte)(nrm.x * 127.5f + 127.5f));
                }
            }

            disp.SetPixels(dp);
            disp.Apply(false);
            _lastWaves = waves;
            _lastHScale = hScale;
            normals.SetPixels32(np);
            normals.Apply(true);
            return disp;
        }

        private static Texture2D Solid(Color c, bool linear)
        {
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, linear);
            t.SetPixels(Enumerable.Repeat(c, 16).ToArray());
            t.Apply(false);
            return t;
        }

        // Reading one pixel back waits until the GPU has finished all earlier work.
        private static void Sync(RenderTexture rt, Texture2D sync)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            sync.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = prev;
        }

        private static float SyncOverhead(RenderTexture rt, Texture2D sync)
        {
            var samples = new List<double>();
            var sw = new Stopwatch();
            for (int i = 0; i < 40; i++)
            {
                Sync(rt, sync);
                sw.Restart();
                Sync(rt, sync);
                if (i >= 8)
                {
                    samples.Add(sw.Elapsed.TotalMilliseconds);
                }
            }

            samples.Sort();
            return (float)samples[samples.Count / 2];
        }

        private static void WritePng(RenderTexture src, string path)
        {
            var srgb = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, srgb);
            var prev = RenderTexture.active;
            RenderTexture.active = srgb;
            var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0, false);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(srgb);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static string Hash(string s)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", string.Empty).Substring(0, 8);
            }
        }

        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
