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

        private void Apply(int tick)
        {
            long start = Stopwatch.GetTimestamp();
            foreach (var state in states.Values)
            {
                var id = state.Carrier;
                if (!ai.TryGetMotionContext(id, out var behavior, out _, out bool manual) || manual ||
                    !combat.TryGetLivingP3Target(id, out var snapshot))
                    continue;
                var desired = state.Mode != P3AiMode.ManualOverride && state.Behavior == behavior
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
                    ai.TryGetMotionContext(body.Id, out var profile, out var retreat, out bool manual))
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
            var mode = manual ? P3AiMode.ManualOverride : aiIntent.Mode;
            bool reset = added || state.Profile != aiIntent.Profile || state.Behavior != behavior ||
                state.Target != targetId || state.Mode != mode;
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
                state.Restart(tick, reason);
                state.Profile = aiIntent.Profile;
                state.Behavior = behavior;
                state.Mode = mode;
                state.Target = targetId;
            }
            if (manual)
            {
                state.Priority = P3MotionPriority.Manual;
                Publish(tick, before, state, body.Pose);
                return;
            }

            int phase = stagger ? (int)(body.Id.Value % PlanTicks) : 0;
            state.NextPlan = tick + PlanTicks - (tick + PlanTicks - phase) % PlanTicks;
            long start = Stopwatch.GetTimestamp();
            state.Tactical = P3ManeuverTactics.Plan(state, body, target, aiIntent, retreat, tick, arena);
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
            Publish(tick, before, state, body.Pose);
        }

        private void Publish(int tick, in P3ManeuverSnapshot before, P3ManeuverState state, in ShipKinematics pose)
        {
            if (Changed != null && (before.Phase != state.Phase || before.Mode != state.Mode || before.Profile != state.Profile ||
                before.Target != state.Target || before.Priority != state.Priority || before.Obstacle != state.Obstacle ||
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
