using System;
using System.Collections.Generic;
using GaussianSplatting.Runtime;
using UnityEngine;

namespace StreetVoyager.Editing
{
    /// <summary>
    /// Complete cars to add to any scene from the car editor's Add menu (e.g. generated with NVIDIA Asset
    /// Harvester), each with a thumbnail. Made by StreetVoyager &gt; Import Car Library (CarLibraryImporter) from a
    /// library folder written by `streetvoyager car-library`.
    /// </summary>
    [CreateAssetMenu(menuName = "StreetVoyager/Car Library")]
    public class CarLibrary : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string Id;
            public string Label;
            public GaussianSplatAsset Asset;
            public Texture2D Thumbnail;
        }

        [SerializeField] private List<Entry> _cars = new List<Entry>();

        public List<Entry> Cars => _cars;
    }

    // A thumbnail for one of the scene's own cars (by object name), shown in the Add menu.
    [Serializable]
    public class CarThumbnail
    {
        public string Name;
        public Texture2D Image;
    }
}
