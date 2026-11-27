namespace Weather
{
    using System;
    using System.Collections.Generic;
    using HarmonyLib;
    using UnityEngine;

    /// <summary>
    /// Puts the most recently opened side panel (Wind, Flight Info, Volken, part inspectors…) on top.
    /// Juno only shows/hides panels (SetActive) and never reorders them, so the oldest-created stays underneath.
    /// Watches the panels' shared parent and moves a panel to the front when it turns visible.
    /// </summary>
    public static class PanelOrder
    {
        private static readonly Type PanelType = AccessTools.TypeByName("Assets.Scripts.Ui.Inspector.InspectorPanelScript");
        private static readonly Dictionary<int, bool> WasVisible = new Dictionary<int, bool>();
        private static Transform _container;

        /// <summary>Starts watching the parent that holds <paramref name="panel"/> and its sibling panels.</summary>
        public static void Watch(Transform panel)
        {
            if (panel != null && panel.parent != null && panel.parent != _container)
            {
                _container = panel.parent;
                WasVisible.Clear();
            }
        }

        /// <summary>Call once per frame. Cheap: a handful of child objects.</summary>
        public static void Update()
        {
            if (_container == null || PanelType == null)
            {
                return;
            }

            for (int i = 0; i < _container.childCount; i++)
            {
                var child = _container.GetChild(i);
                if (child.GetComponent(PanelType) == null)
                {
                    continue;
                }

                int id = child.GetInstanceID();
                bool visible = child.gameObject.activeSelf;
                if (visible && WasVisible.TryGetValue(id, out bool before) && !before)
                {
                    child.SetAsLastSibling();
                    WasVisible[id] = true;
                    return; // Order changed; continue next frame.
                }

                WasVisible[id] = visible;
            }
        }

        /// <summary>Forgets everything (leaving the flight scene; the panels are destroyed).</summary>
        public static void Forget()
        {
            _container = null;
            WasVisible.Clear();
        }
    }
}
