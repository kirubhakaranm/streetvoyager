using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using StreetVoyager.Core;
using StreetVoyager.Presentation;
using StreetVoyager.UI;

namespace StreetVoyager.Menus
{
    /// <summary>
    /// The start screen's Settings: which street, its detail level, the view a session starts in, first-time tips and
    /// the spectator view. Every choice is saved at once (UserSettings); Done goes back to the start screen.
    /// </summary>
    public class SettingsPanel : MonoBehaviour
    {
        // layout in millimetres, centre = (0, 0)
        const float Width = 960f, Height = 700f;
        const float LabelX = -330f, ControlsX = 90f;
        const float RowHeight = 100f, ButtonHeight = 54f;

        static readonly string[] AllViews = { "Walk", "Driver", "Drone", "TopDown", "Tabletop" };
        static readonly string[] ViewLabels = { "Walk", "Driver", "Drone", "Top-down", "Tabletop" };

        StreetCatalog _catalog;
        Action _onDone;
        UiPanel _panel;
        Text _streetName;
        readonly UiButton[] _detail = new UiButton[3];
        readonly List<(string view, UiButton button)> _views = new List<(string, UiButton)>();
        UiButton _tips, _spectator;

        public bool IsOpen => _panel != null && _panel.IsOpen;

        /// <summary>Builds the panel (hidden); Open shows it.</summary>
        public static SettingsPanel Create(Transform parent, StreetCatalog catalog, Action onDone)
        {
            var settings = new GameObject("Settings").AddComponent<SettingsPanel>();
            settings.transform.SetParent(parent, false);
            settings._catalog = catalog;
            settings._onDone = onDone;
            settings.Build();
            return settings;
        }

        /// <summary>Shows the panel where `over` is (in front of the start screen).</summary>
        public void Open(UiPanel over)
        {
            Refresh();
            _panel.ShowAt(over);
        }

        public void Close()
        {
            _panel.Hide();
            _onDone?.Invoke();
        }

        void Build()
        {
            _panel = UiKit.CreatePanel("Settings", Width, Height, new Vector3(0f, -0.05f, 1.1f));
            _panel.AutoHideDistance = 0f;
            var background = _panel.GetComponent<Image>();
            if (background != null)
                background.color = Theme.PanelSolid;
            var t = _panel.transform;
            float top = Height * 0.5f;
            UiKit.Label(t, "Settings", new Vector2(0f, top - 50f), new Vector2(Width - 80f, 50f), Theme.FontSize.Heading, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);

            float y = top - 140f;
            RowLabel(t, "STREET", y);
            UiKit.Button(_panel, new Vector2(ControlsX - 270f, y), new Vector2(ButtonHeight, ButtonHeight), UiKit.Icons.PrevPage, null, () => StepStreet(-1));
            _streetName = UiKit.Label(t, "", new Vector2(ControlsX, y), new Vector2(460f, ButtonHeight), Theme.FontSize.Body, Theme.Text);
            UiKit.Button(_panel, new Vector2(ControlsX + 270f, y), new Vector2(ButtonHeight, ButtonHeight), UiKit.Icons.NextPage, null, () => StepStreet(1));

            y -= RowHeight;
            RowLabel(t, "DETAIL", y);
            for (int level = 0; level < _detail.Length; level++)
            {
                int chosen = level;
                _detail[level] = UiKit.Button(_panel, new Vector2(ControlsX + (level - 1) * 190f, y), new Vector2(175f, ButtonHeight), null,
                    UserSettings.DetailNames[level], () => { UserSettings.Detail = chosen; Refresh(); });
            }

            y -= RowHeight;
            RowLabel(t, "START IN", y);
            var offered = new List<int>();
            for (int i = 0; i < AllViews.Length; i++)
                if (StreetVoyagerConfig.Current.Offers(AllViews[i]))
                    offered.Add(i);
            float step = Mathf.Min(190f, 570f / Mathf.Max(1, offered.Count));
            for (int k = 0; k < offered.Count; k++)
            {
                string view = AllViews[offered[k]];
                var button = UiKit.Button(_panel, new Vector2(ControlsX + (k - (offered.Count - 1) * 0.5f) * step, y), new Vector2(step - 15f, ButtonHeight), null,
                    ViewLabels[offered[k]], () => { UserSettings.StartView = view; Refresh(); });
                _views.Add((view, button));
            }

            y -= RowHeight;
            RowLabel(t, "TIPS", y);
            _tips = UiKit.Button(_panel, new Vector2(ControlsX, y), new Vector2(240f, ButtonHeight), null, "Off", () => { UserSettings.ShowTips = !UserSettings.ShowTips; Refresh(); });

            y -= RowHeight;
            RowLabel(t, "SPECTATOR VIEW", y);
            _spectator = UiKit.Button(_panel, new Vector2(ControlsX, y), new Vector2(240f, ButtonHeight), null, "Off", () => { SpectatorView.On = !SpectatorView.On; Refresh(); });
            UiKit.Label(t, "The desktop window shows a steady camera (costs some frame rate)", new Vector2(ControlsX, y - 44f),
                new Vector2(600f, 26f), Theme.FontSize.Small, Theme.Muted);

            UiKit.Button(_panel, new Vector2(0f, -top + 60f), new Vector2(260f, 64f), UiKit.Icons.Done, "Done", Close, UiKit.Style.Accent, UiFeedback.Sound.Confirm);
            _panel.gameObject.SetActive(false);
        }

        static void RowLabel(Transform parent, string text, float y) =>
            UiKit.Label(parent, text, new Vector2(LabelX, y), new Vector2(220f, 30f), Theme.FontSize.Label, Theme.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);

        void StepStreet(int delta)
        {
            _catalog.Selected += delta;
            Refresh();
        }

        void Refresh()
        {
            var current = _catalog.Current;
            _streetName.text = current != null ? current.Title : "No streets imported";
            for (int level = 0; level < _detail.Length; level++)
            {
                bool has = _catalog.HasLevel(_catalog.Selected, level);
                _detail[level].Interactable = has;
                _detail[level].Selected = current != null && current.Level == level;   // the copy that will open
            }
            foreach (var (view, button) in _views)
                button.Selected = view == UserSettings.StartView;
            _tips.SetLabel(UserSettings.ShowTips ? "On" : "Off");
            _tips.Selected = UserSettings.ShowTips;
            _spectator.SetLabel(SpectatorView.On ? "On" : "Off");
            _spectator.Selected = SpectatorView.On;
        }
    }
}
