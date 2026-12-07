using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using StreetVoyager.Core;
using StreetVoyager.Presentation;
using StreetVoyager.UI;

namespace StreetVoyager.Menus
{
    /// <summary>
    /// The first thing a user sees: the StreetVoyager wordmark, the chosen street, Play and Settings, on a menu
    /// in a light, open space with a floor grid. Play fades into the street scene; Settings (SettingsPanel) picks
    /// the street and how the session starts. Point with the right controller and pull the trigger, or use the mouse.
    /// The scene is made by StreetVoyager &gt; Build Start Screen (StartScreenBuilder), which fills in `scenes`.
    /// </summary>
    public class StartScreen : MonoBehaviour
    {
        [Tooltip("Every imported street scene (filled in by StartScreenBuilder)")]
        [SerializeField] private List<StreetCatalog.Entry> _scenes = new List<StreetCatalog.Entry>();

        public List<StreetCatalog.Entry> Scenes { get => _scenes; set => _scenes = value; }

        [Tooltip("Height of the menu's centre above the floor (metres)")]
        [SerializeField] float _menuHeight = 1.4f;

        // layout in millimetres, centre = (0, 0)
        const float Width = 1000f, Height = 800f;
        const float WordmarkWidth = 560f, WordmarkAspect = 2048f / 632f;   // the image's own size (it may be imported resized)
        const float CardWidth = 480f, CardPadding = 12f;
        const float CardTitleHeight = 34f, CardFactsHeight = 26f;
        const float Gap = 28f;              // between the tagline, the card and the buttons
        const float ButtonHeight = 72f;
        const float FloorExtent = 600f;   // metres from the centre to the floor's edge
        const float FadeSeconds = 0.5f;

        StreetCatalog _catalog;
        SettingsPanel _settings;
        UiPanel _panel;
        UiButton _card, _play;
        RawImage _preview;
        Text _streetTitle, _streetFacts, _status;
        bool _loading;
        Material _floorMaterial;

        void Awake()
        {
            // menus open in front of the head here (a street scene may have left these set)
            UiPanel.Carrier = null;
            UiPanel.SeatAnchor = null;
            _catalog = new StreetCatalog(_scenes);
        }

        void Start()
        {
            var cam = Camera.main;
            RenderSettings.skybox = null;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Theme.Background;
                cam.farClipPlane = Mathf.Max(cam.farClipPlane, FloorExtent + 200f);
            }
            BuildFloor();
            UiPointer.Ensure();
            UiFeedback.Volume = UserSettings.Volume;
            _catalog.Publish();
            Build();
            _settings = SettingsPanel.Create(transform, _catalog, Refresh);
            _panel.Show();

            // at a fixed height above the floor, not the head's at this instant (coming back from a street, the head
            // may not have settled yet)
            var at = _panel.transform.position;
            at.y = (cam != null ? cam.transform.root.position.y : 0f) + _menuHeight;
            _panel.transform.position = at;
        }

        void OnDestroy()
        {
            if (_floorMaterial != null)
                Destroy(_floorMaterial);
        }

        /// <summary>Opens the chosen street (the Play button; also EditorBridge "start").</summary>
        public void Play()
        {
            var street = _catalog.Current;
            if (_loading || street == null)
                return;
            _loading = true;
            Refresh();
            ScreenFade.FadeOutAndLoad(() => Session.Open(street.Scene), FadeSeconds);
        }

        /// <summary>Chooses street `index` (tests: EditorBridge "start 1").</summary>
        public void SelectForTest(int index)
        {
            _catalog.Selected = index;
            Refresh();
        }

        // ---------------------------------------------------------------- the menu

        void Build()
        {
            _panel = UiKit.CreatePanel("StartScreen", Width, Height, new Vector3(0f, -0.05f, 1.15f));
            _panel.AutoHideDistance = 0f;
            var background = _panel.GetComponent<Image>();
            if (background != null)
                background.color = Theme.PanelSolid;   // the light space would wash out a see-through panel
            var t = _panel.transform;
            float top = Height * 0.5f;

            float wordmarkHeight = WordmarkWidth / WordmarkAspect;
            var wordmark = Resources.Load<Texture2D>("StreetVoyager/Brand/wordmark");
            if (wordmark != null)
            {
                var image = new GameObject("Wordmark", typeof(RectTransform)) { layer = UiKit.Layer };
                image.transform.SetParent(t, false);
                var rt = (RectTransform)image.transform;
                rt.anchoredPosition = new Vector2(0f, top - 40f - wordmarkHeight * 0.5f);
                rt.sizeDelta = new Vector2(WordmarkWidth, wordmarkHeight);
                var raw = image.AddComponent<RawImage>();
                raw.texture = wordmark;
                raw.raycastTarget = false;
            }
            else
            {
                UiKit.Label(t, UiKit.AppTitle(Theme.Highlight), new Vector2(0f, top - 40f - wordmarkHeight * 0.5f), new Vector2(Width - 80f, wordmarkHeight),
                    Theme.FontSize.Title, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold).supportRichText = true;
            }
            float taglineY = top - 60f - wordmarkHeight;
            UiKit.Label(t, "Walk through recorded driving scenes, rebuilt with 3D Gaussian Splatting", new Vector2(0f, taglineY),
                new Vector2(Width - 80f, 30f), Theme.FontSize.Body, Theme.Muted);

            // the chosen street: pressing its card opens Settings, where it can be changed. Laid out top to bottom:
            // preview, title, facts, so nothing overlaps whatever the sizes.
            float previewHeight = (CardWidth - 2f * CardPadding) * 9f / 16f;
            float cardHeight = CardPadding + previewHeight + 8f + CardTitleHeight + 2f + CardFactsHeight + CardPadding;
            float cardTop = taglineY - 15f - Gap;
            float cardY = cardTop - cardHeight * 0.5f;
            _card = UiKit.Button(_panel, new Vector2(0f, cardY), new Vector2(CardWidth, cardHeight), null, null, OpenSettings);
            var preview = new GameObject("Preview", typeof(RectTransform)) { layer = UiKit.Layer };
            preview.transform.SetParent(_card.transform, false);
            var previewRect = (RectTransform)preview.transform;
            previewRect.anchoredPosition = new Vector2(0f, cardHeight * 0.5f - CardPadding - previewHeight * 0.5f);
            previewRect.sizeDelta = new Vector2(CardWidth - 2f * CardPadding, previewHeight);
            _preview = preview.AddComponent<RawImage>();
            _preview.raycastTarget = false;
            _streetTitle = UiKit.Label(_card.transform, "", new Vector2(0f, -cardHeight * 0.5f + CardPadding + CardFactsHeight + 2f + CardTitleHeight * 0.5f),
                new Vector2(CardWidth - 2f * CardPadding, CardTitleHeight),
                Theme.FontSize.Heading - 2, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            _streetFacts = UiKit.Label(_card.transform, "", new Vector2(0f, -cardHeight * 0.5f + CardPadding + CardFactsHeight * 0.5f),
                new Vector2(CardWidth - 2f * CardPadding, CardFactsHeight),
                Theme.FontSize.Label, Theme.Muted);

            float buttonsY = cardTop - cardHeight - Gap - ButtonHeight * 0.5f;
            _play = UiKit.Button(_panel, new Vector2(-100f, buttonsY), new Vector2(300f, ButtonHeight), UiKit.Icons.Play, "Play", Play,
                UiKit.Style.Accent, UiFeedback.Sound.Confirm);
            UiKit.Button(_panel, new Vector2(160f, buttonsY), new Vector2(180f, ButtonHeight), UiKit.Icons.Settings, "Settings", OpenSettings, UiKit.Style.Quiet);
            _status = UiKit.Label(t, "", new Vector2(0f, buttonsY), new Vector2(Width - 80f, ButtonHeight), Theme.FontSize.Heading, Theme.Highlight);
            UiKit.Label(t, "Point with the right controller and pull the trigger, or use the mouse", new Vector2(0f, -top + 30f),
                new Vector2(Width - 80f, 26f), Theme.FontSize.Small, Theme.Muted);
            Refresh();
        }

        /// <summary>Opens Settings in place of the menu (the Settings button and the street card).</summary>
        public void OpenSettings()
        {
            if (_loading || _settings.IsOpen)
                return;
            _settings.Open(_panel);
            _panel.gameObject.SetActive(false);
        }

        public void CloseSettings()
        {
            if (_settings.IsOpen)
                _settings.Close();
        }

        void Refresh()
        {
            if (_settings != null && !_settings.IsOpen && !_panel.IsOpen)
                _panel.Show();   // back from Settings
            var street = _catalog.Current;
            _preview.texture = street?.Preview;
            _preview.color = street?.Preview != null ? Color.white : Theme.NoPreview;
            _streetTitle.text = street != null ? street.Title : "No streets";
            _streetFacts.text = street != null ? $"{street.Facts} · {UserSettings.DetailNames[street.Level]} detail" : "";
            _card.Interactable = street != null;
            _play.gameObject.SetActive(!_loading && street != null);
            _status.text = street == null ? "No scenes: run StreetVoyager > Build Start Screen in the editor" : "";
        }

        // ---------------------------------------------------------------- the space

        // A large floor with thin lines every metre (shader StreetVoyager/Floor), fading into the background far out.
        void BuildFloor()
        {
            const int size = 256;
            const float lineStrength = 0.6f;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "Grid", anisoLevel = 8 };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float edge = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));
                    float line = Mathf.Clamp01(1.5f - edge);   // a line about 1.5 px wide at each cell edge
                    pixels[y * size + x] = Color.Lerp(Theme.Background, Theme.GridLines, line * lineStrength);
                }
            texture.SetPixels(pixels);
            texture.Apply(true);

            const float e = FloorExtent;
            var mesh = new Mesh
            {
                name = "Grid floor",
                vertices = new[] { new Vector3(-e, 0f, -e), new Vector3(-e, 0f, e), new Vector3(e, 0f, e), new Vector3(e, 0f, -e) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateBounds();
            var floor = new GameObject("Grid floor");
            floor.transform.SetParent(transform, false);
            floor.AddComponent<MeshFilter>().sharedMesh = mesh;
            _floorMaterial = new Material(Resources.Load<Shader>("StreetVoyager/Shaders/Floor")) { mainTexture = texture };
            floor.AddComponent<MeshRenderer>().sharedMaterial = _floorMaterial;

            // fog only far out, so the grid looks endless
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Theme.Background;
            RenderSettings.fogStartDistance = 10f;
            RenderSettings.fogEndDistance = 160f;
        }
    }
}
