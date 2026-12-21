using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct P3MotionIntent
    {
        internal readonly Vector3 Velocity;
        private readonly Quaternion orientation;
        private readonly bool hasHeading;
        internal Quaternion? Heading => hasHeading ? orientation : null;
        internal readonly bool Brake;

        internal P3MotionIntent(Vector3 velocity, Quaternion? heading = null, bool brake = false)
        {
            Velocity = brake ? Vector3.zero : velocity;
            hasHeading = heading.HasValue;
            orientation = heading.GetValueOrDefault();
            Brake = brake;
        }

        internal static P3MotionIntent Stop(Quaternion? heading = null) => new(Vector3.zero, heading, true);
    }

    internal static class P3ManeuverFlight
    {
        internal static MovementCommand Command(in P3MotionIntent intent, in ShipSnapshot ship)
        {
            if (intent.Brake)
                return new MovementCommand(Vector3.zero, Vector3.zero, true, intent.Heading);
            var rotation = ship.Kinematics.Orientation;
            var local = Quaternion.Inverse(rotation) * intent.Velocity;
            return new MovementCommand(Vector3.ClampMagnitude(SpeedFraction(local, ship.Stats.Motion.Flight), 1f), Vector3.zero,
                heading: intent.Heading);
        }

        internal static Vector3 Limit(Vector3 velocity, Quaternion rotation, HullFlightProfile flight)
        {
            var local = Quaternion.Inverse(rotation) * velocity;
            return rotation * (local / Mathf.Max(1f, SpeedFraction(local, flight).magnitude));
        }

        internal static float Speed(Vector3 direction, Quaternion rotation, HullFlightProfile flight) =>
            1f / SpeedFraction(Quaternion.Inverse(rotation) * direction, flight).magnitude;

        private static Vector3 SpeedFraction(Vector3 local, HullFlightProfile flight) =>
            new(local.x / flight.LateralSpeed, local.y / flight.LateralSpeed,
                local.z / (local.z < 0f ? flight.ReverseSpeed : flight.ForwardSpeed));

        internal static float Acceleration(Vector3 direction, Quaternion rotation, HullFlightProfile flight)
        {
            var local = Quaternion.Inverse(rotation) * direction;
            local.x /= flight.LateralRatio;
            local.y /= flight.LateralRatio;
            if (local.z < 0f)
                local.z /= flight.ReverseRatio;
            return flight.ForwardAcceleration / local.magnitude;
        }

        internal static float BrakeAcceleration(HullFlightProfile flight) => flight.ForwardAcceleration * flight.BrakeRatio;

        // A short-horizon estimate with fixed thrust axes. ShipMotor owns the actual integration.
        internal static Vector3 Travel(in ShipSnapshot ship, in P3MotionIntent intent, float seconds) =>
            new TravelPlan(ship, intent).At(seconds);

        // A single evasion option samples the same acceleration curve for every incoming path.
        internal readonly struct TravelPlan
        {
            private readonly Vector3 velocity, goal, axis;
            private readonly float acceleration, duration;
            private readonly bool coasting;

            internal TravelPlan(in ShipSnapshot ship, in P3MotionIntent intent)
            {
                var pose = ship.Kinematics;
                var flight = ship.Stats.Motion.Flight;
                velocity = pose.LinearVelocity;
                goal = intent.Brake ? Vector3.zero : Limit(intent.Velocity, pose.Orientation, flight);
                var change = goal - velocity;
                float speedChange = change.magnitude;
                coasting = speedChange < 0.0001f;
                axis = coasting ? default : change / speedChange;
                acceleration = coasting ? 0 : intent.Brake ? BrakeAcceleration(flight) :
                    Acceleration(axis, pose.Orientation, flight);
                duration = coasting ? 0 : speedChange / acceleration;
            }

            // Each displacement is a positive combination of initial and final
            // velocity with weights summing to elapsed time, including braking.
            internal void Bounds(float horizon, out Vector3 min, out Vector3 max)
            {
                min = Vector3.Min(Vector3.zero,Vector3.Min(velocity,goal)) * horizon;
                max = Vector3.Max(Vector3.zero,Vector3.Max(velocity,goal)) * horizon;
            }

            internal Vector3 At(float seconds)
            {
                if (coasting)
                    return velocity * seconds;
                float accelerating = Mathf.Min(seconds, duration);
                return velocity * accelerating + axis * (0.5f * acceleration * accelerating * accelerating) +
                    goal * (seconds - accelerating);
            }
        }

        internal static Vector3 Unit(Vector3 direction, Vector3 fallback) =>
            direction.sqrMagnitude > 1e-8f ? direction.normalized : fallback;

        internal static Vector3 Perpendicular(Vector3 axis)
        {
            var reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) < 0.9f ? Vector3.up : Vector3.forward;
            return Unit(Vector3.Cross(reference, axis), Vector3.right);
        }

        internal static Quaternion Heading(Vector3 direction, Quaternion fallback)
        {
            var axis = Unit(direction, fallback * Vector3.forward);
            var up = Vector3.ProjectOnPlane(fallback * Vector3.up, axis);
            return Quaternion.LookRotation(axis, Unit(up, Perpendicular(axis)));
        }

        internal static Quaternion OrientationAt(in ShipKinematics pose, float seconds)
        {
            float speed = pose.AngularVelocity.magnitude;
            return speed < 1e-5f ? pose.Orientation :
                Quaternion.AngleAxis(speed * seconds * Mathf.Rad2Deg, pose.AngularVelocity / speed) * pose.Orientation;
        }

        internal static bool SweptRadius(Vector3 start, Vector3 end, float radius)
        {
            var travel = end - start;
            float t = Mathf.Clamp01(-Vector3.Dot(start, travel) / Mathf.Max(travel.sqrMagnitude, 1e-8f));
            return (start + travel * t).sqrMagnitude <= radius * radius;
        }
    }

    internal readonly struct P3NavigationHull
    {
        internal readonly P3AiContact Contact;
        internal P3NavigationHull(in P3AiContact contact) => Contact = contact;
        internal ShipSnapshot Ship => Contact.Ship;
        internal InstanceId Id => Ship.Id;
        internal ShipKinematics Pose => Ship.Kinematics;
        internal P3ModuleCarrier Class => Contact.Category;
        internal float Radius => (Contact.ColliderHalfSize + new Vector3(Mathf.Abs(Contact.LocalColliderCenter.x),
            Mathf.Abs(Contact.LocalColliderCenter.y), Mathf.Abs(Contact.LocalColliderCenter.z))).magnitude;

        internal float Support(Vector3 worldDirection) =>
            Support(Pose.Orientation, Contact.ColliderHalfSize, Contact.LocalColliderCenter, worldDirection);

        internal static float Support(Quaternion rotation, Vector3 half, Vector3 center, Vector3 worldDirection)
        {
            var axis = Quaternion.Inverse(rotation) * worldDirection;
            return Vector3.Dot(axis, center) +
                Mathf.Abs(axis.x) * half.x + Mathf.Abs(axis.y) * half.y + Mathf.Abs(axis.z) * half.z;
        }
    }
}
