namespace Weather
{
    using System.Collections.Generic;
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Real-waves step 3 (Drafts/real-waves-plan.md; Stock water "Water quality" Off / Low / Medium / High): the sea tiles near the
    /// camera are drawn with Vind/NearWater, Juno's own water shader with Vind's waves added (VindNearWaterPass.cginc): the
    /// live-wave heights (both tiles, part of their sideways movement) and the swell's Gerstner waves, smaller in the lee and
    /// behind land. Full up to FadeStart from the camera, flat from FadeEnd. Every sea tile is swapped (a swap edge showed as a
    /// hard, tile-shaped line: Juno's far tiles kept their striped sine waves, user), so the far water looks the same
    /// everywhere. Decided per draw in the DrawQuads hook (WhitecapLayer.DrawWater), so Juno's tile rebuilds cannot undo it.
    /// </summary>
    public static class NearWaves
    {
        /// <summary>Share of the wind waves' sideways movement used (also the lasting foam's squeeze, LiveWaves).</summary>
        public static float ChoppyShare => Choppy;

        /// <summary>The whitecap share the near water draws (Monahan x Whitecap amount, 0 with whitecaps off), last frame.</summary>
        public static float CapShare { get; private set; }

        private const float Choppy = 1.3f;               // share of the wind waves' sideways movement (sharper crests: 0.6 and 1 left them round, user 92 / 95)

        /// <summary>Least wave wind near coasts, m/s: at 0 wind low waves everywhere, only slightly higher out at sea (user;
        /// 2.4 near coasts / 5 offshore was too rough for a calm sea, 121 / 122; halved to 0.75 / 1.25 it was far too glassy,
        /// so calm seas are slowed instead, LiveWaves.WaveClock). Whitecaps, whitecap size and the lee still use the real wind.</summary>
        public const float MinWaveWind = 1.5f;

        /// <summary>
        /// Leftover waves of the open ocean: the waves' least wind grows from MinWaveWind within OffshoreStartKm of land to
        /// OffshoreMinWind at OffshoreFullKm (smoothstep in the distance to land) and joins the real wind as
        /// sqrt(wind^2 + least^2) (WaveWind), so it only matters in calm; above it the fetch / lee scaling makes the open sea
        /// pull ahead of coasts as the wind grows. The wind itself, the whitecaps and the surf keep the real wind; ripple
        /// roughness follows the real wind too (LiveWaves.RoughFactor). Kept in step with the shaders' _VindMinWave / _MinWave
        /// ramps (VIND_OFFSHORE_*, OFFSHORE_*).
        /// </summary>
        public const float OffshoreMinWind = 2.5f, OffshoreStartKm = 0.5f, OffshoreFullKm = 8f;

        /// <summary>The wind the waves grow from, m/s (WindSea.Wind: max(wind, least); in calm √(wind² + least²)).</summary>
        public static float WaveWind(float wind, float least) => WindSea.Wind(wind, least);

        private static float _waveFetch = float.NaN;
        private static int _waveFetchFrame = -1;

        /// <summary>Wind fetch where the camera is, m (coast map; NaN: open sea or no map = fully grown); follows changes at
        /// most x1.65 per second (in log), so the spectrum changes gently.</summary>
        public static float WaveFetch
        {
            get
            {
                if (_waveFetchFrame != Time.frameCount)
                {
                    _waveFetchFrame = Time.frameCount;
                    float target = CoastMap.WindFetchAt(WhitecapLayer.CameraXY);
                    target = float.IsNaN(target) ? 2e6f : Mathf.Clamp(target, 50, 2e6f);
                    _waveFetch = float.IsNaN(_waveFetch) ? target
                        : Mathf.Exp(Mathf.MoveTowards(Mathf.Log(_waveFetch), Mathf.Log(target), 0.5f * Time.unscaledDeltaTime));
                }

                return _waveFetch;
            }
        }

        private static float _waveMinWind = MinWaveWind;
        private static int _waveMinFrame = -1;

        /// <summary>The waves' least wind where the camera is (the live-wave spectrum is made for it; the shaders scale the
        /// waves down from it towards coasts), m/s; moves at most 0.5 m/s per second, so the spectrum changes gently.</summary>
        public static float WaveMinWind
        {
            get
            {
                if (_waveMinFrame != Time.frameCount)
                {
                    _waveMinFrame = Time.frameCount;
                    float km = LandMask.LandDistanceKm(WhitecapLayer.CameraXY);
                    float target = float.IsNaN(km) ? MinWaveWind : MinWindAt(km);
                    _waveMinWind = Mathf.MoveTowards(_waveMinWind, target, 0.5f * Time.unscaledDeltaTime);
                }

                return _waveMinWind;
            }
        }

        /// <summary>The waves' least wind at a distance from land, km.</summary>
        public static float MinWindAt(float landKm) =>
            Mathf.Lerp(MinWaveWind, OffshoreMinWind, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(OffshoreStartKm, OffshoreFullKm, landKm)));

        // Water quality levels 1 Low, 2 Medium, 3 High (index 0 unused): tessellation edge near the camera (px; Juno's 50), most
        // cuts per edge, how far the fine 40 m tile moves the mesh (m; beyond it shading only), 3D waves full up to / flat from
        // (m). Every level skips off-screen patches (same picture). WaterBench quality_* states. Not done: skipping wave back
        // sides (Cull Back, -0.2 ms at 2 m in the bench): in game a straight seam between tiles showed with it (user, 43.png).
        private static readonly float[] Edge = { 0, 32, 20, 12 };
        private static readonly float[] MaxCuts = { 0, 16, 32, 32 };
        private static readonly float[] FineReach = { 0, 1, 300, 2500 };
        private static readonly float[] Full = { 0, 600, 1000, 1000 };
        private static readonly float[] Flat = { 0, 1200, 2000, 2500 };
        private const string ShaderPath = "Assets/Scripts/Water/Shader/VindNearWater.shader";
        private const string BlendLookup = "_distanceBlendLookup";
        private static readonly Dictionary<Material, Material> Materials = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, int> Refreshed = new Dictionary<Material, int>();
        private static Shader _shader;
        private static bool _failed;

        /// <summary>Frame-time bench only (WaterBenchmark): 3D waves off for a moment, settings untouched.</summary>
        public static bool BenchOff;

        /// <summary>Frame-time bench only: tessellation edge near the camera, px (0 = the Water quality level's).</summary>
        public static float BenchTessellation;

        /// <summary>Frame-time bench only: Water quality level to use instead of the setting (0 = the setting).</summary>
        public static int BenchQuality;

        private static bool _loggedLod;

        /// <summary>Water quality 0 Off .. 3 High; new players and Reset to mod defaults get High (user).</summary>
        public static int Quality
        {
            get
            {
                return BenchQuality > 0 ? BenchQuality : WeatherSettings.Instance.WaterQuality.Value;
            }
        }

        /// <summary>3D waves full up to this distance from the camera, m (Water quality).</summary>
        public static float FadeStart => Full[Mathf.Clamp(Quality, 1, 3)];

        /// <summary>3D waves flat from this distance, m.</summary>
        public static float FadeEnd => Flat[Mathf.Clamp(Quality, 1, 3)];

        /// <summary>The 3D waves' inputs are wanted (live-wave heights): Water quality not Off, not benched off.</summary>
        public static bool Wanted => Quality != 0 && !BenchOff;

        // Sea effects off = Juno's own water everywhere (user: the master switch left the 3D waves on).
        /// <summary>Last frame (Time.frameCount) a sea tile was drawn with Vind's near water (CloudShadowLink: Vind handles the glint).</summary>
        public static int LastDrawFrame { get; private set; } = -10;

        public static bool On => Quality != 0 && WeatherSettings.Instance.SeaOn && !_failed && !BenchOff;

        /// <summary>Highest crest Vind's waves can reach, m (the shading layer is lifted above it).</summary>
        public static float MaxCrest
        {
            get
            {
                float w = WeatherSettings.Instance.SurfaceWindSpeed.Value, u = WaveWind(w, OffshoreMinWind);   // highest anywhere: fully grown
                return On ? WindSea.Hs(u, float.NaN, w) * WeatherSettings.Instance.LiveStrength.Value / 100f + SwellWaves.Hs : 0;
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

            // A global shader LOD limit under 510 leaves Vind/NearWater no SubShader (only tessellated ones): Juno's water.
            if (Shader.globalMaximumLOD > 0 && Shader.globalMaximumLOD < 510)
            {
                return material;
            }

            // Vind/NearWater leaves out Juno's blend into the scaled-space planet (seen from high up only; the keyword doubled
            // the shader's build time), so above it the tiles keep Juno's material: decided once per frame by camera height.
            if (!VindAtHeight(material))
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

            MatchLod(material.shader);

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

            BoatWaves.Probe(near);

            LastDrawFrame = Time.frameCount;
            return near;
        }

        // Hand-over to Juno's water below its far-planet blend, per Juno water material (one per planet). Read per tile, Juno's
        // BLEND_SCALED_SPACE switch flipped between frames at that height and the whole sea flickered between both looks
        // (user video, orbit): now the lowest camera height the blend was seen at (in at least 3 of 8 frames) x 0.9 is the
        // hand-over; Vind's water is used below it, back from 0.85 x it (no flipping), and its glare and sky reflection ease
        // to Juno's over the last 40 % (_VindFade.w), so the hand-over does not show. Until the blend is first seen, the
        // switch itself is followed.
        private sealed class HandOver
        {
            public float Height = float.PositiveInfinity;   // m
            public int Frame = -1, History;
            public bool SeenThisFrame, VindOn = true;
            public float Ease;
        }

        private static readonly Dictionary<Material, HandOver> HandOvers = new Dictionary<Material, HandOver>();

        /// <summary>
        /// In Update, before the frame renders: Vind's water will draw the sea this frame too (CloudShadowLink tells Volken it dims
        /// the glint). Only if it drew last frame and every hand-over is clearly not about to switch: camera below 0.95 x the
        /// hand-over height (switches at 1 x), or, before the far-planet blend was first seen, no blend last frame. A false yes
        /// showed the undimmed reflection under cloud for a frame; a missed one only costs Volken its own dimming.
        /// </summary>
        public static bool SureToDraw
        {
            get
            {
                if (!On || LastDrawFrame != Time.frameCount - 1 || HandOvers.Count == 0)
                {
                    return false;
                }

                float alt = WhitecapLayer.CameraAltitude;
                foreach (var h in HandOvers.Values)
                {
                    if (h.Frame != Time.frameCount - 1)
                    {
                        continue;   // another planet's water, not drawn last frame
                    }

                    bool sure = float.IsInfinity(h.Height) ? !h.SeenThisFrame : h.VindOn && alt < 0.95f * h.Height;
                    if (!sure)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private static bool VindAtHeight(Material juno)
        {
            bool blend = juno.IsKeywordEnabled("BLEND_SCALED_SPACE") || Shader.IsKeywordEnabled("BLEND_SCALED_SPACE");
            if (!HandOvers.TryGetValue(juno, out var h))
            {
                h = new HandOver();
                HandOvers[juno] = h;
            }

            float alt = WhitecapLayer.CameraAltitude;   // last sea frame's
            if (h.Frame != Time.frameCount)
            {
                h.Frame = Time.frameCount;
                h.History = ((h.History << 1) | (h.SeenThisFrame ? 1 : 0)) & 0xFF;
                h.SeenThisFrame = false;
                int seen = 0;
                for (int b = h.History; b != 0; b &= b - 1)
                {
                    seen++;
                }

                if (seen >= 3 && alt > 0 && 0.9f * alt < h.Height)
                {
                    h.Height = 0.9f * alt;
                    Debug.Log(Mod.LogPrefix + "Juno's far-planet water seen from " + (alt / 1000).ToString("F1") + " km up: Vind's water hands over above "
                        + (h.Height / 1000).ToString("F1") + " km.");
                }

                h.VindOn = float.IsInfinity(h.Height) || (h.VindOn ? alt < h.Height : alt < 0.85f * h.Height);
                h.Ease = float.IsInfinity(h.Height) ? 0 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.6f * h.Height, h.Height, alt));
            }

            h.SeenThisFrame |= blend;
            return float.IsInfinity(h.Height) ? !blend : h.VindOn;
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

        private static readonly Dictionary<string, int> CameraDraws = new Dictionary<string, int>();
        private static float _nextCameraLog = 20;
        private static int _cameraLogs;

        /// <summary>
        /// Diagnostics (in-game frame time far above the editor bench, user): which cameras draw the 3D tiles and whether they
        /// cast shadows, logged three times, 20 s apart (null camera = Unity draws the tile in every camera that sees the layer).
        /// </summary>
        public static void NoteDraw(Camera camera, UnityEngine.Rendering.ShadowCastingMode shadows)
        {
            if (_cameraLogs >= 3)
            {
                return;
            }

            string key = (camera != null ? camera.name : "null (all cameras)") + ", shadows " + shadows;
            CameraDraws.TryGetValue(key, out int n);
            CameraDraws[key] = n + 1;
            if (Time.unscaledTime < _nextCameraLog)
            {
                return;
            }

            _nextCameraLog = Time.unscaledTime + 20;
            _cameraLogs++;
            var sb = new System.Text.StringBuilder(Mod.LogPrefix + "3D water draws since last note (Water quality " + Quality + "): ");
            foreach (var kv in CameraDraws)
            {
                sb.Append(kv.Key).Append(" = ").Append(kv.Value).Append("; ");
            }

            Debug.Log(sb.ToString());
            CameraDraws.Clear();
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
            BoatWaves.Clear();
        }

        /// <summary>Once per frame: drop the materials when switched off.</summary>
        public static void Update()
        {
            // Juno's sine waves back (ApplyToJuno no longer runs while the sea effects are off).
            if (!On && _flattened != null)
            {
                if (_junoAmplitude > 0)
                {
                    _flattened.SetFloat("_WaveAmplitude", _junoAmplitude);
                }

                _flattened = null;
                _junoAmplitude = -1;
            }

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

        // Juno picks its water's reflection / refraction set by the shader's LOD (WaterQualitySettings sets maximumLOD on its
        // water shader: 540 tessellated + refraction + reflection .. 100 neither; 400-100 = the same sets untessellated). Ours
        // takes the same set, always tessellated: unlimited, it drew reflection and refraction Juno had switched off (and their
        // stale textures). A limit on all shaders (Shader.globalMaximumLOD) below 510 would drop our 3D waves: logged once.
        private static void MatchLod(Shader juno)
        {
            int lod = juno != null ? juno.maximumLOD : -1;
            // Juno's 4 non-tessellated SubShaders (LOD 400 / 300 / 200 / 100) onto our tessellated ones with the same reflection /
            // refraction set (540 / 530 / 520 / 510); ours has no others (build time).
            int want = lod < 0 || lod >= 540 ? -1 : lod >= 510 ? lod : 500 + 10 * Mathf.Clamp(lod / 100, 1, 4);
            if (_shader.maximumLOD != want)
            {
                _shader.maximumLOD = want;
            }

            if (!_loggedLod)
            {
                _loggedLod = true;
                Debug.Log(Mod.LogPrefix + "3D waves: Juno water shader maximumLOD " + lod + ", global " + Shader.globalMaximumLOD + ", ours " + want
                    + (Shader.globalMaximumLOD > 0 && Shader.globalMaximumLOD < 510 ? " (global limit below 510: Juno's water, no 3D waves)" : ""));
            }
        }

        // Juno's material state (it updates its own every frame), then Vind's wave inputs.
        private static void Refresh(Material juno, Material near)
        {
            near.CopyPropertiesFromMaterial(juno);
            near.shaderKeywords = juno.shaderKeywords;
            near.renderQueue = juno.renderQueue;
            JunoRipples.ApplyTo(near);   // the Juno ripples setting on the material actually drawn (user: it had no effect)
            var lookup = juno.GetVectorArray(BlendLookup);
            if (lookup != null && lookup.Length > 0)
            {
                near.SetVectorArray(BlendLookup, lookup);
            }

            var s = WeatherSettings.Instance;
            int q = Mathf.Clamp(Quality, 1, 3);
            near.SetFloat("_VindTessNear", BenchTessellation > 0 ? BenchTessellation : Edge[q]);   // Juno's own edge length stays for the far tiles
            // Off-screen patches dropped with a margin of the largest wave movement (crest height plus sideways shift).
            near.SetVector("_VindQuality", new Vector4(MaxCuts[q], FineReach[q], 1.5f * MaxCrest + 2, MaxCrest));
            near.SetFloat("_VindBlotchTest", s.BlotchTest.Value);   // TEMPORARY Blotch test (dev)
            near.SetTexture("_VindDisp0", LiveWaves.Displacement(0));
            near.SetTexture("_VindDisp1", LiveWaves.Displacement(1));
            near.SetTexture("_VindNorm0", LiveWaves.Normals(0));
            near.SetTexture("_VindNorm1", LiveWaves.Normals(1));
            near.SetTexture("_VindDisp0B", LiveWaves.DisplacementCopy(0));
            near.SetTexture("_VindDisp1B", LiveWaves.DisplacementCopy(1));
            near.SetTexture("_VindNorm0B", LiveWaves.NormalsCopy(0));
            near.SetTexture("_VindNorm1B", LiveWaves.NormalsCopy(1));
            near.SetFloat("_VindCopyRes", LiveWaves.CopyOn ? 0.5f : 1);   // the copies' maps' size against the tile's
            var foam0 = LiveWaves.FoamMap(0);
            var foam1 = LiveWaves.FoamMap(1);
            bool foamSim = foam0 != null && foam1 != null;
            if (foamSim)
            {
                near.SetTexture("_VindFoam0", foam0);
                near.SetTexture("_VindFoam1", foam1);
                near.SetTexture("_VindFoam0B", LiveWaves.FoamMapCopy(0));
                near.SetTexture("_VindFoam1B", LiveWaves.FoamMapCopy(1));
            }

            near.SetVector("_VindFoamSim", new Vector4(foamSim ? 1 : 0, LiveWaves.FoamLevel(0), LiveWaves.FoamLevel(1), foam1 != null ? foam1.width : 512));
            var small = LiveWaves.Normals(2);
            if (small != null)
            {
                near.SetTexture("_VindNorm2", small);
            }

            near.SetVector("_VindSmall", new Vector4(small != null ? LiveWaves.Length(2) : 0, foam0 != null ? foam0.width : 256, 0, 0));
            near.SetTexture("_VindNormFar", LiveWaves.FarNormals != null ? LiveWaves.FarNormals : LiveWaves.Normals(0));
            near.SetFloat("_VindDetail", 1);
            // How much of Juno's ripple look the near water stands in for (its brightness, not its pattern): as many of the two
            // ripple maps as the Juno ripples setting leaves on (0 normal, 1 fine off, 2 all off; none under Live waves).
            int ripples = s.JunoRipples.Value;
            near.SetFloat("_VindRipple", LiveWaves.Shading || ripples == 2 ? 0 : ripples == 1 ? 0.5f : 1);
            near.SetVector("_VindLen", new Vector4(LiveWaves.Length(0), LiveWaves.Length(1), Choppy, 1 / Mathf.Sqrt(LiveWaves.MediumShare)));
            near.SetVector("_VindFade", new Vector4(FadeStart, FadeEnd, 1, HandOvers.TryGetValue(juno, out var hand) ? hand.Ease : 0));

            var toAnchor = WhitecapLayer.ToAnchor;
            near.SetMatrix("_VindWorldToAnchor", toAnchor);
            near.SetVector("_VindEast", toAnchor.GetRow(0));
            near.SetVector("_VindNorth", toAnchor.GetRow(1));
            near.SetVector("_VindUp", toAnchor.GetRow(2));
            near.SetFloat("_VindSeaRadius", WhitecapLayer.SeaRadius);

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
            float windAngle = 0;
            if (layer != null)
            {
                near.SetTexture("_VindNoiseTex", layer.GetTexture("_NoiseTex"));
                near.SetVector("_VindSea", new Vector4(layer.GetFloat("_Choppy"), layer.GetFloat("_RealSpeed"), layer.GetFloat("_CoastEffect"), layer.GetFloat("_FoamDrift")));
                windAngle = layer.GetFloat("_WindAngle");   // whitecap streaks along the wind
            }

            if (coast && CoastMap.Texture != null)
            {
                near.SetTexture("_VindCoastMap", CoastMap.Texture);
            }

            float u = s.SurfaceWindSpeed.Value, lee = Mathf.Max(s.LeeLength.Value, 0.05f);
            // Crest whitecaps: the sea layer's white share (Monahan, 9-12 kts fade-in, at most 12 %, Whitecap amount), only when
            // Whitecaps are on, so near and far whitecaps match where they hand over.
            // Whitecap amount 0 = none at all (the 0.3 % floor kept a few, user).
            float foam = s.Whitecaps.Value == 1 && u >= WhitecapLayer.OnsetSpeed && s.WhitecapAmount.Value > 0.001f
                ? Mathf.Clamp(3.84e-6f * Mathf.Pow(u, 3.41f) * s.WhitecapAmount.Value, 0.003f, 0.12f) * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(WhitecapLayer.OnsetSpeed, WhitecapLayer.FullSpeed, u))
                : 0;
            CapShare = foam;
            float uw = WaveWind(u, WaveMinWind);   // wave size: with the leftover waves here
            // Leftover-wave ramp: real wind, the live waves' spectrum wind, least wind near coasts / far offshore; the land map
            // (B: distance to land) for how far offshore each place is.
            near.SetVector("_VindMinWave", new Vector4(u, LiveWaves.SpectrumWind(uw), MinWaveWind, OffshoreMinWind));
            bool landMap = LandMask.Texture != null;
            if (landMap)
            {
                near.SetTexture("_VindLandMask", LandMask.Texture);
            }

            near.SetVector("_VindLandOrigin", landMap ? new Vector4(LandMask.Origin.x, LandMask.Origin.y, LandMask.Size, 0) : Vector4.zero);
            float seaHs = WindSea.Hs(uw, WaveFetch, u) * s.LiveStrength.Value / 100f;   // the wind sea here (fetch-limited)
            near.SetVector("_VindFoam", new Vector4(foam, seaHs, windAngle, 0));   // crests against the scaled sea
            // Whitecap brightness and Distant whitecaps sliders, whitecap size (bigger in strong wind), as the sea layer's.
            near.SetVector("_VindCaps", new Vector4(s.SpeckBrightness.Value, WhitecapLayer.FarCapReach, Mathf.Lerp(0.8f, 1.4f, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(6, 20, u))), 0));
            // Surf: Surf slider, the breaking height (swell and wind waves, WhitecapLayer.SurfHeight) and each one's share of it.
            float surfHeight = WhitecapLayer.SurfHeight, swellHs = 1.5f * Mathf.Max(s.SwellHeightNow, 0);
            float windHs = seaHs;
            near.SetVector("_VindSurf", new Vector4(s.Surf.Value, surfHeight, swellHs / Mathf.Max(surfHeight, 0.01f), windHs / Mathf.Max(surfHeight, 0.01f)));
            near.SetVector("_VindLee", new Vector4(WindSea.ScaleFetch(uw, WaveFetch, u, lee),   // fetch the wind sea is scaled against (leftover waves too: bays stay calm)
                 60 * Mathf.Max(s.SwellLengthNow, 150) * lee, 0, 0));
        }
    }
}
