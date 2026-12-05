using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal readonly struct P3GroupId : IEquatable<P3GroupId>
    {
        internal readonly long Value;
        internal P3GroupId(long value) => Value = value;
        internal bool IsValid => Value > 0;
        public bool Equals(P3GroupId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is P3GroupId other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public static bool operator ==(P3GroupId a, P3GroupId b) => a.Equals(b);
        public static bool operator !=(P3GroupId a, P3GroupId b) => !a.Equals(b);
    }

    internal enum P3FormationStatus { InLine, Returning, Individual, Manual, Retreat, Waiting, Constrained }
    internal enum P3FleetEventKind
    {
        GroupCreated, GroupDisbanded, MemberJoined, MemberLeft, MemberTransferred, FlagshipAssigned, FlagshipLost,
        ActingLeaderAssigned, PermanentLeaderRestored, OrderActivated, OrderCompleted, OrderSkipped,
        FormationChanged, SlotReserved, SlotFilled, MemberDetached, MemberReturning, MemberRejoined,
        RetreatStarted, RetreatEnded, ReplenishmentAssigned
    }

    internal readonly struct P3FleetEvent
    {
        internal readonly int Tick;
        internal readonly P3FleetEventKind Kind;
        internal readonly P3GroupId Group, PreviousGroup;
        internal readonly ShipSide Side;
        internal readonly InstanceId Carrier, PreviousLeader, Leader;
        internal readonly long Slot, MembershipVersion, CommandVersion;
        internal readonly P3Order Order;
        internal readonly P3OrderReason Reason;
        internal readonly P3FormationStatus FormationStatus;

        internal P3FleetEvent(int tick, P3FleetEventKind kind, P3GroupId group, ShipSide side, InstanceId carrier,
            InstanceId previousLeader, InstanceId leader, long slot, long membershipVersion, long commandVersion,
            P3Order order, P3OrderReason reason, P3FormationStatus status, P3GroupId previousGroup)
        {
            Tick = tick;
            Kind = kind;
            Group = group;
            PreviousGroup = previousGroup;
            Side = side;
            Carrier = carrier;
            PreviousLeader = previousLeader;
            Leader = leader;
            Slot = slot;
            MembershipVersion = membershipVersion;
            CommandVersion = commandVersion;
            Order = order;
            Reason = reason;
            FormationStatus = status;
        }
    }

    internal struct P3FleetMetrics
    {
        internal long MembershipOperations, CommandChanges, FormationUpdates, ProviderQueries;
        internal long LastTicks;
    }

    internal sealed partial class P3FleetGroups : IDisposable
    {
        private sealed class Slot
        {
            internal readonly long Id;
            internal readonly int Lane;
            internal DefinitionId Preset;
            internal InstanceId Carrier;
            internal FleetHullClass Class;
            internal Vector3 Half, Center, Offset, OffsetVelocity;
            internal Quaternion Orientation;
            internal P3FormationStatus Status;
            internal Vector3 Position;
            internal bool HasPosition, Constrained;
            internal float? DirectedGap;
            internal P3Order Escort;
            internal int LastObservedTick = -1;

            internal Slot(long id, int lane)
            {
                Id = id;
                Lane = lane;
            }
        }

        private sealed class Group
        {
            internal readonly P3GroupId Id;
            internal readonly ShipSide Side;
            internal string Name;
            internal Color Color;
            internal InstanceId Flagship, Leader;
            internal long MembershipVersion, CommandVersion;
            internal int MinLane, MaxLane;
            internal readonly SortedDictionary<int, Slot> Slots = new();
            internal readonly Dictionary<DefinitionId, int> Alive = new(), Desired = new();
            internal readonly P3OrderQueue Orders = new();
            internal Vector3 Course, Axis, Anchor;
            internal float SpeedLimit, DirectionalLimit;
            internal bool Retreat, Constrained, FormationDirty = true, CommandDirty = true;

            internal Group(P3GroupId id, ShipSide side, string name, Color color)
            {
                Id = id;
                Side = side;
                Name = name;
                Color = color;
            }
        }

        private const int UpdateTicks = P3AiRun.OrderCheckTicks;
        private readonly CombatRun combat;
        private readonly P3AiRun ai;
        private readonly float arena;
        private readonly SortedDictionary<long, Group> groups = new();
        private readonly Dictionary<InstanceId, (Group Group, Slot Slot)> members = new();
        private readonly Dictionary<InstanceId, DefinitionId> presets = new();
        private readonly HashSet<InstanceId> arrivals = new();
        private readonly List<P3FleetEvent> events = new();
        private long groupHigh, slotHigh, orderHigh, assignmentHigh;
        private int nextOrganization;
        private bool publishing, dirty;
        private P3FleetMetrics metrics;

        internal P3FleetMetrics Metrics => metrics;
        internal event Action<P3FleetEvent> Changed;
        internal int Count => groups.Count;
        internal int MemberCount => members.Count;

        internal P3FleetGroups(CombatRun combat, P3AiRun ai, float arena)
        {
            this.combat = combat;
            this.ai = ai;
            this.arena = arena;
            groupProvider = new Provider(this, P3OrderSource.Group);
            fleetProvider = new Provider(this, P3OrderSource.Fleet);
            combat.Destroyed += RemoveDestroyed;
            combat.StepCompleted += Publish;
            combat.RunReset += Reset;
        }

        internal P3GroupId Create(ShipSide side, string name, Color color)
        {
            if (side is not (ShipSide.Player or ShipSide.Enemy) || !ValidMetadata(name, color))
                return default;
            var group = new Group(new P3GroupId(checked(++groupHigh)), side, name.Trim(), color);
            groups.Add(group.Id.Value, group);
            Record(group, P3FleetEventKind.GroupCreated);
            PublishIfPaused();
            return group.Id;
        }

        internal bool SetMetadata(P3GroupId id, string name, Color color)
        {
            if (!groups.TryGetValue(id.Value, out var group) || !ValidMetadata(name, color))
                return false;
            group.Name = name.Trim();
            group.Color = color;
            return true;
        }

        private static bool ValidMetadata(string name, Color color) => !string.IsNullOrWhiteSpace(name) &&
            float.IsFinite(color.r) && float.IsFinite(color.g) && float.IsFinite(color.b) && float.IsFinite(color.a);

        internal P3GroupId GroupOf(InstanceId carrier) =>
            members.TryGetValue(carrier, out var membership) ? membership.Group.Id : default;

        internal P3GroupId[] GroupIds() => groups.Values.Select(group => group.Id).ToArray();

        internal bool Add(P3GroupId id, InstanceId carrier) =>
            !members.ContainsKey(carrier) && ChangeMembership(id, carrier);

        internal bool Transfer(P3GroupId id, InstanceId carrier) =>
            members.ContainsKey(carrier) && ChangeMembership(id, carrier);

        private bool ChangeMembership(P3GroupId id, InstanceId carrier)
        {
            if (!groups.TryGetValue(id.Value, out var group) ||
                !TryParticipant(carrier, group.Side, out var contact))
                return false;
            members.TryGetValue(carrier, out var old);
            if (old.Group == group || !AllowsMembership(group, carrier))
                return false;
            var preset = presets.TryGetValue(carrier, out var exact) ? exact : contact.Ship.HullId;
            var slot = PrepareSlot(group, preset, out bool filling);
            if (old.Group != null)
                RemoveMember(old.Group, old.Slot, reserve: false);
            Join(group, slot, contact, preset, filling);
            if (old.Group != null)
                Record(group, P3FleetEventKind.MemberTransferred, carrier, slot.Id, previousGroup: old.Group.Id);
            PublishIfPaused();
            return true;
        }

        internal bool Remove(P3GroupId id, InstanceId carrier)
        {
            if (!members.TryGetValue(carrier, out var member) || member.Group.Id != id)
                return false;
            RemoveMember(member.Group, member.Slot, reserve: false);
            PublishIfPaused();
            return true;
        }

        internal bool Disband(P3GroupId id)
        {
            if (!groups.Remove(id.Value, out var group))
                return false;
            foreach (var slot in group.Slots.Values)
                if (slot.Carrier.IsValid)
                {
                    members.Remove(slot.Carrier);
                    InvalidateSource(slot.Carrier);
                    group.MembershipVersion++;
                    metrics.MembershipOperations++;
                    Record(group, P3FleetEventKind.MemberLeft, slot.Carrier, slot.Id);
                }
            dirty = true;
            Record(group, P3FleetEventKind.GroupDisbanded);
            PublishIfPaused();
            return true;
        }

        internal bool AssignFlagship(P3GroupId id, InstanceId carrier)
        {
            if (!members.TryGetValue(carrier, out var member) || member.Group.Id != id ||
                !TryParticipant(carrier, member.Group.Side, out _))
                return false;
            SetFlagship(member.Group, carrier);
            RefreshCommand(member.Group);
            PublishIfPaused();
            return true;
        }

        private bool TryParticipant(InstanceId carrier, ShipSide side, out P3AiContact contact) =>
            combat.TryGetAiContact(carrier, out contact) && contact.Category != P3ModuleCarrier.Base &&
            contact.Ship.Side == side && ai.HasFleetPilot(carrier);

        private Slot PrepareSlot(Group group, DefinitionId preset, out bool filling)
        {
            foreach (var slot in group.Slots.Values)
                if (!slot.Carrier.IsValid && slot.Preset == preset)
                {
                    filling = true;
                    return slot;
                }
            filling = false;
            int lane = 0;
            for (int i = 1; group.Slots.ContainsKey(lane); i++)
                lane = (i & 1) == 1 ? -(i / 2 + 1) : i / 2;
            return new Slot(checked(++slotHigh), lane);
        }

        private void Join(Group group, Slot slot, in P3AiContact contact, DefinitionId preset, bool filling)
        {
            var id = contact.Ship.Id;
            slot.Carrier = id;
            slot.Preset = preset;
            slot.Class = (FleetHullClass)contact.Category;
            slot.Half = contact.ColliderHalfSize;
            slot.Center = contact.LocalColliderCenter;
            slot.Orientation = contact.Ship.Kinematics.Orientation;
            slot.Status = P3FormationStatus.Waiting;
            slot.Escort = default;
            if (!filling)
            {
                group.Slots.Add(slot.Lane, slot);
                group.MinLane = Math.Min(group.MinLane, slot.Lane);
                group.MaxLane = Math.Max(group.MaxLane, slot.Lane);
            }
            members.Add(id, (group, slot));
            UpdateAlive(group, preset, 1);
            MembershipChanged(group);
            Record(group, filling ? P3FleetEventKind.SlotFilled : P3FleetEventKind.FormationChanged, id, slot.Id);
            Record(group, P3FleetEventKind.MemberJoined, id, slot.Id);
            if (!group.Flagship.IsValid)
                SetFlagship(group, id);
            RefreshCommand(group);
            InvalidateSource(id);
        }

        private void RemoveDestroyed(CombatDamage fact)
        {
            var id = fact.After.Id;
            if (members.TryGetValue(id, out var member))
                RemoveMember(member.Group, member.Slot, reserve: true);
            arrivals.Remove(id);
            presets.Remove(id);
        }

        private void RemoveMember(Group group, Slot slot, bool reserve)
        {
            var id = slot.Carrier;
            members.Remove(id);
            InvalidateSource(id);
            slot.Carrier = default;
            slot.Escort = default;
            if (!reserve)
                ReleaseSlot(group, slot.Lane);
            UpdateAlive(group, slot.Preset, -1);
            MembershipChanged(group);
            Record(group, P3FleetEventKind.MemberLeft, id, slot.Id);
            Record(group, reserve ? P3FleetEventKind.SlotReserved : P3FleetEventKind.FormationChanged, id, slot.Id);
            if (id == group.Flagship)
            {
                Record(group, P3FleetEventKind.FlagshipLost, id);
                SetFlagship(group, BestLeader(group, temporary: false));
            }
            RefreshCommand(group);
        }

        private void MembershipChanged(Group group)
        {
            metrics.MembershipOperations++;
            group.MembershipVersion++;
            group.FormationDirty = true;
            dirty = true;
        }

        private static void ReleaseSlot(Group group, int lane)
        {
            group.Slots.Remove(lane);
            while (group.MinLane < 0 && !group.Slots.ContainsKey(group.MinLane))
                group.MinLane++;
            while (group.MaxLane > 0 && !group.Slots.ContainsKey(group.MaxLane))
                group.MaxLane--;
        }

        private static void UpdateAlive(Group group, DefinitionId preset, int delta)
        {
            group.Alive.TryGetValue(preset, out int before);
            if (before + delta == 0)
                group.Alive.Remove(preset);
            else
                group.Alive[preset] = before + delta;
        }

        private bool CanLead(InstanceId id, bool allowRetreat = true)
        {
            var status = ai.GetFleetDuty(id);
            return (status == P3FormationStatus.InLine || allowRetreat && status == P3FormationStatus.Retreat) &&
                combat.TryGetLivingP3Target(id, out _);
        }

        private InstanceId BestLeader(Group group, bool temporary)
        {
            Slot best = null;
            bool bestAvailable = false;
            foreach (var slot in group.Slots.Values)
            {
                if (!slot.Carrier.IsValid || !combat.TryGetLivingP3Target(slot.Carrier, out _) ||
                    temporary && !CanLead(slot.Carrier))
                    continue;
                bool available = !temporary || CanLead(slot.Carrier, allowRetreat: false);
                if (best == null || available && !bestAvailable || available == bestAvailable &&
                    (slot.Class > best.Class || slot.Class == best.Class && slot.Carrier.Value < best.Carrier.Value))
                {
                    best = slot;
                    bestAvailable = available;
                }
            }
            return best?.Carrier ?? default;
        }

        private void SetFlagship(Group group, InstanceId id)
        {
            if (group.Flagship == id)
                return;
            var previous = group.Flagship;
            group.Flagship = id;
            if (id.IsValid)
                Record(group, P3FleetEventKind.FlagshipAssigned, id, previousLeader: previous);
        }

        private void RefreshCommand(Group group)
        {
            group.CommandDirty = false;
            var leader = CanLead(group.Flagship) ? group.Flagship : BestLeader(group, temporary: true);
            if (group.Leader != leader)
            {
                var previous = group.Leader;
                group.Leader = leader;
                group.CommandVersion = checked(++assignmentHigh);
                group.FormationDirty = true;
                metrics.CommandChanges++;
                foreach (var slot in group.Slots.Values)
                    if (slot.Carrier.IsValid)
                    {
                        slot.Escort = default;
                        InvalidateSource(slot.Carrier);
                    }
                Record(group, leader.IsValid && previous.IsValid && leader == group.Flagship
                    ? P3FleetEventKind.PermanentLeaderRestored : P3FleetEventKind.ActingLeaderAssigned,
                    leader, previousLeader: previous);
                Record(group, P3FleetEventKind.FormationChanged, leader);
            }
            bool retreat = leader.IsValid && ai.GetFleetDuty(leader) == P3FormationStatus.Retreat;
            if (group.Retreat != retreat)
            {
                group.Retreat = retreat;
                Record(group, retreat ? P3FleetEventKind.RetreatStarted : P3FleetEventKind.RetreatEnded, leader);
            }
        }

        internal void DutyChanged(InstanceId carrier)
        {
            if (members.TryGetValue(carrier, out var member))
            {
                RefreshCommand(member.Group);
                UpdateDuty(member.Group, member.Slot);
            }
            dirty = true;
            PublishIfPaused();
        }

        internal void ScheduleDutyChange(InstanceId carrier)
        {
            if (members.TryGetValue(carrier, out var member))
                member.Group.CommandDirty = true;
            dirty = true;
        }

        internal bool SetDesired(P3GroupId id, DefinitionId preset, int count)
        {
            if (!groups.TryGetValue(id.Value, out var group) || !preset.IsValid || count < 0)
                return false;
            group.Desired.TryGetValue(preset, out int previous);
            if (count == 0)
                group.Desired.Remove(preset);
            else
                group.Desired[preset] = count;
            if (count < previous || count == 0)
            {
                int keep = Deficit(group, preset, count);
                var excess = group.Slots.Values.Where(s => !s.Carrier.IsValid && s.Preset == preset)
                    .OrderBy(s => Math.Abs(s.Lane)).ThenBy(s => s.Id).Skip(keep).ToArray();
                foreach (var slot in excess)
                    ReleaseSlot(group, slot.Lane);
                if (excess.Length != 0)
                {
                    group.FormationDirty = true;
                    Record(group, P3FleetEventKind.FormationChanged);
                }
            }
            PublishIfPaused();
            return true;
        }

        private static int Deficit(Group group, DefinitionId preset, int desired) =>
            Math.Max(0, desired - (group.Alive.TryGetValue(preset, out int count) ? count : 0));

        internal P3GroupId FindDemand(ShipSide side, DefinitionId preset)
        {
            var group = FindDemandGroup(side, preset, default);
            return group?.Id ?? default;
        }

        private Group FindDemandGroup(ShipSide side, DefinitionId preset, InstanceId carrier)
        {
            Group best = null;
            int bestDesired = 1, bestDeficit = 0;
            foreach (var group in groups.Values)
            {
                if (group.Side != side || !group.Desired.TryGetValue(preset, out int desired))
                    continue;
                int deficit = Deficit(group, preset, desired);
                if ((long)deficit * bestDesired <= (long)bestDeficit * desired ||
                    carrier.IsValid && !AllowsMembership(group, carrier))
                    continue;
                best = group;
                bestDesired = desired;
                bestDeficit = deficit;
            }
            return best;
        }

        internal bool AcceptReady(InstanceId carrier, ShipSide side, DefinitionId preset,
            out P3GroupId assigned, P3GroupId requested = default)
        {
            assigned = default;
            if (!preset.IsValid || arrivals.Contains(carrier) || members.ContainsKey(carrier) ||
                !TryParticipant(carrier, side, out var contact))
                return false;
            Group group;
            if (requested.IsValid)
            {
                if (!groups.TryGetValue(requested.Value, out group) || group.Side != side ||
                    !AllowsMembership(group, carrier))
                    return false;
            }
            else
                group = FindDemandGroup(side, preset, carrier);
            var slot = group == null ? null : PrepareSlot(group, preset, out _);
            arrivals.Add(carrier);
            presets[carrier] = preset;
            if (group != null)
            {
                Join(group, slot, contact, preset, group.Slots.ContainsKey(slot.Lane));
                assigned = group.Id;
                Record(group, P3FleetEventKind.ReplenishmentAssigned, carrier, slot.Id);
            }
            PublishIfPaused();
            return true;
        }

        private void Record(Group group, P3FleetEventKind kind, InstanceId carrier = default, long slot = 0,
            InstanceId previousLeader = default, P3Order order = default, P3OrderReason reason = default,
            P3FormationStatus status = default, P3GroupId previousGroup = default, ShipSide side = default)
        {
            if (Changed != null)
                events.Add(new P3FleetEvent(combat.Movement.StepNumber, kind, group?.Id ?? default,
                    group?.Side ?? side, carrier, previousLeader, group?.Leader ?? default, slot,
                    group?.MembershipVersion ?? 0, group?.CommandVersion ?? 0, order, reason, status, previousGroup));
        }

        private void PublishIfPaused()
        {
            if (combat.Movement.Paused)
                Publish();
        }

        private void Publish()
        {
            if (publishing || events.Count == 0)
                return;
            publishing = true;
            int count = events.Count;
            try
            {
                for (int i = 0; i < count; i++)
                    Changed?.Invoke(events[i]);
            }
            finally
            {
                events.RemoveRange(0, count);
                publishing = false;
            }
        }

        private void Reset()
        {
            groups.Clear();
            members.Clear();
            presets.Clear();
            arrivals.Clear();
            events.Clear();
            ResetOrders();
            groupHigh = slotHigh = orderHigh = assignmentHigh = 0;
            nextOrganization = 0;
            dirty = false;
            metrics = default;
        }

        public void Dispose()
        {
            combat.Destroyed -= RemoveDestroyed;
            combat.StepCompleted -= Publish;
            combat.RunReset -= Reset;
            Reset();
        }
    }
}
