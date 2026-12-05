using System;
using System.Collections.Generic;
using System.Diagnostics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class P3SpatialIndex
    {
        private readonly struct Entry
        {
            internal readonly Vector3 Min, Max;
            internal readonly int Index;

            internal Entry(Vector3 min, Vector3 max, int index)
            {
                Min = min;
                Max = max;
                Index = index;
            }
        }

        private readonly List<Entry> entries = new();
        private readonly List<float> prefixMaxX = new();
        private static readonly Comparison<Entry> ByMinX = (a, b) => a.Min.x != b.Min.x
            ? a.Min.x.CompareTo(b.Min.x) : a.Index.CompareTo(b.Index);

        internal void Clear() => entries.Clear();

        internal void Add(Vector3 min, Vector3 max, int index) => entries.Add(new Entry(min, max, index));

        internal void Seal()
        {
            entries.Sort(ByMinX);
            prefixMaxX.Clear();
            float maximum = float.NegativeInfinity;
            foreach (var entry in entries)
            {
                maximum = Mathf.Max(maximum, entry.Max.x);
                prefixMaxX.Add(maximum);
            }
        }

        internal void Query(Vector3 min, Vector3 max, List<int> results, bool exhaustive = false)
        {
            results.Clear();
            int first = 0;
            if (!exhaustive)
            {
                int last = entries.Count;
                while (first < last)
                {
                    int mid = first + (last - first) / 2;
                    if (prefixMaxX[mid] < min.x)
                        first = mid + 1;
                    else
                        last = mid;
                }
            }
            for (int i = first; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!exhaustive && entry.Min.x > max.x)
                    break;
                if (exhaustive || (entry.Max.x >= min.x && entry.Min.y <= max.y && entry.Max.y >= min.y &&
                    entry.Min.z <= max.z && entry.Max.z >= min.z))
                    results.Add(entry.Index);
            }
            // Stable candidate evaluation when comparing the indexed and independent exhaustive runs.
            results.Sort();
        }
    }

    internal struct P3ManeuverMetrics
    {
        internal long PlanTime, IndexTime, QueryTime, GeometryTime, ThreatTime, ControllerTime, LastTickTime;
        internal long Plans, Queries, Candidates, Exact, DetectedThreats, Evasions, Avoidances;
        internal long FuseQueries, FuseScans, FuseExact, PredictionLegs, EvasionOptions;
        internal long PathTime, FuseTime, RiskTime;
        internal bool Detailed;
        internal int Active, PlannedThisTick, PeakPlans;
    }

    internal sealed class P3ManeuverNavigation
    {
        internal const float Horizon = 2.4f;
        private const float Margin = 8f;
        private const int Slices = 4;
        private const float SliceSeconds = Horizon / Slices;

        private struct NavigationSlice
        {
            internal Vector3 Start, End;
            internal Quaternion Rotation;
            internal bool HasRotation;
        }
        private readonly P3SpatialIndex index = new();
        private readonly List<int> candidates = new();
        private IReadOnlyList<P3NavigationHull> bodies;

        internal void Build(IReadOnlyList<P3NavigationHull> hulls, ref P3ManeuverMetrics metrics)
        {
            long start = Stopwatch.GetTimestamp();
            bodies = hulls;
            index.Clear();
            for (int i = 0; i < hulls.Count; i++)
            {
                var body = hulls[i];
                var begin = body.Pose.Position;
                var end = begin + body.Pose.LinearVelocity * Horizon;
                var pad = Vector3.one * (body.Radius + Margin);
                index.Add(Vector3.Min(begin, end) - pad, Vector3.Max(begin, end) + pad, i);
            }
            index.Seal();
            metrics.IndexTime += Stopwatch.GetTimestamp() - start;
        }

        internal static bool Responsible(P3ModuleCarrier own, P3ModuleCarrier neighbor) =>
            own != P3ModuleCarrier.Base && (Tier(neighbor) >= Tier(own));

        private static int Tier(P3ModuleCarrier kind) => kind switch
        {
            P3ModuleCarrier.F or P3ModuleCarrier.D or P3ModuleCarrier.C => 0,
            P3ModuleCarrier.U => 1,
            P3ModuleCarrier.Base => 3,
            _ => 2
        };

        internal void Find(in P3NavigationHull own, bool exhaustive, ref P3ManeuverMetrics metrics)
        {
            long start = Stopwatch.GetTimestamp();
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            float speed = Mathf.Max(pose.LinearVelocity.magnitude,
                Mathf.Max(flight.ForwardSpeed, Mathf.Max(flight.LateralSpeed, flight.ReverseSpeed)));
            var pad = Vector3.one * (own.Radius + Margin + speed * Horizon);
            index.Query(pose.Position - pad, pose.Position + pad, candidates, exhaustive);
            metrics.Queries++;
            metrics.Candidates += candidates.Count;
            metrics.QueryTime += Stopwatch.GetTimestamp() - start;
        }

        internal P3MotionIntent Resolve(P3ManeuverState state, in P3NavigationHull own, in P3MotionIntent desired,
            int tick, float arena, ref P3ManeuverMetrics metrics)
        {
            var bounded = Bound(own, desired, arena, out bool atBoundary);
            var obstacle = Nearest(own, bounded, out float first, ref metrics);
            state.BoundaryActive = atBoundary;
            state.Obstacle = obstacle.Id;
            state.ContactTime = first;
            if (!obstacle.Id.IsValid)
            {
                if (atBoundary)
                {
                    state.Priority = P3MotionPriority.Navigation;
                    state.Reason = P3MotionReason.Boundary;
                }
                return bounded;
            }

            state.Priority = P3MotionPriority.Navigation;
            state.Reason = P3MotionReason.Collision;
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            var forward = P3ManeuverFlight.Unit(bounded.Velocity, P3ManeuverFlight.Unit(pose.LinearVelocity,
                pose.Orientation * Vector3.forward));
            var relative = obstacle.Pose.Position - pose.Position;
            var side = P3ManeuverFlight.Perpendicular(P3ManeuverFlight.Unit(relative, forward));
            // Swapping the two participants reverses the side in the symmetric head-on case.
            if (tick >= state.BypassUntil)
            {
                var offset = Vector3.ProjectOnPlane(-relative, forward);
                if (offset.sqrMagnitude > 1f && Vector3.Dot(side, offset) < 0)
                    side = -side;
                state.BypassSide = side;
                state.BypassUntil = tick + 25;
            }
            float speed = Mathf.Max(flight.LateralSpeed, Mathf.Min(flight.ForwardSpeed, pose.LinearVelocity.magnitude));
            Span<P3MotionIntent> options = stackalloc P3MotionIntent[7];
            FillOptions(bounded, state.BypassSide, forward, speed, options);
            var best = bounded;
            float bestTime = first;
            float bestCost = 0;
            float bestClearance = Separation(own, obstacle, bounded);
            foreach (var option in options)
            {
                var candidate = Bound(own, option, arena, out _);
                Nearest(own, candidate, out float time, ref metrics);
                float cost = (candidate.Velocity - bounded.Velocity).sqrMagnitude;
                if (Vector3.Dot(candidate.Velocity, state.BypassSide) < 0)
                    cost += speed * speed * 0.2f;
                float clearance = Separation(own, obstacle, candidate);
                // Every trajectory may already begin inside the navigation margin. In that case,
                // prefer an option that actually opens a gap rather than repeatedly selecting Stop.
                bool opensGap = time == bestTime && float.IsFinite(time) && clearance > bestClearance + 1f;
                bool sameRisk = time == bestTime && (!float.IsFinite(time) || Mathf.Abs(clearance - bestClearance) <= 1f);
                if (time > bestTime || opensGap || sameRisk && cost < bestCost)
                {
                    best = candidate;
                    bestTime = time;
                    bestCost = cost;
                    bestClearance = clearance;
                }
            }
            return best;
        }

        private static float Separation(in P3NavigationHull own, in P3NavigationHull obstacle, in P3MotionIntent intent)
        {
            var other = obstacle.Pose.Position + obstacle.Pose.LinearVelocity * Horizon;
            var end = own.Pose.Position + P3ManeuverFlight.Travel(own.Ship, intent, Horizon);
            return (other - end).magnitude;
        }

        internal static void FillOptions(in P3MotionIntent desired, Vector3 side, Vector3 forward, float speed,
            Span<P3MotionIntent> options)
        {
            var vertical = P3ManeuverFlight.Unit(Vector3.Cross(forward, side), Vector3.up);
            var carry = desired.Velocity * 0.45f;
            options[0] = new P3MotionIntent(carry + side * speed, desired.Heading);
            options[1] = new P3MotionIntent(carry - side * speed, desired.Heading);
            options[2] = new P3MotionIntent(carry + vertical * speed, desired.Heading);
            options[3] = new P3MotionIntent(carry - vertical * speed, desired.Heading);
            options[4] = new P3MotionIntent(carry, desired.Heading);
            options[5] = new P3MotionIntent(-forward * speed, desired.Heading);
            options[6] = P3MotionIntent.Stop(desired.Heading);
        }

        internal P3NavigationHull Nearest(in P3NavigationHull own, in P3MotionIntent intent, out float first,
            ref P3ManeuverMetrics metrics)
        {
            long start = Stopwatch.GetTimestamp();
            first = float.PositiveInfinity;
            P3NavigationHull result = default;
            Span<NavigationSlice> path = stackalloc NavigationSlice[Slices];
            bool prepared = false;
            float maxOwn = Mathf.Max(own.Pose.LinearVelocity.magnitude, intent.Velocity.magnitude);
            foreach (int i in candidates)
            {
                var other = bodies[i];
                if (other.Id == own.Id || !Responsible(own.Class, other.Class))
                    continue;
                if (!CanApproach(own, other, maxOwn, out float radius))
                    continue;
                if (!prepared)
                {
                    PreparePath(own, intent, path);
                    prepared = true;
                }
                float time = FirstContact(own, other, radius, path, ref metrics.Exact);
                if (time < first || time == first && time < float.PositiveInfinity && other.Id.Value < result.Id.Value)
                {
                    first = time;
                    result = other;
                }
            }
            metrics.GeometryTime += Stopwatch.GetTimestamp() - start;
            return result;
        }

        internal static P3MotionIntent Bound(in P3NavigationHull own, in P3MotionIntent intent, float arena, out bool active)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            float distance = pose.Position.magnitude;
            float stopping = pose.LinearVelocity.sqrMagnitude / (2 * P3ManeuverFlight.BrakeAcceleration(flight));
            float available = arena - distance - own.Radius - Margin;
            if (available > stopping + intent.Velocity.magnitude * Horizon)
            {
                active = false;
                return intent;
            }

            var outward = P3ManeuverFlight.Unit(pose.Position, Vector3.forward);
            var velocity = P3ManeuverFlight.Limit(intent.Velocity, pose.Orientation, flight);
            float outwardSpeed = Vector3.Dot(velocity, outward);
            var tangential = Vector3.ProjectOnPlane(velocity, outward);
            float turnIn = tangential.sqrMagnitude * Horizon / Mathf.Max(arena, 1f);
            float brake = Mathf.Min(P3ManeuverFlight.BrakeAcceleration(flight),
                P3ManeuverFlight.Acceleration(-outward, pose.Orientation, flight));
            float limit = available > 0 ? Mathf.Sqrt(2 * brake * available) - turnIn :
                -Mathf.Min(flight.LateralSpeed, -available / Horizon + Mathf.Max(4f, turnIn));
            float actualOutward = Vector3.Dot(pose.LinearVelocity, outward);
            if (actualOutward > 0 && available < actualOutward * actualOutward / (2 * brake) + actualOutward * 0.1f)
                limit = Mathf.Min(limit, -Mathf.Min(flight.LateralSpeed, actualOutward));
            active = outwardSpeed > limit;
            return active ? new P3MotionIntent(tangential + outward * limit, intent.Heading) : intent;
        }

        internal static float FirstContact(in P3NavigationHull own, in P3NavigationHull other, in P3MotionIntent intent)
        {
            if (!CanApproach(own, other, Mathf.Max(own.Pose.LinearVelocity.magnitude, intent.Velocity.magnitude), out float radius))
                return float.PositiveInfinity;
            long exact = 0;
            Span<NavigationSlice> path = stackalloc NavigationSlice[Slices];
            PreparePath(own, intent, path);
            return FirstContact(own, other, radius, path, ref exact);
        }

        private static bool CanApproach(in P3NavigationHull own, in P3NavigationHull other, float maxOwn, out float radius)
        {
            var b = other.Pose;
            radius = own.Radius + other.Radius + 2 * Margin;
            return !((b.Position - own.Pose.Position).sqrMagnitude >
                Mathf.Pow(radius + (maxOwn + b.LinearVelocity.magnitude) * Horizon, 2));
        }

        private static void PreparePath(in P3NavigationHull own, in P3MotionIntent intent, Span<NavigationSlice> path)
        {
            var position = own.Pose.Position;
            var start = position;
            for (int i = 0; i < Slices; i++)
            {
                var end = position + P3ManeuverFlight.Travel(own.Ship, intent, i * SliceSeconds + SliceSeconds);
                path[i] = new NavigationSlice { Start = start, End = end };
                start = end;
            }
        }

        private static float FirstContact(in P3NavigationHull own, in P3NavigationHull other, float radius,
            Span<NavigationSlice> path, ref long exact)
        {
            var b = other.Pose;
            for (int i = 0; i < Slices; i++)
            {
                ref var slice = ref path[i];
                float time = i * SliceSeconds;
                var beginOffset = b.Position + b.LinearVelocity * time - slice.Start;
                var endOffset = b.Position + b.LinearVelocity * (time + SliceSeconds) - slice.End;
                if (!P3ManeuverFlight.SweptRadius(beginOffset, endOffset, radius))
                    continue;
                if (!slice.HasRotation)
                {
                    slice.Rotation = P3ManeuverFlight.OrientationAt(own.Pose, time + SliceSeconds * 0.5f);
                    slice.HasRotation = true;
                }
                var rotationA = slice.Rotation;
                var rotationB = P3ManeuverFlight.OrientationAt(b, time + SliceSeconds * 0.5f);
                var offset = b.Position + b.LinearVelocity * time + rotationB * other.Contact.LocalColliderCenter -
                    slice.Start - rotationA * own.Contact.LocalColliderCenter;
                var velocity = b.LinearVelocity - (slice.End - slice.Start) / SliceSeconds;
                exact++;
                float contact = SweptBoxes(offset, velocity, rotationA, rotationB, own.Contact.ColliderHalfSize,
                    other.Contact.ColliderHalfSize, SliceSeconds);
                if (float.IsFinite(contact))
                    return time + contact;
            }
            return float.PositiveInfinity;
        }

        internal static float SweptBoxes(Vector3 offset, Vector3 velocity, Quaternion a, Quaternion b,
            Vector3 halfA, Vector3 halfB, float limit, float margin = Margin)
        {
            Span<Vector3> first = stackalloc Vector3[] { a * Vector3.right, a * Vector3.up, a * Vector3.forward };
            Span<Vector3> second = stackalloc Vector3[] { b * Vector3.right, b * Vector3.up, b * Vector3.forward };
            var inverseA = Quaternion.Inverse(a);
            var inverseB = Quaternion.Inverse(b);
            float begin = 0, end = limit;
            for (int i = 0; i < 3; i++)
            {
                if (!Overlaps(first[i]) || !Overlaps(second[i]))
                    return float.PositiveInfinity;
                for (int j = 0; j < 3; j++)
                    if (!Overlaps(Vector3.Cross(first[i], second[j])))
                        return float.PositiveInfinity;
            }
            return begin;

            bool Overlaps(Vector3 axis)
            {
                if (axis.sqrMagnitude < 1e-10f)
                    return true;
                axis.Normalize();
                var localA = inverseA * axis;
                var localB = inverseB * axis;
                float radius = Projection(localA, halfA) + Projection(localB, halfB) + margin;
                float position = Vector3.Dot(axis, offset);
                float speed = Vector3.Dot(axis, velocity);
                if (Mathf.Abs(speed) < 1e-5f)
                    return Mathf.Abs(position) <= radius;
                float t0 = (-radius - position) / speed;
                float t1 = (radius - position) / speed;
                begin = Mathf.Max(begin, Mathf.Min(t0, t1));
                end = Mathf.Min(end, Mathf.Max(t0, t1));
                return begin <= end;
            }
        }

        private static float Projection(Vector3 axis, Vector3 half) =>
            Mathf.Abs(axis.x) * half.x + Mathf.Abs(axis.y) * half.y + Mathf.Abs(axis.z) * half.z;
    }
}
