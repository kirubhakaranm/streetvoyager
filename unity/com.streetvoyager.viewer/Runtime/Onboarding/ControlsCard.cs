using System;
using UnityEngine;
using StreetVoyager.UI;

namespace StreetVoyager.Onboarding
{
    /// <summary>
    /// The Controls card: a map of the controllers next to the Home menu, one short row per action. It only lists
    /// what works right now (on foot, riding, or editing cars), and pointing at a row lights up its buttons on the
    /// controller models (ControllerHint), so people learn by looking at their hands instead of reading.
    /// Opened with the Home menu's Help button, and by itself on arrival in a street while tips are on.
    /// </summary>
    public class ControlsCard : MonoBehaviour
    {
        /// <summary>What the viewer is doing, which decides the rows shown.</summary>
        public enum Context { Foot, Ride, Edit }

        [Flags]
        enum When { Foot = 1, Ride = 2, Edit = 4, Always = Foot | Ride }

        struct Row
        {
            public string Icon, Text;
            public When When;
            public ControllerHint.Part? Left, Right;
        }

        static readonly Row[] Rows =
        {
            new Row { Icon = UiKit.Icons.Help, Text = "<b>Menu</b>  open / close it", When = When.Always | When.Edit, Left = ControllerHint.Part.Menu },
            new Row { Icon = UiKit.Icons.Done, Text = "<b>Press a button</b>  point, pull the trigger", When = When.Always, Right = ControllerHint.Part.Trigger },
            new Row { Icon = UiKit.Icons.Walk, Text = "<b>Walk</b>  left stick · <b>turn</b>  right stick", When = When.Foot, Left = ControllerHint.Part.Stick, Right = ControllerHint.Part.Stick },
            new Row { Icon = UiKit.Icons.Up, Text = "<b>Up / down</b>  B / A", When = When.Foot, Right = ControllerHint.Part.Secondary },
            new Row { Icon = UiKit.Icons.Speed, Text = "<b>Walk faster / slower</b>  Y / X", When = When.Foot, Left = ControllerHint.Part.Secondary },
            new Row { Icon = UiKit.Icons.Pause, Text = "<b>Pause / play</b>  right trigger, away from menus", When = When.Always, Right = ControllerHint.Part.Trigger },
            new Row { Icon = UiKit.Icons.Rewind, Text = "<b>Rewind</b>  hold right grip · <b>fast-forward</b>  left grip", When = When.Always, Left = ControllerHint.Part.Grip, Right = ControllerHint.Part.Grip },
            new Row { Icon = UiKit.Icons.Replay, Text = "<b>Replay</b>  left trigger", When = When.Always, Left = ControllerHint.Part.Trigger },
            new Row { Icon = UiKit.Icons.Drone, Text = "<b>Next view</b>  click the right stick", When = When.Always, Right = ControllerHint.Part.Stick },
            new Row { Icon = UiKit.Icons.Edit, Text = "<b>Edit cars</b>  click the left stick", When = When.Foot, Left = ControllerHint.Part.Stick },
            new Row { Icon = UiKit.Icons.Car, Text = "<b>Select a car</b>  point at it, pull the trigger", When = When.Edit, Right = ControllerHint.Part.Trigger },
            new Row { Icon = UiKit.Icons.Up, Text = "<b>Drag it</b>  hold the right grip", When = When.Edit, Right = ControllerHint.Part.Grip },
            new Row { Icon = UiKit.Icons.TurnLeft, Text = "<b>While dragging</b>  left stick turns, right slides", When = When.Edit, Left = ControllerHint.Part.Stick, Right = ControllerHint.Part.Stick },
        };

        // layout in millimetres, centre = (0, 0)
        const float Width = 520f, Height = 560f;
        const float RowWidth = 480f, RowHeight = 44f, RowStep = 46f, FirstRowY = 165f;

        UiPanel _panel;
        readonly UiButton[] _rows = new UiButton[Rows.Length];
        int _lit = -1;          // the row whose buttons are lit on the controllers (-1: none)
        int _testRow = -1;      // tests: act as if pointing at this row

        public bool IsOpen => _panel != null && _panel.IsOpen;
        public void Show() => _panel.Show();
        public void Hide() => _panel.Hide();
        public void Toggle() => _panel.Toggle();
        public void SnapToRest() => _panel.SnapToRest();

        /// <summary>Builds the card (hidden) to the right of `beside`.</summary>
        public static ControlsCard Create(Transform parent, UiPanel beside, Vector3 headOffset)
        {
            var card = new GameObject("Controls card").AddComponent<ControlsCard>();
            card.transform.SetParent(parent, false);
            card.Build(beside, headOffset);
            return card;
        }

        void Build(UiPanel beside, Vector3 headOffset)
        {
            _panel = UiKit.CreatePanel("ControlsCard", Width, Height, headOffset);
            _panel.Beside = beside;   // next to the Home menu, not wherever the gaze is when it opens
            var t = _panel.transform;
            float top = Height * 0.5f;
            UiKit.Label(t, "Controls", new Vector2(-110f, top - 35f), new Vector2(260f, 40f), Theme.FontSize.Heading, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.Button(_panel, new Vector2(215f, top - 35f), new Vector2(60f, 60f), UiKit.Icons.Close, null, Hide, UiKit.Style.Quiet);
            UiKit.Label(t, "Point at a row, then look at your controllers", new Vector2(-20f, top - 80f), new Vector2(440f, 30f),
                Theme.FontSize.Label, Theme.Highlight, TextAnchor.MiddleLeft);
            for (int i = 0; i < Rows.Length; i++)
            {
                var b = UiKit.Button(_panel, Vector2.zero, new Vector2(RowWidth, RowHeight), Rows[i].Icon, " ", () => { }, UiKit.Style.Quiet, UiFeedback.Sound.None);
                b.Label.text = Rows[i].Text;
                b.Label.supportRichText = true;
                b.Label.alignment = TextAnchor.MiddleLeft;
                b.Label.resizeTextForBestFit = false;
                b.Label.horizontalOverflow = HorizontalWrapMode.Wrap;
                var fit = b.Label.GetComponent<UiKit.OneLineFit>();
                if (fit != null)
                    Destroy(fit);   // rich text: sized by hand
                b.Label.fontSize = Theme.FontSize.Label;
                _rows[i] = b;
            }
            _panel.gameObject.SetActive(false);
        }

        /// <summary>Call every frame: shows the rows for `now`, and lights the buttons of the row pointed at.</summary>
        public void Refresh(Context now)
        {
            var mask = now == Context.Edit ? When.Edit : now == Context.Ride ? When.Ride : When.Foot;
            int lit = -1, shown = 0;
            for (int i = 0; i < Rows.Length; i++)
            {
                bool on = (Rows[i].When & mask) != 0;
                var b = _rows[i];
                if (b.gameObject.activeSelf != on)
                    b.gameObject.SetActive(on);
                if (!on)
                    continue;
                b.Rect.anchoredPosition = new Vector2(0f, FirstRowY - RowStep * shown++);
                if (IsOpen && (b.Hover || i == _testRow))
                    lit = i;
            }
            if (lit == _lit)
                return;
            if (_lit >= 0)
            {
                ControllerHint.HideAll();
                _rows[_lit].Selected = false;
            }
            _lit = lit;
            if (lit >= 0)
            {
                if (Rows[lit].Left.HasValue)
                    ControllerHint.Show(false, Rows[lit].Left.Value);
                if (Rows[lit].Right.HasValue)
                    ControllerHint.Show(true, Rows[lit].Right.Value);
                _rows[lit].Selected = true;
            }
        }

        /// <summary>Tests (EditorBridge "controller-test help &lt;row&gt;"): open, as if pointing at that row.</summary>
        public string PointAtRowForTest(int row)
        {
            Show();
            _testRow = row;
            return $"controls open, pointing at row {row}: {(row >= 0 && row < Rows.Length ? Rows[row].Text : "-")}";
        }
    }
}
