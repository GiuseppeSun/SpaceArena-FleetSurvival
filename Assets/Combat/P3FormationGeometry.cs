using System;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal static class P3FormationGeometry
    {
        internal static float Distance(in P3NavigationHull a, in P3NavigationHull b)
        {
            var ra = a.Pose.Orientation;
            var rb = b.Pose.Orientation;
            var ah = a.Contact.ColliderHalfSize;
            var bh = b.Contact.ColliderHalfSize;
            var ac = a.Pose.Position + ra * a.Contact.LocalColliderCenter;
            var bc = b.Pose.Position + rb * b.Contact.LocalColliderCenter;
            if (float.IsFinite(P3ManeuverNavigation.SweptBoxes(bc - ac, Vector3.zero, ra, rb, ah, bh, 0, 0)))
                return 0f;
            Span<Vector3> first = stackalloc Vector3[8];
            Span<Vector3> second = stackalloc Vector3[8];
            Vertices(first, ac, ra, ah);
            Vertices(second, bc, rb, bh);
            var ia = Quaternion.Inverse(ra);
            var ib = Quaternion.Inverse(rb);
            float best = float.PositiveInfinity;
            // Disjoint convex boxes have a closest vertex/face or edge/edge pair.
            for (int i = 0; i < 8; i++)
            {
                best = Mathf.Min(best, PointBox(ia * (second[i] - ac), ah));
                best = Mathf.Min(best, PointBox(ib * (first[i] - bc), bh));
                for (int edgeA = 1; edgeA <= 4; edgeA *= 2)
                    if ((i & edgeA) == 0)
                        for (int j = 0; j < 8; j++)
                            for (int edgeB = 1; edgeB <= 4; edgeB *= 2)
                                if ((j & edgeB) == 0)
                                    best = Mathf.Min(best, Segments(first[i], first[i | edgeA], second[j], second[j | edgeB]));
            }
            return Mathf.Sqrt(best);
        }

        private static void Vertices(Span<Vector3> points, Vector3 center, Quaternion rotation, Vector3 half)
        {
            for (int i = 0; i < points.Length; i++)
                points[i] = center + rotation * new Vector3((i & 1) == 0 ? -half.x : half.x,
                    (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z);
        }

        private static float PointBox(Vector3 position, Vector3 half)
        {
            var excess = new Vector3(Mathf.Abs(position.x), Mathf.Abs(position.y), Mathf.Abs(position.z)) - half;
            return Vector3.Max(Vector3.zero, excess).sqrMagnitude;
        }

        private static float Segments(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var u = b - a;
            var v = d - c;
            var w = a - c;
            float uu = Vector3.Dot(u, u), vv = Vector3.Dot(v, v), uv = Vector3.Dot(u, v);
            float uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float denominator = uu * vv - uv * uv;
            float s = denominator > 1e-6f * uu * vv ? Mathf.Clamp01((uv * vw - uw * vv) / denominator) : 0f;
            float t = (uv * s + vw) / vv;
            if (t <= 0f || t >= 1f)
            {
                t = Mathf.Clamp01(t);
                s = Mathf.Clamp01((uv * t - uw) / uu);
            }
            return (w + u * s - v * t).sqrMagnitude;
        }
    }
}
