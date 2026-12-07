using GaussianSplatting.Runtime;
using UnityEngine;
using UnityEngine.XR;
using StreetVoyager.Core;

namespace StreetVoyager.Presentation
{
    /// <summary>
    /// Performance presets for all splat renderers under this object (background vs objects, by SplatObject role).
    /// VR renders every splat twice (one per eye), so laptops need the cheaper settings:
    /// Splat rendering cost grows with the number of pixels, and VR eye images are large, so the eye resolution
    /// scale is the strongest setting (0.7 = about half the pixels).
    ///   Full      all spherical-harmonics bands, sort every frame, full eye resolution (desktop GPUs)
    ///   Balanced  background SH 1, objects SH 2, eye resolution 0.85
    ///   Laptop    background SH 0 (no view-dependent colour) sorted every 2nd frame, objects SH 1, eye resolution 0.7
    /// Custom keeps the values below. Changes apply immediately, also in Play mode.
    /// Laptop's eye resolution follows the GPU: 70% everywhere made text and edges look soft and shimmery, so
    /// 100% on a desktop card (8 GB or more), 90% at 6 GB, 80% below (the 4 GB laptop). 4x MSAA smooths every edge
    /// (panels, cabin, controllers, pod); the splats draw into their own texture, so they are not affected.
    /// </summary>
    public class RenderQuality : MonoBehaviour
    {
        public enum Preset { Full, Balanced, Laptop, Custom }

        [SerializeField] private Preset _preset = Preset.Laptop;
        [SerializeField] [Header("Custom")]
        [Range(0, 3)] private int _backgroundSHOrder = 0;
        [SerializeField] [Range(1, 30)] private int _backgroundSortNthFrame = 2;
        [SerializeField] [Range(0, 3)] private int _objectSHOrder = 1;
        [SerializeField] [Range(0.4f, 1f)] private float _vrResolutionScale = 0.7f;

        public Preset CurrentPreset { get => _preset; set => _preset = value; }

        float _scale = 1f;

        // XR eye textures are created when the headset session starts, so keep applying the scale while it changes
        void Update()
        {
            if (XRSettings.enabled && XRSettings.isDeviceActive && !Mathf.Approximately(XRSettings.eyeTextureResolutionScale, _scale))
                XRSettings.eyeTextureResolutionScale = _scale;
        }

        void Awake()
        {
            // Full (every SH band, sorted every frame, full eye resolution) is for desktop GPUs and too slow for VR on
            // a laptop GPU, so a scene imported with it plays with Laptop
            if (Application.isPlaying && _preset == Preset.Full)
                _preset = Preset.Laptop;
            Apply();
        }
        void OnValidate() => Apply();

        static float AutoScale()
        {
            int vram = SystemInfo.graphicsMemorySize;   // MB
            return vram >= 7500 ? 1f : vram >= 5500 ? 0.9f : 0.8f;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Antialiasing() => QualitySettings.antiAliasing = 4;

        public void Apply()
        {
            int bgSH = _backgroundSHOrder, bgSort = _backgroundSortNthFrame, objSH = _objectSHOrder;
            float scale = _vrResolutionScale;
            switch (_preset)
            {
                case Preset.Full: bgSH = 3; bgSort = 1; objSH = 3; scale = 1f; break;
                case Preset.Balanced: bgSH = 1; bgSort = 1; objSH = 2; scale = 0.85f; break;
                case Preset.Laptop: bgSH = 0; bgSort = 2; objSH = 1; scale = AutoScale(); break;
            }
            _scale = scale;
            foreach (var r in GetComponentsInChildren<GaussianSplatRenderer>(true))
            {
                var marker = r.GetComponent<SplatObject>();
                bool background = marker != null && marker.ObjectRole != SplatObject.Role.Object;
                r.m_SHOrder = background ? bgSH : objSH;
                // objects are small, so sorting them every frame is cheap and avoids popping on moving cars
                r.m_SortNthFrame = background ? bgSort : 1;
            }
        }
    }
}
