using System;
using UnityEngine;
using UnityEngine.UI;

namespace StreetVoyager.UI
{
    /// <summary>
    /// Builds the VR menus in code: translucent rounded panels, icon buttons and labels on world-space canvases.
    /// Units are millimetres (1 canvas unit = 1 mm); positions are relative to the panel centre, y up.
    /// Everything is generated at runtime (no prefabs, sprites or materials to import), and the panels live on the
    /// built-in UI layer so the Top-down theater view still shows them.
    /// </summary>
    public static class UiKit
    {
        public const int Layer = 5;   // built-in "UI" layer

        // Text detail on the world-space canvases (CanvasScaler.dynamicPixelsPerUnit): glyphs are drawn at about the
        // size the headset shows them at reading distance. Much more and they are scaled down 3-4 times
        // without mipmaps, so they sparkle and jitter as the head moves.
        public const float TextDetail = 1.3f;

        // a screen texture (the car's display, the camera wall) that stays smooth when seen small or at an angle:
        // mipmaps and trilinear, anisotropic filtering (else it shimmers in the headset)
        public static RenderTexture Smooth(RenderTexture rt)
        {
            rt.useMipMap = true;
            rt.autoGenerateMips = true;
            rt.filterMode = FilterMode.Trilinear;
            rt.anisoLevel = 4;
            return rt;
        }

        public enum Style { Normal, Accent, Danger, Quiet }

        // The app's name; V and R are tinted in titles (Street-V-oyage-R: the hidden "VR")
        public const string AppName = "StreetVoyager";

        public static string AppTitle(Color accent)
        {
            string hex = ColorUtility.ToHtmlStringRGB(accent);
            return $"Street<color=#{hex}>V</color>oyage<color=#{hex}>R</color>";
        }

        // Material Icons codepoints (https://fonts.google.com/icons)
        public static class Icons
        {
            public const string Replay = "", Rewind = "", Play = "", Pause = "", FastForward = "";
            public const string Walk = "", Car = "", Drone = "", Parking = "", Table = "";
            public const string Edit = "", Speed = "", VolumeUp = "", VolumeOff = "", Help = "";
            public const string Close = "", Add = "", Remove = "", Recorded = "";
            public const string Left = "", Up = "", Down = "", Right = "";
            public const string TurnLeft = "", TurnRight = "", Copy = "", Delete = "";
            public const string Reset = "", Exit = "";
            public const string Camera = "\uE412", Video = "\uE04B", Show = "\uE8F4";
            public const string Hide = "\uE8F5", Done = "\uE876", Back = "\uE5C4", PrevPage = "\uE5CB", NextPage = "\uE5CC", Explore = "\uE87A";
            public const string Settings = "\uE8B8";
        }

        static Font s_textFont, s_iconFont;
        static Sprite s_rounded;

        public static Font TextFont => s_textFont != null ? s_textFont : (s_textFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        // null when the icon font is missing: buttons then show their label only
        public static Font IconFont => s_iconFont != null ? s_iconFont : (s_iconFont = Resources.Load<Font>("StreetVoyager/Icons/MaterialIcons-Regular"));

        // White rounded rectangle, 9-sliced so any size keeps round corners.
        public static Sprite Rounded
        {
            get
            {
                if (s_rounded != null)
                    return s_rounded;
                const int size = 64, radius = 24;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "UiRounded" };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        // distance outside the inner rectangle, anti-aliased over one pixel
                        float dx = Mathf.Max(radius - (x + 0.5f), (x + 0.5f) - (size - radius), 0f);
                        float dy = Mathf.Max(radius - (y + 0.5f), (y + 0.5f) - (size - radius), 0f);
                        float a = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                        px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                    }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                s_rounded = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                    SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
                return s_rounded;
            }
        }

        public static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        public static Color ColorFor(Style style) => style switch
        {
            Style.Accent => Theme.Accent,
            Style.Danger => Theme.Danger,
            Style.Quiet => Theme.Quiet,
            _ => Theme.Button,
        };

        // ---------------------------------------------------------------- builders

        public static UiPanel CreatePanel(string name, float widthMm, float heightMm, Vector3 headOffset)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = Layer;
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(widthMm, heightMm);
            rt.localScale = Vector3.one * 0.001f;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = TextDetail;
            var bg = go.AddComponent<Image>();
            bg.sprite = Rounded;
            bg.type = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 0.8f;
            bg.color = Theme.Panel;
            bg.raycastTarget = false;
            var panel = go.AddComponent<UiPanel>();
            panel.HeadOffset = headOffset;
            go.SetActive(false);
            return panel;
        }

        public static Text Label(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, Color color,
            TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.layer = Layer;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var t = go.AddComponent<Text>();
            t.font = TextFont;
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        // A button's label never spills out of it: one line, shrunk to fit (never above its own size).
        // UiButton.SetLabel and callers that change the font size keep this (best fit works from the max size).
        public static void FitInside(Text t, int maxSize)
        {
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 10;
            t.resizeTextMaxSize = maxSize;
        }

        // One line that shrinks to fit the label's width (never spills out of its button); refits when the
        // text changes (e.g. Display's "Top view" / "Cameras")
        public static void FitOneLine(Text t, int maxSize)
        {
            t.resizeTextForBestFit = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var fit = t.GetComponent<OneLineFit>();
            if (fit == null)
                fit = t.gameObject.AddComponent<OneLineFit>();
            fit.MaxSize = maxSize;
            fit.Refit();
        }

        public class OneLineFit : MonoBehaviour
        {
            [SerializeField] private int _maxSize = 20;

            public int MaxSize { get => _maxSize; set => _maxSize = value; }
            Text _text;
            string _last;
            float _width;

            public void Refit()
            {
                if (_text == null)
                    _text = GetComponent<Text>();
                _last = _text.text;
                float width = _width = _text.rectTransform.rect.width;
                if (width <= 0f)
                    width = _text.rectTransform.sizeDelta.x;
                int size = _maxSize;
                _text.fontSize = size;
                while (size > 10 && _text.preferredWidth > width)
                    _text.fontSize = --size;
            }

            void LateUpdate()
            {
                if (_text != null && (_text.text != _last || !Mathf.Approximately(_text.rectTransform.rect.width, _width)))
                    Refit();
            }
        }

        public static Image Box(Transform parent, Vector2 pos, Vector2 size, Color color, float cornerScale = 2f)
        {
            var go = new GameObject("Box", typeof(RectTransform));
            go.layer = Layer;
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.sprite = Rounded;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = cornerScale;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        // Icon and/or label; with both, the icon sits left of the label (wide buttons) or above it (tall buttons).
        public static UiButton Button(UiPanel panel, Vector2 pos, Vector2 size, string icon, string label, Action onClick,
            Style style = Style.Normal, UiFeedback.Sound sound = UiFeedback.Sound.Click)
        {
            if (icon == Icons.Close && string.IsNullOrEmpty(label))
            {
                // every close X: red and bigger, easier to hit ; callers leave room for 60 mm
                size = Vector2.Max(size, new Vector2(60f, 60f));
                style = Style.Danger;
            }
            var bg = Box(panel.transform, pos, size, ColorFor(style));
            bg.gameObject.name = "Button " + (label ?? icon);
            var b = bg.gameObject.AddComponent<UiButton>();
            b.Background = bg;
            b.Style = style;
            b.OnClick = onClick;
            b.Sound = sound;

            bool hasIcon = !string.IsNullOrEmpty(icon) && IconFont != null;
            bool hasLabel = !string.IsNullOrEmpty(label);
            bool stacked = hasIcon && hasLabel && size.y >= 70f;
            int iconSize = (int)Mathf.Min(size.y * (stacked ? 0.45f : 0.62f), 44f);
            if (hasIcon)
            {
                var iconPos = !hasLabel ? Vector2.zero
                    : stacked ? new Vector2(0f, size.y * 0.15f)
                    : new Vector2(-size.x * 0.5f + iconSize * 0.5f + 12f, 0f);
                b.Icon = Label(bg.transform, icon, iconPos, new Vector2(iconSize * 1.4f, iconSize * 1.4f), iconSize, Theme.Text);
                b.Icon.font = IconFont;
            }
            if (hasLabel)
            {
                int fontSize = (int)Mathf.Clamp(size.y * (stacked ? 0.22f : 0.4f), 16f, 26f);
                var labelPos = stacked ? new Vector2(0f, -size.y * 0.27f)
                    : hasIcon ? new Vector2(iconSize * 0.5f + 4f, 0f) : Vector2.zero;
                var labelSize = new Vector2(size.x - (hasIcon && !stacked ? iconSize + 20f : 10f), size.y);
                b.Label = Label(bg.transform, label, labelPos, labelSize, fontSize, Theme.Text);
                if (stacked)
                {
                    // the label spans the button's width, so it follows when a menu narrows the button
                    var r = b.Label.rectTransform;
                    r.anchorMin = new Vector2(0f, 0.5f);
                    r.anchorMax = new Vector2(1f, 0.5f);
                    r.sizeDelta = new Vector2(-8f, labelSize.y);
                    r.anchoredPosition = labelPos;
                }
                FitOneLine(b.Label, fontSize);
            }
            panel.Register(b);
            return b;
        }
    }
}
