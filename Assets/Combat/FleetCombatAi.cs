using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum CombatManeuver { Search, Approach, AttackPass, BreakAway, Reattack, Position, MoveOrder }

    internal readonly struct ShipIntent
    {
        internal readonly MovementCommand Movement;
        internal readonly bool Fire;

        internal ShipIntent(MovementCommand movement, bool fire)
        {
            Movement = movement;
            Fire = fire;
        }
    }

    internal sealed class FleetCombatAi
    {
        internal const int TacticalTicks = 5;
        internal const float ReattackDistance = 2500f;
        internal const float PositionTolerance = 0.10f;
        private const float MaximumPassEntryDistance = 1500f;
        private const float EscapeWaypointDistance = 2800f;
        private const int PassTimeoutTicks = 300;
        private readonly FixedGun main;
        private readonly CombatTask task;
        private readonly CombatNavigation navigation = new();
        private Vector3 desiredVelocity;
        private Vector3 escapeDirection, escapePoint;
        private int passStarted, nextTacticalStep;
        private CombatManeuver combatManeuver;
        private Vector3? moveOrder;

        internal InstanceId Target { get; private set; }
        internal CombatManeuver Maneuver => moveOrder.HasValue ? CombatManeuver.MoveOrder : combatManeuver;

        internal FleetCombatAi(CombatTask task, ReadOnlySpan<FixedGun> guns)
        {
            this.task = task;
            main = FixedGun.MainBattery(guns);
        }

        internal void Resume()
        {
            nextTacticalStep = 0;
            combatManeuver = CombatManeuver.Search;
            desiredVelocity = Vector3.zero;
            navigation.Reset();
        }

        internal void OrderMove(Vector3? position)
        {
            moveOrder = position;
            Resume();
        }

        internal ShipIntent Update(int step, CombatContact own, ShipKinematics pose, HullMotion hull,
            ReadOnlySpan<CombatContact> contacts, in CombatContact tracked, Bounds obstacle)
        {
            CombatContact target = tracked;
            if (step >= nextTacticalStep || (Target.IsValid && !tracked.Available))
            {
                target = CombatTargeting.Select(own, Target, contacts, task, obstacle.center);
                if (target.Id != Target)
                {
                    Target = target.Id;
                    combatManeuver = CombatManeuver.Search;
                    navigation.Reset();
                }

                var velocity = Decide(step, own, target, pose, hull);
                desiredVelocity = navigation.Route(step, own, velocity, obstacle, contacts);
                nextTacticalStep = step + TacticalTicks;
            }

            Vector3 aim = default;
            bool hasAim = target.Available && main.TryAim(pose, hull, target, out aim);
            bool fire = hasAim && main.CanFire(pose, hull, own, target, contacts, obstacle);
            var forward = pose.Orientation * Vector3.forward;
            var facing = desiredVelocity.normalized;
            if (own.Class == ShipContactClass.Large && target.Available)
                facing = hasAim ? aim : (target.Position - own.Position).normalized;
            else if (hasAim && Vector3.Dot(facing, aim) >= 0.985f)
                facing = aim;

            var movement = own.Class == ShipContactClass.Small
                ? PilotFighter(pose, hull, forward, facing)
                : PilotLargeShip(pose, hull, forward, facing);
            return new ShipIntent(movement, fire);
        }

        private Vector3 Decide(int step, CombatContact own, CombatContact target, ShipKinematics pose, HullMotion hull)
        {
            if (moveOrder is Vector3 point)
            {
                var error = point - own.Position;
                if (error.sqrMagnitude > 25f * 25f)
                    return Vector3.ClampMagnitude(error * 0.7f, hull.NominalSpeed * 0.65f);
                moveOrder = null;
            }
            if (!own.Available || !target.Available)
            {
                combatManeuver = CombatManeuver.Search;
                // Contacts outside the arena cannot be acquired. Bring the ship back instead of braking there.
                return own.Available ? Vector3.zero : -own.Position.normalized * (hull.NominalSpeed * 0.78f);
            }

            var separation = target.Position - own.Position;
            float distance = separation.magnitude;
            if (own.Class == ShipContactClass.Large)
            {
                combatManeuver = CombatManeuver.Position;
                float optimal = main.Range * 0.9f;
                float error = distance - optimal;
                float gain = Mathf.Abs(error) <= optimal * PositionTolerance ? 0.5f : 0.7f;
                var desired = target.Velocity + separation.normalized * (error * gain);
                return Vector3.ClampMagnitude(desired, hull.NominalSpeed * 0.85f);
            }

            float approachDistance = Mathf.Clamp(main.Range * 1.5f, 500f, MaximumPassEntryDistance);
            float passExit = Mathf.Clamp(main.Range * 0.40f, own.HalfLength + target.HalfLength + 35f, 250f);
            switch (combatManeuver)
            {
                case CombatManeuver.Search:
                    combatManeuver = CombatManeuver.Approach;
                    break;
                case CombatManeuver.BreakAway:
                    if (distance >= ReattackDistance)
                        combatManeuver = CombatManeuver.Reattack;
                    else
                        return EscapeVelocity(own, target, hull);
                    break;
                case CombatManeuver.AttackPass:
                    float closing = Vector3.Dot(own.Velocity - target.Velocity, separation.normalized);
                    // Start turning before the nominal flyby distance when the closing speed is high.
                    float turningLead = Mathf.Clamp(closing * 0.70f, 0f, main.Range * 0.40f);
                    if (distance <= passExit + turningLead || step - passStarted >= PassTimeoutTicks)
                    {
                        combatManeuver = CombatManeuver.BreakAway;
                        var forward = pose.Orientation * Vector3.forward;
                        escapeDirection = (forward + 0.85f * CombatNavigation.Perpendicular(forward)).normalized;
                        escapePoint = target.Position + escapeDirection * EscapeWaypointDistance;
                        return EscapeVelocity(own, target, hull);
                    }
                    break;
            }

            if ((combatManeuver == CombatManeuver.Approach || combatManeuver == CombatManeuver.Reattack) &&
                distance <= approachDistance)
            {
                combatManeuver = CombatManeuver.AttackPass;
                passStarted = step;
            }

            // The committed pass has a lower speed to leave time for the fixed gun and the break turn.
            float speed = hull.NominalSpeed * (combatManeuver == CombatManeuver.AttackPass ? 0.52f : 0.78f);
            float travelTime = Mathf.Min(2f, distance / Mathf.Max(1f, speed));
            var direction = (separation + (target.Velocity - own.Velocity) * travelTime).normalized;
            if (main.TryAim(pose, hull, target, out var aim))
                direction = aim;
            return direction * speed;
        }

        private Vector3 EscapeVelocity(CombatContact own, CombatContact target, HullMotion hull)
        {
            if ((escapePoint - own.Position).sqrMagnitude < 120f * 120f)
                escapePoint = target.Position + escapeDirection * EscapeWaypointDistance;
            return (escapePoint - own.Position).normalized * (hull.NominalSpeed * 0.78f);
        }

        private MovementCommand PilotFighter(ShipKinematics pose, HullMotion hull, Vector3 forward, Vector3 facing)
        {
            float speed = desiredVelocity.magnitude;
            float alignment = Vector3.Dot(forward, desiredVelocity.normalized);
            float requestedSpeed = speed * Mathf.InverseLerp(-0.15f, 0.9f, alignment);
            float axialSpeed = Vector3.Dot(pose.LinearVelocity, forward);
            float acceleration = hull.DragRate * axialSpeed + (requestedSpeed - axialSpeed) * 1.6f;
            float throttle = acceleration * hull.MassKilograms /
                (acceleration < 0f ? hull.ReverseThrust : hull.ForwardThrust);
            bool brake = speed < 1f || (alignment < 0.2f && pose.LinearVelocity.sqrMagnitude > 90f * 90f);
            return new MovementCommand(Vector3.forward * throttle, Turn(pose, forward, facing), brake);
        }

        private MovementCommand PilotLargeShip(ShipKinematics pose, HullMotion hull, Vector3 forward, Vector3 facing)
        {
            var acceleration = hull.DragRate * pose.LinearVelocity + (desiredVelocity - pose.LinearVelocity) * 1.4f;
            var force = Quaternion.Inverse(pose.Orientation) * (acceleration * hull.MassKilograms);
            var axes = new Vector3(force.x / hull.LateralThrust, force.y / hull.VerticalThrust,
                force.z / (force.z < 0f ? hull.ReverseThrust : hull.ForwardThrust));
            return new MovementCommand(axes, Turn(pose, forward, facing));
        }

        private static Vector3 Turn(ShipKinematics pose, Vector3 forward, Vector3 facing)
        {
            if (facing == Vector3.zero)
                return Vector3.zero;

            var local = Quaternion.Inverse(pose.Orientation) * facing;
            var axis = new Vector3(-local.y, local.x, 0f);
            float angle = Mathf.Atan2(axis.magnitude, Vector3.Dot(forward, facing));
            if (angle < 0.001f)
                return Vector3.zero;
            return (axis.sqrMagnitude > 0.000001f ? axis.normalized : Vector3.up) * Mathf.Min(1f, angle * 2.5f);
        }
    }
}
