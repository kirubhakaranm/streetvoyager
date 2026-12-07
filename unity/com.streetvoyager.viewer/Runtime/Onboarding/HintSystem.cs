using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using StreetVoyager.Core;
using StreetVoyager.UI;

namespace StreetVoyager.Onboarding
{
    /// <summary>
    /// Short first-time hints: a small card that explains something the first time it comes up (a view, editing,
    /// a snapshot, the edge of the scene), so people learn a control when it matters. Each hint shows once per session
    /// (a session ends with "Back to start"); cards queue up, never take the pointer, and sit above the menus. In a
    /// car they ride in the cabin instead of following the gaze. B on the right controller (Backspace on the
    /// keyboard) skips the rest for this session; the Tips setting turns them off.
    /// </summary>
    public class HintSystem : MonoBehaviour
    {
        // card layout in millimetres, and where it floats relative to the head (metres)
        const float CardWidth = 600f, CardHeight = 130f;
        static readonly Vector3 CardOffset = new Vector3(0f, 0.36f, 1.1f);
        const float InCarDistance = 1.0f, InCarHeight = 0.22f;
        const float FadeInSeconds = 0.3f, FadeOutSeconds = 0.4f, GapSeconds = 0.4f;
        const string LightbulbIcon = "";

        static HintSystem s_instance;
        static readonly HashSet<string> s_shown = new HashSet<string>();
        static bool s_skipped;

        readonly Queue<(string text, float seconds)> _queue = new Queue<(string, float)>();
        bool _showing, _skipCard;
        InputAction _skip;

        /// <summary>True while hints are on and not skipped for this session.</summary>
        public static bool Enabled => UserSettings.ShowTips && !s_skipped;

        /// <summary>Shows a hint the first time `key` comes up in this session; `seconds` is how long it stays.</summary>
        public static void Show(string key, string text, float seconds = 6f)
        {
            if (FirstTime(key))
                Ensure()._queue.Enqueue((text, seconds));
        }

        /// <summary>True the first time `key` is asked about in this session while hints are on.</summary>
        public static bool FirstTime(string key) => Enabled && s_shown.Add(key);

        /// <summary>A new session: every hint again.</summary>
        public static void ResetForVisit()
        {
            s_shown.Clear();
            s_skipped = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_instance = null;
            ResetForVisit();
        }

        static HintSystem Ensure()
        {
            if (s_instance == null)
                s_instance = new GameObject("Hints").AddComponent<HintSystem>();   // one per scene
            return s_instance;
        }

        void Awake()
        {
            _skip = new InputAction("SkipHints", InputActionType.Button);
            _skip.AddBinding("<XRController>{RightHand}/secondaryButton");
            _skip.AddBinding("<Keyboard>/backspace");
            _skip.Enable();
        }

        void OnDestroy()
        {
            _skip?.Dispose();
            if (s_instance == this)
                s_instance = null;
        }

        void Update()
        {
            if (_skip.WasPressedThisFrame() && (_showing || _queue.Count > 0))
            {
                s_skipped = true;
                _queue.Clear();
                _skipCard = true;
            }
            if (!_showing && _queue.Count > 0)
            {
                var (text, seconds) = _queue.Dequeue();
                StartCoroutine(Card(text, seconds));
            }
        }

        IEnumerator Card(string text, float seconds)
        {
            _showing = true;
            _skipCard = false;
            var panel = UiKit.CreatePanel("Hint", CardWidth, CardHeight, CardOffset);
            panel.AutoHideDistance = 0f;
            panel.LazyFollow = UiPanel.Carrier == null;   // on foot it stays in view; riding, it stays put in the car
            var t = panel.transform;
            UiKit.Label(t, LightbulbIcon, new Vector2(-255f, 6f), new Vector2(60f, 60f), 34, Theme.Highlight).font = UiKit.IconFont;
            UiKit.Label(t, text, new Vector2(30f, 8f), new Vector2(500f, 100f), Theme.FontSize.Body, Theme.Text, TextAnchor.MiddleLeft);
            UiKit.Label(t, "B: skip tips", new Vector2(220f, -50f), new Vector2(140f, 22f), 13, Theme.Muted, TextAnchor.MiddleRight);
            panel.Show();
            UiPanel.Visible.Remove(panel);   // a note, not a menu: the pointer passes through it
            var cam = Camera.main;
            if (UiPanel.Carrier != null && cam != null)
                PlaceInCar(panel, cam.transform);

            var group = panel.GetComponent<CanvasGroup>();
            if (group == null)
                group = panel.gameObject.AddComponent<CanvasGroup>();
            for (float a = 0f; a < 1f; a += Time.unscaledDeltaTime / FadeInSeconds)
            {
                group.alpha = a;
                yield return null;
            }
            group.alpha = 1f;
            for (float w = 0f; w < seconds && !_skipCard; w += Time.unscaledDeltaTime)
            {
                if (UiPanel.Carrier != null && panel.LazyFollow && cam != null)   // got into the car: the card rides along
                {
                    panel.LazyFollow = false;
                    PlaceInCar(panel, cam.transform);
                }
                yield return null;
            }
            for (float a = 1f; a > 0f && group != null; a -= Time.unscaledDeltaTime / FadeOutSeconds)
            {
                group.alpha = a;
                yield return null;
            }
            if (panel != null)
                Destroy(panel.gameObject);
            yield return new WaitForSecondsRealtime(GapSeconds);
            _showing = false;
        }

        // In a car the menus open over the passenger seat; a hint goes in front instead, just above the dashboard,
        // and rides along with the car.
        static void PlaceInCar(UiPanel panel, Transform head)
        {
            var ahead = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            if (ahead.sqrMagnitude < 1e-4f)
                ahead = Vector3.ProjectOnPlane(head.up, Vector3.up);
            ahead.Normalize();
            panel.transform.SetParent(UiPanel.Carrier, true);
            panel.transform.SetPositionAndRotation(head.position + ahead * InCarDistance + Vector3.up * InCarHeight, Quaternion.LookRotation(ahead, Vector3.up));
        }
    }
}
