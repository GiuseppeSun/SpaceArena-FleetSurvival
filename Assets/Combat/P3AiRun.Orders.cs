using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3AiRun
    {
        internal const float ArrivalRadius = 50f;
        internal const float ArrivalSpeedFraction = 0.05f;
        internal const float ProtectRadius = 5000f;
        internal const int OrderCheckTicks = 5;

        private readonly List<P3OrderEvent> orderEvents = new();
        private readonly float orderArenaRadius;
        private long nextOrderId;
        private P3OrderMetrics orderMetrics;
        private bool publishingOrders;
        internal long OrderIdHighWaterMark => nextOrderId;
        internal IP3OrderProvider GroupOrders { get; set; }
        internal IP3OrderProvider FleetOrders { get; set; }
        internal P3OrderMetrics OrderMetrics => orderMetrics;
        internal event Action<P3OrderEvent> OrderChanged;

        [Serializable]
        internal sealed class SavedOrder
        {
            public long Id, Target;
            public P3OrderKind Kind;
            public Vector3 Point;
            public int Issued;

            internal static SavedOrder Capture(P3Order order) => new()
            {
                Id = order.Id, Target = order.Target.Value, Kind = order.Kind, Point = order.Point,
                Issued = order.IssuedAtTick
            };
        }

        [Serializable]
        internal sealed class SavedAi
        {
            public string Profile;
            public long Target, SavedTarget, RetreatStarted, NextResource, NextSearch, NextReassessment, NextLocal;
            public P3AiTargetSource Source, SavedSource;
            public P3AiRetreatReason RetreatReason;
            public P3AiMode Mode;
            public P3AiTargetReason LastReason;
            public P3AiConcentration Concentration;
            public bool Retreating, CheckResources, OrderChanged, HasHeading;
            public Vector3 RetreatDirection, Escort;
            public Quaternion Heading;
            public SavedOrder[] Orders;
            public long ActiveOrder, QueueVersion;
            public long EndedGroup, EndedFleet, GroupAssignment, FleetAssignment;
            public int NextOrderCheck;
            public P3OrderSuppression Suppression;
        }

        internal SavedAi CaptureForSave(InstanceId id)
        {
            var state = states[id.Value];
            var queue = state.Orders;
            return new SavedAi
            {
                Profile = state.Profile.Id.Value, Target = state.Task.Target.Value, Source = state.Task.Source,
                SavedTarget = state.SavedTask.Target.Value, SavedSource = state.SavedTask.Source,
                Mode = state.Mode, RetreatReason = state.RetreatReason, Retreating = state.Retreating,
                RetreatStarted = state.RetreatStarted ?? -1, RetreatDirection = state.RetreatDirection,
                HasHeading = state.PreferredOrientation.HasValue, Heading = state.PreferredOrientation.GetValueOrDefault(),
                LastReason = state.LastTargetReason, Concentration = state.Concentration,
                CheckResources = state.CheckResources, OrderChanged = state.OrderChanged,
                NextResource = state.NextResource, NextSearch = state.NextSearch,
                NextReassessment = state.NextReassessment, NextLocal = state.NextLocal,
                Orders = queue?.Pending.Select(SavedOrder.Capture).ToArray() ?? Array.Empty<SavedOrder>(),
                EndedGroup = queue?.EndedGroup ?? 0, EndedFleet = queue?.EndedFleet ?? 0,
                GroupAssignment = queue?.EndedGroupAssignment ?? 0, FleetAssignment = queue?.EndedFleetAssignment ?? 0,
                ActiveOrder = queue?.Active.Source == P3OrderSource.Individual ? queue.Active.Id : 0, QueueVersion = queue?.Version ?? 0,
                Escort = queue?.EscortLocalDirection ?? Vector3.zero, Suppression = queue?.Suppression ?? default,
                NextOrderCheck = queue?.NextCheck ?? 0
            };
        }

        internal void RestoreOrderSequence(long highest)
        {
            if (highest < 0) throw new ArgumentOutOfRangeException(nameof(highest));
            nextOrderId = highest;
        }

        internal void RestoreFromSave(P3Battery battery, SavedAi row, HashSet<long> orderIds)
        {
            var profile = row == null ? null : SurvivalCatalog.Stock.AiProfiles.Profiles
                .FirstOrDefault(p => p.Id.Value == row.Profile);
            int tick = combat.Movement.StepNumber;
            if (profile == null || !Configure(battery, profile) || row.Orders == null ||
                row.NextResource < 0 || row.NextSearch < 0 || row.NextReassessment < 0 || row.NextLocal < 0 ||
                row.RetreatStarted < -1 || row.RetreatStarted > tick || row.QueueVersion < 0 || row.NextOrderCheck < 0 ||
                !Enum.IsDefined(typeof(P3AiMode), row.Mode) ||
                !Enum.IsDefined(typeof(P3AiRetreatReason), row.RetreatReason))
                throw new ArgumentException("Invalid ship AI.");
            var state = states[battery.Source.Value];
            state.Task = RestoredTask(row.Target, row.Source);
            state.SavedTask = RestoredTask(row.SavedTarget, row.SavedSource);
            state.Mode = row.Mode == P3AiMode.ManualOverride ? P3AiMode.Combat : row.Mode;
            state.Retreating = row.Retreating;
            state.RetreatReason = row.RetreatReason;
            state.RetreatStarted = row.RetreatStarted < 0 ? null : row.RetreatStarted;
            state.RetreatDirection = row.RetreatDirection;
            state.PreferredOrientation = row.HasHeading ? row.Heading : null;
            state.LastTargetReason = row.LastReason;
            state.Concentration = row.Concentration;
            state.CheckResources = row.CheckResources;
            state.OrderChanged = row.OrderChanged;
            state.NextResource = row.NextResource;
            state.NextSearch = row.NextSearch;
            state.NextReassessment = row.NextReassessment;
            state.NextLocal = row.NextLocal;
            if (row.Orders.Length == 0 && row.EndedGroup == 0 && row.EndedFleet == 0) return;
            var queue = state.Orders = new P3OrderQueue();
            combat.TryGetAiContact(battery.Source, out var source);
            foreach (var order in row.Orders)
            {
                if (order == null || order.Id <= 0 || order.Id > nextOrderId || !orderIds.Add(order.Id) ||
                    order.Issued < 0 || order.Issued > tick || order.Target < 0 ||
                    !Enum.IsDefined(typeof(P3OrderKind), order.Kind))
                    throw new ArgumentException("Invalid saved order.");
                var target = order.Target == 0 ? default : new InstanceId(order.Target);
                var request = new P3OrderRequest(order.Kind, target, order.Point);
                var reason = Validate(source, request);
                if (reason == P3OrderReason.InvalidTarget) continue;
                if (reason != P3OrderReason.None) throw new ArgumentException("Invalid saved order point.");
                var restored = new P3Order(order.Id, P3OrderSource.Individual, request, order.Issued);
                queue.Push(restored, replace: false);
                if (order.Id == row.ActiveOrder) queue.Active = restored;
            }
            queue.EndedGroup = row.EndedGroup;
            queue.EndedFleet = row.EndedFleet;
            queue.EndedGroupAssignment = row.GroupAssignment;
            queue.EndedFleetAssignment = row.FleetAssignment;
            queue.Version = row.QueueVersion;
            queue.NextCheck = queue.Active.Id == 0 ? tick : row.NextOrderCheck;
            queue.EscortLocalDirection = row.Escort;
            queue.Suppression = row.Suppression == P3OrderSuppression.Manual ? default : row.Suppression;

            P3AiTask RestoredTask(long target, P3AiTargetSource origin)
            {
                if (target < 0 || !Enum.IsDefined(typeof(P3AiTargetSource), origin))
                    throw new ArgumentException("Invalid AI target.");
                var id = target == 0 ? default : new InstanceId(target);
                return Enemy(id, state.Side) ? new P3AiTask(id, origin) : default;
            }
        }

        internal (int Queues, int Orders) OrderCounts()
        {
            int queues = 0, orders = 0;
            foreach (var state in states.Values)
                if (state.Orders is { Count: > 0 } queue)
                {
                    queues++;
                    orders += queue.Count;
                }
            return (queues, orders);
        }

        internal bool IssueOrder(InstanceId carrier, in P3OrderRequest request, P3OrderMode mode)
        {
            long start = Clock.GetTimestamp();
            int tick = combat.Movement.StepNumber;
            var attempted = new P3Order(0, P3OrderSource.Individual, request, tick);
            if (!states.TryGetValue(carrier.Value, out var state) || !combat.TryGetAiContact(carrier, out var source))
            {
                RecordOrder(tick, carrier, null, P3OrderEventKind.Rejected, attempted, default, P3OrderReason.InvalidCarrier);
                return FinishMutation(start, false);
            }

            var orders = state.Orders ??= new P3OrderQueue();
            var reason = (mode is P3OrderMode.Append or P3OrderMode.Replace) && nextOrderId < long.MaxValue
                ? Validate(source, request) : P3OrderReason.InvalidType;
            orders.LastRejection = reason;
            if (reason != P3OrderReason.None)
            {
                RecordOrder(tick, carrier, orders, P3OrderEventKind.Rejected, attempted, orders.Active, reason);
                return FinishMutation(start, false);
            }

            var order = new P3Order(++nextOrderId, P3OrderSource.Individual, request, tick);
            var previous = orders.Active;
            bool replace = mode == P3OrderMode.Replace;
            orders.Push(order, replace);
            if (replace)
            {
                orderMetrics.Replacements++;
                orders.LastTransition = P3OrderReason.Replaced;
            }
            else
                orderMetrics.Appends++;
            RecordOrder(tick, carrier, orders, P3OrderEventKind.Issued, order, previous);
            RecordOrder(tick, carrier, orders, replace ? P3OrderEventKind.Replaced : P3OrderEventKind.Appended,
                order, previous, replace ? P3OrderReason.Replaced : P3OrderReason.None);
            FleetGroups?.DutyChanged(carrier);
            ResolveOrder(tick, source, state, allowArrival: false);
            return FinishMutation(start, true);
        }

        internal bool CancelOrders(InstanceId carrier)
        {
            long start = Clock.GetTimestamp();
            if (!states.TryGetValue(carrier.Value, out var state) || !combat.TryGetAiContact(carrier, out var source))
                return false;
            if (state.Orders is not { Count: > 0 } orders)
                return true;

            int tick = combat.Movement.StepNumber;
            var previous = orders.Active;
            orders.Clear();
            orders.LastTransition = P3OrderReason.Cancelled;
            orderMetrics.Clears++;
            RecordOrder(tick, carrier, orders, P3OrderEventKind.Cleared, previous, previous, P3OrderReason.Cancelled);
            FleetGroups?.DutyChanged(carrier);
            ResolveOrder(tick, source, state, allowArrival: false);
            return FinishMutation(start, true);
        }

        private bool FinishMutation(long started, bool accepted)
        {
            orderMetrics.LastTicks += Clock.GetTimestamp() - started;
            if (combat.Movement.Paused)
                PublishOrders();
            return accepted;
        }

        internal P3OrderSnapshot? CaptureOrders(InstanceId carrier)
        {
            if (!states.TryGetValue(carrier.Value, out var state))
                return null;
            var threat = state.ActiveOrder.Kind == P3OrderKind.Protect && !state.OrderChanged ? state.Task.Target : default;
            var motion = state.OrderMotion.Order == state.ActiveOrder ? state.OrderMotion : default;
            return state.Orders?.Capture(carrier, threat, motion) ??
                new P3OrderSnapshot(carrier, Array.Empty<P3Order>(), default, 0, default, default, default,
                    Vector3.zero, default, 0, 0, 0, 0, 0, false);
        }

        internal void SetOrderMotion(InstanceId carrier, in P3OrderMotionStatus status)
        {
            if (!states.TryGetValue(carrier.Value, out var state))
                return;
            state.OrderMotion = status;
            UpdateSuppression(combat.Movement.StepNumber, carrier, state);
        }

        internal P3OrderReason ValidateOrderPoint(InstanceId carrier, Vector3 point) =>
            combat.TryGetAiContact(carrier, out var source)
                ? Validate(source, new P3OrderRequest(P3OrderKind.MoveTo, point: point), count: false)
                : P3OrderReason.InvalidCarrier;

        private P3OrderReason Validate(in P3AiContact source, in P3OrderRequest request, bool count = true)
        {
            if (count)
                orderMetrics.Checks++;
            return ValidateOrder(source.Ship.Side, source.Ship.Id,
                request.Kind == P3OrderKind.MoveTo ? new P3NavigationHull(source).Radius : 0f, request);
        }

        internal P3OrderReason ValidateFleetOrder(ShipSide side, InstanceId issuer, in P3OrderRequest request)
        {
            if (!issuer.IsValid)
                return ValidateOrder(side, default, 0f, request);
            return combat.TryGetAiContact(issuer, out var source)
                ? Validate(source, request, count: false) : P3OrderReason.InvalidCarrier;
        }

        private P3OrderReason ValidateOrder(ShipSide side, InstanceId issuer, float hullRadius, in P3OrderRequest request)
        {
            if (request.Kind == P3OrderKind.MoveTo)
            {
                float radius = orderArenaRadius - hullRadius;
                var p = request.Point;
                bool finite = float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
                return request.Target.Value == 0 && finite && radius > 0 &&
                    P3AiGeometry.Distance(Vector3.zero, p) <= radius ? P3OrderReason.None : P3OrderReason.InvalidPoint;
            }
            if (request.Kind == P3OrderKind.AttackEnemies)
                return request.Target.Value == 0 && request.Point.Equals(Vector3.zero)
                    ? P3OrderReason.None : P3OrderReason.InvalidTarget;
            if (request.Kind is not (P3OrderKind.AttackTarget or P3OrderKind.Follow or P3OrderKind.Protect))
                return P3OrderReason.InvalidType;
            if (!request.Point.Equals(Vector3.zero) || request.Target == issuer ||
                !combat.TryGetModuleCarrier(request.Target, out var target, out _))
                return P3OrderReason.InvalidTarget;
            bool ally = target.Side == side;
            return (request.Kind == P3OrderKind.AttackTarget && ally) || (request.Kind == P3OrderKind.Protect && !ally)
                ? P3OrderReason.InvalidTarget : P3OrderReason.None;
        }

        private void UpdateOrders(int tick, in P3AiContact source, P3AiState state)
        {
            var orders = state.Orders ??= new P3OrderQueue();
            if (tick >= orders.NextCheck)
            {
                int phase = stagger ? (int)(source.Ship.Id.Value % OrderCheckTicks) : 0;
                orders.NextCheck = tick + OrderCheckTicks - (tick + OrderCheckTicks - phase) % OrderCheckTicks;
                ResolveOrder(tick, source, state, allowArrival: true);
            }
            UpdateSuppression(tick, source.Ship.Id, state);
        }

        private void ResolveOrder(int tick, in P3AiContact source, P3AiState state, bool allowArrival)
        {
            long started = Clock.GetTimestamp();
            var orders = state.Orders;
            var previous = orders.Active;
            var carrier = source.Ship.Id;
            bool hadIndividual = orders.Count != 0;
            P3Order next = default;
            var transition = P3OrderReason.None;
            for (int remaining = orders.Count; remaining > 0; remaining--)
            {
                var head = orders.Head;
                var end = EndReason(source, state, head, allowArrival && transition == P3OrderReason.None);
                if (end == P3OrderReason.None)
                {
                    next = head;
                    break;
                }
                orders.Pop();
                transition = end;
                EndOrder(tick, carrier, orders, head, previous, end);
            }
            if (hadIndividual && orders.Count == 0)
                FleetGroups?.ScheduleDutyChange(carrier);

            if (next.Id == 0 &&
                !ProviderOrder(tick, source, state, GroupOrders, P3OrderSource.Group, ref orders.EndedGroup, ref orders.EndedGroupAssignment,
                    allowArrival && transition == P3OrderReason.None, out next))
                ProviderOrder(tick, source, state, FleetOrders, P3OrderSource.Fleet, ref orders.EndedFleet, ref orders.EndedFleetAssignment,
                    allowArrival && transition == P3OrderReason.None, out next);
            if (next != previous)
            {
                orders.Active = next;
                if (next.Id == 0)
                    state.OrderMotion = default;
                orders.EscortLocalDirection = EscortDirection(source, next);
                state.OrderChanged = true;
                if (state.Retreating)
                    state.SavedTask = default;
                orderMetrics.Activations++;
                RecordOrder(tick, carrier, orders, P3OrderEventKind.Activated, next, previous, transition);
            }
            orderMetrics.LastTicks += Clock.GetTimestamp() - started;
        }

        private bool ProviderOrder(int tick, in P3AiContact source, P3AiState state, IP3OrderProvider provider,
            P3OrderSource origin, ref long ended, ref long endedAssignment, bool allowArrival, out P3Order next)
        {
            next = default;
            if (provider == null || !provider.TryGetOrder(source.Ship.Id, out var supplied) ||
                supplied.Id <= 0 || supplied.Id == ended && supplied.AssignmentVersion == endedAssignment)
                return false;
            var order = new P3Order(supplied.Id, origin, supplied.Request, supplied.IssuedAtTick, supplied.AssignmentVersion);
            var reason = EndReason(source, state, order, allowArrival);
            if (reason == P3OrderReason.InvalidPoint && provider is IP3OrderResultProvider)
                reason = P3OrderReason.None; // A larger replacement leader may make a valid order temporarily unreachable.
            if (reason != P3OrderReason.None)
            {
                ended = order.Id;
                endedAssignment = order.AssignmentVersion;
                EndOrder(tick, source.Ship.Id, state.Orders, order, state.ActiveOrder, reason);
                if (provider is IP3OrderResultProvider results)
                    results.OrderEnded(source.Ship.Id, order, reason == P3OrderReason.InvalidTarget
                        ? P3OrderReason.TargetLost : reason);
                return false;
            }
            next = order;
            return true;
        }

        private P3OrderReason EndReason(in P3AiContact source, P3AiState state, in P3Order order, bool allowArrival)
        {
            var validity = Validate(source, order.Request);
            if (validity != P3OrderReason.None)
                return order.Kind == P3OrderKind.MoveTo && order.Source == P3OrderSource.Individual
                    ? P3OrderReason.None : validity;
            if (order.Kind != P3OrderKind.MoveTo)
                return P3OrderReason.None;
            // A previously valid point can become unreachable as conditions change. It remains in the queue.
            if (!allowArrival || state.ActiveOrder != order || state.OrderMotion.Order != order ||
                state.Mode != P3AiMode.Combat || state.Battery.Piloted || state.OrderMotion.Suppression != P3OrderSuppression.None)
                return P3OrderReason.None;
            var pose = source.Ship.Kinematics;
            return Vector3.Distance(pose.Position, order.Point) <= ArrivalRadius &&
                pose.LinearVelocity.magnitude <= ArrivalSpeedFraction * source.Ship.Stats.Motion.Flight.ForwardSpeed
                ? P3OrderReason.Arrived : P3OrderReason.None;
        }

        private void EndOrder(int tick, InstanceId carrier, P3OrderQueue orders, in P3Order order,
            in P3Order previous, P3OrderReason reason)
        {
            if (reason == P3OrderReason.InvalidTarget)
                reason = P3OrderReason.TargetLost;
            bool completed = reason == P3OrderReason.Arrived ||
                order == previous && order.Kind == P3OrderKind.AttackTarget;
            if (completed)
                orderMetrics.Completed++;
            else
                orderMetrics.Skipped++;
            orders.LastTransition = reason;
            RecordOrder(tick, carrier, orders, completed ? P3OrderEventKind.Completed : P3OrderEventKind.Skipped,
                order, previous, reason);
        }

        private Vector3 EscortDirection(in P3AiContact source, in P3Order order)
        {
            if (order.Kind is not (P3OrderKind.Follow or P3OrderKind.Protect) ||
                !combat.TryGetAiContact(order.Target, out var target))
                return Vector3.zero;
            var pose = target.Ship.Kinematics;
            var offset = Quaternion.Inverse(pose.Orientation) * (source.Ship.Kinematics.Position - pose.Position);
            if (offset.sqrMagnitude > 1e-4f && offset.normalized.z <= 0.25f)
                return offset.normalized;
            float side = (source.Ship.Id.Value & 1) == 0 ? 1f : -1f;
            return new Vector3(side, 0, -1).normalized;
        }

        private void UpdateSuppression(int tick, InstanceId carrier, P3AiState state)
        {
            if (state.Orders is not { } orders)
                return;
            var motion = state.OrderMotion.Suppression;
            var next = state.Battery.Piloted ? P3OrderSuppression.Manual
                : motion is P3OrderSuppression.Navigation or P3OrderSuppression.Evasion ? motion
                : state.Retreating ? P3OrderSuppression.Retreat : P3OrderSuppression.None;
            if (next == orders.Suppression)
                return;
            orders.Suppression = next;
            RecordOrder(tick, carrier, orders, next == P3OrderSuppression.None ? P3OrderEventKind.Resumed
                : P3OrderEventKind.Suspended, orders.Active, orders.Active);
        }

        private Vector3? ProtectZone(in P3Order order) =>
            order.Kind == P3OrderKind.Protect && Contact(order.Target, out var guarded)
                ? guarded.Ship.Kinematics.Position : null;

        private static bool Eligible(ShipSide side, in P3AiContact contact, bool protecting, Vector3? protectZone) =>
            contact.Ship.Side != side && (!protecting ||
                protectZone is Vector3 position && P3AiGeometry.Distance(position, contact.Ship.Kinematics.Position) <= ProtectRadius);

        private void RecordOrder(int tick, InstanceId carrier, P3OrderQueue orders, P3OrderEventKind kind,
            in P3Order order, in P3Order previous, P3OrderReason reason = P3OrderReason.None)
        {
            if (OrderChanged != null)
                orderEvents.Add(new P3OrderEvent(tick, carrier, kind, order, previous, orders?.Active ?? default,
                    reason, orders?.Suppression ?? default, orders?.Count ?? 0, orders?.Version ?? 0));
        }

        private void PublishOrders()
        {
            if (publishingOrders)
                return;
            publishingOrders = true;
            int count = orderEvents.Count;
            try
            {
                for (int i = 0; i < count; i++)
                    OrderChanged?.Invoke(orderEvents[i]);
            }
            finally
            {
                orderEvents.RemoveRange(0, count);
                publishingOrders = false;
            }
        }

        private void ResetOrders()
        {
            orderEvents.Clear();
            orderMetrics = default;
            nextOrderId = 0;
        }

        internal void RecheckFleetOrder(InstanceId carrier)
        {
            if (states.TryGetValue(carrier.Value, out var state) && state.Orders != null)
                state.Orders.NextCheck = 0;
        }
    }
}
