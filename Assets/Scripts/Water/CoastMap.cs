namespace Weather
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// Coast swell (Drafts/coast-swell-plan.md): sea depth and swell refraction around the camera on a 640 x 640 grid over
    /// 60 x 60 km in the whitecap anchor frame (centre on a 10 km grid), built on a background thread and rebuilt beyond 15 km or a
    /// change of swell direction / length. Depth from Juno's terrain (GetHeight with per-thread cache data; measured 2.2 us
    /// per point, ~146 ms per map, checked identical to the main thread). Refraction: swell travel time T from the upwind map edges
    /// with the shallow-water slowness k/k0 (Eckart: 1/sqrt(tanh(k0 h))), solved by one downwave sweep (eikonal |grad T| = k/k0);
    /// crests stay continuous while they turn towards the shore and shorten. Fetch: open water upwind of each cell along
    /// the (snapped) wind, for the fetch-limited wind sea (short, low waves in the lee of land). Texture RGBA (float):
    /// depth m (negative = land), delay D = T - dir.x in m (0 offshore), dD/dx, dD/dy (stored, so the filtered gradient is
    /// continuous: a gradient from neighbouring texels jumped at cell borders, straight crest segments with corners).
    /// Fetch texture (half): R = wind fetch in km, G = swell fetch in km (open water upwave along the swell, for the swell
    /// shadow in the lee of land: minimal right behind it, building over distance; user). Beyond the map edge: + 1000 km.
    /// B, A = share of open sea upwave on either side (20 and 35 degrees off the swell): swell bending round an island's
    /// ends from that side; behind islands the two cross (user: waves bend towards each other and cross).
    /// A new map cross-fades from the previous one over 3 s. Also rebuilt when the wind turns into another of the 12
    /// pattern directions.
    /// </summary>
    public static class CoastMap
    {
        public const int Cells = 640;   // 94 m cells (156 m smoothed small islands' wrapped swell away)
        // 60 km, centre snapped to a 10 km grid fixed to the planet, rebuilt when the camera is > 15 km from it: the same area always gets the
        // same map, and the view keeps >= 15 km of surroundings. A 40 km map re-centred every 5 km changed bays near its
        // edge with each rebuild (swell enters at the map edge as if open sea lay beyond; user).
        public const float Size = 60000;
        private const float RebuildDistance = 15000;
        private const double ShelfSlope = 0.02;
        private const double MaxSlowness = 1.6;     // crests at most 1.6x closer together from refraction
        private const double MainlandWidth = 15000;   // land wider than this across the swell has no wrap-around fields (m)   // least seabed slope round land assumed for the bending
        private const float GridStep = 10000;
        private const float FadeSeconds = 3;

        private static readonly object Lock = new object();
        private static Texture2D _texture, _previous, _fetch, _previousFetch, _minus, _previousMinus;
        private static Vector2 _builtCenter, _previousCenter;
        private static float _builtAt = -100;
        private static IPlanetNode _planet;
        private static int _anchorVersion = -1;
        private static Vector2 _center;           // map centre, anchor-frame metres (built or being built)
        private static float _angle = float.NaN, _length, _windAngle, _wakeScale;
        private static volatile bool _working;
        private static Color[] _result, _resultFetch, _resultMinus;
        private static Color[] _fetchCpu;   // the current fetch map's pixels (R: wind fetch, km), for WindFetchAt

        // Staged upload: a finished map goes to the GPU one texture per frame (3 frames), then replaces the current one; all
        // three in one frame (~16 MB) made a hitch at every rebuild (independent review).
        private static Color[] _stagePixels, _stageFetchPixels, _stageMinusPixels;
        private static Texture2D _stageMap, _stageFetch, _stageMinus;
        private static Vector2 _stageCenter;
        private static int _stageStep = -1;
        private static Vector2 _resultCenter;
        private static int _generation, _resultGeneration;
        private static bool _forceRebuild, _saveNext;
        private static float _leeLength = 1;   // Lee length slider at the build (mainland swell shadow), read by Refract

        /// <summary>Test tool: status of the last "save coast map" request (Wave settings).</summary>
        public static string SaveStatus { get; private set; } = "";

        /// <summary>Test tool: rebuilds the map and saves its seabed depths and swell to a file, for the developer's
        /// previews of exactly this coast (no cost otherwise).</summary>
        public static void SaveNextMap()
        {
            _saveNext = true;
            _forceRebuild = true;
            SaveStatus = "Saving with the next map...";
        }

        /// <summary>The current map texture once built, else null.</summary>
        public static Texture2D Texture => _texture;

        /// <summary>The map being faded out (or null).</summary>
        public static Texture2D Previous => _previous;

        /// <summary>Fetch textures (km) of the current and previous maps.</summary>
        public static Texture2D Fetch => _fetch;

        /// <summary>Wind fetch at an anchor-frame point, m (open water upwind; open sea beyond the map: over 1000 km); NaN off the
        /// map, on land or without one.</summary>
        public static float WindFetchAt(Vector2 xy)
        {
            var px = _fetchCpu;
            if (px == null || _fetch == null)
            {
                return float.NaN;
            }

            var c = (xy - Origin) / Size * Cells;
            int x = (int)c.x, y = (int)c.y;
            if (c.x < 0 || c.y < 0 || x >= Cells || y >= Cells)
            {
                return float.NaN;
            }

            float km = px[y * Cells + x].r;
            return km > 0 ? km * 1000 : float.NaN;
        }

        public static Texture2D PreviousFetch => _previousFetch;

        /// <summary>Second swell field (delay-, gradient-) of the current and previous maps.</summary>
        public static Texture2D Minus => _minus;

        public static Texture2D PreviousMinus => _previousMinus;

        /// <summary>Lower-left corners of the current and previous maps, anchor-frame metres.</summary>
        public static Vector2 Origin => _builtCenter - new Vector2(Size / 2, Size / 2);

        public static Vector2 PreviousOrigin => _previousCenter - new Vector2(Size / 2, Size / 2);

        /// <summary>Weight of the current map against the previous one: 0 to 1 over 3 s after an upload.</summary>
        public static float Blend => Mathf.Clamp01((Time.time - _builtAt) / FadeSeconds);

        /// <summary>
        /// Called once per frame from the whitecap layer with its anchor frame (surface-frame vectors, sea radius), the
        /// camera's anchor-frame position and the swell (travel direction in the anchor frame, radians; deep-water length, m).
        /// </summary>
        public static void Update(IPlanetNode planet, int anchorVersion, Vector3d anchorUp, Vector3d east, Vector3d north, double seaRadius, Vector2 camera, float swellAngle, float swellLength, float windAngle, float wakeScale)
        {
            if (_stageStep >= 0)
            {
                StepUpload();
            }

            Color[] done = null, doneFetch = null, doneMinus = null;
            Vector2 doneCenter = default;
            lock (Lock)
            {
                if (_result != null && _stageStep < 0)
                {
                    done = _result;
                    doneFetch = _resultFetch;
                    doneMinus = _resultMinus;
                    doneCenter = _resultCenter;
                    _result = _resultFetch = _resultMinus = null;
                }
            }

            if (done != null && planet == _planet && anchorVersion == _anchorVersion && _resultGeneration == _generation)
            {
                _stagePixels = done;
                _stageFetchPixels = doneFetch;
                _stageMinusPixels = doneMinus;
                _stageCenter = doneCenter;
                _stageStep = 0;
                StepUpload();
            }
            else if (done != null)
            {
                Debug.Log(Mod.LogPrefix + "Coast map discarded (built for an older frame).");
            }

            var terrain = planet?.TerrainGenerator;
            if (terrain == null || !planet.PlanetData.HasWater || !planet.PlanetData.HasTerrainPhysics || _working)
            {
                return;
            }

            bool newFrame = planet != _planet || anchorVersion != _anchorVersion || _forceRebuild;
            bool swellChanged = float.IsNaN(_angle) || Mathf.Abs(Mathf.DeltaAngle(_angle * Mathf.Rad2Deg, swellAngle * Mathf.Rad2Deg)) > 1 || Mathf.Abs(swellLength / _length - 1) > 0.05f;
            bool windChanged = Mathf.Abs(Mathf.DeltaAngle(_windAngle * Mathf.Rad2Deg, windAngle * Mathf.Rad2Deg)) > 1 || wakeScale != _wakeScale
                || WeatherSettings.Instance.LeeLength.Value != _leeLength;
            bool moved = Mathf.Max(Mathf.Abs(camera.x - _center.x), Mathf.Abs(camera.y - _center.y)) > RebuildDistance;
            if (!newFrame && !swellChanged && !windChanged && !moved)
            {
                return;
            }

            if (planet != _planet || anchorVersion != _anchorVersion)
            {
                _texture = _previous = _fetch = _previousFetch = _minus = _previousMinus = null; // another planet / unshifted frame
                _fetchCpu = null;
            }

            _forceRebuild = false;
            int generation = _generation;

            _planet = planet;
            _anchorVersion = anchorVersion;
            // A swell or wind change rebuilds at the same centre: re-snapping it to the grid moved the map 10 km when the
            // craft sat near the middle between two grid points, and a bay near the map edge got a different swell (user).
            // The grid is fixed to the planet, not the anchor frame: a grid in anchor-frame metres lay elsewhere after every
            // frame shift, so the same bay was built with other map edges (user: "random new calculations"). After a shift the
            // kept centre is snapped to the same planet grid point.
            if (moved || _texture == null || planet != _planet)
            {
                _center = SnapToPlanetGrid(camera, anchorUp, east, north, seaRadius);
            }
            else if (newFrame)
            {
                _center = SnapToPlanetGrid(_center, anchorUp, east, north, seaRadius);
            }
            _angle = swellAngle;
            _length = swellLength;
            _windAngle = windAngle;
            _wakeScale = wakeScale;
            _leeLength = WeatherSettings.Instance.LeeLength.Value;
            _working = true;
            bool save = _saveNext;
            _saveNext = false;
            string savePath = save ? System.IO.Path.Combine(Application.persistentDataPath, "Vind coast depth.bin") : null;
            var cache = terrain.GetCacheData();
            double seaLevel = planet.PlanetData.SeaLevel;
            Vector2 center = _center;
            // A dedicated low-priority thread: on CPUs with few cores the build competed with Juno's main thread.
            new Thread(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var depth = new float[Cells * Cells];
                    float step = Size / Cells;
                    for (int y = 0; y < Cells; y++)
                    {
                        for (int x = 0; x < Cells; x++)
                        {
                            double px = center.x - Size / 2 + (x + 0.5) * step, py = center.y - Size / 2 + (y + 0.5) * step;
                            depth[y * Cells + x] = (float)(seaLevel - terrain.GetHeight(Direction(anchorUp, east, north, seaRadius, px, py), cache));
                        }
                    }

                    if (save)
                    {
                        // Little-endian: "VCD1", cells, size (m), swell angle (rad), swell length (m), wind angle (rad),
                        // wake scale, centre x / y (anchor m), then cells x cells depths (m, row by row, y up).
                        using (var w = new System.IO.BinaryWriter(System.IO.File.Create(savePath)))
                        {
                            w.Write(new[] { (byte)'V', (byte)'C', (byte)'D', (byte)'1' });
                            w.Write(Cells);
                            w.Write(Size);
                            w.Write(swellAngle);
                            w.Write(swellLength);
                            w.Write(windAngle);
                            w.Write(wakeScale);
                            w.Write(center.x);
                            w.Write(center.y);
                            foreach (float d in depth)
                            {
                                w.Write(d);
                            }
                        }

                        SaveStatus = "Saved (swell from " + Mathf.RoundToInt(Mathf.Repeat(swellAngle * Mathf.Rad2Deg + 180, 360)) + " deg in map axes)";
                        Debug.Log(Mod.LogPrefix + "Coast map saved for previews: " + savePath);
                    }

                    var pixels = Refract(depth, center, swellAngle, swellLength, windAngle, wakeScale, out var fetchPixels, out var minusPixels);
                    int land = 0, shallow = 0, walls = 0;
                    foreach (float d in depth)
                    {
                        land += d <= 0 ? 1 : 0;
                        shallow += d > 0 && d < 0.5 * swellLength ? 1 : 0;
                    }

                    // Where the two wrap fields differ (crossing swell) and how much the swell is dimmed where they join.
                    double crossing = 0, dimmed = 0;
                    for (int c = 0; c < pixels.Length; c++)
                    {
                        if (Math.Abs(pixels[c].g - minusPixels[c].r) > 0.25f * swellLength)
                        {
                            walls++;
                        }

                        dimmed += minusPixels[c].a;
                    }

                    crossing = 100.0 * walls / pixels.Length;
                    dimmed = 100.0 * dimmed / pixels.Length;

                    // One line per build (diagnostic: user saw a different coast look at start than after a rebuild).
                    Debug.Log(Mod.LogPrefix + $"Coast map built in {watch.ElapsedMilliseconds} ms: swell {swellLength:0} m from {swellAngle * Mathf.Rad2Deg:0} deg, wind {windAngle * Mathf.Rad2Deg:0} deg, land {100.0 * land / depth.Length:0.0} %, shallow water {100.0 * shallow / depth.Length:0.0} %, centre {center.x / 1000:0} / {center.y / 1000:0} km, crossing swell {crossing:0.0} %, swell height factor {dimmed:0.0} %, generation {generation}.");
                    lock (Lock)
                    {
                        _result = pixels;
                        _resultFetch = fetchPixels;
                        _resultMinus = minusPixels;
                        _resultCenter = center;
                        _resultGeneration = generation;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Coast map failed: " + e.Message);
                }
                finally
                {
                    cache.ReturnToPool();
                    _working = false;
                }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Vind coast map" }.Start();
        }


        /// <summary>
        /// The whitecap anchor moved to a new frame: keep the built maps, shifted by the old anchor's position in the new frame
        /// (the frames' small rotation ignored), and rebuild; the new map then fades in. Throwing them away made coast effects
        /// and the land mask vanish and pop back from high altitude (user).
        /// </summary>
        public static void Shift(Vector2 delta, int anchorVersion)
        {
            _builtCenter += delta;
            _center += delta;
            _anchorVersion = anchorVersion;
            _generation++;
            _forceRebuild = true;
            _previousCenter += delta;
            _stageCenter += delta;
        }

        /// <summary>Forgets the maps (leaving the flight scene).</summary>
        public static void Clear()
        {
            _texture = _previous = _fetch = _previousFetch = _minus = _previousMinus = null;
            _fetchCpu = null;
            _stageMap = _stageFetch = _stageMinus = null;
            _stagePixels = _stageFetchPixels = _stageMinusPixels = null;
            _stageStep = -1;
            _planet = null;
            _anchorVersion = -1;
            _angle = float.NaN;
        }

        /// <summary>
        /// Swell refraction and diffraction round islands as two wave fields (user: the textbook picture, swell bending round
        /// both sides of an island and the two families of crests crossing behind it). Each field is a travel time from the
        /// upwind map edges by free fast sweeping of |grad T| = s (slowness s = k/k0 from the depth; land blocks it), so
        /// fronts wrap round islands. Field "plus" may wrap round each island's +side only: a thin wall runs downwave from
        /// the island's -side edge; field "minus" the other way round. On open water both are identical (drawn at half
        /// strength each = one swell); behind islands they differ and cross. A single field met in V-shaped kinks.
        /// Returns the main texture (depth, delay+, gradient+), the second (delay-, gradient-) and the fetch texture.
        /// </summary>
        private static Color[] Refract(float[] depth, Vector2 center, float angle, float length, float windAngle, float wakeScale, out Color[] fetchPixels, out Color[] minusPixels)
        {
            int n = Cells;
            double h = Size / n, k0 = 2 * Math.PI / Math.Max(length, 1);
            double dx = Math.Cos(angle), dy = Math.Sin(angle);
            var slow = new double[n * n];
            var landDistance = LandDistance(depth, h);
            var landSize = NearestLandSize(depth, h);

            // The solver sees the shore one cell (~94 m) further inland: land cells next to water count as 1 m deep water, so
            // the rough last cell of the bending lies under the land instead of along the visible shore (user's idea).
            var solveDepth = (float[])depth.Clone();
            for (int y = 1; y < n - 1; y++)
            {
                for (int x = 1; x < n - 1; x++)
                {
                    int i = y * n + x;
                    // Not for tiny islands (under ~3 x 3 cells): they would vanish from the solver and act as a shallow lens
                    // instead of an obstacle the swell bends round (user).
                    if (depth[i] <= 0 && landSize[i] >= 3 * h && (depth[i - 1] > 0 || depth[i + 1] > 0 || depth[i - n] > 0 || depth[i + n] > 0))
                    {
                        solveDepth[i] = 1;
                    }
                }
            }

            // Rocks (land under max(600 m, 2 swell lengths) across) do not count as "land" for how far the bending reaches: around a
            // rock the bending (its own, and that of shallows near it) reaches only ~3x its size, at least half a swell length.
            // With the shore reach of several km a 100 m rock and the shoals round it bent the swell far up- and downwave (user).
            double rockLimit = Math.Max(600, 2 * length);
            var noRocks = new float[n * n];
            var rocksOnly = new float[n * n];
            for (int i = 0; i < n * n; i++)
            {
                bool rock = depth[i] <= 0 && landSize[i] < rockLimit;
                noRocks[i] = rock ? 100 : depth[i];
                rocksOnly[i] = rock ? -1 : 100;
            }

            var shoreDistance = LandDistance(noRocks, h);
            var rockDistance = LandDistance(rocksOnly, h);
            var rockSize = NearestLandSize(rocksOnly, h);

            // Rocks well under a wave length across (max(200 m, 0.75 swell lengths)) are left out of the bending altogether: the
            // swell wrapped round a single-cell rock and twisted into a swirl when its bending faded out nearby (user). Their
            // surf stays (the map keeps the real depth).
            double tinyLimit = Math.Max(200, 0.75 * length);
            var wallDepth = (float[])depth.Clone();
            for (int i = 0; i < n * n; i++)
            {
                if (depth[i] <= 0 && landSize[i] < tinyLimit)
                {
                    solveDepth[i] = 100;
                    wallDepth[i] = 100;
                }
            }

            for (int i = 0; i < slow.Length; i++)
            {
                // At least a gentle shelf (4 %) round all land for the bending: with Juno's steep islands the crests behind the
                // corners spread in circles and seemed to radiate from the island's sides instead of turning towards it (user).
                // Only within about half the nearest land's size: small islands have small shelves; a 25-wavelength assumed shelf
                // round every islet bent the swell into big fans of arcs over open water (user: sideways swell).
                double shelfLimit = Math.Max(300, 0.5 * landSize[i]);
                double sw = landSize[i] < tinyLimit ? 0 : 1 - Math.Min(1, Math.Max(0, (landDistance[i] - shelfLimit) / shelfLimit));   // tiny rocks: no shelf either
                double d = Math.Min(solveDepth[i], solveDepth[i] + (Math.Max(0.31, ShelfSlope * landDistance[i]) - solveDepth[i]) * sw * sw * (3 - 2 * sw));
                // Shallows bend the swell fully only within ~1-2 km of a shore (or near a rock); farther out at 10 % (user: a shoal
                // 3-5 km out bent the crests long before the coast, "realistic but not ideal"; then "10 % instead of none"). The
                // surf still breaks on them (the map keeps the real depth).
                double shoalFar = SmoothStep(1000, 2000, shoreDistance[i]) * (1 - Math.Exp(-rockDistance[i] / (3 * Math.Max(rockSize[i], 0.5 * length))));
                double dShelf = d;
                if (depth[i] > 0)
                {
                    double shelfOnly = sw > 0 ? Math.Max(0.31, ShelfSlope * landDistance[i]) + (1 - sw * sw * (3 - 2 * sw)) * 1000 : 1000;
                    dShelf = Math.Max(d, Math.Min(shelfOnly, 1000));
                }
                // Felt from about half a wave length deep (k0 h, the textbook start). A quarter (2 k0 h) took the bending on the
                // swell side of steep islands away (user: "like it was before was pretty much fine").
                // Capped at 1.6: in the assumed shelf water near a headland crests packed up to 2.8x closer into tight fans
                // (user: "a bit much"; review). Real tight packing is a surf-zone feature only.
                // Within ~1.5 km of the shore the cap rises gradually to 2.2, so crests turn towards the coast (Snell: at most ~27 degrees
                // off the shore normal), however little height they have left (user). 3.2 over 600 m (a few 94 m cells) was too
                // abrupt for the solver and turned crests the wrong way, perpendicular to the shore (user).
                double nearShore = Math.Min(1, Math.Max(0, landDistance[i] / 1500));
                double cap = 2.2 + (MaxSlowness - 2.2) * nearShore * nearShore * (3 - 2 * nearShore);
                double sReal = d <= 0.3 ? double.PositiveInfinity : Math.Min(1 / Math.Sqrt(Math.Tanh(k0 * d)), cap);
                double sShelf = dShelf <= 0.3 ? double.PositiveInfinity : Math.Min(1 / Math.Sqrt(Math.Tanh(k0 * dShelf)), cap);
                slow[i] = double.IsInfinity(sReal) || double.IsInfinity(sShelf) ? sReal : sShelf + (sReal - sShelf) * (1 - 0.9 * shoalFar);
            }

            double Plane(int x, int y) => (center.x - Size / 2 + (x + 0.5) * h) * dx + (center.y - Size / 2 + (y + 0.5) * h) * dy;

            Walls(wallDepth, dx, dy, out var wallPlus, out var wallMinus);
            var plus = DelayField(solveDepth, slow, wallPlus, dx, dy, h, Plane);
            var minus = DelayField(solveDepth, slow, wallMinus, dx, dy, h, Plane);

            // Heal over deep water (the wake of a submerged shoal: its held-back crests straighten again within ~2.5 km),
            // and further behind land; within the lee the wrapped swell crosses (healing it right behind islands cut the
            // crossing off after ~2 km).
            // Bending only near real land: submerged shoals far from any coast bent the swell into strong S-shapes on open
            // sea (user: "no coast but a significant coast effect"). Kept as far as the assumed shelf reaches half a wave
            // length of depth, fading out smoothly over 1.5x that again: a fixed ~1.3 km cut the wider bending off in sharp
            // kinks back to straight crests (user: "choke points").
            double reach = Math.Max(1500, 0.25 * length / ShelfSlope);   // halved, faded over 1 reach (review; too wide)
            var swellField = LeeField(depth, -dx, -dy, h, true, true);
            var islandWidth = IslandWidth(depth, dx, dy, h);
            // The mainland's shadow seen past small islands: islets lying in it are taken out, so the water behind them keeps
            // the mainland's swell shadow instead of their own short lee (user: bands of swell streaming from islets in the
            // lee of the launch-site peninsula).
            var bigLand = (float[])depth.Clone();
            for (int i = 0; i < bigLand.Length; i++)
            {
                if (bigLand[i] <= 0 && landSize[i] < 5000)
                {
                    bigLand[i] = 100;
                }
            }

            var mainlandWidth = IslandWidth(bigLand, dx, dy, h);
            var mainlandFetch = LeeField(bigLand, -dx, -dy, h, true, true);
            var joinDim = new double[n * n];
            var joinWeight = new double[n * n];
            for (int i = 0; i < plus.Length; i++)
            {
                // In the lee the two fields cross, then join again into one set of crests about half an island width (across
                // the swell) downwave, and straighten out over the next widths; beyond, the swell runs on straight, weakened by the
                // shadow (shader). A fixed length let the crossing run on for many km behind small islands (user: "the lines
                // connect again 1 island distance downwind"); walls downwave of islands left zig-zag seams across open water.
                double width = Math.Min(Math.Max(islandWidth[i], 500), 8000);
                double j = Math.Min(1, Math.Max(0, (swellField[i] - 0.1 * width) / (0.6 * width)));
                double join = j * j * (3 - 2 * j);
                // Joined field: weighted towards the field with the smaller delay. At each edge of the lee one field runs on
                // smoothly from the open sea (small delay) while the other has its wall there (large jump); a plain mean showed
                // both walls as thin seams along the lee's edges.
                double wp = 1 / Math.Pow(0.25 * length + Math.Abs(plus[i]), 2), wm = 1 / Math.Pow(0.25 * length + Math.Abs(minus[i]), 2);
                double mean = (plus[i] * wp + minus[i] * wm) / (wp + wm);
                double nearLand = Math.Min(1, Math.Max(0, (landDistance[i] - 300) / 500));
                joinWeight[i] = nearLand * nearLand * (3 - 2 * nearLand) * (swellField[i] < 3 * width ? 1 : 0);
                plus[i] += (mean - plus[i]) * join;
                minus[i] += (mean - minus[i]) * join;
                // Where they join the crests can bunch into knots: the shader dims the swell there (stored with the map).
                joinDim[i] = 4 * join * (1 - join) * (swellField[i] < 3 * width ? 1 : 0);
                double lv = Math.Min(1, Math.Max(0, (swellField[i] - width) / (1.5 * width)));
                double lee = 1 - lv * lv * (3 - 2 * lv);
                double u = Math.Min(1, Math.Max(0, (shoreDistance[i] - reach) / reach));
                // Not on open water behind land (the lee rule decides there), but still close to any shore (bays: switched off
                // there it left seams across the bay).
                double v = Math.Min(1, Math.Max(0, (swellField[i] - width) / (1.5 * width)));
                double w = Math.Min(1, Math.Max(0, (shoreDistance[i] - 2500) / 2000));
                double open = Math.Max(v * v * (3 - 2 * v), 1 - w * w * (3 - 2 * w));
                double near = Math.Max((1 - u * u * (3 - 2 * u)) * open, Math.Exp(-rockDistance[i] / (3 * Math.Max(rockSize[i], 0.5 * length))));
                double keep = Math.Max(near, lee);
                plus[i] *= keep;
                minus[i] *= keep;
            }

            // Smooth both fields where they were joined (the walls left a straight break in the crests along each edge of the
            // lee, user): 12 passes of 3 x 3 over open water behind land, from ~0.5 km off the shore.
            var blurred = new double[n * n];
            for (int field = 0; field < 2; field++)
            {
                var f = field == 0 ? plus : minus;
                Array.Copy(f, blurred, n * n);
                for (int pass = 0; pass < 12; pass++)
                {
                    for (int y = 1; y < n - 1; y++)
                    {
                        for (int x = 1; x < n - 1; x++)
                        {
                            int i = y * n + x;
                            blurred[i] = f[i];
                            if (depth[i] <= 0 || joinWeight[i] <= 0)
                            {
                                continue;
                            }

                            double total = 0;
                            int count = 0;
                            for (int oy = -1; oy <= 1; oy++)
                            {
                                for (int ox = -1; ox <= 1; ox++)
                                {
                                    int q = i + oy * n + ox;
                                    if (depth[q] > 0)
                                    {
                                        total += f[q];
                                        count++;
                                    }
                                }
                            }

                            blurred[i] = f[i] + (total / count - f[i]) * joinWeight[i];
                        }
                    }

                    Array.Copy(blurred, f, n * n);
                }
            }

            // Lee edges: where a field still has a sharp bend (its wall, a thin seam of kinked crests, user), dim the swell too:
            // curvature of either field above ~1/1500 m, within ~3 island widths behind land and over 2 km from any shore (not in
            // bays: it dimmed their middle), spread over a few cells.
            var seam = new double[n * n];
            for (int y = 1; y < n - 1; y++)
            {
                for (int x = 1; x < n - 1; x++)
                {
                    int i = y * n + x;
                    if (depth[i] <= 0 || landDistance[i] < 2000 || swellField[i] > 3 * Math.Min(Math.Max(islandWidth[i], 500), 8000))
                    {
                        continue;
                    }

                    double lp = Math.Abs(plus[i - 1] + plus[i + 1] + plus[i - n] + plus[i + n] - 4 * plus[i]) / (h * h);
                    double lm = Math.Abs(minus[i - 1] + minus[i + 1] + minus[i - n] + minus[i + n] - 4 * minus[i]) / (h * h);
                    double c = Math.Min(1, Math.Max(0, (Math.Max(lp, lm) - 1.0 / 1500) / (1.0 / 500 - 1.0 / 1500)));
                    seam[i] = c * c * (3 - 2 * c);
                }
            }

            var spread = new double[n * n];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 1; y < n - 1; y++)
                {
                    for (int x = 1; x < n - 1; x++)
                    {
                        int i = y * n + x;
                        double m = seam[i];
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                m = Math.Max(m, 0.8 * seam[i + oy * n + ox]);
                            }
                        }

                        spread[i] = m;
                    }
                }

                var swapSeam = seam;
                seam = spread;
                spread = swapSeam;
            }

            for (int i = 0; i < joinDim.Length; i++)
            {
                // Islands only: behind mainland (very wide land) the "join" zone covered whole bays and dimmed their swell away
                // once a map was built (user: waves in a bay at start, gone after the map was rebuilt).
                double wide = Math.Min(1, Math.Max(0, (islandWidth[i] - 4000) / 3000));
                joinDim[i] = Math.Max(joinDim[i], seam[i]) * (1 - wide * wide * (3 - 2 * wide));
            }

            // Fetch: march upwind (against the wind's travel direction) until land or the map edge; the same upwave along
            // the swell for the swell shadow.
            double wx = -Math.Cos(windAngle), wy = -Math.Sin(windAngle);
            var fetchField = LeeField(depth, wx, wy, h, false, false);
            var wakeField = WakeField(depth, wx, wy, h, wakeScale);
            var bayShelter = BayShelter(depth, plus, dx, dy, h, swellField, islandWidth);
            var spreadFactor = Spreading(depth, plus, minus, dx, dy, h, Plane, bayShelter, swellField);
            var pixels = new Color[n * n];
            minusPixels = new Color[n * n];
            // Mainland shadow, blurred (~0.8 km, 3 box passes of 17 cells): its edges, and the switch between the shelter
            // past islets and the bent-ray shelter, cut the crests off in hard lines (user: "more swell smoothing").
            var mainShadow = new double[n * n];
            for (int i = 0; i < mainShadow.Length; i++)
            {
                double near = depth[i] > 0 ? bayShelter[i] : 0;
                mainShadow[i] = MainlandShadow(islandWidth[i] > MainlandWidth ? near : mainlandFetch[i], mainlandWidth[i], length);
            }

            BoxBlur(mainShadow, n, 8, 3);

            // Swell shelter for the shader's shadow, capped a bit beyond where the shadow ends and smoothed (~300 m, 2 box passes of 5 cells): the open sea
            // counted as ~1000 km, so the GPU's blend between a sheltered cell and an open one stayed "open" until the last few
            // metres and cut the crests off in a hard edge (user: "like 10 meters").
            var shelter = new double[n * n];
            double shelterCap = 1.2 * 60 * Math.Max(length, 150) * Math.Max(_leeLength, 0.05);   // shader: full swell from 60 L x Lee length
            for (int i = 0; i < shelter.Length; i++)
            {
                shelter[i] = depth[i] > 0 ? Math.Min(bayShelter[i], shelterCap) : 0;
            }

            BoxBlur(shelter, n, 2, 2);

            // Bends anywhere over open water: the swell is dimmed where either field bends sharply (curvature 1/3000 to 1/800
            // per m), smoothed ~300 m; not in the last 0.3-0.8 km to a shore, where crests really turn. Bends still read as
            // higher waves after the crest-packing fix (user: "still too contrasty"; preview Drafts/BendDim.png).
            var bendDim = new double[n * n];
            for (int y = 1; y < n - 1; y++)
            {
                for (int x = 1; x < n - 1; x++)
                {
                    int i = y * n + x;
                    if (depth[i] <= 0)
                    {
                        bendDim[i] = 1;
                        continue;
                    }

                    double lp = Math.Abs(plus[i - 1] + plus[i + 1] + plus[i - n] + plus[i + n] - 4 * plus[i]) / (h * h);
                    double lm = Math.Abs(minus[i - 1] + minus[i + 1] + minus[i - n] + minus[i + n] - 4 * minus[i]) / (h * h);
                    double shoreKeep = SmoothStep(300, 800, landDistance[i]);
                    bendDim[i] = 1 - 0.65 * SmoothStep(1.0 / 3000, 1.0 / 800, Math.Max(lp, lm)) * shoreKeep;
                }
            }

            for (int i = 0; i < n; i++)
            {
                bendDim[i] = bendDim[(n - 1) * n + i] = bendDim[i * n] = bendDim[i * n + n - 1] = 1;
            }

            BoxBlur(bendDim, n, 2, 2);

            fetchPixels = new Color[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    var gp = Gradient(plus, x, y, h);
                    var gm = Gradient(minus, x, y, h);
                    double fetch = depth[i] > 0 ? fetchField[i] : 0;
                    double swellFetch = depth[i] > 0 ? shelter[i] : 0;
                    // Land stored as at most -1 m: the shader blends neighbouring cells, and a cliff cell's -100 m made the
                    // blend read "land" up to a cell (78 m) into the water, leaving a plain ring without waves along shores (user).
                    pixels[i] = new Color(Math.Max(depth[i], -1f), (float)plus[i], gp.x, gp.y);
                    // A: swell height factor: spreading of the bent rays (energy conservation) x dimming where the lee's fields join.
                    minusPixels[i] = new Color((float)minus[i], gm.x, gm.y, (float)(spreadFactor[i] * (1 - 0.75 * Math.Min(1, joinDim[i])) * mainShadow[i] * bendDim[i]));
                    fetchPixels[i] = new Color((float)(fetch / 1000), (float)(swellFetch / 1000), (float)wakeField[i], (float)(Math.Min(landDistance[i], 100000) / 1000));   // A: distance to land, km
                }
            }

            return pixels;
        }

        /// <summary>Central-difference gradient of a delay field, clamped to +-6.</summary>
        private static Vector2 Gradient(double[] delay, int x, int y, double h)
        {
            int n = Cells;
            int xl = Math.Max(x - 1, 0), xr = Math.Min(x + 1, n - 1), yd = Math.Max(y - 1, 0), yu = Math.Min(y + 1, n - 1);
            double gx = (delay[y * n + xr] - delay[y * n + xl]) / ((xr - xl) * h);
            double gy = (delay[yu * n + x] - delay[yd * n + x]) / ((yu - yd) * h);
            return new Vector2((float)Math.Max(-6, Math.Min(6, gx)), (float)Math.Max(-6, Math.Min(6, gy)));
        }

        /// <summary>
        /// Thin walls running downwave (up to 20 km) from each island's side edges, measured across the swell: wallPlus
        /// starts at the -side edge (so field plus only wraps round the +side), wallMinus at the +side edge. Islands of
        /// fewer than 3 cells get none.
        /// </summary>
        private static void Walls(float[] depth, double dx, double dy, out bool[] wallPlus, out bool[] wallMinus)
        {
            int n = Cells;
            wallPlus = new bool[n * n];
            wallMinus = new bool[n * n];
            var label = new int[n * n];
            var queue = new int[n * n];
            int next = 0;
            for (int start = 0; start < label.Length; start++)
            {
                if (depth[start] > 0 || label[start] != 0)
                {
                    continue;
                }

                // Flood-fill one island (4-connected), tracking its extreme cells across the swell (+side = left of travel).
                next++;
                int head = 0, tail = 0, count = 0, minCell = start, maxCell = start;
                bool touchesEdge = false;
                double minAcross = double.MaxValue, maxAcross = double.MinValue;
                queue[tail++] = start;
                label[start] = next;
                while (head < tail)
                {
                    int c = queue[head++];
                    count++;
                    int cx = c % n, cy = c / n;
                    touchesEdge |= cx == 0 || cy == 0 || cx == n - 1 || cy == n - 1;
                    double across = -cx * dy + cy * dx;
                    if (across < minAcross) { minAcross = across; minCell = c; }
                    if (across > maxAcross) { maxAcross = across; maxCell = c; }
                    foreach (int nb in new[] { cx > 0 ? c - 1 : -1, cx < n - 1 ? c + 1 : -1, cy > 0 ? c - n : -1, cy < n - 1 ? c + n : -1 })
                    {
                        if (nb >= 0 && label[nb] == 0 && depth[nb] <= 0)
                        {
                            label[nb] = next;
                            queue[tail++] = nb;
                        }
                    }
                }

                // No walls for land reaching past the map or wider than MainlandWidth across the swell (mainland, big islands):
                // its "ends" are just where the coast leaves the map, and whether it reached the map edge flipped with each
                // rebuild's map centre, so a bay got wrap-around swell crossing in it after some rebuilds and not others (user).
                if (count < 3 || touchesEdge || (maxAcross - minAcross + 1) * Size / Cells > MainlandWidth)
                {
                    continue;
                }

                // Walls only as long as the two fields stay apart (they join 0.1-0.7 widths downwave): 20 km walls behind
                // islets reached the next coast and closed it off, so the swell there spread out from the beach (user).
                double reach = Math.Max(1500, 3 * (maxAcross - minAcross + 1) * Size / Cells);
                Wall(wallPlus, minCell, dx, dy, depth, reach);
                Wall(wallMinus, maxCell, dx, dy, depth, reach);
            }
        }

        /// <summary>A 4-connected line of wall cells from a cell downwave for up to <paramref name="length"/> m, stopping at
        /// the map edge or where it reaches other land.</summary>
        private static void Wall(bool[] wall, int start, double dx, double dy, float[] depth, double length)
        {
            int n = Cells;
            double fx = start % n + 0.5, fy = start / n + 0.5;
            int lastX = start % n, lastY = start / n;
            bool seenWater = false;
            for (int stepCount = 0; stepCount < 2 * (int)(length / (Size / Cells)); stepCount++)
            {
                fx += dx * 0.5;
                fy += dy * 0.5;
                int x = (int)fx, y = (int)fy;
                if (x < 0 || y < 0 || x >= n || y >= n)
                {
                    return;
                }

                bool water = depth[y * n + x] > 0;
                if (!water && seenWater)
                {
                    return;
                }

                seenWater |= water;

                if (x != lastX && y != lastY)
                {
                    wall[lastY * n + x] = true; // fill the corner: no diagonal leak through the line
                }

                wall[y * n + x] = true;
                lastX = x;
                lastY = y;
            }
        }

        /// <summary>
        /// Delay D = T - plane of one field: free fast sweeping (4 orders, 3 passes) with land and the given walls as
        /// obstacles; unreached cells 0; smoothed (3 passes over water, removes first-order kinks). Healed by the caller.
        /// </summary>
        private static double[] DelayField(float[] depth, double[] slowBase, bool[] wall, double dx, double dy, double h, Func<int, int, double> plane)
        {
            int n = Cells;
            var slow = new double[n * n];
            var t = new double[n * n];
            for (int i = 0; i < slow.Length; i++)
            {
                slow[i] = wall[i] ? double.PositiveInfinity : slowBase[i];
                t[i] = double.PositiveInfinity;
            }

            for (int i = 0; i < n; i++)
            {
                if (dx > 0.05) Seed(t, slow, 0, i, plane(0, i));
                if (dx < -0.05) Seed(t, slow, n - 1, i, plane(n - 1, i));
                if (dy > 0.05) Seed(t, slow, i, 0, plane(i, 0));
                if (dy < -0.05) Seed(t, slow, i, n - 1, plane(i, n - 1));
            }

            for (int pass = 0; pass < 3; pass++)
            {
                for (int order = 0; order < 4; order++)
                {
                    bool fwdX = (order & 1) == 0, fwdY = (order & 2) == 0;
                    for (int jy = 0; jy < n; jy++)
                    {
                        int y = fwdY ? jy : n - 1 - jy;
                        for (int jx = 0; jx < n; jx++)
                        {
                            int x = fwdX ? jx : n - 1 - jx;
                            int i = y * n + x;
                            double s0 = slow[i];
                            if (double.IsInfinity(s0))
                            {
                                continue;
                            }

                            double a0 = Math.Min(x > 0 ? t[i - 1] : double.PositiveInfinity, x < n - 1 ? t[i + 1] : double.PositiveInfinity);
                            double b0 = Math.Min(y > 0 ? t[i - n] : double.PositiveInfinity, y < n - 1 ? t[i + n] : double.PositiveInfinity);
                            if (double.IsInfinity(a0) && double.IsInfinity(b0))
                            {
                                continue;
                            }

                            double sh = s0 * h, nt;
                            if (double.IsInfinity(a0) || double.IsInfinity(b0) || Math.Abs(a0 - b0) >= sh)
                            {
                                nt = Math.Min(a0, b0) + sh;
                            }
                            else
                            {
                                nt = (a0 + b0 + Math.Sqrt(2 * sh * sh - (a0 - b0) * (a0 - b0))) / 2;
                            }

                            if (nt < t[i])
                            {
                                t[i] = nt;
                            }
                        }
                    }
                }
            }

            var delay = new double[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    delay[i] = double.IsInfinity(t[i]) ? 0 : t[i] - plane(x, y);
                }
            }

            // Wall cells: the average of their water neighbours, so the smoothing below can bridge the wall.
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (!wall[i] || depth[i] <= 0)
                    {
                        continue;
                    }

                    double sum = 0;
                    int count = 0;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int qx = x + ox, qy = y + oy;
                            if (qx >= 0 && qy >= 0 && qx < n && qy < n && !wall[qy * n + qx] && depth[qy * n + qx] > 0)
                            {
                                sum += delay[qy * n + qx];
                                count++;
                            }
                        }
                    }

                    delay[i] = count > 0 ? sum / count : 0;
                }
            }

            // Within ~0.8 km of a wall: 24 more smoothing passes, so the wrapped crests spread out gradually at the edge of the
            // island's wake instead of ending at a hard straight seam where the field switches to the open-sea swell.
            var nearWall = new bool[n * n];
            for (int i = 0; i < n * n; i++)
            {
                if (!wall[i])
                {
                    continue;
                }

                int wx0 = i % n, wy0 = i / n;
                for (int oy = -10; oy <= 10; oy++)
                {
                    for (int ox = -10; ox <= 10; ox++)
                    {
                        int qx = wx0 + ox, qy = wy0 + oy;
                        if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                        {
                            nearWall[qy * n + qx] = true;
                        }
                    }
                }
            }

            var wallSmooth = (double[])delay.Clone();
            for (int pass = 0; pass < 24; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        int i = y * n + x;
                        if (!nearWall[i] || depth[i] <= 0)
                        {
                            wallSmooth[i] = delay[i];
                            continue;
                        }

                        double sum = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n && depth[qy * n + qx] > 0)
                                {
                                    sum += delay[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        wallSmooth[i] = count > 0 ? sum / count : delay[i];
                    }
                }

                var swapWall = delay;
                delay = wallSmooth;
                wallSmooth = swapWall;
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double sum = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int sx = x + ox, sy = y + oy;
                                if (sx >= 0 && sy >= 0 && sx < n && sy < n && depth[sy * n + sx] > 0)
                                {
                                    sum += delay[sy * n + sx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = count > 0 ? sum / count : delay[y * n + x];
                    }
                }

                var swap = delay;
                delay = smooth;
                smooth = swap;
            }

            return delay;
        }

        /// <summary>
        /// Open water upwind / upwave of every cell, m: geometric mean over 5 rays fanned over +-15 degrees, then smoothed in
        /// log space (2 passes of 3 x 3). One straight ray along a snapped direction cast straight-edged lee strips with
        /// staircase borders behind islands; the sudden change of wave contrast at their edges showed as hard rectangles in
        /// the sun glint (user). Now lee zones fade out sideways and widen with distance, like a real lee.
        /// </summary>
        private static double[] LeeField(float[] depth, double sx, double sy, double cell, bool harmonic, bool shortest)
        {
            int n = Cells;
            var field = new double[n * n];
            double baseAngle = Math.Atan2(sy, sx);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (depth[i] <= 0)
                    {
                        field[i] = Math.Log(cell);
                        continue;
                    }

                    double sum = 0, least = double.MaxValue, straight = 0;
                    for (int r = -2; r <= 2; r++)
                    {
                        double a = baseAngle + r * 0.13;
                        double open = OpenWater(depth, x, y, Math.Cos(a), Math.Sin(a), cell);
                        sum += harmonic ? 1 / open : Math.Log(open);
                        least = Math.Min(least, open);
                        if (r == 0)
                        {
                            straight = open;
                        }
                    }

                    // Swell: the straight ray, or 3x the shortest one if less (the real distance behind an island of any size;
                    // averages let the open rays outvote a small island, whose lee then vanished, user). The shortest ray alone
                    // found a headland from anywhere in a bay and darkened the whole bay, hiding the fan of crests through
                    // its mouth (user: "the bay doesn't give the nice shape anymore").
                    if (shortest)
                    {
                        field[i] = Math.Log(Math.Min(straight, 3 * least));
                        continue;
                    }

                    // Swell: harmonic mean, so one blocked ray (a small island) already gives a lee (user: small islands showed
                    // none; the geometric mean let four open rays outvote it). Wind fetch: geometric mean.
                    field[i] = harmonic ? Math.Log(5 / sum) : sum / 5;
                }
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += field[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = field;
                field = smooth;
                smooth = swap;
            }

            for (int i = 0; i < field.Length; i++)
            {
                field[i] = Math.Exp(field[i]);
            }

            return field;
        }

        /// <summary>
        /// Wind wake strength 0..1 behind land (user: every bump made a 150 km streak; real wakes scale with the island's
        /// height, ~2 km mountains give 100 km+, a few hundred metres ~10 km, low land almost none). Per upwind ray (5 over
        /// +-15 degrees): the land it meets, its height (highest within ~400 m inland) sets strength (full from 300 m) and
        /// length (40 x height, at least 1 km); averaged and smoothed (2 passes of 3 x 3).
        /// </summary>
        private static double[] WakeField(float[] depth, double sx, double sy, double cell, double windScale)
        {
            int n = Cells;
            var field = new double[n * n];
            double baseAngle = Math.Atan2(sy, sx);
            int inland = Math.Max(1, (int)(400 / cell));
            int maxSteps = (int)(20000 * windScale / cell);   // wakes beyond 20 km (x wind scale) are faint anyway; keeps the build time down
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    if (depth[i] <= 0)
                    {
                        continue;
                    }

                    double sum = 0;
                    for (int r = -2; r <= 2; r++)
                    {
                        double a = baseAngle + r * 0.13, dx = Math.Cos(a), dy = Math.Sin(a);
                        double fx = x + 0.5, fy = y + 0.5;
                        for (int k = 1; k < maxSteps; k++)
                        {
                            fx += dx;
                            fy += dy;
                            int qx = (int)fx, qy = (int)fy;
                            if (qx < 0 || qy < 0 || qx >= n || qy >= n)
                            {
                                break;
                            }

                            if (depth[qy * n + qx] <= 0)
                            {
                                double height = 0;
                                for (int j = 0; j <= inland; j++)
                                {
                                    int px = (int)(fx + dx * j), py = (int)(fy + dy * j);
                                    if (px >= 0 && py >= 0 && px < n && py < n)
                                    {
                                        height = Math.Max(height, -depth[py * n + px]);
                                    }
                                }

                                // Longer in stronger wind (user): windScale 1 at 8 m/s, 0.5 .. 2.5.
                                double length = Math.Max(1000, 50 * height) * windScale, dist = k * cell;
                                double strength = Math.Min(1, height / 150);   // full from 150 m (300 m left low islands' lees full of whitecaps, user)
                                sum += strength * Math.Max(0, 1 - dist / length) * Math.Max(0, 1 - dist / length);
                                break;
                            }
                        }
                    }

                    field[i] = sum / 5;
                }
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += field[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = field;
                field = smooth;
                smooth = swap;
            }

            return field;
        }

        /// <summary>Open water from cell (x, y) in direction (sx, sy) (cells per step) until land, m; + 1000 km past the map edge.</summary>
        /// <summary>Distance to the nearest land cell, m (two-pass chamfer, 8 neighbours; within ~4 % of the true distance).</summary>
        /// <summary>
        /// Size (m, square root of the area) of the land each cell is nearest to (land cells: their own landmass), by two
        /// chamfer passes that carry the landmass label with the distance. Land touching the map edge counts as 1000 km.
        /// </summary>
        private static double[] NearestLandSize(float[] depth, double cell)
        {
            int n = Cells;
            var label = new int[n * n];
            var sizes = new List<double> { 0 };
            var stack = new Stack<int>();
            for (int start = 0; start < n * n; start++)
            {
                if (depth[start] > 0 || label[start] != 0)
                {
                    continue;
                }

                int id = sizes.Count, count = 0;
                bool edge = false;
                label[start] = id;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), cx = c % n, cy = c / n;
                    count++;
                    edge |= cx == 0 || cy == 0 || cx == n - 1 || cy == n - 1;
                    for (int k = 0; k < 4; k++)
                    {
                        int qx = cx + (k == 0 ? 1 : k == 1 ? -1 : 0), qy = cy + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (qx >= 0 && qy >= 0 && qx < n && qy < n && depth[qy * n + qx] <= 0 && label[qy * n + qx] == 0)
                        {
                            label[qy * n + qx] = id;
                            stack.Push(qy * n + qx);
                        }
                    }
                }

                sizes.Add(edge ? 1e6 : Math.Sqrt(count) * cell);
            }

            var d = new double[n * n];
            for (int i = 0; i < d.Length; i++)
            {
                d[i] = label[i] != 0 ? 0 : 1e12;
            }

            void Relax(int x, int y, int ox, int oy, double step)
            {
                int qx = x + ox, qy = y + oy;
                if (qx >= 0 && qy >= 0 && qx < n && qy < n && d[qy * n + qx] + step < d[y * n + x])
                {
                    d[y * n + x] = d[qy * n + qx] + step;
                    label[y * n + x] = label[qy * n + qx];
                }
            }

            double diagonal = cell * Math.Sqrt(2);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    Relax(x, y, -1, 0, cell);
                    Relax(x, y, 0, -1, cell);
                    Relax(x, y, -1, -1, diagonal);
                    Relax(x, y, 1, -1, diagonal);
                }
            }

            for (int y = n - 1; y >= 0; y--)
            {
                for (int x = n - 1; x >= 0; x--)
                {
                    Relax(x, y, 1, 0, cell);
                    Relax(x, y, 0, 1, cell);
                    Relax(x, y, 1, 1, diagonal);
                    Relax(x, y, -1, 1, diagonal);
                }
            }

            var size = new double[n * n];
            for (int i = 0; i < size.Length; i++)
            {
                size[i] = label[i] > 0 ? sizes[label[i]] : 1e6;
            }

            return size;
        }

        private static double[] LandDistance(float[] depth, double cell)
        {
            int n = Cells;
            var d = new double[n * n];
            double straight = cell, diagonal = cell * Math.Sqrt(2);
            for (int i = 0; i < d.Length; i++)
            {
                d[i] = depth[i] <= 0 ? 0 : 1e9;
            }

            void Relax(int x, int y, int ox, int oy, double step)
            {
                int qx = x + ox, qy = y + oy;
                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                {
                    d[y * n + x] = Math.Min(d[y * n + x], d[qy * n + qx] + step);
                }
            }

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    Relax(x, y, -1, 0, straight);
                    Relax(x, y, 0, -1, straight);
                    Relax(x, y, -1, -1, diagonal);
                    Relax(x, y, 1, -1, diagonal);
                }
            }

            for (int y = n - 1; y >= 0; y--)
            {
                for (int x = n - 1; x >= 0; x--)
                {
                    Relax(x, y, 1, 0, straight);
                    Relax(x, y, 0, 1, straight);
                    Relax(x, y, 1, 1, diagonal);
                    Relax(x, y, -1, 1, diagonal);
                }
            }

            return d;
        }

        /// <summary>
        /// Width across the swell (m) of the land each water cell lies behind (first land up-wave within 20 km; 0 if none;
        /// land touching the map edge counts as very wide), spread ~2 km sideways and smoothed (6 passes of 3 x 3).
        /// </summary>
        private static double[] IslandWidth(float[] depth, double dx, double dy, double cell)
        {
            int n = Cells;
            var label = new int[n * n];
            var widths = new List<double> { 0 };
            var stack = new Stack<int>();
            for (int start = 0; start < n * n; start++)
            {
                if (depth[start] > 0 || label[start] != 0)
                {
                    continue;
                }

                int id = widths.Count;
                double lo = double.MaxValue, hi = double.MinValue;
                bool edge = false;
                label[start] = id;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), cx = c % n, cy = c / n;
                    double across = -cx * dy + cy * dx;
                    lo = Math.Min(lo, across);
                    hi = Math.Max(hi, across);
                    edge |= cx == 0 || cy == 0 || cx == n - 1 || cy == n - 1;
                    for (int k = 0; k < 4; k++)
                    {
                        int qx = cx + (k == 0 ? 1 : k == 1 ? -1 : 0), qy = cy + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (qx >= 0 && qy >= 0 && qx < n && qy < n && depth[qy * n + qx] <= 0 && label[qy * n + qx] == 0)
                        {
                            label[qy * n + qx] = id;
                            stack.Push(qy * n + qx);
                        }
                    }
                }

                widths.Add(edge || (hi - lo + 1) * cell > MainlandWidth ? 1e9 : (hi - lo + 1) * cell);
            }

            var field = new double[n * n];
            int maxSteps = (int)(20000 / cell);
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    if (depth[y * n + x] <= 0)
                    {
                        continue;
                    }

                    double fx = x + 0.5, fy = y + 0.5;
                    for (int k = 0; k < maxSteps; k++)
                    {
                        fx -= dx;
                        fy -= dy;
                        if (fx < 0 || fy < 0 || fx >= n || fy >= n)
                        {
                            break;
                        }

                        int q = (int)fy * n + (int)fx;
                        if (depth[q] <= 0)
                        {
                            field[y * n + x] = widths[label[q]];
                            break;
                        }
                    }
                }
            }

            // Spread each lee's width ~2 km sideways into open water (cells behind no land), so the joining does not jump at
            // the lee's edges (it left thin seams along them).
            var grown = new double[n * n];
            for (int pass = 0; pass < 20; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double value = field[y * n + x];
                        if (value <= 0 && depth[y * n + x] > 0)
                        {
                            for (int oy = -1; oy <= 1; oy++)
                            {
                                for (int ox = -1; ox <= 1; ox++)
                                {
                                    int qx = x + ox, qy = y + oy;
                                    if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                    {
                                        value = Math.Max(value, field[qy * n + qx]);
                                    }
                                }
                            }
                        }

                        grown[y * n + x] = value;
                    }
                }

                var swapGrown = field;
                field = grown;
                grown = swapGrown;
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 6; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += Math.Min(field[qy * n + qx], 20000);
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = field;
                field = smooth;
                smooth = swap;
            }

            return field;
        }

        /// <summary>
        /// Swell height factor from ray spreading (energy conservation along the bent rays; review): where refraction fans the
        /// wave fronts out (grazing swell along a coast, round a headland, into a bay) the same energy covers a longer crest and
        /// the swell gets lower; where they converge (headland tips) a little higher. ln A changes by -1/2 x divergence of the
        /// local wave direction per metre along the ray, integrated in order of travel time. Clamped 0.2-1.4, smoothed. Bays
        /// (shelter measured along the bent waves much longer than along the straight swell) keep at least 0.6, so the swell
        /// still bends in towards the shore there (user: "the bay effect should remain").
        /// </summary>
        private static double[] Spreading(float[] depth, double[] plus, double[] minus, double dx, double dy, double cell,
            Func<int, int, double> plane, double[] bayShelter, double[] straightShelter)
        {
            int n = Cells;
            var result = new double[n * n];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = 1;
            }

            var lnA = new double[n * n];
            var nx = new double[n * n];
            var ny = new double[n * n];
            var order = new int[n * n];
            var key = new double[n * n];
            for (int field = 0; field < 2; field++)
            {
                var delay = field == 0 ? plus : minus;
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        int i = y * n + x;
                        var g = Gradient(delay, x, y, cell);
                        double kx = dx + g.x, ky = dy + g.y, kl = Math.Sqrt(kx * kx + ky * ky);
                        nx[i] = kl > 1e-6 ? kx / kl : dx;
                        ny[i] = kl > 1e-6 ? ky / kl : dy;
                        lnA[i] = 0;
                        order[i] = i;
                        key[i] = plane(x, y) + delay[i];
                    }
                }

                Array.Sort(key, order);
                foreach (int i in order)
                {
                    if (depth[i] <= 0)
                    {
                        continue;
                    }

                    int x = i % n, y = i / n;
                    if (x < 1 || y < 1 || x >= n - 1 || y >= n - 1)
                    {
                        continue;
                    }

                    // Divergence of the unit direction, per metre; neighbours on land count as straight on.
                    double div = (nx[i + 1] - nx[i - 1] + ny[i + n] - ny[i - n]) / (2 * cell);
                    double ux = x - nx[i], uy = y - ny[i];
                    int x0 = Math.Max(0, Math.Min(n - 2, (int)Math.Floor(ux))), y0 = Math.Max(0, Math.Min(n - 2, (int)Math.Floor(uy)));
                    double fx = Math.Max(0, Math.Min(1, ux - x0)), fy = Math.Max(0, Math.Min(1, uy - y0));
                    double up = (lnA[y0 * n + x0] * (1 - fx) + lnA[y0 * n + x0 + 1] * fx) * (1 - fy)
                              + (lnA[(y0 + 1) * n + x0] * (1 - fx) + lnA[(y0 + 1) * n + x0 + 1] * fx) * fy;
                    lnA[i] = Math.Max(Math.Log(0.35), Math.Min(Math.Log(1.3), up - 0.25 * div * cell));   // half strength, floor 0.35: inlets went flat (user)
                }

                for (int i = 0; i < result.Length; i++)
                {
                    result[i] = field == 0 ? Math.Exp(lnA[i]) : 0.5 * (result[i] + Math.Exp(lnA[i]));
                }
            }

            // Bays keep at least 0.6; then smoothed (3 passes of 3 x 3).
            for (int i = 0; i < result.Length; i++)
            {
                double b = Math.Min(1, Math.Max(0, (bayShelter[i] / Math.Max(straightShelter[i], cell) - 1.5) / 2));
                result[i] = Math.Max(result[i], 0.6 * b);
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += result[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = result;
                result = smooth;
                smooth = swap;
            }

            return result;
        }

        /// <summary>
        /// Swell shelter (open water upwave, m) for the shader's shadow. Behind mainland it is measured along the locally bent wave
        /// direction (from the refraction field) instead of the open-sea one: bays the swell bends into counted as sheltered from
        /// the straight direction and showed almost no waves (user: "consider the two bays as bays, waves turn towards the coast").
        /// Behind islands the straight field stays (their lee and crossing were tuned on it). Straight ray or 3x the shortest of
        /// 3 rays over +-8 degrees, whichever is less; smoothed in log space.
        /// </summary>
        private static double[] BayShelter(float[] depth, double[] delay, double dx, double dy, double cell, double[] straightField, double[] islandWidth)
        {
            int n = Cells;
            var field = new double[n * n];
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    int i = y * n + x;
                    double mainland = Math.Min(1, Math.Max(0, (islandWidth[i] - 12000) / 6000));
                    if (depth[i] <= 0 || mainland <= 0)
                    {
                        field[i] = Math.Log(Math.Max(straightField[i], cell));
                        continue;
                    }

                    var g = Gradient(delay, x, y, cell);
                    double kx = dx + g.x, ky = dy + g.y, kl = Math.Sqrt(kx * kx + ky * ky);
                    if (kl < 1e-6)
                    {
                        field[i] = Math.Log(Math.Max(straightField[i], cell));
                        continue;
                    }

                    double a0 = Math.Atan2(-ky, -kx), least = double.MaxValue, straight = 0;
                    for (int r = -1; r <= 1; r++)
                    {
                        double a = a0 + r * 0.14;
                        double open = OpenWater(depth, x, y, Math.Cos(a), Math.Sin(a), cell, (int)(20000 / cell));
                        least = Math.Min(least, open);
                        if (r == 0)
                        {
                            straight = open;
                        }
                    }

                    double local = Math.Min(straight, 3 * least);
                    double v = Math.Exp(mainland * Math.Log(Math.Max(local, cell)) + (1 - mainland) * Math.Log(Math.Max(straightField[i], cell)));
                    field[i] = Math.Log(Math.Max(Math.Max(v, straightField[i]), cell));
                }
            }

            var smooth = new double[n * n];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        double total = 0;
                        int count = 0;
                        for (int oy = -1; oy <= 1; oy++)
                        {
                            for (int ox = -1; ox <= 1; ox++)
                            {
                                int qx = x + ox, qy = y + oy;
                                if (qx >= 0 && qy >= 0 && qx < n && qy < n)
                                {
                                    total += field[qy * n + qx];
                                    count++;
                                }
                            }
                        }

                        smooth[y * n + x] = total / count;
                    }
                }

                var swap = field;
                field = smooth;
                smooth = swap;
            }

            for (int i = 0; i < field.Length; i++)
            {
                field[i] = Math.Exp(field[i]);
            }

            return field;
        }

        private static double OpenWater(float[] depth, int x, int y, double sx, double sy, double cell, int maxSteps = int.MaxValue)
        {
            int n = Cells;
            double fx = x + 0.5, fy = y + 0.5;
            for (int stepCount = 1; ; stepCount++)
            {
                if (stepCount > maxSteps)
                {
                    return stepCount * cell; // open as far as asked
                }

                fx += sx;
                fy += sy;
                if (fx < 0 || fy < 0 || fx >= n || fy >= n)
                {
                    return stepCount * cell + 1e6; // open sea beyond the map
                }

                if (depth[(int)fy * n + (int)fx] <= 0)
                {
                    return stepCount * cell;
                }
            }
        }

        private static void Seed(double[] t, double[] slow, int x, int y, double value)
        {
            int i = y * Cells + x;
            if (!double.IsInfinity(slow[i]) && value < t[i])
            {
                t[i] = value;
            }
        }

        /// <summary>
        /// Surface-frame direction of the sea point whose anchor-frame position is (x, y): the shader's anchor coordinates
        /// are an orthographic projection onto the tangent plane, so up = sqrt(R^2 - x^2 - y^2).
        /// </summary>
        /// <summary>
        /// Extra swell dimming behind mainland, as a factor on the shader's own shadow (0.35 at the shore, full after 30 wave
        /// lengths x Lee length, made for islands the swell wraps round). Behind land over ~15 km across no swell wraps in: it
        /// starts near 0 and grows back over 30 km x Lee length (user: offshore wind, "why does the swell start immediately?").
        /// </summary>
        private static double MainlandShadow(double swellFetch, double width, double length)
        {
            double t = Math.Min(1, Math.Max(0, (width - 8000) / 7000));
            if (t <= 0)
            {
                return 1;
            }

            double lee = Math.Max(_leeLength, 0.05);
            double island = 0.35 + 0.65 * SmoothStep(150, 60 * Math.Max(length, 150) * lee, swellFetch);   // the shader's island shadow (WhitecapsCommon)
            double mainland = 0.03 + 0.97 * SmoothStep(150, 30000 * lee, swellFetch);
            return 1 + (Math.Min(1, mainland / island) - 1) * t * t * (3 - 2 * t);
        }

        /// <summary>Separable box blur (radius in cells, passes) of an n x n field, in place; edges clamped.</summary>
        private static void BoxBlur(double[] f, int n, int radius, int passes)
        {
            var tmp = new double[f.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int axis = 0; axis < 2; axis++)
                {
                    for (int line = 0; line < n; line++)
                    {
                        double sum = 0;
                        int stride = axis == 0 ? 1 : n, start = axis == 0 ? line * n : line;
                        for (int k = -radius; k <= radius; k++)
                        {
                            sum += f[start + Math.Min(n - 1, Math.Max(0, k)) * stride];
                        }

                        for (int k = 0; k < n; k++)
                        {
                            tmp[start + k * stride] = sum / (2 * radius + 1);
                            sum += f[start + Math.Min(n - 1, k + radius + 1) * stride] - f[start + Math.Max(0, k - radius) * stride];
                        }
                    }

                    Array.Copy(tmp, f, f.Length);
                }
            }
        }

        private static double SmoothStep(double a, double b, double x)
        {
            double t = Math.Min(1, Math.Max(0, (x - a) / Math.Max(b - a, 1e-6)));
            return t * t * (3 - 2 * t);
        }

        /// <summary>Nearest point of a 10 km latitude / longitude grid fixed to the planet, in anchor-frame metres.</summary>
        private static Vector2 SnapToPlanetGrid(Vector2 point, Vector3d up, Vector3d east, Vector3d north, double radius)
        {
            var d = Direction(up, east, north, radius, point.x, point.y);
            double step = GridStep / radius;
            double lat = Math.Asin(Math.Max(-1, Math.Min(1, d.y))), lon = Math.Atan2(d.z, d.x);
            lat = Math.Round(lat / step) * step;
            double lonStep = step / Math.Max(Math.Cos(lat), 0.05);
            lon = Math.Round(lon / lonStep) * lonStep;
            var snapped = new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Sin(lat), Math.Cos(lat) * Math.Sin(lon));
            return new Vector2((float)(Vector3d.Dot(snapped, east) * radius), (float)(Vector3d.Dot(snapped, north) * radius));
        }

        private static Vector3d Direction(Vector3d up, Vector3d east, Vector3d north, double radius, double x, double y)
        {
            double hgt = Math.Sqrt(Math.Max(radius * radius - x * x - y * y, 0));
            return (east * x + north * y + up * hgt).normalized;
        }

        /// <summary>
        /// One step of the staged upload. The textures of the map before the previous one (fully faded out by now) are reused;
        /// new 640 x 640 float textures every rebuild made memory clean-up hitches. Step 3 makes the new map current and the
        /// current one the previous, fading out over 3 s.
        /// </summary>
        private static int _swapLogs;

        private static void StepUpload()
        {
            bool reuse = Blend >= 1;   // the previous map is no longer drawn
            switch (_stageStep)
            {
                case 0:
                    _stageMinus = Fill(reuse ? _previousMinus : null, _stageMinusPixels, TextureFormat.RGBAFloat, "Vind Coast Swell 2");
                    _stageStep = 1;
                    return;
                case 1:
                    _stageFetch = Fill(reuse ? _previousFetch : null, _stageFetchPixels, TextureFormat.RGBAHalf, "Vind Coast Fetch");
                    _stageStep = 2;
                    return;
                default:
                    _stageMap = Fill(reuse ? _previous : null, _stagePixels, TextureFormat.RGBAFloat, "Vind Coast Map");
                    _previous = _texture;
                    _previousFetch = _fetch;
                    _previousMinus = _minus;
                    _previousCenter = _builtCenter;
                    _texture = _stageMap;
                    _fetch = _stageFetch;
                    _fetchCpu = _stageFetchPixels;
                    _minus = _stageMinus;
                    _builtCenter = _stageCenter;
                    _builtAt = Time.time;
                    if (_swapLogs < 40)
                    {
                        _swapLogs++;
                        Debug.Log(Mod.LogPrefix + "Coast map swapped in at frame " + Time.frameCount + ".");   // to match against glitch frames
                    }

                    _stageMap = _stageFetch = _stageMinus = null;
                    _stagePixels = _stageFetchPixels = _stageMinusPixels = null;
                    _stageStep = -1;
                    return;
            }
        }

        private static Texture2D Fill(Texture2D texture, Color[] pixels, TextureFormat format, string name)
        {
            if (texture == null || texture.format != format || texture.width != Cells)
            {
                texture = new Texture2D(Cells, Cells, format, false, true)
                {
                    name = name,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontUnloadUnusedAsset,
                };
            }

            texture.SetPixels(pixels);
            texture.Apply(false, false);
            return texture;
        }
    }
}
