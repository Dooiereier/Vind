namespace Weather
{
    using UnityEngine;

    /// <summary>
    /// How big and long the wind sea is (JONSWAP fetch-limited growth, user 2026-12-09): wave wind U (10 m wind, never below
    /// the calm floor), fetch X (m of open water upwind), χ = g X / U². Peak phase speed a U, a = 0.0455 χ^0.33 up to 0.7
    /// (user: waves at most 0.7 x the wind); Hs = min(0.0016 √χ, 0.101) U² / g; both caps meet at χ ≈ 4000 (fully grown).
    /// Calm exemption: below 2 m/s real wind the earlier sea (Phillips peak with lw = U² / g, Hs 0.21 U² / g, no fetch) is kept,
    /// blended to the new law by 3 m/s (Exempt).
    /// </summary>
    public static class WindSea
    {
        /// <summary>Peak phase speed / U of the earlier sea: the frequency-spectrum peak of the Phillips spectrum with lw = U² / g
        /// (k = 0.894 / lw). PeakWind keeps that spectrum shape and moves its peak.</summary>
        public const float AgeCalm = 1.0575f;

        public const float AgeGrown = 0.7f, HsCalm = 0.21f, HsGrown = 0.101f;

        /// <summary>Fetch at which the sea is fully grown, in units of U² (χ = 4000: 4000 / 9.81 ≈ 408).</summary>
        public const float GrownFetchPerU2 = 4000 / 9.81f;

        /// <summary>0 below 2 m/s real wind (the calm sea as before), 1 from 3 m/s (the growth law), smoothstep.</summary>
        public static float Exempt(float realWind) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(2, 3, realWind));

        /// <summary>Wave wind, m/s: max(real wind, calm floor); in calm the earlier √(wind² + floor²).</summary>
        public static float Wind(float realWind, float least)
        {
            realWind = Mathf.Max(realWind, 0);
            return Mathf.Lerp(Mathf.Sqrt(realWind * realWind + least * least), Mathf.Max(realWind, least), Exempt(realWind));
        }

        private static float Chi(float u, float fetch) => float.IsNaN(fetch) || fetch <= 0 ? 1e9f : 9.81f * fetch / Mathf.Max(u * u, 0.01f);

        /// <summary>Wave age a = peak phase speed / U at fetch X, m (NaN or open sea: fully grown).</summary>
        public static float Age(float u, float fetch, float realWind) =>
            Mathf.Lerp(AgeCalm, Mathf.Min(0.0455f * Mathf.Pow(Chi(u, fetch), 0.33f), AgeGrown), Exempt(realWind));

        /// <summary>Significant height of the wind sea, m (before the Wind wave strength slider).</summary>
        public static float Hs(float u, float fetch, float realWind) =>
            Mathf.Lerp(HsCalm, Mathf.Min(0.0016f * Mathf.Sqrt(Chi(u, fetch)), HsGrown), Exempt(realWind)) * u * u / 9.81f;

        /// <summary>The wind whose earlier (Phillips, lw = w² / g) spectrum peaks here: the live-wave spectrum's shape input.</summary>
        public static float PeakWind(float u, float fetch, float realWind) => u * Age(u, fetch, realWind) / AgeCalm;

        /// <summary>Peak wave length, m: 2π (a U)² / g.</summary>
        public static float PeakLength(float u, float fetch, float realWind)
        {
            float c = Age(u, fetch, realWind) * u;
            return 2 * Mathf.PI * c * c / 9.81f;
        }

        /// <summary>Fetch over which the shaders scale the wind sea down (√(X / this)): in calm the earlier 224 U² x lee; with the
        /// growth law the camera's fetch, at most the fully grown fetch, since the spectrum is already made for the camera's
        /// fetch. lee: the Lee length slider.</summary>
        public static float ScaleFetch(float u, float cameraFetch, float realWind, float lee)
        {
            float grown = GrownFetchPerU2 * u * u;
            float limited = float.IsNaN(cameraFetch) ? grown : Mathf.Min(cameraFetch, grown);
            return Mathf.Max(Mathf.Lerp(224 * u * u, limited, Exempt(realWind)) * lee, 200);
        }
    }
}
