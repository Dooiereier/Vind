namespace Weather.Tests
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using UnityEditor;
    using UnityEngine;
    using Stopwatch = System.Diagnostics.Stopwatch;

    /// <summary>
    /// Editor-only checks for thermals (Drafts/thermals-plan.md §8.1), no game: height profile, the air balancing out over
    /// 10 × 10 km, sun and wind factors, Off cost and timing (10⁶ samples; 20 craft per physics step). Synthetic flat land on a
    /// Droo-sized planet, sun overhead. Report: .utmp/thermals-bench.txt. Run with the Weather project closed in the editor:
    ///   Unity.exe -batchmode -projectPath . -executeMethod Weather.Tests.ThermalsBench.Run -logFile .utmp/thermals-bench.log
    /// </summary>
    public static class ThermalsBench
    {
        private const double Radius = 1274200;
        private const double GroundHeight = 100;

        public static void Run()
        {
            int code = 0;
            var report = new StringBuilder();
            try
            {
                Bench(report);
            }
            catch (Exception e)
            {
                report.AppendLine("FAILED: " + e);
                code = 1;
            }

            Directory.CreateDirectory(".utmp");
            File.WriteAllText(".utmp/thermals-bench.txt", report.ToString());
            Debug.Log("[ThermalsBench]\n" + report);
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        private static void Bench(StringBuilder o)
        {
            var c = CultureInfo.InvariantCulture;
            Vector3d centre = Dir(0.3, 1.0);
            Vector3d east = new Vector3d(-Math.Sin(1.0), 0, Math.Cos(1.0)).normalized;
            Vector3d north = Vector3d.Cross(centre, east).normalized;
            var sun = new Vector3d[SunAngle.Samples];
            for (int i = 0; i < sun.Length; i++)
            {
                sun[i] = centre; // noon overhead, all morning hour too: S = S_day = 1, zi = 2000 m
            }

            // 1. Height profile for zi 1500 m, core 3 m/s.
            o.AppendLine("1. Profile (zi 1500 m, w0 3 m/s): z m -> core w m/s, radius m");
            foreach (double z in new[] { 25, 50, 100, 200, 350, 500, 750, 1000, 1200, 1340, 1400 })
            {
                double p = ThermalField.Profile(z / 1500, 1500, out double radius);
                o.AppendLine(string.Format(c, "   {0,5:F0}  {1,5:F2}  {2,5:F0}", z, 3 * p, radius));
            }

            // 2. Balance: mean vertical air over 10 x 10 km (100 m grid) at several heights, calm and 3 m/s wind.
            o.AppendLine("2. Balance over 10 x 10 km (Normal, sun overhead): height, wind -> mean, max, min m/s, active columns");
            foreach (double wind in new[] { 0.0, 3.0 })
            {
                Vector3d lean = east * wind;
                foreach (double z in new[] { 150.0, 400, 800, 1200 })
                {
                    double worst = 0;
                    foreach (double time in new[] { 30000.0, 30400, 31000 })
                    {
                        var field = Flat();
                        double sum = 0, max = double.MinValue, min = double.MaxValue;
                        int n = 0, lift = 0;
                        for (int a = -50; a < 50; a++)
                        {
                            for (int b = -50; b < 50; b++)
                            {
                                Vector3d p = Position(centre, east, north, a * 100 + 50, b * 100 + 50, z);
                                field.Evaluate(p, time, sun, 1.0, wind, lean, 1, out double w, out _);
                                sum += w;
                                max = Math.Max(max, w);
                                min = Math.Min(min, w);
                                lift += w > 0.5 ? 1 : 0;
                                n++;
                            }
                        }

                        double mean = sum / n;
                        worst = Math.Abs(mean) > Math.Abs(worst) ? mean : worst;
                        o.AppendLine(string.Format(c, "   z {0,5:F0}  U {1:F0}  t {2,6:F0}: mean {3:+0.000;-0.000}  max {4:+0.00;-0.00}  min {5:+0.00;-0.00}  lift>0.5 {6:F1} %",
                            z, wind, time, mean, max, min, 100.0 * lift / n));
                    }

                    o.AppendLine(string.Format(c, "   => worst mean {0:+0.000;-0.000} m/s ({1})", worst, Math.Abs(worst) <= 0.05 ? "PASS, within 0.05" : "FAIL"));
                }
            }

            // Strong level: the core cap.
            {
                var field = Flat();
                double max = 0;
                for (int a = -50; a < 50; a++)
                {
                    for (int b = -50; b < 50; b++)
                    {
                        field.Evaluate(Position(centre, east, north, a * 100 + 50, b * 100 + 50, 450), 30400, sun, 1.5, 0, Vector3d.zero, 1, out double w, out _);
                        max = Math.Max(max, w);
                    }
                }

                o.AppendLine(string.Format(c, "   Strong, 450 m: strongest lift {0:F2} m/s (cap {1:F0}) {2}", max, ThermalField.MaxCore, max <= ThermalField.MaxCore + 1e-9 ? "PASS" : "FAIL"));
            }

            // Sea: no lift anywhere over water.
            {
                var sea = new ThermalField(Radius, 1234, true, 0, d => -50);
                double max = double.MinValue;
                for (int a = -20; a < 20; a++)
                {
                    for (int b = -20; b < 20; b++)
                    {
                        sea.Evaluate(Position(centre, east, north, a * 250, b * 250, 400), 30400, sun, 1.5, 0, Vector3d.zero, 1, out double w, out _);
                        max = Math.Max(max, w);
                    }
                }

                o.AppendLine(string.Format(c, "   Over the sea: strongest vertical {0:+0.00;-0.00} m/s {1}", max, max <= 0 ? "PASS" : "FAIL"));
            }

            // 3. Sun factor S on a 24 h day at the equator (equinox), ground lag 1.5 h.
            o.AppendLine("3. Sun factor S (24 h day, equator, lag 1.5 h):");
            foreach (double hour in new[] { 9.0, 12, 13.5, 15, 17, 18, 21, 0 })
            {
                double lagged = hour - 1.5;
                double elevation = 90 - 15 * Math.Abs(((lagged + 24) % 24) - 12);
                double s = SunAngle.Heating(Math.Sin(elevation * Math.PI / 180));
                o.AppendLine(string.Format(c, "   {0,4:F1} h: sun at the lagged time {1,4:F0} deg -> S {2:F2}", hour, elevation, s));
            }

            // 4. Wind factor W.
            o.AppendLine("4. Wind factor W: " + string.Join(", ", Array.ConvertAll(new[] { 3.0, 7, 9, 11, 13, 14 },
                u => string.Format(c, "{0:F0} m/s {1:F2}", u, 1 - SunAngle.SmoothStep(7, 13, u)))));

            // 5. Timing: 10^6 samples moving through the field (terrain only on new cells / cycles).
            {
                var field = Flat();
                const int count = 1000000;
                double sink = 0;
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < count; i++)
                {
                    double t = 30000 + i * 0.02;
                    Vector3d p = Position(centre, east, north, -20000 + i * 0.04, 300 * Math.Sin(i * 1e-5), 600);
                    field.Evaluate(p, t, sun, 1, 3, east * 3, 1, out double w, out double s);
                    sink += w + s;
                }

                watch.Stop();
                double perSample = watch.Elapsed.TotalMilliseconds * 1000 / count;
                o.AppendLine(string.Format(c, "5. Timing: {0:F3} us per sample over 10^6 samples (40 km flown), {1} spots cached (check {2:F1})", perSample, field.CachedSpots, sink % 100));

                // 20 craft, each one sample per physics step, spread over 20 km.
                var fields = Flat();
                const int steps = 20000;
                watch.Restart();
                for (int step = 0; step < steps; step++)
                {
                    double t = 30000 + step * 0.02;
                    for (int craft = 0; craft < 20; craft++)
                    {
                        Vector3d p = Position(centre, east, north, -10000 + craft * 1000 + step * 0.6, craft * 500 - 5000, 300 + craft * 40);
                        fields.Evaluate(p, t, sun, 1, 3, east * 3, 1, out double w, out _);
                        sink += w;
                    }
                }

                watch.Stop();
                o.AppendLine(string.Format(c, "   20 craft: {0:F4} ms per physics step ({1} steps)", watch.Elapsed.TotalMilliseconds / steps, steps));
            }

            // 6. Off: Thermals.Sample returns at once (no planet needed); compared with an empty call.
            {
                var setting = WeatherSettings.Instance.Thermals;
                int saved = setting.Value;
                setting.Value = 0;
                const int count = 1000000;
                long before = GC.GetTotalMemory(false);
                int collections = GC.CollectionCount(0);
                var watch = Stopwatch.StartNew();
                double sink = 0;
                for (int i = 0; i < count; i++)
                {
                    Thermals.Sample(null, Vector3d.zero, i, 3, 1, Vector3d.zero, 1, out double w, out _);
                    sink += w;
                }

                watch.Stop();
                double off = watch.Elapsed.TotalMilliseconds * 1e6 / count;
                long allocated = GC.GetTotalMemory(false) - before;
                watch.Restart();
                for (int i = 0; i < count; i++)
                {
                    sink += Empty(i, out double w);
                    sink += w;
                }

                watch.Stop();
                double empty = watch.Elapsed.TotalMilliseconds * 1e6 / count;
                setting.Value = saved;
                o.AppendLine(string.Format(c, "6. Off: {0:F1} ns per call vs {1:F1} ns empty call; memory change {2} bytes, GC runs {3} (check {4})",
                    off, empty, allocated, GC.CollectionCount(0) - collections, sink));
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double Empty(int i, out double w)
        {
            w = 0;
            return i < 0 ? 1 : 0;
        }

        private static ThermalField Flat() => new ThermalField(Radius, 1234, true, 0, d => GroundHeight);

        private static Vector3d Dir(double lat, double lon) => new Vector3d(Math.Cos(lat) * Math.Cos(lon), -Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));

        private static Vector3d Position(Vector3d centre, Vector3d east, Vector3d north, double x, double y, double height) =>
            (centre * Radius + east * x + north * y).normalized * (Radius + GroundHeight + height);
    }
}
