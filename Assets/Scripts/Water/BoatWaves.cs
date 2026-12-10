namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using Assets.Scripts;
    using HarmonyLib;
    using ModApi.Craft;
    using Unity.Collections;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Debug = UnityEngine.Debug;

    /// <summary>
    /// Floating craft ride Vind's sea ("Boats ride the swell" / "Boats ride the waves", with the 3D waves on). Juno floats
    /// craft on its own sine waves, which Vind hides: now the height it asks for (ReferenceFrame.GetWaterWaveOffset) is the
    /// drawn surface - swell and / or wind waves, both tile copies, shelter near coasts - worked out on the GPU by the near
    /// water's own displacement code (VindWaveProbe.shader) on a 32 x 32 grid round each floating craft and read back a frame
    /// late (extrapolated by each point's rate of change). Up to 16 grids per frame in one pass: the player's craft every
    /// frame, other floating craft (those Juno runs water physics for) take the other 15 in turn. On top of Juno's buoyancy:
    /// its push leans with the surface slope (surge, surfing) and a pull towards the water's circling motion; Juno's
    /// anti-bobbing step damps vertical speed towards the water's instead of to zero. On Juno's Water Physics Low (one
    /// all-or-nothing buoyancy at the centre of mass) the hull rises with the wave height and leans to the surface (LowTilt).
    /// Both off, or the 3D waves off: Juno's own floating, unchanged.
    /// </summary>
    public static class BoatWaves
    {
        private const string ShaderPath = "Assets/Scripts/Water/Shader/VindWaveProbe.shader";
        public const int N = 32;               // grid texels across (PROBE_N in the shader)
        public const int Slots = 16;           // grids per pass (PROBE_SLOTS)
        private const float OrbitTime = 2;     // s: how fast a floating part takes on the water's circling speed
        private const float MeanTime = 8;      // s: the craft's own (driven) speed, left alone by that pull
        private const float WaterMass = 10;    // Juno's buoyancy per displaced (scaled) volume: density 1000 x 0.01
        private const float SeaReach = 50;     // m: a craft's lowest point higher above the sea gets no grid (dropped above 60 m)
        private const float LandHeight = 2;    // m: ground under the craft higher above sea level = on land, no grid (3 m to drop)
        private const float SeenFor = 3;       // s: a craft whose water physics has not run for this long is dropped

        private sealed class Map
        {
            public float[] H, E, Nn, RH, RE, RN;   // height, east / north shift (m), and their rates (m/s), row-major y
            public Vector2 Origin;                 // anchor-frame xy of texel (0, 0), m
            public float Step;                     // m between texels
            public float Time;                     // when the GPU worked it out (Time.time)
        }

        // One floating craft: its latest grid and size.
        private sealed class Boat
        {
            public Map Map, Spare;   // latest grid; the one before, reused for the next (no garbage per frame)
            public float Span = 40, Radius = 12, NextBounds, Seen;   // Radius: craft bounds' half diagonal, m
            public bool Gridded;                                      // had a grid last frame (the limits above apply with a margin)
        }

        private struct Pending
        {
            public Boat Boat;
            public Map Map;
        }

        private static Shader _shader;
        private static Material _material;
        private static RenderTexture _target;
        private static bool _failed, _pending;
        private static Pending[] _requested;
        private static int _probeFrame = -1, _cursor;
        private static Boat _player;
        private static AccessTools.FieldRef<object, bool> _craftWaves;
        private static readonly Dictionary<ICraftScript, Boat> Boats = new Dictionary<ICraftScript, Boat>();
        private static readonly List<ICraftScript> Others = new List<ICraftScript>();
        private static readonly List<ICraftScript> Dropped = new List<ICraftScript>();
        private static readonly List<Pending> Batch = new List<Pending>();
        private static readonly HashSet<object> Forced = new HashSet<object>();
        private static readonly Dictionary<Rigidbody, Vector3> MeanVelocity = new Dictionary<Rigidbody, Vector3>();
        private static readonly Dictionary<Rigidbody, Hull> Hulls = new Dictionary<Rigidbody, Hull>();

        /// <summary>A body's outline for the tilt on Water Physics Low, from its floating parts in body space (made again when its part count changes).</summary>
        private sealed class Hull
        {
            public int Parts, Normal = -1, A, B;   // body axes: the one up when first floating, the two across it
            public float Sign = 1, HalfA, HalfB;   // m: half the parts' spread along A / B (at least 1)
            public Vector2 LastError;
            public bool HasLast;
        }

        private static System.Reflection.MethodInfo _setScaled, _setUnder;
        private static Vector4[] Texels;   // one grid copied out of the readback
        private static readonly Vector4[] Origins = new Vector4[Slots], StepXs = new Vector4[Slots], StepYs = new Vector4[Slots];

        private const float StatusEvery = 10;  // s between status lines in Player.log while a craft floats
        private static float _nextStatus;
        private static int _readGrids;          // grids read back since the last status line
        private static string _playerNote = "no water physics running for it";
        private static PrecisionModeType? _playerPrecision;   // Juno's Water Physics quality on the player's craft

        private static Matrix4x4? _benchAnchor;   // the editor bench's anchor frame (no planet there)

        private static Matrix4x4 Anchor => _benchAnchor ?? WhitecapLayer.ToAnchor;

        private static bool Swell => WeatherSettings.Instance.BoatSwell.Value == 1;

        private static bool Waves => WeatherSettings.Instance.BoatWaves.Value == 1;

        /// <summary>Vind's sea carries floating craft now (3D waves on and at least one switch on).</summary>
        public static bool Active => !_failed && NearWaves.On && (Swell || Waves);

        public static void Apply(Harmony harmony)
        {
            try
            {
                var frame = AccessTools.TypeByName("Assets.Scripts.Flight.GameView.ReferenceFrame");
                var water = AccessTools.TypeByName("Assets.Scripts.Craft.BodyWaterPhysics");
                var craft = AccessTools.TypeByName("Assets.Scripts.Craft.CraftScript");
                var offset = frame != null ? AccessTools.Method(frame, "GetWaterWaveOffset", new[] { typeof(Vector3), typeof(float) }) : null;
                var buoyancy = water != null ? AccessTools.Method(water, "ApplyBuoyancy") : null;
                var bobbing = water != null ? AccessTools.Method(water, "ReduceBobbing") : null;
                if (offset == null || buoyancy == null || bobbing == null || craft == null || AccessTools.Field(craft, "_waterWavesEnabled") == null)
                {
                    _failed = true;
                    Debug.LogWarning(Mod.LogPrefix + "Boat physics on Vind's waves skipped: Juno's water physics not as expected.");
                    return;
                }

                _craftWaves = AccessTools.FieldRefAccess<bool>(craft, "_waterWavesEnabled");
                harmony.Patch(offset, prefix: new HarmonyMethod(typeof(BoatWaves), nameof(OffsetPrefix)));
                harmony.Patch(buoyancy, prefix: new HarmonyMethod(typeof(BoatWaves), nameof(BuoyancyPrefix)), postfix: new HarmonyMethod(typeof(BoatWaves), nameof(BuoyancyPostfix)));
                harmony.Patch(bobbing, prefix: new HarmonyMethod(typeof(BoatWaves), nameof(BobbingPrefix)));
                Debug.Log(Mod.LogPrefix + "Boat physics patches applied (Juno's wave height, buoyancy, anti-bobbing).");
            }
            catch (Exception e)
            {
                _failed = true;
                Debug.LogError(Mod.LogPrefix + "Boat physics patch failed: " + e);
            }
        }

        /// <summary>Once a frame, with the near water's material just refreshed: the grids round the floating craft.</summary>
        public static void Probe(Material near)
        {
            if (_probeFrame == Time.frameCount)
            {
                return;
            }

            _probeFrame = Time.frameCount;
            try
            {
                if (!Active || _pending || near == null || !SystemInfo.supportsAsyncGPUReadback)
                {
                    return;
                }

                var player = Game.Instance?.FlightScene?.CraftNode?.CraftScript;
                // Only craft Juno runs water physics for are listed (BuoyancyPrefix), the player's too: nothing near the sea, no
                // work. Drop craft that are gone or no longer listed; the rest besides the player share the free slots in turn.
                Dropped.Clear();
                Others.Clear();
                foreach (var pair in Boats)
                {
                    if (IsGone(pair.Key) || Time.time - pair.Value.Seen > SeenFor)
                    {
                        Dropped.Add(pair.Key);
                    }
                    else if (pair.Key != player)
                    {
                        Others.Add(pair.Key);
                    }
                }

                foreach (var c in Dropped)
                {
                    Boats.Remove(c);
                }

                _player = player != null && Boats.TryGetValue(player, out var pb) ? pb : null;
                if (_player == null)
                {
                    _playerNote = "no water physics running for it";
                }

                Batch.Clear();
                if (player != null)
                {
                    Plan(player, _player);
                }

                int free = Slots - Batch.Count;
                int take = Mathf.Min(free, Others.Count);
                for (int k = 0; k < take; k++)
                {
                    var c = Others[(_cursor + k) % Others.Count];
                    Plan(c, Boats[c]);
                }

                _cursor = Others.Count > 0 ? (_cursor + take) % Others.Count : 0;
                if (Boats.Count > 0 && Time.unscaledTime >= _nextStatus)
                {
                    _nextStatus = Time.unscaledTime + StatusEvery;
                    Status(player);
                }

                if (Batch.Count == 0 || !EnsureGpu())
                {
                    return;
                }

                Render(near, Batch.Count, new Vector4(Waves ? 1 : 0, Swell ? 1 : 0, 0, 0));
                _requested = Batch.ToArray();
                _pending = true;
                AsyncGPUReadback.Request(_target, 0, 0, N, 0, N * Batch.Count, 0, 1, TextureFormat.RGBAFloat, Received);
            }
            catch (Exception e)
            {
                _failed = true;
                _pending = false;
                Debug.LogError(Mod.LogPrefix + "Boat physics on Vind's waves off after an error: " + e);
            }
        }

        private static bool IsGone(ICraftScript craft) => craft == null || (craft as UnityEngine.Object) == null;

        private static Boat Touch(ICraftScript craft)
        {
            if (!Boats.TryGetValue(craft, out var boat))
            {
                boat = new Boat();
                Boats[craft] = boat;
            }

            boat.Seen = Time.time;
            return boat;
        }

        // A grid for this craft in this frame's pass, or none (and its map dropped) when its lowest point (bounds sphere) is well
        // above the sea or it stands on land (Juno runs water physics for low craft on a coast too).
        private static void Plan(ICraftScript craft, Boat boat)
        {
            if (boat == null || craft.CenterOfMass == null)
            {
                return;
            }

            if (Time.unscaledTime >= boat.NextBounds)
            {
                boat.NextBounds = Time.unscaledTime + 2;
                boat.Radius = craft.CalculateBounds().extents.magnitude;
                boat.Span = Mathf.Clamp(2 * boat.Radius + 16, 32, 400);
            }

            Vector3 pos = craft.CenterOfMass.position;
            Vector3 sea = craft.ReferenceFrame.GetWaterPosBelowPoint(pos, false, null);
            float lowest = Vector3.Dot(pos - sea, -craft.GravityNormal) - boat.Radius;
            var flight = craft.FlightData;
            double ground = flight != null ? flight.AltitudeAboveSeaLevel - flight.AltitudeAboveTerrain : 0;   // m above sea level
            if (lowest > (boat.Gridded ? SeaReach + 10 : SeaReach) || ground > (boat.Gridded ? LandHeight + 1 : LandHeight))
            {
                if (boat == _player)
                {
                    _playerNote = ground > LandHeight
                        ? string.Format(CultureInfo.InvariantCulture, "over land (ground {0:F1} m above sea level), no grid", ground)
                        : string.Format(CultureInfo.InvariantCulture, "lowest point {0:F0} m above the sea, no grid", lowest);
                }

                boat.Map = null;
                boat.Gridded = false;
                return;
            }

            boat.Gridded = true;
            if (boat == _player)
            {
                _playerNote = null;   // Status reads its grid
            }

            Batch.Add(new Pending { Boat = boat, Map = PlaceGrid(Batch.Count, sea, boat.Span, Time.time, boat) });
        }

        // Grid round a sea point, snapped to its spacing in the anchor frame (so the same sea points come back for rates).
        private static Map PlaceGrid(int slot, Vector3 sea, float span, float time, Boat boat)
        {
            var toAnchor = Anchor;
            Vector3 east = toAnchor.GetRow(0), north = toAnchor.GetRow(1);
            Vector3 seaAnchor = toAnchor.MultiplyPoint(sea);
            float step = span / (N - 1);
            var origin = new Vector2(Mathf.Floor((seaAnchor.x - span / 2) / step) * step, Mathf.Floor((seaAnchor.y - span / 2) / step) * step);
            Origins[slot] = sea + east * (origin.x - seaAnchor.x) + north * (origin.y - seaAnchor.y);
            StepXs[slot] = new Vector4(east.x * step, east.y * step, east.z * step, N);
            StepYs[slot] = new Vector4(north.x * step, north.y * step, north.z * step, N);
            var map = boat.Spare != null && boat.Spare != boat.Map ? boat.Spare : new Map();
            boat.Spare = null;
            map.Origin = origin;
            map.Step = step;
            map.Time = time;
            return map;
        }

        private static bool EnsureGpu()
        {
            if (_material != null)
            {
                return true;
            }

            _shader = _shader != null ? _shader : Mod.Instance.ResourceLoader.LoadAsset<Shader>(ShaderPath);
            if (_shader == null || !_shader.isSupported)
            {
                _failed = true;
                Debug.LogWarning(Mod.LogPrefix + "Boat physics on Vind's waves off: " + ShaderPath + " not found or not supported.");
                return false;
            }

            MakeGpu(_shader);
            Debug.Log(Mod.LogPrefix + "Boat physics on Vind's waves running: wave probe shader loaded.");
            return true;
        }

        private static void MakeGpu(Shader shader)
        {
            _material = new Material(shader) { name = "Vind wave probe", hideFlags = HideFlags.DontSave };
            _target = new RenderTexture(N, N * Slots, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Point,
                name = "Vind wave probe",
                hideFlags = HideFlags.DontSave,
            };
            _target.Create();
        }

        private static void Render(Material near, int count, Vector4 parts)
        {
            _material.CopyPropertiesFromMaterial(near);
            _material.SetVectorArray("_ProbeOrigins", Origins);
            _material.SetVectorArray("_ProbeStepXs", StepXs);
            _material.SetVectorArray("_ProbeStepYs", StepYs);
            _material.SetFloat("_ProbeCount", count);
            _material.SetVector("_ProbeParts", parts);   // x wind waves, y swell: 1 = in
            Graphics.Blit(null, _target, _material, 0);
        }

        private static void Received(AsyncGPUReadbackRequest request)
        {
            _pending = false;
            var batch = _requested;
            _requested = null;
            if (request.hasError || batch == null || !Active)
            {
                return;
            }

            var data = request.GetData<Vector4>();
            for (int s = 0; s < batch.Length && (s + 1) * N * N <= data.Length; s++)
            {
                Ingest(batch[s].Boat, batch[s].Map, data, s * N * N);
                _readGrids++;
            }
        }

        // One craft's new grid: values, and rates from its last grid at the same sea points over the time between both (grids
        // are snapped to their spacing, so usually a whole-texel shift: plain differences; else a bilinear look-up).
        private static void Ingest(Boat boat, Map map, NativeArray<Vector4> data, int at)
        {
            var prev = boat.Map;
            float dt = prev != null ? map.Time - prev.Time : 0;
            if (prev != null && dt <= 1e-3f)
            {
                boat.Spare = map;
                return;   // paused: keep the map that has rates
            }

            const int count = N * N;
            if (Texels == null)
            {
                Texels = new Vector4[count];
            }

            NativeArray<Vector4>.Copy(data, at, Texels, 0, count);
            if (map.H == null)
            {
                map.H = new float[count];
                map.E = new float[count];
                map.Nn = new float[count];
                map.RH = new float[count];
                map.RE = new float[count];
                map.RN = new float[count];
            }

            Array.Clear(map.RH, 0, count);
            Array.Clear(map.RE, 0, count);
            Array.Clear(map.RN, 0, count);
            for (int i = 0; i < count; i++)
            {
                var v = Texels[i];
                bool ok = !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) && Mathf.Abs(v.x) < 100;
                map.H[i] = ok ? v.x : 0;
                map.E[i] = ok ? v.y : 0;
                map.Nn[i] = ok ? v.z : 0;
            }

            if (prev != null && prev.H != null && dt < 0.5f)
            {
                float inv = 1 / dt;
                Vector2 off = (map.Origin - prev.Origin) / map.Step;
                int ox = Mathf.RoundToInt(off.x), oy = Mathf.RoundToInt(off.y);
                bool whole = Mathf.Abs(prev.Step - map.Step) < 1e-4f * map.Step && Mathf.Abs(off.x - ox) < 1e-3f && Mathf.Abs(off.y - oy) < 1e-3f;
                for (int y = 0; y < N; y++)
                {
                    for (int x = 0; x < N; x++)
                    {
                        int i = y * N + x;
                        float h, e, n;
                        if (whole)
                        {
                            int px = x + ox, py = y + oy;
                            if (px < 0 || py < 0 || px >= N || py >= N)
                            {
                                continue;
                            }

                            int j = py * N + px;
                            h = prev.H[j];
                            e = prev.E[j];
                            n = prev.Nn[j];
                        }
                        else if (!Sample(prev, map.Origin + new Vector2(x, y) * map.Step, out h, out e, out n))
                        {
                            continue;
                        }

                        map.RH[i] = (map.H[i] - h) * inv;
                        map.RE[i] = (map.E[i] - e) * inv;
                        map.RN[i] = (map.Nn[i] - n) * inv;
                    }
                }
            }

            boat.Spare = prev;
            boat.Map = map;
        }

        // A point's grid cell: first texel index and the fractions within the cell; false outside the grid.
        private static bool Cell(Map m, Vector2 a, out int i, out float tx, out float ty)
        {
            float fx = (a.x - m.Origin.x) / m.Step, fy = (a.y - m.Origin.y) / m.Step;
            if (fx < 0 || fy < 0 || fx > N - 1 || fy > N - 1)
            {
                i = 0;
                tx = ty = 0;
                return false;
            }

            int x0 = Mathf.Min((int)fx, N - 2), y0 = Mathf.Min((int)fy, N - 2);
            tx = fx - x0;
            ty = fy - y0;
            i = y0 * N + x0;
            return true;
        }

        private static float Bilinear(float[] v, int i, float tx, float ty)
        {
            float a = v[i] + (v[i + 1] - v[i]) * tx, b = v[i + N] + (v[i + N + 1] - v[i + N]) * tx;
            return a + (b - a) * ty;
        }

        // Bilinear lookup of height and shift at anchor xy; false outside the map.
        private static bool Sample(Map m, Vector2 a, out float h, out float e, out float n)
        {
            h = e = n = 0;
            if (m.H == null || !Cell(m, a, out int i, out float tx, out float ty))
            {
                return false;
            }

            h = Bilinear(m.H, i, tx, ty);
            e = Bilinear(m.E, i, tx, ty);
            n = Bilinear(m.Nn, i, tx, ty);
            return true;
        }

        private static bool Inside(Map m, Vector2 a)
        {
            if (m == null || m.H == null)
            {
                return false;
            }

            float fx = (a.x - m.Origin.x) / m.Step, fy = (a.y - m.Origin.y) / m.Step;
            return fx >= 1 && fy >= 1 && fx <= N - 2 && fy <= N - 2;
        }

        // The grid over an anchor point: the asking craft's own first, then the player's, then any other.
        private static Map MapAt(Vector2 a, Boat own)
        {
            if (Inside(own?.Map, a))
            {
                return own.Map;
            }

            if (Inside(_player?.Map, a))
            {
                return _player.Map;
            }

            foreach (var b in Boats.Values)
            {
                if (Inside(b.Map, a))
                {
                    return b.Map;
                }
            }

            return null;
        }

        /// <summary>
        /// The sea at a frame point: surface height (m above flat sea, carried on to now by its rate) and its rise rate; with
        /// full, also the surface slope (east, north; taken at the resting point, the sideways squeeze left out) and the water's
        /// sideways velocity (east, north; m/s). The surface over a point is the moved one, so its resting point is found
        /// first (3 steps). False where no craft's grid covers it.
        /// </summary>
        // One Player.log line every StatusEvery s while a craft floats: proof the boat physics runs, and what it reads.
        private static void Status(ICraftScript player)
        {
            string own = _playerNote;
            if (own == null && _player != null && player?.CenterOfMass != null)
            {
                Vector3 pos = player.CenterOfMass.position;
                Vector3 sea = player.ReferenceFrame.GetWaterPosBelowPoint(pos, false, null);
                own = _player.Map == null
                    ? "grid asked for, not read back yet"
                    : Surface(sea, _player, true, out float h, out var slope, out _, out float rise)
                        ? string.Format(CultureInfo.InvariantCulture, "grid {0:F0} m across, water {1:+0.00;-0.00} m under it, rising {2:+0.00;-0.00} m/s, slope {3:F1} deg", _player.Span, h, rise, Mathf.Atan(slope.magnitude) * Mathf.Rad2Deg)
                        : "under it is off its grid";
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture, "{0}Boat physics: {1} floating craft, {2} grids read in the last {3:F0} s; wind waves {4}, swell {5}; Juno water physics {6}; your craft: {7}",
                Mod.LogPrefix, Boats.Count, _readGrids, StatusEvery, Waves ? "on" : "off", Swell ? "on" : "off", _playerPrecision?.ToString() ?? "not seen", own ?? "not floating"));
            _readGrids = 0;
        }

        private static bool Surface(Vector3 framePos, Boat own, bool full, out float height, out Vector2 slope, out Vector2 flow, out float rise)
        {
            height = rise = 0;
            slope = flow = Vector2.zero;
            Vector2 a = Anchor.MultiplyPoint(framePos);
            var m = MapAt(a, own);
            if (m == null)
            {
                return false;
            }

            Vector2 rest = a;
            int i;
            float tx, ty;
            for (int it = 0; it < 3; it++)
            {
                if (!Cell(m, rest, out i, out tx, out ty))
                {
                    rest = a;
                    break;
                }

                rest = a - new Vector2(Bilinear(m.E, i, tx, ty), Bilinear(m.Nn, i, tx, ty));
            }

            if (!Cell(m, rest, out i, out tx, out ty))
            {
                return false;
            }

            rise = Bilinear(m.RH, i, tx, ty);
            height = Bilinear(m.H, i, tx, ty) + rise * Mathf.Clamp(Time.time - m.Time, 0, 0.5f);   // others refresh every few frames
            if (full)
            {
                var h = m.H;
                float dx = h[i + 1] - h[i] + (h[i + N + 1] - h[i + N] - h[i + 1] + h[i]) * ty;
                float dy = h[i + N] - h[i] + (h[i + N + 1] - h[i + 1] - h[i + N] + h[i]) * tx;
                slope = new Vector2(dx, dy) / m.Step;
                flow = new Vector2(Bilinear(m.RE, i, tx, ty), Bilinear(m.RN, i, tx, ty));
            }

            return true;
        }

        // Juno's wave height at a point: Vind's drawn surface instead, and Juno's own sine formula skipped (flat beyond the
        // grids; Juno's fade in shallow water kept). Inactive: Juno's formula runs unchanged.
        private static bool OffsetPrefix(Vector3 framePosition, float agl, ref float __result)
        {
            if (!Active)
            {
                return true;
            }

            try
            {
                __result = Surface(framePosition, null, false, out float h, out _, out _, out _) ? h * Mathf.Clamp01(agl / 20f) : 0;
                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        // Every craft Juno runs water physics for is a floating craft; Juno's craft skip wave heights when its own waves are off
        // in its quality settings: asked for while Vind carries them.
        private static void BuoyancyPrefix(object __instance)
        {
            try
            {
                var craft = (__instance as IBodyWaterPhysics)?.BodyScript?.CraftScript;
                if (craft == null || _craftWaves == null)
                {
                    return;
                }

                bool active = Active;
                if (active)
                {
                    Touch(craft);
                    if (craft == Game.Instance?.FlightScene?.CraftNode?.CraftScript)
                    {
                        _playerPrecision = (__instance as IBodyWaterPhysics)?.PrecisionMode;
                    }
                }

                if (active && !_craftWaves(craft))
                {
                    _craftWaves(craft) = true;
                    Forced.Add(craft);
                }
                else if (!active && Forced.Remove(craft))
                {
                    _craftWaves(craft) = false;
                }
            }
            catch (Exception)
            {
            }
        }

        // The slope push and the pull towards the water's circling motion, per floating part (at its position: pitch and roll).
        private static void BuoyancyPostfix(object __instance)
        {
            if (!Active)
            {
                return;
            }

            try
            {
                var water = __instance as IBodyWaterPhysics;
                var body = water?.BodyScript;
                var rb = body?.RigidBody;
                var craft = body?.CraftScript;
                if (rb == null || craft == null || !Boats.TryGetValue(craft, out var boat) || boat.Map == null)
                {
                    return;
                }

                bool low = water.PrecisionMode == PrecisionModeType.Low;
                if (low)
                {
                    LowHeave(water, rb, craft);
                }

                if (water.UnderWaterAmount <= 0)
                {
                    if (low)
                    {
                        Hulls.Remove(rb);
                    }

                    return;
                }

                Vector3 gravity = craft.GravityForce;
                float g = gravity.magnitude;
                Vector3 up = -gravity / Mathf.Max(g, 1e-3f);
                Vector3 east = Anchor.GetRow(0), north = Anchor.GetRow(1);
                Vector3 v = rb.velocity, vFlat = v - up * Vector3.Dot(up, v);
                if (MeanVelocity.Count > 512)
                {
                    MeanVelocity.Clear();
                }

                MeanVelocity.TryGetValue(rb, out var mean);
                mean = Vector3.Lerp(mean, vFlat, Mathf.Clamp01(Time.fixedDeltaTime / MeanTime));
                MeanVelocity[rb] = mean;

                void Push(Vector3 at, float mass)
                {
                    if (mass <= 0 || !Surface(at, boat, true, out _, out var slope, out var flow, out _))
                    {
                        return;
                    }

                    Vector3 downhill = -(east * slope.x + north * slope.y);
                    Vector3 waterVel = east * flow.x + north * flow.y;
                    Vector3 pv = rb.GetPointVelocity(at);
                    Vector3 own = pv - up * Vector3.Dot(up, pv) - mean;
                    rb.AddForceAtPosition(mass * g * downhill + mass / OrbitTime * (waterVel - own), at);
                }

                // Juno's IsPrecisionModePerPart is true only on Low (its name misleads): per part on High / Medium, where Juno
                // works out each part's volume, so the push turns the hull.
                if (water.PrecisionMode == PrecisionModeType.High || water.PrecisionMode == PrecisionModeType.Med)
                {
                    foreach (var part in body.Data.Parts)
                    {
                        var ps = part.PartScript;
                        var pw = ps?.WaterPhysics;
                        if (pw != null && ps.Data.BuoyancyScale > 0 && pw.PrecisionMode != PrecisionModeType.NotifyOnly && pw.DisplacedVolumeScaled > 0)
                        {
                            Push(ps.Transform.position, pw.DisplacedVolumeScaled * WaterMass);
                        }
                    }
                }
                else if (low)
                {
                    Push(rb.worldCenterOfMass, water.DisplacedVolumeScaled * WaterMass);
                    LowTilt(body, rb, boat, up);
                }
            }
            catch (Exception)
            {
            }
        }

        // Water Physics Low: Juno gives the whole buoyancy while the body's pivot is below the flat sea, else none. Measured
        // against Vind's wave height instead (Juno's height call, so its shallow-water fade too), so the hull rises and falls.
        private static void LowHeave(IBodyWaterPhysics water, Rigidbody rb, ICraftScript craft)
        {
            float total = water.TotalDisplacementVolumeScaled;
            if (total <= 0)
            {
                return;
            }

            Vector3 pivot = rb.position;
            bool juno = water.DisplacedVolumeScaled > 0;
            bool vind = craft.GetAltitudeAboveSeaLevel(pivot) < craft.ReferenceFrame.GetWaterWaveOffset(pivot, craft);
            if (vind == juno)
            {
                return;
            }

            var type = water.GetType();
            _setScaled = _setScaled ?? AccessTools.PropertySetter(type, "DisplacedVolumeScaled");
            _setUnder = _setUnder ?? AccessTools.PropertySetter(type, "UnderWaterAmount");
            if (_setScaled == null || _setUnder == null)
            {
                return;
            }

            // Juno's own push is density x 0.01 x volume against gravity (Vind takes density 1000 throughout).
            rb.AddForce((vind ? -1 : 1) * total * WaterMass * craft.GravityForce);
            _setScaled.Invoke(water, new object[] { vind ? total : 0f });
            _setUnder.Invoke(water, new object[] { vind ? 1f : 0f });
        }

        // Water Physics Low pushes only at the centre of mass, so nothing turned a hull (not even upright): the surface's plane
        // from 4 heights across the hull's outline, and a damped spring turning the hull's own plane towards it. Its natural
        // period grows with the hull (1.5 s up, ~11 s for 100 m), so short waves rock it less than long ones; upside down it
        // turns back at full strength.
        private static void LowTilt(IBodyScript body, Rigidbody rb, Boat boat, Vector3 up)
        {
            var parts = body.Data.Parts;
            var t = rb.transform;
            if (!Hulls.TryGetValue(rb, out var hull) || hull.Parts != parts.Count)
            {
                if (Hulls.Count > 512)
                {
                    Hulls.Clear();
                }

                hull = new Hull { Parts = parts.Count };
                Hulls[rb] = hull;
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                int floating = 0;
                foreach (var part in parts)
                {
                    var ps = part.PartScript;
                    if (ps != null && ps.Data.BuoyancyScale > 0)
                    {
                        Vector3 p = t.InverseTransformPoint(ps.Transform.position);
                        min = Vector3.Min(min, p);
                        max = Vector3.Max(max, p);
                        floating++;
                    }
                }

                if (floating > 0)
                {
                    Vector3 upLocal = t.InverseTransformDirection(up);
                    int k = Mathf.Abs(upLocal.x) >= Mathf.Abs(upLocal.y) ? (Mathf.Abs(upLocal.x) >= Mathf.Abs(upLocal.z) ? 0 : 2) : (Mathf.Abs(upLocal.y) >= Mathf.Abs(upLocal.z) ? 1 : 2);
                    hull.Normal = k;
                    hull.Sign = upLocal[k] < 0 ? -1 : 1;
                    hull.A = (k + 1) % 3;
                    hull.B = (k + 2) % 3;
                    hull.HalfA = Mathf.Max(0.5f * (max[hull.A] - min[hull.A]), 1);
                    hull.HalfB = Mathf.Max(0.5f * (max[hull.B] - min[hull.B]), 1);
                }
            }

            if (hull.Normal < 0)
            {
                return;
            }

            Vector3 n = t.TransformDirection(Axis(hull.Normal)) * hull.Sign;
            Vector3 ha = t.TransformDirection(Axis(hull.A));
            ha -= up * Vector3.Dot(up, ha);
            if (ha.sqrMagnitude < 0.01f)
            {
                ha = t.TransformDirection(Axis(hull.B));
                ha -= up * Vector3.Dot(up, ha);
                if (ha.sqrMagnitude < 0.01f)
                {
                    return;
                }
            }

            ha.Normalize();
            Vector3 hb = Vector3.Cross(up, ha);
            float reach = boat.Span * 0.4f;   // the samples stay on the craft's own grid
            float ra = Mathf.Min(hull.HalfA, reach), rbHalf = Mathf.Min(hull.HalfB, reach);
            Vector3 c = rb.worldCenterOfMass;
            if (!Surface(c + ha * ra, boat, false, out float a1, out _, out _, out _) || !Surface(c - ha * ra, boat, false, out float a0, out _, out _, out _)
                || !Surface(c + hb * rbHalf, boat, false, out float b1, out _, out _, out _) || !Surface(c - hb * rbHalf, boat, false, out float b0, out _, out _, out _))
            {
                hull.HasLast = false;
                return;
            }

            Vector3 nw = (up - ha * ((a1 - a0) / (2 * ra)) - hb * ((b1 - b0) / (2 * rbHalf))).normalized;
            Vector3 err = Vector3.Cross(n, nw);
            if (Vector3.Dot(n, nw) < 0)
            {
                err = err.sqrMagnitude > 1e-6f ? err.normalized : ha;
            }

            var e = new Vector2(Vector3.Dot(err, ha), Vector3.Dot(err, hb));
            float dt = Mathf.Max(Time.fixedDeltaTime, 1e-3f);
            Vector2 rate = hull.HasLast ? (e - hull.LastError) / dt : Vector2.zero;
            hull.LastError = e;
            hull.HasLast = true;

            // About ha the hull tips across its width along hb, about hb along its length along ha.
            rb.AddTorque(ha * Spring(rb, ha, rbHalf, e.x, rate.x) + hb * Spring(rb, hb, ra, e.y, rate.y));
        }

        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        // Torque about world axis w: inertia x (w0^2 error + 2 zeta w0 rate), zeta 0.5; period 0.8 sqrt(2 x half span), at least 1.5 s.
        private static float Spring(Rigidbody rb, Vector3 w, float half, float error, float rate)
        {
            Vector3 local = Quaternion.Inverse(rb.rotation * rb.inertiaTensorRotation) * w;
            float inertia = Vector3.Dot(rb.inertiaTensor, Vector3.Scale(local, local));
            float w0 = 2 * Mathf.PI / Mathf.Max(1.5f, 0.8f * Mathf.Sqrt(2 * half));
            return inertia * (w0 * w0 * error + w0 * rate);
        }

        // Juno's anti-bobbing step set a floating body's vertical speed to zero; now to the water's, so it rides the swell.
        private static bool BobbingPrefix(object __instance)
        {
            if (!Active)
            {
                return true;
            }

            try
            {
                var water = __instance as IBodyWaterPhysics;
                var rb = water?.BodyScript?.RigidBody;
                var craft = water?.BodyScript?.CraftScript;
                if (rb == null || craft == null || !Boats.TryGetValue(craft, out var boat) || boat.Map == null)
                {
                    return true;
                }

                float amount = water.UnderWaterAmount;
                if (amount > 0 && amount < 1)
                {
                    Vector3 up = -craft.GravityNormal;
                    float rise = Surface(rb.worldCenterOfMass, boat, false, out _, out _, out _, out float r) ? r : 0;
                    rb.AddForce(up * (rise - Vector3.Dot(up, rb.velocity)), ForceMode.VelocityChange);
                }

                return false;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>Leaving the flight: the grids and GPU objects go.</summary>
        public static void Clear()
        {
            Boats.Clear();
            _player = null;
            _requested = null;
            MeanVelocity.Clear();
            Hulls.Clear();
            Forced.Clear();
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
                _target = null;
            }

            if (_material != null)
            {
                UnityEngine.Object.Destroy(_material);
                _material = null;
            }
        }

        /// <summary>
        /// Editor bench (WaterBench): the per-frame work for `craft` floating craft with `parts` floating parts each, at sea
        /// points spaced 150 m apart, using the bench's near material. Returns ms for: the GPU pass and readback (waited for,
        /// so an upper bound of the async cost), reading the grids in, and one physics step's lookups (3 surface lookups
        /// per part: Juno's height, the push, the bobbing step), plus how often each craft gets a fresh grid.
        /// </summary>
        public static string BenchCost(Shader probe, Material near, Matrix4x4 anchor, int craft, int parts)
        {
            _benchAnchor = anchor;
            if (_material == null)
            {
                MakeGpu(probe);
            }

            var boats = new List<Boat>();
            for (int c = 0; c < craft; c++)
            {
                boats.Add(new Boat { Span = c == 0 ? 60 : 40 });
            }

            var watch = new Stopwatch();
            double gpu = 0, ingest = 0;
            int frames = 0;
            int perFrame = Mathf.Min(craft, Slots);
            int cursor = 0;
            for (int f = 0; f < 6; f++)
            {
                Batch.Clear();
                Batch.Add(new Pending { Boat = boats[0], Map = PlaceGrid(0, Vector3.zero, boats[0].Span, f * 0.02f, boats[0]) });
                for (int k = 0; k < perFrame - 1; k++)
                {
                    int c = 1 + (cursor + k) % (craft - 1);
                    var at = new Vector3(150 * c, 0, 0);
                    Batch.Add(new Pending { Boat = boats[c], Map = PlaceGrid(Batch.Count, at, boats[c].Span, f * 0.02f, boats[c]) });
                }

                cursor = craft > 1 ? (cursor + perFrame - 1) % (craft - 1) : 0;
                watch.Restart();
                Render(near, Batch.Count, new Vector4(1, 1, 0, 0));
                var req = AsyncGPUReadback.Request(_target, 0, 0, N, 0, N * Batch.Count, 0, 1, TextureFormat.RGBAFloat);
                req.WaitForCompletion();
                watch.Stop();
                if (f > 0)
                {
                    gpu += watch.Elapsed.TotalMilliseconds;
                }

                var data = req.GetData<Vector4>();
                watch.Restart();
                for (int s = 0; s < Batch.Count; s++)
                {
                    Ingest(Batch[s].Boat, Batch[s].Map, data, s * N * N);
                }

                watch.Stop();
                if (f > 0)
                {
                    ingest += watch.Elapsed.TotalMilliseconds;
                    frames++;
                }
            }

            // Lookups as Juno's physics makes them: every part of every craft, its height (Juno), push (full) and bobbing, within
            // its own craft's grid; a first round warms up the code, the second is timed.
            Boats.Clear();
            _player = boats[0];
            int lookups = 0, found = 0;
            for (int round = 0; round < 2; round++)
            {
                lookups = found = 0;
                watch.Restart();
                for (int c = 0; c < craft; c++)
                {
                    var center = new Vector3(150 * c, 0, 0);
                    for (int p = 0; p < parts; p++)
                    {
                        var at = center + new Vector3((p % 5 - 2) * 2.5f, 0, (p / 5 % 5 - 2) * 2.5f);
                        for (int r = 0; r < 3; r++, lookups++)
                        {
                            found += Surface(at, boats[c], r == 1, out _, out _, out _, out _) ? 1 : 0;
                        }
                    }
                }

                watch.Stop();
            }

            Batch.Clear();
            _player = null;
            _benchAnchor = null;
            double refresh = craft <= Slots ? 1 : (craft - 1) / (double)(Slots - 1);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} craft x {1} parts: GPU pass + readback {2:F3} ms (waited), reading in {3:F3} ms, physics lookups {4:F3} ms per step ({5}/{6} on a grid), others refreshed every {7:F1} frames",
                craft, parts, gpu / frames, ingest / frames, watch.Elapsed.TotalMilliseconds, found, lookups, refresh);
        }
    }
}
