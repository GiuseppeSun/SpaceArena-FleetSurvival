using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum MixedView { Observer, FirstPerson, ThirdPerson }

    internal sealed class MixedPilotCamera
    {
        private const float HorizontalFov = 90f;
        private const float ChaseDistance = 75f;
        private const float ChaseHeight = 6f;
        private const float RotationSmoothing = 0.15f;
        private const float MaxRotationLag = 15f;
        private MixedRun.Participant followed;

        internal Camera View { get; }

        internal MixedPilotCamera(Camera view) => View = view;

        internal void Render(MixedView mode, MixedRun.Participant participant, float seconds)
        {
            var ship = participant.Motor.Snapshot;
            var pose = ship.Kinematics;
            var rotation = pose.Orientation;
            Vector3 offset;
            if (mode == MixedView.FirstPerson)
            {
                var hull = ship.Stats.Motion;
                offset = new Vector3(0, hull.RadiusMetres * 0.5f, hull.LengthMetres * (3.5f / 15f));
                followed = null;
            }
            else
            {
                if (followed == participant)
                {
                    float blend = 1f - Mathf.Exp(-seconds / RotationSmoothing);
                    var smoothed = Quaternion.Slerp(View.transform.rotation, rotation, blend);
                    rotation = Quaternion.RotateTowards(rotation, smoothed, MaxRotationLag);
                }
                offset = new Vector3(0, ChaseHeight, -ChaseDistance);
                followed = participant;
            }

            View.fieldOfView = Camera.HorizontalToVerticalFieldOfView(HorizontalFov, View.aspect);
            View.transform.SetPositionAndRotation(pose.Position + rotation * offset, rotation);
        }

        internal void Detach() => followed = null;
    }
}
