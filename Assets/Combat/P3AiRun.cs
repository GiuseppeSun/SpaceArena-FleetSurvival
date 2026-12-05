using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed partial class P3AiRun : IDisposable
    {
        private readonly CombatRun combat;
        private readonly IP3AiBattleRating rating;
        private readonly List<P3Battery> batteries;
        private readonly bool stagger;
        private readonly SortedDictionary<long, P3AiState> states = new();
        private readonly List<P3AiContact> contacts = new();
        private readonly Dictionary<InstanceId, int> contactIndex = new();
        private readonly Dictionary<InstanceId, double> ratings = new();
        private readonly Dictionary<(InstanceId, ShipSide), double> assigned = new();
        private readonly List<long> removed = new();
        private readonly List<P3AiTargetEvent> targetEvents = new();
        private readonly List<P3AiResourceEvent> resourceEvents = new();
        private readonly P3AiGeometry geometry = new();
        private P3AiMetrics metrics;
        private long updatesThisTick;

        internal const int ResourceTicks = 5;
        internal int Count => states.Count;
        internal int AssignmentCount { get; private set; }
        internal P3AiMetrics Metrics => metrics;
        internal P3FleetGroups FleetGroups { get; private set; }
        internal P3PilotRun Pilot { get; set; }
        internal event Action<P3AiTargetEvent> TargetChanged;
        internal event Action<P3AiResourceEvent> ResourceChanged;

        internal P3AiRun(CombatRun combat, IP3AiBattleRating rating, bool stagger, List<P3Battery> batteries,
            float orderArenaRadius)
        {
            this.combat = combat;
            this.rating = rating ?? throw new ArgumentNullException(nameof(rating));
            this.batteries = batteries;
            this.stagger = stagger;
            this.orderArenaRadius = orderArenaRadius;
            combat.Destroyed += OnDestroyed;
            combat.StepCompleted += Publish;
            combat.RunReset += Reset;
        }

        internal bool Configure(P3Battery battery, P3AiProfile profile)
        {
            if (battery == null || !batteries.Contains(battery))
                return false;
            var id = battery.Source;
            if (profile == null || !combat.TryGetModuleCarrier(id, out var source, out var category) ||
                category == P3ModuleCarrier.Base || !profile.Allows((FleetHullClass)category))
                return false;

            if (!states.TryGetValue(id.Value, out var state))
            {
                state = new P3AiState(battery, source.Side, (FleetHullClass)category, profile);
                states.Add(id.Value, state);
            }
            else if (state.Battery != battery)
                return false;

            state.Profile = profile;
            RefreshLoadout(state, force: true);
            int next = combat.Movement.StepNumber + 1;
            state.NextResource = Schedule(id, next, ResourceTicks);
            state.NextSearch = Schedule(id, next, profile.SearchTicks);
            state.NextReassessment = Schedule(id, next, profile.ReassessTicks);
            state.NextLocal = Schedule(id, next, WeaponBattery.UpdateTicks, phased: false);
            return true;
        }

        internal bool SetForcedAttackTarget(InstanceId carrier, InstanceId target)
        {
            if (target.Value == 0)
                return CancelOrders(carrier);
            if (states.TryGetValue(carrier.Value, out var state) && state.ActiveOrder.Source == P3OrderSource.Individual &&
                state.Orders.Count == 1 && state.ForcedAttackTarget == target && Enemy(target, state.Side))
                return true;
            return IssueOrder(carrier, new P3OrderRequest(P3OrderKind.AttackTarget, target), P3OrderMode.Replace);
        }

        internal bool SetManualOverride(InstanceId carrier, bool manual, P3PilotRun authority = null)
        {
            if (Pilot != authority || !states.TryGetValue(carrier.Value, out var state))
                return false;
            if (state.Battery.Piloted != manual)
            {
                state.Battery.Piloted = manual;
                state.CheckResources = true;
                int tick = combat.Movement.StepNumber;
                P3AiContact source = default;
                bool handoff = authority != null && combat.TryGetAiContact(carrier, out source);
                if (handoff)
                    UpdateResources(tick, carrier, source, state);
                FleetGroups?.DutyChanged(carrier);
                if (handoff && !manual)
                {
                    if (state.Orders != null || GroupOrders != null || FleetOrders != null)
                    {
                        state.Orders ??= new P3OrderQueue();
                        ResolveOrder(tick, source, state, allowArrival: false);
                    }
                    UpdateMain(tick, source, state, searchDue: false, reassessDue: false);
                    UpdateIntent(source, state);
                }
                UpdateSuppression(tick, carrier, state);
                if (combat.Movement.Paused)
                    PublishOrders();
            }
            return true;
        }

        internal P3FleetGroups EnableFleetGroups()
        {
            if (FleetGroups != null)
                return FleetGroups;
            if (GroupOrders != null || FleetOrders != null)
                throw new InvalidOperationException("The order sources already have providers.");
            FleetGroups = new P3FleetGroups(combat, this, orderArenaRadius);
            GroupOrders = FleetGroups.GroupProvider;
            FleetOrders = FleetGroups.FleetProvider;
            return FleetGroups;
        }

        internal bool HasFleetPilot(InstanceId carrier) => states.ContainsKey(carrier.Value);

        internal P3Battery PilotBattery(InstanceId carrier) =>
            states.TryGetValue(carrier.Value, out var state) ? state.Battery : null;

        internal void AttachPilot(P3PilotRun authority)
        {
            if (Pilot != null)
                throw new InvalidOperationException("The battle already has a pilot controller.");
            foreach (var state in states.Values)
                if (state.Battery.Piloted)
                    SetManualOverride(state.Battery.Source, false);
            Pilot = authority;
        }

        internal bool TryGetFleetSide(InstanceId carrier, out ShipSide side)
        {
            if (states.TryGetValue(carrier.Value, out var state))
            {
                side = state.Side;
                return true;
            }
            side = default;
            return false;
        }

        internal P3FormationStatus GetFleetDuty(InstanceId carrier)
        {
            if (!states.TryGetValue(carrier.Value, out var state))
                return P3FormationStatus.Waiting;
            if (state.Battery.Piloted)
                return P3FormationStatus.Manual;
            if (state.Orders is { Count: > 0 })
                return P3FormationStatus.Individual;
            return state.Retreating ? P3FormationStatus.Retreat : P3FormationStatus.InLine;
        }

        internal bool TryGetIntent(InstanceId carrier, out P3AiIntent intent)
        {
            if (states.TryGetValue(carrier.Value, out var state))
            {
                intent = state.Intent;
                return true;
            }
            intent = default;
            return false;
        }

        internal bool TryGetMotionContext(InstanceId carrier, out P3AiBehavior behavior,
            out P3AiRetreatReason retreatReason, out bool manual, out P3Order order)
        {
            if (states.TryGetValue(carrier.Value, out var state))
            {
                behavior = state.Profile.Behavior;
                retreatReason = state.RetreatReason;
                manual = state.Battery.Piloted;
                order = state.ActiveOrder;
                return true;
            }
            behavior = default;
            retreatReason = default;
            manual = false;
            order = default;
            return false;
        }

        internal P3AiSnapshot Capture(InstanceId carrier)
        {
            if (!states.TryGetValue(carrier.Value, out var state))
                return null;
            var mounts = state.Battery.Mounts;
            var local = new P3AiLocalTarget[mounts.Count];
            for (int i = 0; i < mounts.Count; i++)
            {
                var mount = mounts[i];
                var target = mount.TrackAiTarget && Enemy(mount.LockedTarget, state.Side) ? mount.LockedTarget : default;
                local[i] = new P3AiLocalTarget(mount.Definition.Id, target);
            }
            return new P3AiSnapshot(carrier, state, local);
        }

        internal double AssignedTo(InstanceId target, ShipSide attackingSide) =>
            assigned.TryGetValue((target, attackingSide), out double sum) ? sum : 0d;

        private bool Enemy(InstanceId id, ShipSide side) =>
            id.IsValid && combat.TryGetModuleCarrier(id, out var target, out _) && target.Side != side;

        private bool Contact(InstanceId id, out P3AiContact contact)
        {
            if (contactIndex.TryGetValue(id, out int index))
            {
                contact = contacts[index];
                return true;
            }
            contact = default;
            return false;
        }

        private long Schedule(InstanceId id, int first, int period, bool phased = true)
        {
            long phase = phased && stagger ? id.Value % period : 0;
            return first + (phase - first % period + period) % period;
        }

        private static void RefreshLoadout(P3AiState state, bool force = false)
        {
            long revision = state.Battery.LoadoutRevision;
            if (!force && revision == state.LoadoutRevision)
                return;
            state.Loadout = P3AiLoadout.Read(state.Battery, state.Profile);
            state.LoadoutRevision = revision;
        }

        internal void UpdateStrategic(int step)
        {
            metrics.LastStrategicTime = metrics.LastLocalTime = 0;
            updatesThisTick = 0;
            if (states.Count == 0)
                return;
            long started = Clock.GetTimestamp();
            combat.CaptureAiContacts(contacts);
            contactIndex.Clear();
            for (int i = 0; i < contacts.Count; i++)
                contactIndex.Add(contacts[i].Ship.Id, i);
            BuildAssignments();
            orderMetrics.LastTicks = 0;

            bool organized = FleetGroups != null;
            if (organized)
            {
                foreach (var (key, state) in states)
                    if (Contact(new InstanceId(key), out var source))
                        UpdateResourcesIfDue(step, source, state);
                FleetGroups.Prepare(step, contacts);
            }

            foreach (var (key, state) in states)
            {
                var carrier = new InstanceId(key);
                if (!Contact(carrier, out var source))
                {
                    removed.Add(key);
                    continue;
                }

                RefreshLoadout(state);
                bool resourceUpdated = organized ? state.LastFleetResourceTick == step : UpdateResourcesIfDue(step, source, state);

                if (state.Orders != null || GroupOrders != null || FleetOrders != null)
                    UpdateOrders(step, source, state);

                bool searchDue = step >= state.NextSearch;
                bool reassessDue = step >= state.NextReassessment;
                if (searchDue)
                    state.NextSearch = step + (long)state.Profile.SearchTicks;
                if (reassessDue)
                    state.NextReassessment = step + (long)state.Profile.ReassessTicks;
                bool changed = UpdateMain(step, source, state, searchDue, reassessDue);

                if (changed || resourceUpdated)
                    UpdateIntent(source, state);
            }
            foreach (long id in removed)
                states.Remove(id);
            removed.Clear();
            metrics.LastStrategicTime = Clock.GetTimestamp() - started;
            metrics.MaximumUpdatesPerTick = Math.Max(metrics.MaximumUpdatesPerTick, updatesThisTick);
        }

        private bool UpdateResourcesIfDue(int step, in P3AiContact source, P3AiState state)
        {
            bool due = step >= state.NextResource;
            if (due)
                state.NextResource = step + (long)ResourceTicks;
            if (!due && state.ManualObserved == state.Battery.Piloted && !state.CheckResources)
                return false;
            UpdateResources(step, source.Ship.Id, source, state);
            state.LastFleetResourceTick = step;
            return true;
        }

        private void BuildAssignments()
        {
            long started = Clock.GetTimestamp();
            assigned.Clear();
            ratings.Clear();
            AssignmentCount = 0;
            foreach (var contact in contacts)
            {
                var id = contact.Ship.Id;
                if (rating.TryGet(id, out double value) && P3AiProfile.Positive(value))
                    ratings.Add(id, value);
            }
            foreach (var (key, state) in states)
            {
                var carrier = new InstanceId(key);
                if (contactIndex.ContainsKey(carrier) && Contact(state.Task.Target, out var target) &&
                    target.Ship.Side != state.Side)
                {
                    AssignmentCount++;
                    if (ratings.TryGetValue(carrier, out double value))
                    {
                        var id = (state.Task.Target, state.Side);
                        assigned[id] = AssignedTo(id.Item1, id.Item2) + value;
                    }
                }
            }
            metrics.RatingTime += Clock.GetTimestamp() - started;
        }

        private readonly struct Candidate
        {
            internal readonly InstanceId Id;
            internal readonly int Rank;
            internal readonly double Distance;
            internal readonly P3AiConcentration Concentration;

            internal Candidate(InstanceId id, int rank, double distance, P3AiConcentration concentration)
            {
                Id = id;
                Rank = rank;
                Distance = distance;
                Concentration = concentration;
            }

            internal bool Exceeds => Concentration == P3AiConcentration.Exceeded;
        }

        private Candidate Score(in P3AiContact source, in P3AiContact target, P3AiState state)
        {
            long started = Clock.GetTimestamp();
            var concentration = P3AiConcentration.MissingRating;
            var sourceId = source.Ship.Id;
            if (ratings.TryGetValue(sourceId, out double own) && ratings.TryGetValue(target.Ship.Id, out double other))
            {
                var id = (target.Ship.Id, state.Side);
                double occupancy = AssignedTo(id.Item1, id.Item2);
                // Compare ratios if either raw product or sum overflows.
                double total = state.Task.Target == target.Ship.Id ? Math.Max(own, occupancy) : occupancy + own;
                double limit = state.Profile.Concentration * other;
                bool exceeds = double.IsPositiveInfinity(total) && double.IsPositiveInfinity(limit)
                    ? RelativeOccupancy(id, sourceId, other) + own / other > state.Profile.Concentration
                    : total > limit;
                concentration = exceeds ? P3AiConcentration.Exceeded : P3AiConcentration.WithinLimit;
            }
            metrics.RatingTime += Clock.GetTimestamp() - started;
            return new Candidate(target.Ship.Id, state.Profile.MainPriority(target.Category, state.Loadout.Calibre),
                P3AiGeometry.Distance(source.Ship.Kinematics.Position, target.Ship.Kinematics.Position), concentration);
        }

        private double RelativeOccupancy((InstanceId Target, ShipSide Side) key, InstanceId except, double divisor)
        {
            double total = 0;
            foreach (var (carrier, state) in states)
            {
                var id = new InstanceId(carrier);
                if (id != except && state.Side == key.Side && state.Task.Target == key.Target &&
                    ratings.TryGetValue(id, out double value))
                    total += value / divisor;
            }
            return total;
        }

        private static bool Better(Candidate candidate, Candidate incumbent)
        {
            if (!incumbent.Id.IsValid || candidate.Exceeds != incumbent.Exceeds)
                return !incumbent.Id.IsValid || !candidate.Exceeds;
            if (candidate.Rank != incumbent.Rank)
                return candidate.Rank < incumbent.Rank;
            return candidate.Distance < incumbent.Distance ||
                candidate.Distance == incumbent.Distance && candidate.Id.Value < incumbent.Id.Value;
        }

        private static bool ShouldSwitch(Candidate candidate, Candidate current, double hysteresis)
        {
            if (candidate.Id == current.Id || !candidate.Id.IsValid)
                return false;
            if (candidate.Exceeds != current.Exceeds)
                return !candidate.Exceeds;
            if (candidate.Rank != current.Rank)
                return candidate.Rank < current.Rank;
            return candidate.Distance < current.Distance &&
                candidate.Distance <= current.Distance * (1 - hysteresis);
        }

        private bool UpdateMain(int step, in P3AiContact source, P3AiState state, bool searchDue, bool reassessDue)
        {
            bool orderChanged = state.OrderChanged;
            state.OrderChanged = false;
            if (Contact(state.ForcedAttackTarget, out var forced) && forced.Ship.Side != state.Side)
            {
                if (state.Task.Target == forced.Ship.Id && state.Task.Source == P3AiTargetSource.ForcedAttack)
                    return false;
                var score = Score(source, forced, state);
                ChangeTask(step, source.Ship.Id, state, score, P3AiTargetSource.ForcedAttack, P3AiTargetReason.DirectOrder);
                return true;
            }

            if (state.ActiveOrder.IsIndependentMovement)
                return ChangeTask(step, source.Ship.Id, state, default, P3AiTargetSource.None, P3AiTargetReason.OrderCleared);

            var order = state.ActiveOrder;
            bool protecting = order.Kind == P3OrderKind.Protect;
            var zone = ProtectZone(order);
            bool valid = Contact(state.Task.Target, out var current) && Eligible(state.Side, current, protecting, zone);
            bool cleared = state.Task.Source == P3AiTargetSource.ForcedAttack;
            bool lost = state.Task.Target.IsValid && !valid;
            if (lost)
                ChangeTask(step, source.Ship.Id, state, default, P3AiTargetSource.None, P3AiTargetReason.Invalid);

            bool search = !valid && (searchDue || lost && zone.HasValue) || cleared || orderChanged;
            bool recheck = valid && reassessDue && !state.Retreating && state.Profile.Behavior == P3AiBehavior.Positional;
            if (!search && !recheck)
                return lost;

            long started = Clock.GetTimestamp();
            if (search)
                metrics.Searches++;
            else
                metrics.Reassessments++;
            updatesThisTick++;
            Candidate best = default;
            foreach (var target in contacts)
            {
                if (!Eligible(state.Side, target, protecting, zone))
                    continue;
                metrics.StrategicCandidates++;
                var score = Score(source, target, state);
                if (Better(score, best))
                    best = score;
            }

            bool changed = false;
            if (search || ShouldSwitch(best, Score(source, current, state), state.Profile.Hysteresis))
            {
                var reason = cleared ? P3AiTargetReason.OrderCleared : search ? P3AiTargetReason.Search : P3AiTargetReason.Reassessment;
                changed = ChangeTask(step, source.Ship.Id, state, best,
                    best.Id.IsValid ? P3AiTargetSource.Automatic : P3AiTargetSource.None, reason);
            }
            metrics.SearchTime += Clock.GetTimestamp() - started;
            return changed || lost;
        }

        private bool ChangeTask(int step, InstanceId source, P3AiState state, Candidate next,
            P3AiTargetSource origin, P3AiTargetReason reason)
        {
            var previous = state.Task;
            if (previous.Target == next.Id && previous.Source == origin)
                return false;
            state.Task = new P3AiTask(next.Id, origin);
            state.LastTargetReason = reason;
            state.Concentration = next.Concentration;

            if (previous.Target != next.Id)
            {
                long started = Clock.GetTimestamp();
                if (previous.Target.IsValid && Contact(previous.Target, out var old) && old.Ship.Side != state.Side)
                {
                    AssignmentCount--;
                    if (ratings.TryGetValue(source, out double own))
                    {
                        var key = (previous.Target, state.Side);
                        double total = AssignedTo(key.Item1, key.Item2);
                        assigned[key] = double.IsPositiveInfinity(total) ? RelativeOccupancy(key, source, 1) :
                            Math.Max(0, total - own);
                    }
                }
                if (next.Id.IsValid)
                {
                    AssignmentCount++;
                    if (ratings.TryGetValue(source, out double own))
                        assigned[(next.Id, state.Side)] = AssignedTo(next.Id, state.Side) + own;
                }
                metrics.RatingTime += Clock.GetTimestamp() - started;
            }
            targetEvents.Add(new P3AiTargetEvent(step, source, previous.Target, state,
                Contact(next.Id, out var contact) ? contact.Category : null, next.Id.IsValid ? next.Distance : null));
            metrics.TargetChanges++;
            return true;
        }

        private void UpdateResources(int step, InstanceId carrier, in P3AiContact contact, P3AiState state)
        {
            long started = Clock.GetTimestamp();
            metrics.ResourceChecks++;
            updatesThisTick++;
            state.CheckResources = false;
            state.ManualObserved = state.Battery.Piloted;
            var ship = contact.Ship;
            state.ShieldRatio = ship.Stats.MaxShield > 0 ? (double)ship.Resources.Shield / ship.Stats.MaxShield : null;
            state.EnergyRatio = ship.Stats.EnergyCapacityJoules > 0
                ? ship.Resources.EnergyJoules / ship.Stats.EnergyCapacityJoules : null;
            var previous = state.Mode;
            var reason = state.RetreatReason;
            var thresholds = state.Profile.Thresholds;
            if (state.ManualObserved)
                state.Mode = P3AiMode.ManualOverride;
            else if (state.Side == ShipSide.Player)
            {
                var low = P3AiRetreatReason.None;
                if (state.ShieldRatio <= thresholds.ShieldExit)
                    low |= P3AiRetreatReason.Shield;
                if (state.EnergyRatio <= thresholds.EnergyExit)
                    low |= P3AiRetreatReason.Energy;

                if (!state.Retreating && low != P3AiRetreatReason.None)
                {
                    state.Retreating = true;
                    state.RetreatStarted = step;
                    state.SavedTask = state.Task;
                }
                if (state.Retreating && low != P3AiRetreatReason.None)
                    state.RetreatReason = low;
                reason = state.RetreatReason;
                if (state.Retreating && RecoveryReached(state.ShieldRatio, thresholds.ShieldReturn) &&
                    RecoveryReached(state.EnergyRatio, thresholds.EnergyReturn))
                {
                    state.Retreating = false;
                    state.RetreatReason = P3AiRetreatReason.None;
                    state.RetreatStarted = null;
                }
                state.Mode = state.Retreating ? P3AiMode.Retreat : P3AiMode.Combat;
            }
            else
                state.Mode = P3AiMode.Combat;

            if (previous != state.Mode)
            {
                FleetGroups?.ScheduleDutyChange(carrier);
                resourceEvents.Add(new P3AiResourceEvent(step, carrier, previous, state, reason));
                metrics.ResourceTransitions++;
            }
            metrics.ResourceTime += Clock.GetTimestamp() - started;
        }

        private static bool RecoveryReached(double? ratio, double threshold) => !ratio.HasValue || ratio.Value >= threshold;

        private void UpdateIntent(in P3AiContact source, P3AiState state)
        {
            long started = Clock.GetTimestamp();
            state.RetreatDirection = state.Mode == P3AiMode.Retreat
                ? geometry.Retreat(source, contacts, state.Profile) : Vector3.zero;
            state.PreferredOrientation = state.Class >= FleetHullClass.U &&
                state.Loadout.Calibre is { } calibre && Contact(state.Task.Target, out var target)
                ? P3AiGeometry.PreferredOrientation(source, target.Ship.Kinematics.Position, state.Battery, calibre)
                : null;
            metrics.IntentTime += Clock.GetTimestamp() - started;
        }

        internal void UpdateLocal(int step)
        {
            if (states.Count == 0)
                return;

            long started = Clock.GetTimestamp();
            foreach (var (id, state) in states)
            {
                if (step < state.NextLocal || !Contact(new InstanceId(id), out var source))
                    continue;
                state.NextLocal = step + (long)WeaponBattery.UpdateTicks;
                updatesThisTick++;
                foreach (var mount in state.Battery.Mounts)
                {
                    if (mount.HasAction)
                        continue;

                    var best = default(InstanceId);
                    if (mount.EquippedWeapon is { } weapon)
                    {
                        metrics.LocalRequests++;
                        best = ChooseLocal(source, state, mount, weapon.Model.Calibre);
                    }
                    mount.TrackAiTarget = true;
                    mount.LockedTarget = best;
                    mount.RepeatAutomatic = best.IsValid && state.Battery.AllowedOrigin(mount) == ShotOrigin.Automatic;
                }
            }
            metrics.LastLocalTime = Clock.GetTimestamp() - started;
            metrics.LocalTime += metrics.LastLocalTime;
            metrics.MaximumUpdatesPerTick = Math.Max(metrics.MaximumUpdatesPerTick, updatesThisTick);
        }

        private InstanceId ChooseLocal(in P3AiContact source, P3AiState state, P3Mount mount, InstallationCalibre calibre)
        {
            var order = state.ActiveOrder;
            bool protecting = order.Kind == P3OrderKind.Protect;
            var zone = ProtectZone(order);
            var localSource = source;
            bool CanAim(in P3AiContact target) => P3AiGeometry.AvailableBarrels(localSource, target.Ship.Kinematics.Position,
                mount, localSource.Ship.Kinematics.Orientation, respectRange: true) == mount.EquippedCount;
            if ((state.Task.Source == P3AiTargetSource.ForcedAttack || state.Loadout.Calibre == calibre) &&
                Contact(state.Task.Target, out var main) && Eligible(state.Side, main, protecting, zone))
            {
                metrics.LocalCandidates++;
                if (CanAim(main))
                    return main.Ship.Id;
            }

            Candidate best = default;
            foreach (var target in contacts)
            {
                if (!Eligible(state.Side, target, protecting, zone))
                    continue;
                metrics.LocalCandidates++;
                var next = new Candidate(target.Ship.Id, P3AiProfile.CalibrePriority(target.Category, calibre),
                    P3AiGeometry.Distance(source.Ship.Kinematics.Position, target.Ship.Kinematics.Position),
                    P3AiConcentration.NotApplicable);
                if (Better(next, best) && CanAim(target))
                    best = next;
            }
            return best.Id;
        }

        private void OnDestroyed(CombatDamage dead)
        {
            var id = dead.After.Id;
            bool removedAi = states.Remove(id.Value);
            bool assignedAttack = false, switchedOrder = false;
            foreach (var (key, state) in states)
            {
                if (state.ActiveOrder.Target == id &&
                    combat.TryGetAiContact(new InstanceId(key), out var source))
                {
                    ResolveOrder(dead.Step, source, state, allowArrival: false);
                    switchedOrder = true;
                }
                if (state.Task.Target == id)
                {
                    assignedAttack = true;
                    ChangeTask(dead.Step, new InstanceId(key), state, default, P3AiTargetSource.None, P3AiTargetReason.Destroyed);
                    state.PreferredOrientation = null;
                }
            }
            if (removedAi || assignedAttack || switchedOrder)
            {
                combat.CaptureAiContacts(contacts);
                contactIndex.Clear();
                for (int i = 0; i < contacts.Count; i++)
                    contactIndex.Add(contacts[i].Ship.Id, i);
                BuildAssignments();
            }
            if (switchedOrder)
                foreach (var (key, state) in states)
                    if (state.OrderChanged && state.ActiveOrder.Id != 0 && Contact(new InstanceId(key), out var source))
                    {
                        UpdateMain(dead.Step, source, state, searchDue: false, reassessDue: false);
                        UpdateIntent(source, state);
                    }
        }

        private void Publish()
        {
            foreach (var item in targetEvents)
                TargetChanged?.Invoke(item);
            foreach (var item in resourceEvents)
                ResourceChanged?.Invoke(item);
            targetEvents.Clear();
            resourceEvents.Clear();
            PublishOrders();
        }

        private void Reset()
        {
            foreach (var state in states.Values)
                foreach (var mount in state.Battery.Mounts)
                {
                    mount.TrackAiTarget = false;
                    mount.RepeatAutomatic = false;
                    mount.LockedTarget = default;
                }
            states.Clear();
            assigned.Clear();
            ratings.Clear();
            contacts.Clear();
            contactIndex.Clear();
            targetEvents.Clear();
            resourceEvents.Clear();
            AssignmentCount = 0;
            metrics = default;
            ResetOrders();
        }

        public void Dispose()
        {
            FleetGroups?.Dispose();
            combat.Destroyed -= OnDestroyed;
            combat.StepCompleted -= Publish;
            combat.RunReset -= Reset;
            Reset();
        }
    }
}
