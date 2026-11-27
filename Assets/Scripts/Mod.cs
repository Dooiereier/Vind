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
                var runner = new GameObject("WeatherRunner");
                runner.AddComponent<Weather.WeatherRunner>();
                UnityEngine.Object.DontDestroyOnLoad(runner);
                Debug.Log(LogPrefix + "Loaded, version " + this.ModInfo.Version + ". Harmony ready.");
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + "Failed to start: " + e);
            }
        }
    }
}
