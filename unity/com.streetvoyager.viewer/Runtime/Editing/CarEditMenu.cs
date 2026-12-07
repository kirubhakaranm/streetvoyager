using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;
using StreetVoyager.Playback;
using StreetVoyager.UI;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// The car panel, shown while a car is selected: its speed (slower, faster, park, back to the recorded
    /// timing), small moves and turns relative to its heading, and duplicate, reset or delete. Every change
    /// applies from the current moment on (TrackPlayer re-anchors the rest of the path).
    /// </summary>
    public class CarEditMenu
    {
        // layout in millimetres, centre = (0, 0)
        const float Width = 580f, Height = 420f;
        const float SectionX = -206f;
        static readonly Vector2 SmallButton = new Vector2(56f, 52f);
        static readonly Vector2 WideButton = new Vector2(172f, 52f);

        static readonly float[] SpeedStepsMph = { -20, -10, 0, 10, 20, 30, 40, 50, 60, 70, 80 };
        static readonly Regex CopySuffix = new Regex(@"_copy\d+$");

        readonly CarEditor _editor;
        readonly Text _title, _speed;
        readonly UiButton _park, _recorded, _duplicate, _delete;

        public UiPanel Panel { get; }

        TrackPlayer Player => _editor.Player;

        public CarEditMenu(CarEditor editor, Vector3 headOffset)
        {
            _editor = editor;
            Panel = UiKit.CreatePanel("CarEditPanel", Width, Height, headOffset);
            Panel.ComesBack = true;   // turned away from it while editing (on the table): it comes back beside the gaze
            var t = Panel.transform;
            _title = UiKit.Label(t, "", new Vector2(-90f, 175f), new Vector2(300f, 40f), Theme.FontSize.Heading, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.FitOneLine(_title, Theme.FontSize.Heading);
            UiKit.Button(Panel, new Vector2(150f, 175f), new Vector2(110f, 44f), UiKit.Icons.Back, "Back", () => _editor.Select(null), UiKit.Style.Quiet);

            Section(t, "SPEED", 135f);
            UiKit.Button(Panel, new Vector2(-250f, 95f), SmallButton, UiKit.Icons.Remove, null, () => StepSpeed(-1));
            _speed = UiKit.Label(t, "", new Vector2(-155f, 95f), new Vector2(130f, 52f), Theme.FontSize.Heading, Theme.Good);
            UiKit.Button(Panel, new Vector2(-60f, 95f), SmallButton, UiKit.Icons.Add, null, () => StepSpeed(+1));
            _park = UiKit.Button(Panel, new Vector2(70f, 95f), new Vector2(130f, 52f), UiKit.Icons.Parking, "Park",
                () => Player.SetSpeedMph(_editor.Selected, 0f), UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            _recorded = UiKit.Button(Panel, new Vector2(212f, 95f), new Vector2(140f, 52f), UiKit.Icons.Recorded, "Recorded",
                () => Player.SetSpeedMph(_editor.Selected, null));

            Section(t, "MOVE", 50f);
            UiKit.Button(Panel, new Vector2(-250f, 10f), SmallButton, UiKit.Icons.Left, null, () => Nudge(-1f, 0f, 0f));
            UiKit.Button(Panel, new Vector2(-188f, 10f), SmallButton, UiKit.Icons.Up, null, () => Nudge(0f, 1f, 0f));
            UiKit.Button(Panel, new Vector2(-126f, 10f), SmallButton, UiKit.Icons.Down, null, () => Nudge(0f, -1f, 0f));
            UiKit.Button(Panel, new Vector2(-64f, 10f), SmallButton, UiKit.Icons.Right, null, () => Nudge(1f, 0f, 0f));
            UiKit.Button(Panel, new Vector2(70f, 10f), new Vector2(130f, 52f), UiKit.Icons.TurnLeft, "Turn", () => Nudge(0f, 0f, -_editor.TurnStep));
            UiKit.Button(Panel, new Vector2(212f, 10f), new Vector2(140f, 52f), UiKit.Icons.TurnRight, "Turn", () => Nudge(0f, 0f, _editor.TurnStep));

            Section(t, "CAR", -35f);
            _duplicate = UiKit.Button(Panel, new Vector2(-185f, -75f), WideButton, UiKit.Icons.Copy, "Duplicate", Duplicate, UiKit.Style.Normal, UiFeedback.Sound.Confirm);
            UiKit.Button(Panel, new Vector2(0f, -75f), WideButton, UiKit.Icons.Reset, "Reset car", () => Player.ResetCar(_editor.Selected));
            _delete = UiKit.Button(Panel, new Vector2(185f, -75f), WideButton, UiKit.Icons.Delete, "Delete", _editor.DeleteSelected, UiKit.Style.Danger, UiFeedback.Sound.Danger);

            UiKit.Box(t, new Vector2(0f, -120f), new Vector2(Width - 40f, 2f), Theme.Divider, 8f);
            _editor.AddPanelControls(Panel, 256f, -165f, "Reset all", () =>
            {
                _editor.DetachOutlines();
                Player.ResetAll();
                _editor.Select(null);
            });
        }

        /// <summary>Shows the selected car's name and speed.</summary>
        public void Refresh(TrackPlayer.Car car)
        {
            var name = car.IsEgo ? "Ego car (recording car)" : CopySuffix.Replace(car.Name, "").Replace('_', ' ');
            _title.text = name + (car.Deleted ? "  (deleted)" : car.IsAdded ? "  (added)" : "");
            _duplicate.Interactable = _delete.Interactable = !car.IsEgo;   // one recording car, always there
            var mph = Player.SpeedMph(car);
            _speed.text = mph == null ? $"~{Player.RecordedSpeedMph(car):0} mph"
                : Mathf.Approximately(mph.Value, 0f) ? "Parked"
                : mph.Value < 0f ? $"Reverse {-mph.Value:0}"
                : $"{mph.Value:0} mph";
            _park.Selected = mph != null && Mathf.Approximately(mph.Value, 0f);
            _recorded.Selected = mph == null;
        }

        /// <summary>One step up or down the speed ladder (-20 ... 80 mph).</summary>
        public void StepSpeed(int direction)
        {
            var car = _editor.Selected;
            bool wasRecorded = Player.SpeedMph(car) == null;
            float current = Player.SpeedMph(car) ?? Mathf.Round(Player.RecordedSpeedMph(car) / 10f) * 10f;
            int i = 0;
            for (int k = 1; k < SpeedStepsMph.Length; k++)
                if (Mathf.Abs(SpeedStepsMph[k] - current) < Mathf.Abs(SpeedStepsMph[i] - current))
                    i = k;
            // from the recorded speed, the first press lands on the nearest step in that direction
            bool landsOnNearest = wasRecorded && ((direction > 0 && SpeedStepsMph[i] > current) || (direction < 0 && SpeedStepsMph[i] < current));
            if (!landsOnNearest)
                i = Mathf.Clamp(i + direction, 0, SpeedStepsMph.Length - 1);
            Player.SetSpeedMph(car, SpeedStepsMph[i]);
        }

        /// <summary>Moves the selected car relative to its own heading (in nudge steps) and/or turns it, from now on.</summary>
        public void Nudge(float right, float forward, float turnDegrees)
        {
            var car = _editor.Selected;
            if (car == null || !car.Target.gameObject.activeInHierarchy)
                return;
            var t = car.Target;
            var fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
            var rgt = Vector3.Cross(Vector3.up, fwd);
            var worldPos = t.position + (rgt * right + fwd * forward) * _editor.NudgeStep * _editor.SceneScale;
            var worldRot = Quaternion.AngleAxis(turnDegrees, Vector3.up) * t.rotation;
            Player.Reanchor(car, t.parent.InverseTransformPoint(worldPos), Quaternion.Inverse(t.parent.rotation) * worldRot);
        }

        void Duplicate()
        {
            var car = _editor.Selected;
            if (car == null || car.IsEgo)
                return;
            _editor.DetachOutlines();
            var worldOffset = car.Target.right * _editor.DuplicateOffset * _editor.SceneScale;
            var copy = Player.Duplicate(car, car.Target.parent.InverseTransformVector(worldOffset));
            CarSelection.EnsureCollider(copy);
            _editor.Select(copy);
        }

        static void Section(Transform panel, string title, float y) =>
            UiKit.Label(panel, title, new Vector2(SectionX, y), new Vector2(140f, 24f), Theme.FontSize.Label, Theme.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);
    }
}
