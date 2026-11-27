namespace Weather
{
    using System;
    using System.Reflection;
    using Assets.Scripts;
    using HarmonyLib;
    using ModApi.Flight.Sim;
    using ModApi.Flight.UI;
    using UnityEngine;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// Adds an IAS (indicated airspeed) stop to the speed box under the navball: clicking its label cycles
    /// Surface → Orbit → (Target) → IAS → Surface. The navball itself stays in Surface mode while IAS shows.
    /// Juno's mode enum has no IAS value, so this keeps its own flag and overwrites the box's two texts.
    /// The number is also shown in the chosen speed unit (<see cref="SpeedUnits"/>) in every mode.
    /// </summary>
    public static class IasSpeedPatch
    {
        private const string ControllerType = "Assets.Scripts.Flight.UI.FlightSceneUiController";

        private static bool _iasMode;
        private static NavSphereVelocityMode _modeBeforeClick;
        private static bool _wasIasBeforeClick;
        private static PropertyInfo _textProperty;
        private static int _lastUnit;

        public static void Apply(Harmony harmony)
        {
            try
            {
                var type = AccessTools.TypeByName(ControllerType);
                var click = type == null ? null : AccessTools.Method(type, "OnSpeedTypeClicked");
                var update = type == null ? null : AccessTools.Method(type, "Update");
                if (click == null || update == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "IAS speed mode skipped: speed box code not found.");
                    return;
                }

                harmony.Patch(click, prefix: new HarmonyMethod(typeof(IasSpeedPatch), nameof(ClickPrefix)), postfix: new HarmonyMethod(typeof(IasSpeedPatch), nameof(ClickPostfix)));
                harmony.Patch(update, postfix: new HarmonyMethod(typeof(IasSpeedPatch), nameof(UpdatePostfix)));
                Debug.Log(Mod.LogPrefix + "IAS speed mode added.");
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "IAS speed mode failed: " + e);
            }
        }

        /// <summary>Indicated airspeed of the player's craft, m/s: air speed × √(air density ÷ the planet's surface air density).</summary>
        public static double IndicatedAirspeed()
        {
            var craft = Game.Instance?.FlightScene?.CraftNode;
            var planet = craft?.Parent as IPlanetNode;
            var craftScript = craft?.CraftScript;
            if (planet == null || craftScript == null)
            {
                return 0;
            }

            var sample = craftScript.AtmosphereSample;
            if (sample.SurfaceAirDensity <= 0 || sample.AirDensity <= 0)
            {
                return 0;
            }

            var wind = CraftWind.Get(craft);
            double trueAirspeed = (craft.SurfaceVelocity - planet.PlanetVectorToSurfaceVector(wind.Velocity)).magnitude;
            return trueAirspeed * Math.Sqrt(sample.AirDensity / sample.SurfaceAirDensity);
        }

        /// <summary>Leaving IAS: go back to Surface ourselves. Otherwise remember the mode so the postfix can spot the wrap to Surface.</summary>
        private static bool ClickPrefix(object __instance)
        {
            var navSphere = Traverse.Create(__instance).Field("_navSphere").GetValue<INavSphere>();
            if (navSphere == null)
            {
                return true;
            }

            _wasIasBeforeClick = _iasMode;
            if (_iasMode)
            {
                _iasMode = false;
                navSphere.VelocityMode = NavSphereVelocityMode.Surface;
                ForceLabelRebuild(__instance);
                return false;
            }

            _modeBeforeClick = navSphere.VelocityMode;
            return true;
        }

        /// <summary>The game wrapped back to Surface (from Orbit or Target): show IAS instead.</summary>
        private static void ClickPostfix(object __instance)
        {
            var navSphere = Traverse.Create(__instance).Field("_navSphere").GetValue<INavSphere>();
            if (navSphere == null || _wasIasBeforeClick)
            {
                return;
            }

            if (_modeBeforeClick != NavSphereVelocityMode.Surface && navSphere.VelocityMode == NavSphereVelocityMode.Surface)
            {
                _iasMode = true;
            }
        }

        /// <summary>After the game updates the speed box: show IAS while in IAS mode; otherwise add an "I" to the mode letters.</summary>
        private static void UpdatePostfix(object __instance)
        {
            try
            {
                var traverse = Traverse.Create(__instance);
                var navSphere = traverse.Field("_navSphere").GetValue<INavSphere>();
                var speedText = traverse.Field("_speedText").GetValue<object>();
                var typeText = traverse.Field("_speedTypeText").GetValue<object>();
                if (navSphere == null || speedText == null || typeText == null)
                {
                    return;
                }

                if (_iasMode && navSphere.VelocityMode != NavSphereVelocityMode.Surface)
                {
                    _iasMode = false; // Something else (e.g. a new target) changed the mode.
                    ForceLabelRebuild(__instance);
                    return;
                }

                if (_iasMode)
                {
                    string color = traverse.Field("_colorIndicator").GetValue<string>();
                    string surface = ModApi.Locale.GetString("Flight.NavSphere.VelocityMode.Surface.Initial");
                    string orbit = ModApi.Locale.GetString("Flight.NavSphere.VelocityMode.Orbit.Initial");
                    string target = navSphere.Target != null ? " " + ModApi.Locale.GetString("Flight.NavSphere.VelocityMode.Target.Initial") : string.Empty;
                    SetText(typeText, surface + " " + orbit + target + " <b><color=" + color + ">IAS</color></b>");
                    SetText(speedText, BoxSpeed(IndicatedAirspeed()));
                    traverse.Field("_velocity").SetValue(-1L); // Makes the game rewrite the number when IAS mode ends.
                    return;
                }

                // Other modes: the game writes m/s; rewrite in the chosen unit. Switching back to m/s makes the game redraw.
                int unit = SpeedUnits.Current;
                if (unit != 0)
                {
                    SetText(speedText, BoxSpeed(navSphere.VelocityMagnitude));
                }

                if (unit != _lastUnit)
                {
                    _lastUnit = unit;
                    traverse.Field("_velocity").SetValue(-1L);
                }

                string label = GetText(typeText);
                if (label != null && !label.EndsWith(" I", StringComparison.Ordinal))
                {
                    SetText(typeText, label + " I");
                }
            }
            catch (Exception)
            {
                // The speed box is cosmetic; never break the game's UI update over it.
            }
        }

        /// <summary>Speed in the chosen unit, styled like the game's own speed box (small unit after the number).</summary>
        private static string BoxSpeed(double metresPerSecond)
        {
            return string.Format("{0:n0}<size=60%>{1}</size>", Math.Round(SpeedUnits.Convert(metresPerSecond)), SpeedUnits.BoxName);
        }

        /// <summary>Clears the game's cached mode so it rebuilds the label text on its next update.</summary>
        private static void ForceLabelRebuild(object controller)
        {
            Traverse.Create(controller).Field("_velocityMode").SetValue(null);
            Traverse.Create(controller).Field("_velocity").SetValue(-1L);
        }

        private static void SetText(object textComponent, string value) => TextProperty(textComponent)?.SetValue(textComponent, value);

        private static string GetText(object textComponent) => TextProperty(textComponent)?.GetValue(textComponent) as string;

        private static PropertyInfo TextProperty(object textComponent) => _textProperty ?? (_textProperty = AccessTools.Property(textComponent.GetType(), "text"));
    }
}
