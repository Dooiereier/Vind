namespace Weather
{
    using System;
    using Assets.Scripts;
    using UnityEngine;

    /// <summary>
    /// Volken's cloud-shadow map (contract v1, <see cref="WeatherApi.RegisterCloudShadowSource"/>): Vind asks for it while its water
    /// can use it and the "Dim sun reflection in cloud shadows" setting is on; the shaders dim only the sun glint by the map's R. Without Volken or
    /// with the setting off nothing is asked for and the shaders skip it (_VindCloudShadow = 0).
    /// </summary>
    public static class CloudShadowLink
    {
        private static readonly int VindCloudShadow = Shader.PropertyToID("_VindCloudShadow");
        private static Action<bool> _setWanted;
        private static string _name;
        private static bool _wanted;
        private static bool _globalOn;

        internal static void Register(Action<bool> setWanted, int version, string name) => Register(setWanted, null, version, name);

        // v1.1's sea-glint hand-over is accepted but never called: nobody guesses the glint from the finished picture any more
        // (sea-lighting reset); Volken keeps only its plain sea darkening.
        internal static void Register(Action<bool> setWanted, Action<int> glintHandled, int version, string name)
        {
            if (setWanted != null && version != 1)
            {
                Debug.LogWarning(Mod.LogPrefix + "Cloud-shadow source " + name + " has version " + version + "; Vind reads version 1 only, not linked.");
                return;
            }

            if (_setWanted != null && _wanted)
            {
                Send(false);   // the old source stops before it is replaced
            }

            _setWanted = setWanted;
            _name = string.IsNullOrEmpty(name) ? "unnamed" : name;
            _wanted = false;
            Debug.Log(Mod.LogPrefix + (setWanted == null ? "Cloud-shadow source removed." : "Cloud-shadow source registered: " + _name + "."));
        }

        /// <summary>Once per frame in flight: wanted while the setting is on and Vind draws water (sea layer or 3D water).</summary>
        public static void Update()
        {
            var s = WeatherSettings.Instance;
            bool want = _setWanted != null && s.CloudShadowWater.Value == 1 && (s.SeaOn || NearWaves.Quality > 0);
            if (want != _wanted)
            {
                _wanted = want;
                Send(want);
            }

            SetGlobal(want);
        }

        /// <summary>Leaving flight: stop the source and switch the shaders' use off.</summary>
        public static void Clear()
        {
            if (_wanted)
            {
                _wanted = false;
                Send(false);
            }

            SetGlobal(false);
        }

        private static void SetGlobal(bool on)
        {
            if (on != _globalOn)
            {
                _globalOn = on;
                Shader.SetGlobalFloat(VindCloudShadow, on ? 1 : 0);
            }
        }

        private static void Send(bool wanted)
        {
            try
            {
                _setWanted?.Invoke(wanted);
            }
            catch (Exception e)
            {
                Debug.LogError(Mod.LogPrefix + "Cloud-shadow source " + _name + " failed; link dropped: " + e);
                _setWanted = null;
                _wanted = false;
            }
        }
    }
}
