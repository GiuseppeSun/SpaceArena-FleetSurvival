using System;
using System.Collections.Generic;
using System.Diagnostics;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct P3ManeuverSnapshot
    {
        internal readonly InstanceId Carrier, Target, Obstacle, Threat;
        internal readonly DefinitionId Profile;
        internal readonly P3AiBehavior Behavior;
        internal readonly P3AiMode Mode;
        internal readonly P3AttackPhase Phase;
        internal readonly P3MotionPriority Priority;
        internal readonly P3MotionReason Reason;
        internal readonly P3MotionIntent Tactical, Applied;
        internal readonly P3Order Order;
        internal readonly Vector3 OrbitNormal, Pass, PassSide, BypassSide, RandomSide;
        internal readonly int OrbitSign, NextOrbitChange, Cycles, PhaseSince, NextPlan, BypassUntil, RandomUntil;
        internal readonly float Range, Distance, ExitDistance, ExitBudget, ContactTime, ThreatTime;
        internal readonly bool OrbitActive, RangeUnreachable, EvasionActive, BoundaryActive;
        internal readonly uint Random;

        internal P3ManeuverSnapshot(P3ManeuverState state)
        {
            Carrier = state.Carrier;
            Target = state.Target;
            Obstacle = state.Obstacle;
            Threat = state.Threat;
            Profile = state.Profile;
            Behavior = state.Behavior;
            Mode = state.Mode;
            Phase = state.Phase;
            Priority = state.Priority;
            Reason = state.Reason;
            Tactical = state.Tactical;
            Applied = state.Applied;
            Order = state.Order;
            OrbitNormal = state.OrbitNormal;
            Pass = state.Pass;
            PassSide = state.PassSide;
            BypassSide = state.BypassSide;
            RandomSide = state.RandomSide;
            OrbitSign = state.OrbitSign;
            NextOrbitChange = state.NextOrbitChange;
            Cycles = state.Cycles;
            PhaseSince = state.PhaseSince;
            NextPlan = state.NextPlan;
            BypassUntil = state.BypassUntil;
            RandomUntil = state.RandomUntil;
            Range = state.Range;
            Distance = state.Distance;
            ExitDistance = state.ExitDistance;
            ExitBudget = state.ExitBudget;
            ContactTime = state.ContactTime;
            ThreatTime = state.ThreatTime;
            OrbitActive = state.OrbitActive;
            RangeUnreachable = state.RangeUnreachable;
            EvasionActive = state.EvasionActive;
            BoundaryActive = state.BoundaryActive;
            Random = state.Random;
        }
    }

    internal readonly struct P3ManeuverEvent
    {
        internal readonly int Tick;
        internal readonly P3ManeuverSnapshot Before, After;
        internal readonly Vector3 Position, Velocity;

        internal P3ManeuverEvent(int tick, in P3ManeuverSnapshot before, in P3ManeuverSnapshot after,
            in ShipKinematics pose)
        {
            Tick = tick;
            Before = before;
            After = after;
            Position = pose.Position;
            Velocity = pose.LinearVelocity;
        }
    }

    internal sealed class P3ManeuverRun : IDisposable
    {
        internal const int PlanTicks = 5;
        private readonly CombatRun combat;
        private readonly P3AiRun ai;
        private readonly ProjectileRun flights;
        private readonly int seed;
        private readonly bool stagger, evasion, exhaustive;
        private readonly float arena;
        private readonly Dictionary<InstanceId, P3ManeuverState> states = new();
        private readonly List<P3AiContact> contacts = new();
        private readonly List<P3NavigationHull> bodies = new();
        private readonly Dictionary<InstanceId, int> bodyIndices = new();
        private readonly List<InstanceId> removed = new();
        private readonly P3ManeuverNavigation navigation = new();
        private readonly P3ManeuverThreats threats = new();
        private P3ManeuverMetrics metrics;
        private long controllerTime;

        internal P3ManeuverMetrics Metrics => metrics;
        internal int Count => states.Count;
        internal event Action<P3ManeuverEvent> Changed;

        [Serializable]
        internal sealed class SavedIntent
        {
            public Vector3 Velocity;
            public Quaternion Heading;
            public bool Brake, HasHeading;

            internal static SavedIntent Capture(P3MotionIntent intent) => new()
            {
                Velocity = intent.Velocity, Heading = intent.Heading.GetValueOrDefault(),
                Brake = intent.Brake, HasHeading = intent.Heading.HasValue
            };

            internal P3MotionIntent Build() => new(Velocity, HasHeading ? Heading : null, Brake);
        }

        [Serializable]
        internal sealed class SavedMotion
        {
            public long Target, Obstacle, Threat, Order;
            public string Profile;
            public P3AiBehavior Behavior;
            public P3AiMode Mode;
            public P3AttackPhase Phase;
            public P3MotionPriority Priority;
            public P3MotionReason Reason;
            public SavedIntent Tactical, Applied;
            public Vector3 Pass, PassSide, OrbitNormal, BypassSide, RandomSide;
            public int OrbitSign, NextOrbitChange, NextPlan, BypassUntil, RandomUntil, Cycles, PhaseSince;
            public float Distance, Range, ExitDistance, ExitBudget, ContactTime, ThreatTime, DesiredGap, SurfaceGap;
            public bool OrbitActive, RangeUnreachable, EvasionActive, BoundaryActive, ProtectEngaged;
            public uint Random;
        }

        internal SavedMotion CaptureForSave(InstanceId id)
        {
            if (!states.TryGetValue(id, out var s)) return null;
            return new SavedMotion
            {
                Target = s.Target.Value, Obstacle = s.Obstacle.Value, Threat = s.Threat.Value, Order = s.Order.Id,
                Profile = s.Profile.Value, Behavior = s.Behavior, Mode = s.Mode, Phase = s.Phase,
                Priority = s.Priority, Reason = s.Reason, Tactical = SavedIntent.Capture(s.Tactical),
                Applied = SavedIntent.Capture(s.Applied), Pass = s.Pass, PassSide = s.PassSide,
                OrbitNormal = s.OrbitNormal, BypassSide = s.BypassSide, RandomSide = s.RandomSide,
                OrbitSign = s.OrbitSign, NextOrbitChange = s.NextOrbitChange, NextPlan = s.NextPlan,
                BypassUntil = s.BypassUntil, RandomUntil = s.RandomUntil, Cycles = s.Cycles, PhaseSince = s.PhaseSince,
                Distance = s.Distance, Range = s.Range, ExitDistance = s.ExitDistance, ExitBudget = s.ExitBudget,
                ContactTime = float.IsFinite(s.ContactTime) ? s.ContactTime : -1,
                ThreatTime = float.IsFinite(s.ThreatTime) ? s.ThreatTime : -1,
                DesiredGap = s.DesiredGap, SurfaceGap = s.SurfaceGap, OrbitActive = s.OrbitActive,
                RangeUnreachable = s.RangeUnreachable, EvasionActive = s.EvasionActive,
                BoundaryActive = s.BoundaryActive, ProtectEngaged = s.ProtectEngaged, Random = s.Random
            };
        }

        internal void RestoreFromSave(InstanceId id, SavedMotion s, Func<long, bool> living, HashSet<long> projectiles)
        {
            if (s == null) return;
            if (s.Random == 0 || s.Applied == null || s.Tactical == null || s.Cycles < 0 ||
                !ai.TryGetMotionContext(id, out var behavior, out _, out _, out var order) ||
                !Enum.IsDefined(typeof(P3AttackPhase), s.Phase) || !Enum.IsDefined(typeof(P3MotionPriority), s.Priority))
                throw new ArgumentException("Invalid maneuver state.");
            var state = new P3ManeuverState(id, seed) { Random = s.Random };
            if (s.Mode == P3AiMode.ManualOverride || s.Order != order.Id || s.Behavior != behavior)
            {
                state.Restart(combat.Movement.StepNumber, P3MotionReason.Resume);
                states.Add(id, state);
                return;
            }
            state.Profile = new DefinitionId(s.Profile);
            state.Behavior = s.Behavior;
            state.Mode = s.Mode;
            state.Phase = s.Phase;
            state.Priority = s.Priority;
            state.Reason = s.Reason;
            state.Order = order;
            state.Target = living(s.Target) ? new InstanceId(s.Target) : default;
            state.Obstacle = living(s.Obstacle) ? new InstanceId(s.Obstacle) : default;
            state.Threat = projectiles.Contains(s.Threat) ? new InstanceId(s.Threat) : default;
            bool missing = s.Target != state.Target.Value || s.Obstacle != state.Obstacle.Value ||
                s.Threat != state.Threat.Value;
            state.Applied = missing ? P3MotionIntent.Stop() : s.Applied.Build();
            state.Tactical = s.Tactical.Build();
            state.Pass = s.Pass;
            state.PassSide = s.PassSide;
            state.OrbitNormal = s.OrbitNormal;
            state.BypassSide = s.BypassSide;
            state.RandomSide = s.RandomSide;
            state.OrbitSign = s.OrbitSign;
            state.NextOrbitChange = s.NextOrbitChange;
            state.NextPlan = missing ? combat.Movement.StepNumber : s.NextPlan;
            state.BypassUntil = s.BypassUntil;
            state.RandomUntil = s.RandomUntil;
            state.Cycles = s.Cycles;
            state.PhaseSince = s.PhaseSince;
            state.Distance = s.Distance;
            state.Range = s.Range;
            state.ExitDistance = s.ExitDistance;
            state.ExitBudget = s.ExitBudget;
            state.ContactTime = s.ContactTime < 0 ? float.PositiveInfinity : s.ContactTime;
            state.ThreatTime = s.ThreatTime < 0 ? float.PositiveInfinity : s.ThreatTime;
            state.DesiredGap = s.DesiredGap;
            state.SurfaceGap = s.SurfaceGap;
            state.OrbitActive = s.OrbitActive;
            state.RangeUnreachable = s.RangeUnreachable;
            state.EvasionActive = s.EvasionActive && state.Threat.IsValid;
            state.BoundaryActive = s.BoundaryActive;
            state.ProtectEngaged = s.ProtectEngaged;
            states.Add(id, state);
        }

        internal P3ManeuverRun(CombatRun combat, P3AiRun ai, ProjectileRun flights,
            int seed, bool stagger, bool evasion, bool exhaustive)
        {
            this.combat = combat;
            this.ai = ai;
            this.flights = flights;
            this.seed = seed;
            this.stagger = stagger;
            this.evasion = evasion;
            this.exhaustive = exhaustive;
            arena = (float)flights.ArenaRadius;
            combat.StepStarting += Apply;
            combat.StepCompleted += Prepare;
            combat.Destroyed += Remove;
            combat.RunReset += Reset;
        }

        internal bool TryCapture(InstanceId carrier, out P3ManeuverSnapshot snapshot)
        {
            if (states.TryGetValue(carrier, out var state))
            {
                snapshot = new P3ManeuverSnapshot(state);
                return true;
            }
            snapshot = default;
            return false;
        }

        internal void CopyThreatPath(in P3ManeuverSnapshot state, List<Vector3> destination) =>
            threats.CopyPath(state.Threat, state.ThreatTime, destination);

        internal void PrepareReleasedPilot(InstanceId carrier, int tick)
        {
            if (!bodyIndices.TryGetValue(carrier, out int index) || !ai.TryGetIntent(carrier, out var intent) ||
                !ai.TryGetMotionContext(carrier, out var behavior, out var retreat, out bool manual, out _) || manual)
                return;
            Update(bodies[index], intent, behavior, retreat, manual, tick);
        }

        private void Apply(int tick)
        {
            long start = Stopwatch.GetTimestamp();
            foreach (var state in states.Values)
            {
                var id = state.Carrier;
                if (!ai.TryGetMotionContext(id, out var behavior, out _, out bool manual, out var order) || manual ||
                    !combat.TryGetLivingP3Target(id, out var snapshot))
                    continue;
                bool stale = state.Priority == P3MotionPriority.Tactical && order != state.Order;
                var desired = state.Mode != P3AiMode.ManualOverride && state.Behavior == behavior && !stale
                    ? state.Applied : P3MotionIntent.Stop();
                combat.ApplyManeuverCommand(id, P3ManeuverFlight.Command(desired, snapshot));
            }
            controllerTime = Stopwatch.GetTimestamp() - start;
            metrics.ControllerTime += controllerTime;
        }

        private void Prepare()
        {
            long start = Stopwatch.GetTimestamp();
            int tick = combat.Movement.StepNumber;
            metrics.PlannedThisTick = metrics.Active = 0;
            combat.CaptureAiContacts(contacts);
            bodies.Clear();
            bodyIndices.Clear();
            foreach (var contact in contacts)
            {
                bodyIndices.Add(contact.Ship.Id, bodies.Count);
                bodies.Add(new P3NavigationHull(contact));
            }
            navigation.Build(bodies, ref metrics);
            if (evasion)
                threats.Build(flights, bodies, bodyIndices, ref metrics);

            foreach (var body in bodies)
                if (body.Class != P3ModuleCarrier.Base && ai.TryGetIntent(body.Id, out var intent) &&
                    ai.TryGetMotionContext(body.Id, out var profile, out var retreat, out bool manual, out _))
                    Update(body, intent, profile, retreat, manual, tick);

            foreach (var entry in states)
                if (!bodyIndices.ContainsKey(entry.Key))
                    removed.Add(entry.Key);
            foreach (var id in removed)
                states.Remove(id);
            removed.Clear();
            metrics.PeakPlans = Math.Max(metrics.PeakPlans, metrics.PlannedThisTick);
            metrics.LastTickTime = Stopwatch.GetTimestamp() - start + controllerTime;
        }

        private void Update(in P3NavigationHull body, in P3AiIntent aiIntent, P3AiBehavior behavior,
            P3AiRetreatReason retreat, bool manual, int tick)
        {
            bool added = !states.TryGetValue(body.Id, out var state);
            if (added)
            {
                state = new P3ManeuverState(body.Id, seed);
                states.Add(body.Id, state);
            }

            var target = bodyIndices.TryGetValue(aiIntent.Target, out int index) ? bodies[index] : (P3NavigationHull?)null;
            var targetId = target.HasValue ? aiIntent.Target : default;
            var anchor = aiIntent.Order.Kind is P3OrderKind.Follow or P3OrderKind.Protect &&
                bodyIndices.TryGetValue(aiIntent.Order.Target, out int anchorIndex) ? bodies[anchorIndex] : (P3NavigationHull?)null;
            var mode = manual ? P3AiMode.ManualOverride : aiIntent.Mode;
            bool targetChanged = state.Target != targetId;
            bool automaticCombat = state.Order.Id == 0 && aiIntent.Order.Id == 0;
            // The original C2 transition applies to default targeting, including during retreat.
            bool controllerReset = added || state.Profile != aiIntent.Profile || state.Behavior != behavior ||
                state.Mode != mode || automaticCombat && targetChanged;
            bool taskReset = state.Order != aiIntent.Order || targetChanged;
            bool reset = controllerReset || taskReset && mode == P3AiMode.Combat;
            bool plan = tick >= state.NextPlan || reset || state.Threat.IsValid && !threats.Active(state.Threat) ||
                state.Obstacle.IsValid && !bodyIndices.ContainsKey(state.Obstacle);
            if (!plan || !reset && manual)
            {
                if (state.Priority != P3MotionPriority.Manual)
                    metrics.Active++;
                return;
            }
            var before = new P3ManeuverSnapshot(state);
            if (reset)
            {
                var reason = P3MotionReason.Assigned;
                if (mode == P3AiMode.ManualOverride)
                    reason = P3MotionReason.Manual;
                else if (state.Mode != P3AiMode.Combat && mode == P3AiMode.Combat)
                    reason = P3MotionReason.Resume;
                if (controllerReset)
                    state.Restart(tick, reason);
                else
                    state.RestartTactics(tick, reason);
                state.Profile = aiIntent.Profile;
                state.Behavior = behavior;
                state.Mode = mode;
            }
            state.Target = targetId;
            state.Order = aiIntent.Order;
            if (manual)
            {
                state.Priority = P3MotionPriority.Manual;
                UpdateOrderStatus(body, state);
                Publish(tick, before, state, body.Pose);
                return;
            }

            int phase = stagger ? (int)(body.Id.Value % PlanTicks) : 0;
            state.NextPlan = tick + PlanTicks - (tick + PlanTicks - phase) % PlanTicks;
            long start = Stopwatch.GetTimestamp();
            var groups = ai.FleetGroups;
            P3FormationIntent? formation = groups != null && groups.TryFormation(body.Id, aiIntent.Order, out var slot)
                ? slot : null;
            state.Tactical = P3ManeuverTactics.Plan(state, body, target, aiIntent, retreat, tick, arena, anchor, formation);
            if (groups != null)
                state.Tactical = groups.LimitLeader(body, state.Tactical);
            metrics.PlanTime += Stopwatch.GetTimestamp() - start;
            navigation.Find(body, exhaustive, ref metrics);
            var planned = evasion && behavior == P3AiBehavior.Positional
                ? threats.Resolve(state, body, state.Tactical, navigation, exhaustive, ref metrics) : state.Tactical;
            state.Applied = navigation.Resolve(state, body, planned, tick, arena, ref metrics);
            metrics.Plans++;
            metrics.PlannedThisTick++;
            metrics.Active++;
            if (state.Threat.IsValid && before.Threat != state.Threat)
                metrics.DetectedThreats++;
            if (!before.EvasionActive && state.EvasionActive)
                metrics.Evasions++;
            if (!before.Obstacle.IsValid && state.Obstacle.IsValid)
                metrics.Avoidances++;
            UpdateOrderStatus(body, state);
            Publish(tick, before, state, body.Pose);
        }

        private void UpdateOrderStatus(in P3NavigationHull body, P3ManeuverState state)
        {
            if (state.Order.Id == 0)
                return;
            var suppression = state.Priority switch
            {
                P3MotionPriority.Manual => P3OrderSuppression.Manual,
                P3MotionPriority.Navigation => P3OrderSuppression.Navigation,
                P3MotionPriority.Evasion => P3OrderSuppression.Evasion,
                P3MotionPriority.Retreat => P3OrderSuppression.Retreat,
                _ => P3OrderSuppression.None
            };
            float distance = state.Order.Kind == P3OrderKind.MoveTo
                ? Vector3.Distance(body.Pose.Position, state.Order.Point) : state.Distance;
            ai.SetOrderMotion(body.Id, new P3OrderMotionStatus(state.Order, suppression, distance,
                body.Pose.LinearVelocity.magnitude, state.DesiredGap, state.SurfaceGap,
                state.RangeUnreachable || state.Obstacle.IsValid || state.BoundaryActive, state.ProtectEngaged));
        }

        private void Publish(int tick, in P3ManeuverSnapshot before, P3ManeuverState state, in ShipKinematics pose)
        {
            if (Changed != null && (before.Phase != state.Phase || before.Mode != state.Mode || before.Profile != state.Profile ||
                before.Target != state.Target || before.Order != state.Order || before.Priority != state.Priority || before.Obstacle != state.Obstacle ||
                before.OrbitSign != state.OrbitSign || before.OrbitActive != state.OrbitActive || before.Threat != state.Threat ||
                before.EvasionActive != state.EvasionActive || before.BoundaryActive != state.BoundaryActive ||
                before.EvasionActive && state.EvasionActive && Vector3.Dot(before.Applied.Velocity, state.Applied.Velocity) < 0))
                Changed.Invoke(new P3ManeuverEvent(tick, before, new P3ManeuverSnapshot(state), pose));
        }

        private void Remove(CombatDamage fact) => states.Remove(fact.After.Id);

        private void Reset()
        {
            states.Clear();
            contacts.Clear();
            bodies.Clear();
            bodyIndices.Clear();
            metrics = default;
            controllerTime = 0;
        }

        public void Dispose()
        {
            combat.StepStarting -= Apply;
            combat.StepCompleted -= Prepare;
            combat.Destroyed -= Remove;
            combat.RunReset -= Reset;
            Reset();
        }
    }
}
