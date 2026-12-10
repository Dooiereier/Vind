namespace Weather
{
    using System;
    using Assets.Scripts;
    using UnityEngine;
    using UnityEngine.UI;

    /// <summary>
    /// Real-waves step 2 debug view (Stock water "Live wave heights (debug)"): the two live-wave height maps as grey pictures
    /// (mid grey = sea level) on the left of the screen, with their significant heights, the swell's Gerstner height and the
    /// heights under the camera. Needs Live waves on. Screen-overlay UI, no camera.
    /// </summary>
    public static class LiveWaveDebug
    {
        private static GameObject _root;
        private static RawImage _fine, _medium;
        private static Text _text;
        private static float _nextText;
        private static bool _failed;

        public static void Update()
        {
            if (_failed)
            {
                return;
            }

            try
            {
                bool show = WeatherSettings.Instance.LiveWaveDebug.Value == 1;
                if (!show)
                {
                    if (_root != null && _root.activeSelf)
                    {
                        _root.SetActive(false);
                    }

                    return;
                }

                if (_root == null)
                {
                    Build();
                }

                if (!_root.activeSelf)
                {
                    _root.SetActive(true);
                }

                _fine.texture = LiveWaves.HeightView(0);
                _medium.texture = LiveWaves.HeightView(1);
                if (Time.unscaledTime < _nextText)
                {
                    return;
                }

                _nextText = Time.unscaledTime + 0.25f;
                if (!LiveWaves.Active)
                {
                    _text.text = "Live wave heights (debug)\nSwitch Live waves (test) on.";
                    return;
                }

                float u = WeatherSettings.Instance.SurfaceWindSpeed.Value;
                var cam = Camera.main;
                Vector2 xy = cam != null ? (Vector2)WhitecapLayer.ToAnchor.MultiplyPoint3x4(cam.transform.position) : Vector2.zero;
                float wind = LiveWaves.HeightAt(0, xy) + LiveWaves.HeightAt(1, xy);
                var swell = SwellWaves.Displacement(xy, (float)(Time.timeSinceLevelLoad % 100000));
                _text.text = "Live wave heights (debug)"
                    + "\nFine tile " + LiveWaves.Length(0).ToString("0") + " m: Hs " + LiveWaves.Hs(0).ToString("0.00") + " m, sideways up to " + LiveWaves.MaxShift(0).ToString("0.00") + " m"
                    + "\nMedium tile " + LiveWaves.Length(1).ToString("0") + " m: Hs " + LiveWaves.Hs(1).ToString("0.00") + " m, sideways up to " + LiveWaves.MaxShift(1).ToString("0.00") + " m"
                    + WindSeaLine(u)
                    + "\nSwell (3 Gerstner waves, " + WeatherSettings.Instance.SwellLengthNow.ToString("0") + " m): Hs " + SwellWaves.Hs.ToString("0.00") + " m"
                    + "\nUnder the camera: wind waves " + wind.ToString("+0.00;-0.00") + " m, swell " + swell.y.ToString("+0.00;-0.00") + " m";
            }
            catch (Exception e)
            {
                _failed = true;
                Clear();
                Debug.LogError(Mod.LogPrefix + "Live wave debug view disabled after an error: " + e);
            }
        }

        public static void Clear()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
            }

            _root = null;
            _fine = _medium = null;
            _text = null;
        }

        private static void Build()
        {
            _root = new GameObject("Vind live wave debug");
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;

            var panel = new GameObject("Panel", typeof(RectTransform)).GetComponent<RectTransform>();
            panel.SetParent(_root.transform, false);
            panel.anchorMin = panel.anchorMax = new Vector2(0, 0.5f);
            panel.pivot = new Vector2(0, 0.5f);
            panel.sizeDelta = new Vector2(420, 300);
            panel.anchoredPosition = new Vector2(20, 0);
            var bg = panel.gameObject.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.11f, 0.8f);
            bg.raycastTarget = false;

            _fine = Picture(panel, new Vector2(12, -12));
            _medium = Picture(panel, new Vector2(216, -12));

            var textRect = new GameObject("Text", typeof(RectTransform)).GetComponent<RectTransform>();
            textRect.SetParent(panel, false);
            textRect.anchorMin = new Vector2(0, 0);
            textRect.anchorMax = new Vector2(1, 0);
            textRect.pivot = new Vector2(0, 0);
            textRect.sizeDelta = new Vector2(-24, 100);
            textRect.anchoredPosition = new Vector2(12, 8);
            _text = textRect.gameObject.AddComponent<Text>();
            _text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _text.fontSize = 13;
            _text.color = new Color(0.92f, 0.94f, 0.97f, 1);
            _text.alignment = TextAnchor.LowerLeft;
            _text.raycastTarget = false;
        }

        private static RawImage Picture(RectTransform panel, Vector2 position)
        {
            var rect = new GameObject("Heights", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(panel, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.sizeDelta = new Vector2(192, 170);
            rect.anchoredPosition = position;
            var image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        // The growth law at the camera (WindSea): wave wind, fetch, peak length and speed, height.
        private static string WindSeaLine(float wind)
        {
            float u = NearWaves.WaveWind(wind, NearWaves.WaveMinWind), fetch = NearWaves.WaveFetch;
            float a = WindSea.Age(u, fetch, wind);
            return "\nWind sea at " + u.ToString("0.0") + " m/s, fetch " + (fetch >= 1e6f ? "open sea" : (fetch / 1000).ToString("0.0") + " km")
                + ": peak " + WindSea.PeakLength(u, fetch, wind).ToString("0.0") + " m at " + (a * u).ToString("0.0") + " m/s, Hs about " + WindSea.Hs(u, fetch, wind).ToString("0.00") + " m";
        }
    }
}
