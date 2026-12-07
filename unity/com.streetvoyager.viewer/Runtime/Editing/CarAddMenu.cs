using System.Collections.Generic;
using GaussianSplatting.Runtime;
using UnityEngine;
using UnityEngine.UI;
using StreetVoyager.Core;
using StreetVoyager.Playback;
using StreetVoyager.UI;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// The scene panel, shown while editing with nothing selected: pages of car cards to add (the car library's
    /// complete cars first, then the scene's own), plus Reset scene and Done. Picking a card arms it; the next
    /// trigger pull on the road drops a copy there (CarPlacement). Picking it again cancels.
    /// </summary>
    public class CarAddMenu
    {
        // layout in millimetres, centre = (0, 0)
        const float Width = 580f, Height = 480f;
        const int Columns = 4, Rows = 2, CardsPerPage = Columns * Rows;
        const float CardWidth = 128f, CardHeight = 100f;
        static readonly Vector2 FirstCard = new Vector2(-204f, 72f);
        static readonly Vector2 CardStep = new Vector2(136f, -108f);
        const int CarRenderOrder = 1;   // cars draw after the background (SceneImporter: background 0, objects 1)

        readonly CarEditor _editor;
        readonly List<TrackPlayer.Car> _choices = new List<TrackPlayer.Car>();
        readonly Dictionary<TrackPlayer.Car, (string label, Texture2D image)> _looks = new Dictionary<TrackPlayer.Car, (string, Texture2D)>();
        readonly List<UiButton> _cards = new List<UiButton>();
        readonly Text _pageLabel, _hint;
        int _page;

        public UiPanel Panel { get; }

        /// <summary>The car picked to add, waiting to be dropped on the road; null when none is.</summary>
        public TrackPlayer.Car Template { get; private set; }

        int PageCount => Mathf.Max(1, (_choices.Count + CardsPerPage - 1) / CardsPerPage);

        public CarAddMenu(CarEditor editor, CarLibrary library, List<CarThumbnail> thumbnails, Vector3 headOffset)
        {
            _editor = editor;
            CollectChoices(library, thumbnails);

            Panel = UiKit.CreatePanel("SceneEditPanel", Width, Height, headOffset);
            Panel.ComesBack = true;   // turned away from it while editing (on the table): it comes back beside the gaze
            var t = Panel.transform;
            UiKit.Label(t, "Edit scene", new Vector2(-120f, 175f), new Vector2(300f, 40f), Theme.FontSize.Heading, Theme.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiKit.Label(t, "ADD A CAR", new Vector2(-206f, 128f), new Vector2(140f, 24f), Theme.FontSize.Label, Theme.Muted, TextAnchor.MiddleLeft, FontStyle.Bold);
            for (int i = 0; i < CardsPerPage; i++)
                _cards.Add(MakeCard(i));
            UiKit.Button(Panel, new Vector2(150f, 128f), new Vector2(44f, 36f), UiKit.Icons.PrevPage, null, () => TurnPage(-1), UiKit.Style.Quiet);
            _pageLabel = UiKit.Label(t, "", new Vector2(196f, 128f), new Vector2(48f, 30f), Theme.FontSize.Small, Theme.Muted);
            UiKit.Button(Panel, new Vector2(242f, 128f), new Vector2(44f, 36f), UiKit.Icons.NextPage, null, () => TurnPage(1), UiKit.Style.Quiet);
            _hint = UiKit.Label(t, "", new Vector2(0f, -118f), new Vector2(Width - 40f, 44f), Theme.FontSize.Label, Theme.Warn);
            _editor.AddPanelControls(Panel, 256f, -198f, "Reset scene", () =>
            {
                _editor.DetachOutlines();
                SetPlacing(null);
                _editor.Player.ResetAll();
                _editor.Select(null);
            });
            ShowPage(0);
        }

        /// <summary>Arms a car to add (null disarms) and shows what the trigger will do.</summary>
        public void SetPlacing(TrackPlayer.Car template)
        {
            Template = template;
            _hint.text = template == null ? "Pick a car, then point at the road and pull the trigger"
                : $"Placing {Label(template)}: point at the road, pull the trigger\n(press {Label(template)} again to cancel)";
            for (int i = 0; i < _cards.Count; i++)
            {
                int c = _page * CardsPerPage + i;
                _cards[i].Selected = template != null && c < _choices.Count && _choices[c] == template;
            }
        }

        /// <summary>Tests: menu car `index` (clamped).</summary>
        public TrackPlayer.Car Choice(int index) => _choices[Mathf.Clamp(index, 0, _choices.Count - 1)];

        public string DescribeChoices()
        {
            var names = new List<string>();
            for (int i = 0; i < _choices.Count; i++)
                names.Add($"{i}={_choices[i].Name}");
            return string.Join(" ", names);
        }

        string Label(TrackPlayer.Car template) => _looks.TryGetValue(template, out var look) ? look.label : template.Name;

        // the library's complete cars first (hidden templates, copied when placed), then the scene's own
        void CollectChoices(CarLibrary library, List<CarThumbnail> thumbnails)
        {
            if (library != null)
                foreach (var e in library.Cars)
                    if (e.Asset != null)
                    {
                        var template = LibraryTemplate(e);
                        _choices.Add(template);
                        _looks[template] = (e.Label, e.Thumbnail);
                    }
            foreach (var car in _editor.Player.Cars)
                if (!car.IsCopy && !car.IsEgo)
                {
                    _choices.Add(car);
                    var thumb = thumbnails.Find(x => x.Name == car.Name);
                    _looks[car] = (car.Name.Replace('_', ' '), thumb?.Image);
                }
        }

        // A card: thumbnail above, name below.
        UiButton MakeCard(int slot)
        {
            var pos = FirstCard + new Vector2(CardStep.x * (slot % Columns), CardStep.y * (slot / Columns));
            var card = UiKit.Button(Panel, pos, new Vector2(CardWidth, CardHeight), null, null, () => PickCard(slot));
            var image = new GameObject("Thumbnail", typeof(RectTransform)) { layer = UiKit.Layer };
            image.transform.SetParent(card.transform, false);
            var rt = (RectTransform)image.transform;
            rt.anchoredPosition = new Vector2(0f, 12f);
            rt.sizeDelta = new Vector2(CardWidth - 10f, (CardWidth - 10f) * 9f / 16f);
            image.AddComponent<RawImage>().raycastTarget = false;
            UiKit.Label(card.transform, "", new Vector2(0f, -38f), new Vector2(CardWidth - 6f, 20f), Theme.FontSize.Caption, Theme.Text).name = "Name";
            return card;
        }

        void TurnPage(int delta) => ShowPage((_page + delta + PageCount) % PageCount);

        void ShowPage(int page)
        {
            _page = page;
            for (int i = 0; i < _cards.Count; i++)
            {
                int c = page * CardsPerPage + i;
                var card = _cards[i];
                bool used = c < _choices.Count;
                card.gameObject.SetActive(used);
                if (!used)
                    continue;
                var look = _looks[_choices[c]];
                var raw = card.GetComponentInChildren<RawImage>(true);
                raw.texture = look.image;
                raw.color = look.image != null ? Color.white : Theme.NoPreview;
                card.transform.Find("Name").GetComponent<Text>().text = look.label;
            }
            _pageLabel.text = $"{page + 1}/{PageCount}";
            SetPlacing(Template);
        }

        void PickCard(int slot)
        {
            int c = _page * CardsPerPage + slot;
            if (c < _choices.Count)
                SetPlacing(Template == _choices[c] ? null : _choices[c]);
        }

        // A hidden copy of a library car under the player, cloned (and shown) when placed.
        TrackPlayer.Car LibraryTemplate(CarLibrary.Entry e)
        {
            var player = _editor.Player;
            var go = new GameObject($"lib_{e.Id}");
            go.SetActive(false);
            go.transform.SetParent(player.transform, false);
            var r = go.AddComponent<GaussianSplatRenderer>();
            // A renderer added from code has no shader references (the editor fills them in on components it
            // creates), so they are copied from one of the scene's own car renderers. Not the background's: its
            // render order is 0, and a car drawn in that order can end up behind it, looking see-through.
            var source = SourceRenderer(player, r);
            if (source != null)
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), r);
            r.m_Asset = e.Asset;
            r.m_RenderOrder = CarRenderOrder;
            var marker = go.AddComponent<SplatObject>();
            marker.ObjectRole = SplatObject.Role.Object;
            marker.ObjectId = e.Id;
            marker.ObjectClass = "vehicle";
            var car = new TrackPlayer.Car { Name = e.Label.Replace(' ', '_'), Target = go.transform };
            CarSelection.EnsureCollider(car);
            return car;
        }

        static GaussianSplatRenderer SourceRenderer(TrackPlayer player, GaussianSplatRenderer except)
        {
            GaussianSplatRenderer any = null;
            foreach (var other in player.GetComponentsInChildren<GaussianSplatRenderer>(true))
            {
                if (other == except)
                    continue;
                any ??= other;
                var mark = other.GetComponent<SplatObject>();
                if (mark != null && mark.ObjectRole == SplatObject.Role.Object)
                    return other;
            }
            return any;
        }
    }
}
