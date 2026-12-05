using System;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    internal static class OrientedBoxContact
    {
        internal const double SpatialTolerance = 1e-6;
        private const double TimeTolerance = 1e-9;
        private const double Miss = double.PositiveInfinity;

        internal static double RayAtEnd(double3 start, double3 direction, double range, in Body body) =>
            Frozen(start - body.End, direction, body, 0, range, ContinuousContact.Step, 0, 0);

        internal static double First(in Projectile shot, in Body body, double limit, double proximity = 0)
        {
            var start = shot.Position - body.Start;
            var velocity = shot.Velocity - (body.End - body.Start) / ContinuousContact.Step;
            if (body.Angle == 0)
                return Frozen(start, velocity, body, 0, limit, 0, 0, proximity);

            double radius = math.length(body.BoxHalf + math.abs(body.BoxOffset));
            double angularSpeed = body.Angle / ContinuousContact.Step;
            double speedBound = math.length(velocity) + radius * angularSpeed;
            double tolerance = Math.Min(TimeTolerance, SpatialTolerance / (2 * Math.Max(1, speedBound)));
            return Search(start, velocity, body, 0, limit, radius * angularSpeed, tolerance, proximity);
        }

        private static double Search(double3 start, double3 velocity, in Body body, double lo, double hi,
            double rotationSpeed, double tolerance, double proximity)
        {
            double mid = (lo + hi) / 2;
            // Every point of the real box stays within this distance of its midpoint orientation.
            double inflation = rotationSpeed * (hi - lo) / 2 + 1e-10;
            double possible = Frozen(start, velocity, body, lo, hi, mid, inflation, proximity);
            if (double.IsPositiveInfinity(possible))
                return Miss;
            if (DistanceSquared(ToLocal(start + velocity * lo, body, lo) - body.BoxOffset, body.BoxHalf) <= proximity * proximity)
                return lo;
            if (hi - lo <= tolerance || mid == lo || mid == hi)
                return possible;

            double left = Search(start, velocity, body, lo, mid, rotationSpeed, tolerance, proximity);
            return double.IsPositiveInfinity(left)
                ? Search(start, velocity, body, mid, hi, rotationSpeed, tolerance, proximity) : left;
        }

        private static double DistanceSquared(double3 point, double3 half) =>
            math.lengthsq(point - math.clamp(point, -half, half));

        private static double Frozen(double3 start, double3 velocity, in Body body, double lo, double hi,
            double orientationTime, double inflation, double proximity)
        {
            var orientation = body.BoxOrientation;
            var inverse = new double4(-orientation.xyz, orientation.w);
            double angle = -body.Angle * orientationTime / ContinuousContact.Step;
            if (angle != 0)
            {
                double cosine = Math.Cos(angle), sine = Math.Sin(angle);
                start = Turn(start, body.Spin, cosine, sine);
                velocity = Turn(velocity, body.Spin, cosine, sine);
            }
            var point = Rotate(inverse, start) - body.BoxOffset;
            var rate = Rotate(inverse, velocity);
            if (proximity > 0)
                return FirstWithinRadius(point, rate, body.BoxHalf, lo, hi, proximity + inflation);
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

        private static double FirstWithinRadius(double3 point, double3 rate, double3 half,
            double lo, double hi, double radius)
        {
            double radiusSquared = radius * radius;
            if (DistanceSquared(point + rate * lo, half) <= radiusSquared)
                return lo;

            // Between consecutive crossings of a box plane, the vector to the box is affine.
            Span<double> cuts = stackalloc double[8];
            cuts[0] = lo;
            int count = 1;
            for (int axis = 0; axis < 3; axis++)
            {
                if (rate[axis] == 0)
                    continue;
                InsertCut(cuts, ref count, (-half[axis] - point[axis]) / rate[axis], lo, hi);
                InsertCut(cuts, ref count, (half[axis] - point[axis]) / rate[axis], lo, hi);
            }
            cuts[count++] = hi;
            for (int i = 1; i < count; i++)
            {
                double start = cuts[i - 1];
                double length = cuts[i] - start;
                var atStart = point + rate * start;
                var middle = atStart + rate * (length / 2);
                var outside = math.abs(middle) > half;
                var offset = math.select(default, atStart - math.clamp(middle, -half, half), outside);
                var speed = math.select(default, rate, outside);
                double speedSquared = math.lengthsq(speed);
                if (math.lengthsq(offset) <= radiusSquared)
                    return start;
                if (speedSquared == 0)
                    continue;
                double closestTime = -math.dot(offset, speed) / speedSquared;
                double missSquared = math.lengthsq(offset + closestTime * speed);
                if (missSquared > radiusSquared)
                    continue;
                double entry = closestTime - Math.Sqrt((radiusSquared - missSquared) / speedSquared);
                if (entry >= 0 && entry <= length)
                    return start + entry;
            }
            return DistanceSquared(point + rate * hi, half) <= radiusSquared ? hi : Miss;
        }

        private static void InsertCut(Span<double> cuts, ref int count, double value, double lo, double hi)
        {
            if (value <= lo || value >= hi)
                return;
            int index = count++;
            while (index > 1 && cuts[index - 1] > value)
            {
                cuts[index] = cuts[index - 1];
                index--;
            }
            cuts[index] = value;
        }

        public static double3 ClosestPoint(double3 point, in Body body, double time)
        {
            var pivot = math.lerp(body.Start, body.End, time / ContinuousContact.Step);
            var local = ToLocal(point - pivot, body, time) - body.BoxOffset;
            if (math.all(math.abs(local) <= body.BoxHalf))
                return point;
            var clamped = math.clamp(local, -body.BoxHalf, body.BoxHalf) + body.BoxOffset;
            return pivot + Turn(Rotate(body.BoxOrientation, clamped), body.Spin,
                body.Angle * time / ContinuousContact.Step);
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
            return Turn(vector, axis, Math.Cos(angle), Math.Sin(angle));
        }

        private static double3 Turn(double3 vector, double3 axis, double cosine, double sine) =>
            cosine * vector + sine * math.cross(axis, vector) + (1 - cosine) * math.dot(axis, vector) * axis;

        private static double3 Rotate(double4 q, double3 v) =>
            v + 2 * math.cross(q.xyz, math.cross(q.xyz, v) + q.w * v);
    }
}
