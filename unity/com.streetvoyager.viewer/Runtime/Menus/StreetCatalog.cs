using System;
using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Core;

namespace StreetVoyager.Menus
{
    /// <summary>
    /// The streets on the start screen. A street can have several imported copies at different detail levels
    /// (fewer splats above the cars = smoother); they share a group and show as one street.
    /// </summary>
    public class StreetCatalog
    {
        /// <summary>One imported street scene, as the start screen builder describes it.</summary>
        [Serializable]
        public class Entry
        {
            public string Title;          // "Residential street"
            public string Facts;          // "Waymo · 20 s · 12 cars"
            public string Scene;          // scene name in the build settings
            public Texture2D Preview;
            public string GroupId;          // the same street at other detail levels shares this
            public int Level = 2;         // UserSettings.DetailNames: 0 Low, 1 Medium, 2 High
            public string Splats;         // "508 k splats"

            public string Group => string.IsNullOrEmpty(GroupId) ? Scene : GroupId;
        }

        readonly List<Entry> _entries;
        readonly List<string> _groups = new List<string>();

        public StreetCatalog(List<Entry> entries)
        {
            _entries = entries ?? new List<Entry>();
            foreach (var e in _entries)
                if (!_groups.Contains(e.Group))
                    _groups.Add(e.Group);
        }

        public int Count => _groups.Count;

        /// <summary>The chosen street (UserSettings.Street), or the first if it is not in the list.</summary>
        public int Selected
        {
            get => Mathf.Max(0, _groups.IndexOf(UserSettings.Street));
            set
            {
                if (Count > 0)
                    UserSettings.Street = _groups[(value % Count + Count) % Count];
            }
        }

        /// <summary>The street's copy at this detail level, else the nearest level it has.</summary>
        public Entry Variant(int street, int level)
        {
            Entry best = null;
            if (street < 0 || street >= Count)
                return null;
            foreach (var e in _entries)
                if (e.Group == _groups[street] && (best == null || Mathf.Abs(e.Level - level) < Mathf.Abs(best.Level - level)))
                    best = e;
            return best;
        }

        /// <summary>The chosen street at the chosen detail level; null when there are no streets.</summary>
        public Entry Current => Variant(Selected, UserSettings.Detail);

        /// <summary>True when the street has a copy at exactly this detail level.</summary>
        public bool HasLevel(int street, int level) => Variant(street, level)?.Level == level;

        /// <summary>Shares the street titles with the street scenes (their menus show them).</summary>
        public void Publish()
        {
            Session.Scenes.Clear();
            foreach (var e in _entries)
                Session.Scenes.Add(new Session.SceneInfo { Scene = e.Scene, Group = e.Group, Title = e.Title, Level = e.Level, Preview = e.Preview });
        }
    }
}
