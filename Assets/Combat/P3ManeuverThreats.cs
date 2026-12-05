using System;
using System.Collections.Generic;
using System.Diagnostics;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class P3ManeuverThreats
    {
        private const float Horizon = 3.2f;
        private const float GuidedInterval = 0.1f;
        private const float OrdinaryInterval = 0.4f;

        private readonly struct PathLeg
        {
            internal readonly Projectile Shot;
            internal readonly float Start, Length;
            internal readonly Vector3 Position, Travel;

            internal PathLeg(in Projectile shot, float start, float length)
            {
                Shot = shot;
                Start = start;
                Length = length;
                Position = ToVector(shot.Position);
                Travel = ToVector(shot.Velocity) * length;
            }
        }

        private readonly struct Threat
        {
            internal readonly Projectile Shot;
            internal readonly GuidedSnapshot? Guided;
            internal readonly Vector3 Min, Max;

            internal Threat(Projectile shot, GuidedSnapshot? guided, Vector3 min, Vector3 max)
            {
                shot.Guided = null;
                Shot = shot;
                Guided = guided;
                Min = min;
                Max = max;
            }
        }

        private readonly struct Probe
        {
            internal readonly int Threat;
            internal readonly float OtherFuse;

            internal Probe(int threat, float otherFuse)
            {
                Threat = threat;
                OtherFuse = otherFuse;
            }
        }

        private readonly struct Risk
        {
            internal readonly InstanceId Id;
            internal readonly float Time, Damage;

            internal Risk(InstanceId id, float time, float damage)
            {
                Id = id;
                Time = time;
                Damage = damage;
            }
        }

        private struct FuseForecast
        {
            internal bool Computed;
            internal InstanceId FirstBody;
            internal float FirstTime;
            internal float? WithoutFirstBody;
        }

        private readonly P3SpatialIndex index = new();
        private readonly List<int> candidates = new();
        private readonly List<Threat> threats = new();
        private readonly List<Probe> probes = new();
        private readonly List<PathLeg> legs = new();
        private readonly Dictionary<int, (int Start, int Count)> paths = new();
        private readonly Dictionary<InstanceId, int> active = new();
        private readonly List<FuseForecast> fuses = new();
        private readonly List<(Vector3 Min, Vector3 Max)> hullSweeps = new();
        private IReadOnlyList<P3NavigationHull> hulls;
        private IReadOnlyDictionary<InstanceId, int> hullIndices;
        private float arena;

        internal bool Active(InstanceId id) => active.ContainsKey(id);

        internal void CopyPath(InstanceId id, float until, List<Vector3> destination)
        {
            destination.Clear();
            if (!active.TryGetValue(id, out int index) || until <= 0)
                return;
            EnsurePath(index);
            var path = paths[index];
            if (path.Count == 0)
                return;
            destination.Add(ToVector(legs[path.Start].Shot.Position));
            for (int i = path.Start; i < path.Start + path.Count; i++)
            {
                var leg = legs[i];
                if (leg.Start >= until)
                    break;
                destination.Add(ToVector(leg.Shot.Position + leg.Shot.Velocity * Mathf.Min(leg.Length, until - leg.Start)));
            }
        }

        internal void Build(ProjectileRun flights, IReadOnlyList<P3NavigationHull> bodies,
            IReadOnlyDictionary<InstanceId, int> bodyIndices, ref P3ManeuverMetrics metrics)
        {
            long start = Stopwatch.GetTimestamp();
            hulls = bodies;
            hullIndices = bodyIndices;
            arena = (float)flights.ArenaRadius;
            active.Clear();
            index.Clear();
            threats.Clear();
            paths.Clear();
            legs.Clear();
            fuses.Clear();
            hullSweeps.Clear();
            for (int i = 0; i < flights.Count; i++)
            {
                ref readonly var shot = ref flights.At(i);
                GuidedSnapshot? guided = shot.IsGuided ? new GuidedSnapshot(shot) : null;
                if (!guided.HasValue && (shot.Ordinary == null || shot.Ordinary.Launch.Calibre < (int)InstallationCalibre.L))
                    continue;
                var begin = ToVector(shot.Position);
                float time = Mathf.Min(Horizon, (float)shot.Lifetime);
                var end = begin;
                var reach = Vector3.one * 0.01f;
                if (guided is GuidedSnapshot ordnance)
                {
                    var parameters = ordnance.Launch.Parameters;
                    float speed = Mathf.Max(parameters.MaxSpeed, ToVector(shot.Velocity).magnitude);
                    float travelled = Mathf.Min(time * speed, parameters.MaxPath - (float)ordnance.Path);
                    reach = Vector3.one * (Mathf.Max(0, travelled) + parameters.BlastRadius + parameters.ProximityRadius + 0.01f);
                }
                else
                    end += ToVector(shot.Velocity) * time;

                var min = Vector3.Min(begin, end) - reach;
                var max = Vector3.Max(begin, end) + reach;
                index.Add(min, max, threats.Count);
                active.Add(shot.Id, threats.Count);
                threats.Add(new Threat(shot, guided, min, max));
                fuses.Add(default);
            }
            if (flights.GuidedCount > 0)
                foreach (var body in bodies)
                {
                    var pose = body.Pose;
                    var end = pose.Position + pose.LinearVelocity * Horizon;
                    var pad = Vector3.one * body.Radius;
                    hullSweeps.Add((Vector3.Min(pose.Position, end) - pad, Vector3.Max(pose.Position, end) + pad));
                }
            index.Seal();
            metrics.IndexTime += Stopwatch.GetTimestamp() - start;
        }

        internal P3MotionIntent Resolve(P3ManeuverState state, in P3NavigationHull own, in P3MotionIntent desired,
            P3ManeuverNavigation navigation, bool exhaustive, ref P3ManeuverMetrics metrics)
        {
            long started = Stopwatch.GetTimestamp();
            Find(own, exhaustive, ref metrics);
            var risk = MeasureTimed(own, desired, out float loss, ref metrics);
            state.Threat = risk.Id;
            state.ThreatTime = risk.Id.IsValid ? risk.Time : float.PositiveInfinity;
            state.EvasionActive = false;
            var best = desired;
            if (risk.Id.IsValid)
            {
                var rotation = own.Pose.Orientation;
                var forward = rotation * Vector3.forward;
                var flight = own.Ship.Stats.Motion.Flight;
                Span<P3MotionIntent> options = stackalloc P3MotionIntent[7];
                P3ManeuverNavigation.FillOptions(desired, rotation * Vector3.right, forward, flight.ForwardSpeed, options);
                float bestRisk = loss;
                float bestTime = risk.Time;
                float bestCost = 0;
                foreach (var option in options)
                {
                    metrics.EvasionOptions++;
                    var bounded = P3ManeuverNavigation.Bound(own, option, arena, out bool atBoundary);
                    if (atBoundary)
                        continue;
                    var result = MeasureTimed(own, bounded, out float candidateLoss, ref metrics);
                    float time = result.Id.IsValid ? result.Time : float.PositiveInfinity;
                    if (candidateLoss > bestRisk || candidateLoss == bestRisk && time < bestTime)
                        continue;
                    navigation.Nearest(own, bounded, out float contact, ref metrics);
                    if (float.IsFinite(contact))
                        continue;
                    float cost = (P3ManeuverFlight.Limit(bounded.Velocity, rotation, flight) -
                        P3ManeuverFlight.Limit(desired.Velocity, rotation, flight)).sqrMagnitude;
                    if (candidateLoss < bestRisk || time > bestTime + 0.02f || time == bestTime && cost < bestCost)
                    {
                        best = bounded;
                        bestRisk = candidateLoss;
                        bestTime = time;
                        bestCost = cost;
                        state.EvasionActive = true;
                    }
                }
                if (state.EvasionActive)
                {
                    state.Priority = P3MotionPriority.Evasion;
                    state.Reason = P3MotionReason.Projectile;
                }
            }
            metrics.ThreatTime += Stopwatch.GetTimestamp() - started;
            return best;
        }

        private void Find(in P3NavigationHull own, bool exhaustive, ref P3ManeuverMetrics metrics)
        {
            long start = Stopwatch.GetTimestamp();
            var flight = own.Ship.Stats.Motion.Flight;
            float speed = Mathf.Max(own.Pose.LinearVelocity.magnitude,
                Mathf.Max(flight.ForwardSpeed, Mathf.Max(flight.LateralSpeed, flight.ReverseSpeed)));
            var pad = Vector3.one * (own.Radius + speed * Horizon + 0.01f);
            index.Query(own.Pose.Position - pad, own.Pose.Position + pad, candidates, exhaustive);
            metrics.Queries++;
            metrics.Candidates += candidates.Count;
            metrics.QueryTime += Stopwatch.GetTimestamp() - start;
            probes.Clear();
            foreach (int i in candidates)
            {
                var threat = threats[i];
                bool friendly = threat.Shot.Side == own.Ship.Side;
                if (friendly && (threat.Guided.HasValue ? own.Ship.Resources.Shield <= 0 || threat.Shot.Shield <= 0
                    : threat.Shot.Origin != ShotOrigin.Manual))
                    continue;
                if (!threat.Guided.HasValue && threat.Shot.Source == own.Id)
                    continue;
                long pathStart = metrics.Detailed ? Stopwatch.GetTimestamp() : 0;
                metrics.PredictionLegs += EnsurePath(i);
                if (metrics.Detailed)
                    metrics.PathTime += Stopwatch.GetTimestamp() - pathStart;
                long fuseStart = metrics.Detailed ? Stopwatch.GetTimestamp() : 0;
                float detonation = threat.Guided.HasValue ? OtherFuse(i, own.Id, exhaustive, ref metrics) : float.PositiveInfinity;
                if (metrics.Detailed)
                    metrics.FuseTime += Stopwatch.GetTimestamp() - fuseStart;
                probes.Add(new Probe(i, detonation));
            }
        }

        private int EnsurePath(int index)
        {
            if (paths.ContainsKey(index))
                return 0;
            var item = threats[index];
            var shot = item.Shot;
            var guided = item.Guided;
            double path = guided?.Path ?? 0;
            var direction = guided?.Direction ?? default;
            float tick = 0;
            int begin = legs.Count;
            bool steers = guided.HasValue && hullIndices.TryGetValue(guided.Value.Target, out _);
            var target = steers ? hulls[hullIndices[guided.Value.Target]].Pose : default;
            while (tick < Horizon && shot.Lifetime > 0)
            {
                double interval = Math.Min(guided.HasValue ? GuidedInterval : OrdinaryInterval, Horizon - tick);
                if (steers)
                {
                    var velocity = ToDouble(target.LinearVelocity);
                    shot.Velocity = GuidedFlight.SteeredVelocity(guided.Value.Launch.Parameters, direction, shot.Velocity,
                        ToDouble(target.Position) + velocity * tick - shot.Position, velocity, shot.Lifetime, path,
                        interval, out direction);
                }
                double speed = math.length(shot.Velocity);
                double pathLimit = guided.HasValue && speed > 0
                    ? (guided.Value.Launch.Parameters.MaxPath - path) / speed : double.PositiveInfinity;
                double exit = ContinuousContact.ArenaExit(shot.Position, shot.Velocity, arena);
                float length = (float)Math.Min(interval, Math.Min(shot.Lifetime, Math.Min(pathLimit, exit)));
                if (length <= 0)
                    break;
                legs.Add(new PathLeg(shot, tick, length));
                tick += length;
                shot.Position += shot.Velocity * length;
                shot.Lifetime -= length;
                path += speed * length;
                if (length < interval || Horizon - tick < 1e-5f)
                    break;
            }
            paths.Add(index, (begin, legs.Count - begin));
            return legs.Count - begin;
        }

        private float OtherFuse(int index, InstanceId own, bool exhaustive, ref P3ManeuverMetrics metrics)
        {
            metrics.FuseQueries++;
            if (exhaustive)
                return ScanFuse(index, own, out _, ref metrics, exhaustive: true);

            var cached = fuses[index];
            if (!cached.Computed)
            {
                cached.FirstTime = ScanFuse(index, default, out cached.FirstBody, ref metrics);
                cached.Computed = true;
                fuses[index] = cached;
            }
            if (cached.FirstBody != own)
                return cached.FirstTime;
            if (!cached.WithoutFirstBody.HasValue)
            {
                // Only the hull producing the first contact can change the minimum when excluded.
                cached.WithoutFirstBody = ScanFuse(index, own, out _, ref metrics);
                fuses[index] = cached;
            }
            return cached.WithoutFirstBody.Value;
        }

        private float ScanFuse(int index, InstanceId excluded, out InstanceId firstBody, ref P3ManeuverMetrics metrics,
            bool exhaustive = false)
        {
            metrics.FuseScans++;
            var threat = threats[index];
            float first = float.PositiveInfinity;
            firstBody = default;
            var path = paths[index];
            float proximity = threat.Guided.Value.Launch.Parameters.ProximityRadius;
            for (int bodyIndex = 0; bodyIndex < hulls.Count; bodyIndex++)
            {
                var body = hulls[bodyIndex];
                if (body.Id == excluded || body.Id == threat.Shot.Source)
                    continue;
                bool direct = ProjectileRun.CanContactP3(threat.Shot, body.Id, body.Ship.Side,
                    body.Class <= P3ModuleCarrier.C ? ShipContactClass.Small : ShipContactClass.Large,
                    body.Class == P3ModuleCarrier.Base);
                float radius = body.Ship.Side != threat.Shot.Side ? proximity : 0f;
                if (!exhaustive && !direct && radius <= 0)
                    continue;
                var (min, max) = hullSweeps[bodyIndex];
                if (min.x > threat.Max.x || max.x < threat.Min.x || min.y > threat.Max.y || max.y < threat.Min.y ||
                    min.z > threat.Max.z || max.z < threat.Min.z)
                    continue;
                for (int i = path.Start; i < path.Start + path.Count; i++)
                {
                    var leg = legs[i];
                    if (leg.Start >= first)
                        break;
                    if (!TryBoxAt(body, leg, default, controlled: false, proximity, out var box))
                        continue;
                    metrics.Exact++;
                    metrics.FuseExact++;
                    float contact = Fuse(threat, leg, box);
                    if (float.IsFinite(contact))
                    {
                        if (contact < first)
                        {
                            first = contact;
                            firstBody = body.Id;
                        }
                        break;
                    }
                }
            }
            return first;
        }

        private Risk MeasureTimed(in P3NavigationHull own, in P3MotionIntent intent, out float total, ref P3ManeuverMetrics metrics)
        {
            long start = metrics.Detailed ? Stopwatch.GetTimestamp() : 0;
            var result = Measure(own, intent, out total, ref metrics);
            if (metrics.Detailed)
                metrics.RiskTime += Stopwatch.GetTimestamp() - start;
            return result;
        }

        private Risk Measure(in P3NavigationHull own, in P3MotionIntent intent, out float total, ref P3ManeuverMetrics metrics)
        {
            var primary = new Risk(default, float.PositiveInfinity, 0);
            total = 0;
            foreach (var probe in probes)
            {
                var hazard = threats[probe.Threat];
                var path = paths[probe.Threat];
                var parameters = hazard.Guided?.Launch.Parameters;
                float reach = parameters.HasValue ? Mathf.Max(parameters.Value.BlastRadius, parameters.Value.ProximityRadius) : 0f;
                for (int i = path.Start; i < path.Start + path.Count; i++)
                {
                    var leg = legs[i];
                    if (!TryBoxAt(own, leg, intent, controlled: true, reach, out var body))
                    {
                        if (probe.OtherFuse <= leg.Start + leg.Length)
                            break;
                        continue;
                    }
                    metrics.Exact++;
                    float time;
                    float loss;
                    if (hazard.Guided is GuidedSnapshot guided)
                    {
                        time = Mathf.Min(Fuse(hazard, leg, body), probe.OtherFuse);
                        if (!float.IsFinite(time) || time > leg.Start + leg.Length + 0.00001f)
                            continue;
                        double elapsed = Mathf.Clamp(time - leg.Start, 0, leg.Length);
                        var center = leg.Shot.Position + leg.Shot.Velocity * elapsed;
                        var closest = OrientedBoxContact.ClosestPoint(center, body, elapsed * ContinuousContact.Step / leg.Length);
                        float scale = Mathf.Clamp01(1 - (float)math.distance(center, closest) / guided.Launch.Parameters.BlastRadius);
                        loss = Damage(own, hazard.Shot, scale);
                    }
                    else
                    {
                        if (!ProjectileRun.CanDamageP3Direct(hazard.Shot, body))
                            break;
                        time = Contact(leg, body);
                        if (!float.IsFinite(time))
                            continue;
                        loss = Damage(own, hazard.Shot, 1, ordinary: true);
                    }
                    if (loss > 0)
                    {
                        total += loss;
                        if (time < primary.Time || time == primary.Time &&
                            (loss > primary.Damage || loss == primary.Damage && hazard.Shot.Id.Value < primary.Id.Value))
                            primary = new Risk(hazard.Shot.Id, time, loss);
                    }
                    break;
                }
            }
            return primary;
        }

        private static float Damage(in P3NavigationHull own, in Projectile shot, float scale, bool ordinary = false)
        {
            var resources = own.Ship.Resources;
            float nominalShield = shot.Shield * scale;
            float shieldLost = Mathf.Min(resources.Shield, nominalShield);
            if (!ordinary && own.Ship.Side == shot.Side)
                return shieldLost;
            float hullFactor = resources.Shield == 0 ? 1f : nominalShield > resources.Shield
                ? (nominalShield - resources.Shield) / nominalShield : 0f;
            return shieldLost + shot.Hull * scale * hullFactor;
        }

        private static float Fuse(in Threat hazard, in PathLeg leg, in Body body)
        {
            if (body.Id == hazard.Shot.Source)
                return float.PositiveInfinity;
            float contact = ProjectileRun.CanContactP3(hazard.Shot, body) ? Contact(leg, body) : float.PositiveInfinity;
            float distance = hazard.Guided.Value.Launch.Parameters.ProximityRadius;
            if (distance > 0 && body.Side != hazard.Shot.Side)
                contact = Mathf.Min(contact, Contact(leg, body, distance));
            return contact;
        }

        private static bool TryBoxAt(in P3NavigationHull hull, in PathLeg leg, in P3MotionIntent motion, bool controlled,
            float reach, out Body box)
        {
            var pose = hull.Pose;
            float endTime = leg.Start + leg.Length;
            var start = controlled ? P3ManeuverFlight.Travel(hull.Ship, motion, leg.Start) : pose.LinearVelocity * leg.Start;
            var end = controlled ? P3ManeuverFlight.Travel(hull.Ship, motion, endTime) : pose.LinearVelocity * endTime;
            var relative = leg.Position - pose.Position;
            var sweptEnd = relative + leg.Travel;
            if (!P3ManeuverFlight.SweptRadius(relative - start, sweptEnd - end, hull.Radius + reach + 0.01f))
            {
                box = default;
                return false;
            }
            box = Body.OrientedBox(hull.Id, hull.Ship.Side, ToDouble(pose.Position + start), ToDouble(pose.Position + end),
                P3ManeuverFlight.OrientationAt(pose, leg.Start), P3ManeuverFlight.OrientationAt(pose, endTime),
                ToDouble(hull.Contact.ColliderHalfSize), ToDouble(hull.Contact.LocalColliderCenter),
                hull.Class <= P3ModuleCarrier.C ? ShipContactClass.Small : ShipContactClass.Large,
                hull.Class == P3ModuleCarrier.Base);
            return true;
        }

        private static float Contact(in PathLeg leg, in Body body, float proximity = 0)
        {
            // Map the prediction segment to B5's native 20 ms contact interval.
            var shot = leg.Shot;
            shot.Velocity *= leg.Length / ContinuousContact.Step;
            double hit = OrientedBoxContact.First(shot, body, ContinuousContact.Step, proximity);
            return leg.Start + (float)(hit * leg.Length / ContinuousContact.Step);
        }

        private static Vector3 ToVector(double3 value) => (Vector3)(float3)value;
        private static double3 ToDouble(Vector3 value) => (float3)value;
    }
}
