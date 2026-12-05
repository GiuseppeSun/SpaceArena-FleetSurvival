using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal readonly struct P3FormationIntent
    {
        internal readonly Vector3 Offset, OffsetVelocity, Course;
        internal readonly bool HoldLine;

        internal P3FormationIntent(Vector3 offset, Vector3 velocity, Vector3 course, bool holdLine)
        {
            Offset = offset;
            OffsetVelocity = velocity;
            Course = course;
            HoldLine = holdLine;
        }
    }

    internal sealed class P3GroupSnapshot
    {
        internal P3GroupId Id { get; set; }
        internal ShipSide Side { get; set; }
        internal string Name { get; set; }
        internal Color Color { get; set; }
        internal InstanceId Flagship { get; set; }
        internal InstanceId Leader { get; set; }
        internal long MembershipVersion { get; set; }
        internal long CommandVersion { get; set; }
        internal Vector3 Axis { get; set; }
        internal Vector3 Course { get; set; }
        internal Vector3 Anchor { get; set; }
        internal float SpeedLimit { get; set; }
        internal float DirectionalLimit { get; set; }
        internal bool Retreat { get; set; }
        internal bool Constrained { get; set; }
        internal P3OrderSource Source { get; set; }
        internal P3Order Active { get; set; }
        internal P3Order[] Orders { get; set; }
        internal P3SlotSnapshot[] Slots { get; set; }
        internal P3GroupDemand[] Demand { get; set; }
    }

    internal readonly struct P3SlotSnapshot
    {
        internal readonly long Id;
        internal readonly int Lane, PositionInLine;
        internal readonly InstanceId Carrier;
        internal readonly DefinitionId Preset;
        internal readonly FleetHullClass Class;
        internal readonly P3FormationStatus Status;
        internal readonly Vector3 Half, LocalCenter, Position, Offset;
        internal readonly Quaternion Orientation;
        internal readonly bool HasPosition;
        internal readonly float? DirectedGap, GeometricGap;
        internal bool Reserved => !Carrier.IsValid;

        internal P3SlotSnapshot(long id, int lane, int positionInLine, InstanceId carrier, DefinitionId preset,
            FleetHullClass hullClass, P3FormationStatus status, Vector3 half, Vector3 localCenter, Vector3 position,
            Vector3 offset, Quaternion orientation, bool hasPosition, float? directedGap, float? geometricGap)
        {
            Id = id;
            Lane = lane;
            PositionInLine = positionInLine;
            Carrier = carrier;
            Preset = preset;
            Class = hullClass;
            Status = status;
            Half = half;
            LocalCenter = localCenter;
            Position = position;
            Offset = offset;
            Orientation = orientation;
            HasPosition = hasPosition;
            DirectedGap = directedGap;
            GeometricGap = geometricGap;
        }
    }

    internal readonly struct P3GroupDemand
    {
        internal readonly DefinitionId Preset;
        internal readonly int Desired, Alive, Reserved;
        internal int Deficit => Math.Max(0, Desired - Alive);

        internal P3GroupDemand(DefinitionId preset, int desired, int alive, int reserved)
        {
            Preset = preset;
            Desired = desired;
            Alive = alive;
            Reserved = reserved;
        }
    }

    internal readonly struct P3FleetQueueSnapshot
    {
        internal readonly P3Order[] Orders;
        internal readonly (P3GroupId Group, InstanceId Ship)[] Started, Completed;
        internal P3FleetQueueSnapshot(P3Order[] orders, (P3GroupId, InstanceId)[] started,
            (P3GroupId, InstanceId)[] completed)
        {
            Orders = orders;
            Started = started;
            Completed = completed;
        }
    }

    internal sealed partial class P3FleetGroups
    {
        internal const float HullGap = 250f;
        internal const float SlotTolerance = 20f;
        internal const float SharedAccelerationFraction = 0.9f;
        private const float CourseSpeed = 5f;
        private const float CourseDegreesPerSecond = 40f;
        private const float UpdateSeconds = (float)(UpdateTicks * MovementSimulation.StepSeconds);

        internal bool HasTasks => groups.Count != 0 || player.Orders.Count != 0 || enemy.Orders.Count != 0;

        internal void Prepare(int tick, List<P3AiContact> contacts)
        {
            metrics.LastTicks = 0;
            if (!HasTasks || !dirty && tick < nextOrganization)
                return;
            long start = Clock.GetTimestamp();
            dirty = false;
            if (tick >= nextOrganization)
                nextOrganization = tick + UpdateTicks;
            foreach (var group in groups.Values)
            {
                if (group.CommandDirty)
                    RefreshCommand(group);
                UpdateGroupQueue(group);
                UpdateFormation(tick, group);
            }
            UpdateFleetQueue(ShipSide.Player, player, contacts);
            UpdateFleetQueue(ShipSide.Enemy, enemy, contacts);
            metrics.LastTicks = Clock.GetTimestamp() - start;
        }

        private void UpdateDuty(Group group, Slot slot)
        {
            if (!slot.Carrier.IsValid)
                return;
            var status = ai.GetFleetDuty(slot.Carrier);
            if (slot.Carrier == group.Leader)
                status = P3FormationStatus.InLine;
            else if (status == P3FormationStatus.InLine)
            {
                status = !group.Leader.IsValid || !slot.HasPosition ? P3FormationStatus.Waiting :
                    slot.Constrained ? P3FormationStatus.Constrained :
                    combat.TryGetLivingP3Target(slot.Carrier, out var ship) &&
                        (ship.Kinematics.Position - slot.Position).sqrMagnitude <= SlotTolerance * SlotTolerance
                        ? P3FormationStatus.InLine : P3FormationStatus.Returning;
            }
            if (status == slot.Status)
                return;
            slot.Status = status;
            var kind = status switch
            {
                P3FormationStatus.InLine => P3FleetEventKind.MemberRejoined,
                P3FormationStatus.Returning => P3FleetEventKind.MemberReturning,
                _ => P3FleetEventKind.MemberDetached
            };
            Record(group, kind, slot.Carrier, slot.Id, status: status);
        }

        private void UpdateFormation(int tick, Group group)
        {
            if (!combat.TryGetAiContact(group.Leader, out var anchor))
            {
                group.SpeedLimit = group.DirectionalLimit = 0f;
                group.Constrained = false;
                foreach (var slot in group.Slots.Values)
                {
                    slot.HasPosition = false;
                    UpdateDuty(group, slot);
                }
                return;
            }

            var pose = anchor.Ship.Kinematics;
            var heading = pose.LinearVelocity.sqrMagnitude >= CourseSpeed * CourseSpeed ? pose.LinearVelocity.normalized : group.Course;
            if (heading == Vector3.zero)
                heading = pose.Orientation * Vector3.forward;
            group.Course = group.Course == Vector3.zero ? heading : Vector3.RotateTowards(group.Course, heading,
                CourseDegreesPerSecond * Mathf.Deg2Rad * UpdateSeconds, 0).normalized;
            var transverse = P3ManeuverFlight.Perpendicular(group.Course);
            if (group.Axis != Vector3.zero)
            {
                var previous = Vector3.ProjectOnPlane(group.Axis, group.Course);
                if (previous.sqrMagnitude > 1e-4f)
                    transverse = previous.normalized;
            }
            group.Axis = transverse;
            group.Anchor = pose.Position;
            group.Constrained = false;

            var center = members[group.Leader].Slot;
            group.SpeedLimit = anchor.Ship.Stats.Motion.Flight.ForwardSpeed;
            group.DirectionalLimit = P3ManeuverFlight.Speed(group.Course, pose.Orientation, anchor.Ship.Stats.Motion.Flight);
            foreach (var slot in group.Slots.Values)
            {
                if (!combat.TryGetAiContact(slot.Carrier, out var contact))
                    continue;
                slot.Half = contact.ColliderHalfSize;
                slot.Center = contact.LocalColliderCenter;
                slot.Orientation = contact.Ship.Kinematics.Orientation;
                if (slot != center && ai.GetFleetDuty(slot.Carrier) == P3FormationStatus.InLine)
                {
                    var flight = contact.Ship.Stats.Motion.Flight;
                    group.SpeedLimit = Mathf.Min(group.SpeedLimit, flight.ForwardSpeed);
                    group.DirectionalLimit = Mathf.Min(group.DirectionalLimit,
                        P3ManeuverFlight.Speed(group.Course, slot.Orientation, flight));
                }
            }
            PlaceSlot(center, Vector3.zero, pose.Position, group.FormationDirty, tick);
            center.Constrained = false;
            center.DirectedGap = null;
            UpdateDuty(group, center);
            // Traverse by effective lane. Only the original center and the acting leader exchange positions.
            LayoutSide(tick, group, center, +1);
            LayoutSide(tick, group, center, -1);
            metrics.FormationUpdates++;
            group.FormationDirty = false;
        }

        private void LayoutSide(int tick, Group group, Slot center, int sign)
        {
            var axis = group.Axis * sign;
            var previous = center;
            float distance = 0;
            // The stored lane index is compact except for explicitly removed or released reserves.
            for (int lane = sign; sign > 0 ? lane <= group.MaxLane : lane >= group.MinLane; lane += sign)
            {
                if (!group.Slots.TryGetValue(lane, out var slot))
                    continue;
                if (slot == center && !group.Slots.TryGetValue(0, out slot))
                    continue;
                distance += Support(previous, axis) + HullGap + Support(slot, -axis);
                PlaceSlot(slot, axis * distance, group.Anchor, group.FormationDirty, tick);
                slot.Constrained = distance > P3AiRun.ProtectRadius || slot.Position.magnitude + Radius(slot) > arena;
                group.Constrained |= slot.Constrained;
                UpdateDuty(group, slot);
                slot.DirectedGap = null;
                if (combat.TryGetLivingP3Target(slot.Carrier, out var ship) &&
                    combat.TryGetLivingP3Target(previous.Carrier, out var neighbor))
                    slot.DirectedGap = Vector3.Dot(ship.Kinematics.Position - neighbor.Kinematics.Position, axis) -
                        Support(previous, axis) - Support(slot, -axis);
                previous = slot;
            }
        }

        private static void PlaceSlot(Slot slot, Vector3 offset, Vector3 anchor, bool newLayout, int tick)
        {
            int elapsed = tick - slot.LastObservedTick;
            slot.OffsetVelocity = newLayout || !slot.HasPosition || elapsed <= 0 ? Vector3.zero :
                (offset - slot.Offset) / (float)(elapsed * MovementSimulation.StepSeconds);
            slot.Offset = offset;
            slot.Position = anchor + offset;
            slot.HasPosition = true;
            slot.LastObservedTick = tick;
        }

        private static float Radius(Slot slot) => (slot.Half + new Vector3(Mathf.Abs(slot.Center.x),
            Mathf.Abs(slot.Center.y), Mathf.Abs(slot.Center.z))).magnitude;

        private static float Support(Slot slot, Vector3 axis) =>
            P3NavigationHull.Support(slot.Orientation, slot.Half, slot.Center, axis);

        internal bool TryFormation(InstanceId carrier, in P3Order order, out P3FormationIntent intent)
        {
            intent = default;
            if (order.Source != P3OrderSource.Group || order.Id == 0 ||
                !members.TryGetValue(carrier, out var member))
                return false;
            var (group, slot) = member;
            if (group.Leader == carrier || slot.Escort != order || order.Target != group.Leader || !slot.HasPosition)
                return false;
            var offset = slot.Offset;
            bool constrained = slot.Status == P3FormationStatus.Constrained;
            if (constrained)
            {
                var point = group.Anchor + Vector3.ClampMagnitude(offset, P3AiRun.ProtectRadius);
                offset = Vector3.ClampMagnitude(point, Mathf.Max(0, arena - Radius(slot))) - group.Anchor;
            }
            var active = ActiveOrder(group);
            intent = new P3FormationIntent(offset, constrained ? Vector3.zero : slot.OffsetVelocity, group.Course,
                group.Retreat || constrained || active.Kind == P3OrderKind.MoveTo);
            return true;
        }

        private P3Order ActiveOrder(Group group)
        {
            var order = group.Orders.Active;
            if (order.Id != 0)
                return order;
            var candidate = Fleet(group.Side).Orders.Active;
            return candidate.Id != 0 && Receives(group.Leader, group, candidate) ? candidate : default;
        }

        internal P3MotionIntent LimitLeader(in P3NavigationHull body, in P3MotionIntent intent)
        {
            if (intent.Brake || intent.Velocity.sqrMagnitude < 1e-6f ||
                !members.TryGetValue(body.Id, out var member) || member.Group.Leader != body.Id)
                return intent;
            long start = Clock.GetTimestamp();
            var group = member.Group;
            float speed = intent.Velocity.magnitude;
            var direction = intent.Velocity / speed;
            float limit = group.SpeedLimit;
            float acceleration = float.PositiveInfinity;
            float current = body.Pose.LinearVelocity.magnitude;
            var change = P3ManeuverFlight.Unit(intent.Velocity - body.Pose.LinearVelocity, direction);
            foreach (var slot in group.Slots.Values)
                if (slot.Carrier.IsValid && ai.GetFleetDuty(slot.Carrier) == P3FormationStatus.InLine &&
                    combat.TryGetLivingP3Target(slot.Carrier, out var ship))
                {
                    limit = Mathf.Min(limit, P3ManeuverFlight.Speed(direction, ship.Kinematics.Orientation,
                        ship.Stats.Motion.Flight));
                    if (slot.Carrier != body.Id)
                        acceleration = Mathf.Min(acceleration, P3ManeuverFlight.Acceleration(change,
                            ship.Kinematics.Orientation, ship.Stats.Motion.Flight));
                }
            group.DirectionalLimit = limit;
            // Ramp the shared command with follower acceleration headroom. The speed ceiling still
            // depends on effective capabilities, including when a follower is already behind.
            if (speed > current && float.IsFinite(acceleration))
                limit = Mathf.Min(limit, current + acceleration * SharedAccelerationFraction * UpdateSeconds);
            metrics.LastTicks += Clock.GetTimestamp() - start;
            return limit < speed ? new P3MotionIntent(direction * limit, intent.Heading) : intent;
        }

        internal P3GroupSnapshot Capture(P3GroupId id)
        {
            if (!groups.TryGetValue(id.Value, out var group))
                return null;
            var active = ActiveOrder(group);
            var leaderSlot = members.TryGetValue(group.Leader, out var leader) ? leader.Slot : null;
            int Lane(Slot slot) => slot == leaderSlot ? 0 : slot.Lane == 0 && leaderSlot != null ? leaderSlot.Lane : slot.Lane;
            var slots = group.Slots.Values.OrderBy(Lane).ToArray();
            var snapshots = new P3SlotSnapshot[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                int lane = Lane(slot);
                int towardCenter = lane > 0 ? i - 1 : i + 1;
                float? gap = null;
                if (lane != 0 && towardCenter >= 0 && towardCenter < slots.Length &&
                    combat.TryGetAiContact(slot.Carrier, out var own) &&
                    combat.TryGetAiContact(slots[towardCenter].Carrier, out var other))
                    gap = P3FormationGeometry.Distance(new P3NavigationHull(own), new P3NavigationHull(other));
                snapshots[i] = new P3SlotSnapshot(slot.Id, slot.Lane, lane, slot.Carrier, slot.Preset,
                    slot.Class, slot.Status, slot.Half, slot.Center, slot.Position, slot.Offset, slot.Orientation,
                    slot.HasPosition && group.Leader.IsValid && !group.FormationDirty, slot.DirectedGap, gap);
            }
            return new P3GroupSnapshot
            {
                Id = group.Id, Side = group.Side, Name = group.Name, Color = group.Color, Flagship = group.Flagship,
                Leader = group.Leader, MembershipVersion = group.MembershipVersion, CommandVersion = group.CommandVersion,
                Axis = group.Axis, Course = group.Course, Anchor = group.Anchor, SpeedLimit = group.SpeedLimit,
                DirectionalLimit = group.DirectionalLimit, Retreat = group.Retreat, Constrained = group.Constrained,
                Source = active.Source, Active = active, Orders = group.Orders.Pending.ToArray(), Slots = snapshots,
                Demand = group.Desired.Keys.Concat(group.Alive.Keys).Concat(group.Slots.Values.Select(s => s.Preset))
                    .Distinct().OrderBy(preset => preset.Value, StringComparer.Ordinal).Select(preset => new P3GroupDemand(preset,
                        group.Desired.TryGetValue(preset, out int desired) ? desired : 0,
                        group.Alive.TryGetValue(preset, out int alive) ? alive : 0,
                        group.Slots.Values.Count(s => !s.Carrier.IsValid && s.Preset == preset))).ToArray()
            };
        }

        internal P3Order[] CaptureFleetQueue(ShipSide side) => Fleet(side)?.Orders.Pending.ToArray() ?? Array.Empty<P3Order>();

        internal (long GroupHigh, long SlotHigh, long OrderHigh, long AssignmentHigh, P3GroupSnapshot[] Groups,
            P3FleetQueueSnapshot Player, P3FleetQueueSnapshot Enemy, (InstanceId Carrier, DefinitionId Preset)[] Ready) CaptureRun() =>
            (groupHigh, slotHigh, orderHigh, assignmentHigh, groups.Values.Select(group => Capture(group.Id)).ToArray(),
                CaptureFleet(player), CaptureFleet(enemy),
                presets.OrderBy(pair => pair.Key.Value).Select(pair => (pair.Key, pair.Value)).ToArray());

        private static P3FleetQueueSnapshot CaptureFleet(FleetQueue fleet)
        {
            static (P3GroupId, InstanceId)[] Units(HashSet<Receiver> receivers) =>
                receivers.OrderBy(receiver => receiver.Group.Value).ThenBy(receiver => receiver.Carrier.Value)
                    .Select(receiver => (receiver.Group, receiver.Carrier)).ToArray();
            return new P3FleetQueueSnapshot(fleet.Orders.Pending.ToArray(), Units(fleet.Started), Units(fleet.Completed));
        }
    }
}
