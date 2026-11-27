namespace Weather
{
    using System.Collections.Generic;
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Real-waves step 3 (Drafts/real-waves-plan.md; Stock water "3D waves near camera", off by default): the sea tiles near the
    /// camera are drawn with Vind/NearWater, Juno's own water shader with Vind's waves added (VindNearWaterPass.cginc): the
    /// live-wave heights (both tiles, part of their sideways movement) and the swell's Gerstner waves, smaller in the lee and
    /// behind land. Full up to FadeStart from the camera, flat from FadeEnd, Juno's sine waves faded in instead; the swap
    /// reaches one tile (~1 km) beyond FadeEnd, so every tile at the swap edge is plain Juno water. Decided per draw in the
    /// DrawQuads hook (WhitecapLayer.DrawWater), so Juno's tile rebuilds cannot undo it.
    /// </summary>
    public static class NearWaves
    {
        public const float FadeStart = 1000, FadeEnd = 2500;
        private const float SwapRange = FadeEnd + 1000;
        private const float Choppy = 0.6f;               // share of the wind waves' sideways movement (sharper crests)
        private const float TessellationEdge = 12;       // Juno's 50: finer near the camera for 2-5 m wave detail
        private const string ShaderPath = "Assets/Scripts/Water/Shader/VindNearWater.shader";
        private const string BlendLookup = "_distanceBlendLookup";
        private static readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, int> Refreshed = new Dictionary<Material, int>();
        private static Shader _shader;
        private static bool _failed;

        public static bool On => WeatherSettings.Instance.Waves3D.Value == 1 && !_failed;

        /// <summary>Highest crest Vind's waves can reach, m (the shading layer is lifted above it).</summary>
        public static float MaxCrest
        {
            get
            {
                float u = WeatherSettings.Instance.SurfaceWindSpeed.Value;
                return On ? 0.21f * u * u / 9.81f + SwellWaves.Hs : 0;
            }
        }

        /// <summary>The material to draw this sea tile with: Vind's near water within reach of the camera, else Juno's.</summary>
        public static Material Pick(Mesh mesh, Matrix4x4 matrix, Material material, Camera camera)
        {
            var cam = camera != null ? camera : Camera.main;
            if (!On || mesh == null || material == null || cam == null || LiveWaves.Displacement(0) == null)
            {
                return material;
            }

            var bounds = mesh.bounds;
            Vector3 center = matrix.MultiplyPoint3x4(bounds.center);
            float radius = Vector3.Scale(bounds.extents, matrix.lossyScale).magnitude;
            if (Vector3.Distance(cam.transform.position, center) - radius > SwapRange)
            {
                return material;
            }

            if (_shader == null)
            {
                _shader = Mod.Instance.ResourceLoader.LoadAsset<Shader>(ShaderPath);
                if (_shader == null || !_shader.isSupported)
                {
                    _failed = true;
                    Debug.LogWarning(Mod.LogPrefix + "3D waves switched off: " + ShaderPath + " not found or not supported.");
                    return material;
                }
            }

            if (!Materials.TryGetValue(material, out var near) || near == null)
            {
                near = new Material(_shader) { name = "Vind near water", hideFlags = HideFlags.DontSave };
                Materials[material] = near;
            }

            if (!Refreshed.TryGetValue(material, out int frame) || frame != Time.frameCount)
            {
                Refreshed[material] = Time.frameCount;
                Refresh(material, near);
            }

            return near;
        }

        private static Material _flattened;
        private static float _junoAmplitude = -1;

        /// <summary>
        /// Every frame with Juno's water material: while 3D waves are on, Juno's own sine waves (its striped stock waves, out to
        /// ~2.4 km) are set to height 0 everywhere, so beyond the 3D waves only one wave pattern remains: Vind's swell lines
        /// and wind sea, the same pattern the 3D waves use (user: "what if it doesnt fade but just continues?"). Juno's value is
        /// kept and put back when switched off. Only the picture: Juno's buoyancy still uses its own waves (step 4).
        /// </summary>
        public static void ApplyToJuno(Material water)
        {
            if (water == null || !water.HasProperty("_WaveAmplitude"))
            {
                return;
            }

            float now = water.GetFloat("_WaveAmplitude");
            if (On)
            {
                if (now > 0)
                {
                    _junoAmplitude = now;   // Juno or "Waves follow wind" set a new value: remember it
                    water.SetFloat("_WaveAmplitude", 0);
                }

                _flattened = water;
            }
            else if (_flattened == water && _junoAmplitude > 0)
            {
                water.SetFloat("_WaveAmplitude", _junoAmplitude);
                _flattened = null;
                _junoAmplitude = -1;
            }
        }

        /// <summary>Frees the materials (switch off, leaving the flight).</summary>
        public static void Clear()
        {
            if (_flattened != null && _junoAmplitude > 0)
            {
                _flattened.SetFloat("_WaveAmplitude", _junoAmplitude);
            }

            _flattened = null;
            _junoAmplitude = -1;
            foreach (var m in Materials.Values)
            {
                if (m != null)
                {
                    Object.Destroy(m);
                }
            }

            Materials.Clear();
            Refreshed.Clear();
        }

        /// <summary>Once per frame: drop the materials when switched off.</summary>
        public static void Update()
        {
            if (!On && Materials.Count > 0)
            {
                foreach (var m in Materials.Values)
                {
                    if (m != null)
                    {
                        Object.Destroy(m);
                    }
                }

                Materials.Clear();
                Refreshed.Clear();
            }
        }

        // Juno's material state (it updates its own every frame), then Vind's wave inputs.
        private static void Refresh(Material juno, Material near)
        {
            near.CopyPropertiesFromMaterial(juno);
            near.shaderKeywords = juno.shaderKeywords;
            near.renderQueue = juno.renderQueue;
            var lookup = juno.GetVectorArray(BlendLookup);
            if (lookup != null && lookup.Length > 0)
            {
                near.SetVectorArray(BlendLookup, lookup);
            }

            var s = WeatherSettings.Instance;
            near.SetFloat("_TessellationEdgeLength", TessellationEdge);
            near.SetTexture("_VindDisp0", LiveWaves.Displacement(0));
            near.SetTexture("_VindDisp1", LiveWaves.Displacement(1));
            near.SetTexture("_VindNorm0", LiveWaves.Normals(0));
            near.SetFloat("_VindDetail", 1);
            near.SetVector("_VindLen", new Vector4(LiveWaves.Length(0), LiveWaves.Length(1), Choppy, 0));
            near.SetVector("_VindFade", new Vector4(FadeStart, FadeEnd, 1, 0));

            var toAnchor = WhitecapLayer.ToAnchor;
            near.SetMatrix("_VindWorldToAnchor", toAnchor);
            near.SetVector("_VindEast", toAnchor.GetRow(0));
            near.SetVector("_VindNorth", toAnchor.GetRow(1));
            near.SetVector("_VindUp", toAnchor.GetRow(2));

            // Swell: amplitude per unit train strength so that 4 x the standard deviation of the three trains = Hs (SwellWaves),
            // / 0.75 for the sea layer's sets (their strength averages about 0.75).
            float ampScale = SwellWaves.Hs / (4 * Mathf.Sqrt((1 + 0.85f * 0.85f + 0.6f * 0.6f) / 2)) / 0.75f;
            near.SetVector("_VindSwell", new Vector4(WhitecapLayer.SwellAngle, Mathf.Max(s.SwellLengthNow, 10), ampScale, (float)(Time.timeSinceLevelLoad % 100000)));

            var fetch = CoastMap.Fetch;
            bool coast = fetch != null && s.SeaOn;
            near.SetVector("_VindCoast", new Vector4(CoastMap.Origin.x, CoastMap.Origin.y, CoastMap.Size, coast ? 1 : 0));
            if (coast)
            {
                near.SetTexture("_VindCoastFetch", fetch);
            }

            // The sea layer's own inputs (noise texture, sea shape, speeds, coast bending), so the swell matches its swell lines.
            var layer = WhitecapLayer.LayerMaterial;
            if (layer != null)
            {
                near.SetTexture("_VindNoiseTex", layer.GetTexture("_NoiseTex"));
                near.SetVector("_VindSea", new Vector4(layer.GetFloat("_Choppy"), layer.GetFloat("_RealSpeed"), layer.GetFloat("_CoastEffect"), layer.GetFloat("_FoamDrift")));
            }

            if (coast && CoastMap.Texture != null)
            {
                near.SetTexture("_VindCoastMap", CoastMap.Texture);
            }

            float u = s.SurfaceWindSpeed.Value, lee = Mathf.Max(s.LeeLength.Value, 0.05f);
            // Crest whitecaps from ~9 kts like the sea layer's, only when Whitecaps are on.
            float foam = s.Whitecaps.Value == 1 ? Mathf.Clamp01((u - 4.5f) / 6) * 0.9f : 0;
            near.SetVector("_VindFoam", new Vector4(foam, 0.21f * u * u / 9.81f, 0, 0));
            near.SetVector("_VindLee", new Vector4(Mathf.Max(224 * u * u * lee, 200), 30 * Mathf.Max(s.SwellLengthNow, 150) * lee, 0, 0));
        }
    }
}
