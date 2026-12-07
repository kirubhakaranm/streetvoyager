using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace StreetVoyager.UI
{
    /// <summary>
    /// UI sounds and controller vibration. The sounds are synthesised at startup (short sine blips, a sweep and a
    /// filtered-noise whoosh), so there are no audio files to license or import.
    /// </summary>
    public static class UiFeedback
    {
        public enum Sound { None, Hover, Click, Confirm, Danger, Whoosh, Error }

        const int Rate = 44100;
        static AudioSource s_source;
        static AudioClip[] s_clips;
        static bool s_quitting;

        // true once Play mode / the app is stopping: nothing may create GameObjects any more
        public static bool ShuttingDown => s_quitting;

        // statics survive between Play sessions when domain reload is off ("Enter Play Mode Options")
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_quitting = false;
            s_source = null;
            s_clips = null;
            UiPanel.Visible.Clear();
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
            SceneManager.sceneLoaded -= EnsureListener;
            SceneManager.sceneLoaded += EnsureListener;
        }

        // Unity plays nothing without an AudioListener, and the imported rigs have none: give the main camera
        // (the head) one in every scene that lacks it.
        static void EnsureListener(Scene scene, LoadSceneMode mode)
        {
            if (Object.FindObjectOfType<AudioListener>() != null)
                return;
            var cam = Camera.main;
            if (cam != null)
                cam.gameObject.AddComponent<AudioListener>();
        }

        static void OnQuitting() => s_quitting = true;

        // master volume for everything (UI and, later, scene audio)
        public static float Volume
        {
            get => AudioListener.volume;
            set => AudioListener.volume = Mathf.Clamp01(value);
        }

        // sound plus a matching pulse on the right controller
        public static void Play(Sound sound)
        {
            if (sound == Sound.None || s_quitting)
                return;
            Ensure();
            s_source.PlayOneShot(s_clips[(int)sound]);
            switch (sound)
            {
                case Sound.Hover: Haptic(0.12f, 0.015f); break;
                case Sound.Danger: Haptic(0.7f, 0.08f); break;
                case Sound.Error: Haptic(0.5f, 0.12f); break;
                case Sound.Whoosh: Haptic(0.25f, 0.05f); break;
                default: Haptic(0.4f, 0.035f); break;
            }
        }

        public static void Haptic(float amplitude, float seconds, XRNode hand = XRNode.RightHand)
        {
            var device = InputDevices.GetDeviceAtXRNode(hand);
            if (device.isValid && device.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
                device.SendHapticImpulse(0u, amplitude, seconds);
        }

        static void Ensure()
        {
            if (s_source != null)
                return;
            var go = new GameObject("UiAudio");
            Object.DontDestroyOnLoad(go);
            s_source = go.AddComponent<AudioSource>();
            s_source.spatialBlend = 0f;
            s_source.playOnAwake = false;
            s_clips = new AudioClip[7];
            s_clips[(int)Sound.Hover] = Tone("ui_hover", 0.03f, t => 0.16f * Mathf.Sin(2f * Mathf.PI * 2400f * t) * Mathf.Exp(-t / 0.006f));
            s_clips[(int)Sound.Click] = Tone("ui_click", 0.07f, t =>
                0.32f * (Mathf.Sin(2f * Mathf.PI * 1400f * t) + 0.4f * Mathf.Sin(2f * Mathf.PI * 2800f * t)) * Mathf.Exp(-t / 0.012f));
            s_clips[(int)Sound.Confirm] = Tone("ui_confirm", 0.2f, t =>
            {
                float f = t < 0.07f ? 880f : 1320f;
                float local = t < 0.07f ? t : t - 0.07f;
                return 0.28f * Mathf.Sin(2f * Mathf.PI * f * local) * Mathf.Clamp01(local / 0.003f) * Mathf.Exp(-local / 0.035f);
            });
            s_clips[(int)Sound.Danger] = Tone("ui_danger", 0.2f, t =>
                0.3f * Mathf.Sin(2f * Mathf.PI * (520f * t - 812.5f * t * t)) * Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-t / 0.08f));
            s_clips[(int)Sound.Error] = Tone("ui_error", 0.2f, t =>
            {
                bool on = t < 0.07f || (t > 0.1f && t < 0.17f);
                return on ? 0.12f * Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 180f * t)) : 0f;
            });
            s_clips[(int)Sound.Whoosh] = Whoosh();
            s_clips[(int)Sound.None] = Tone("ui_none", 0.01f, t => 0f);
        }

        static AudioClip Tone(string name, float seconds, System.Func<float, float> wave)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float fadeOut = Mathf.Clamp01((seconds - t) / 0.005f);   // no click at the end
                data[i] = wave(t) * fadeOut;
            }
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // white noise through a one-pole low-pass whose cutoff rises then falls, under a swell envelope
        static AudioClip Whoosh()
        {
            const float seconds = 0.35f;
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            var rng = new System.Random(7);
            float y = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                float cutoff = Mathf.Lerp(300f, 3000f, Mathf.Sin(Mathf.PI * t));
                float a = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / Rate);
                float x = (float)(rng.NextDouble() * 2.0 - 1.0);
                y += a * (x - y);
                data[i] = 0.5f * y * Mathf.Sin(Mathf.PI * t);
            }
            var clip = AudioClip.Create("ui_whoosh", n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
