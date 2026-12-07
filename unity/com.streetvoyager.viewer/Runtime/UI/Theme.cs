using UnityEngine;

namespace StreetVoyager.UI
{
    /// <summary>
    /// The look of every menu in one place: colours and font sizes. Menus are built in code (UiKit), so changing a
    /// value here restyles the whole app.
    /// </summary>
    public static class Theme
    {
        // ---------------------------------------------------------------- panels and buttons

        public static readonly Color Panel = new Color(0.07f, 0.09f, 0.12f, 0.72f);
        public static readonly Color PanelSolid = new Color(0.07f, 0.09f, 0.12f, 0.96f);   // over a bright background
        public static readonly Color Button = new Color(0.22f, 0.27f, 0.35f, 0.92f);
        public static readonly Color Quiet = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color HoverTint = new Color(1f, 1f, 1f, 0.2f);
        public static readonly Color Divider = new Color(1f, 1f, 1f, 0.12f);

        // The brand teal (#6fe3d6, the V and R of the wordmark) for every highlight, ray and glow; a deeper teal of
        // the same hue (#0f9e92) fills accent buttons so white text stays readable on them.
        public static readonly Color Teal = new Color(0.435f, 0.89f, 0.839f);
        public static readonly Color TealDeep = new Color(0.059f, 0.62f, 0.573f, 0.95f);
        public static readonly Color Accent = TealDeep;
        public static readonly Color Highlight = Teal;

        public static readonly Color Danger = new Color(0.78f, 0.24f, 0.24f, 0.95f);
        public static readonly Color Good = new Color(0.55f, 0.95f, 0.6f);
        public static readonly Color Warn = new Color(1f, 0.85f, 0.4f);

        // ---------------------------------------------------------------- text

        public static readonly Color Text = new Color(0.95f, 0.97f, 1f);
        public static readonly Color TextDisabled = new Color(1f, 1f, 1f, 0.35f);
        public static readonly Color Muted = new Color(0.66f, 0.72f, 0.8f);

        /// <summary>Font sizes in canvas units (1 unit = 1 mm on the world-space menus).</summary>
        public static class FontSize
        {
            public const int Title = 40;
            public const int Heading = 28;
            public const int Body = 20;
            public const int Label = 17;
            public const int Small = 15;
            public const int Caption = 13;
        }

        // ---------------------------------------------------------------- start screen

        public static readonly Color Background = new Color(0.97f, 0.97f, 0.97f);
        public static readonly Color GridLines = new Color(0.78f, 0.78f, 0.8f);
        public static readonly Color NoPreview = new Color(0.15f, 0.18f, 0.22f);   // a card whose scene has no preview image
    }
}
