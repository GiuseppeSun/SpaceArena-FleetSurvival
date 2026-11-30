using System;
using UnityEngine;

namespace FleetSurvival.Core
{
    internal readonly struct InterceptSolution
    {
        internal readonly double Time;
        internal readonly Vector3 Direction;

        internal InterceptSolution(double time, Vector3 direction)
        {
            Time = time;
            Direction = direction;
        }
    }

    internal static class InterceptSolver
    {
        internal static bool TrySolve(Vector3 relativePosition, Vector3 relativeVelocity,
            float projectileSpeed, float lifetime, out InterceptSolution solution) =>
            TrySolve(relativePosition, relativeVelocity, projectileSpeed, lifetime, 0f, out solution);

        // The muzzle is barrelLength metres from the pivot, along the unknown intercept direction.
        internal static bool TrySolve(Vector3 relativePosition, Vector3 relativeVelocity,
            float projectileSpeed, float lifetime, float barrelLength, out InterceptSolution solution)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.LeadSolver);
#endif
            solution = default;
            if (!IsFinite(relativePosition) || !IsFinite(relativeVelocity) ||
                !float.IsFinite(projectileSpeed) || projectileSpeed <= 0f ||
                !float.IsFinite(lifetime) || lifetime <= 0f)
                return false;

            double rx = relativePosition.x, ry = relativePosition.y, rz = relativePosition.z;
            double vx = relativeVelocity.x, vy = relativeVelocity.y, vz = relativeVelocity.z;
            double c = rx * rx + ry * ry + rz * rz - (double)barrelLength * barrelLength;
            if (c <= 0d) return false;

            double a = vx * vx + vy * vy + vz * vz - (double)projectileSpeed * projectileSpeed;
            double b = 2d * (rx * vx + ry * vy + rz * vz - (double)barrelLength * projectileSpeed);
            double time;
            // Drop the quadratic term only if it is negligible throughout the flight window.
            if (a == 0d || Math.Abs(a) * lifetime <= Math.Abs(b) * 1e-12)
            {
                if (b == 0d) return false;
                time = -c / b;
            }
            else
            {
                double discriminant = b * b - 4d * a * c;
                if (discriminant < 0d) return false;

                // Recover the other root from their product to avoid subtracting close values.
                double root = Math.Sqrt(discriminant);
                double q = -.5d * (b + (b < 0d ? -root : root));
                double first = q / a;
                double second = c / q;
                time = first > 0d && second > 0d ? Math.Min(first, second) : Math.Max(first, second);
            }

            if (!double.IsFinite(time) || time <= 0d || time > lifetime) return false;

            double x = rx + vx * time, y = ry + vy * time, z = rz + vz * time;
            double length = Math.Sqrt(x * x + y * y + z * z);
            if (length == 0d) return false;

            solution = new InterceptSolution(time, new Vector3((float)(x / length), (float)(y / length), (float)(z / length)));
            return true;
        }

        static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }
}
