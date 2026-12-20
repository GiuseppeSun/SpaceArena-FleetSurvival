using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class P3PilotCamera
    {
        private readonly Camera view;
        internal float Fov = 90f;
        private InstanceId previous;
        private P3CameraMode previousMode;

        internal P3PilotCamera(Camera view) => this.view = view;

        internal void Render(P3CameraMode mode, in ShipSnapshot ship, Bounds bounds, float seconds)
        {
            var pose = ship.Kinematics;
            var orientation = pose.Orientation;
            var half = bounds.extents;
            Vector3 offset;
            if (mode == P3CameraMode.ManualFirstPerson)
                offset = new Vector3(0, half.y + Mathf.Max(0.75f, half.y * 0.35f), half.z * 0.70f);
            else
            {
                offset = new Vector3(0, half.y + Mathf.Max(6f, half.magnitude * 0.35f),
                    -half.z - Mathf.Max(75f, half.magnitude));
                if (previous == ship.Id && previousMode == mode)
                {
                    float blend = 1f - Mathf.Exp(-seconds / 0.15f);
                    var smoothed = Quaternion.Slerp(view.transform.rotation, orientation, blend);
                    orientation = Quaternion.RotateTowards(orientation, smoothed, 15f);
                }
            }
            previous = ship.Id;
            previousMode = mode;
            view.orthographic = false;
            view.fieldOfView = Camera.HorizontalToVerticalFieldOfView(Fov, view.aspect);
            view.transform.SetPositionAndRotation(pose.Position + pose.Orientation * (bounds.center + offset), orientation);
        }

        internal void Detach() => previous = default;
    }
}
