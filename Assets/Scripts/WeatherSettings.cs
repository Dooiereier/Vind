namespace Weather
{
    using UnityEngine;

    /// <summary>
    /// Player choices, set in the Wind panel and its Advanced Settings window. Stored in Unity PlayerPrefs under
    /// "Weather." keys; Unity writes them to disk when the game closes.
    /// </summary>
    public class WeatherSettings
    {
        private const string KeyPrefix = "Weather.";

        private static WeatherSettings _instance;

        public static WeatherSettings Instance => _instance ?? (_instance = new WeatherSettings());

        /// <summary>Master switch for wind (Vind panel): off = calm for craft, IAS and the Volken link.</summary>
        public StoredInt WindEffects { get; } = new StoredInt("WindEffects", 1, 0, 1);

        /// <summary>Master switch for the sea (Vind panel): off = no sea layer, Juno's own water and ripples.</summary>
        public StoredInt SeaEffects { get; } = new StoredInt("SeaEffects", 1, 0, 1);

        public bool WindOn => WindEffects.Value == 1;

        public bool SeaOn => SeaEffects.Value == 1;

        /// <summary>Speed unit for the Wind panel and the speed box under the navball: see <see cref="SpeedUnits"/>.</summary>
        public StoredInt SpeedUnit { get; } = new StoredInt("SpeedUnit", 0, 0, 3);

        /// <summary>Slider limits, m/s: normal, and with <see cref="StrongWind"/> on.</summary>
        public const float SurfaceWindMax = 20, HighAltitudeWindMax = 80, StrongWindMax = 100;

        /// <summary>Average wind at the surface, m/s; sets the whole low-level layer (1.3–2.5× this at 1 km), its gusts and hill lift.</summary>
        public StoredFloat SurfaceWindSpeed { get; } = new StoredFloat("SurfaceWindSpeed", 3, 0, StrongWindMax);

        /// <summary>Jet stream core speed (about 10 km up, mid latitudes), m/s; independent of the low-level wind.</summary>
        public StoredInt HighAltitudeWindSpeed { get; } = new StoredInt("HighAltitudeWindSpeed", 30, 0, (int)StrongWindMax);

        /// <summary>Advanced Settings window: both wind sliders go up to <see cref="StrongWindMax"/> (1) instead of their normal limits (0).</summary>
        public StoredInt StrongWind { get; } = new StoredInt("StrongWind", 0, 0, 1);

        /// <summary>Advanced Settings window: link with the Volken cloud mod (wind for clouds, local weather for gusts) on (1) / off (0).</summary>
        public StoredInt LinkVolken { get; } = new StoredInt("LinkVolken", 0, 0, 1);

        /// <summary>Advanced Settings window: whitecaps on the sea in strong wind on (1) / off (0).</summary>
        public StoredInt Whitecaps { get; } = new StoredInt("Whitecaps", 1, 0, 1);

        /// <summary>Advanced Settings window: close-up whitecaps shaded like small breaking waves (1) or flat white (0).</summary>
        public StoredInt WaveShading { get; } = new StoredInt("WaveShading", 1, 0, 1);

        /// <summary>Wave settings slider: contrast of the long swell (darker / lighter water colour); 0 = off, 1 = default calm.</summary>
        public StoredFloat WavePattern { get; } = new StoredFloat("WavePattern", 1, 0, 5);

        /// <summary>Wave settings slider: strength of the wind patches (gust patches, streaks); 0 = off, 1 = default.</summary>
        /// <summary>Strength of the calm-sea marbled slicks (below ~3 m/s), separate from the wind patches (user).</summary>
        public StoredFloat CalmSlicks { get; } = new StoredFloat("LookCalmSlicks2", 1, 0, 5);

        public StoredFloat WindPatches { get; } = new StoredFloat("WindPatches2", 1, 0, 5);

        // Wave settings sliders (Advanced Settings): each 1 = default, 0 = off.
        public StoredFloat WindSea { get; } = new StoredFloat("LookWindSea", 1, 0, 5);
        public StoredFloat SunWaves { get; } = new StoredFloat("LookSunWaves", 2.5f, 0, 5);

        /// <summary>Wave settings: Fresnel sky reflection (1) or the older fixed tilt shading (0). Off by default: on today's
        /// flat water it looked much too smooth and mirror-like (user); kept for real 3D waves later.</summary>
        public StoredInt SkyReflection { get; } = new StoredInt("LookSkyReflection2", 0, 0, 1);
        public StoredFloat CoastEffect { get; } = new StoredFloat("LookCoastEffect", 1, 0, 3);
        public StoredFloat LeeLength { get; } = new StoredFloat("LookLeeLength", 1, 0.1f, 5);
        public StoredFloat Surf { get; } = new StoredFloat("LookSurf", 1, 0, 3);

        /// <summary>Wave settings slider: sea shape 0 = parallel swell lines .. 1 = short-crested; below 0 = Auto (from the wind).</summary>
        public StoredFloat SeaShape { get; } = new StoredFloat("LookSeaShape", -0.1f, -0.1f, 1);
        public StoredFloat WhitecapAmount { get; } = new StoredFloat("LookWhitecapAmount", 1, 0, 3);
        /// <summary>Torn (ragged) whitecap edges up to about this distance, m (Wave settings slider; 250 = default).</summary>
        public StoredFloat RagReach { get; } = new StoredFloat("LookRagReach", 250, 0, 1500);

        /// <summary>How far out whitecap dots last before dimming and fading out, % (Wave settings slider; 100 = never fade).</summary>
        public StoredFloat FarCapDensity { get; } = new StoredFloat("LookFarCapReach4", 100, 0, 100);   // 100 % = natural (FarCapReach)

        public StoredFloat SpeckBrightness { get; } = new StoredFloat("LookSpecks", 1, 0, 3);

        /// <summary>Water brightness, % (Vind settings): scales the sea layer's shading factor on top of each planet's own water colour.</summary>
        public StoredFloat WaterBrightness { get; } = new StoredFloat("WaterBrightness", 100, 50, 150);

        /// <summary>Dim sun reflection in cloud shadows (Vind settings): Volken's cloud-shadow map dims the sun glint (CloudShadowLink.cs).</summary>
        public StoredInt CloudShadowWater { get; } = new StoredInt("CloudShadowWater", 1, 0, 1);

        /// <summary>A wave train is at half contrast where one wave is this many pixels long (smaller = further, more raster risk).</summary>
        public StoredFloat LineLimit { get; } = new StoredFloat("LookLineLimit3", 2, 1, 15);

        /// <summary>Advanced Settings: Juno's own waves grow and lengthen with the surface wind setting (1) or keep the planet's size (0).</summary>
        public StoredInt WavesFollowWind { get; } = new StoredInt("WavesFollowWind", 1, 0, 1);

        // Stock water sliders (Advanced Settings window), kept between flights and used on every planet with water.
        // Multipliers of the planet's own value; for the rest -1 = the planet's own value.
        public StoredFloat WaterWaveHeight { get; } = new StoredFloat("WaterWaveHeight", 1, 0, 5);
        public StoredFloat WaterWaveLength { get; } = new StoredFloat("WaterWaveLength", 1, 0.25f, 4);
        public StoredFloat WaterWaveSpeed { get; } = new StoredFloat("WaterWaveSpeed", 1, 0, 4);
        public StoredFloat WaterFoamReach { get; } = new StoredFloat("WaterFoamReach", 1, 0, 10);
        public StoredFloat WaterBlur { get; } = new StoredFloat("WaterBlur", -1, -1, 40);
        public StoredFloat WaterSmoothness { get; } = new StoredFloat("WaterSmoothness", -1, -1, 1);
        public StoredInt WaterTexture { get; } = new StoredInt("WaterTexture", -1, -1, 20);
        public StoredInt WaterReflection { get; } = new StoredInt("WaterReflection", -1, -1, 100);
        public StoredInt WaterFoam { get; } = new StoredInt("WaterFoam", -1, -1, 10);
        public StoredInt WaterWaveScale { get; } = new StoredInt("WaterWaveScale", -1, -1, 200);

        /// <summary>Puts every stock water slider back to the planet's own value (not the wave-follows-wind switch).</summary>
        public void ResetWater()
        {
            WaterWaveHeight.Value = WaterWaveLength.Value = WaterWaveSpeed.Value = WaterFoamReach.Value = 1;
            WaterBlur.Value = WaterSmoothness.Value = -1;
            WaterTexture.Value = WaterReflection.Value = WaterFoam.Value = WaterWaveScale.Value = -1;
        }

        /// <summary>Current surface-wind slider limit, m/s.</summary>
        public float SurfaceLimit => StrongWind.Value == 1 ? StrongWindMax : SurfaceWindMax;

        /// <summary>Current high-altitude slider limit, m/s.</summary>
        public float HighAltitudeLimit => StrongWind.Value == 1 ? StrongWindMax : HighAltitudeWindMax;

        /// <summary>Switches the strong-wind limit; turning it off brings both speeds back within the normal limits.</summary>
        public void SetStrongWind(bool on)
        {
            StrongWind.Value = on ? 1 : 0;
            SurfaceWindSpeed.Value = Mathf.Min(SurfaceWindSpeed.Value, SurfaceLimit);
            HighAltitudeWindSpeed.Value = Mathf.Min(HighAltitudeWindSpeed.Value, (int)HighAltitudeLimit);
        }

        /// <summary>Wind indicator dial in the top-right corner (Vind panel and Advanced Settings).</summary>
        public StoredInt WindDial { get; } = new StoredInt("WindDial", 1, 0, 1);

        /// <summary>Share of the wind applied to a craft touching the ground, % (Advanced Settings; 100 = full).</summary>
        public StoredInt LandedWind { get; } = new StoredInt("LandedWind", 40, 0, 100);

        /// <summary>Thermals (Advanced Settings): 0 Off, 1 Weak, 2 Normal, 3 Strong (see <see cref="Thermals"/>). Off until tried in game.</summary>
        public StoredInt Thermals { get; } = new StoredInt("Thermals", 0, 0, 3);

        /// <summary>Climb sound volume, % (Advanced Settings; 0 = Off: no audio object at all). See <see cref="Vario"/>.</summary>
        public StoredFloat ClimbSound { get; } = new StoredFloat("ClimbSound", 0, 0, 100);

        /// <summary>Climb sound: low tone in clearly sinking air (below −2 m/s) on (1) / off (0, climb beeps only).</summary>
        public StoredInt SinkTone { get; } = new StoredInt("SinkTone", 1, 0, 1);

        /// <summary>Advanced Settings window: waves and whitecaps at realistic speeds (1) or one calm shared drift (0).</summary>
        public StoredInt RealWaveSpeeds { get; } = new StoredInt("RealWaveSpeeds", 1, 0, 1);
        public StoredInt BoatSwell { get; } = new StoredInt("BoatSwell", 1, 0, 1);   // floating craft ride Vind's swell (BoatWaves)
        public StoredInt BoatWaves { get; } = new StoredInt("BoatWaves", 1, 0, 1);   // ... and its wind waves

        // Performance switches (Advanced Settings window), each on by default; off = the slower original, for comparing frame rates.
        public StoredInt FastSwell { get; } = new StoredInt("PerfFastSwell", 1, 0, 1);
        public StoredInt NarrowBlend { get; } = new StoredInt("PerfNarrowBlend", 1, 0, 1);
        public StoredInt SkipFaint { get; } = new StoredInt("PerfSkipFaint", 1, 0, 1);
        public StoredInt FastRough { get; } = new StoredInt("PerfFastRough", 1, 0, 1);
        public StoredInt SpeckOne { get; } = new StoredInt("PerfSpeckOne", 0, 0, 1);
        public StoredInt WaveRes { get; } = new StoredInt("PerfWaveRes", 1, 0, 2);   // wave pattern: 0 full, 1 half, 2 third resolution
        public StoredInt OnePass { get; } = new StoredInt("PerfOnePass", 0, 0, 1);
        public StoredInt SurfNearOnly { get; } = new StoredInt("PerfSurfNearOnly", 1, 0, 1);
        public StoredInt RoughCache { get; } = new StoredInt("PerfRoughCache2", 1, 0, 1);   // on by default since the cheaper bake (user)
        public StoredInt FewTrains { get; } = new StoredInt("PerfFewTrains", 0, 0, 1);
        public StoredInt FastGlint { get; } = new StoredInt("PerfFastGlint2", 0, 0, 1);   // new key: off for everyone (user)

        /// <summary>Stock water: Juno's own ripple textures 0 normal, 1 fine ripples off, 2 all off (flat normal map).</summary>
        /// <summary>Stock water (test): Juno's ripple textures replaced by live wind waves made on the GPU (LiveWaves.cs).</summary>
        public StoredInt LiveWaves { get; } = new StoredInt("LiveWaves", 0, 0, 1);

        /// <summary>Real-waves plan step 1 (test): near sea tiles drawn with a copy of Juno's water material, marked red.</summary>
        public StoredInt NearTileTest { get; } = new StoredInt("NearTileTest", 0, 0, 2);

        /// <summary>Water quality: 0 Off (Juno's water), 1 Low, 2 Medium, 3 High (3D waves near the camera, NearWaves.cs).</summary>
        public StoredInt WaterQuality { get; } = new StoredInt("WaterQuality", 3, 0, 3);

        /// <summary>Real-waves step 2 debug view: live-wave height maps and heights on screen (needs Live waves).</summary>
        public StoredInt LiveWaveDebug { get; } = new StoredInt("LiveWaveDebug", 0, 0, 1);

        /// <summary>Live waves (test): slope strength, % of the real sea's (100 = the look the user approved in the first test).</summary>
        public StoredInt LiveStrength { get; } = new StoredInt("LiveStrength", 100, 5, 200);

        /// <summary>Test switch "Calm sea look": slower wind waves and softened short ripples in calm (LiveWaves.WaveSpeed / Calm); off = true speed, full ripples.</summary>
        public StoredInt RippleFade { get; } = new StoredInt("RippleFade", 1, 0, 1);

        /// <summary>Test switch: the turned tile copy's own correctly timed maps (LiveWaves.CopyOn, +0.37 ms); off = not made, the copy runs 17 % fast.</summary>
        public StoredInt CopyTiming { get; } = new StoredInt("CopyTiming", 1, 0, 1);
        public StoredInt BlotchTest { get; } = new StoredInt("BlotchTest", 0, 0, 6);   // TEMPORARY Blotch test (dev)

        /// <summary>Live waves (test): tile size, % (bigger = larger waves on the water).</summary>
        public StoredInt LiveSize { get; } = new StoredInt("LiveSize2", 100, 5, 400);

        public StoredInt JunoRipples { get; } = new StoredInt("JunoRipples", 0, 0, 2);

        /// <summary>Swell from distant storms (Wind panel): below 0 Auto (calm-ocean default), 0 none, 1 moderate, 3 heavy.</summary>
        public StoredFloat SwellHeight { get; } = new StoredFloat("SwellHeight2", -0.1f, -0.1f, 3);

        /// <summary>Swell crest spacing, m (Wind panel): below 60 Auto (calm-ocean default), 60 short, 150 typical, 400 long.</summary>
        public StoredFloat SwellLength { get; } = new StoredFloat("SwellLength2", 50, 50, 400);

        /// <summary>Calm-ocean swell for Auto: 0.8 slider units (1.2 m), 170 m (~10 s). No wind input: swell comes from far storms,
        /// not the local wind (user); regional / storm swell from Volken is not linked yet.</summary>
        public const float AutoSwellHeight = 0.8f, AutoSwellLength = 170;

        /// <summary>Swell height in use (slider units, 1.5 m each); Auto: <see cref="AutoSwellHeight"/>.</summary>
        public float SwellHeightNow
        {
            get
            {
                if (SwellHeight.Value >= 0)
                {
                    return SwellHeight.Value;
                }

                return AutoSwellHeight;
            }
        }

        /// <summary>Swell length in use, m; Auto: <see cref="AutoSwellLength"/>.</summary>
        public float SwellLengthNow
        {
            get
            {
                if (SwellLength.Value >= 60)
                {
                    return SwellLength.Value;
                }

                return AutoSwellLength;
            }
        }

        /// <summary>Compass direction all wind comes from, degrees (0–350); negative = natural (the model's own directions).</summary>
        public StoredInt WindDirection { get; } = new StoredInt("WindDirection", -10, -10, 350);

        /// <summary>Turbulence below about 1 km above ground, stepless 0–3: 0 Off, 1 Light, 2 Moderate, 3 Severe (see <see cref="Turbulence"/>).</summary>
        public StoredFloat LowTurbulence { get; } = new StoredFloat("LowTurbulence", 1, 0, 3);

        /// <summary>Turbulence above about 1 km, stepless 0–3: 0 Off, 1 Light, 2 Moderate, 3 Severe.</summary>
        public StoredFloat HighTurbulence { get; } = new StoredFloat("HighTurbulence", 1, 0, 3);

        /// <summary>Text for a <see cref="WindDirection"/> value, e.g. "From WSW (250°)" or "Natural".</summary>
        public static string DirectionText(double degrees) => degrees < 0 ? "Natural" : "From " + Compass.Name(degrees) + " (" + degrees.ToString("F0") + "°)";

        private const string UserPrefix = "Weather.User.";
        private static readonly System.Collections.Generic.List<IStored> All = new System.Collections.Generic.List<IStored>();

        /// <summary>One stored setting, for reset / save / load of all of them.</summary>
        private interface IStored
        {
            string Key { get; }

            void Reset();

            void SaveUser();

            void LoadUser();
        }

        /// <summary>True when the player has saved their own settings (Advanced Settings window: Save my settings).</summary>
        public bool HasUserSettings => PlayerPrefs.GetInt(UserPrefix + "Saved", 0) == 1;

        // Wind panel settings: not touched by the Advanced Settings presets (user: presets only for the Advanced Settings window).
        private static readonly string[] WindPanelKeys =
        {
            "SpeedUnit", "SurfaceWindSpeed", "HighAltitudeWindSpeed", "WindDirection", "LowTurbulence", "HighTurbulence", "SwellHeight2", "SwellLength2", "WindDial",
        };

        private static bool InSettingsWindow(IStored setting) => System.Array.IndexOf(WindPanelKeys, setting.Key.Substring(KeyPrefix.Length)) < 0;

        /// <summary>Puts every Settings-window setting back to the mod's defaults (Wind panel settings stay).</summary>
        public void ResetToDefaults()
        {
            foreach (var setting in All)
            {
                if (InSettingsWindow(setting))
                {
                    setting.Reset();
                }
            }

            SetStrongWind(StrongWind.Value == 1);
        }

        /// <summary>Copies every Settings-window setting to the player's saved set ("Weather.User." keys).</summary>
        public void SaveUserSettings()
        {
            foreach (var setting in All)
            {
                if (InSettingsWindow(setting))
                {
                    setting.SaveUser();
                }
            }

            PlayerPrefs.SetInt(UserPrefix + "Saved", 1);
            PlayerPrefs.Save();
        }

        /// <summary>Restores the player's saved set; false when nothing was saved yet.</summary>
        public bool LoadUserSettings()
        {
            if (!HasUserSettings)
            {
                return false;
            }

            foreach (var setting in All)
            {
                if (InSettingsWindow(setting))
                {
                    setting.LoadUser();
                }
            }

            SetStrongWind(StrongWind.Value == 1);
            return true;
        }

        /// <summary>Changes a setting from the Wind panel and stores it.</summary>
        public void SetAndSave(StoredFloat setting, float value) => setting.Value = value;

        /// <summary>Same as above, for whole-number settings.</summary>
        public void SetAndSave(StoredInt setting, int value) => setting.Value = value;

        /// <summary>A stored whole number, clamped to its range.</summary>
        public sealed class StoredInt : IStored
        {
            private readonly string _key;
            private readonly int _min, _max, _default;
            private int _value;

            public StoredInt(string key, int defaultValue, int min, int max)
            {
                _key = KeyPrefix + key;
                _min = min;
                _max = max;
                _default = defaultValue;
                _value = Mathf.Clamp(PlayerPrefs.GetInt(_key, defaultValue), min, max);
                All.Add(this);
            }

            public string Key => _key;

            public void Reset() => Value = _default;

            public void SaveUser() => PlayerPrefs.SetInt(UserPrefix + _key, _value);

            public void LoadUser() => Value = PlayerPrefs.GetInt(UserPrefix + _key, _default);

            public int Value
            {
                get => _value;
                set
                {
                    value = Mathf.Clamp(value, _min, _max);
                    if (value != _value)
                    {
                        _value = value;
                        PlayerPrefs.SetInt(_key, value);
                    }
                }
            }
        }

        /// <summary>A stored decimal number, clamped to its range.</summary>
        public sealed class StoredFloat : IStored
        {
            private readonly string _key;
            private readonly float _min, _max, _default;
            private float _value;

            public StoredFloat(string key, float defaultValue, float min, float max)
            {
                _key = KeyPrefix + key;
                _min = min;
                _max = max;
                _default = defaultValue;
                _value = Mathf.Clamp(PlayerPrefs.GetFloat(_key, defaultValue), min, max);
                All.Add(this);
            }

            public string Key => _key;

            public void Reset() => Value = _default;

            public void SaveUser() => PlayerPrefs.SetFloat(UserPrefix + _key, _value);

            public void LoadUser() => Value = PlayerPrefs.GetFloat(UserPrefix + _key, _default);

            public float Value
            {
                get => _value;
                set
                {
                    value = Mathf.Clamp(value, _min, _max);
                    if (!Mathf.Approximately(value, _value))
                    {
                        _value = value;
                        PlayerPrefs.SetFloat(_key, value);
                    }
                }
            }
        }
    }
}
