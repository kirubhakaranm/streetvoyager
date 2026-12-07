using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using StreetVoyager.Onboarding;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Movement
{
    /// <summary>
    /// Keeps a walking user where the scene exists: the reconstruction only covers the street around the
    /// recorded drive, so in the Walk view the head stays within walkRadius of that path sideways, within
    /// endMargin past either end (not behind where you arrive) and below maxHeight above it. At the edge you slide along it, with a light buzz in both hands and,
    /// the first time, a tip saying why. The Driver and Drone views follow the car, and the Tabletop is a model,
    /// so they are left alone. Added to every street scene with a recorded drive (ViewModeController.HasEgo).
    /// </summary>
    [DefaultExecutionOrder(1000)]   // after locomotion has moved the rig this frame
    public class SceneBounds : MonoBehaviour
    {
        [SerializeField] private float _walkRadius = 10f;   // metres from the recorded drive (the road, pavements and frontages)
        [SerializeField] private float _endMargin = 2f;     // metres past the first and last points of the drive
        [SerializeField] private float _maxHeight = 8f;     // metres above the drive (vertical move)

        ViewModeController _views;
        CharacterController _controller;
        float _nextBuzz;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Hook()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            var views = FindObjectOfType<ViewModeController>();
            if (views == null || !views.HasEgo || views.GetComponent<SceneBounds>() != null)
                return;
            views.gameObject.AddComponent<SceneBounds>();
        }

        void Start()
        {
            _views = GetComponent<ViewModeController>();
            if (_views != null && _views.Rig != null)
                _controller = _views.Rig.GetComponent<CharacterController>();
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            if (_views == null || _views.Rig == null || cam == null || _views.CurrentMode != ViewModeController.Mode.Walk)
                return;
            // in the street's own space (the recorded drive is stored relative to it)
            var head = transform.InverseTransformPoint(cam.transform.position);
            int n = _views.EgoFrameCount, best = 0;
            float bestD = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var p = _views.EgoLocal(i);
                float d = (p.x - head.x) * (p.x - head.x) + (p.z - head.z) * (p.z - head.z);
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            var near = _views.EgoLocal(best);
            var off = new Vector3(head.x - near.x, 0f, head.z - near.z);
            var fix = Vector3.zero;
            // past an end of the drive: only endMargin further along its direction there
            if (n > 1 && (best == 0 || best == n - 1))
            {
                var a = _views.EgoLocal(best == 0 ? 0 : n - 2);
                var b = _views.EgoLocal(best == 0 ? 1 : n - 1);
                var dir = Vector3.ProjectOnPlane(b - a, Vector3.up);
                if (dir.sqrMagnitude > 1e-6f)
                {
                    dir.Normalize();
                    if (best == 0)
                        dir = -dir;   // pointing out of the drive, backwards from its start
                    float along = Vector3.Dot(off, dir);
                    if (along > _endMargin)
                        fix -= dir * (along - _endMargin);
                }
            }
            var side = off + fix;
            if (side.magnitude > _walkRadius)
                fix += side.normalized * _walkRadius - side;
            if (head.y > near.y + _maxHeight)
                fix.y = near.y + _maxHeight - head.y;
            if (fix.sqrMagnitude < 1e-6f)
                return;
            var world = transform.TransformVector(fix);
            if (_controller != null && _controller.enabled)
                _controller.Move(world);
            else
                _views.Rig.position += world;
            if (Time.unscaledTime > _nextBuzz)
            {
                _nextBuzz = Time.unscaledTime + 0.4f;
                UiFeedback.Haptic(0.25f, 0.05f, XRNode.LeftHand);
                UiFeedback.Haptic(0.25f, 0.05f, XRNode.RightHand);
                HintSystem.Show("edge", "This is the edge of the street: the 3D scene only exists along the road the car drove.", 6f);
            }
        }
    }
}
