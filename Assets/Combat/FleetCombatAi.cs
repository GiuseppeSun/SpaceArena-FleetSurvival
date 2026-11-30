using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum CombatManeuver { Search, Approach, AttackPass, BreakAway, Reattack, Position, MoveOrder, Retreat }

    internal sealed class FleetCombatAi
    {
        internal const int TacticalTicks = 5;
        internal const float ReattackDistance = 2500f;
        internal const float PositionTolerance = 0.10f;
        private const float MaximumPassEntryDistance = 1500f;
        private const float EscapeWaypointDistance = 2800f;
        private const int PassTimeoutTicks = 300;
        private FixedGun main;
        private readonly CombatTask defaultTask;
        internal CombatTask Task => Order is { Kind: FleetOrderKind.AttackTarget or FleetOrderKind.AttackEnemies }
            ? CombatTask.Engage : defaultTask;
        internal FleetOrder? Order { get; private set; }
        internal bool Protecting => retreating;
        internal const float RallyRadius = 5000f;
        private Vector3? rallyPoint;
        private ReadOnlyMemory<WeaponMountSpec> mounts;
        private readonly RetreatPolicy retreatPolicy;
        private readonly float arenaRadius;
        private readonly PrimaryTargetAssignments assignments;
        private readonly CombatNavigation navigation = new();
        private Vector3 desiredVelocity;
        private Vector3 escapeDirection, escapePoint;
        private int passStarted, nextTacticalStep, nextTargetStep, nextRetreatDirection;
        private CombatManeuver combatManeuver;
        private bool retreating;
        private Vector3 retreatDirection;
        private Quaternion combatOrientation;
        private Vector3? moveOrder;

        internal InstanceId Target { get; private set; }
        internal InstanceId PreferredTarget { get; set; }
        internal CombatManeuver Maneuver => retreating ? CombatManeuver.Retreat :
            moveOrder.HasValue ? CombatManeuver.MoveOrder : combatManeuver;
        internal float MainRange => main.Range;

        internal FleetCombatAi(CombatTask task, ReadOnlyMemory<WeaponMountSpec> mounts, RetreatPolicy retreatPolicy = default,
            float arenaRadius = (float)ContinuousContact.Arena, PrimaryTargetAssignments assignments = null)
        {
            defaultTask = task;
            this.retreatPolicy = retreatPolicy;
            this.arenaRadius = arenaRadius;
            this.assignments = assignments;
            Refit(mounts);
        }

        internal void Refit(ReadOnlyMemory<WeaponMountSpec> specs)
        {
            mounts = specs;
            main = default;
            foreach (ref readonly var spec in specs.Span)
                if (spec.Gun.Tier > main.Tier || (spec.Gun.Tier == main.Tier && spec.Gun.Range > main.Range))
                    main = spec.Gun;
            nextTacticalStep = nextTargetStep = 0;
        }

        internal void Resume()
        {
            nextTargetStep = nextTacticalStep = nextRetreatDirection = 0;
            combatManeuver = CombatManeuver.Search;
            desiredVelocity = Vector3.zero;
            navigation.Reset();
        }

        internal void ApplyOrder(FleetOrder? order)
        {
            Order = order;
            rallyPoint = null;
            ForgetTarget();
        }

        internal void OrderMove(Vector3? position)
        {
            moveOrder = position;
            Resume();
        }

        internal CombatContact RefreshTarget(int step, in CombatContact own, ReadOnlySpan<CombatContact> contacts,
            in CombatContact tracked, Vector3 defendedPoint, bool piloted = false, CombatContact direct = default)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.TargetSelection);
#endif
            if (step < nextTargetStep && own.Available && (!Target.IsValid || tracked.Available))
                return tracked;
            var ledger = piloted ? null : assignments;
            var target = own.Available && main.Tier > 0
                ? !retreating && Order is { Kind: FleetOrderKind.AttackTarget } && !piloted
                    ? direct.Available ? direct : default
                    : SelectTarget(own, tracked, contacts, defendedPoint, ledger)
                : default;
            if (target.Id != Target)
            {
                ledger?.Release(this, tracked);
                ForgetTarget();
            }
            ledger?.Assign(this, target);
            Target = target.Id;
            nextTargetStep = step + TacticalTicks;
            return target;
        }

        private CombatContact SelectTarget(in CombatContact own, in CombatContact tracked,
            ReadOnlySpan<CombatContact> contacts, Vector3 defendedPoint, PrimaryTargetAssignments ledger)
        {
            if (PreferredTarget.IsValid)
                foreach (ref readonly var contact in contacts)
                    if (contact.Id == PreferredTarget && contact.Available)
                        return contact;
            return ledger?.Choose(this, own, tracked, contacts, defendedPoint) ??
                CombatTargeting.Select(own, Target, contacts, Task, defendedPoint);
        }

        internal MovementCommand ReturnInside(in ShipSnapshot ship, ShipContactClass hullClass)
        {
            var pose = ship.Kinematics;
            var hull = ship.Stats.Motion;
            var inward = -pose.Position.normalized;
            desiredVelocity = inward * (hull.NominalSpeed * 0.78f);
            var forward = pose.Orientation * Vector3.forward;
            return hullClass == ShipContactClass.Large
                ? PilotLargeShip(pose, hull, Turn(pose, forward, inward))
                : PilotFighter(pose, hull, forward, inward);
        }

        internal void ForgetTarget()
        {
            Target = default;
            combatManeuver = CombatManeuver.Search;
            nextTargetStep = nextTacticalStep = 0;
            navigation.Reset();
        }

        internal MovementCommand Update(int step, in ShipSnapshot ship, in CombatContact own,
            ReadOnlySpan<CombatContact> contacts, in CombatContact tracked, Bounds obstacle,
            ReadOnlySpan<CombatContact> opponents = default, bool coverWhenUnarmed = false, CombatContact direct = default)
        {
            var pose = ship.Kinematics;
            var hull = ship.Stats.Motion;
            bool shouldRetreat = retreatPolicy.ShouldRetreat(ship, retreating);
            if (retreating != shouldRetreat)
            {
                retreating = shouldRetreat;
                combatManeuver = CombatManeuver.Search;
                nextTargetStep = nextTacticalStep = nextRetreatDirection = 0;
                rallyPoint = null;
                retreatDirection = Vector3.zero;
                navigation.Reset();
            }

            var target = RefreshTarget(step, own, assignments == null ? contacts : opponents, tracked,
                obstacle.center, direct: direct).ForAim(own.Position, obstacle);
            bool cover = coverWhenUnarmed && main.Tier == 0 && own.Available && !moveOrder.HasValue;
            bool rally = Order is { Kind: FleetOrderKind.RetreatToBase } ||
                (Order is { Kind: FleetOrderKind.AttackEnemies } && !target.Available && !cover);
            if (!rally)
                rallyPoint = null;
            bool cruise = UsesCombatCruise(own, target);
            var forward = pose.Orientation * Vector3.forward;
            if (step >= nextTacticalStep)
            {
                var velocity = retreating ? RetreatVelocity(step, own, contacts, forward, hull.NominalSpeed)
                    : rally ? RallyVelocity(own, obstacle, hull.NominalSpeed)
                    : cover
                        ? CoverVelocity(own, opponents, obstacle, hull.NominalSpeed)
                        : Decide(step, own, target, pose, hull, cruise);
                desiredVelocity = navigation.Route(step, own, velocity, obstacle, contacts);
                if (own.Class == ShipContactClass.Large && target.Available && !retreating)
                    combatOrientation = SelectOrientation(own, pose, hull, target);
                nextTacticalStep = step + TacticalTicks;
            }

            var facing = desiredVelocity.normalized;
            if (own.Class == ShipContactClass.Large)
            {
                var turn = target.Available && !retreating && own.Available
                    ? TurnToOrientation(pose.Orientation, combatOrientation)
                    : Turn(pose, forward, facing);
                return PilotLargeShip(pose, hull, turn);
            }

            if (!retreating && !rally && target.Available && main.Tier > 0 && main.TryAim(pose, hull, target, out var aim) &&
                (!cruise || !navigation.RequiresCaution) && Vector3.Dot(facing, aim) >= 0.985f)
                facing = aim;
            if (UsesCombatCruise(own, target) && !navigation.RequiresCaution)
                return new MovementCommand(Vector3.forward, Turn(pose, forward, facing));
            return PilotFighter(pose, hull, forward, facing);
        }

        private bool UsesCombatCruise(in CombatContact own, in CombatContact target) =>
            Task == CombatTask.Engage && own.Class == ShipContactClass.Small &&
            own.Available && target.Available && !retreating && !moveOrder.HasValue;

        private Vector3 RallyVelocity(in CombatContact own, Bounds obstacle, float speed)
        {
            if (!rallyPoint.HasValue)
            {
                var offset = own.Position - obstacle.center;
                float minimum = obstacle.extents.magnitude + own.HalfLength + 350f;
                float safeRadius = Mathf.Clamp(RallyRadius - own.Velocity.magnitude * 2f, 3000f, 4650f);
                var direction = offset.normalized;
                if (direction == Vector3.zero)
                {
                    float angle = (own.Id.Value % 360) * Mathf.Deg2Rad;
                    direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                }
                if (offset.magnitude > safeRadius)
                {
                    float lane = (own.Id.Value % 17 - 8) * 31f;
                    direction = (direction + CombatNavigation.Perpendicular(direction) * (lane / safeRadius)).normalized;
                    safeRadius -= (own.Id.Value % 5) * 29f;
                }
                rallyPoint = obstacle.center + direction * Mathf.Clamp(offset.magnitude, minimum, safeRadius);
            }
            return Vector3.ClampMagnitude((rallyPoint.Value - own.Position) * 0.65f, speed * 0.65f);
        }

        private Vector3 RetreatVelocity(int step, in CombatContact own, ReadOnlySpan<CombatContact> contacts,
            Vector3 forward, float speed)
        {
            if (step >= nextRetreatDirection)
            {
                retreatDirection = RetreatPolicy.Direction(own, contacts,
                    retreatDirection == Vector3.zero ? forward : retreatDirection);
                nextRetreatDirection = step + RetreatPolicy.DirectionTicks;
            }

            float margin = arenaRadius - RetreatPolicy.BoundaryMargin;
            if (!own.Available || (own.Position.sqrMagnitude >= margin * margin &&
                Vector3.Dot(own.Position, retreatDirection) > 0f))
                return -own.Position.normalized * speed;
            return retreatDirection * speed;
        }

        private Vector3 CoverVelocity(in CombatContact own, ReadOnlySpan<CombatContact> opponents,
            Bounds obstacle, float speed)
        {
            var away = RetreatPolicy.Direction(own, opponents, Vector3.zero);
            float limit = arenaRadius - RetreatPolicy.BoundaryMargin;
            if (away != Vector3.zero && (own.Position.sqrMagnitude < limit * limit || Vector3.Dot(own.Position, away) <= 0f))
                return away * (speed * 0.78f);

            // Fall back to the allied dreadnought on the current side of its collision volume.
            const float standOff = 350f;
            var offset = own.Position - obstacle.center;
            float coverRadius = obstacle.extents.magnitude + own.HalfLength + standOff;
            var cover = obstacle.center + offset.normalized * coverRadius;
            return Vector3.ClampMagnitude((cover - own.Position) * 0.5f, speed * 0.65f);
        }

        private Quaternion SelectOrientation(in CombatContact own, in ShipKinematics pose, HullMotion hull, in CombatContact target)
        {
            var offset = target.Position - own.Position;
            var bearing = offset.normalized;
            var current = pose.Orientation;
            if (bearing == Vector3.zero)
                return current;
            if (offset.sqrMagnitude > main.Range * main.Range)
                return Quaternion.FromToRotation(current * Vector3.forward, bearing) * current;

            var aim = bearing;
            if (main.TryAim(pose, hull, target, out var lead))
                aim = lead;
            var best = current;
            int bestCount = BearingCount(current, aim);
            float bestTurn = 1f;
            var specs = mounts.Span;
            for (int i = -1; i < specs.Length; i++)
            {
                if (i >= 0 && (specs[i].Gun.Tier != main.Tier || specs[i].Traverse != WeaponTraverse.Gimbal))
                    continue;
                var axis = i < 0 ? Vector3.forward : specs[i].Frame * Vector3.forward;
                var candidate = Quaternion.FromToRotation(current * axis, aim) * current;
                int count = BearingCount(candidate, aim);
                float turn = Mathf.Abs(Quaternion.Dot(candidate, current));
                if (count > bestCount || (count == bestCount && turn > bestTurn))
                {
                    best = candidate;
                    bestCount = count;
                    bestTurn = turn;
                }
            }
            return best;
        }

        private int BearingCount(Quaternion orientation, Vector3 aim)
        {
            var local = Quaternion.Inverse(orientation) * aim;
            int count = 0;
            foreach (ref readonly var mount in mounts.Span)
                if (mount.Gun.Tier == main.Tier && mount.Contains(Quaternion.Inverse(mount.Frame) * local))
                    count++;
            return count;
        }

        private static Vector3 TurnToOrientation(Quaternion current, Quaternion target)
        {
            var delta = Quaternion.Inverse(current) * target;
            delta.ToAngleAxis(out float angle, out var axis);
            angle = Mathf.DeltaAngle(0f, angle) * Mathf.Deg2Rad;
            return Mathf.Abs(angle) < 0.001f ? Vector3.zero : axis * Mathf.Clamp(angle * 2.5f, -1f, 1f);
        }

        private Vector3 Decide(int step, CombatContact own, CombatContact target, ShipKinematics pose,
            HullMotion hull, bool cruise)
        {
            // Contacts outside the arena cannot be acquired. Return before following a combat or move order.
            if (!own.Available)
            {
                combatManeuver = CombatManeuver.Search;
                return -own.Position.normalized * (hull.NominalSpeed * 0.78f);
            }
            if (moveOrder is Vector3 point)
            {
                var error = point - own.Position;
                if (error.sqrMagnitude > 25f * 25f)
                    return Vector3.ClampMagnitude(error * 0.7f, hull.NominalSpeed * 0.65f);
                moveOrder = null;
            }
            if (!target.Available)
            {
                combatManeuver = CombatManeuver.Search;
                return Vector3.zero;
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
                        return EscapeVelocity(own, target, hull, cruise);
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
                        return EscapeVelocity(own, target, hull, cruise);
                    }
                    break;
            }

            if ((combatManeuver == CombatManeuver.Approach || combatManeuver == CombatManeuver.Reattack) &&
                distance <= approachDistance)
            {
                combatManeuver = CombatManeuver.AttackPass;
                passStarted = step;
            }

            float speed = hull.NominalSpeed * (cruise ? 1f :
                combatManeuver == CombatManeuver.AttackPass ? 0.52f : 0.78f);
            float travelTime = Mathf.Min(2f, distance / Mathf.Max(1f, speed));
            var direction = (separation + (target.Velocity - own.Velocity) * travelTime).normalized;
            if (main.TryAim(pose, hull, target, out var aim))
                direction = aim;
            return direction * speed;
        }

        private Vector3 EscapeVelocity(CombatContact own, CombatContact target, HullMotion hull, bool cruise)
        {
            if ((escapePoint - own.Position).sqrMagnitude < 120f * 120f)
                escapePoint = target.Position + escapeDirection * EscapeWaypointDistance;
            return (escapePoint - own.Position).normalized * (hull.NominalSpeed * (cruise ? 1f : 0.78f));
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

        private MovementCommand PilotLargeShip(ShipKinematics pose, HullMotion hull, Vector3 turn)
        {
            var acceleration = hull.DragRate * pose.LinearVelocity + (desiredVelocity - pose.LinearVelocity) * 1.4f;
            var force = Quaternion.Inverse(pose.Orientation) * (acceleration * hull.MassKilograms);
            var axes = new Vector3(force.x / hull.LateralThrust, force.y / hull.VerticalThrust,
                force.z / (force.z < 0f ? hull.ReverseThrust : hull.ForwardThrust));
            return new MovementCommand(axes, turn);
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
