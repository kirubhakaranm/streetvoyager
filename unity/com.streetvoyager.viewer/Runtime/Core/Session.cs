using UnityEngine;
using UnityEngine.SceneManagement;
using StreetVoyager.Onboarding;
using StreetVoyager.Presentation;

namespace StreetVoyager.Core
{
    /// <summary>
    /// Moving between the start screen and the street scenes (static: survives the scene change).
    /// </summary>
    public static class Session
    {
        public const string StartScene = "StartScreen";

        // The streets on offer, filled in by the start screen; the street scenes read their titles from it.
        public struct SceneInfo
        {
            public string Scene, Group, Title;
            public int Level;          // UserSettings.DetailNames: 0 Low, 1 Medium, 2 High
            public Texture Preview;
        }

        public static readonly System.Collections.Generic.List<SceneInfo> Scenes = new System.Collections.Generic.List<SceneInfo>();

        // A street's short name for menus: its title on the start screen, else the scene name without its
        // version and clean-up suffixes ("ParkingLot_clean_v3" → "Parking Lot")
        public static string Title(string scene)
        {
            int i = Scenes.FindIndex(s => s.Scene == scene);
            if (i >= 0 && !string.IsNullOrEmpty(Scenes[i].Title))
                return Scenes[i].Title;
            var name = System.Text.RegularExpressions.Regex.Replace(scene, @"([_ -](v\d+|clean\w*|copy\w*|low|medium|high|trim\w*|\d+m))+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            name = System.Text.RegularExpressions.Regex.Replace(name.Replace('_', ' '), @"([a-z])([A-Z])", "$1 $2");
            return name.Trim();
        }

        // true when the current scene was opened from the start screen
        public static bool FromStartScreen { get; private set; }

        public static bool HasStartScreen => Application.CanStreamedLevelBeLoaded(StartScene);

        public static void Open(string scene)
        {
            FromStartScreen = true;
            SceneManager.LoadScene(scene);
        }

        // Back to the start screen (the Home menu's "Back to start"). The next session starts fresh: the hints
        // again; the street's edits reset with its scene.
        public static void BackToStart()
        {
            HintSystem.ResetForVisit();
            ControllerHint.HideAll();
            FromStartScreen = false;
            ScreenFade.FadeOutAndLoad(() => SceneManager.LoadScene(StartScene));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            FromStartScreen = false;
        }
    }
}
