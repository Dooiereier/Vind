namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Console A/B frame-time bench for the sea (VindBench / VindBenchAll / VindBenchRun / VindBenchStop): warm-up, then
    /// interleaved rounds (ABBA order) switching Water quality levels or parts of the 3D water (bench-only shader switch
    /// _VindBench, NearWaves.BenchOff / BenchQuality); per state frame time, GPU time where Juno's build reports it, Vind's
    /// own CPU time (VindTiming), spectrum rebuilds, garbage collections and hitches; one CSV row per state under
    /// UserData/VindBench/VindBench2.csv. Never changes stored settings; everything is put back at the end.
    /// </summary>
    public sealed class WaterBenchmark : MonoBehaviour
    {
        private const float WarmupSeconds = 4, SettleSeconds = 1;
        private static readonly int BenchId = Shader.PropertyToID("_VindBench");
        private static WaterBenchmark _running;

        private sealed class State
        {
            public string Name;
            public Vector4 Skip;          // _VindBench: far texture, near whitecaps, far dots, surf
            public bool No3D;             // 3D waves off: Juno's water + the full sea layer, and no live-wave heights (FFT) for them
            public bool CoarseTess;       // Juno's tessellation (50 px) near the camera instead of the quality level's
            public int Quality;           // Water quality level 1-3 for this state (0 = the player's setting)
            public readonly List<float> Frame = new List<float>(4096), Gpu = new List<float>(4096), Cpu = new List<float>(4096);
            public int Builds, Gc;        // spectrum rebuilds, gen-0 garbage collections while measuring
        }

        private State[] _states;
        private int _step, _rounds;
        private float _seconds, _phaseEnd;
        private int _phase;   // 0 warm-up, 1 settle, 2 measure
        private string _spot, _startedAt;
        private readonly FrameTiming[] _timing = new FrameTiming[1];

        public static string Start(string spot, int seconds, int rounds) => Start(spot, seconds, rounds, false);

        /// <summary>all: every state (parts switched off one by one); else the Water quality levels and Off.</summary>
        public static string Start(string spot, int seconds, int rounds, bool all)
        {
            if (_running != null)
            {
                return "VindBench: already running (VindBenchStop to cancel).";
            }

            if (!NearWaves.On)
            {
                return "VindBench: switch Sea effects on and Water quality to Low, Medium or High first.";
            }

            var go = new GameObject("VindBench");
            DontDestroyOnLoad(go);
            var b = go.AddComponent<WaterBenchmark>();
            b._spot = string.IsNullOrEmpty(spot) ? "unnamed" : spot;
            b._seconds = Mathf.Clamp(seconds, 2, 30);
            b._rounds = Mathf.Clamp(rounds, 1, 6);
            b._startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            // water_off = Water quality Off exactly: Juno's water, the sea layer's own whitecaps and surf, no live-wave heights.
            b._states = all
                ? new[]
                {
                    new State { Name = "all_on" },
                    new State { Name = "quality_high", Quality = 3 },
                    new State { Name = "quality_medium", Quality = 2 },
                    new State { Name = "quality_low", Quality = 1 },
                    new State { Name = "far_texture_off", Skip = new Vector4(1, 0, 0, 0) },
                    new State { Name = "near_whitecaps_off", Skip = new Vector4(0, 1, 0, 0) },
                    new State { Name = "far_dots_off", Skip = new Vector4(0, 0, 1, 0) },
                    new State { Name = "surf_off", Skip = new Vector4(0, 0, 0, 1) },
                    new State { Name = "all_four_off", Skip = new Vector4(1, 1, 1, 1) },
                    new State { Name = "coarse_tessellation", CoarseTess = true },
                    new State { Name = "water_off", No3D = true },
                }
                : new[]
                {
                    new State { Name = "all_on" },
                    new State { Name = "quality_high", Quality = 3 },
                    new State { Name = "quality_medium", Quality = 2 },
                    new State { Name = "quality_low", Quality = 1 },
                    new State { Name = "water_off", No3D = true },
                };
            _running = b;
            Apply(b._states[0]);
            b.Enter(0, WarmupSeconds);
            FrameTimingManager.CaptureFrameTimings();
            float total = WarmupSeconds + b._rounds * b._states.Length * (SettleSeconds + b._seconds);
            string msg = "VindBench '" + b._spot + "' started: " + b._rounds + " rounds x " + b._states.Length + " states x " + b._seconds.ToString("0") + " s, about " + total.ToString("0") + " s. Keep the camera still.";
            if (QualitySettings.vSyncCount > 0 || Application.targetFrameRate > 0)
            {
                msg += " VSync or an FPS cap is on: frame times may be capped.";
            }

            if (!FrameTimingManager.IsFeatureEnabled())
            {
                msg += " GPU timings are not available in this Juno build: compare the frame time medians (p50).";
            }

            Debug.Log(Mod.LogPrefix + msg);
            return msg;
        }

        public static string Stop()
        {
            if (_running == null)
            {
                return "VindBench: not running.";
            }

            _running.End(null);
            return "VindBench: stopped, everything restored.";
        }

        private State Current
        {
            get
            {
                int n = _states.Length, round = _step / n, i = _step % n;
                return _states[(round & 1) == 0 ? i : n - 1 - i];
            }
        }

        private void Enter(int phase, float seconds)
        {
            _phase = phase;
            _phaseEnd = Time.unscaledTime + seconds;
        }

        private static void Apply(State s)
        {
            Shader.SetGlobalVector(BenchId, s.Skip);
            NearWaves.BenchOff = s.No3D;
            NearWaves.BenchTessellation = s.CoarseTess ? 50 : 0;
            NearWaves.BenchQuality = s.Quality;
        }

        private int _gcAtStart;

        private void Update()
        {
            FrameTimingManager.CaptureFrameTimings();
            if (_phase == 2)
            {
                var st = Current;
                st.Frame.Add(Time.unscaledDeltaTime * 1000);
                st.Cpu.Add(VindTiming.Ms(VindTiming.LiveTicks + VindTiming.LayerTicks));
                st.Builds += VindTiming.SpectrumBuilds;
                if (FrameTimingManager.GetLatestTimings(1, _timing) > 0 && _timing[0].gpuFrameTime > 0)
                {
                    st.Gpu.Add((float)_timing[0].gpuFrameTime);
                }
            }

            VindTiming.Clear();
            if (Time.unscaledTime < _phaseEnd)
            {
                return;
            }

            if (_phase == 2)
            {
                Current.Gc += GC.CollectionCount(0) - _gcAtStart;
                _step++;
                if (_step >= _rounds * _states.Length)
                {
                    End(WriteCsv());
                    return;
                }

                Apply(Current);
            }

            Enter(_phase == 1 ? 2 : 1, _phase == 1 ? _seconds : SettleSeconds);
            _gcAtStart = GC.CollectionCount(0);
        }

        private void End(string result)
        {
            Apply(new State());
            Shader.SetGlobalVector(BenchId, Vector4.zero);
            _running = null;
            Debug.Log(Mod.LogPrefix + (result ?? "VindBench stopped."));
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_running == this)
            {
                Apply(new State());
                _running = null;
            }
        }

        private string WriteCsv()
        {
            var sb = new StringBuilder("VindBench '" + _spot + "' (ms, frame p50 / Vind CPU avg; hitches = frames over 1.5 x p50):");
            float baseFrame = Pct(_states[0].Frame, 0.5f), baseGpu = Avg(_states[0].Gpu);
            foreach (var s in _states)
            {
                sb.Append(' ').Append(s.Name).Append(' ').Append(F(Pct(s.Frame, 0.5f))).Append('/').Append(F(Avg(s.Cpu)));
            }

            try
            {
                string folder = Path.Combine(Application.persistentDataPath, "UserData", "VindBench");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, "VindBench2.csv");
                var csv = new StringBuilder();
                if (!File.Exists(path))
                {
                    csv.Append("date,spot,resolution,vsync,target_fps,water_quality,wind_ms,wave_size,seconds,rounds,state,frames,frame_avg,frame_p50,frame_p95,hitches,vind_cpu_avg,vind_cpu_max,spectrum_builds,gc_count,gpu_frames,gpu_avg,gpu_p50,saved_p50_vs_all_on_ms,saved_vs_all_on_gpu_ms\n");
                }

                var s0 = WeatherSettings.Instance;
                foreach (var s in _states)
                {
                    float fp = Pct(s.Frame, 0.5f), ga = Avg(s.Gpu);
                    int hitches = 0;
                    foreach (float f in s.Frame)
                    {
                        hitches += f > 1.5f * fp ? 1 : 0;
                    }

                    csv.Append(string.Join(",", _startedAt, _spot.Replace(",", " "), Screen.width + "x" + Screen.height, QualitySettings.vSyncCount.ToString(CultureInfo.InvariantCulture),
                        Application.targetFrameRate.ToString(CultureInfo.InvariantCulture), s0.WaterQuality.Value.ToString(CultureInfo.InvariantCulture), F(s0.SurfaceWindSpeed.Value), F(s0.LiveSize.Value), F(_seconds),
                        _rounds.ToString(CultureInfo.InvariantCulture), s.Name, s.Frame.Count.ToString(CultureInfo.InvariantCulture), F(Avg(s.Frame)), F(fp), F(Pct(s.Frame, 0.95f)),
                        hitches.ToString(CultureInfo.InvariantCulture), F(Avg(s.Cpu)), F(Pct(s.Cpu, 1)), s.Builds.ToString(CultureInfo.InvariantCulture), s.Gc.ToString(CultureInfo.InvariantCulture),
                        s.Gpu.Count.ToString(CultureInfo.InvariantCulture), s.Gpu.Count > 0 ? F(ga) : "", s.Gpu.Count > 0 ? F(Pct(s.Gpu, 0.5f)) : "",
                        F(baseFrame - fp), s.Gpu.Count > 0 && _states[0].Gpu.Count > 0 ? F(baseGpu - ga) : "")).Append('\n');
                }

                File.AppendAllText(path, csv.ToString(), new UTF8Encoding(false));
                sb.Append("; CSV: ").Append(path);
            }
            catch (Exception e)
            {
                sb.Append("; CSV failed: ").Append(e.Message);
            }

            return sb.ToString();
        }

        private static float Avg(List<float> v)
        {
            if (v.Count == 0)
            {
                return 0;
            }

            double sum = 0;
            foreach (float x in v)
            {
                sum += x;
            }

            return (float)(sum / v.Count);
        }

        private static float Pct(List<float> v, float p)
        {
            if (v.Count == 0)
            {
                return 0;
            }

            var c = new List<float>(v);
            c.Sort();
            return c[Mathf.Clamp((int)(p * (c.Count - 1)), 0, c.Count - 1)];
        }

        private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
