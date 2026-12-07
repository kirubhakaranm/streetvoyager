using System;
using System.Collections.Generic;
using UnityEngine;
using StreetVoyager.Vehicle;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The car interiors the Driver view can put around the viewer: index 0 is the code-built simple cabin, the
    /// rest are the car models in CarInterior.Definitions. A model loads when chosen and unloads when another is
    /// chosen, since a laptop GPU cannot hold several next to the splats. Seen from outside, the recording car
    /// uses the model's body where it has one (EgoCar).
    /// </summary>
    [Serializable]
    public class DriverCabins
    {
        public const string SimpleCabinName = "Simple cabin";
        // a car's centre is about half a wheelbase ahead of the rear axle (the recorded pose)
        internal const float CentreAheadOfAxle = 1.4f;

        [Tooltip("Show a car interior in the Driver view, with the bird's-eye monitor on its centre screen")]
        [SerializeField] private bool _showCockpit = true;
        [Tooltip("Car interiors in the order the Car button / I key steps through them; the first is the one the Driver view starts in. Names: \"Simple cabin\" (code-built) or a CarInterior definition name; models missing from the project are skipped.")]
        [SerializeField] private string[] _order = { SimpleCabinName };

        IDriverCabin[] _cabins;
        int[] _orderIndices = { 0 };
        int _current;
        readonly HashSet<int> _missing = new HashSet<int>();

        public bool ShowCockpit => _showCockpit;
        /// <summary>More than one interior to choose from (the Home menu shows its Car button only then).</summary>
        public bool HasChoice => _cabins != null && _cabins.Length > 1;
        public string CurrentName => NameOf(_current);

        public void Initialise()
        {
            _cabins = new IDriverCabin[1 + CarInterior.Definitions.Length];
            _cabins[0] = SimpleCabin.Create();   // the car models load when first chosen
            _orderIndices = OrderIndices();
            _current = _orderIndices[0];
        }

        /// <summary>The chosen interior; the simple cabin when the chosen model is not in the project.</summary>
        public IDriverCabin Current
        {
            get
            {
                if (_cabins == null || _current < 0 || _current >= _cabins.Length)
                    return null;
                if (Get(_current) == null)
                    _current = 0;
                return Get(_current);
            }
        }

        /// <summary>True for car models that include their outside; the code-built cabin is an interior only (CarBody gives them one).</summary>
        public static bool HasBody(IDriverCabin cabin) => cabin is CarInterior ci && ci.ActiveDefinition != null && ci.ActiveDefinition.HasBody;

        /// <summary>Shows only `cabin` (null hides them all).</summary>
        public void ShowOnly(IDriverCabin cabin)
        {
            foreach (var c in _cabins)
                if (c != null && c.transform.gameObject.activeSelf != (c == cabin))
                    c.transform.gameObject.SetActive(c == cabin);
        }

        /// <summary>The next interior in the order, skipping models that are not in the project.</summary>
        public void Next()
        {
            int at = Array.IndexOf(_orderIndices, _current), next;
            do
            {
                at = (at + 1) % _orderIndices.Length;
                next = _orderIndices[at];
            }
            while (next != 0 && _missing.Contains(next));
            Select(next);
        }

        /// <summary>An interior by name; false if it is not in the project.</summary>
        public bool Select(string name)
        {
            for (int i = 0; i < _cabins.Length; i++)
                if (NameOf(i) == name)
                {
                    Select(i);
                    return true;
                }
            return false;
        }

        public void Select(int index)
        {
            int previous = _current;
            _current = Mathf.Clamp(index, 0, _cabins.Length - 1);
            if (previous > 0 && previous != _current && _cabins[previous] != null)
            {
                // free the previous car (meshes, textures, materials) before the next one loads; immediately, so
                // the unload below already finds them unused
                UnityEngine.Object.DestroyImmediate(_cabins[previous].transform.gameObject);
                _cabins[previous] = null;
                Resources.UnloadUnusedAssets();
            }
            if (Get(_current) == null)
                _current = 0;
        }

        IDriverCabin Get(int i)
        {
            if (_cabins[i] == null && i > 0 && !_missing.Contains(i))
            {
                _cabins[i] = CarInterior.Create(CarInterior.Definitions[i - 1]);
                if (_cabins[i] == null)
                    _missing.Add(i);
            }
            return _cabins[i];
        }

        static string NameOf(int i) => i == 0 ? SimpleCabinName : CarInterior.Definitions[i - 1].Name;

        // indices in the configured order; interiors it does not name follow at the end
        int[] OrderIndices()
        {
            var order = new List<int>();
            foreach (var name in _order)
                for (int i = 0; i < _cabins.Length; i++)
                    if (NameOf(i) == name && !order.Contains(i))
                        order.Add(i);
            for (int i = 0; i < _cabins.Length; i++)
                if (!order.Contains(i))
                    order.Add(i);
            return order.ToArray();
        }
    }
}
