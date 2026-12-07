using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StreetVoyager.Presentation
{
    /// <summary>
    /// Fades to and from black between scenes: a small black shell around the viewer's head, drawn over everything
    /// (shader StreetVoyager/Fade). Fading the view, not moving it, is comfortable in VR. It lives across scene loads,
    /// so the next scene can start black and fade in once it has settled (FadeInAfterLoad).
    /// </summary>
    public class ScreenFade : MonoBehaviour
    {
        const float Radius = 0.3f;

        static ScreenFade s_instance;

        Material _material;
        Transform _shell;
        float _alpha;
        bool _fadeInOnLoad;

        public static float Alpha => s_instance != null ? s_instance._alpha : 0f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;

        public static ScreenFade Ensure()
        {
            if (s_instance != null)
                return s_instance;
            var go = new GameObject("ScreenFade");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<ScreenFade>();
            return s_instance;
        }

        void Awake()
        {
            var shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            shell.name = "Fade shell";
            Destroy(shell.GetComponent<Collider>());
            shell.transform.SetParent(transform, false);
            shell.transform.localScale = Vector3.one * (2f * Radius);
            _material = new Material(Shader.Find("StreetVoyager/Fade"));
            var r = shell.GetComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortingOrder = short.MaxValue;   // world-space menus sort by their canvas order before the render queue
            _shell = shell.transform;
            Apply(0f);
        }

        void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.onBeforeRender += Follow;
        }

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.onBeforeRender -= Follow;
        }

        void OnDestroy()
        {
            if (_material != null)
                Destroy(_material);
        }

        public static void SetAlpha(float alpha) => Ensure().Apply(alpha);

        // The next scene load starts black and fades in after a moment (its first frames sort the splats).
        public static void FadeInAfterLoad()
        {
            var f = Ensure();
            f.Apply(1f);
            f._fadeInOnLoad = true;
        }

        // Fade to black, run `load` (a scene load), then fade the new scene in.
        public static void FadeOutAndLoad(Action load, float seconds = 0.5f)
        {
            var f = Ensure();
            f.StopAllCoroutines();
            f.StartCoroutine(f.FadeOutThen(load, seconds));
        }

        IEnumerator FadeOutThen(Action load, float seconds)
        {
            yield return FadeTo(1f, seconds);
            _fadeInOnLoad = true;
            yield return null;   // the black frame reaches the headset before the (blocking) load
            load();
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_fadeInOnLoad)
                return;
            _fadeInOnLoad = false;
            StopAllCoroutines();
            StartCoroutine(FadeInLater());
        }

        IEnumerator FadeInLater()
        {
            Apply(1f);
            yield return new WaitForSecondsRealtime(0.35f);
            yield return FadeTo(0f, 1.2f);
        }

        IEnumerator FadeTo(float target, float seconds)
        {
            float from = _alpha;
            for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
            {
                float k = t / seconds;
                Apply(Mathf.Lerp(from, target, k * k * (3f - 2f * k)));
                yield return null;
            }
            Apply(target);
        }

        void Apply(float alpha)
        {
            _alpha = Mathf.Clamp01(alpha);
            _material.color = new Color(0f, 0f, 0f, _alpha);
            _shell.gameObject.SetActive(_alpha > 0.001f);
            Follow();
        }

        void LateUpdate() => Follow();

        // centred on the head every frame, also right before rendering (the head pose is updated late in VR)
        void Follow()
        {
            var cam = Camera.main;
            if (cam != null && _shell != null)
                transform.position = cam.transform.position;
        }
    }
}
