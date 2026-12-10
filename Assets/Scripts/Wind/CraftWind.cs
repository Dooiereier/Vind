namespace Weather
{
    using System;
    using System.Collections.Generic;
    using ModApi.Craft;
    using ModApi.Flight.Sim;
    using UnityEngine;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// The wind one craft actually feels: <see cref="WindModel.WindAt"/> × strength setting, with hill lift
    /// smoothed over about a second, plus <see cref="Thermals"/> when on. Also applies on the ground; the low-level calm keeps it gentle there.
    /// One mean wind per craft per physics step; turbulence on top is sampled per part via <see cref="GustAt"/>.
    /// </summary>
    public static class CraftWind
    {
        private const double LiftSmoothTime = 1.0;  // Seconds; stops jolts when the slope under the craft changes.
        private const double TurbulenceChangeTime = 4.0; // Seconds for the turbulence pattern to change by one unit (on top of drifting with the wind).
        private const float LocalWeatherRefresh = 0.5f;  // Seconds between asking the linked weather source (Volken).
        private const double LocalWeatherSmoothTime = 3.0; // Seconds; flying into a storm region builds the gusts up, no jump.
        private const double LeanSmoothTime = 20.0; // Seconds; thermal columns lean with the steady wind, not with each gust.

        private static readonly Dictionary<ICraftNode, State> States = new Dictionary<ICraftNode, State>();

        /// <summary>The craft's wind (smoothed, scaled); used both for the force and the display. Computes at most once per physics step.</summary>
        public static WindSample Get(ICraftNode craft) => WeatherSettings.Instance.WindOn ? Update(craft)?.Result ?? WindSample.Calm : WindSample.Calm;   // wind effects off: calm

        /// <summary>Smoothed local-weather factors at the craft (1, 1 without a linked weather source).</summary>
        public static LocalWeather.Factors LocalFactors(ICraftNode craft) => Update(craft)?.Local ?? LocalWeather.Factors.None;

        private static State Update(ICraftNode craft)
        {
            var planet = craft?.Parent as IPlanetNode;
            if (planet == null || Game.Instance?.FlightScene == null)
            {
                return null;
            }

            if (!States.TryGetValue(craft, out var state))
            {
                state = new State { LastStep = -1, LocalAsked = -1, Local = LocalWeather.Factors.None };
                States[craft] = state;
            }

            float step = Time.fixedTime;
            if (state.LastStep == step)
            {
                return state;
            }

            double dt = state.LastStep < 0 ? 0 : Math.Min(0.5, step - state.LastStep);
            state.LastStep = step;

            double time = Game.Instance.FlightScene.FlightState.Time;
            double agl = Math.Max(0, craft.AltitudeAgl);
            var settings = WeatherSettings.Instance;
            UpdateLocal(state, planet, craft.Position, time, step, dt);

            // Gusts and squalls follow the low turbulence in use (slider in the preset area, regional level outside): none at Off.
            double lowTurbulence = state.Local.LowTurbulence(Turbulence.Factor(settings.LowTurbulence.Value));
            double gustScale = Turbulence.GustScale(lowTurbulence);
            var raw = WindModel.WindAt(
                planet, craft.Position, time, agl, settings.SurfaceWindSpeed.Value, settings.HighAltitudeWindSpeed.Value, settings.WindDirection.Value,
                lowTurbulence, Turbulence.Factor(settings.HighTurbulence.Value), state.Local.Gusts * gustScale, state.Local.Squall * Math.Min(1, gustScale));

            // Smooth the hill lift; the rest of the wind is already smooth.
            state.SmoothedLift = dt <= 0 ? raw.TerrainLift : Approach(state.SmoothedLift, raw.TerrainLift, dt, LiftSmoothTime);

            // Turbulence pattern drifts with the wind and slowly changes (one pattern unit per TurbulenceChangeTime).
            state.Planet = planet;
            state.Seed = WindModel.PlanetSeed(planet.PlanetData.Name);
            state.TurbulenceDrift += planet.PlanetVectorToSurfaceVector(raw.Velocity) * dt;
            state.TurbulencePhase += dt / TurbulenceChangeTime;

            // Thermals add on top, not smoothed (already smooth in space). Off: nothing runs (Thermals.Sample returns at once too).
            double thermal = 0, thermalSigma = 0;
            if (settings.Thermals.Value > 0)
            {
                Vector3d air = planet.PlanetVectorToSurfaceVector(raw.Velocity);
                state.LeanWind = dt <= 0 || !state.LeanSet ? air : state.LeanWind + (air - state.LeanWind) * (1 - Math.Exp(-dt / LeanSmoothTime));
                state.LeanSet = true;
                Thermals.Sample(planet, craft.Position, time, settings.SurfaceWindSpeed.Value, state.Local.Thermal, state.LeanWind, gustScale, out thermal, out thermalSigma);
            }
            else
            {
                state.LeanSet = false;
            }

            Vector3d up = craft.Position.normalized;
            double liftChange = state.SmoothedLift - raw.TerrainLift;
            state.Result = new WindSample
            {
                Velocity = raw.Velocity + up * (liftChange + thermal),
                HorizontalSpeed = raw.HorizontalSpeed,
                FromDegrees = raw.FromDegrees,
                Vertical = raw.Vertical + liftChange + thermal,
                TerrainLift = state.SmoothedLift,
                Thermal = thermal,
                Slope = raw.Slope,
                TurbulenceSigma = raw.TurbulenceSigma + thermalSigma,
                TurbulenceLowWeight = raw.TurbulenceLowWeight,
            };
            return state;
        }

        /// <summary>
        /// Turbulent air motion (planet coordinates, m/s) at a point on or near <paramref name="craft"/>, on top of <see cref="Get"/>.
        /// Uses the craft's state from this physics step; zero when turbulence is off.
        /// </summary>
        public static Vector3d GustAt(ICraftNode craft, Vector3d planetPosition)
        {
            var state = Update(craft);
            if (state == null || state.Result.TurbulenceSigma <= 0)
            {
                return Vector3d.zero;
            }

            var planet = state.Planet;
            Vector3d surface = planet.PlanetVectorToSurfaceVector(planetPosition);
            Vector3d gust = Turbulence.At(
                surface, surface.normalized, state.TurbulenceDrift, state.TurbulencePhase,
                state.Result.TurbulenceSigma, state.Result.TurbulenceLowWeight, state.Seed);
            return planet.SurfaceVectorToPlanetVector(gust);
        }

        /// <summary>Drops state for craft that no longer exist. Call now and then (cheap).</summary>
        public static void Cleanup()
        {
            List<ICraftNode> dead = null;
            foreach (var craft in States.Keys)
            {
                if (craft == null || craft.IsDestroyed)
                {
                    (dead ?? (dead = new List<ICraftNode>())).Add(craft);
                }
            }

            if (dead != null)
            {
                foreach (var craft in dead)
                {
                    States.Remove(craft);
                }
            }
        }

        /// <summary>Forgets every craft and the thermal caches (on leaving the flight scene).</summary>
        public static void Clear()
        {
            States.Clear();
            Thermals.Clear();
        }

        /// <summary>Asks the linked weather source now and then; eases the factors toward its answer.</summary>
        private static void UpdateLocal(State state, IPlanetNode planet, Vector3d position, double time, float step, double dt)
        {
            if (!LocalWeather.Active)
            {
                state.Local = state.LocalTarget = LocalWeather.Factors.None;
                return;
            }

            bool first = state.LocalAsked < 0 || state.Planet != planet;
            if (first || step - state.LocalAsked >= LocalWeatherRefresh || step < state.LocalAsked)
            {
                state.LocalTarget = LocalWeather.At(planet, position, time);
                state.LocalAsked = step;
            }

            if (first || dt <= 0)
            {
                state.Local = state.LocalTarget;
                return;
            }

            state.Local.Gusts = Approach(state.Local.Gusts, state.LocalTarget.Gusts, dt, LocalWeatherSmoothTime);
            state.Local.Turbulence = Approach(state.Local.Turbulence, state.LocalTarget.Turbulence, dt, LocalWeatherSmoothTime);
            state.Local.Squall = Approach(state.Local.Squall, state.LocalTarget.Squall, dt, LocalWeatherSmoothTime);
            state.Local.PresetArea = Approach(state.Local.PresetArea, state.LocalTarget.PresetArea, dt, LocalWeatherSmoothTime);
            state.Local.Thermal = Approach(state.Local.Thermal, state.LocalTarget.Thermal, dt, LocalWeatherSmoothTime);
            state.Local.Look = state.LocalTarget.Look;
        }

        /// <summary>Exponential approach of <paramref name="value"/> toward <paramref name="target"/> with time constant <paramref name="tau"/>.</summary>
        private static double Approach(double value, double target, double dt, double tau) => target + (value - target) * Math.Exp(-dt / tau);

        private class State
        {
            public float LastStep;
            public double SmoothedLift;
            public WindSample Result;
            public IPlanetNode Planet;
            public int Seed;
            public Vector3d TurbulenceDrift;
            public double TurbulencePhase;
            public float LocalAsked;
            public LocalWeather.Factors Local;
            public LocalWeather.Factors LocalTarget;
            public Vector3d LeanWind;
            public bool LeanSet;
        }
    }
}
