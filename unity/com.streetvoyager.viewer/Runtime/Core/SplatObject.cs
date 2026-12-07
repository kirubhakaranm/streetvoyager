using UnityEngine;

namespace StreetVoyager.Core
{
    /// <summary>
    /// Marks a splat GameObject created by the scene importer (one per entry in scene.json).
    /// TrackPlayer animates objects that have a track, and registers the rest as static, editable objects.
    /// </summary>
    public class SplatObject : MonoBehaviour
    {
        // TabletopBackground: optional cleaner background shown instead of Background in the Tabletop view
        public enum Role { Background, Object, TabletopBackground }

        [SerializeField] private Role _role = Role.Object;
        [Tooltip("Id from scene.json, e.g. car_01. Also the GameObject name and the track name.")]
        [SerializeField] private string _objectId;
        [Tooltip("vehicle, pedestrian, cyclist, object, ...")]
        [SerializeField] private string _objectClass = "object";

        public Role ObjectRole { get => _role; set => _role = value; }
        public string ObjectId { get => _objectId; set => _objectId = value; }
        public string ObjectClass { get => _objectClass; set => _objectClass = value; }
    }
}
