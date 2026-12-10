namespace Weather
{
    using System.Diagnostics;

    /// <summary>
    /// CPU time of Vind's per-frame sea work, summed until the frame-time bench (WaterBenchmark) reads and clears it: live waves
    /// (spectrum, FFT dispatch, map copies) and the sea draw hook (3D water material, sea layer setup). Stopwatch ticks.
    /// </summary>
    public static class VindTiming
    {
        public static long LiveTicks, LayerTicks, SpectrumTicks;
        public static int SpectrumBuilds;

        public static long Now => Stopwatch.GetTimestamp();

        public static float Ms(long ticks) => (float)(ticks * 1000.0 / Stopwatch.Frequency);

        public static void Clear()
        {
            LiveTicks = LayerTicks = SpectrumTicks = 0;
            SpectrumBuilds = 0;
        }
    }
}
