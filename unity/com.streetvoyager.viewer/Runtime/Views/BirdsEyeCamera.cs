using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using GaussianSplatting.Runtime;
using UnityEngine;
using StreetVoyager.Core;
using StreetVoyager.UI;
using StreetVoyager.Vehicle;

namespace StreetVoyager.Views
{
    /// <summary>
    /// A virtual camera looking straight down on the recording car, like a car's parking display, and the screen
    /// it is shown on: the dashboard monitor or the interior's centre screen in the Driver view, and a large screen
    /// in front of the viewer in the Top-down view. The car being driven is drawn on the image at its real place
    /// and size. The image can also be saved for analysis: one PNG at a time, or one per traffic frame.
    /// </summary>
    [Serializable]
    public class BirdsEyeCamera
    {
        const float NearClip = 0.3f, FarClip = 500f;
        const int MonitorRenderQueue = 3150;      // after the splats and the car interiors
        const int CarIconRenderQueue = MonitorRenderQueue + 1;
        static readonly Vector2 DrawnCarSize = new Vector2(1.8f, 4.3f);
        const string CaptureFolder = "BirdsEye";

        [Tooltip("Show the bird's-eye view on a monitor in the Driver view")]
        [SerializeField] private bool _parkingMonitor = true;
        [Tooltip("Height of the camera above the recording car (metres)")]
        [SerializeField] private float _height = 15f;
        [Tooltip("Vertical field of view; with 60 degrees at 15 m the image covers about +/- 8.7 m around the car")]
        [SerializeField] private float _fieldOfView = 60f;
        [Tooltip("Image height in pixels; the width follows the aspect")]
        [SerializeField] private int _imageHeight = 512;
        [Tooltip("Width / height of the image and its screens (wide, like a car's centre display)")]
        [SerializeField] private float _aspect = 1.6f;
        [Tooltip("Render every Nth frame (it renders all splats a second time); captures render every frame")]
        [SerializeField] private int _everyNthFrame = 3;
        [Tooltip("Shown where nothing was reconstructed")]
        [SerializeField] private Color _background = new Color(0.15f, 0.15f, 0.15f);

        [Header("Screens")]
        [Tooltip("Dashboard monitor (cabins without a screen) relative to the driver's eye, in the car's frame: x right, y up, z forward")]
        [SerializeField] private Vector3 _monitorOffset = new Vector3(0.3f, -0.35f, 0.6f);
        [Tooltip("Dashboard monitor height (metres); the width follows the aspect")]
        [SerializeField] private float _monitorHeight = 0.2f;
        [Tooltip("Top-down view: distance of the large screen in front of the viewer (metres)")]
        [SerializeField] private float _topDownDistance = 1.6f;
        [Tooltip("Top-down view: screen height (metres)")]
        [SerializeField] private float _topDownHeight = 1.5f;
        [Tooltip("Top-down view: hide the street around the screen")]
        [SerializeField] private bool _theater = true;
        [SerializeField] private Color _theaterBackground = new Color(0.04f, 0.04f, 0.05f);

        Camera _camera;
        RenderTexture _texture;
        GameObject _monitor, _carIcon;
        int _layer;
        bool _on;
        readonly Dictionary<GaussianSplatRenderer, int> _savedSortNth = new Dictionary<GaussianSplatRenderer, int>();

        Camera _headCamera;
        bool _theaterOn;
        int _savedCullingMask;
        CameraClearFlags _savedClearFlags;
        Color _savedHeadBackground;

        object _carIconFor;
        BevCarIcon.Icon _carIconData;

        bool _captureNow, _recording;
        string _recordDir;
        int _lastRecordedFrame = int.MinValue;

        public bool ParkingMonitor => _parkingMonitor;
        public bool IsActive => _on;
        /// <summary>A capture or recording is pending, so the image must render every frame.</summary>
        public bool Capturing => _recording || _captureNow;
        public Transform Monitor => _monitor.transform;

        /// <summary>Creates the camera (disabled: it renders on demand) and the monitor on `layer`, which it never films.</summary>
        public void Build(int layer)
        {
            _layer = layer;
            _texture = UiKit.Smooth(new RenderTexture(Mathf.RoundToInt(_imageHeight * _aspect), _imageHeight, 24) { name = "BirdsEye" });
            _camera = new GameObject("Bird's-eye camera").AddComponent<Camera>();
            _camera.targetTexture = _texture;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = _background;
            _camera.nearClipPlane = NearClip;
            _camera.farClipPlane = FarClip;
            _camera.stereoTargetEye = StereoTargetEyeMask.None;
            _camera.cullingMask = ~(1 << layer);
            _camera.enabled = false;

            _monitor = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _monitor.name = "Parking monitor";
            _monitor.layer = layer;
            UnityEngine.Object.Destroy(_monitor.GetComponent<Collider>());
            _monitor.GetComponent<Renderer>().material = new Material(Shader.Find("Unlit/Texture")) { mainTexture = _texture, renderQueue = MonitorRenderQueue };
            _monitor.SetActive(false);
        }

        /// <summary>
        /// Turns the camera on or off. While on, the splats are sorted every frame: the second camera would
        /// otherwise reuse a sort order made for the headset (the plugin's "Sort Nth Frame" counter is shared).
        /// </summary>
        public void SetActive(bool on)
        {
            if (_camera == null || _on == on)
                return;
            _on = on;
            if (on)
            {
                _savedSortNth.Clear();
                foreach (var r in UnityEngine.Object.FindObjectsOfType<GaussianSplatRenderer>())
                {
                    _savedSortNth[r] = r.m_SortNthFrame;
                    r.m_SortNthFrame = 1;
                }
            }
            else
            {
                foreach (var kv in _savedSortNth)
                    if (kv.Key != null)
                        kv.Key.m_SortNthFrame = kv.Value;
                _savedSortNth.Clear();
            }
        }

        /// <summary>Renders the image above the car (every Nth frame, or every frame while capturing).</summary>
        public void Render(Vector3 egoPos, Quaternion egoYaw)
        {
            if (!_on)
                return;
            // straight down, the car's forward pointing up in the image
            _camera.transform.SetPositionAndRotation(egoPos + Vector3.up * _height, Quaternion.LookRotation(Vector3.down, egoYaw * Vector3.forward));
            _camera.fieldOfView = _fieldOfView;
            _camera.backgroundColor = _background;
            if (Capturing || Time.frameCount % Mathf.Max(1, _everyNthFrame) == 0)
                _camera.Render();
        }

        /// <summary>Shows or hides the monitor, with the bird's-eye image or `other` (the camera wall) on it.</summary>
        public void ShowOnMonitor(bool on, Texture other)
        {
            _monitor.SetActive(on);
            var texture = other != null ? other : _texture;
            var material = _monitor.GetComponent<Renderer>().sharedMaterial;
            if (material.mainTexture != texture)
                material.mainTexture = texture;
        }

        public void HideMonitor() => _monitor.SetActive(false);

        /// <summary>Fills an interior's centre screen.</summary>
        public void PlaceOnScreen(Transform screen, float screenHeight)
        {
            _monitor.transform.SetPositionAndRotation(screen.position, screen.rotation);
            _monitor.transform.localScale = ScreenScale(screenHeight);
        }

        /// <summary>A small monitor on the dashboard, turned towards the viewer (cabins without a screen).</summary>
        public void PlaceOnDashboard(Vector3 eye, Quaternion egoYaw, Transform head)
        {
            var pos = eye + egoYaw * _monitorOffset;
            _monitor.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, egoYaw * Vector3.up));
            _monitor.transform.localScale = ScreenScale(_monitorHeight);
        }

        /// <summary>Top-down view: a large screen in front of the viewer, carried along with the rig.</summary>
        public void ShowTopDownScreen(Transform head, Transform rig)
        {
            var fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
            if (fwd.sqrMagnitude < 1e-6f)
                fwd = rig.forward;
            var t = _monitor.transform;
            t.SetParent(null, false);
            t.SetPositionAndRotation(head.position + fwd * _topDownDistance, Quaternion.LookRotation(fwd, Vector3.up));
            t.localScale = ScreenScale(_topDownHeight);
            t.SetParent(rig, true);
            _monitor.SetActive(true);
            SetTheater(head, _theater);
        }

        public void HideTopDownScreen(Transform head)
        {
            _monitor.transform.SetParent(null, true);
            SetTheater(head, false);
        }

        Vector3 ScreenScale(float height) => new Vector3(height * _aspect, height, 1f);

        /// <summary>Theater: the headset camera shows only the screen layer against a dark background.</summary>
        public void SetTheater(Transform head, bool on)
        {
            if (head == null)
                return;
            if (_headCamera == null)
                _headCamera = head.GetComponent<Camera>();
            if (_headCamera == null || _theaterOn == on)
                return;
            _theaterOn = on;
            if (on)
            {
                _savedCullingMask = _headCamera.cullingMask;
                _savedClearFlags = _headCamera.clearFlags;
                _savedHeadBackground = _headCamera.backgroundColor;
                _headCamera.cullingMask = 1 << _layer;
                _headCamera.clearFlags = CameraClearFlags.SolidColor;
                _headCamera.backgroundColor = _theaterBackground;
            }
            else
            {
                _headCamera.cullingMask = _savedCullingMask;
                _headCamera.clearFlags = _savedClearFlags;
                _headCamera.backgroundColor = _savedHeadBackground;
            }
        }

        /// <summary>
        /// Draws the car being driven on the image: the cabin's own top view (car models) or a drawn car, at its
        /// real place and size. `cabin` null draws the plain car beside the driver's seat.
        /// </summary>
        public void UpdateCarIcon(bool update, bool hidden, IDriverCabin cabin, Vector3 egoPos, Quaternion egoYaw, Vector3 seatOffset)
        {
            if (update)
                PlaceCarIcon(cabin, egoPos, egoYaw, seatOffset);
            if (_carIcon != null && _carIcon.activeSelf == hidden)
                _carIcon.SetActive(!hidden);
        }

        void PlaceCarIcon(IDriverCabin cabin, Vector3 egoPos, Quaternion egoYaw, Vector3 seatOffset)
        {
            if (_carIcon == null)
            {
                _carIcon = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _carIcon.name = "Car on the display";
                _carIcon.layer = _layer;
                UnityEngine.Object.Destroy(_carIcon.GetComponent<Collider>());
                _carIcon.transform.SetParent(_monitor.transform, false);
                _carIcon.GetComponent<Renderer>().material = new Material(Shader.Find("Sprites/Default")) { renderQueue = CarIconRenderQueue };
            }
            object key = cabin != null ? (object)cabin : this;
            if (!ReferenceEquals(key, _carIconFor))
            {
                if (_carIconData.Texture != null)
                    UnityEngine.Object.Destroy(_carIconData.Texture);
                BevCarIcon.Icon? rendered = null;
                if (DriverCabins.HasBody(cabin))
                {
                    bool monitorWas = _monitor.activeSelf;
                    _monitor.SetActive(false);   // only the car in its top view
                    rendered = BevCarIcon.Render(cabin.transform, _layer);
                    _monitor.SetActive(monitorWas);
                }
                _carIconData = rendered ?? BevCarIcon.Drawn(DrawnCarSize, new Vector3(-seatOffset.x, 0f, DriverCabins.CentreAheadOfAxle - seatOffset.z));
                _carIcon.GetComponent<Renderer>().material.mainTexture = _carIconData.Texture;
                _carIconFor = key;
            }
            // the footprint centre relative to the recording car (x right, z forward), in image units
            var centre = cabin != null
                ? cabin.transform.TransformPoint(_carIconData.FootprintCentre)
                : egoPos + egoYaw * (seatOffset + _carIconData.FootprintCentre);
            var rel = Quaternion.Inverse(egoYaw) * (centre - egoPos);
            float groundHeight = 2f * _height * Mathf.Tan(_fieldOfView * 0.5f * Mathf.Deg2Rad), groundWidth = groundHeight * _aspect;
            var t = _carIcon.transform;
            t.localPosition = new Vector3(rel.x / groundWidth, rel.z / groundHeight, -0.002f);
            t.localRotation = Quaternion.identity;
            t.localScale = new Vector3(_carIconData.Footprint.x / groundWidth, _carIconData.Footprint.y / groundHeight, 1f);
        }

        // ---------------------------------------------------------------- saving images

        static string CaptureRoot => Path.Combine(StreetVoyagerConfig.Current.CapturesPath, CaptureFolder);

        /// <summary>Saves the next image as a PNG.</summary>
        public void CaptureNext() => _captureNow = true;

        /// <summary>Starts or stops saving one PNG per traffic frame; returns true when recording.</summary>
        public bool ToggleRecording()
        {
            _recording = !_recording;
            if (_recording)
            {
                _recordDir = Path.Combine(CaptureRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory(_recordDir);
                _lastRecordedFrame = int.MinValue;
            }
            return _recording;
        }

        /// <summary>Saves pending images once every camera has rendered the frame (run as a coroutine).</summary>
        public IEnumerator SaveLoop(Func<float> frame, Action<string> say)
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                if (_camera == null || !_on)
                    continue;
                int f = Mathf.FloorToInt(frame());
                if (_captureNow)
                {
                    _captureNow = false;
                    Directory.CreateDirectory(CaptureRoot);
                    Save(Path.Combine(CaptureRoot, $"birdseye_{DateTime.Now:yyyyMMdd_HHmmss}_frame{f:000}.png"));
                    say("Bird's-eye image saved");
                }
                if (_recording && f != _lastRecordedFrame)
                {
                    _lastRecordedFrame = f;
                    Save(Path.Combine(_recordDir, $"frame_{f:000}.png"));
                }
            }
        }

        void Save(string path)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = _texture;
            var tex = new Texture2D(_texture.width, _texture.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _texture.width, _texture.height), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }
    }
}
