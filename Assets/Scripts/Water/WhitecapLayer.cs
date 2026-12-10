namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Assets.Scripts;
    using HarmonyLib;
    using ModApi.Flight.Sim;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// Whitecap layer: Juno draws each sea tile with <c>Graphics.DrawMesh</c> in <c>QuadSphereScript.DrawQuads</c>,
    /// once per camera. A transpiler swaps that water call for <see cref="DrawWater"/>, which draws the water and then
    /// the same tile with our see-through material, so coasts, terrain, craft and Volken's clouds stay in order.
    /// Pattern: see Whitecaps.shader. Strength from the surface wind setting; direction from the wind at the craft.
    /// </summary>
    public static class WhitecapLayer
    {
        /// <summary>Swell travel direction this frame, rad in the anchor frame (east = x, north = y).</summary>
        public static float SwellAngle { get; private set; }

        /// <summary>The sea layer's material (its noise texture and per-frame inputs), or null before it loaded.</summary>
        public static Material LayerMaterial => _material;

        /// <summary>Height of the sea camera above sea level, m (last sea frame).</summary>
        public static float CameraAltitude => _cameraAltitude;

        /// <summary>Distant whitecaps slider as the shaders' reach (0..0.7): 100 % = the natural look, the old 70 %; above it
        /// the shaders only kept far dots that the sub-pixel speckle now stands for.</summary>
        public static float FarCapReach => 0.7f * WeatherSettings.Instance.FarCapDensity.Value / 100f;

        /// <summary>Sea level's distance from the planet centre, m (last sea frame).</summary>
        public static float SeaRadius => _seaRadius;

        /// <summary>Unity world to anchor frame (x east, y north, z up, metres) of the last sea frame.</summary>
        public static Matrix4x4 ToAnchor => _toAnchor;

        private const string ShaderPath = "Assets/Scripts/Water/Shader/Whitecaps.shader";
        private const string SeaShaderPath = "Assets/Scripts/Water/Shader/WhitecapsSea.shader";
        private const string OneShaderPath = "Assets/Scripts/Water/Shader/WhitecapsOne.shader";

        private static readonly MethodInfo DrawMeshMethod = AccessTools.Method(typeof(Graphics), nameof(Graphics.DrawMesh), new[]
        {
            typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Camera), typeof(int), typeof(MaterialPropertyBlock),
            typeof(ShadowCastingMode), typeof(bool), typeof(Transform), typeof(LightProbeUsage), typeof(LightProbeProxyVolume),
        });

        private static Material _material;
        private static Material _utility;
        private static Material _seaOnly;   // sea pass alone, for frames without whitecaps or surf (one draw per tile, not two)
        private static Material _seaOnWaves;   // the same on tiles drawn with 3D waves: only on pixels that water drew (stencil),
                                               // so hulls below the lifted sheet are not tinted like water (user 118-120)
        private static Material _onePass;   // both passes in one draw (Performance "One-pass drawing")
        private static bool _needCaps, _capsNow;

        private const float SurfMinHeight = 0.15f;   // m: below this no surf line (matches the shader's gate)

        /// <summary>
        /// Height of the waves that break at the coast, m: swell and wind waves together, sqrt(Hs_swell^2 + Hs_wind^2) (user:
        /// either being high gives more surf). Wind waves: fully developed sea 0.0246 U^2 (Pierson-Moskowitz) times Wind wave
        /// strength. The breaking pieces still follow the swell train's crests and direction.
        /// </summary>
        public static float SurfHeight
        {
            get
            {
                var s = WeatherSettings.Instance;
                float w = s.SurfaceWindSpeed.Value, u = NearWaves.WaveWind(w, NearWaves.MinWaveWind), swell = 1.5f * Mathf.Max(s.SwellHeightNow, 0);   // as the wind waves' least size
                float wind = WindSea.Hs(u, NearWaves.WaveFetch, w) * s.LiveStrength.Value / 100f;   // the growth law at the camera's fetch
                return Mathf.Sqrt(swell * swell + wind * wind);
            }
        }
        private static Matrix4x4 _toAnchor = Matrix4x4.identity;
        private static int _seaCameraFrame = -1;
        private static bool _seaCameraAny;
        private static readonly System.Collections.Generic.HashSet<Camera> SeaCameras = new System.Collections.Generic.HashSet<Camera>();   // same shader, for the Blit-only passes (3, 4), which stay off on _material
        private static int _waterLayer, _lastDrawFrame = -10;
        private static float _seaRadius, _cameraAltitude;
        private static bool _cameraHooked;
        private static readonly System.Collections.Generic.Dictionary<Camera, RenderTexture> PatternTargets =
            new System.Collections.Generic.Dictionary<Camera, RenderTexture>();
        private static readonly Vector3[] Corners = new Vector3[4];
        private static RenderTexture _roughNear, _roughFar, _roughFarStage, _roughFarQuarter;
        private static int _farStep = -1;
        private static Vector2 _farStageCenter;
        private const float FarSize = 400000;
        private static float _nearBaked = -10, _farBaked = -10;
        private static Vector2 _cameraXY, _nearCenter, _farCenter;

        /// <summary>The camera's ground point in the anchor frame, m (for the land map's distance to land).</summary>
        public static Vector2 CameraXY => _cameraXY;

        /// <summary>The sea layer's wind-sea train length, m: 0.83 U^2 in calm, WindSea's peak length from 3 m/s.</summary>
        private static float PatternLength(float windSpeed)
        {
            float u = NearWaves.WaveWind(windSpeed, NearWaves.WaveMinWind);
            return Mathf.Clamp(Mathf.Lerp(0.83f * u * u, WindSea.PeakLength(u, NearWaves.WaveFetch, windSpeed), WindSea.Exempt(windSpeed)), 1.5f, 350);
        }

        /// <summary>Crest speed factor of those trains against the earlier fully grown ones (√ of the length ratio; 1 in calm).</summary>
        private static float TrainScale(float windSpeed)
        {
            float u = NearWaves.WaveWind(windSpeed, NearWaves.WaveMinWind);
            return Mathf.Sqrt(Mathf.Clamp(PatternLength(windSpeed), 1.5f, 350) / Mathf.Clamp(0.83f * u * u, 1.5f, 350));
        }
        private static int _roughAnchor = -1;
        private static bool _loadFailed;
        private static int _lastFrame = -1;
        private static float _strength;
        private static int _drawsThisFrame, _drawsLastFrame;
        private static string _reason = "not drawn yet";

        /// <summary>Diagnostic text: why nothing is drawn, or how many sea tiles got whitecaps last frame.</summary>
        public static string Status => string.Format("{0}, surface wind setting {1:F1} m/s, {2} sea tiles last frame, crests set for wind from {3:F0}°",
            _reason, WeatherSettings.Instance.SurfaceWindSpeed.Value, _drawsLastFrame, PatternFromDegrees);

        /// <summary>Compass direction the pattern's wind comes from (check against the panel's wind direction).</summary>
        private static double PatternFromDegrees;
        private static IPlanetNode _anchorPlanet;
        private static Vector3d _anchorSurface;
        private static int _anchorVersion;
        private static float _windAngle;
        private static bool _angleSet;
        private static float _windSettingKey = float.NaN;
        private static float _drift;
        private static Vector3d _seaWind;
        private static float _seaWindTime = -1;
        private static IPlanetNode _seaWindPlanet;

        /// <summary>
        /// Whitecap travel speed (m/s) = this × wind² (m/s): slow in light wind, faster in strong wind; halved after
        /// 8 m/s at 35 kts looked too fast (foam lags the waves). 0.45 m/s at 6 m/s wind, 1.25 at 10, 5 at 20.
        /// </summary>
        private const float CrestSpeedFactor = 0.0125f;

        /// <summary>Distance from the anchor (m) at which it moves under the camera; the fine pattern jumps once then.</summary>
        private const double ReanchorDistance = 200000;   // fewer re-anchors at high speed; maps are shifted across them

        /// <summary>Surface wind (m/s) where whitecaps start fading in (9 kts) and where they are fully in (12 kts); user choice.</summary>
        internal const float OnsetSpeed = 9 / 1.943844f, FullSpeed = 12 / 1.943844f;

        /// <summary>Whitecaps on/off (Advanced Settings window).</summary>
        private static bool Enabled => WeatherSettings.Instance.Whitecaps.Value == 1;

        /// <summary>Near whitecaps shaded like small breaking waves (on) or flat white (off); Advanced Settings > Performance.</summary>
        private static bool WaveShading => WeatherSettings.Instance.WaveShading.Value == 1;

        /// <summary>Swell contrast (Wave settings slider; 0 = off).</summary>
        private static float PatternStrength => WeatherSettings.Instance.WavePattern.Value;

        /// <summary>Wind patches strength in the shader (Wave settings slider x 0.5; 0 = off).</summary>
        // Slider 1 = the earlier 0.5 (user); seen from high up stronger: x1 up to 20 km camera altitude, x2.5 from 200 km (user).
        private static float PatchStrength => 0.5f * WeatherSettings.Instance.WindPatches.Value * Mathf.Lerp(1, 2.5f, HighUp);

        /// <summary>0 up to 20 km camera altitude, 1 from 200 km (eased).</summary>
        private static float HighUp => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(20000, 200000, _cameraAltitude));

        public static void Apply(Harmony harmony)
        {
            try
            {
                var method = AccessTools.Method(AccessTools.TypeByName("Assets.Scripts.Terrain.QuadSphereScript"), "DrawQuads");
                if (method == null || DrawMeshMethod == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Whitecap patch skipped: QuadSphereScript.DrawQuads not found.");
                    return;
                }

                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(WhitecapLayer), nameof(ReplaceWaterDraw)));
                Debug.Log(Mod.LogPrefix + "Whitecap patch applied.");
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Whitecap patch failed: " + e);
            }
        }

        /// <summary>Draws the water tile as Juno does, then the whitecap layer on the same tile.</summary>
        public static void DrawWater(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submesh,
            MaterialPropertyBlock properties, ShadowCastingMode castShadows, bool receiveShadows, Transform probeAnchor,
            LightProbeUsage lightProbeUsage, LightProbeProxyVolume lightProbeProxyVolume)
        {
            long t0 = VindTiming.Now;
            try
            {
                DrawTile(mesh, matrix, material, layer, camera, submesh, properties, castShadows, receiveShadows, probeAnchor, lightProbeUsage, lightProbeProxyVolume);
            }
            finally
            {
                VindTiming.LayerTicks += VindTiming.Now - t0;
            }
        }

        private static void DrawTile(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera, int submesh,
            MaterialPropertyBlock properties, ShadowCastingMode castShadows, bool receiveShadows, Transform probeAnchor,
            LightProbeUsage lightProbeUsage, LightProbeProxyVolume lightProbeProxyVolume)
        {
            bool near = false;
            var drawMaterial = material;
            // This frame's inputs first (anchor, coast map step, ...), before the 3D water reads them (NearWaves.Pick refreshes
            // its material once a frame): read the other way round a coast-map swap reached the two in different frames and the
            // surf and shallows were drawn in the wrong places for a frame (user video, jet over the sea).
            Material overlay = null;
            try
            {
                JunoRipples.Survey(material, properties);
                overlay = Prepare(material);
            }
            catch (Exception e)
            {
                _loadFailed = true;
                Debug.LogError(Mod.LogPrefix + "Whitecap layer disabled after an error: " + e);
            }

            if (NearWaves.On)
            {
                drawMaterial = NearWaves.Pick(mesh, matrix, material, camera);   // real-waves step 3
            }
            else if (NearTileTest.On)
            {
                drawMaterial = NearTileTest.Pick(mesh, matrix, material, camera, out near);   // real-waves step 1 test
            }

            Graphics.DrawMesh(mesh, matrix, drawMaterial, layer, camera, submesh, properties, castShadows, receiveShadows, probeAnchor, lightProbeUsage, lightProbeProxyVolume);
            if (drawMaterial != material)
            {
                NearWaves.NoteDraw(camera, castShadows);
            }
            try
            {
                _waterLayer = layer;
                _lastDrawFrame = Time.frameCount;

                // Cameras that draw sea tiles this frame (the half-res pattern is worked out only for them; a camera that merely
                // sees the water layer cost a whole extra pattern pass, independent review). Null = every camera.
                if (_seaCameraFrame != Time.frameCount)
                {
                    _seaCameraFrame = Time.frameCount;
                    SeaCameras.Clear();
                    _seaCameraAny = false;
                }

                if (camera == null)
                {
                    _seaCameraAny = true;
                }
                else
                {
                    SeaCameras.Add(camera);
                }
                if (!_cameraHooked)
                {
                    Camera.onPreRender += RenderPattern;
                    _cameraHooked = true;
                }


                // No whitecaps this frame: the whitecap pass only draws surf, so tiles away from the coast map get the sea pass
                // alone (Performance "Surf pass only near coasts").
                if (overlay != null && overlay != _seaOnly && _seaOnly != null && !_capsNow && WeatherSettings.Instance.SurfNearOnly.Value == 1
                    && !NearCoastMap(mesh, matrix))
                {
                    overlay = _seaOnly;
                }

                // Tiles drawn with 3D waves have their whitecaps (at every distance) and surf on the real surface
                // (VindNearWaterPass.cginc): the sea pass alone here (user: every effect on the waves, one whitecap look).
                if (overlay != null && drawMaterial != material && _seaOnly != null)
                {
                    overlay = _seaOnWaves ?? _seaOnly;
                }

                if (overlay != null)
                {
                    _drawsThisFrame++;
                    Graphics.DrawMesh(mesh, matrix, overlay, layer, camera, submesh, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off, null);
                }
            }
            catch (Exception e)
            {
                _loadFailed = true;
                Debug.LogError(Mod.LogPrefix + "Whitecap layer disabled after an error: " + e);
            }
        }

        /// <summary>Our material with this frame's settings, or null when there is nothing to draw.</summary>
        private static Material Prepare(Material water)
        {
            if (!WeatherSettings.Instance.SeaOn)
            {
                _reason = "sea effects switched off";
                return null;
            }

            if (_loadFailed)
            {
                _reason = _loadFailed ? "shader failed to load" : "switched off";
                return null;
            }

            if (_material == null)
            {
                var shader = Mod.Instance.ResourceLoader.LoadAsset<Shader>(ShaderPath);
                if (shader == null || !shader.isSupported)
                {
                    _loadFailed = true;
                    Debug.LogError(Mod.LogPrefix + "Whitecap shader not found or not supported (" + ShaderPath + "); whitecaps off.");
                    return null;
                }

                _material = new Material(shader) { name = "Weather Whitecaps", hideFlags = HideFlags.DontUnloadUnusedAsset };
                _material.SetTexture("_NoiseTex", CreateNoiseTexture());
                _material.SetShaderPassEnabled("VindUtility", false);   // DrawMesh draws every enabled pass
                _utility = new Material(shader) { name = "Weather Whitecaps Utility", hideFlags = HideFlags.DontUnloadUnusedAsset };
                _seaOnly = LoadExtra(SeaShaderPath, "Weather Sea Only");
                _seaOnWaves = LoadExtra(SeaShaderPath, "Weather Sea Only (3D waves)");
                _onePass = LoadExtra(OneShaderPath, "Weather Sea One Pass");
                Debug.Log(Mod.LogPrefix + "Whitecap shader loaded.");
            }

            if (_lastFrame != Time.frameCount)
            {
                _lastFrame = Time.frameCount;
                _drawsLastFrame = _drawsThisFrame;
                _drawsThisFrame = 0;
                _reason = "drawing";
                _strength = UpdateFrame(_material) ? 1 : 0;
                if (_strength > 0)
                {
                    BakeRoughness(_material);
                    _seaOnly?.CopyPropertiesFromMaterial(_material);
                    _onePass?.CopyPropertiesFromMaterial(_material);
                    if (_seaOnWaves != null)
                    {
                        _seaOnWaves.CopyPropertiesFromMaterial(_material);
                        _seaOnWaves.SetFloat("_VindStencilComp", (float)CompareFunction.Equal);   // after the copy, which may reset it
                        _seaOnWaves.SetFloat("_VindSeaDepthOff", 1);   // the stencil keeps it to water there; crests stand above the sea sphere
                    }
                }

                JunoRipples.Apply(water, _windAngle, WeatherSettings.Instance.SurfaceWindSpeed.Value);
                NearWaves.ApplyToJuno(water);
                WaterProbe.Run(water);   // once: investigation for a new wave model (Player.log)

                // Lift above Juno's wave crests (the water shader raises the surface near the camera).
                float amplitude = water != null && water.HasProperty("_WaveAmplitude") ? water.GetFloat("_WaveAmplitude") : 1;
                float liftDist = water != null && water.HasProperty("_MaxDisplacementDist") ? water.GetFloat("_MaxDisplacementDist") : 2000;
                // The material's amplitude already includes "Waves follow wind" and the Wave height slider; the per-vertex
                // "Wave height scale" (stock water) is not in it, so its ratio to the planet's own is added. Crests still
                // poked through at 1.5x + 0.2 m (lighter blobs in rows once the swell pass darkened the sea, user).
                // With 3D waves near the camera, above their highest crests too (the layer stays a flat sheet on top).
                _material.SetFloat("_WaveLift", Mathf.Max(2.2f * Mathf.Max(amplitude, 0) * StockWater.WaveScaleRatio + 0.5f, NearWaves.MaxCrest + 0.5f));
                _material.SetVector("_Waves3D", new Vector4(NearWaves.FadeStart, NearWaves.FadeEnd, NearWaves.On ? 1 : 0, 0));
                _material.SetFloat("_WaveLiftDist", Mathf.Max(liftDist, 100) * 1.2f);
            }

            if (_strength <= 0.001f)
            {
                return null;
            }

            // No whitecaps and no surf this frame: the sea pass alone (the whitecap pass would only exit early on every tile).
            if (!_needCaps && _seaOnly != null)
            {
                return _seaOnly;
            }

            return WeatherSettings.Instance.OnePass.Value == 1 && _onePass != null ? _onePass : _material;
        }

        /// <summary>64^3 random lattice values (0..1) for the shader's value noise; repeats, fixed seed.</summary>
        /// <summary>True when a sea tile (its bounds) reaches into the coast map's square, where surf can be.</summary>
        private static bool NearCoastMap(Mesh mesh, Matrix4x4 matrix)
        {
            if (CoastMap.Texture == null)
            {
                return false;
            }

            var bounds = mesh.bounds;
            Vector3 centre = _toAnchor.MultiplyPoint3x4(matrix.MultiplyPoint3x4(bounds.center));
            float radius = bounds.extents.magnitude * Mathf.Max(matrix.GetColumn(0).magnitude, matrix.GetColumn(1).magnitude, matrix.GetColumn(2).magnitude);
            Vector2 low = CoastMap.Origin;
            float size = CoastMap.Size;
            return centre.x + radius > low.x && centre.x - radius < low.x + size && centre.y + radius > low.y && centre.y - radius < low.y + size;
        }

        /// <summary>One of the extra sea shaders as a material, or null (then the two-pass material is used).</summary>
        private static Material LoadExtra(string path, string name)
        {
            var shader = Mod.Instance.ResourceLoader.LoadAsset<Shader>(path);
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning(Mod.LogPrefix + name + " shader not found or not supported (" + path + "); using the two-pass layer.");
                return null;
            }

            return new Material(shader) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        }

        private static Texture3D CreateNoiseTexture()
        {
            const int size = 64;
            var random = new System.Random(20261117);
            var pixels = new Color32[size * size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte v = (byte)random.Next(256);
                pixels[i] = new Color32(v, v, v, 255);
            }

            // RGBA32 (not R8): plain 8-bit 3D textures are not sampled on every GPU; the R8 version drew nothing in game.
            var texture = new Texture3D(size, size, size, TextureFormat.RGBA32, false)
            {
                name = "Weather Whitecap Noise",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontUnloadUnusedAsset,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Debug.Log(Mod.LogPrefix + "Whitecap noise texture created (" + texture.width + "^3, " + texture.format + ").");
            return texture;
        }

        /// <summary>
        /// Per-frame shader inputs: anchor frame fixed to the planet surface near the camera, wind, sun.
        /// Returns false when there is nothing to draw (no planet, calm wind).
        /// </summary>
        private static bool UpdateFrame(Material m)
        {
            var craft = Game.Instance?.FlightScene?.CraftNode;
            var planet = craft?.Parent as IPlanetNode;
            var frame = Game.Instance?.FlightScene?.ViewManager?.GameView?.ReferenceFrame;
            var gameView = Game.Instance?.FlightScene?.ViewManager?.GameView;
            var camera = gameView?.GameCamera?.NearCamera;
            if (planet == null || frame == null || camera == null || !planet.PlanetData.HasWater)
            {
                _reason = "no sea here";
                return false;
            }

            // Whitecaps from 9 kts; the wave lines from 1 m/s (either can be switched off on its own).
            float windSpeed = WeatherSettings.Instance.SurfaceWindSpeed.Value;
            bool caps = Enabled && windSpeed >= OnsetSpeed;
            bool lines = true; // swell (always there, from distant storms), wind sea and patches; each has its own slider
            if (!caps && !lines)
            {
                _reason = Enabled ? "surface wind setting below 9 kts" : "switched off";
                return false;
            }

            // Anchor: a point on the sea, fixed to the rotating planet surface, moved only when the camera is far from it.
            double seaRadius = planet.PlanetData.Radius + planet.PlanetData.SeaLevel;
            _seaRadius = (float)seaRadius;
            Vector3d cameraSurface = planet.PlanetVectorToSurfaceVector(frame.FrameToPlanetPosition(camera.transform.position));
            _cameraAltitude = (float)(cameraSurface.magnitude - seaRadius);
            // Sea per pixel straight below the camera: the roughness bakes fade streaks and patches smaller than that.
            m.SetFloat("_ViewFoot", Mathf.Max(_cameraAltitude, 1) * 2 * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(camera.pixelHeight, 1));
            if (_anchorPlanet != planet || (cameraSurface.normalized * seaRadius - _anchorSurface).magnitude > ReanchorDistance)
            {
                bool samePlanet = _anchorPlanet == planet;
                Vector3d oldAnchor = _anchorSurface;
                _anchorPlanet = planet;
                _anchorSurface = cameraSurface.normalized * seaRadius;
                _anchorVersion++;
                if (samePlanet)
                {
                    // Keep the coast map and land mask across the new frame (shifted), so nothing pops (user).
                    Vector3d nu = _anchorSurface.normalized;
                    Vector3d ne = Vector3d.Cross(new Vector3d(0, 1, 0), nu);
                    ne = ne.magnitude < 1e-6 ? new Vector3d(1, 0, 0) : ne.normalized;
                    Vector3d nn = Vector3d.Cross(nu, ne);
                    Vector3d d = oldAnchor - _anchorSurface;
                    var shift = new Vector2((float)Vector3d.Dot(d, ne), (float)Vector3d.Dot(d, nn));
                    CoastMap.Shift(shift, _anchorVersion);
                    LandMask.Shift(shift, _anchorVersion);
                }
                _angleSet = false; // New anchor frame: take the wind direction as it is.
                _drift = 0;
            }

            Vector3d up = _anchorSurface.normalized;
            Vector3d east = Vector3d.Cross(new Vector3d(0, 1, 0), up);
            east = east.magnitude < 1e-6 ? new Vector3d(1, 0, 0) : east.normalized;
            Vector3d north = Vector3d.Cross(up, east);

            Vector3 ToWorld(Vector3d surfaceVector) => frame.PlanetToFrameVector(planet.SurfaceVectorToPlanetVector(surfaceVector));
            Vector3 eastWorld = ToWorld(east), northWorld = ToWorld(north), upWorld = ToWorld(up);
            Vector3 anchorWorld = frame.PlanetToFramePosition(planet.SurfaceVectorToPlanetVector(_anchorSurface));
            var toAnchor = Matrix4x4.identity;
            toAnchor.SetRow(0, new Vector4(eastWorld.x, eastWorld.y, eastWorld.z, -Vector3.Dot(eastWorld, anchorWorld)));
            toAnchor.SetRow(1, new Vector4(northWorld.x, northWorld.y, northWorld.z, -Vector3.Dot(northWorld, anchorWorld)));
            toAnchor.SetRow(2, new Vector4(upWorld.x, upWorld.y, upWorld.z, -Vector3.Dot(upWorld, anchorWorld)));
            m.SetMatrix("_WorldToAnchor", toAnchor);
            _toAnchor = toAnchor;

            m.SetVector("_PlanetCenterWorld", frame.PlanetToFramePosition(Vector3d.zero));

            // Wind direction from the sea-level wind below the craft (includes a fixed direction setting); speed from the surface setting.
            // Direction: the panel's fixed direction when one is set (steady, no gusts); for Natural, the sea-level wind
            // below the craft. Compass uses the wind model's east (the way the ground turns) and north.
            Vector3d trueEast = planet.PlanetData.AngularVelocity < 0 ? -east : east;
            Vector3d trueNorth = Vector3d.Cross(trueEast, up);
            int fixedFrom = WeatherSettings.Instance.WindDirection.Value;
            Vector3d wind;
            if (fixedFrom >= 0)
            {
                double r = fixedFrom * Math.PI / 180;
                wind = -(trueEast * Math.Sin(r) + trueNorth * Math.Cos(r));   // blows towards the opposite bearing
            }
            else
            {
                wind = planet.PlanetVectorToSurfaceVector(SeaWind(planet, craft));
            }

            double we = Vector3d.Dot(wind, east), wn = Vector3d.Dot(wind, north);
            if (we * we + wn * wn > 1e-4)
            {
                // Smoothed over about 30 s: gusts swing the direction, and every change cross-fades the speck pattern. A changed
                // wind setting (direction slider, wind speed) jumps at once instead (user: waves turned over many seconds).
                var ws = WeatherSettings.Instance;
                float settingKey = ws.WindDirection.Value * 1000f + ws.SurfaceWindSpeed.Value;
                if (settingKey != _windSettingKey)
                {
                    _windSettingKey = settingKey;
                    _angleSet = false;
                }

                float target = (float)(Math.Atan2(wn, we) * Mathf.Rad2Deg);
                float follow = _angleSet ? 1 - Mathf.Exp(-Time.deltaTime / 30f) : 1;
                _windAngle = Mathf.LerpAngle(_windAngle * Mathf.Rad2Deg, target, follow) * Mathf.Deg2Rad;
                _angleSet = true;
            }

            // Diagnostic only: the pattern's downwind direction as a compass "from" bearing, using the wind model's
            // east (the way the ground turns) and north; the anchor basis above may be mirrored, which is harmless.
            Vector3d downwind = east * Math.Cos(_windAngle) + north * Math.Sin(_windAngle);
            PatternFromDegrees = (Math.Atan2(-Vector3d.Dot(downwind, trueEast), -Vector3d.Dot(downwind, trueNorth)) * 180 / Math.PI + 360) % 360;

            m.SetFloat("_WindAngle", Mathf.Repeat(_windAngle, 2 * Mathf.PI));

            // Swell direction: with a fixed panel direction, that wind; otherwise the prevailing large-scale drift at this
            // latitude (east in the westerlies, west in the tropics), never the local, gusty wind. Changes only rarely.
            var settings = WeatherSettings.Instance;
            Vector3d swellDir;
            if (fixedFrom >= 0)
            {
                swellDir = wind;
            }
            else
            {
                double drift = WindModel.PrevailingDriftEast(WindModel.LatitudeOf(planet, craft.Position), settings.SurfaceWindSpeed.Value, settings.HighAltitudeWindSpeed.Value);
                swellDir = drift >= 0 ? trueEast : -trueEast;
            }

            float swellAngle = (float)Math.Atan2(Vector3d.Dot(swellDir, north), Vector3d.Dot(swellDir, east));
            SwellAngle = swellAngle;
            m.SetFloat("_SwellAngle", Mathf.Repeat(swellAngle, 2 * Mathf.PI));
            m.SetFloat("_SwellHeight", settings.SwellHeightNow);
            m.SetFloat("_SwellLength", settings.SwellLengthNow);

            // Coast map (depth, swell refraction, fetch) around the camera, built in the background for the swell and the
            // wind direction snapped to the 12 pattern directions; the previous map fades out over 3 s.
            const float sector = 2 * Mathf.PI / 12;
            Vector3d fromAnchor = cameraSurface - _anchorSurface;
            _cameraXY = new Vector2((float)Vector3d.Dot(fromAnchor, east), (float)Vector3d.Dot(fromAnchor, north));
            // Centred on the craft while the camera is within 60 km of it (the camera circles the craft): following the camera,
            // a view from high above at an angle moved the map's centre 20 km and rebuilt it, and a bay near the new map's
            // edge got a different swell (user: "changed shape while not touching anything").
            Vector3d craftSurface = planet.PlanetVectorToSurfaceVector(craft.Position);
            Vector3d focus = (craftSurface - cameraSurface).magnitude < 60000 ? craftSurface - _anchorSurface : fromAnchor;
            CoastMap.Update(
                planet, _anchorVersion, up, east, north, seaRadius,
                new Vector2((float)Vector3d.Dot(focus, east), (float)Vector3d.Dot(focus, north)),
                Mathf.Round(swellAngle / sector) * sector, settings.SwellLengthNow, Mathf.Round(_windAngle / sector) * sector,
                WakeScale(windSpeed));
            m.SetFloat("_WakeScale", WakeScale(windSpeed));
            bool coast = CoastMap.Texture != null;
            if (coast)
            {
                var origin = CoastMap.Origin;
                m.SetTexture("_CoastMap", CoastMap.Texture);
                m.SetTexture("_CoastFetch", CoastMap.Fetch);
                m.SetTexture("_CoastMinus", CoastMap.Minus);
                m.SetVector("_CoastOrigin", new Vector4(origin.x, origin.y, CoastMap.Size, CoastMap.Blend));
                bool old = CoastMap.Previous != null && CoastMap.Blend < 1;
                if (old)
                {
                    var previous = CoastMap.PreviousOrigin;
                    m.SetTexture("_CoastMapOld", CoastMap.Previous);
                    m.SetTexture("_CoastFetchOld", CoastMap.PreviousFetch);
                    m.SetTexture("_CoastMinusOld", CoastMap.PreviousMinus);
                    m.SetVector("_CoastOriginOld", new Vector4(previous.x, previous.y, CoastMap.Size, 1));
                }
                else
                {
                    m.SetVector("_CoastOriginOld", Vector4.zero);
                }
            }

            m.SetFloat("_CoastOn", coast ? 1 : 0);

            // Coarse land map for the whole view: the layer draws nothing over land beyond the coast map (blocks from orbit).
            LandMask.Update(planet, _anchorVersion, up, east, north, seaRadius, new Vector2((float)Vector3d.Dot(fromAnchor, east), (float)Vector3d.Dot(fromAnchor, north)),
                Mathf.Round(_windAngle / sector) * sector, WakeScale(windSpeed));
            bool land = LandMask.Texture != null;
            if (land)
            {
                m.SetTexture("_LandMask", LandMask.Texture);
                m.SetVector("_LandOrigin", new Vector4(LandMask.Origin.x, LandMask.Origin.y, LandMask.Size, 0));
            }

            m.SetFloat("_LandOn", land ? 1 : 0);
            // Fetch the wind sea is scaled against (WindSea.ScaleFetch: the camera's fetch up to fully grown; in calm 224 U^2),
            // times the lee length slider.
            float grownWind = NearWaves.WaveWind(windSpeed, NearWaves.WaveMinWind);   // the leftover waves offshore grow with fetch too (bays stay calm)
            m.SetFloat("_FetchFull", WindSea.ScaleFetch(grownWind, NearWaves.WaveFetch, windSpeed, settings.LeeLength.Value));
            m.SetFloat("_LeeLength", settings.LeeLength.Value);
            m.SetFloat("_Surf", settings.Surf.Value);
            // Sea shape: Auto (slider below 0) follows the surface wind setting: parallel swell lines below ~4 m/s,
            // short-crested from ~10 m/s; otherwise the slider's fixed value.
            float shape = settings.SeaShape.Value;
            m.SetFloat("_Choppy", shape < 0 ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(4, 10, windSpeed)) : shape);
            m.SetFloat("_SwellWaveHeight", 1.5f * settings.SwellHeightNow);
            m.SetFloat("_SurfHeight", SurfHeight);
            m.SetFloat("_CoastEffect", settings.CoastEffect.Value);          // m, for the surf line (breaks at depth ~1.3 x H)
            m.SetFloat("_WindSpeed", windSpeed);
            // Leftover waves offshore (NearWaves.WaveMinWind): real wind, live-wave spectrum wind, least wind near coasts / far out.
            m.SetVector("_MinWave", new Vector4(windSpeed, LiveWaves.SpectrumWind(NearWaves.WaveWind(windSpeed, NearWaves.WaveMinWind)), NearWaves.MinWaveWind, NearWaves.OffshoreMinWind));
            m.SetFloat("_OnsetSpeed", OnsetSpeed);
            m.SetFloat("_FullSpeed", FullSpeed);

            // Crests travel downwind, faster in stronger wind; wrapped far out to keep float precision (one jump).
            // Realistic (Settings, default): 0.9 x the crest speed of the shortest wind-sea train (0.52 x the
            // Pierson-Moskowitz peak length), about 0.74 x wind: 7.4 m/s at 10 m/s wind. Calm: the old slow drift.
            bool realistic = WeatherSettings.Instance.RealWaveSpeeds.Value == 1;
            // Scaled with the trains' length (_PatternLength, below): slower in a young sea near coasts and at most ~0.7 x wind.
            float crestSpeed = realistic ? 0.74f * windSpeed * TrainScale(windSpeed) : CrestSpeedFactor * windSpeed * windSpeed;
            _drift = (_drift + Time.deltaTime * crestSpeed) % 50000f;
            m.SetFloat("_RealSpeed", realistic ? 1 : 0);
            var perf = WeatherSettings.Instance;
            m.SetFloat("_FastSwell", perf.FastSwell.Value);
            m.SetFloat("_NarrowBlend", perf.NarrowBlend.Value);
            m.SetFloat("_SkipFaint", perf.SkipFaint.Value);
            m.SetFloat("_FastRough", perf.FastRough.Value);
            m.SetFloat("_SpeckOne", perf.SpeckOne.Value);
            m.SetFloat("_FarReach", FarCapReach);
            m.SetFloat("_RagReach", perf.RagReach.Value / 250f);
            m.SetFloat("_HalfRes", perf.WaveRes.Value > 0 ? 1 : 0);
            m.SetFloat("_SeaRadius", _seaRadius);
            m.SetFloat("_FewTrains", perf.FewTrains.Value);
            m.SetFloat("_FastGlint", perf.FastGlint.Value);
            m.SetFloat("_FoamDrift", _drift);
            m.SetFloat("_Strength", WeatherSettings.Instance.WhitecapAmount.Value);
            m.SetFloat("_WaveShade", WaveShading ? 1 : 0);
            m.SetFloat("_CapsOn", caps ? 1 : 0);
            _capsNow = caps;
            _needCaps = caps || (settings.Surf.Value > 0.001f && CoastMap.Texture != null && SurfHeight > SurfMinHeight);

            // Wave lines: strength (Wave settings) and the main wave length for the wind, m (~7 m at 3 m/s, 80 m at 10 m/s).
            m.SetFloat("_PatternStrength", lines ? PatternStrength : 0);
            m.SetFloat("_PatchStrength", lines ? PatchStrength : 0);
            // Live waves (Stock water test): Vind's sea layer draws them as its wind sea, with the lee / fetch effects.
            bool live = LiveWaves.Shading;
            m.SetFloat("_LiveOn", live ? 1 : 0);
            if (live)
            {
                m.SetTexture("_LiveFine", LiveWaves.Map(0));
                m.SetTexture("_LiveMed", LiveWaves.Map(1));
                m.SetVector("_LiveLen", new Vector4(LiveWaves.Length(0), LiveWaves.Length(1), 0, 0));
            }
            m.SetFloat("_CapSuppress", Mathf.Lerp(1, 0.5f, HighUp));
            // Slider 1 = the earlier 0.4 (user); stronger near the surface, where the glint shows the slicks only faintly: a power
            // law (straight on a log-log plot) through x10 at 100 m and x3 at 1 km camera altitude, x1 from ~8 km up (user).
            float slickNear = Mathf.Clamp(3 * Mathf.Pow(1000 / Mathf.Max(_cameraAltitude, 1), 0.523f), 1, 10);
            m.SetFloat("_SlickStrength", lines ? 0.4f * WeatherSettings.Instance.CalmSlicks.Value * slickNear : 0);
            var s = WeatherSettings.Instance;
            m.SetFloat("_SpeckBright", s.SpeckBrightness.Value);
            Shader.SetGlobalFloat("_VindWaterBright", s.WaterBrightness.Value / 100f);   // global: every sea-layer material, no per-copy setting
            m.SetFloat("_LineLimit", s.LineLimit.Value);
            m.SetFloat("_WindSea", lines ? s.WindSea.Value : 0);
            m.SetFloat("_SunWaves", s.SunWaves.Value);
            m.SetFloat("_SkyReflect", s.SkyReflection.Value);
            // Wind sea: in calm the Pierson-Moskowitz peak length 0.83 x U^2 m (as before); from 3 m/s the growth law's peak
            // length at the camera's fetch (WindSea: 31 m at 10 m/s open sea, 8 m at 5 km fetch).
            m.SetFloat("_PatternLength", PatternLength(windSpeed));
            m.SetFloat("_FoamTime", (float)(Time.timeSinceLevelLoad % 100000));

            // Juno's own sun light: RenderSettings.sun is not set in flight, and the fallback (sun straight overhead) lit the
            // whitecaps and surf at night (user).
            var sun = Game.Instance?.FlightScene?.ViewManager?.GameView?.SunLight ?? RenderSettings.sun;
            if (sun != null)
            {
                m.SetVector("_SunDirWorld", -sun.transform.forward);
                m.SetVector("_SunColor", sun.color * Mathf.Min(sun.intensity, 1.5f));
            }
            else
            {
                m.SetVector("_SunDirWorld", upWorld);
                m.SetVector("_SunColor", Color.white);
            }

            return true;
        }

        /// <summary>
        /// Wind 10 m above the sea straight below the craft (planet frame), refreshed 4× a second. The craft's own wind
        /// is wrong for the sea when flying high (it is the high-altitude wind there).
        /// </summary>
        private static Vector3d SeaWind(IPlanetNode planet, ModApi.Craft.ICraftNode craft)
        {
            if (Time.unscaledTime - _seaWindTime < 0.25f && _seaWindPlanet == planet)
            {
                return _seaWind;
            }

            var s = WeatherSettings.Instance;
            var data = planet.PlanetData;
            Vector3d below = craft.Position.normalized * (data.Radius + data.SeaLevel + 10);
            double time = Game.Instance.FlightScene.FlightState.Time;
            _seaWind = WindModel.WindAt(planet, below, time, 10, s.SurfaceWindSpeed.Value, s.HighAltitudeWindSpeed.Value, s.WindDirection.Value, 0, 0, 0).Velocity; // No gusts: steady direction for the crests.
            _seaWindTime = Time.unscaledTime;
            _seaWindPlanet = planet;
            return _seaWind;
        }

        /// <summary>Swaps the second <c>Graphics.DrawMesh</c> call in DrawQuads (the water; the first is terrain).</summary>
        private static IEnumerable<CodeInstruction> ReplaceWaterDraw(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var calls = code.Where(i => i.Calls(DrawMeshMethod)).ToList();
            if (calls.Count != 2)
            {
                throw new InvalidOperationException("expected 2 Graphics.DrawMesh calls in DrawQuads, found " + calls.Count);
            }

            calls[1].operand = AccessTools.Method(typeof(WhitecapLayer), nameof(DrawWater));
            return code;
        }

        /// <summary>Length factor of the calm wind lee behind land: longer in stronger wind (user); 1 at 8 m/s, 0.5 .. 2.5, in
        /// steps of 0.25 so the coast map is rebuilt only on a real change.</summary>
        private static float WakeScale(float windSpeed) => Mathf.Round(Mathf.Clamp(windSpeed / 8, 0.5f, 2.5f) * 4) / 4;

        /// <summary>
        /// Wave resolution Half / Third (Advanced Settings > Performance): before each camera that draws the sea renders, work out the sea pass's
        /// pattern into a half-size texture (shader pass 3: each pixel's view ray meets the sea sphere), which pass 1 then
        /// only looks up. A quarter of the per-pixel wave work (user: 100 -> 78 fps with the sea effects on).
        /// </summary>
        private static void RenderPattern(Camera camera)
        {
            try
            {
                if (_material == null || _loadFailed || WeatherSettings.Instance.WaveRes.Value == 0 || Time.frameCount - _lastDrawFrame > 2
                    || (camera.cullingMask & (1 << _waterLayer)) == 0
                    || (_seaCameraFrame >= Time.frameCount - 1 && !_seaCameraAny && !SeaCameras.Contains(camera)))
                {
                    return;
                }

                int divisor = WeatherSettings.Instance.WaveRes.Value == 2 ? 3 : 2;
                int width = Mathf.Max(1, camera.pixelWidth / divisor), height = Mathf.Max(1, camera.pixelHeight / divisor);
                if (!PatternTargets.TryGetValue(camera, out var target) || target == null || target.width != width || target.height != height)
                {
                    if (target != null)
                    {
                        target.Release();
                        UnityEngine.Object.Destroy(target);
                    }

                    var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf) ? RenderTextureFormat.RGHalf : RenderTextureFormat.ARGBHalf;
                    target = new RenderTexture(width, height, 0, format)
                    {
                        name = "Vind Sea Pattern",
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.DontSave,
                    };
                    target.Create();
                    PatternTargets[camera] = target;
                }

                // Corner view rays, world: bottom-left, top-left, top-right, bottom-right.
                camera.CalculateFrustumCorners(new Rect(0, 0, 1, 1), 1, Camera.MonoOrStereoscopicEye.Mono, Corners);
                _material.SetVector("_RayBL", camera.transform.TransformVector(Corners[0]));
                _material.SetVector("_RayTL", camera.transform.TransformVector(Corners[1]));
                _material.SetVector("_RayTR", camera.transform.TransformVector(Corners[2]));
                _material.SetVector("_RayBR", camera.transform.TransformVector(Corners[3]));
                _material.SetVector("_SeaCamPos", camera.transform.position);
                _utility.CopyPropertiesFromMaterial(_material);
                var previous = RenderTexture.active;
                Graphics.Blit(null, target, _utility, 2);
                RenderTexture.active = previous;
                _material.SetTexture("_SeaPatternTex", target);
                _seaOnly?.SetTexture("_SeaPatternTex", target);
                _seaOnWaves?.SetTexture("_SeaPatternTex", target);
                _onePass?.SetTexture("_SeaPatternTex", target);
            }
            catch (System.Exception e)
            {
                WeatherSettings.Instance.WaveRes.Value = 0;
                Debug.LogError(Mod.LogPrefix + "Reduced wave resolution switched off after an error: " + e);
            }
        }

        /// <summary>
        /// Roughness cache (Settings > Performance): the slowly changing roughness field (gust patches, streaks, wind wakes,
        /// foam rows) baked into an 80 km map around the camera every 0.5 s and an 800 km one every 2 s (shader pass 4),
        /// instead of ~20 noise lookups per pixel in the sea pass and ~10 in the whitecap pass every frame.
        /// </summary>
        private static void BakeRoughness(Material m)
        {
            // 512 texels (156 m near, 1.6 km far): gust patches are 1-10 km and streaks 1-5 km apart. Near every 2 s, far every
            // 7 s, never both in one frame: 1024 texels every 0.5 s with both at once made a frame-time spike twice a second
            // (independent review: why the cache gained only 1-2 fps).
            const float nearSize = 80000;
            const int texels = 512;
            if (WeatherSettings.Instance.RoughCache.Value != 1)
            {
                m.SetFloat("_RoughCache", 0);
                return;
            }

            if (_roughAnchor != _anchorVersion)
            {
                _roughAnchor = _anchorVersion;
                _nearBaked = _farBaked = -100;   // new frame: both again, one per frame
                _farStep = -1;
            }

            float now = Time.unscaledTime;
            bool bakedThisFrame = false;
            if (_roughNear == null || now - _nearBaked > 2f || (_cameraXY - _nearCenter).magnitude > nearSize * 0.25f)
            {
                _nearCenter = new Vector2(Mathf.Round(_cameraXY.x / 5000) * 5000, Mathf.Round(_cameraXY.y / 5000) * 5000);
                _roughNear = Bake(m, _roughNear, _nearCenter, nearSize, texels, "_RoughNear");
                _nearBaked = now;
                bakedThisFrame = true;
            }

            // Far map: 1024 texels over 400 km (390 m; 1.6 km smeared the ~2.5 km wind streaks into haze from high up, user), baked
            // as four 512 quarters on four frames into a staging map, which then replaces the current one.
            if (!bakedThisFrame && _farStep < 0 && (_roughFar == null || now - _farBaked > 7f || (_cameraXY - _farCenter).magnitude > FarSize * 0.25f))
            {
                _farStageCenter = new Vector2(Mathf.Round(_cameraXY.x / 25000) * 25000, Mathf.Round(_cameraXY.y / 25000) * 25000);
                _farStep = 0;
            }

            if (!bakedThisFrame && _farStep >= 0)
            {
                _roughFarStage = MakeBakeTarget(_roughFarStage, 2 * texels, "_RoughFarStage");
                _roughFarQuarter = MakeBakeTarget(_roughFarQuarter, texels, "_RoughFarQuarter");
                var origin = _farStageCenter - new Vector2(FarSize / 2, FarSize / 2);
                int qx = _farStep % 2, qy = _farStep / 2;
                BakeInto(m, _roughFarQuarter, origin + new Vector2(qx, qy) * (FarSize / 2), FarSize / 2, texels);
                Graphics.CopyTexture(_roughFarQuarter, 0, 0, 0, 0, texels, texels, _roughFarStage, 0, 0, qx * texels, qy * texels);
                _farStep++;
                if (_farStep == 4)
                {
                    var swap = _roughFar;
                    _roughFar = _roughFarStage;
                    _roughFarStage = swap;
                    _farCenter = _farStageCenter;
                    _farBaked = now;
                    _farStep = -1;
                    m.SetTexture("_RoughFar", _roughFar);
                    m.SetVector("_RoughFarOrigin", new Vector4(origin.x, origin.y, FarSize, 2 * texels));
                }
            }

            m.SetFloat("_RoughCache", _roughNear != null && _roughFar != null ? 1 : 0);
        }

        private static RenderTexture Bake(Material m, RenderTexture target, Vector2 center, float size, int texels, string name)
        {
            target = MakeBakeTarget(target, texels, name);
            var origin = center - new Vector2(size / 2, size / 2);
            BakeInto(m, target, origin, size, texels);
            m.SetTexture(name, target);
            m.SetVector(name + "Origin", new Vector4(origin.x, origin.y, size, texels));   // w: texels (smooth sampling)
            return target;
        }

        private static RenderTexture MakeBakeTarget(RenderTexture target, int texels, string name)
        {
            if (target != null && target.width == texels)
            {
                return target;
            }

            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }

            var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGHalf) ? RenderTextureFormat.RGHalf : RenderTextureFormat.ARGBHalf;
            target = new RenderTexture(texels, texels, 0, format)
            {
                name = "Vind " + name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            target.Create();
            return target;
        }

        private static void BakeInto(Material m, RenderTexture target, Vector2 origin, float size, int texels)
        {
            m.SetVector("_BakeOrigin", new Vector4(origin.x, origin.y, size, texels));
            _utility.CopyPropertiesFromMaterial(m);
            var previous = RenderTexture.active;
            Graphics.Blit(null, target, _utility, 3);
            RenderTexture.active = previous;
        }

        /// <summary>Frees the half-res pattern textures (leaving the flight scene).</summary>
        public static void ReleasePatterns()
        {
            foreach (var target in PatternTargets.Values)
            {
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
            }

            PatternTargets.Clear();
            foreach (var target in new[] { _roughNear, _roughFar, _roughFarStage, _roughFarQuarter })
            {
                if (target != null)
                {
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                }
            }

            _roughNear = _roughFar = _roughFarStage = _roughFarQuarter = null;
            _farStep = -1;
        }
    }
}
