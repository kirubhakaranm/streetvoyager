using System;
using System.IO;
using UnityEngine;

namespace StreetVoyager.Core
{
    /// <summary>
    /// The viewer's own choices, remembered between runs: the street, detail level, starting view, tips, spectator
    /// view, volume and capture rig. Stored as <c>settings.json</c> in the app's data folder
    /// (Application.persistentDataPath); a choice not made yet comes from StreetVoyagerConfig.
    /// </summary>
    public static class UserSettings
    {
        public const string FileName = "settings.json";

        /// <summary>Names of the detail levels, by index.</summary>
        public static readonly string[] DetailNames = { "Low", "Medium", "High" };

        // What is saved. Empty strings and negative numbers mean "not chosen yet": use the config's value.
        [Serializable]
        class Data
        {
            public string street = "";
            public int detail = -1;
            public string startView = "";
            public int tips = -1;        // 0 off, 1 on
            public int spectator = -1;   // 0 off, 1 on
            public float volume = -1f;
            public string rig = "";
        }

        static Data s_data;

        static string FilePath => Path.Combine(Application.persistentDataPath, FileName);
        static StreetVoyagerConfig Config => StreetVoyagerConfig.Current;
        static Data Values => s_data ?? (s_data = Load());

        /// <summary>The chosen street (its group name on the start screen); empty for the first one.</summary>
        public static string Street
        {
            get => Values.street;
            set { Values.street = value ?? ""; Save(); }
        }

        /// <summary>Detail level: 0 Low, 1 Medium, 2 High.</summary>
        public static int Detail
        {
            get => Mathf.Clamp(Values.detail >= 0 ? Values.detail : Config.detail, 0, DetailNames.Length - 1);
            set { Values.detail = Mathf.Clamp(value, 0, DetailNames.Length - 1); Save(); }
        }

        /// <summary>The view a session starts in ("Walk", "Driver", ...).</summary>
        public static string StartView
        {
            get => string.IsNullOrEmpty(Values.startView) ? Config.startView : Values.startView;
            set { Values.startView = value ?? ""; Save(); }
        }

        public static bool ShowTips
        {
            get => Values.tips >= 0 ? Values.tips == 1 : Config.tipsOnByDefault;
            set { Values.tips = value ? 1 : 0; Save(); }
        }

        public static bool Spectator
        {
            get => Values.spectator >= 0 ? Values.spectator == 1 : Config.spectatorOnByDefault;
            set { Values.spectator = value ? 1 : 0; Save(); }
        }

        public static float Volume
        {
            get => Mathf.Clamp01(Values.volume >= 0f ? Values.volume : Config.volume);
            set { Values.volume = Mathf.Clamp01(value); Save(); }
        }

        /// <summary>Camera rig preset for captures ("auto" = the scene's own dataset).</summary>
        public static string Rig
        {
            get => string.IsNullOrEmpty(Values.rig) ? Config.rig : Values.rig;
            set { Values.rig = value ?? ""; Save(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_data = null;

        static Data Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonUtility.FromJson<Data>(File.ReadAllText(FilePath)) ?? new Data();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"StreetVoyager: could not read {FilePath}, using defaults: {e.Message}");
            }
            return new Data();
        }

        static void Save()
        {
            try
            {
                File.WriteAllText(FilePath, JsonUtility.ToJson(Values, true));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"StreetVoyager: could not save {FilePath}: {e.Message}");
            }
        }
    }
}
