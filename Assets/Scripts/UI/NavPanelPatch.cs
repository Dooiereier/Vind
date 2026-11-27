namespace Weather
{
    using System;
    using Assets.Scripts;
    using Assets.Scripts.Flight.UI;
    using HarmonyLib;
    using UnityEngine;

    /// <summary>Hooks the Wind toolbar button's click after the flight toolbar is (re)built. Same approach as Volken.</summary>
    [HarmonyPatch(typeof(NavPanelController), "LayoutRebuilt")]
    internal static class NavPanelPatch
    {
        private static void Postfix(NavPanelController __instance)
        {
            try
            {
                __instance.xmlLayout.GetElementById(WindPanel.ButtonId)?.AddOnClickEvent(WindPanel.Toggle, true);
            }
            catch (Exception e)
            {
                Debug.LogWarning(Mod.LogPrefix + "Could not hook the Wind button: " + e.Message);
            }
        }
    }
}
