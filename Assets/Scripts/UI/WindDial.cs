namespace Weather
{
    using System;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;
    using UnityEngine.UI;

    /// <summary>
    /// Wind indicator in the top-right corner (user; preview Drafts/WindTriangleFull.png): a top-down dial, craft heading up,
    /// a grey triangle pointing where the wind at the craft blows to, the speed below; left of it a rising / sinking air gauge.
    /// Below Juno's time bar and left of its side toolbar (user: it sat over the UI). Flat UI shapes on a screen-overlay
    /// canvas: no camera (the earlier 3D arrow's own camera cost fps, user). Advanced Settings / Vind panel "Wind indicator".
    /// </summary>
    public static class WindDial
    {
        private static GameObject _root;
        private static RectTransform _needle;
        private static Graphic _needleGraphic;
        private static Text _label;
        private static DialVario _vario;
        private static float _vertical = float.NaN;   // smoothed rising (+) / sinking (-) air, m/s
        private static float _angle = float.NaN;   // smoothed screen angle, degrees clockwise from up
        private static bool _failed;

        /// <summary>Every frame in flight.</summary>
        public static void Update()
        {
            if (_failed)
            {
                return;
            }

            try
            {
                var craft = Game.Instance?.FlightScene?.CraftNode;
                bool show = WeatherSettings.Instance.WindDial.Value == 1 && WeatherSettings.Instance.WindOn && craft?.Parent is IPlanetNode;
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

                var wind = CraftWind.Get(craft);
                bool calm = wind.HorizontalSpeed < 0.05;
                _needleGraphic.enabled = !calm;
                float up = (float)wind.Vertical;
                _vertical = float.IsNaN(_vertical) ? up : _vertical + (up - _vertical) * (1 - Mathf.Exp(-Time.unscaledDeltaTime / 0.5f));
                _vario.SetValue(Mathf.Clamp(_vertical / 3, -1, 1));   // full length at 3 m/s
                // Two lines under the dial: horizontal wind, then rising / sinking air.
                _label.text = (calm ? "Calm" : SpeedUnits.Format(wind.HorizontalSpeed)) + "\n"
                    + (Mathf.Abs(_vertical) < 0.05f ? "level" : (_vertical > 0 ? "\u2191 " : "\u2193 ") + SpeedUnits.Format(Mathf.Abs(_vertical)));
                if (!calm)
                {
                    double heading = craft.CraftScript.FlightData.Heading;
                    float target = (float)(wind.FromDegrees + 180 - heading);
                    // Smoothed over ~0.3 s: gusts and turbulence would make it twitch.
                    _angle = float.IsNaN(_angle) ? target : _angle + Mathf.DeltaAngle(_angle, target) * (1 - Mathf.Exp(-Time.unscaledDeltaTime / 0.3f));
                    _needle.localEulerAngles = new Vector3(0, 0, -_angle);   // UI rotation is counterclockwise
                }
            }
            catch (Exception e)
            {
                _failed = true;
                Clear();
                Debug.LogError(Mod.LogPrefix + "Wind indicator disabled after an error: " + e);
            }
        }

        /// <summary>Removes the indicator (leaving the flight scene).</summary>
        public static void Clear()
        {
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
            }

            _root = null;
            _needle = null;
            _needleGraphic = null;
            _label = null;
            _vario = null;
            _angle = float.NaN;
            _vertical = float.NaN;
        }

        private static void Build()
        {
            _root = new GameObject("Vind wind indicator");
            var canvas = _root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -100; // below Juno's own UI canvases (menus, panels), still above the 3D view
            var scaler = _root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;

            const float size = 96;
            var dial = new GameObject("Dial", typeof(RectTransform)).GetComponent<RectTransform>();
            dial.SetParent(_root.transform, false);
            dial.anchorMin = dial.anchorMax = new Vector2(0, 1);
            dial.pivot = new Vector2(0, 1);
            dial.sizeDelta = new Vector2(size, size);
            dial.anchoredPosition = new Vector2(84, -96);   // top left, mirror of the old top-right spot (clear of the time bar)
            var face = dial.gameObject.AddComponent<DialFace>();
            face.raycastTarget = false;

            _needle = new GameObject("Needle", typeof(RectTransform)).GetComponent<RectTransform>();
            _needle.SetParent(dial, false);
            _needle.anchorMin = _needle.anchorMax = new Vector2(0.5f, 0.5f);
            _needle.sizeDelta = new Vector2(size, size);
            var needle = _needle.gameObject.AddComponent<DialNeedle>();
            needle.raycastTarget = false;
            _needleGraphic = needle;

            var labelRect = new GameObject("Speed", typeof(RectTransform)).GetComponent<RectTransform>();
            labelRect.SetParent(dial, false);
            labelRect.anchorMin = labelRect.anchorMax = new Vector2(0.5f, 0);
            labelRect.pivot = new Vector2(0.5f, 1);
            labelRect.sizeDelta = new Vector2(140, 40);
            labelRect.anchoredPosition = new Vector2(0, -4);
            _label = labelRect.gameObject.AddComponent<Text>();
            _label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _label.fontSize = 15;
            _label.fontStyle = FontStyle.Bold;
            _label.alignment = TextAnchor.UpperCenter;
            _label.color = new Color(0.96f, 0.97f, 0.99f, 0.95f);
            _label.raycastTarget = false;
            var shadow = labelRect.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, 0.6f);

            // Rising / sinking air: a thin gauge right of the dial (towards the screen centre), arrow up or down from its middle.
            var varioRect = new GameObject("Vario", typeof(RectTransform)).GetComponent<RectTransform>();
            varioRect.SetParent(dial, false);
            varioRect.anchorMin = varioRect.anchorMax = new Vector2(1, 0.5f);
            varioRect.pivot = new Vector2(0, 0.5f);
            varioRect.sizeDelta = new Vector2(16, size);
            varioRect.anchoredPosition = new Vector2(8, 0);
            _vario = varioRect.gameObject.AddComponent<DialVario>();
            _vario.raycastTarget = false;

        }

        private static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int i = vh.currentVertCount;
            vh.AddVert(a, color, Vector2.zero);
            vh.AddVert(b, color, Vector2.zero);
            vh.AddVert(c, color, Vector2.zero);
            vh.AddVert(d, color, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }

        private static void Triangle(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Color32 color)
        {
            int i = vh.currentVertCount;
            vh.AddVert(a, color, Vector2.zero);
            vh.AddVert(b, color, Vector2.zero);
            vh.AddVert(c, color, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
        }

        private static Vector2 Polar(float r, float degreesFromUp) =>
            new Vector2(r * Mathf.Sin(degreesFromUp * Mathf.Deg2Rad), r * Mathf.Cos(degreesFromUp * Mathf.Deg2Rad));

        /// <summary>See-through disc with a dashed white ring.</summary>
        private sealed class DialFace : Graphic
        {
            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                float r = rectTransform.rect.width / 2;
                var center = rectTransform.rect.center;
                const int segments = 64;
                var fill = new Color32(15, 20, 28, 90);
                for (int s = 0; s < segments; s++)
                {
                    Triangle(vh, center, center + Polar(r, 360f * s / segments), center + Polar(r, 360f * (s + 1) / segments), fill);
                }

                const int dashes = 28;
                var ink = new Color32(245, 248, 252, 215);
                float inner = r - 2.2f;
                for (int d = 0; d < dashes; d++)
                {
                    float a0 = 360f * d / dashes, a1 = a0 + 360f / dashes * 0.55f;
                    Quad(vh, center + Polar(inner, a0), center + Polar(r, a0), center + Polar(r, a1), center + Polar(inner, a1), ink);
                }
            }
        }

        /// <summary>Thin rising / sinking air gauge: a faint centre line, a grey arrow up or down from the middle (length = value).</summary>
        private sealed class DialVario : Graphic
        {
            private float _value;

            public void SetValue(float value)
            {
                value = Mathf.Round(value * 40) / 40;   // redraw only on visible changes
                if (value != _value)
                {
                    _value = value;
                    SetVerticesDirty();
                }
            }

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                var rect = rectTransform.rect;
                var center = rect.center;
                float half = rect.height / 2, w = rect.width / 2;
                Quad(vh, center + new Vector2(-1, -half), center + new Vector2(-1, half), center + new Vector2(1, half), center + new Vector2(1, -half), new Color32(245, 248, 252, 70));
                Quad(vh, center + new Vector2(-w * 0.6f, -1), center + new Vector2(-w * 0.6f, 1), center + new Vector2(w * 0.6f, 1), center + new Vector2(w * 0.6f, -1), new Color32(245, 248, 252, 200));
                if (Mathf.Abs(_value) < 0.02f)
                {
                    return;
                }

                float len = _value * half * 0.95f, head = Mathf.Sign(_value) * Mathf.Min(Mathf.Abs(len), w * 1.1f);
                var edge = new Color32(20, 25, 35, 150);
                var grey = new Color32(165, 168, 172, 235);
                Quad(vh, center + new Vector2(-3, 0), center + new Vector2(-3, len - head), center + new Vector2(3, len - head), center + new Vector2(3, 0), grey);
                Triangle(vh, center + new Vector2(0, len + Mathf.Sign(len) * 1.5f), center + new Vector2(-w - 1.5f, len - head), center + new Vector2(w + 1.5f, len - head), edge);
                Triangle(vh, center + new Vector2(0, len), center + new Vector2(-w, len - head), center + new Vector2(w, len - head), grey);
            }
        }

        /// <summary>Grey triangle across the dial with a thin dark edge; points up before rotation.</summary>
        private sealed class DialNeedle : Graphic
        {
            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                float r = rectTransform.rect.width / 2;
                var center = rectTransform.rect.center;
                Vector2 tip = center + new Vector2(0, 0.95f * r), left = center + new Vector2(-0.3f * r, -0.85f * r), right = center + new Vector2(0.3f * r, -0.85f * r);
                var middle = (tip + left + right) / 3;
                Triangle(vh, middle + (tip - middle) * 1.07f, middle + (left - middle) * 1.07f, middle + (right - middle) * 1.07f, new Color32(20, 25, 35, 150));
                Triangle(vh, tip, left, right, new Color32(165, 168, 172, 235));
            }
        }
    }
}
