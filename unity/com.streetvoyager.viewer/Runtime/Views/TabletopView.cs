using System;
using UnityEngine;
using StreetVoyager.Core;

namespace StreetVoyager.Views
{
    /// <summary>
    /// The Tabletop view: the whole street shrunk onto a table in front of the viewer, the recording car at the
    /// centre and its heading pointing away. Scenes may carry a cleaner background for the miniature (at this
    /// scale every stray splat sparkles), which is swapped in while the view is on.
    /// </summary>
    [Serializable]
    public class TabletopView
    {
        [Tooltip("Size of the miniature: 0.01 is 1:100, where cars are a few centimetres long, big enough to read and grab")]
        [SerializeField] private float _scale = 0.01f;
        [Tooltip("Distance of the table centre in front of the head (metres)")]
        [SerializeField] private float _distance = 1.2f;
        [Tooltip("Height of the table below the eyes (metres)")]
        [SerializeField] private float _belowEye = 0.55f;

        Vector3 _savedPos, _savedScale;
        Quaternion _savedRot;

        /// <summary>Shrinks `scene` onto the table; `egoPos` / `egoRot` are the recording car's scene-local pose.</summary>
        public void Enter(Transform scene, Transform head, Vector3 egoPos, Quaternion egoRot)
        {
            UseTabletopBackground(scene, true);
            _savedPos = scene.position;
            _savedRot = scene.rotation;
            _savedScale = scene.localScale;
            var fwd = Flat(head.forward);
            var egoFwd = Flat(egoRot * Vector3.forward);
            scene.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(egoFwd, Vector3.up));
            scene.localScale = _savedScale * _scale;
            var tablePoint = head.position + fwd * _distance - Vector3.up * _belowEye;
            scene.position = tablePoint - scene.rotation * Vector3.Scale(scene.localScale, egoPos);
        }

        /// <summary>Puts the street back at full size where it was.</summary>
        public void Exit(Transform scene)
        {
            UseTabletopBackground(scene, false);
            scene.SetPositionAndRotation(_savedPos, _savedRot);
            scene.localScale = _savedScale;
        }

        static Vector3 Flat(Vector3 v)
        {
            v = Vector3.ProjectOnPlane(v, Vector3.up);
            return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized;
        }

        static void UseTabletopBackground(Transform scene, bool on)
        {
            SplatObject main = null, table = null;
            foreach (var o in scene.GetComponentsInChildren<SplatObject>(true))
            {
                if (o.ObjectRole == SplatObject.Role.Background)
                    main = o;
                else if (o.ObjectRole == SplatObject.Role.TabletopBackground)
                    table = o;
            }
            if (main == null || table == null)
                return;
            table.gameObject.SetActive(on);
            main.gameObject.SetActive(!on);
        }
    }
}
