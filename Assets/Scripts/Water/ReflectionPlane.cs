namespace Weather
{
    using System;
    using Assets.Scripts;
    using HarmonyLib;
    using UnityEngine;

    /// <summary>
    /// Juno's sky-reflection mirror at the flat sea while Vind's 3D water is on. Juno raises the mirror by its own sine-wave
    /// height at the craft, waves Vind hides from view: near the surface the mirror passed the camera and the reflection
    /// dropped out for seconds (sea flipping pale / dark navy, user video 4). The 3D water reads the reflection at the flat
    /// sea point anyway (VindNearWaterPass.cginc), so the two now match. Juno's own value is put back when Vind's water is off.
    /// </summary>
    public static class ReflectionPlane
    {
        private static AccessTools.FieldRef<object, bool> _waves;
        private static bool _taken;   // Juno's flag was true and Vind set it false

        public static void Apply(Harmony harmony)
        {
            try
            {
                var type = AccessTools.TypeByName("Assets.Scripts.Terrain.Rendering.WaterReflectionPlaneScript");
                var method = type != null ? AccessTools.Method(type, "LateUpdate") : null;
                if (method == null || AccessTools.Field(type, "_wavesEnabled") == null)
                {
                    Debug.LogWarning(Mod.LogPrefix + "Reflection patch skipped: WaterReflectionPlaneScript not as expected.");
                    return;
                }

                _waves = AccessTools.FieldRefAccess<bool>(type, "_wavesEnabled");
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(ReflectionPlane), nameof(Prefix)));
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Reflection patch failed: " + e);
            }
        }

        private static void Prefix(object __instance)
        {
            try
            {
                if (NearWaves.On)
                {
                    if (_waves(__instance))
                    {
                        _waves(__instance) = false;   // Juno sets it again on a quality change: taken again here
                        _taken = true;
                    }
                }
                else if (_taken)
                {
                    _waves(__instance) = true;
                    _taken = false;
                }
            }
            catch (Exception)
            {
                // Never break Juno's reflection for this.
            }
        }
    }
}
