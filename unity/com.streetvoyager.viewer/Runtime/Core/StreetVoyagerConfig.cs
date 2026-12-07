using System;
using System.IO;
using UnityEngine;

namespace StreetVoyager.Core
{
    /// <summary>
    /// App defaults chosen by the developer: which views are offered, where a session starts, whether tips are on, and
    /// so on. The viewer's own choices (UserSettings) start from these values.
    /// </summary>
    /// <remarks>
    /// Values come from three places, each overriding the one before:
    /// <list type="number">
    /// <item>the defaults written below;</item>
    /// <item>an optional asset named <c>StreetVoyagerConfig</c> in a <c>Resources/StreetVoyager</c> folder of the
    /// Unity project (Assets &gt; Create &gt; StreetVoyager &gt; Config);</item>
    /// <item>an optional <c>streetvoyager.json</c> next to a built app (next to the project folder in the editor),
    /// with any of the field names below, e.g. <c>{"startView": "Driver", "tipsOnByDefault": false}</c>.</item>
    /// </list>
    /// </remarks>
    [CreateAssetMenu(menuName = "StreetVoyager/Config", fileName = "StreetVoyagerConfig")]
    public class StreetVoyagerConfig : ScriptableObject
    {
        public const string ResourcePath = "StreetVoyager/StreetVoyagerConfig";
        public const string OverrideFileName = "streetvoyager.json";

        [Header("Views")]
        [Tooltip("Views the Home menu offers: Walk, Driver, Drone, TopDown, Tabletop. TopDown renders the street twice at full size: slow on laptop GPUs.")]
        public string[] offeredViews = { "Walk", "Driver", "Drone", "Tabletop" };
        [Tooltip("The view a session starts in, until the viewer picks another in Settings")]
        public string startView = "Walk";

        [Header("Viewer defaults")]
        [Tooltip("Short first-time tips")]
        public bool tipsOnByDefault = true;
        [Tooltip("Scene detail: 0 Low, 1 Medium, 2 High")]
        [Range(0, 2)] public int detail = 1;
        [Tooltip("Desktop window shows a steady third-person camera instead of the headset mirror")]
        public bool spectatorOnByDefault = false;
        [Range(0f, 1f)] public float volume = 1f;

        [Header("Capture")]
        [Tooltip("Camera rig for captures: auto (the scene's dataset), nuscenes_6cam, waymo_5cam, tesla_8cam")]
        public string rig = "auto";
        [Tooltip("Where captures are saved: an absolute path, or relative to the app's folder")]
        public string capturesFolder = "Captures";

        static StreetVoyagerConfig s_current;

        /// <summary>The config in use, loaded once.</summary>
        public static StreetVoyagerConfig Current => s_current != null ? s_current : (s_current = Load());

        /// <summary>The folder next to the built app (the project folder in the editor).</summary>
        public static string AppFolder => Path.GetDirectoryName(Application.dataPath) ?? ".";

        public bool Offers(string view) => Array.IndexOf(offeredViews, view) >= 0;

        public string CapturesPath => Path.IsPathRooted(capturesFolder) ? capturesFolder : Path.Combine(AppFolder, capturesFolder);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_current = null;

        static StreetVoyagerConfig Load()
        {
            var asset = Resources.Load<StreetVoyagerConfig>(ResourcePath);
            // a copy, so the override below never changes the asset itself
            var config = asset != null ? Instantiate(asset) : CreateInstance<StreetVoyagerConfig>();
            var overridePath = Path.Combine(AppFolder, OverrideFileName);
            if (File.Exists(overridePath))
            {
                try
                {
                    JsonUtility.FromJsonOverwrite(File.ReadAllText(overridePath), config);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"StreetVoyager: ignoring {overridePath}: {e.Message}");
                }
            }
            return config;
        }
    }
}
