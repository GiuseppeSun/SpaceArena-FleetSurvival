using UnityEngine;

namespace FleetSurvival.Combat
{
    internal static class P3ManeuverOrders
    {
        internal const float SmallGap = 300f;
        internal const float LargeGap = 700f;
        internal const float FollowBrakingDistance = 1000f;
        internal const float GapTolerance = 0.1f;
        private const float PlanSeconds = 0.1f;

        internal static P3MotionIntent Move(P3ManeuverState state, in P3NavigationHull own, Vector3 point, float arena)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            var relative = point - pose.Position;
            state.Distance = relative.magnitude;
            state.Range = P3AiRun.ArrivalRadius;
            state.RangeUnreachable = point.sqrMagnitude > Mathf.Pow(Mathf.Max(0, arena - own.Radius), 2);
            state.Reason = P3MotionReason.MoveTo;
            if (state.RangeUnreachable || state.Distance <= P3AiRun.ArrivalRadius)
                return P3MotionIntent.Stop();

            var direction = relative / state.Distance;
            float brake = P3ManeuverFlight.BrakeAcceleration(flight);
            float closing = Vector3.Dot(pose.LinearVelocity, direction);
            float remaining = state.Distance - 0.5f * P3AiRun.ArrivalRadius;
            float stopping = pose.LinearVelocity.sqrMagnitude / (2f * brake) + pose.LinearVelocity.magnitude * PlanSeconds;
            if (closing > 0 && stopping >= remaining && Vector3.Dot(pose.LinearVelocity.normalized, direction) > 0.93f)
                return P3MotionIntent.Stop();

            float limit = ClosingSpeed(brake, remaining);
            var velocity = P3ManeuverFlight.Limit(direction * limit, pose.Orientation, flight);
            var heading = state.Distance > P3AiRun.ArrivalRadius * 2f
                ? (Quaternion?)P3ManeuverFlight.Heading(direction, pose.Orientation) : null;
            return new P3MotionIntent(velocity, heading);
        }

        internal static P3MotionIntent Escort(P3ManeuverState state, in P3NavigationHull own,
            in P3NavigationHull target, Vector3 localDirection)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            var targetPose = target.Pose;
            var slot = targetPose.Orientation * localDirection;
            var towardOwn = P3ManeuverFlight.Unit(pose.Position - targetPose.Position, slot);
            float gap = Gap(own, target, towardOwn);
            float preferred = (int)own.Class < (int)FleetHullClass.U ||
                (int)own.Class == (int)FleetHullClass.U && state.Behavior == P3AiBehavior.AttackRun ? SmallGap : LargeGap;
            float separation = preferred + own.Support(-slot) + target.Support(slot);
            var slotOffset = slot * separation;
            var error = targetPose.Position + slotOffset - pose.Position;
            var axis = P3ManeuverFlight.Unit(error, Vector3.zero);
            float acceleration = axis == Vector3.zero ? P3ManeuverFlight.BrakeAcceleration(flight) :
                Mathf.Min(P3ManeuverFlight.Acceleration(-axis, pose.Orientation, flight),
                    P3ManeuverFlight.BrakeAcceleration(flight));
            float correction = ClosingSpeed(acceleration, error.magnitude);
            if (gap <= FollowBrakingDistance)
                correction = Mathf.Min(correction, error.magnitude * 0.6f);

            var desired = targetPose.LinearVelocity + Vector3.Cross(targetPose.AngularVelocity, slotOffset) + axis * correction;
            if (gap < preferred && Vector3.Dot(desired - targetPose.LinearVelocity, towardOwn) < 0)
                desired += towardOwn * ((preferred - gap) * 0.6f - Vector3.Dot(desired - targetPose.LinearVelocity, towardOwn));

            var actual = P3ManeuverFlight.Limit(desired, pose.Orientation, flight);
            state.RangeUnreachable = (desired - actual).sqrMagnitude > 1f &&
                (targetPose.LinearVelocity - P3ManeuverFlight.Limit(targetPose.LinearVelocity, pose.Orientation, flight))
                .sqrMagnitude > 1f;
            state.Reason = state.Order.Kind == P3OrderKind.Protect ? P3MotionReason.ProtectEscort : P3MotionReason.Follow;
            state.Distance = gap;
            state.Range = preferred;
            state.SurfaceGap = gap;
            state.DesiredGap = preferred;

            // Inside approach range, keep the current heading unless speed matching needs a turn.
            Vector3 bearing = gap > FollowBrakingDistance ? error : targetPose.LinearVelocity;
            var heading = bearing.sqrMagnitude < 1f ? (Quaternion?)null : P3ManeuverFlight.Heading(bearing, pose.Orientation);
            return new P3MotionIntent(actual, heading);
        }

        internal static float Gap(in P3NavigationHull own, in P3NavigationHull target, Vector3 radial) =>
            Vector3.Distance(own.Pose.Position, target.Pose.Position) - own.Support(-radial) - target.Support(radial);

        internal static P3MotionIntent Formation(P3ManeuverState state, in P3NavigationHull own,
            in P3NavigationHull leader, in P3FormationIntent slot)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            var error = leader.Pose.Position + slot.Offset - pose.Position;
            float distance = error.magnitude;
            var axis = P3ManeuverFlight.Unit(error, Vector3.zero);
            float acceleration = P3ManeuverFlight.BrakeAcceleration(flight);
            if (axis != Vector3.zero)
                acceleration = Mathf.Min(acceleration, P3ManeuverFlight.Acceleration(-axis, pose.Orientation, flight));
            float correction = Mathf.Min(ClosingSpeed(acceleration, distance), distance * 0.6f);
            var desired = leader.Pose.LinearVelocity + slot.OffsetVelocity + axis * correction;
            var limited = P3ManeuverFlight.Limit(desired, pose.Orientation, flight);
            var bearing = distance > FollowBrakingDistance ? desired : slot.Course;
            var heading = P3ManeuverFlight.Heading(bearing, pose.Orientation);
            state.Reason = P3MotionReason.Formation;
            state.Distance = distance;
            state.Range = P3FleetGroups.SlotTolerance;
            state.RangeUnreachable = (desired - limited).sqrMagnitude > 1f && distance > P3FleetGroups.SlotTolerance;
            return new P3MotionIntent(limited, heading);
        }

        private static float ClosingSpeed(float deceleration, float distance)
        {
            float reaction = deceleration * PlanSeconds;
            return Mathf.Sqrt(reaction * reaction + 2f * deceleration * distance) - reaction;
        }

        internal static bool InsideProtection(in P3NavigationHull own, in P3NavigationHull guarded,
            in P3MotionIntent intent)
        {
            const float horizon = 1f;
            var relative = own.Pose.Position - guarded.Pose.Position;
            var predicted = relative + P3ManeuverFlight.Travel(own.Ship, intent, horizon) -
                guarded.Pose.LinearVelocity * horizon;
            var radial = P3ManeuverFlight.Unit(predicted, Vector3.zero);
            float outward = Mathf.Max(0f, Vector3.Dot(own.Pose.LinearVelocity - guarded.Pose.LinearVelocity, radial));
            float stopping = outward * outward / (2f * P3ManeuverFlight.BrakeAcceleration(own.Ship.Stats.Motion.Flight));
            return relative.sqrMagnitude <= P3AiRun.ProtectRadius * P3AiRun.ProtectRadius &&
                predicted.magnitude + stopping <= P3AiRun.ProtectRadius;
        }
    }
}
