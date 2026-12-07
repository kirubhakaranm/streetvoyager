using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using StreetVoyager.Core;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Capture
{
    /// <summary>
    /// Capture: the scene as a self-driving car's cameras would record it, for training or testing driving models.
    /// The surround-view rig (CameraRig, default: nuScenes' real 6-camera calibration) rides on the recording car;
    /// a capture renders every camera at full resolution (offline, not live) and writes, per frame, the images, the
    /// ego pose and a 3D box for every car (our own edits included: free ground truth), plus the calibration.
    ///   Snapshot   the current moment
    ///   Clip       the next clipSeconds at clipHz (the traffic is stepped frame by frame, then put back)
    /// Output: &lt;capture folder&gt;/&lt;scene&gt;_&lt;date&gt;_&lt;time&gt;/ with CAM_*/000000.jpg ... and capture.json
    /// (format: docs/capture-format.md); the folder is StreetVoyagerConfig.capturesFolder. The Home menu's
    /// Snapshot and Clip buttons start a capture. The viewer shows the result right away (the six cameras in the
    /// nuScenes layout; a clip plays), from small copies kept on the GPU while capturing. SetConesVisible draws each
    /// camera's view cone on the car, to check the rig.
    /// </summary>
    [DefaultExecutionOrder(100)]   // after ViewModeController has placed things for the frame
    public partial class RigCapture : MonoBehaviour
    {
        [SerializeField] private float _clipSeconds = 5f;
        [SerializeField] private float _clipHz = 10f;
        [SerializeField] [Range(50, 100)] private int _jpegQuality = 92;
        [SerializeField] private int _camerasPerFrame = 2;   // renders per displayed frame while capturing, so VR keeps running
        [SerializeField] private InputActionProperty _snapshotKey = new InputActionProperty(new InputAction("Snapshot", InputActionType.Button, "<Keyboard>/f5"));

        TrackPlayer _player;
        ViewModeController _views;
        CameraRig _rig;
        Camera _cam;
        RenderTexture _target;
        UiPanel _panel;
        Text _status;
        UiButton _showButton;
        // the last capture's images, small, for the viewer: [frame][camera]
        readonly List<RenderTexture[]> _previews = new List<RenderTexture[]>();
        RenderTexture[] _previewFrame;
        UiPanel _viewer;
        readonly List<RawImage> _tiles = new List<RawImage>();
        readonly List<int> _tileCamera = new List<int>();
        CameraRig _captureRig;   // the rig the last capture used (the viewer lays out its cameras)
        UiButton _playButton, _viewerScrub;
        Text _viewerTime;
        RectTransform _viewerFill;
        float _viewerT;
        bool _viewerPlaying;
        readonly List<LineRenderer> _cones = new List<LineRenderer>();
        bool _showCones, _busy;

        public bool Busy => _busy;
        public bool ViewerOpen => _viewer != null && _viewer.IsOpen;
        public UiPanel Panel => _panel;
        // not on the Tabletop miniature: the cameras would see a model, not the street
        public bool Available => _rig != null && _views != null && _views.HasEgo && _views.CurrentMode != ViewModeController.Mode.Tabletop;

        void Awake()
        {
            _player = GetComponent<TrackPlayer>();
            if (_player == null)
                _player = FindObjectOfType<TrackPlayer>();
            _views = GetComponent<ViewModeController>();
            if (_views == null)
                _views = FindObjectOfType<ViewModeController>();
            _rig = CameraRig.Load();
            var go = new GameObject("Capture camera");
            go.transform.SetParent(transform, false);
            _cam = go.AddComponent<Camera>();
            _cam.enabled = false;
            _cam.stereoTargetEye = StereoTargetEyeMask.None;
        }

        void OnEnable()
        {
            _snapshotKey.action?.Enable();
            CameraRig.Changed += ReloadRig;
        }

        void OnDisable()
        {
            _snapshotKey.action?.Disable();
            CameraRig.Changed -= ReloadRig;
        }

        // the rig was changed: use it, and redraw the cones from it
        void ReloadRig()
        {
            _rig = CameraRig.Load();
            UpdateRigLabel();
            foreach (var lr in _cones)
                if (lr != null)
                {
                    Destroy(lr.material);
                    Destroy(lr.gameObject);
                }
            _cones.Clear();
            if (_showCones)
                SetConesVisible(true);
        }

        public CameraRig Rig => _rig;
        public bool ConesVisible => _showCones;

        void Update()
        {
            if (_snapshotKey.action != null && _snapshotKey.action.WasPressedThisFrame())
                Snapshot();
            PlayViewer();
        }

        // ---------------------------------------------------------------- panel

        public void TogglePanel(UiPanel beside)
        {
            if (_panel == null)
                BuildPanel(beside);
            if (_panel.IsOpen)
                _panel.Hide();
            else
            {
                _panel.Show();
                HintSystem.Show("capture", "Snapshot: every camera on the car takes a picture, with every object labelled. The photo appears right away.");
            }
        }

        // One small panel: a big Snapshot button and Clip. Once a capture is saved this panel closes and the
        // photo opens in its place (OpenViewer), with Snapshot / Clip again on it: one window at a time. The eye
        // button shows the rig's camera cones on the car.
        void BuildPanel(UiPanel beside)
        {
            _panel = UiKit.CreatePanel("CapturePanel", 520f, 270f, new Vector3(0.6f, -0.2f, 0.7f));
            _panel.Beside = beside;
            var t = _panel.transform;
            UiKit.Label(t, "Capture", new Vector2(-120f, 100f), new Vector2(240f, 40f), 28, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            _showButton = UiKit.Button(_panel, new Vector2(150f, 100f), new Vector2(44f, 44f), UiKit.Icons.Show, null, () => SetConesVisible(!_showCones), UiKit.Style.Quiet);
            UiKit.Button(_panel, new Vector2(220f, 100f), new Vector2(44f, 44f), UiKit.Icons.Close, null, () => _panel.Hide(), UiKit.Style.Quiet);
            _rigLabel = UiKit.Label(t, "", new Vector2(0f, 62f), new Vector2(480f, 26f), 16, Theme.Muted);
            UpdateRigLabel();
            UiKit.Button(_panel, new Vector2(-70f, -15f), new Vector2(300f, 84f), UiKit.Icons.Camera, "Snapshot", Snapshot, UiKit.Style.Accent, UiFeedback.Sound.Confirm);
            UiKit.Button(_panel, new Vector2(165f, -15f), new Vector2(150f, 84f), UiKit.Icons.Video, $"Clip {_clipSeconds:0} s", Clip, UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            _status = UiKit.Label(t, "", new Vector2(0f, -100f), new Vector2(490f, 44f), 15, Theme.Muted);
            _status.text = Available ? "Every camera's picture, the car poses and 3D boxes." : "Needs the recording car's path (ego.json).";
        }

        Text _rigLabel;

        void UpdateRigLabel()
        {
            if (_rigLabel != null)
                _rigLabel.text = _rig != null ? $"{_rig.cameras.Length} cameras · {_rig.name}" : "no camera rig";
        }

        void SetStatus(string text)
        {
            if (_status != null)
                _status.text = text;
        }

        // ---------------------------------------------------------------- capture

        public void Snapshot()
        {
            if (!_busy && Available)
                StartCoroutine(Capture(1));
        }

        public void Clip()
        {
            if (!_busy && Available)
                StartCoroutine(Capture(Mathf.Max(1, Mathf.RoundToInt(_clipSeconds * _clipHz))));
        }

        IEnumerator Capture(int count)
        {
            _busy = true;
            string scene = gameObject.scene.name;
            string dir = Path.Combine(StreetVoyagerConfig.Current.CapturesPath, $"{scene}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}");
            ClearPreviews();
            if (_viewer != null)
                _viewer.Hide();
            foreach (var c in _rig.cameras)
                Directory.CreateDirectory(Path.Combine(dir, c.name));

            // hold the traffic still while each frame is rendered, then put it back as it was
            bool paused0 = _player.Paused;
            float rate0 = _player.PlaybackRate, frame0 = _player.Frame;
            _player.Paused = true;
            _player.PlaybackRate = 1f;
            // every renderer sorts for every camera while capturing (sorting only every Nth frame would let a capture
            // camera reuse the headset's sort order)
            var sortNth = new Dictionary<GaussianSplatting.Runtime.GaussianSplatRenderer, int>();
            foreach (var r in FindObjectsOfType<GaussianSplatting.Runtime.GaussianSplatRenderer>())
            {
                sortNth[r] = r.m_SortNthFrame;
                r.m_SortNthFrame = 1;
            }
            float step = _player.Fps / Mathf.Max(_clipHz, 0.1f);
            var frames = new List<string>();
            var writes = new List<Task>();
            int mask = (_views != null && Camera.main != null ? Camera.main.cullingMask : ~0) & ~(1 << UiKit.Layer);   // no menus, interiors, screens
            UiFeedback.Haptic(0.4f, 0.05f, UnityEngine.XR.XRNode.RightHand);

            for (int i = 0; i < count; i++)
            {
                float f = frame0 + i * step;
                if (f > _player.LastFrame)
                    break;
                _player.Frame = f;
                yield return null;   // the player places every car for this frame
                SetStatus($"Capturing frame {i + 1} / {count} …");
                _views.EgoWorldAt(f, out var egoPos, out var egoRot);
                var images = new List<string>();
                _captureRig = _rig;
                _previewFrame = new RenderTexture[_rig.cameras.Length];
                _previews.Add(_previewFrame);
                for (int k = 0; k < _rig.cameras.Length; k++)
                {
                    var c = _rig.cameras[k];
                    string rel = $"{c.name}/{i:000000}.jpg";
                    images.Add($"\"{c.name}\": \"{rel}\"");
                    writes.Add(Render(c, egoPos, egoRot, mask, Path.Combine(dir, rel)));
                    _previewFrame[k] = Preview(_target);
                    if ((k + 1) % Mathf.Max(1, _camerasPerFrame) == 0 && k + 1 < _rig.cameras.Length)
                        yield return null;
                }
                frames.Add(FrameJson(i, f, egoPos, egoRot, images));
                yield return null;
            }

            _player.Frame = frame0;
            _player.PlaybackRate = rate0;
            _player.Paused = paused0;
            foreach (var kv in sortNth)
                if (kv.Key != null)
                    kv.Key.m_SortNthFrame = kv.Value;
            SetStatus("Writing files …");
            var all = Task.WhenAll(writes);
            while (!all.IsCompleted)
                yield return null;
            File.WriteAllText(Path.Combine(dir, "capture.json"), CaptureJson(scene, frames));
            int n = frames.Count * _rig.cameras.Length;
            string what = frames.Count == 1 ? "Saved snapshot" : $"Saved {frames.Count / Mathf.Max(_clipHz, 0.1f):0.#} s clip";
            SetStatus(all.IsFaulted ? "Some images failed to save." : $"{what} · {n} images");
            // the photo right away, in place of the capture panel, with a shutter and a flash
            if (_previews.Count > 0)
            {
                if (Camera.main != null)
                    AudioSource.PlayClipAtPoint(Shutter(), Camera.main.transform.position, 0.8f);
                if (_panel != null && _panel.IsOpen)
                    _panel.Hide();
                OpenViewer();
                StartCoroutine(Develop());
                _pointOutUntil = Time.unscaledTime + PointOut;   // which camera took which photo
            }
            Debug.Log($"Capture: {frames.Count} frames x {_rig.cameras.Length} cameras -> {dir}");
            UiFeedback.Play(UiFeedback.Sound.Confirm);
            UiFeedback.Haptic(0.6f, 0.08f, UnityEngine.XR.XRNode.RightHand);
            _busy = false;
        }

        // Render one camera with its exact intrinsics, read it back without stalling, encode and write on a worker thread.
        Task Render(CameraRig.Cam c, Vector3 egoPos, Quaternion egoRot, int mask, string path)
        {
            if (_target == null || _target.width != c.width || _target.height != c.height)
            {
                if (_target != null)
                    _target.Release();
                _target = new RenderTexture(c.width, c.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Capture" };
            }
            var main = Camera.main;
            CameraRig.LocalPose(c, out var lp, out var lr);
            _cam.transform.SetPositionAndRotation(egoPos + egoRot * lp, egoRot * lr);
            _cam.targetTexture = _target;
            _cam.cullingMask = mask;
            _cam.clearFlags = main != null ? main.clearFlags : CameraClearFlags.Skybox;
            _cam.backgroundColor = main != null ? main.backgroundColor : Color.black;
            _cam.nearClipPlane = 0.1f;
            _cam.farClipPlane = 1000f;
            _cam.projectionMatrix = CameraRig.Projection(c, 0.1f, 1000f);
            _cam.Render();

            var done = new TaskCompletionSource<bool>();
            int w = c.width, h = c.height, quality = _jpegQuality;
            AsyncGPUReadback.Request(_target, 0, TextureFormat.RGBA32, req =>
            {
                if (req.hasError)
                {
                    done.SetException(new IOException("GPU readback failed: " + path));
                    return;
                }
                var pixels = new NativeArray<byte>(req.GetData<byte>(), Allocator.Persistent);
                Task.Run(() =>
                {
                    try
                    {
                        using (var jpg = ImageConversion.EncodeNativeArrayToJPG(pixels, GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, quality))
                            File.WriteAllBytes(path, jpg.ToArray());
                        done.SetResult(true);
                    }
                    catch (Exception e) { done.SetException(e); }
                    finally { pixels.Dispose(); }
                });
            });
            return done.Task;
        }

        void OnDestroy()
        {
            if (_target != null)
                _target.Release();
            ClearPreviews();
            foreach (var lr in _cones)
                if (lr != null && lr.material != null)
                    Destroy(lr.material);
        }
    }
}
