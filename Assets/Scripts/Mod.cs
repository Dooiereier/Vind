namespace Assets.Scripts
{
    using System;
    using HarmonyLib;
    using UnityEngine;

    /// <summary>
    /// Entry point of the Vind (wind) mod, shown as "Vind" in game; code names stay "Weather" (Volken's link and stored settings use them): settings, wind patches and the in-flight <see cref="Weather.WeatherRunner"/>.
    /// </summary>
    public class Mod : ModApi.Mods.GameMod
    {
        public const string LogPrefix = "[Vind] ";

        private const string HarmonyId = "com.Dooiereier.Weather";

        private Mod() : base()
        {
        }

        public static Mod Instance { get; } = GetModInstance<Mod>();

        public override void OnModLoaded()
        {
            base.OnModLoaded();
            try
            {
                var harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(Mod).Assembly); // Toolbar button click (Weather.NavPanelPatch).
                Weather.WindPatches.Apply(harmony);
                Weather.IasSpeedPatch.Apply(harmony);
                Weather.WhitecapLayer.Apply(harmony);
                Weather.ReflectionPlane.Apply(harmony);
                Weather.BoatWaves.Apply(harmony);
                var runner = new GameObject("WeatherRunner");
                runner.AddComponent<Weather.WeatherRunner>();
                UnityEngine.Object.DontDestroyOnLoad(runner);
                // Sea frame-time bench (Weather.WaterBenchmark): VindBench (quality levels and Off), VindBenchAll (also parts), VindBenchRun <spot> <seconds> <rounds>, VindBenchStop.
                Assets.Packages.DevConsole.DevConsoleApi.RegisterCommand<string>("VindBench", () => Weather.WaterBenchmark.Start("unnamed", 10, 3, false));
                Assets.Packages.DevConsole.DevConsoleApi.RegisterCommand<string>("VindBenchAll", () => Weather.WaterBenchmark.Start("unnamed", 10, 3, true));
                Assets.Packages.DevConsole.DevConsoleApi.RegisterCommand<string, int, int, string>("VindBenchRun",
                    (spot, seconds, rounds) => Weather.WaterBenchmark.Start(spot, seconds, rounds), "spot", "seconds", "rounds");
                Assets.Packages.DevConsole.DevConsoleApi.RegisterCommand<string>("VindBenchStop", Weather.WaterBenchmark.Stop);
                Debug.Log(LogPrefix + "Loaded, version " + this.ModInfo.Version + ". Harmony ready.");
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + "Failed to start: " + e);
            }
        }
    }
}
