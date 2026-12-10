namespace Weather
{
    using System;
    using Assets.Scripts;
    using ModApi.Flight.Sim;
    using UnityEngine;
    using Game = ModApi.Common.Game;

    /// <summary>
    /// "Climb sound" (Drafts/thermals-plan.md §5a): beeps in rising air, an optional low tone in clearly sinking air, made in
    /// the audio thread (no sound file). It follows the air's vertical motion at the player's craft, the value of the wind
    /// dial's climb bar (<see cref="CraftWind.Get"/>.Vertical, smoothed the same way), not the craft's own climb rate.
    /// At Off there is no audio object and nothing runs.
    /// </summary>
    public sealed class Vario : MonoBehaviour
    {
        private const float Smoothing = 0.5f;      // s, as the wind dial's climb bar
        private const float DeadBand = 0.3f;       // m/s: silent between −2 and +0.3
        private const float SinkStart = -2f;       // m/s
        private const float MaxHeight = 3000;      // m above ground
        private const float Loudness = 0.25f;      // amplitude at 100 %
        private const double SinkPitch = 300, SinkLoudness = 0.5;
        private const double Attack = 0.004;       // s, no clicks at beep edges

        private static Vario _instance;
        private static bool _failed;

        private AudioSource _source;
        private float _smoothed = float.NaN;
        private double _sampleRate = 48000;

        // Written on the main thread, read in the audio thread (single floats: no tearing).
        private volatile float _climb;
        private volatile float _gain;
        private volatile bool _sinkTone;

        // Audio thread only.
        private double _tonePhase, _beepPhase, _envelope;

        /// <summary>Every frame in flight; at Off it only removes the sound object if one is left.</summary>
        public static void Tick()
        {
            float volume = WeatherSettings.Instance.ClimbSound.Value;
            if (volume <= 0 || _failed)
            {
                if (_instance != null)
                {
                    Clear();
                }

                return;
            }

            try
            {
                if (_instance == null)
                {
                    var go = new GameObject("Vind climb sound");
                    _instance = go.AddComponent<Vario>();
                    _instance.Begin();
                }

                _instance.Feed(volume);
            }
            catch (Exception e)
            {
                _failed = true;
                Clear();
                Debug.LogError(Mod.LogPrefix + "Climb sound disabled after an error: " + e);
            }
        }

        /// <summary>Removes the sound object (Off, or leaving the flight scene).</summary>
        public static void Clear()
        {
            if (_instance != null)
            {
                Destroy(_instance.gameObject);
            }

            _instance = null;
        }

        private void Begin()
        {
            _sampleRate = Math.Max(8000, AudioSettings.outputSampleRate);
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _source.spatialBlend = 0;   // plain stereo, not placed in 3D
            _source.volume = 1;
            _source.Play();             // no clip: OnAudioFilterRead makes the sound
        }

        private void Feed(float volume)
        {
            var craft = Game.Instance?.FlightScene?.CraftNode;
            bool audible = craft?.Parent is IPlanetNode && WeatherSettings.Instance.WindOn && Time.timeScale > 0 && craft.AltitudeAgl < MaxHeight;
            if (!audible)
            {
                _gain = 0;
                _smoothed = float.NaN;
                return;
            }

            float up = (float)CraftWind.Get(craft).Vertical;
            _smoothed = float.IsNaN(_smoothed) ? up : _smoothed + (up - _smoothed) * (1 - Mathf.Exp(-Time.unscaledDeltaTime / Smoothing));
            _climb = _smoothed;
            _sinkTone = WeatherSettings.Instance.SinkTone.Value == 1;
            _gain = Loudness * volume / 100f;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            float climb = _climb, gain = _gain;
            bool beeps = gain > 0 && climb > DeadBand;
            bool sink = gain > 0 && _sinkTone && climb < SinkStart;
            double pitch = beeps ? Math.Min(1500, 600 + 150 * climb) : SinkPitch;
            double beepRate = 1 + 2 * climb;
            double dt = 1 / _sampleRate;
            double follow = 1 - Math.Exp(-dt / Attack);
            for (int n = 0; n < data.Length; n += channels)
            {
                double target = 0;
                if (beeps)
                {
                    _beepPhase += beepRate * dt;
                    _beepPhase -= Math.Floor(_beepPhase);
                    target = _beepPhase < 0.5 ? 1 : 0;   // on for half of each beep period
                }
                else if (sink)
                {
                    target = SinkLoudness;
                }

                _envelope += (target - _envelope) * follow;
                _tonePhase += pitch * dt;
                _tonePhase -= Math.Floor(_tonePhase);
                float sample = (float)(Math.Sin(2 * Math.PI * _tonePhase) * _envelope * gain);
                for (int c = 0; c < channels; c++)
                {
                    data[n + c] = sample;
                }
            }
        }
    }
}
