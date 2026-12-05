using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3AttackPhase { Approach, Attack, Extend, Turn }
    internal enum P3MotionPriority { Tactical, Retreat, Evasion, Navigation, Manual }
    internal enum P3MotionReason
    {
        Assigned, NoTarget, AttackRange, PassComplete, Clearance, TurnComplete, OrbitalRange,
        OrbitBlocked, Retreat, ShieldDodge, Collision, Boundary, Projectile, Manual, Resume,
        MoveTo, Follow, ProtectEscort, Formation
    }

    internal sealed class P3ManeuverState
    {
        internal readonly InstanceId Carrier;
        internal DefinitionId Profile;
        internal P3AiBehavior Behavior;
        internal P3AiMode Mode;
        internal InstanceId Target, Obstacle, Threat;
        internal P3Order Order;
        internal P3AttackPhase Phase;
        internal P3MotionPriority Priority;
        internal P3MotionReason Reason;
        internal P3MotionIntent Tactical, Applied;
        internal Vector3 Pass, PassSide, OrbitNormal, BypassSide, RandomSide;
        internal int OrbitSign, NextOrbitChange, NextPlan, BypassUntil, RandomUntil, Cycles, PhaseSince;
        internal float Distance, Range, ExitDistance, ExitBudget, ContactTime, ThreatTime;
        internal float DesiredGap, SurfaceGap;
        internal bool ProtectEngaged;
        internal bool OrbitActive, RangeUnreachable, EvasionActive, BoundaryActive;
        internal uint Random;

        internal P3ManeuverState(InstanceId carrier, int seed)
        {
            Carrier = carrier;
            unchecked
            {
                Random = ((uint)carrier.Value ^ ((uint)seed * 0x9E3779B9u)) * 0x85EBCA6Bu;
            }
            if (Random == 0)
                Random = 1;
        }

        internal void Restart(int tick, P3MotionReason reason)
        {
            RestartTactics(tick, reason);
            BypassSide = Vector3.zero;
            BypassUntil = 0;
            EvasionActive = BoundaryActive = false;
            Obstacle = Threat = default;
            ContactTime = ThreatTime = float.PositiveInfinity;
            Applied = P3MotionIntent.Stop();
        }

        internal void RestartTactics(int tick, P3MotionReason reason)
        {
            Phase = P3AttackPhase.Approach;
            PhaseSince = tick;
            Pass = PassSide = OrbitNormal = RandomSide = Vector3.zero;
            OrbitSign = NextOrbitChange = RandomUntil = 0;
            OrbitActive = RangeUnreachable = ProtectEngaged = false;
            Distance = Range = ExitDistance = ExitBudget = 0;
            DesiredGap = SurfaceGap = 0;
            Reason = reason;
            Tactical = P3MotionIntent.Stop();
        }

        internal uint Sample()
        {
            Random ^= Random << 13;
            Random ^= Random >> 17;
            Random ^= Random << 5;
            return Random;
        }
    }

    internal static class P3ManeuverTactics
    {
        internal static P3MotionIntent Plan(P3ManeuverState state, in P3NavigationHull own, P3NavigationHull? target,
            in P3AiIntent ai, P3AiRetreatReason retreatReason, int tick, float arena, P3NavigationHull? anchor = null,
            P3FormationIntent? formation = null)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            state.Range = (float)Math.Min(ai.WorkingRange ?? 0, float.MaxValue);
            state.Distance = target.HasValue ? Vector3.Distance(pose.Position, target.Value.Pose.Position) : 0f;
            state.Priority = P3MotionPriority.Tactical;
            state.ProtectEngaged = false;
            state.DesiredGap = state.SurfaceGap = 0;
            if (state.Mode == P3AiMode.Retreat)
                return Retreat(state, pose, flight, ai, retreatReason, tick);
            if (ai.Order.Kind == P3OrderKind.MoveTo)
                return P3ManeuverOrders.Move(state, own, ai.Order.Point, arena);
            if (ai.Order.Kind == P3OrderKind.Follow && anchor is { } followed)
                return P3ManeuverOrders.Escort(state, own, followed, ai.EscortLocalDirection);
            if (ai.Order.Kind == P3OrderKind.Protect && anchor is { } guarded)
            {
                if (formation is not { HoldLine: true } && target is { } threat &&
                    (threat.Pose.Position - guarded.Pose.Position).sqrMagnitude <= P3AiRun.ProtectRadius * P3AiRun.ProtectRadius)
                {
                    var engagement = Combat(state, own, threat, ai, tick, arena);
                    if (P3ManeuverOrders.InsideProtection(own, guarded, engagement))
                    {
                        state.ProtectEngaged = true;
                        return engagement;
                    }
                    state.RestartTactics(tick, P3MotionReason.ProtectEscort);
                }
                return formation is { } slot ? P3ManeuverOrders.Formation(state, own, guarded, slot) :
                    P3ManeuverOrders.Escort(state, own, guarded, ai.EscortLocalDirection);
            }
            if (!target.HasValue)
            {
                state.Reason = P3MotionReason.NoTarget;
                return P3MotionIntent.Stop();
            }

            return Combat(state, own, target.Value, ai, tick, arena);
        }

        private static P3MotionIntent Combat(P3ManeuverState state, in P3NavigationHull own,
            in P3NavigationHull target, in P3AiIntent ai, int tick, float arena) =>
            state.Behavior == P3AiBehavior.AttackRun
                ? AttackRun(state, own, target, tick, arena)
                : Orbit(state, own, target, ai.PreferredOrientation, tick, arena);

        private static P3MotionIntent Retreat(P3ManeuverState state, in ShipKinematics pose, HullFlightProfile flight,
            in P3AiIntent ai, P3AiRetreatReason reason, int tick)
        {
            state.Priority = P3MotionPriority.Retreat;
            state.Reason = P3MotionReason.Retreat;
            var away = P3ManeuverFlight.Unit(ai.RetreatDirection, Vector3.zero);
            if (away == Vector3.zero)
                return P3MotionIntent.Stop(ai.PreferredOrientation);

            var direction = away;
            if (state.Behavior == P3AiBehavior.AttackRun && (reason & P3AiRetreatReason.Shield) != 0)
            {
                if (tick >= state.RandomUntil)
                {
                    var lateral = P3ManeuverFlight.Perpendicular(away);
                    float angle = (state.Sample() >> 8) * (360f / 16777216f);
                    state.RandomSide = Quaternion.AngleAxis(angle, away) * lateral;
                    state.RandomUntil = tick + 25 + (int)(state.Sample() % 36);
                }
                direction = (away + 0.42f * Vector3.ProjectOnPlane(state.RandomSide, away)).normalized;
                state.Priority = P3MotionPriority.Evasion;
                state.Reason = P3MotionReason.ShieldDodge;
            }
            else
            {
                state.RandomUntil = 0;
                state.RandomSide = Vector3.zero;
            }
            var heading = ai.PreferredOrientation ?? P3ManeuverFlight.Heading(direction, pose.Orientation);
            return new P3MotionIntent(direction * flight.ForwardSpeed, heading);
        }

        private static P3MotionIntent AttackRun(P3ManeuverState state, in P3NavigationHull own,
            in P3NavigationHull target, int tick, float arena)
        {
            var pose = own.Pose;
            var motion = own.Ship.Stats.Motion;
            var flight = motion.Flight;
            var relative = target.Pose.Position - pose.Position;
            var facing = P3ManeuverFlight.Unit(relative, pose.Orientation * Vector3.forward);
            var targetVelocity = target.Pose.LinearVelocity;
            float envelope = own.Radius + target.Radius;
            float clearance = envelope + Mathf.Max(12f, envelope * 0.08f);
            float lane = clearance * 1.18f;
            float braking = P3ManeuverFlight.BrakeAcceleration(flight);
            float turnTime = Mathf.PI / motion.MaxAngularSpeed + motion.MaxAngularSpeed / motion.AngularAcceleration;
            float entry = Mathf.Max(state.Range * 0.9f, lane * 1.8f);
            float lead = Mathf.Min(1f, state.Distance / (flight.ForwardSpeed + targetVelocity.magnitude));
            var leadTarget = target.Pose.Position + targetVelocity * lead;

            if (state.Pass == Vector3.zero)
            {
                state.Pass = facing;
                var existingLateral = Vector3.ProjectOnPlane(pose.LinearVelocity - targetVelocity, facing);
                state.PassSide = P3ManeuverFlight.Unit(existingLateral, P3ManeuverFlight.Perpendicular(facing));
                if ((leadTarget + state.PassSide * lane).sqrMagnitude > (leadTarget - state.PassSide * lane).sqrMagnitude)
                    state.PassSide = -state.PassSide;
            }

            if (state.Phase == P3AttackPhase.Approach && state.Distance <= entry)
            {
                state.Pass = facing;
                state.PassSide = P3ManeuverFlight.Unit(Vector3.ProjectOnPlane(state.PassSide, facing),
                    P3ManeuverFlight.Perpendicular(facing));
                Phase(state, P3AttackPhase.Attack, P3MotionReason.AttackRange, tick);
            }

            if (state.Phase == P3AttackPhase.Attack && Vector3.Dot(relative, state.Pass) <= clearance * 0.1f)
            {
                Phase(state, P3AttackPhase.Extend, P3MotionReason.PassComplete, tick);
                float available = Room(pose.Position, state.Pass, arena - own.Radius);
                state.ExitBudget = state.Distance + Mathf.Max(0, available - clearance);
            }

            if (state.Phase == P3AttackPhase.Extend)
            {
                float outward = Mathf.Max(0, Vector3.Dot(pose.LinearVelocity, state.Pass));
                float room = Room(pose.Position, state.Pass, arena - own.Radius);
                float exitSpeed = Mathf.Max(outward, Mathf.Min(flight.ForwardSpeed, SpaceSpeed(room, braking, turnTime)));
                float following = Mathf.Max(0, Vector3.Dot(targetVelocity, state.Pass));
                state.ExitDistance = clearance + exitSpeed * exitSpeed / (2 * braking) + exitSpeed * turnTime / Mathf.PI +
                    following * turnTime;
                if (state.Distance >= Mathf.Min(state.ExitDistance, state.ExitBudget) &&
                    Vector3.Dot(relative, state.Pass) <= 0 || room <= Mathf.Max(clearance, outward * outward / (2 * braking)))
                    Phase(state, P3AttackPhase.Turn, P3MotionReason.Clearance, tick);
                else
                    return new P3MotionIntent(state.Pass * Mathf.Min(flight.ForwardSpeed, SpaceSpeed(room, braking, turnTime)),
                        P3ManeuverFlight.Heading(state.Pass, pose.Orientation));
            }

            if (state.Phase == P3AttackPhase.Turn)
            {
                var bearing = P3ManeuverFlight.Heading(leadTarget - pose.Position, pose.Orientation);
                if (Vector3.Dot(pose.Orientation * Vector3.forward, bearing * Vector3.forward) >= 0.94f &&
                    pose.AngularVelocity.magnitude <= motion.MaxAngularSpeed * 0.55f)
                {
                    state.Cycles++;
                    state.Pass = facing;
                    Phase(state, P3AttackPhase.Approach, P3MotionReason.TurnComplete, tick);
                }
                else
                {
                    var coasting = state.PassSide * Mathf.Min(flight.LateralSpeed * 0.65f,
                        SpaceSpeed(Room(pose.Position, state.PassSide, arena - own.Radius), braking, turnTime));
                    return new P3MotionIntent(coasting, bearing);
                }
            }

            var point = leadTarget + state.PassSide * lane;
            if (state.Phase == P3AttackPhase.Attack)
                point += state.Pass * lane;
            var direction = P3ManeuverFlight.Unit(point - pose.Position, state.Pass);
            float speed = Mathf.Min(flight.ForwardSpeed,
                SpaceSpeed(Room(pose.Position, direction, arena - own.Radius), braking, turnTime));
            var nose = Vector3.Dot(direction, facing) >= 0.88f ? facing : direction;
            return new P3MotionIntent(direction * speed + targetVelocity,
                P3ManeuverFlight.Heading(nose, pose.Orientation));
        }

        private static P3MotionIntent Orbit(P3ManeuverState state, in P3NavigationHull own, in P3NavigationHull target,
            Quaternion? preferred, int tick, float arena)
        {
            var pose = own.Pose;
            var flight = own.Ship.Stats.Motion.Flight;
            var radial = P3ManeuverFlight.Unit(pose.Position - target.Pose.Position, pose.Orientation * Vector3.back);
            var relative = pose.LinearVelocity - target.Pose.LinearVelocity;
            if (state.OrbitSign == 0)
            {
                var plane = Vector3.Cross(radial, relative);
                if (plane.sqrMagnitude < 0.01f)
                    plane = Vector3.Cross(radial, Vector3.ProjectOnPlane(pose.Orientation * Vector3.right, radial));
                state.OrbitNormal = P3ManeuverFlight.Unit(plane, P3ManeuverFlight.Perpendicular(radial));
                var initialTangent = Vector3.Cross(state.OrbitNormal, radial);
                state.OrbitSign = Vector3.Dot(initialTangent, relative) >= 0 ? 1 : -1;
                state.NextOrbitChange = tick + 100;
            }

            var tangent = P3ManeuverFlight.Unit(Vector3.Cross(state.OrbitNormal, radial),
                P3ManeuverFlight.Perpendicular(radial)) * state.OrbitSign;
            float geometry = own.Support(-radial) + target.Support(radial) + Mathf.Max(16, own.Radius * 0.04f);
            float range = Mathf.Max(state.Range, geometry);
            float error = range - state.Distance;
            state.RangeUnreachable = state.Range <= 0 || geometry > state.Range;
            state.Reason = P3MotionReason.OrbitalRange;
            if (tick >= state.NextOrbitChange && (state.Obstacle.IsValid || state.BoundaryActive) &&
                (Vector3.Dot(state.BypassSide, tangent) < -0.5f ||
                 Room(pose.Position, tangent, arena - own.Radius) < flight.LateralSpeed * 2f &&
                 Room(pose.Position, -tangent, arena - own.Radius) > flight.LateralSpeed * 4f))
            {
                state.OrbitSign = -state.OrbitSign;
                state.NextOrbitChange = tick + 150;
                state.Reason = P3MotionReason.OrbitBlocked;
                tangent = -tangent;
            }

            float radialGain = P3ManeuverFlight.Acceleration(-radial, pose.Orientation, flight);
            float radialBraking = Mathf.Min(radialGain, P3ManeuverFlight.Acceleration(radial, pose.Orientation, flight));
            float radialSpeed = P3ManeuverFlight.Speed(error < 0 ? -radial : radial, pose.Orientation, flight);
            float correction = Mathf.Clamp(error * 0.45f - Vector3.Dot(relative, radial) * 0.25f, -radialSpeed, radialSpeed);
            correction = Mathf.Sign(correction) * Mathf.Min(Mathf.Abs(correction), Mathf.Sqrt(2f * radialBraking * Mathf.Abs(error)));
            float blend = 1f - Mathf.Clamp01((Mathf.Abs(error) / range - 0.12f) / 0.55f);
            float tangentLimit = Mathf.Min(P3ManeuverFlight.Speed(tangent, pose.Orientation, flight),
                Mathf.Sqrt(radialGain * range) * 0.7f);
            // An angularly slow hull may keep its current firing orientation if C1 says it is already usable.
            if (preferred is Quaternion heading && Quaternion.Angle(heading, pose.Orientation) > 35f)
                tangentLimit = Mathf.Min(tangentLimit, range * own.Ship.Stats.Motion.MaxAngularSpeed * 0.8f);
            state.OrbitActive = blend > 0.5f;
            var velocity = target.Pose.LinearVelocity + tangent * (tangentLimit * 0.78f * blend) + radial * correction;
            float fastestDirection = Mathf.Max(flight.ForwardSpeed, Mathf.Max(flight.LateralSpeed, flight.ReverseSpeed));
            if (error < 0 && Vector3.Dot(target.Pose.LinearVelocity, -radial) > fastestDirection)
                state.RangeUnreachable = true;
            return new P3MotionIntent(velocity, preferred ?? P3ManeuverFlight.Heading(-radial, pose.Orientation));
        }

        private static void Phase(P3ManeuverState state, P3AttackPhase phase, P3MotionReason reason, int tick)
        {
            state.Reason = reason;
            state.Phase = phase;
            state.PhaseSince = tick;
        }

        internal static float Room(Vector3 position, Vector3 direction, float radius)
        {
            float along = Vector3.Dot(position, direction);
            float discriminant = along * along + radius * radius - position.sqrMagnitude;
            return Mathf.Max(0, Mathf.Sqrt(Mathf.Max(0, discriminant)) - along);
        }

        private static float SpaceSpeed(float clearance, float brake, float turn)
        {
            // Positive solution of v²/(2a) + v*T/pi <= clearance.
            float term = brake * turn / Mathf.PI;
            return 2 * brake * clearance / Mathf.Max(1f, Mathf.Sqrt(term * term + 2 * brake * clearance) + term);
        }
    }
}
