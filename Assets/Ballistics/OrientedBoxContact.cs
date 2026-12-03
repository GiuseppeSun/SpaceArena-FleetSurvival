using System;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    internal static class OrientedBoxContact
    {
        internal const double SpatialTolerance = 1e-6;
        private const double TimeTolerance = 1e-9;
        private const double Miss = double.PositiveInfinity;

        internal static double First(in Projectile shot, in Body body, double limit)
        {
            var start = shot.Position - body.Start;
            var velocity = shot.Velocity - (body.End - body.Start) / ContinuousContact.Step;
            if (body.Angle == 0)
                return Frozen(start, velocity, body, 0, limit, 0, 0);

            double radius = math.length(body.BoxHalf + math.abs(body.BoxOffset));
            double angularSpeed = body.Angle / ContinuousContact.Step;
            double speedBound = math.length(velocity) + radius * angularSpeed;
            double tolerance = Math.Min(TimeTolerance, SpatialTolerance / (2 * Math.Max(1, speedBound)));
            return Search(start, velocity, body, 0, limit, radius * angularSpeed, tolerance);
        }

        private static double Search(double3 start, double3 velocity, in Body body, double lo, double hi,
            double rotationSpeed, double tolerance)
        {
            double mid = (lo + hi) / 2;
            // Every point of the real box stays within this distance of its midpoint orientation.
            double inflation = rotationSpeed * (hi - lo) / 2 + 1e-10;
            double possible = Frozen(start, velocity, body, lo, hi, mid, inflation);
            if (double.IsPositiveInfinity(possible))
                return Miss;
            if (Inside(start + velocity * lo, body, lo))
                return lo;
            if (hi - lo <= tolerance || mid == lo || mid == hi)
                return possible;

            double left = Search(start, velocity, body, lo, mid, rotationSpeed, tolerance);
            return double.IsPositiveInfinity(left)
                ? Search(start, velocity, body, mid, hi, rotationSpeed, tolerance) : left;
        }

        private static bool Inside(double3 point, in Body body, double time) =>
            math.all(math.abs(ToLocal(point, body, time) - body.BoxOffset) <= body.BoxHalf);

        private static double Frozen(double3 start, double3 velocity, in Body body, double lo, double hi,
            double orientationTime, double inflation)
        {
            var point = ToLocal(start, body, orientationTime) - body.BoxOffset;
            var rate = ToLocal(velocity, body, orientationTime);
            var half = body.BoxHalf + inflation;
            for (int axis = 0; axis < 3; axis++)
            {
                if (rate[axis] == 0)
                {
                    if (Math.Abs(point[axis]) > half[axis]) return Miss;
                    continue;
                }
                double a = (-half[axis] - point[axis]) / rate[axis];
                double b = (half[axis] - point[axis]) / rate[axis];
                lo = Math.Max(lo, Math.Min(a, b));
                hi = Math.Min(hi, Math.Max(a, b));
                if (lo > hi) return Miss;
            }
            return lo;
        }

        internal static double3 Normal(double3 point, in Body body, double time)
        {
            var pivot = math.lerp(body.Start, body.End, time / ContinuousContact.Step);
            var local = ToLocal(point - pivot, body, time) - body.BoxOffset;
            var distances = math.abs(body.BoxHalf - math.abs(local));
            int face = 0;
            for (int axis = 1; axis < 3; axis++)
                if (distances[axis] < distances[face] - SpatialTolerance) face = axis;
            var normal = new double3();
            normal[face] = local[face] < 0 ? -1 : 1;
            return math.normalize(Turn(Rotate(body.BoxOrientation, normal), body.Spin,
                body.Angle * time / ContinuousContact.Step));
        }

        private static double3 ToLocal(double3 vector, in Body body, double time)
        {
            var q = body.BoxOrientation;
            return Rotate(new double4(-q.xyz, q.w), Turn(vector, body.Spin, -body.Angle * time / ContinuousContact.Step));
        }

        private static double3 Turn(double3 vector, double3 axis, double angle)
        {
            if (angle == 0) return vector;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return c * vector + s * math.cross(axis, vector) + (1 - c) * math.dot(axis, vector) * axis;
        }

        private static double3 Rotate(double4 q, double3 v) =>
            v + 2 * math.cross(q.xyz, math.cross(q.xyz, v) + q.w * v);
    }
}
