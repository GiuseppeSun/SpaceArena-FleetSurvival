using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3FleetGroups
    {
        private readonly struct Receiver : IEquatable<Receiver>
        {
            internal readonly P3GroupId Group;
            internal readonly InstanceId Carrier;
            internal Receiver(P3GroupId group, InstanceId carrier)
            {
                Group = group;
                Carrier = group.IsValid ? default : carrier;
            }
            public bool Equals(Receiver other) => Group == other.Group && Carrier == other.Carrier;
            public override bool Equals(object obj) => obj is Receiver other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Group, Carrier);
        }

        private sealed class FleetQueue
        {
            internal readonly P3OrderQueue Orders = new();
            internal readonly HashSet<Receiver> Started = new(), Completed = new();
        }

        private sealed class Provider : IP3OrderResultProvider
        {
            private readonly P3FleetGroups owner;
            private readonly P3OrderSource source;

            internal Provider(P3FleetGroups owner, P3OrderSource source)
            {
                this.owner = owner;
                this.source = source;
            }

            public bool TryGetOrder(InstanceId carrier, out P3Order order)
            {
                long started = Clock.GetTimestamp();
                owner.metrics.ProviderQueries++;
                bool result = source == P3OrderSource.Group
                    ? owner.TryGroupOrder(carrier, out order) : owner.TryFleetOrder(carrier, out order);
                owner.metrics.LastTicks += Clock.GetTimestamp() - started;
                return result;
            }

            public void OrderEnded(InstanceId carrier, in P3Order order, P3OrderReason reason) =>
                owner.OrderEnded(carrier, order, reason);
        }

        private readonly FleetQueue player = new(), enemy = new();
        private readonly Provider groupProvider, fleetProvider;
        internal IP3OrderProvider GroupProvider => groupProvider;
        internal IP3OrderProvider FleetProvider => fleetProvider;

        internal bool IssueGroup(P3GroupId id, in P3OrderRequest request, P3OrderMode mode)
        {
            if (!groups.TryGetValue(id.Value, out var group) || !ValidMode(mode) ||
                ai.ValidateFleetOrder(group.Side, group.Leader, request) != P3OrderReason.None ||
                IsEscort(request) && Reaches(GroupOf(request.Target), group.Id, default, null, new HashSet<P3GroupId>()))
                return false;
            group.Orders.Push(NewOrder(P3OrderSource.Group, request), mode == P3OrderMode.Replace);
            Activate(group, group.Side, group.Orders);
            InvalidateSource(group.Leader);
            dirty = true;
            PublishIfPaused();
            return true;
        }

        internal bool CancelGroup(P3GroupId id)
        {
            if (!groups.TryGetValue(id.Value, out var group))
                return false;
            if (group.Orders.Count > 0)
            {
                group.Orders.Clear();
                Activate(group, group.Side, group.Orders);
                InvalidateSource(group.Leader);
                dirty = true;
            }
            PublishIfPaused();
            return true;
        }

        internal bool IssueFleet(ShipSide side, in P3OrderRequest request, P3OrderMode mode)
        {
            var fleet = Fleet(side);
            if (fleet == null || !ValidMode(mode) ||
                ai.ValidateFleetOrder(side, default, request) != P3OrderReason.None)
                return false;
            fleet.Orders.Push(NewOrder(P3OrderSource.Fleet, request), mode == P3OrderMode.Replace);
            ActivateFleet(side, fleet);
            dirty = true;
            PublishIfPaused();
            return true;
        }

        internal bool CancelFleet(ShipSide side)
        {
            var fleet = Fleet(side);
            if (fleet == null)
                return false;
            if (fleet.Orders.Count > 0)
            {
                fleet.Orders.Clear();
                ActivateFleet(side, fleet);
                dirty = true;
            }
            PublishIfPaused();
            return true;
        }

        private FleetQueue Fleet(ShipSide side) => side switch
        {
            ShipSide.Player => player,
            ShipSide.Enemy => enemy,
            _ => null
        };

        private static bool ValidMode(P3OrderMode mode) => mode is P3OrderMode.Replace or P3OrderMode.Append;
        private static bool IsEscort(in P3OrderRequest request) =>
            request.Kind is P3OrderKind.Follow or P3OrderKind.Protect;

        private P3Order NewOrder(P3OrderSource source, in P3OrderRequest request) =>
            new(checked(++orderHigh), source, request, combat.Movement.StepNumber);

        private bool AllowsMembership(Group group, InstanceId carrier)
        {
            foreach (var owner in groups.Values)
                foreach (var order in owner.Orders.Pending)
                    if (order.Target == carrier && IsEscort(order.Request) &&
                        Reaches(group.Id, owner.Id, carrier, group, new HashSet<P3GroupId>()))
                        return false;
            return true;
        }

        private bool Reaches(P3GroupId from, P3GroupId destination, InstanceId moved, Group newGroup,
            HashSet<P3GroupId> visited)
        {
            if (!from.IsValid)
                return false;
            if (from == destination)
                return true;
            if (!visited.Add(from))
                return false;
            foreach (var edge in groups[from.Value].Orders.Pending)
                if (IsEscort(edge.Request) && Reaches(edge.Target == moved ? newGroup.Id : GroupOf(edge.Target),
                    destination, moved, newGroup, visited))
                    return true;
            return false;
        }

        private bool TryGroupOrder(InstanceId carrier, out P3Order order)
        {
            order = default;
            if (!members.TryGetValue(carrier, out var membership) || !CanLead(carrier))
                return false;
            var (group, slot) = membership;
            if (!group.Leader.IsValid || !CanLead(group.Leader))
                return false;
            if (group.Leader == carrier)
            {
                if (group.Orders.Count == 0)
                    return false;
                order = Assigned(group.Orders.Head, group);
                return true;
            }
            if (slot.Escort.Id == 0)
                slot.Escort = NewOrder(P3OrderSource.Group, new P3OrderRequest(P3OrderKind.Protect, group.Leader));
            order = slot.Escort;
            return true;
        }

        private bool TryFleetOrder(InstanceId carrier, out P3Order order)
        {
            order = default;
            if (!ai.TryGetFleetSide(carrier, out var side) || !CanLead(carrier))
                return false;
            var fleet = Fleet(side);
            if (fleet.Orders.Count == 0)
                return false;
            members.TryGetValue(carrier, out var membership);
            var group = membership.Group;
            var head = fleet.Orders.Head;
            if (!Receives(carrier, group, head))
                return false;
            var receiver = new Receiver(group?.Id ?? default, carrier);
            if (fleet.Completed.Contains(receiver))
                return false;
            if (head.Kind == P3OrderKind.MoveTo)
                fleet.Started.Add(receiver);
            order = Assigned(head, group);
            return true;
        }

        private bool Receives(InstanceId carrier, Group group, in P3Order order)
        {
            if (group != null && (group.Leader != carrier || group.Orders.Count != 0))
                return false;
            if (!IsEscort(order.Request))
                return true;
            if (order.Target == carrier)
                return false;
            // Explicit group links take priority. A fleet follower cannot be upstream of its own anchor.
            if (group == null)
                return true;
            var anchor = GroupOf(order.Target);
            for (int remaining = groups.Count; anchor.IsValid && remaining > 0; remaining--)
            {
                if (anchor == group.Id)
                    return false;
                var next = groups[anchor.Value].Orders.Active;
                anchor = IsEscort(next.Request) ? GroupOf(next.Target) : default;
            }
            return true;
        }

        private static P3Order Assigned(in P3Order order, Group group) =>
            group == null ? order : new P3Order(order.Id, order.Source, order.Request, order.IssuedAtTick,
                group.CommandVersion);

        private void OrderEnded(InstanceId carrier, in P3Order order, P3OrderReason reason)
        {
            if (!CanLead(carrier) || !ai.TryGetFleetSide(carrier, out var side))
                return;
            members.TryGetValue(carrier, out var membership);
            var group = membership.Group;
            if (group != null && (group.Leader != carrier || group.CommandVersion != order.AssignmentVersion))
                return;
            if (order.Source == P3OrderSource.Group)
            {
                if (group == null || group.Orders.Count == 0 || group.Orders.Head.Id != order.Id)
                    return;
                Finish(group, side, group.Orders, carrier, reason, completed: reason == P3OrderReason.Arrived ||
                    order.Kind == P3OrderKind.AttackTarget);
            }
            else
            {
                var fleet = Fleet(side);
                if (fleet.Orders.Count == 0 || fleet.Orders.Head.Id != order.Id || !Receives(carrier, group, order))
                    return;
                if (reason == P3OrderReason.Arrived)
                    fleet.Completed.Add(new Receiver(group?.Id ?? default, carrier));
                else
                {
                    Finish(null, side, fleet.Orders, carrier, reason, order.Kind == P3OrderKind.AttackTarget);
                    ActivateFleet(side, fleet);
                }
            }
            dirty = true;
        }

        private void Finish(Group group, ShipSide side, P3OrderQueue orders, InstanceId carrier,
            P3OrderReason reason, bool completed)
        {
            var previous = orders.Head;
            orders.Pop();
            Record(group, completed ? P3FleetEventKind.OrderCompleted : P3FleetEventKind.OrderSkipped,
                carrier, order: previous, reason: reason, side: side);
            if (group != null)
                Activate(group, side, orders);
        }

        private bool Activate(Group group, ShipSide side, P3OrderQueue orders)
        {
            var next = orders.Count > 0 ? orders.Head : default;
            if (orders.Active == next)
                return false;
            orders.Active = next;
            if (next.Id != 0)
                Record(group, P3FleetEventKind.OrderActivated, group?.Leader ?? default, order: next, side: side);
            return true;
        }

        private void ActivateFleet(ShipSide side, FleetQueue fleet)
        {
            if (!Activate(null, side, fleet.Orders))
                return;
            fleet.Started.Clear();
            fleet.Completed.Clear();
        }

        private void UpdateFleetQueue(ShipSide side, FleetQueue fleet, List<P3AiContact> contacts)
        {
            while (fleet.Orders.Count > 0)
            {
                var head = fleet.Orders.Head;
                if (ai.ValidateFleetOrder(side, default, head.Request) == P3OrderReason.InvalidTarget)
                    Finish(null, side, fleet.Orders, default, P3OrderReason.TargetLost, head.Kind == P3OrderKind.AttackTarget);
                else if (head.Kind == P3OrderKind.MoveTo && FleetArrived(side, fleet, contacts))
                    Finish(null, side, fleet.Orders, default, P3OrderReason.Arrived, completed: true);
                else
                    break;
                ActivateFleet(side, fleet);
            }
        }

        private bool FleetArrived(ShipSide side, FleetQueue fleet, List<P3AiContact> contacts)
        {
            if (fleet.Started.Count == 0)
                return false;
            int current = 0;
            foreach (var contact in contacts)
            {
                var carrier = contact.Ship.Id;
                if (contact.Ship.Side != side || !CanLead(carrier))
                    continue;
                members.TryGetValue(carrier, out var membership);
                if (!Receives(carrier, membership.Group, fleet.Orders.Head))
                    continue;
                current++;
                if (!fleet.Completed.Contains(new Receiver(membership.Group?.Id ?? default, carrier)))
                    return false;
            }
            if (current != 0)
                return true;
            foreach (var receiver in fleet.Started)
                if (receiver.Group.IsValid ? groups.TryGetValue(receiver.Group.Value, out var group) && group.Alive.Count > 0
                    : combat.TryGetLivingP3Target(receiver.Carrier, out _) && !members.ContainsKey(receiver.Carrier))
                    return false;
            return true;
        }

        private void UpdateGroupQueue(Group group)
        {
            if (!group.Leader.IsValid)
                return;
            while (group.Orders.Count > 0 &&
                ai.ValidateFleetOrder(group.Side, default, group.Orders.Head.Request) == P3OrderReason.InvalidTarget)
                Finish(group, group.Side, group.Orders, group.Leader, P3OrderReason.TargetLost,
                    group.Orders.Active.Kind == P3OrderKind.AttackTarget);
        }

        private void InvalidateSource(InstanceId carrier)
        {
            if (carrier.IsValid)
                ai.RecheckFleetOrder(carrier);
        }

        private void ResetOrders()
        {
            foreach (var fleet in new[] { player, enemy })
            {
                if (fleet.Orders.Count > 0)
                    fleet.Orders.Clear();
                fleet.Orders.Active = default;
                fleet.Started.Clear();
                fleet.Completed.Clear();
            }
        }
    }
}
