using System;
using UnityEngine;

namespace FleetSurvival.Movement
{
    internal static class HullSeparation
    {
        // For disjoint boxes the nearest pair of features includes a vertex or two edges.
        internal static float Between(BoxCollider first, BoxCollider second)
        {
            if (first.bounds.Intersects(second.bounds) &&
                Physics.ComputePenetration(first, first.transform.position, first.transform.rotation,
                    second, second.transform.position, second.transform.rotation, out _, out _))
                return 0f;

            Span<Vector3> a = stackalloc Vector3[8];
            Span<Vector3> b = stackalloc Vector3[8];
            Corners(first, a);
            Corners(second, b);
            float best = float.PositiveInfinity;
            for (int i = 0; i < 8; i++)
            {
                best = Mathf.Min(best, (second.ClosestPoint(a[i]) - a[i]).sqrMagnitude);
                best = Mathf.Min(best, (first.ClosestPoint(b[i]) - b[i]).sqrMagnitude);
                for (int bit = 1; bit < 8; bit <<= 1)
                {
                    if ((i & bit) != 0)
                        continue;
                    for (int j = 0; j < 8; j++)
                        for (int otherBit = 1; otherBit < 8; otherBit <<= 1)
                        {
                            if ((j & otherBit) == 0)
                                best = Mathf.Min(best, SegmentDistanceSquared(a[i], a[i | bit], b[j], b[j | otherBit]));
                        }
                }
            }
            return Mathf.Sqrt(best);
        }

        private static void Corners(BoxCollider box, Span<Vector3> corners)
        {
            var half = box.size * 0.5f;
            for (int i = 0; i < corners.Length; i++)
            {
                var sign = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                corners[i] = box.transform.TransformPoint(box.center + Vector3.Scale(sign, half));
            }
        }

        private static float SegmentDistanceSquared(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var u = b - a;
            var v = d - c;
            float lengthA = u.magnitude, lengthB = v.magnitude;
            u /= lengthA;
            v /= lengthB;
            var offset = a - c;
            float uv = Vector3.Dot(u, v), alongA = Vector3.Dot(u, offset), alongB = Vector3.Dot(v, offset);
            float determinant = 1f - uv * uv;
            float s = determinant > 1e-7f ? Mathf.Clamp((uv * alongB - alongA) / determinant, 0f, lengthA) : 0f;
            float t = Mathf.Clamp(uv * s + alongB, 0f, lengthB);
            s = Mathf.Clamp(uv * t - alongA, 0f, lengthA);
            return (offset + u * s - v * t).sqrMagnitude;
        }
    }
}
