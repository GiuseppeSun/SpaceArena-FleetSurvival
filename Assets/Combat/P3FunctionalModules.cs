using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal readonly struct P3ModuleSnapshot
    {
        internal readonly InstanceId Id, Carrier, RepairTarget;
        internal readonly P3ModuleModel Model;
        internal readonly int Charges;
        internal readonly double RechargeElapsed;
        internal readonly bool Active;

        internal P3ModuleSnapshot(InstanceId id, InstanceId carrier, P3ModuleModel model, int charges,
            double rechargeElapsed, InstanceId repairTarget, bool active)
        {
            Id = id;
            Carrier = carrier;
            Model = model;
            Charges = charges;
            RechargeElapsed = rechargeElapsed;
            RepairTarget = active ? repairTarget : default;
            Active = active;
        }
    }

    internal readonly struct P3PointDefenseEvent
    {
        internal readonly int Step, ChargesBefore, ChargesAfter;
        internal readonly InstanceId Carrier, Module, Ordnance;
        internal readonly GuidedFamily Family;
        internal readonly InstallationCalibre Calibre;
        internal readonly double3 Origin, Position;
        internal readonly float NominalDamage, HPBefore, HPAfter;
        internal float ActualDamage => HPBefore - HPAfter;
        internal bool Destroyed => HPAfter == 0;

        internal P3PointDefenseEvent(int step, InstanceId carrier, InstanceId module, in GuidedSnapshot target,
            double3 origin, float nominalDamage, int chargesAfter)
        {
            Step = step;
            Carrier = carrier;
            Module = module;
            Ordnance = target.Id;
            Family = target.Launch.Parameters.Family;
            Calibre = (InstallationCalibre)target.Launch.Calibre;
            Origin = origin;
            Position = target.Position;
            NominalDamage = nominalDamage;
            HPBefore = target.HP;
            HPAfter = Math.Max(0, target.HP - nominalDamage);
            ChargesBefore = chargesAfter + 1;
            ChargesAfter = chargesAfter;
        }
    }

    internal readonly struct P3RepairEvent
    {
        internal readonly int Step;
        internal readonly InstanceId Carrier, Module, Target;
        internal readonly double3 Origin, ClosestPoint;
        internal readonly double Distance, HPPerSecond, Requested, HullBefore, HullAfter;
        internal double Actual => HullAfter - HullBefore;

        internal P3RepairEvent(int step, InstanceId carrier, InstanceId module, InstanceId target,
            double3 origin, double3 closestPoint, double distance, double hpPerSecond, double requested,
            double hullBefore, double hullAfter)
        {
            Step = step;
            Carrier = carrier;
            Module = module;
            Target = target;
            Origin = origin;
            ClosestPoint = closestPoint;
            Distance = distance;
            HPPerSecond = hpPerSecond;
            Requested = requested;
            HullBefore = hullBefore;
            HullAfter = hullAfter;
        }
    }

    internal struct P3ModuleMetrics
    {
        internal long DefenseQueries, DefenseCandidates, Pulses, Intercepted, RepairQueries, RepairCandidates, Repairs;
        internal long DefenseSearchTime, DefenseApplyTime, RepairSearchTime, RepairApplyTime;
        internal double RepairedHP;
    }

    internal sealed class P3FunctionalModules : IDisposable
    {
        internal const int UpdateTicks = 5;
        internal const double SecondsPerTick = UpdateTicks * MovementSimulation.StepSeconds;

        private sealed class Installed
        {
            internal readonly InstanceId Id, Carrier;
            internal readonly P3ModuleModel Model;
            internal int Charges;
            internal InstanceId RepairTarget;
            internal int rechargeStart, lastRecoveryStep;
            internal long restoredInSequence;
            internal double ChargeProgress => RechargeElapsed(lastRecoveryStep);

            internal Installed(InstanceId id, InstanceId carrier, P3ModuleModel model)
            {
                Id = id;
                Carrier = carrier;
                Model = model;
                Charges = model.Stats.MaxCharges;
            }

            private double RechargeElapsed(int step) => Charges == Model.Stats.MaxCharges ? 0 :
                Math.Max(0, (step - rechargeStart) * MovementSimulation.StepSeconds -
                            restoredInSequence * Model.Stats.RechargeSeconds);

            internal void Recover(int step)
            {
                lastRecoveryStep = step;
                int missing = Model.Stats.MaxCharges - Charges;
                if (missing == 0)
                    return;
                double remaining = RechargeElapsed(step);
                double intervals = Math.Floor(remaining / Model.Stats.RechargeSeconds + 1e-10);
                int restored = (int)Math.Min(missing, intervals);
                Charges += restored;
                restoredInSequence += restored;
            }

            internal void Spend(int step)
            {
                if (Charges == Model.Stats.MaxCharges)
                {
                    rechargeStart = step;
                    restoredInSequence = 0;
                }
                Charges--;
            }
        }

        private readonly CombatRun combat;
        private readonly P3WeaponRun weapons;
        private readonly List<Installed> installed = new();
        private readonly List<GuidedSnapshot> guided = new();
        private readonly List<P3PointDefenseEvent> pulses = new();
        private readonly List<P3RepairEvent> repairs = new();

        internal int Count => installed.Count;
        internal bool Measure { get; set; }
        internal P3ModuleMetrics Metrics { get; private set; }
        internal event Action<P3PointDefenseEvent> Interception;
        internal event Action<P3RepairEvent> RepairApplied;

        internal P3FunctionalModules(CombatRun combat, P3WeaponRun weapons)
        {
            this.combat = combat;
            this.weapons = weapons;
            combat.RunReset += Reset;
        }

        internal bool TryEquip(InstanceId carrier, P3ModuleModel model, out InstanceId id)
            => weapons.Equipment.TryAutoEquip(carrier, model, out id);

        internal bool Remove(InstanceId id)
        {
            int index = installed.FindIndex(module => module.Id == id);
            return index >= 0 && weapons.Equipment.Remove(installed[index].Carrier, id);
        }

        internal void SyncCarrier(InstanceId carrier, IReadOnlyList<P3EquipmentPlacement> placements)
        {
            var retained = new HashSet<InstanceId>();
            foreach (var placement in placements)
            {
                var model = placement.Model.Functional;
                if (model == null)
                    continue;
                retained.Add(placement.Id);
                if (!installed.Exists(module => module.Id == placement.Id))
                    installed.Add(new Installed(placement.Id, carrier, model));
            }
            installed.RemoveAll(module => module.Carrier == carrier && !retained.Contains(module.Id));
            installed.Sort((first, second) => first.Carrier != second.Carrier
                ? first.Carrier.Value.CompareTo(second.Carrier.Value) : first.Id.Value.CompareTo(second.Id.Value));
        }

        [Serializable] internal sealed class Timer
        {
            public long Target, Sequence;
            public int Start, Last, Charges;
        }

        internal Timer SaveTimer(InstanceId id)
        {
            var module = installed.Find(m => m.Id == id);
            return module == null ? null : new Timer { Target = module.RepairTarget.Value,
                Start = module.rechargeStart, Last = module.lastRecoveryStep,
                Sequence = module.restoredInSequence, Charges = module.Charges };
        }

        internal void LoadTimer(InstanceId id, Timer timer)
        {
            var module = installed.Find(m => m.Id == id);
            if (module == null) return;
            if (timer == null || timer.Target < 0 || timer.Start < 0 || timer.Last < 0 ||
                timer.Start > combat.Movement.StepNumber || timer.Last > combat.Movement.StepNumber ||
                timer.Sequence < 0 || timer.Charges < 0 || timer.Charges > module.Model.Stats.MaxCharges)
                throw new ArgumentException("Invalid module timer");
            module.Charges = timer.Charges;
            module.rechargeStart = timer.Start;
            module.lastRecoveryStep = timer.Last;
            module.restoredInSequence = timer.Sequence;
            if (timer.Target > 0 && combat.TryGetModuleCarrier(new InstanceId(timer.Target), out _, out _))
                module.RepairTarget = new InstanceId(timer.Target);
        }

        internal P3ModuleSnapshot? Read(InstanceId id)
        {
            int index = installed.FindIndex(module => module.Id == id);
            return index >= 0 ? SnapshotAt(index) : null;
        }

        internal P3ModuleSnapshot SnapshotAt(int index)
        {
            var module = installed[index];
            bool alive = combat.TryGetModuleCarrier(module.Carrier, out _, out _);
            return new P3ModuleSnapshot(module.Id, module.Carrier, module.Model, module.Charges,
                module.ChargeProgress, module.RepairTarget, alive);
        }

        internal void Tick(int step, Body[] bodies, int count)
        {
            var metrics = new P3ModuleMetrics();
            foreach (var module in installed)
                if (module.Model.Kind == P3ModuleKind.PointDefense &&
                    combat.TryGetModuleCarrier(module.Carrier, out _, out _))
                    module.Recover(step);

            foreach (var module in installed)
                if (module.Model.Kind == P3ModuleKind.PointDefense && module.Charges > 0 &&
                    combat.TryGetModuleCarrier(module.Carrier, out var carrier, out _))
                    Defend(step, module, carrier, ref metrics);

            foreach (var module in installed)
            {
                if (module.Model.Kind != P3ModuleKind.Repair)
                    continue;
                module.RepairTarget = default;
                if (combat.TryGetModuleCarrier(module.Carrier, out var carrier, out _))
                    Repair(step, module, carrier, bodies, count, ref metrics);
            }
            Metrics = metrics;
        }

        private static double3 Origin(in ShipSnapshot carrier, in P3ModuleStats stats) =>
            (double3)(float3)carrier.Kinematics.Position + (double3)(float3)(carrier.Kinematics.Orientation * stats.LocalPoint);

        private void Defend(int step, Installed module, in ShipSnapshot carrier, ref P3ModuleMetrics metrics)
        {
            long start = Timestamp();
            var stats = module.Model.Stats;
            var origin = Origin(carrier, stats);
            guided.Clear();
            var flights = weapons.Flights;
            metrics.DefenseQueries++;
            if (flights.GuidedCount > 0)
            {
                metrics.DefenseCandidates += flights.Count;
                flights.CollectGuidedInSphere(origin, stats.Radius, guided);
            }
            GuidedSnapshot nearest = default;
            double best = double.PositiveInfinity;
            foreach (var candidate in guided)
            {
                if (!candidate.Active || candidate.HP <= 0 || candidate.Launch.Side == carrier.Side ||
                    candidate.Launch.Parameters.Family is not (GuidedFamily.Missile or GuidedFamily.Torpedo))
                    continue;
                double distance = math.distancesq(origin, candidate.Position);
                if (Nearer(distance, candidate.Id, best, nearest.Id))
                {
                    nearest = candidate;
                    best = distance;
                }
            }
            metrics.DefenseSearchTime += Timestamp() - start;
            if (!nearest.Id.IsValid)
                return;

            start = Timestamp();
            if (flights.TryGetGuided(nearest.Id, out var target) && target.Active && target.HP > 0 &&
                weapons.DamageGuided(target.Id, stats.Damage, deferEvent: true))
            {
                module.Spend(step);
                var result = new P3PointDefenseEvent(step, module.Carrier, module.Id, target, origin,
                    stats.Damage, module.Charges);
                pulses.Add(result);
                metrics.Pulses++;
                if (result.Destroyed)
                    metrics.Intercepted++;
            }
            metrics.DefenseApplyTime += Timestamp() - start;
        }

        private void Repair(int step, Installed module, in ShipSnapshot carrier, Body[] bodies, int count,
            ref P3ModuleMetrics metrics)
        {
            long start = Timestamp();
            var stats = module.Model.Stats;
            var origin = Origin(carrier, stats);
            double radius = stats.Radius;
            var min = origin - radius;
            var max = origin + radius;
            var best = radius * radius;
            InstanceId target = default;
            double3 closest = default;
            metrics.RepairQueries++;
            for (int i = 0; i < count; i++)
            {
                ref readonly var body = ref bodies[i];
                metrics.RepairCandidates++;
                if (body.Side != carrier.Side || body.IsArmedBase || body.Id == carrier.Id ||
                    math.any(body.Min > max) || math.any(body.Max < min) ||
                    !combat.TryGetRepairTarget(carrier.Id, carrier.Side, body.Id, out _))
                    continue;
                var point = OrientedBoxContact.ClosestPoint(origin, body, MovementSimulation.StepSeconds);
                double distance = math.distancesq(origin, point);
                if (Nearer(distance, body.Id, best, target))
                {
                    target = body.Id;
                    closest = point;
                    best = distance;
                }
            }
            metrics.RepairSearchTime += Timestamp() - start;
            if (!target.IsValid)
                return;

            start = Timestamp();
            double requested = stats.RepairPerSecond * SecondsPerTick;
            if (combat.TryRepairHull(carrier.Id, target, requested, out double before, out double after))
            {
                module.RepairTarget = target;
                repairs.Add(new P3RepairEvent(step, carrier.Id, module.Id, target, origin, closest,
                    Math.Sqrt(best), stats.RepairPerSecond, requested, before, after));
                metrics.Repairs++;
                metrics.RepairedHP += after - before;
            }
            metrics.RepairApplyTime += Timestamp() - start;
        }

        private long Timestamp() => Measure ? Clock.GetTimestamp() : 0;

        private static bool Nearer(double distance, InstanceId id, double best, InstanceId previous) =>
            distance < best || distance == best && (!previous.IsValid || id.Value < previous.Value);

        internal void Publish()
        {
            foreach (var pulse in pulses)
                Interception?.Invoke(pulse);
            foreach (var repair in repairs)
                RepairApplied?.Invoke(repair);
            pulses.Clear();
            repairs.Clear();
        }

        private void Reset()
        {
            installed.Clear();
            guided.Clear();
            pulses.Clear();
            repairs.Clear();
            Metrics = default;
        }

        public void Dispose()
        {
            combat.RunReset -= Reset;
            Reset();
        }
    }
}
