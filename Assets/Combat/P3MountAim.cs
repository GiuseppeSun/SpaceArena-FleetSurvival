using UnityEngine;

namespace FleetSurvival.Combat
{
    internal static class P3MountAim
    {
        internal const float AngleTolerance = 0.001f;
        internal static float Angle(Vector3 from, Vector3 to) =>
            Mathf.Atan2(Vector3.Cross(from, to).magnitude, Vector3.Dot(from, to)) * Mathf.Rad2Deg;

        internal static bool Finite(Vector3 point) =>
            float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z);

        internal static Vector3 Direction(float azimuth, float elevation) =>
            Quaternion.Euler(-elevation, azimuth, 0) * Vector3.forward;

        internal static Vector2 Angles(Vector3 direction) => new(
            Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg,
            Mathf.Atan2(direction.y, new Vector2(direction.x, direction.z).magnitude) * Mathf.Rad2Deg);

        internal static bool Contains(in HullInstallation mount, Vector3 direction)
        {
            if (!Finite(direction) || direction.sqrMagnitude < 1e-8f)
                return false;
            if (mount.Kind == InstallationKind.Gimbal)
                return Angle(Vector3.forward, direction) <= mount.ConeHalfAngle + AngleTolerance;
            var angles = Angles(direction);
            return Mathf.Abs(angles.x) <= mount.AzimuthLimit + AngleTolerance &&
                angles.y >= mount.MinimumElevation - AngleTolerance &&
                angles.y <= mount.MaximumElevation + AngleTolerance;
        }

        internal static Vector3 Advance(in HullInstallation mount, Vector3 current, Vector3 target, float seconds)
        {
            float budget = mount.DegreesPerSecond * seconds;
            float angle = Angle(current, target);
            var next = angle <= budget ? target : Vector3.Slerp(current, target, budget / angle).normalized;
            if (Contains(mount, next) && Angle(current, next) <= budget + AngleTolerance)
                return next;

            // A shortest spherical arc may leave a turret's elevation band near its upper or lower stop.
            // In that case spend the tick following the current elevation, toward the requested azimuth.
            var from = Angles(current);
            var to = Angles(target);
            float azimuthBudget = budget / Mathf.Cos(from.y * Mathf.Deg2Rad);
            var alongElevation = Direction(Mathf.MoveTowardsAngle(from.x, to.x, azimuthBudget), from.y);
            return Contains(mount, alongElevation) ? alongElevation : current;
        }
    }

    internal static class P3OwnHullLine
    {
        internal static bool Blocked(BoxCollider hull, Vector3 start, Vector3 direction, float length)
        {
            var end = start + direction * length;
            var extent = new Bounds(start, Vector3.zero);
            extent.Encapsulate(end);
            if (!hull.bounds.Intersects(extent))
                return false;

            var origin = hull.transform.InverseTransformPoint(start) - hull.center;
            var delta = hull.transform.InverseTransformVector(end - start);
            return BlockedLocal(origin, delta, hull.size * 0.5f);
        }

        internal static bool BlockedLocal(Vector3 origin, Vector3 delta, Vector3 halfSize)
        {
            // Ignore surface contact within 1 mm and test the open interior of the actual oriented B2 box.
            var half = halfSize - Vector3.one * 0.001f;
            float entry = 0f, exit = 1f;
            for (int axis = 0; axis < 3; axis++)
            {
                if (Mathf.Abs(delta[axis]) < 1e-8f)
                {
                    if (Mathf.Abs(origin[axis]) >= half[axis])
                        return false;
                    continue;
                }
                float a = (-half[axis] - origin[axis]) / delta[axis];
                float b = (half[axis] - origin[axis]) / delta[axis];
                entry = Mathf.Max(entry, Mathf.Min(a, b));
                exit = Mathf.Min(exit, Mathf.Max(a, b));
                if (entry >= exit)
                    return false;
            }
            return true;
        }
    }
}
