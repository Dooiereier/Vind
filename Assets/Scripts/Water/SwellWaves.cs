namespace Weather
{
    using UnityEngine;

    /// <summary>
    /// Real-waves step 2 (Drafts/real-waves-plan.md): the swell as three analytic Gerstner waves, the same trains the sea layer
    /// shades (directions 0 / +0.06 / -0.09 rad, lengths 1 / 0.82 / 0.68, strengths 1 / 0.85 / 0.6 of the swell), so the
    /// picture and, later, the physics can use one formula. Height from the Swell height setting (1.5 m per level, like the
    /// surf), length from Swell length. Not yet the coast bending, lee or the shader's crest bends and sets.
    /// </summary>
    public static class SwellWaves
    {
        private static readonly float[] Angles = { 0, 0.06f, -0.09f };
        private static readonly float[] Lengths = { 1, 0.82f, 0.68f };
        private static readonly float[] Amps = { 1, 0.85f, 0.6f };

        /// <summary>Significant height of the swell, m.</summary>
        public static float Hs => 1.5f * Mathf.Max(WeatherSettings.Instance.SwellHeightNow, 0);

        /// <summary>Gerstner displacement at anchor-frame position xy (m) and time (s): x / z = sideways shift, y = height, m.</summary>
        public static Vector3 Displacement(Vector2 xy, float time)
        {
            float length = Mathf.Max(WeatherSettings.Instance.SwellLengthNow, 10), angle = WhitecapLayer.SwellAngle;
            float sum2 = 0;
            foreach (float a in Amps)
            {
                sum2 += a * a;
            }

            float scale = Hs / (4 * Mathf.Sqrt(sum2 / 2));   // amplitude per unit strength, so 4 x std of the sum = Hs
            var result = Vector3.zero;
            for (int t = 0; t < Amps.Length; t++)
            {
                var dir = new Vector2(Mathf.Cos(angle + Angles[t]), Mathf.Sin(angle + Angles[t]));
                float k = 2 * Mathf.PI / (length * Lengths[t]), w = Mathf.Sqrt(9.81f * k), amp = scale * Amps[t];
                float phase = k * Vector2.Dot(dir, xy) - w * time;
                // Steepness kept below the point where crests fold over (sum of Q k a over the trains at most ~0.8).
                float q = Mathf.Min(0.8f, 0.8f / Mathf.Max(k * amp * Amps.Length, 1e-4f));
                float c = Mathf.Cos(phase), s = Mathf.Sin(phase);
                result += new Vector3(-q * amp * dir.x * s, amp * c, -q * amp * dir.y * s);
            }

            return result;
        }
    }
}
