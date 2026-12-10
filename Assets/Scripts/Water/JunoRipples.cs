namespace Weather
{
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Experiments on Juno's own ripple textures (user: they move in another direction than the wind; Juno's water material
    /// has no direction or ripple-speed setting, see the logged material). The two normal maps on the shared water material
    /// (_WaveNormalMap "WaterBump" fine, _WaveNormalMap2 "MediumWaves_norm") can be swapped for a flat one (Settings: Juno
    /// ripples), and their texture offsets slid along the wind each frame (test: works only if Juno's shader uses them).
    /// Everything is put back when leaving the flight or switching off.
    /// </summary>
    public static class JunoRipples
    {
        private static readonly string[] Maps = { "_WaveNormalMap", "_WaveNormalMap2" };
        private static Material _material;
        private static Texture[] _original;
        private static Vector2[] _originalOffset;

        /// <summary>Applies the settings to Juno's water material (called once per frame from the whitecap layer).</summary>
        /// <param name="windAngle">Downwind direction in the anchor frame (east = x, north = y), radians.</param>
        public static void Apply(Material water, float windAngle, float windSpeed)
        {
            if (water == null || !water.HasProperty(Maps[0]))
            {
                return;
            }

            if (_material != water)
            {
                Restore();
                _material = water;
                _original = new Texture[Maps.Length];
                _originalOffset = new Vector2[Maps.Length];
                for (int i = 0; i < Maps.Length; i++)
                {
                    if (water.HasProperty(Maps[i]))
                    {
                        _original[i] = water.GetTexture(Maps[i]);
                        _originalOffset[i] = water.GetTextureOffset(Maps[i]);
                    }
                }
            }

            var s = WeatherSettings.Instance;
            LiveWaves.Update(windSpeed, windAngle, _original[0]);
            int mode = s.JunoRipples.Value; // 0 normal, 1 fine off, 2 all off
            for (int i = 0; i < Maps.Length; i++)
            {
                if (!water.HasProperty(Maps[i]))
                {
                    continue;
                }

                // Live waves are drawn by Vind's own sea layer (with the coast effects); Juno's ripples are switched off
                // meanwhile, or the two textures fought (user: "the texture overtakes the waves").
                bool off = mode == 2 || (mode == 1 && i == 0) || LiveWaves.Shading;
                water.SetTexture(Maps[i], off ? Texture2D.normalTexture : _original[i]);
            }
        }

        /// <summary>The same ripple choice on a copy of Juno's material (Vind's 3D-wave water draws every sea tile).</summary>
        public static void ApplyTo(Material copy)
        {
            if (copy == null || _original == null)
            {
                return;
            }

            int mode = WeatherSettings.Instance.JunoRipples.Value;
            for (int i = 0; i < Maps.Length; i++)
            {
                if (copy.HasProperty(Maps[i]))
                {
                    bool off = mode == 2 || (mode == 1 && i == 0) || LiveWaves.Shading;
                    copy.SetTexture(Maps[i], off ? Texture2D.normalTexture : _original[i]);
                }
            }
        }

        private static readonly System.Collections.Generic.HashSet<Material> SurveyMaterials = new System.Collections.Generic.HashSet<Material>();
        private static int _surveyStart = -1, _surveyDraws, _surveyBlocks, _surveyBlockMaps;
        private static bool _surveyed;

        /// <summary>Once, over 300 frames: which water materials and per-tile overrides Juno draws with (Player.log; user: changing
        /// the ripple textures shows no difference).</summary>
        public static void Survey(Material material, MaterialPropertyBlock properties)
        {
            if (_surveyed)
            {
                return;
            }

            if (_surveyStart < 0)
            {
                _surveyStart = Time.frameCount;
            }

            _surveyDraws++;
            if (material != null)
            {
                SurveyMaterials.Add(material);
            }

            if (properties != null && !properties.isEmpty)
            {
                _surveyBlocks++;
                if (properties.HasTexture(Maps[0]) || properties.HasTexture(Maps[1]))
                {
                    _surveyBlockMaps++;
                }
            }

            if (Time.frameCount - _surveyStart < 300)
            {
                return;
            }

            _surveyed = true;
            var sb = new System.Text.StringBuilder(Mod.LogPrefix + "Ripple survey over 300 frames: " + _surveyDraws + " water draws, "
                + _surveyBlocks + " with per-tile overrides, " + _surveyBlockMaps + " of them override the ripple textures; materials:");
            foreach (var m in SurveyMaterials)
            {
                sb.Append(" [" + (m == null ? "destroyed" : m.name + " #" + m.GetInstanceID() + (m == _material ? " (changed by Vind)" : " (not changed)")
                    + (m != null && m.HasProperty(Maps[0]) ? ", fine = " + (m.GetTexture(Maps[0])?.name ?? "none") : "")) + "]");
            }

            Debug.Log(sb.ToString());
            SurveyMaterials.Clear();
        }

        /// <summary>Puts Juno's ripple textures and offsets back (leaving the flight scene).</summary>
        public static void Restore()
        {
            if (_material != null && _original != null)
            {
                for (int i = 0; i < Maps.Length; i++)
                {
                    if (_material.HasProperty(Maps[i]))
                    {
                        _material.SetTexture(Maps[i], _original[i]);
                        _material.SetTextureOffset(Maps[i], _originalOffset[i]);
                    }
                }
            }

            _material = null;
            _original = null;
        }
    }
}
