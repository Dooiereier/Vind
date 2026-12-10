namespace Weather
{
    using System;
    using System.Linq;
    using System.Xml.Linq;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using ModApi.Ui;
    using ModApi.Ui.Inspector;
    using UnityEngine;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// The Wind panel: a button in the flight toolbar (next to Flight Info, like Volken's) that opens a small panel
    /// with wind, rising air, ground and air speed, plus sliders for wind speeds and direction.
    /// The button's click is hooked in <see cref="NavPanelPatch"/>.
    /// </summary>
    public static class WindPanel
    {
        public const string ButtonId = "weather-wind-toggle";
        private const string IconPath = "Weather/Sprites/Wind";

        private static bool _registered;
        private static IInspectorPanel _panel;
        private static IInspectorPanel _settingsPanel;
        private static ToggleModel _settingsToggle;

        /// <summary>Hooks the toolbar build once the game's user interface exists. Safe to call every frame.</summary>
        public static void TryRegister()
        {
            var ui = Game.Instance?.UserInterface;
            if (_registered || ui == null)
            {
                return;
            }

            ui.AddBuildUserInterfaceXmlAction(UserInterfaceIds.Flight.NavPanel, OnBuildNavPanel);
            ui.InspectorPanelLoaded += (sender, e) => PanelOrder.Watch(e?.Panel?.Transform);
            _registered = true;
        }

        /// <summary>Opens or closes the panel (toolbar button).</summary>
        public static void Toggle()
        {
            try
            {
                if (_panel == null)
                {
                    Create();
                    return;
                }

                _panel.Visible = !_panel.Visible;
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Wind panel toggle failed: " + e);
                _panel = null;
            }
        }

        /// <summary>Forgets the panel when leaving the flight scene (the game destroys it).</summary>
        private static bool _rebuildPending;
        private static string _presetStatus = "";

        /// <summary>Every frame in flight: rebuilds both panels after settings were reset or loaded (deferred, since the
        /// buttons sit in the panel being rebuilt; slider limits and texts are fixed when a panel is built).</summary>
        public static void Update()
        {
            if (!_rebuildPending)
            {
                return;
            }

            _rebuildPending = false;
            try
            {
                if (_panel != null)
                {
                    bool visible = _panel.Visible;
                    var old = _panel;
                    _panel = null;
                    old.Visible = false;
                    old.Close();
                    Create();
                    if (_panel != null)
                    {
                        _panel.Visible = visible;
                    }
                }

                if (_settingsPanel != null)
                {
                    bool visible = _settingsPanel.Visible;
                    var old = _settingsPanel;
                    _settingsPanel = null;
                    old.Visible = false;
                    old.Close();
                    CreateSettings();
                    if (_settingsPanel != null)
                    {
                        _settingsPanel.Visible = visible;
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Panel rebuild failed: " + e);
            }
        }

        private static void AfterSettingsChange(string status)
        {
            _presetStatus = status;
            StockWater.Reapply();
            _rebuildPending = true;
        }

        /// <summary>Master switches: wind effects (craft forces, IAS, Volken link) and sea effects (sea layer, water sliders, ripples).</summary>
        private static void AddMasterToggles(GroupModel group)
        {
            var s = WeatherSettings.Instance;
            group.Add(new ToggleModel(
                "Wind effects",
                () => s.WindOn,
                on =>
                {
                    s.SetAndSave(s.WindEffects, on ? 1 : 0);
                    _rebuildPending = true; // both panels show the switch
                },
                "Master switch for wind: off = no wind or turbulence on craft (IAS = surface speed), no wind for Volken's clouds."));
            group.Add(new ToggleModel(
                "Sea effects",
                () => s.SeaOn,
                on =>
                {
                    s.SetAndSave(s.SeaEffects, on ? 1 : 0);
                    if (on)
                    {
                        StockWater.Reapply();
                    }
                    else
                    {
                        StockWater.Restore();
                        JunoRipples.Restore();
                    }

                    _rebuildPending = true;
                },
                "Master switch for the sea: off = no whitecaps, swell, surf or roughness, and Juno's own water (water sliders and ripples restored)."));
        }

        /// <summary>Speed-ups of the sea shader, each switchable to compare frame rates (user: 100 -> 60 fps).</summary>
        private static GroupModel PerformanceGroup()
        {
            var s = WeatherSettings.Instance;
            var group = new GroupModel("Performance");
            group.Add(new ToggleModel("Whitecaps", () => s.Whitecaps.Value == 1, on => s.SetAndSave(s.Whitecaps, on ? 1 : 0), "White breaking crests on the sea from 9 kts surface wind."));
            group.Add(new ToggleModel(
                "Wave shading", () => s.WaveShading.Value == 1, on => s.SetAndSave(s.WaveShading, on ? 1 : 0),
                "Close-up whitecaps (within about 500 m) shaded like small breaking waves; off = plain flat white."));
            group.Add(new DropdownModel(
                "Wave resolution",
                () => s.WaveRes.Value == 0 ? "Full" : s.WaveRes.Value == 1 ? "Half" : "Third",
                name => s.SetAndSave(s.WaveRes, name == "Full" ? 0 : name == "Half" ? 1 : 2),
                new[] { "Full", "Half", "Third" })
            {
                Tooltip = "Resolution at which the wave lines, swell and sun glint are worked out, then scaled up (whitecaps stay sharp). Half: a quarter of the work (about 5 fps). Third: a ninth, fine distant lines softer. Default Half.",
            });
            group.Add(new ToggleModel(
                "Surf pass only near coasts", () => s.SurfNearOnly.Value == 1, on => s.SetAndSave(s.SurfNearOnly, on ? 1 : 0),
                "Without whitecaps (light wind) the whitecap layer only draws surf; on: it is drawn only on sea tiles near the coast map (60 km around the craft), saving a full layer elsewhere. Should look the same. On by default."));
            group.Add(new ToggleModel(
                "One-pass drawing", () => s.OnePass.Value == 1, on => s.SetAndSave(s.OnePass, on ? 1 : 0),
                "Experimental: waves and whitecaps drawn in one go per sea tile instead of two. If wave faces that were brighter than the water look flat, switch it off. Off by default."));
            group.Add(new ToggleModel(
                "Cached roughness", () => s.RoughCache.Value == 1, on => s.SetAndSave(s.RoughCache, on ? 1 : 0),
                "The slowly changing roughness (gust patches, wind streaks, calm slicks, calm areas behind islands) is drawn into a map around the camera every few seconds instead of being worked out for every pixel every frame. Should look the same. On by default."));
            group.Add(new ToggleModel(
                "One swell field on open sea", () => s.FastSwell.Value == 1, on => s.SetAndSave(s.FastSwell, on ? 1 : 0),
                "The swell is worked out as two wave fields so it can wrap round both sides of islands. Where both are the same (most of the sea) only one is worked out. Should look identical."));
            group.Add(new ToggleModel(
                "Short direction blend", () => s.NarrowBlend.Value == 1, on => s.SetAndSave(s.NarrowBlend, on ? 1 : 0),
                "Waves use 12 preset directions; between two of them both are drawn and blended. On: blend only over a narrow range, so most of the time one direction is drawn. A turning wind switches direction a bit quicker."));
            group.Add(new ToggleModel(
                "Skip faint waves", () => s.SkipFaint.Value == 1, on => s.SetAndSave(s.SkipFaint, on ? 1 : 0),
                "Skip wave trains that are almost invisible here (too small for the distance, or very weak). Distant sea may look very slightly smoother."));
            group.Add(new ToggleModel(
                "Simpler whitecap roughness", () => s.FastRough.Value == 1, on => s.SetAndSave(s.FastRough, on ? 1 : 0),
                "The whitecaps no longer follow the small drifting gust patches (the wind sea and sun glint still do)."));
            group.Add(new ToggleModel(
                "One whitecap size", () => s.SpeckOne.Value == 1, on => s.SetAndSave(s.SpeckOne, on ? 1 : 0),
                "Whitecaps in one size instead of many small plus a few bigger ones (same amount of white). Less variety, roughly half the whitecap cost. Off by default."));
            group.Add(new ToggleModel(
                "Fewer choppy-sea waves", () => s.FewTrains.Value == 1, on => s.SetAndSave(s.FewTrains, on ? 1 : 0),
                "In a choppy sea (Sea shape) the wind waves get 3 extra wave trains in other directions; on: 1 stronger one instead. Slightly less broken-up look. Off by default."));
            group.Add(new ToggleModel(
                "Simpler sun glint", () => s.FastGlint.Value == 1, on => s.SetAndSave(s.FastGlint, on ? 1 : 0),
                "The sun glint and wind waves no longer show the small drifting gust patches of light wind (the large calmer / rougher areas and island wind wakes stay). Off by default."));
            return group;
        }

        // Swell sliders (Advanced Settings): their Auto text follows the surface wind slider in the Wind panel.
        private static SliderModel _swell, _swellLength;

        /// <summary>The Auto swell values follow the surface wind, but a slider redraws its value text only when asked.</summary>
        private static void RefreshSwell()
        {
            foreach (var slider in new[] { _swell, _swellLength })
            {
                if (slider != null)
                {
                    slider.ForceRefreshValueText = true;
                    slider.Update();
                }
            }
        }

        private static GroupModel PresetGroup()
        {
            var s = WeatherSettings.Instance;
            var g = new GroupModel("Settings presets");
            g.Add(new TextModel("Saved settings", () => !string.IsNullOrEmpty(_presetStatus) ? _presetStatus : (s.HasUserSettings ? "Saved set available" : "None saved yet")));
            var reset = new TextButtonModel("Reset to mod defaults", b => AfterSettingsChange(Try(() => s.ResetToDefaults(), "Mod defaults restored")), null, null);
            reset.Tooltip = "Puts every setting in this Advanced Settings window (switches, wave settings, water sliders) back to the mod's defaults. The Wind panel (wind, turbulence, swell, speed unit) stays. Your saved set is kept.";
            g.Add(reset);
            var save = new TextButtonModel("Save my settings", b => _presetStatus = Try(() => s.SaveUserSettings(), "Current settings saved"), null, null);
            save.Tooltip = "Stores all settings of this Advanced Settings window as your own set (one set; saving again replaces it). The Wind panel is not included.";
            g.Add(save);
            var load = new TextButtonModel("Load my settings", b => AfterSettingsChange(s.HasUserSettings ? Try(() => s.LoadUserSettings(), "Your settings loaded") : "Nothing saved yet"), null, null);
            load.Tooltip = "Restores the set stored with Save my settings.";
            g.Add(load);
            return g;
        }

        private static string Try(Action action, string done)
        {
            try
            {
                action();
                return done;
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Settings preset failed: " + e);
                return "Failed (see log)";
            }
        }

        public static void Forget()
        {
            _panel = null;
            _settingsPanel = null;
        }

        private static void Create()
        {
            var model = new InspectorModel("WeatherWindPanel", "Vind");
            var group = new GroupModel("Wind at craft");
            group.Add(new TextModel("Wind", WindText, null, "Wind speed and the compass direction it blows from."));
            group.Add(new TextModel("Rising air", RisingAirText, null, "Up/down motion of the air. Hills: lift on the windward side, sinking air behind. Thermals (if on): rising columns over sunny land, gentle sink between."));
            group.Add(new TextModel("Ground slope", SlopeText, null, "Slope of the ground along the wind under you. Uphill (wind blowing up the slope) gives lift; downhill gives sinking air."));
            group.Add(new TextModel("Turbulence", TurbulenceText, null, "Strength of the bumpy air here (typical size of the random air motion)."));
            group.Add(new TextModel("Local weather", () => TryGetWind(out var c, out _, out _) ? CraftWind.LocalFactors(c).ToString() : "-", null, "Weather here from the cloud mod (Volken), if installed. Outside your preserved preset, the regional weather sets the low turbulence (Off to Severe) and storms add squalls; inside it, your sliders apply. Average wind speed and direction stay as set below."));
            group.Add(new TextModel("Ground speed", GroundSpeedText, null, "Your speed over the ground (Juno's surface speed)."));
            group.Add(new TextModel("Air speed", AirSpeedText, null, "Your speed through the air: ground speed with the wind taken off."));
            group.Add(new TextModel("Indicated airspeed", () => SpeedUnits.Format(IasSpeedPatch.IndicatedAirspeed()), null, "Air speed corrected for thin air, like a cockpit airspeed indicator: what the wings feel. Equals air speed at the surface, lower higher up."));
            model.AddGroup(group);

            // The only place to set these (no Settings page); changes are stored straight away.
            var s = WeatherSettings.Instance;
            var controls = new GroupModel("Set wind");
            SliderModel low = null, high = null;

            var unit = new DropdownModel(
                "Speed unit",
                () => SpeedUnits.Names[SpeedUnits.Current],
                name =>
                {
                    s.SetAndSave(s.SpeedUnit, Mathf.Max(0, System.Array.IndexOf(SpeedUnits.Names, name)));

                    // The slider redraws its value text only once per request, so ask again on every unit change.
                    low.ForceRefreshValueText = true;
                    high.ForceRefreshValueText = true;
                },
                SpeedUnits.Names);
            unit.Tooltip = "Unit for all speeds in this panel, the wind settings and the speed box under the navball: m/s, kts, kmh or mph.";
            AddMasterToggles(controls);
            controls.Add(new ToggleModel(
                "Wind indicator", () => s.WindDial.Value == 1, on => { s.SetAndSave(s.WindDial, on ? 1 : 0); _rebuildPending = true; },
                "A grey triangle in the top-right corner pointing where the wind at the craft blows to, seen from above with the craft's heading up; the wind speed below. Drawn flat on the screen, no extra camera."));
            group.Add(unit);   // under Indicated airspeed (user)
            low = new SliderModel("Surface wind", () => s.SurfaceWindSpeed.Value, v =>
            {
                s.SetAndSave(s.SurfaceWindSpeed, Mathf.Round(v * 10) / 10);
                RefreshSwell();
            }, 0, s.SurfaceLimit, false);
            low.ValueFormatter = v => SpeedUnits.Format(Mathf.Round(v * 10) / 10, "F1");
            low.Tooltip = "Average wind at ground level. Stronger with height: 2.5× at 1 km in light wind, 1.3× in strong wind.";
            high = new SliderModel("High-altitude wind", () => s.HighAltitudeWindSpeed.Value, v => s.SetAndSave(s.HighAltitudeWindSpeed, Mathf.RoundToInt(v / 5) * 5), 0, s.HighAltitudeLimit, true);
            high.ValueFormatter = v => SpeedUnits.Format(Mathf.RoundToInt(v / 5) * 5, "F0");
            high.Tooltip = "Jet stream core speed, about 10 km up around 40° north and south.";

            // Slider positions -1..35: -1 = natural, otherwise position × 10 degrees.
            var direction = new SliderModel(
                "Direction",
                () => s.WindDirection.Value < 0 ? -1 : s.WindDirection.Value / 10f,
                v => s.SetAndSave(s.WindDirection, v < 0 ? -10 : Mathf.RoundToInt(v) * 10),
                -1, 35, true);
            direction.ValueFormatter = v => WeatherSettings.DirectionText(v < 0 ? -1 : Mathf.RoundToInt(v) * 10);
            direction.Tooltip = "Natural: varies by latitude and drifting weather, like on Earth. Otherwise all wind and the swell come from the chosen direction.";
            var lowTurbulence = TurbulenceSlider("Low turbulence", s.LowTurbulence, "Bumpy air below about 1 km above the ground, and the size of the wind gusts (none at Off, normal at Light, twice as strong at Severe). Stronger in strong wind and behind ridges, weaker over water.");
            var highTurbulence = TurbulenceSlider("High turbulence", s.HighTurbulence, "Bumpy air above about 1 km. Light everywhere, rough patches below and above the jet stream.");

            // Quick weather: sets both speeds and both turbulence sliders (direction stays); shows "Custom" when they differ.
            var quick = new DropdownModel(
                "Quick weather",
                () => QuickWeather.Current(),
                name =>
                {
                    if (QuickWeather.Apply(name))
                    {
                        foreach (var slider in new[] { low, high, lowTurbulence, highTurbulence })
                        {
                            slider.ForceRefreshValueText = true;
                            slider.Update();
                        }

                        RefreshSwell();
                    }
                },
                QuickWeather.Names);
            quick.Tooltip = "Sets the wind speeds and turbulence in one go (direction stays): Calm, Normal (the defaults), Breezy or Stormy. Shows Custom after you move a slider.";
            controls.Add(quick);
            controls.Add(low);
            controls.Add(high);
            controls.Add(direction);
            controls.Add(lowTurbulence);
            controls.Add(highTurbulence);

            // Last item of the last group: the bottom of the panel (items added to the model itself show at the top).
            _settingsToggle = new ToggleModel("Advanced Settings", () => _settingsPanel != null && _settingsPanel.Visible, ShowSettings, "Opens the Advanced Settings window: swell, link with Volken, look, performance and Juno's own water.");
            controls.Add(_settingsToggle);
            model.AddGroup(controls);

            _panel = Game.Instance.UserInterface.CreateInspectorPanel(model, new InspectorPanelCreationInfo
            {
                PanelWidth = 320,
                StartPosition = InspectorPanelCreationInfo.InspectorStartPosition.UpperRight,
                Resizable = true,
            });
            if (_panel != null)
            {
                _panel.CloseButtonClicked += p => p.Visible = false;
                _panel.Visible = true;
            }
        }

        /// <summary>Shows or hides the separate Advanced Settings window (built on first use).</summary>
        private static void ShowSettings(bool show)
        {
            try
            {
                if (_settingsPanel == null)
                {
                    if (!show)
                    {
                        return;
                    }

                    CreateSettings();
                }

                if (_settingsPanel != null)
                {
                    _settingsPanel.Visible = show;
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Advanced Settings window failed: " + e);
                _settingsPanel = null;
            }
        }

        private static void CreateSettings()
        {
            var s = WeatherSettings.Instance;
            var model = new InspectorModel("WeatherSettingsPanel", "Advanced Settings");
            var group = new GroupModel("Vind settings");
            string[] qualityNames = { "Off", "Low", "Medium", "High" };
            var quality = new DropdownModel(
                "Water quality",
                () => qualityNames[NearWaves.Quality],
                name => s.SetAndSave(s.WaterQuality, Math.Max(0, Array.IndexOf(qualityNames, name))),
                qualityNames);
            quality.Tooltip = "3D waves: the sea near the camera really rises and falls with the wind waves and the swell. High: the finest waves. Medium: nearly the same look, faster. Low: for slower computers; small waves are shaded instead of moving. Off: Juno's own flat water. Starts on High.";
            group.Add(quality);
            var bright = new SliderModel("Water brightness", () => s.WaterBrightness.Value, v => s.SetAndSave(s.WaterBrightness, Mathf.Round(v / 5) * 5), 50, 150, false);
            bright.ValueFormatter = v => (Mathf.Round(v / 5) * 5).ToString("0") + " %";
            bright.Tooltip = "Makes the whole sea lighter or darker, on top of each planet's own water colour. 100 % = Vind's normal look. Needs Sea effects on.";
            group.Add(bright);
            group.Add(new ToggleModel(
                "Dim sun reflection in cloud shadows", () => s.CloudShadowWater.Value == 1, on => s.SetAndSave(s.CloudShadowWater, on ? 1 : 0),
                "With the Volken cloud mod installed: the sun's reflection on the sea fades out inside the shadows of Volken's clouds, using Volken's cloud-shadow map. It draws no shadows itself; Volken darkens the sea. Without Volken this does nothing. On by default."));
            _swell = new SliderModel("Swell height", () => s.SwellHeight.Value, v => s.SetAndSave(s.SwellHeight, v < -0.05f ? -0.1f : Mathf.Max(0, Mathf.Round(v * 10) / 10)), -0.1f, 3, false);
            _swell.ValueFormatter = v => v < -0.05f ? "Auto (" + SwellName(s.SwellHeightNow) + ")" : SwellName(v);
            _swell.Tooltip = "Long, low waves from storms far away: always there, also in calm wind. Far left: Auto, a calm-ocean swell (about 1.2 m), the same everywhere and not tied to the local wind. Travels with the prevailing winds (or the fixed wind direction).";
            _swellLength = new SliderModel("Swell length", () => s.SwellLength.Value, v => s.SetAndSave(s.SwellLength, v < 55 ? 50 : Mathf.Max(60, Mathf.Round(v / 10) * 10)), 50, 400, false);
            _swellLength.ValueFormatter = v => v < 55 ? "Auto (" + s.SwellLengthNow.ToString("0") + " m)" : (Mathf.Round(v / 10) * 10).ToString("0") + " m";
            _swellLength.Tooltip = "Distance between swell crests: about 100-300 m on real oceans (8-15 s apart). Far left: Auto, a typical ocean swell of 170 m.";

            group.Add(new ToggleModel(
                "Link with Volken", () => s.LinkVolken.Value == 1, on => s.SetAndSave(s.LinkVolken, on ? 1 : 0),
                "With the Volken cloud mod installed: clouds drift with this wind, and Volken's regional weather sets the low turbulence (within Off to Severe) and storms add squalls, except in your preserved preset where your sliders apply. Off: each mod uses only its own settings."));
            group.Add(new TextModel("Link status", () => !LocalWeather.Linked ? "Volken not found" : (s.LinkVolken.Value == 1 ? "Linked" : "Found, switched off")));
            var landed = new SliderModel("Wind on landed craft", () => s.LandedWind.Value, v => s.SetAndSave(s.LandedWind, Mathf.RoundToInt(v / 5) * 5), 0, 100, false);
            landed.ValueFormatter = v => (Mathf.RoundToInt(v / 5) * 5).ToString("0") + " %";
            landed.Tooltip = "How much of the wind pushes a craft while it touches the ground. Juno's wheels have little sideways grip, so full wind turns landed craft into the wind at once. Near the ground the wind is already weaker (about 70 % at 2 m); this comes on top.";
            group.Add(landed);
            var thermals = new DropdownModel(
                "Thermals",
                () => Thermals.LevelNames[Mathf.Clamp(s.Thermals.Value, 0, Thermals.LevelNames.Length - 1)],
                name => s.SetAndSave(s.Thermals, Math.Max(0, Array.IndexOf(Thermals.LevelNames, name))),
                Thermals.LevelNames);
            thermals.Tooltip = "Rising columns of warm air over sunny land, strongest in the early afternoon and in light wind; none at night, over the sea, in strong wind or storms. The same hot spots come back every 15 minutes or so and lean with the wind. Up to 5 m/s at Strong. With Volken linked they sit under its cumulus clouds. Off costs nothing.";
            group.Add(thermals);
            var climbSound = new SliderModel("Climb sound", () => s.ClimbSound.Value, v => s.SetAndSave(s.ClimbSound, v < 2.5f ? 0 : Mathf.Round(v / 5) * 5), 0, 100, false);
            climbSound.ValueFormatter = v => v < 2.5f ? "Off" : (Mathf.Round(v / 5) * 5).ToString("0") + " %";
            climbSound.Tooltip = "Beeps when the air around the craft rises (faster and higher the stronger it rises), like a glider's variometer: thermals, hill lift, any rising air. It follows the air, the same value as the wind indicator's climb bar, not your own climb rate. Below 3 km above the ground only. Far left: Off.";
            group.Add(climbSound);
            group.Add(new ToggleModel(
                "Sink tone", () => s.SinkTone.Value == 1, on => s.SetAndSave(s.SinkTone, on ? 1 : 0),
                "With the climb sound on: a low steady tone in clearly sinking air (below -2 m/s). Off: climb beeps only."));
            group.Add(new ToggleModel(
                "Realistic wave speeds", () => s.RealWaveSpeeds.Value == 1, on => s.SetAndSave(s.RealWaveSpeeds, on ? 1 : 0),
                "Waves move at the speed real waves of their length have (swell of 150 m: 15 m/s; wind sea in 10 m/s wind: up to 7 m/s on the open sea, slower near coasts where the sea is still young), wave groups at half that, whitecaps slightly slower than the wind waves. Off: everything drifts slowly together."));
            group.Add(new ToggleModel(
                "Boats ride the swell", () => s.BoatSwell.Value == 1, on => s.SetAndSave(s.BoatSwell, on ? 1 : 0),
                "With the 3D waves on: floating craft rise, fall and tilt with the swell you see, are pushed down its slopes and move with the water's circling motion. Off (both): Juno's own floating."));
            group.Add(new ToggleModel(
                "Boats ride the waves", () => s.BoatWaves.Value == 1, on => s.SetAndSave(s.BoatWaves, on ? 1 : 0),
                "The same for the wind waves (the shorter waves the wind raises), as drawn: lower near coasts and in the lee. They reach the physics one frame late."));
            group.Add(new ToggleModel(
                "Strong wind (up to 100 m/s)", () => s.StrongWind.Value == 1, SetStrongWind,
                "Both wind sliders go up to 100 m/s (normally 20 m/s surface, 80 m/s high altitude). Turning it off brings higher settings back down."));
            model.AddGroup(group);
            model.AddGroup(LookGroup());
            model.AddGroup(PerformanceGroup());
            model.AddGroup(PresetGroup());
            model.AddGroup(StockWater.BuildGroup());

            _settingsPanel = Game.Instance.UserInterface.CreateInspectorPanel(model, new InspectorPanelCreationInfo
            {
                PanelWidth = 320,
                StartPosition = InspectorPanelCreationInfo.InspectorStartPosition.UpperRight,
                Resizable = true,
            });
            if (_settingsPanel != null)
            {
                _settingsPanel.CloseButtonClicked += p =>
                {
                    p.Visible = false;
                    _settingsToggle?.Update();
                };
            }
        }

        /// <summary>Wave settings: swell, then one slider per visual part of the sea layer; 1 = default each, 0 = off. No distance fades.</summary>
        private static GroupModel LookGroup()
        {
            var s = WeatherSettings.Instance;
            var g = new GroupModel("Wave settings");
            g.Add(_swell);          // made in CreateSettings (their Auto text follows the surface wind slider)
            g.Add(_swellLength);
            g.Add(LookSlider("Whitecap amount", s.WhitecapAmount, 3, "How much of the sea is white, times the amount for the wind (Monahan). 1 = natural."));
            g.Add(LookSlider("Whitecap brightness", s.SpeckBrightness, 3, "How bright the whitecaps are (1 = natural). Whitecap amount above sets how many there are."));
            var far = new SliderModel("Distant whitecaps", () => s.FarCapDensity.Value, v => s.SetAndSave(s.FarCapDensity, Mathf.Round(v / 5) * 5), 0, 100, false);
            far.ValueFormatter = v => (Mathf.Round(v / 5) * 5).ToString("0") + " %";
            far.Tooltip = "How bright whitecaps are far away, where they are smaller than a pixel (scattered brighter pixels). 100 % = natural, lower = fainter far away. Close by nothing changes.";
            g.Add(far);
            var rag = new SliderModel("Torn whitecaps up to", () => s.RagReach.Value, v => s.SetAndSave(s.RagReach, Mathf.Round(v / 25) * 25), 0, 1500, false);
            rag.ValueFormatter = v => v < 12 ? "Off" : "~" + (Mathf.Round(v / 25) * 25).ToString("0") + " m";
            rag.Tooltip = "Up to about this distance close-up whitecaps get torn, ragged edges with holes; further out they stay smooth. Approximate: it follows on-screen size, so zooming in reaches further. Fades in gradually (no ring).";
            g.Add(rag);
            g.Add(LookSlider("Swell contrast", s.WavePattern, 5, "Long, nearly parallel swell crests, drawn as a darker and lighter version of the water colour underneath, out to the horizon. Sized by the surface wind."));
            g.Add(LookSlider("Wind-sea contrast", s.WindSea, 5, "Shorter wind waves on top of the swell, slightly crossing."));
            g.Add(LookSlider("Sun on waves", s.SunWaves, 5, "Subtle brightening of wave faces turned towards the sun."));
            g.Add(new ToggleModel(
                "Sky reflection", () => s.SkyReflection.Value == 1, on => s.SetAndSave(s.SkyReflection, on ? 1 : 0),
                "Wave faces mirror the sky like real water: faces towards you the darker sky overhead, faces away the bright horizon, so waves show away from the sun too. Off (default): the older shading; the reflection looks too mirror-like until there are real 3D waves."));
            g.Add(LookSlider("Coast effect", s.CoastEffect, 3, "How strongly the swell bends towards the shore, shortens and steepens over shallow water and fades in the surf. 0 = off."));
            var lee = new SliderModel("Lee length", () => s.LeeLength.Value, v => s.SetAndSave(s.LeeLength, Mathf.Round(v * 10) / 10), 0.1f, 5, false);
            lee.ValueFormatter = v => (Mathf.Round(v * 10) / 10).ToString("0.0") + "x";
            lee.Tooltip = "How far the calmer lanes behind islands and coasts reach before swell and wind waves are back to full: 1 = about 2 km for the swell and 10-15 km for the wind sea at moderate wind. Lower = shorter lanes.";
            g.Add(lee);
            var shape = new SliderModel("Sea shape", () => s.SeaShape.Value, v => s.SetAndSave(s.SeaShape, v < 0 ? -0.1f : Mathf.Round(v * 10) / 10), -0.1f, 1, false);
            shape.ValueFormatter = v => v < 0 ? "Auto" : (v < 0.05f ? "Parallel" : (v > 0.95f ? "Short-crested" : (Mathf.Round(v * 10) / 10).ToString("0.0")));
            shape.Tooltip = "Far left: Auto (clean parallel swell lines in light wind, short-crested choppy sea from ~10 m/s). Otherwise a fixed mix from Parallel (0) to Short-crested (1).";
            g.Add(shape);
            g.Add(LookSlider("Surf brightness", s.Surf, 3, "White water where the swell breaks on reefs and shores (water shallower than ~1.3x the swell height), in irregular pieces on the crest fronts, with left-over foam behind. 0 = off."));
            g.Add(LookSlider("Wind patches", s.WindPatches, 5, "How much the sea's roughness varies: in light wind drifting gust patches, in stronger wind streaks along the wind. Mostly visible in the sun glint, and in the wind waves and whitecaps. Calm wind wakes behind islands stay on at 0."));
            g.Add(LookSlider("Calm slicks", s.CalmSlicks, 5, "Marbled smooth slicks on a calm sea (below about 3 m/s wind), seen in the sun glint, like satellite photos of glassy seas. Separate from Wind patches. Default 1."));
            var limit = new SliderModel("Wave raster filter", () => s.LineLimit.Value, v => s.SetAndSave(s.LineLimit, Mathf.Round(v * 2) / 2), 1, 15, false);
            limit.ValueFormatter = v => (Mathf.Round(v * 2) / 2).ToString("0.0") + " px";
            limit.Tooltip = "Waves fade smoothly as they get small on screen: half contrast where one wave is this many pixels long. Lower keeps them further towards the horizon but can turn them into a fine raster (moire); higher is smoother.";
            g.Add(limit);
            g.Add(new TextButtonModel("Save coast map (test)", b => CoastMap.SaveNextMap(), null, null));
            g.Add(new TextModel("Coast map file", () => CoastMap.SaveStatus == "" ? "Not saved" : CoastMap.SaveStatus, null, "Test tool for the developer: saves the seabed around the craft and the current swell to 'Vind coast depth.bin' next to Player.log, so the coast look can be previewed for exactly this spot."));
            return g;
        }

        private static string SwellName(float v) => v < 0.05f ? "None" : (v < 0.75f ? "Low" : (v < 1.75f ? "Moderate" : (v < 2.5f ? "High" : "Heavy")));

        private static SliderModel LookSlider(string label, WeatherSettings.StoredFloat setting, float max, string tooltip)
        {
            var slider = new SliderModel(label, () => setting.Value, v => WeatherSettings.Instance.SetAndSave(setting, Mathf.Round(v * 10) / 10), 0, max, false);
            slider.ValueFormatter = v => v < 0.05f ? "Off" : (Mathf.Round(v * 10) / 10).ToString("0.0");
            slider.Tooltip = tooltip;
            return slider;
        }

        /// <summary>The slider limits are fixed when the Wind panel is built, so it is rebuilt in place.</summary>
        private static void SetStrongWind(bool on)
        {
            WeatherSettings.Instance.SetStrongWind(on);
            if (_panel != null)
            {
                bool visible = _panel.Visible;
                var old = _panel;
                _panel = null;
                old.Visible = false;
                old.Close();
                Create();
                if (_panel != null)
                {
                    _panel.Visible = visible;
                }
            }
        }

        /// <summary>Stepless 0–3 slider; the text shows the nearest level name (Off / Light / Moderate / Severe).</summary>
        private static SliderModel TurbulenceSlider(string label, WeatherSettings.StoredFloat setting, string tooltip)
        {
            var s = WeatherSettings.Instance;
            var slider = new SliderModel(label, () => setting.Value, v => s.SetAndSave(setting, Mathf.Round(v * 100) / 100), 0, 3, false);
            slider.ValueFormatter = v => Turbulence.LevelName(v);
            slider.Tooltip = tooltip;
            return slider;
        }

        private static string TurbulenceText()
        {
            if (!TryGetWind(out _, out _, out var wind))
            {
                return "-";
            }

            return wind.TurbulenceSigma < 0.05 ? "Smooth" : SpeedUnits.Format(wind.TurbulenceSigma);
        }

        /// <summary>Adds the toolbar button next to the game's Flight Info button.</summary>
        private static void OnBuildNavPanel(BuildUserInterfaceXmlRequest request)
        {
            try
            {
                EnsureIcon();
                var ns = XmlLayoutConstants.XmlNamespace;
                var flightInfoButton = request.XmlDocument
                    .Descendants(ns + "ContentButton")
                    .FirstOrDefault(x => (string)x.Attribute("id") == "toggle-flight-inspector");
                if (flightInfoButton?.Parent == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Flight toolbar not found; Wind button not added.");
                    return;
                }

                flightInfoButton.Parent.Add(new XElement(
                    ns + "ContentButton",
                    new XAttribute("id", ButtonId),
                    new XAttribute("class", "panel-button audio-btn-click"),
                    new XAttribute("tooltip", "Wind"),
                    new XElement(ns + "Image", new XAttribute("class", "panel-button-icon"), new XAttribute("sprite", IconPath))));
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Could not add the Wind button: " + e);
            }
        }

        /// <summary>Draws a simple wind icon (three streaks with curled ends) and registers it for the toolbar XML.</summary>
        private static void EnsureIcon()
        {
            var database = UI.Xml.XmlLayoutResourceDatabase.instance;
            if (database == null || database.GetResource<Sprite>(IconPath) != null)
            {
                return;
            }

            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var pixels = new Color32[size * size];
            void Dot(float x, float y)
            {
                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int px = Mathf.RoundToInt(x) + dx, py = Mathf.RoundToInt(y) + dy;
                        if (px >= 0 && px < size && py >= 0 && py < size && dx * dx + dy * dy <= 5)
                        {
                            pixels[py * size + px] = new Color32(255, 255, 255, 255);
                        }
                    }
                }
            }

            // Streaks at three heights (y from bottom); each ends in a small curl.
            float[] heights = { 46, 32, 18 };
            float[] lengths = { 40, 50, 32 };
            for (int s = 0; s < 3; s++)
            {
                float y = heights[s], start = 8, end = start + lengths[s];
                for (float x = start; x <= end; x += 0.5f)
                {
                    Dot(x, y);
                }

                for (float a = -Mathf.PI / 2; a <= Mathf.PI; a += 0.05f)
                {
                    Dot(end + 5 * Mathf.Cos(a), y + 5 + 5 * Mathf.Sin(a));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            database.AddResource(IconPath, Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f)));
        }

        private static string WindText()
        {
            if (!TryGetWind(out _, out _, out var wind))
            {
                return "-";
            }

            if (wind.HorizontalSpeed < 0.05)
            {
                return "Calm";
            }

            return string.Format("{0} from {1} ({2:F0}°)", SpeedUnits.Format(wind.HorizontalSpeed), Compass.Name(wind.FromDegrees), wind.FromDegrees);
        }

        private static string RisingAirText()
        {
            if (!TryGetWind(out _, out _, out var wind))
            {
                return "-";
            }

            string hills = string.Format("{0} (hills {1:+0.0;-0.0;0.0}", SpeedUnits.FormatSigned(wind.Vertical), SpeedUnits.Convert(wind.TerrainLift));
            return WeatherSettings.Instance.Thermals.Value > 0 ? hills + string.Format(", thermals {0:+0.0;-0.0;0.0})", SpeedUnits.Convert(wind.Thermal)) : hills + ")";
        }

        private static string SlopeText()
        {
            if (!TryGetWind(out _, out _, out var wind))
            {
                return "-";
            }

            return string.Format("{0:+0;-0;0} % {1}", wind.Slope * 100, wind.Slope >= 0 ? "uphill" : "downhill");
        }

        private static string GroundSpeedText()
        {
            var craft = Game.Instance?.FlightScene?.CraftNode;
            return craft == null ? "-" : SpeedUnits.Format(craft.SurfaceVelocity.magnitude);
        }

        private static string AirSpeedText()
        {
            if (!TryGetWind(out var craft, out var planet, out var wind))
            {
                return "-";
            }

            // SurfaceVelocity is in surface coordinates; the wind is in planet coordinates.
            double airSpeed = (craft.SurfaceVelocity - planet.PlanetVectorToSurfaceVector(wind.Velocity)).magnitude;
            return SpeedUnits.Format(airSpeed);
        }

        private static bool TryGetWind(out ModApi.Craft.ICraftNode craft, out IPlanetNode planet, out WindSample wind)
        {
            craft = Game.Instance?.FlightScene?.CraftNode;
            planet = craft?.Parent as IPlanetNode;
            wind = planet != null ? CraftWind.Get(craft) : WindSample.Calm;
            return planet != null;
        }
    }
}
