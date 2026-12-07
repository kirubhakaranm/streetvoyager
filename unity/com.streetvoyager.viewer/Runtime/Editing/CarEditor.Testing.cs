using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using StreetVoyager.Onboarding;
using StreetVoyager.Playback;
using StreetVoyager.UI;
using StreetVoyager.Views;

namespace StreetVoyager.Editing
{
    /// <summary>Hooks for automated tests (EditorBridge): drop a car as the trigger would, and describe how the cars sit.</summary>
    public partial class CarEditor
    {
        // ---------------------------------------------------------------- tests (EditorBridge)

        /// <summary>"add-car": drops menu car `index` about `ahead` metres in front of the viewer, as the trigger would.</summary>
        public string PlaceForTest(int index, float ahead = 7f)
        {
            var template = _addMenu.Choice(index);
            var fwd = Vector3.ProjectOnPlane(Head.forward, Vector3.up).normalized;
            var added = _placement.Place(template, Head.position + fwd * ahead * SceneScale, _roadSnapDistance, _roadSpeedMph);
            Select(added);
            var mph = _player.SpeedMph(added);
            return $"added {added.Name} (from {template.Name}): bottom y {CarPlacement.Bottom(added):0.00}, road near {_placement.RoadHeightNear(added.Target.position):0.00}"
                + (mph is float v && v > 0f ? $", on the road at {v:0} mph" : ", parked (off the road)");
        }

        /// <summary>
        /// "ego-test right,forward,turn": selects the recording car, nudges it (nudge steps, degrees) and tries to
        /// delete and copy it, as the panel would; reports its pose before and after.
        /// </summary>
        public string MoveEgoForTest(float right, float forward, float turnDegrees)
        {
            var ego = _player.Ego;
            if (ego == null)
                return "no recording car in this scene";
            var before = ego.Target.position;
            Select(ego);
            _carMenu.Nudge(right, forward, turnDegrees);
            DeleteSelected();
            bool copied = _player.Duplicate(ego, Vector3.zero) != null;
            Select(ego);
            _player.Evaluate(ego, _player.Frame, out var localPos, out var localRot);   // where its edited path puts it now
            var after = ego.Target.parent.TransformPoint(localPos);
            return $"ego {before.ToString("F2")} -> {after.ToString("F2")} yaw {localRot.eulerAngles.y:0}, deleted {ego.Deleted}, copied {copied}, "
                + $"visible {ego.Target.gameObject.activeInHierarchy}, collider {ego.Target.GetComponent<BoxCollider>()?.enabled}";
        }

        /// <summary>"diag-cars": the Add menu's choices, and how a few scene cars and every added car sit.</summary>
        public string DescribeForTest()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"street {_player.transform.eulerAngles.ToString("F1")} scale {SceneScale:0.000} choices: {_addMenu.DescribeChoices()} | ");
            int shown = 0;
            foreach (var car in _player.Cars)
            {
                if (!car.IsAdded && shown++ >= 3)
                    continue;
                var box = car.Target.GetComponent<BoxCollider>();
                sb.Append($"{car.Name}: pos {car.Target.position.ToString("F2")} rot {car.Target.eulerAngles.ToString("F1")} upY {Vector3.Dot(car.Target.up, Vector3.up):0.00}"
                    + $" box {(box != null ? box.center.ToString("F2") + " " + box.size.ToString("F2") : "-")} bottom {CarPlacement.Bottom(car):0.00} road {_placement.RoadHeightNear(car.Target.position):0.00}"
                    + $" mph {_player.SpeedMph(car)?.ToString("0") ?? "rec"} {(car.IsAdded ? _player.RoadSlopeForTest(car) : "")} | ");
            }
            return sb.ToString();
        }
    }
}
