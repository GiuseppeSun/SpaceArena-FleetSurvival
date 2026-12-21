using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class CombatRun : IDisposable
    {
        private sealed class Participant
        {
            public readonly ShipMotor Motor;
            public bool Alive => Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;
            public readonly bool UsesP3Resources;
            public readonly FleetHullClass? FleetClass;
            public ShipKinematics FlightStart;
            public int? LastDamageStep;
            public int? ShieldRecoveryAnchorStep;
            public float ShieldAtAnchor;
            public int LastSpendStep;
            public double EnergyAfterSpend;
            public double RepairRemainder;

            public Participant(ShipMotor motor, int step, FleetHullClass? fleetClass)
            {
                Motor = motor;
                UsesP3Resources = motor.Snapshot.Configuration.Hull.P3Resources != null;
                FleetClass = fleetClass;
                LastSpendStep = step;
                EnergyAfterSpend = motor.Snapshot.Resources.EnergyJoules;
            }
        }

        private readonly struct Hit
        {
            public readonly InstanceId Target;
            public readonly InstanceId? Source;
            public readonly DamageCause Cause;
            public readonly float Shield;
            public readonly float Hull;
            public readonly RamMeasurement Ram;
            public readonly int Sequence;
            public readonly ProjectileAttribution? Projectile;

            public Hit(InstanceId target, InstanceId? source, DamageCause cause, float shield, float hull,
                int sequence, RamMeasurement ram = default, ProjectileAttribution? projectile = null)
            {
                Target = target;
                Source = source;
                Cause = cause;
                Shield = shield;
                Hull = hull;
                Sequence = sequence;
                Projectile = projectile;
                Ram = ram;
            }
        }

        private readonly SortedDictionary<long, Participant> ships = new();
        private readonly List<Hit> hits = new();
        private readonly List<CombatDamage> resolvedHits = new();
        private readonly List<(InstanceId id, float cost)> spending = new();
        private readonly List<(InstanceId id, float cost, bool accepted)> resolvedSpends = new();
        private readonly Action<int> beforeStep, afterStep;

        public MovementSimulation Movement { get; } = new();
        internal event Action<int> ControlStarting;
        internal event Action<int> StepStarting;
        internal event Action FlightPhase;
        internal event Action OrdinaryFlightPhase;
        internal event Action StepCompleted;
        internal event Action RunReset;
        internal int TrackedShipCount => ships.Count;

        // Only the survival arena drops the per-ship record after publishing the kill.
        // Flights carry their own immutable launch data, including the source ID.
        internal void RetireLoss(InstanceId id)
        {
            if (ships.TryGetValue(id.Value, out var participant) && !participant.Alive &&
                participant.UsesP3Resources && id != ProtectedBase) ships.Remove(id.Value);
        }
        public event Action<CombatDamage> Damaged;
        public event Action<CombatDamage> Destroyed;
        public event Action<InstanceId, float, bool> EnergySpendResolved;

        public CombatRun()
        {
            Movement.ShipContactStarted += QueueRam;
            beforeStep = ResolveSpending;
            afterStep = ResolveStep;
        }

        internal float? EnemyDamageRadius { get; set; }
        internal InstanceId ProtectedBase { get; set; }

        public ShipMotor AddShip(ShipConfiguration configuration, ShipKinematics initial, ShipSide side,
            Vector3? stationaryBox = null, ShipStats? effective = null, FleetHullClass? fleetClass = null,
            InstanceId restoredId = default)
        {
            if (restoredId.IsValid && (restoredId.Value > Movement.RunIds.LastReserved || ships.ContainsKey(restoredId.Value)))
                throw new ArgumentException("Invalid restored ship ID.", nameof(restoredId));
            var motor = Movement.AddShip(configuration, initial, side, stationaryBox, effective, restoredId);
            ships.Add(motor.Snapshot.Id.Value, new Participant(motor, Movement.StepNumber, fleetClass));
            return motor;
        }

        [Serializable]
        internal sealed class ResourceState
        {
            public float Shield, ShieldAtAnchor;
            public double Hull, Energy, EnergyAfterSpend, RepairRemainder;
            public int LastDamage, ShieldAnchor, LastSpend;
        }

        internal ResourceState CaptureResources(InstanceId id)
        {
            var ship = ships[id.Value];
            var resources = ship.Motor.Snapshot.Resources;
            return new ResourceState
            {
                Shield = resources.Shield, Hull = resources.ExactHull, Energy = resources.EnergyJoules,
                LastDamage = ship.LastDamageStep ?? -1, ShieldAnchor = ship.ShieldRecoveryAnchorStep ?? -1,
                LastSpend = ship.LastSpendStep, ShieldAtAnchor = ship.ShieldAtAnchor,
                EnergyAfterSpend = ship.EnergyAfterSpend, RepairRemainder = ship.RepairRemainder
            };
        }

        internal void RestoreResources(InstanceId id, ResourceState saved)
        {
            var ship = ships[id.Value];
            int step = Movement.StepNumber;
            if (saved == null || saved.Hull <= 0 ||
                saved.LastDamage < -1 || saved.LastDamage > step || saved.ShieldAnchor < -1 ||
                saved.ShieldAnchor > step || saved.LastSpend < 0 || saved.LastSpend > step ||
                !Nonnegative(saved.ShieldAtAnchor) || !double.IsFinite(saved.EnergyAfterSpend) ||
                saved.EnergyAfterSpend < 0 || !double.IsFinite(saved.RepairRemainder) || saved.RepairRemainder < 0)
                throw new ArgumentException("Invalid ship resources.");
            ship.Motor.State.SetCombatResources(saved.Shield, saved.Hull, saved.Energy, ShipLifeStatus.Alive);
            ship.LastDamageStep = saved.LastDamage < 0 ? null : saved.LastDamage;
            ship.ShieldRecoveryAnchorStep = saved.ShieldAnchor < 0 ? null : saved.ShieldAnchor;
            ship.ShieldAtAnchor = saved.ShieldAtAnchor;
            ship.LastSpendStep = saved.LastSpend;
            ship.EnergyAfterSpend = saved.EnergyAfterSpend;
            ship.RepairRemainder = saved.RepairRemainder;
        }

        internal void CaptureOrdinaryStart(int step)
        {
            foreach (var ship in ships.Values)
                if (ship.UsesP3Resources && ship.Alive)
                    ship.FlightStart = ship.Motor.Snapshot.Kinematics;
        }

        internal int WriteOrdinaryBodies(ref Body[] bodies)
        {
            if (bodies.Length < ships.Count)
                Array.Resize(ref bodies, Math.Max(ships.Count, bodies.Length * 2));
            int count = 0;
            foreach (var ship in ships.Values)
            {
                if (!ship.UsesP3Resources || !ship.Alive || ship.Motor.HullCollider is not BoxCollider box)
                    continue;
                var end = ship.Motor.Snapshot;
                var start = ship.FlightStart;
                var size = Vector3.Scale(box.size, box.transform.lossyScale);
                var offset = Vector3.Scale(box.center, box.transform.lossyScale);
                bool small = ship.FleetClass is FleetHullClass.F or FleetHullClass.D or FleetHullClass.C;
                bodies[count++] = Body.OrientedBox(end.Id, end.Side, (float3)start.Position, (float3)end.Kinematics.Position,
                    start.Orientation, end.Kinematics.Orientation, (float3)(size * 0.5f), (float3)offset,
                    small ? ShipContactClass.Small : ShipContactClass.Large, ship.Motor.Stationary);
            }
            return count;
        }

        internal void ForgetDestroyedShip(InstanceId id)
        {
            if (!ships.TryGetValue(id.Value, out var ship) || ship.Alive)
                throw new InvalidOperationException($"Cannot forget living or unknown ship {id.Value}.");
            ships.Remove(id.Value);
        }

        internal P3EquipmentRun Equipment { get; set; }

        internal void Refit(InstanceId id, in ShipStats stats)
        {
            var ship = ships[id.Value];
            var before = ship.Motor.Snapshot;
            ship.Motor.State.Refit(stats);
            if (ship.UsesP3Resources && before.Stats.Motion != stats.Motion)
                ship.Motor.UpdateFlightMotion(stats.Motion);
            var resources = ship.Motor.Snapshot.Resources;
            if (resources.ExactHull >= stats.MaxHull)
                ship.RepairRemainder = 0;
            if (stats.MaxShield != before.Stats.MaxShield ||
                stats.ShieldRecoveryPerSecond != before.Stats.ShieldRecoveryPerSecond ||
                (ship.UsesP3Resources && stats.ShieldRecoveryDelaySeconds != before.Stats.ShieldRecoveryDelaySeconds))
            {
                // Keep the damage clock. Accrue recovery from the retained charge at the new rate.
                ship.ShieldRecoveryAnchorStep = Movement.StepNumber;
                ship.ShieldAtAnchor = resources.Shield;
            }
            if (stats.EnergyCapacityJoules != before.Stats.EnergyCapacityJoules ||
                stats.EnergyGenerationWatts != before.Stats.EnergyGenerationWatts)
            {
                ship.LastSpendStep = Movement.StepNumber;
                ship.EnergyAfterSpend = resources.EnergyJoules;
            }
        }

        internal bool TrySetP3Resources(InstanceId id, P3ResourceProfile effective)
        {
            if (effective == null || !HasLivingTarget(id) || !UsesP3Resources(id))
                return false;
            var ship = ships[id.Value].Motor.Snapshot;
            if (Equipment != null)
                return Equipment.TryChangeBaselineResources(ship, effective);
            Refit(id, new ShipStats(ship.Stats.Motion, effective));
            return true;
        }

        public bool QueueDiagnosticHit(InstanceId target, float ds, float dh, InstanceId? source = null)
        {
            return !UsesP3Resources(target) && (!source.HasValue || !UsesP3Resources(source.Value)) &&
                QueueHit(target, ds, dh, source, DamageCause.Diagnostic);
        }

        internal bool QueueP3DiagnosticHit(InstanceId target, float shieldDamageF, float hullDamageHP) =>
            UsesP3Resources(target) && QueueHit(target, shieldDamageF, hullDamageHP, null, DamageCause.Diagnostic);

        internal bool QueueProjectileHit(in FlightEnd end)
        {
            var shot = end.Shot;
            return end.Reason == EndReason.Hit && !UsesP3Resources(end.Target) && !UsesP3Resources(shot.Source) &&
                !(end.Target == ProtectedBase && shot.Side == ShipSide.Player) &&
                QueueHit(end.Target, shot.Shield, shot.Hull, shot.Source, DamageCause.Projectile,
                    new ProjectileAttribution(shot.Id, shot.Side, shot.Origin, shot.Style));
        }

        internal bool TryGetLivingP3Target(InstanceId id, out ShipSnapshot snapshot)
        {
            if (ships.TryGetValue(id.Value, out var participant) && participant.UsesP3Resources &&
                participant.Alive && participant.Motor.HullCollider is BoxCollider)
            {
                snapshot = participant.Motor.Snapshot;
                return true;
            }
            snapshot = default;
            return false;
        }

        internal bool TryGetModuleCarrier(InstanceId id, out ShipSnapshot snapshot, out P3ModuleCarrier carrier)
        {
            carrier = default;
            if (!TryGetLivingP3Target(id, out snapshot))
                return false;
            var ship = ships[id.Value];
            if (ship.Motor.Stationary || id == ProtectedBase)
            {
                carrier = P3ModuleCarrier.Base;
                return true;
            }
            if (!ship.FleetClass.HasValue)
                return false;
            carrier = (P3ModuleCarrier)ship.FleetClass.Value;
            return true;
        }

        internal void CaptureAiContacts(List<P3AiContact> contacts)
        {
            contacts.Clear();
            foreach (var ship in ships.Values)
            {
                if (!ship.UsesP3Resources || !ship.Alive || ship.Motor.HullCollider is not BoxCollider box)
                    continue;
                var snapshot = ship.Motor.Snapshot;
                bool stationary = ship.Motor.Stationary || snapshot.Id == ProtectedBase;
                if (stationary || ship.FleetClass.HasValue)
                    contacts.Add(new P3AiContact(snapshot, stationary ? P3ModuleCarrier.Base :
                        (P3ModuleCarrier)ship.FleetClass.Value, box.center, box.size * 0.5f));
            }
        }

        internal bool TryGetAiContact(InstanceId id, out P3AiContact contact)
        {
            if (TryGetModuleCarrier(id, out var ship, out var category) &&
                ships[id.Value].Motor.HullCollider is BoxCollider box && box)
            {
                contact = new P3AiContact(ship, category, box.center, box.size * 0.5f);
                return true;
            }
            contact = default;
            return false;
        }

        internal void ApplyManeuverCommand(InstanceId id, in MovementCommand command)
        {
            if (ships.TryGetValue(id.Value, out var participant) && participant.Alive && !participant.Motor.Stationary &&
                id != ProtectedBase)
                participant.Motor.Command = command;
        }

        internal bool TrySetDiagnosticP3Shield(InstanceId id, float shield)
        {
            if (!TryGetLivingP3Target(id, out var snapshot) || !Nonnegative(shield) || shield > snapshot.Stats.MaxShield)
                return false;
            var ship = ships[id.Value];
            var resources = snapshot.Resources;
            ship.Motor.State.SetCombatResources(shield, resources.ExactHull, resources.EnergyJoules, resources.LifeStatus);
            ship.LastDamageStep = ship.ShieldRecoveryAnchorStep = Movement.StepNumber;
            ship.ShieldAtAnchor = shield;
            return true;
        }

        internal bool TryGetRepairTarget(InstanceId source, ShipSide side, InstanceId target, out ShipSnapshot snapshot)
        {
            snapshot = default;
            return source != target && target != ProtectedBase && TryGetLivingP3Target(target, out snapshot) &&
                snapshot.Side == side && !ships[target.Value].Motor.Stationary &&
                snapshot.Resources.ExactHull < snapshot.Stats.MaxHull;
        }

        internal bool TryRepairHull(InstanceId source, InstanceId target, double requested,
            out double before, out double after)
        {
            before = after = 0;
            if (!P3ModuleStats.Positive(requested) || !TryGetModuleCarrier(source, out var carrier, out var category) ||
                category < P3ModuleCarrier.U ||
                !TryGetRepairTarget(source, carrier.Side, target, out var snapshot))
                return false;

            var ship = ships[target.Value];
            var resources = snapshot.Resources;
            before = resources.ExactHull;
            double missing = snapshot.Stats.MaxHull - before;
            // Compensate for additions smaller than the precision of the stored hull value.
            double amount = requested + ship.RepairRemainder;
            if (amount <= 0)
            {
                ship.RepairRemainder = amount;
                after = before;
                return true;
            }
            amount = Math.Min(amount, missing);
            after = Math.Min(snapshot.Stats.MaxHull, before + amount);
            ship.RepairRemainder = after < snapshot.Stats.MaxHull ? amount - (after - before) : 0;
            if (after > before)
                ship.Motor.State.SetCombatResources(resources.Shield, after, resources.EnergyJoules, resources.LifeStatus);
            return true;
        }

        internal CombatDamage? ApplyExplosionImpact(in FlightEnd end, InstanceId target, float shield, float hull)
        {
            var shot = end.Shot;
            int previous = resolvedHits.Count;
            ApplyHit(new Hit(target, shot.Source, DamageCause.Explosion, shield, hull,
                0, projectile: new ProjectileAttribution(shot.Id, shot.Side, shot.Origin, shot.Style)),
                Movement.StepNumber);
            return resolvedHits.Count == previous ? null : resolvedHits[previous];
        }

        internal CombatDamage? ApplyOrdinaryContact(in FlightEnd end)
        {
            var flight = end.Shot.Ordinary;
            if (end.Reason != EndReason.Hit || flight == null || !UsesP3Resources(end.Target) ||
                end.Target == flight.Launch.Source)
                return null;
            var launch = flight.Launch;
            int previous = resolvedHits.Count;
            ApplyHit(new Hit(end.Target, launch.Source, DamageCause.Projectile, launch.ShieldF, launch.HullHP,
                0, projectile: new ProjectileAttribution(flight.Id, launch.Side, launch.Origin, launch.Style)),
                Movement.StepNumber);
            return resolvedHits.Count == previous ? null : resolvedHits[previous];
        }

        internal CombatDamage? ApplyBeamContact(InstanceId source, InstanceId target, float shield, float hull)
        {
            if (source == target || !TryGetLivingP3Target(source, out _) || !TryGetLivingP3Target(target, out _) ||
                !Nonnegative(shield) || !Nonnegative(hull))
                return null;
            int previous = resolvedHits.Count;
            ApplyHit(new Hit(target, source, DamageCause.Beam, shield, hull, 0), Movement.StepNumber);
            return resolvedHits.Count == previous ? null : resolvedHits[previous];
        }

        private bool QueueHit(InstanceId target, float ds, float dh, InstanceId? source, DamageCause cause,
            ProjectileAttribution? projectile = null)
        {
            if ((EnemyDamageRadius.HasValue && Movement.Paused) ||
                !Nonnegative(ds) || !Nonnegative(dh) || !HasLivingTarget(target) ||
                (source.HasValue && cause != DamageCause.Projectile && !ships.ContainsKey(source.Value.Value)))
                return false;
            hits.Add(new Hit(target, source, cause, ds, dh, hits.Count, projectile: projectile));
            return true;
        }

        public bool QueueEnergySpend(InstanceId target, float cost)
        {
            if ((EnemyDamageRadius.HasValue && Movement.Paused) || !Nonnegative(cost) || !HasLivingTarget(target) ||
                UsesP3Resources(target))
                return false;
            spending.Add((target, cost));
            return true;
        }

        public double ShieldDelayRemaining(InstanceId id)
        {
            var ship = ships[id.Value];
            return DelayRemaining(ship, Movement.StepNumber);
        }

        public void AdvanceFrame(double seconds) => Movement.AdvanceFrame(seconds, beforeStep, afterStep);

        internal void AdvanceStep()
        {
            if (!Movement.Paused)
                Movement.AdvanceStep(beforeStep, afterStep);
        }

        public void BeginNewRun()
        {
            Movement.BeginNewRun();
            ships.Clear();
            hits.Clear();
            resolvedHits.Clear();
            spending.Clear();
            resolvedSpends.Clear();
            RunReset?.Invoke();
        }

        public void Dispose()
        {
            Movement.ShipContactStarted -= QueueRam;
            Movement.Dispose();
        }

        private static bool Nonnegative(float value) => float.IsFinite(value) && value >= 0f;

        private bool HasLivingTarget(InstanceId id) => ships.TryGetValue(id.Value, out var ship) && ship.Alive;
        private bool UsesP3Resources(InstanceId id) => ships.TryGetValue(id.Value, out var ship) && ship.UsesP3Resources;

        private void QueueRam(ShipMotor first, ShipMotor second, float closing)
        {
            if (!first.HasPhysicalContactDamage || !second.HasPhysicalContactDamage)
                return;

            var a = first.Snapshot;
            var b = second.Snapshot;
            if (!HasLivingTarget(a.Id) || !HasLivingTarget(b.Id) || UsesP3Resources(a.Id) || UsesP3Resources(b.Id))
                return;

            var ram = a.Id.Value < b.Id.Value
                ? new RamMeasurement(first.Body.mass, second.Body.mass, closing)
                : new RamMeasurement(second.Body.mass, first.Body.mass, closing);
            if (ram.Damage <= 0f)
                return;
            hits.Add(new Hit(a.Id, b.Id, DamageCause.Ram, ram.Damage, ram.Damage, hits.Count, ram));
            hits.Add(new Hit(b.Id, a.Id, DamageCause.Ram, ram.Damage, ram.Damage, hits.Count, ram));
        }

        private void ResolveSpending(int previousStep)
        {
            foreach (var (id, cost) in spending)
            {
                bool accepted = TrySpend(id, cost, previousStep);
                resolvedSpends.Add((id, cost, accepted));
            }
            spending.Clear();
            ControlStarting?.Invoke(previousStep);
            StepStarting?.Invoke(previousStep);
        }

        internal bool TrySpend(InstanceId id, float cost, int previousStep, Action onAccepted = null)
        {
            if ((EnemyDamageRadius.HasValue && Movement.Paused) || !Nonnegative(cost) || !HasLivingTarget(id) ||
                UsesP3Resources(id))
                return false;
            var ship = ships[id.Value];
            var resources = ship.Motor.Snapshot.Resources;
            if (resources.WeaponEnergyJoules < cost)
                return false;
            onAccepted?.Invoke();
            if (cost > 0f)
            {
                float energy = resources.WeaponEnergyJoules - cost;
                Spend(ship, resources, energy, previousStep);
            }
            return true;
        }

        internal bool TrySpendP3Energy(InstanceId id, double costMJ)
        {
            if (!double.IsFinite(costMJ) || costMJ <= 0d || !HasLivingTarget(id) || !UsesP3Resources(id))
                return false;
            var ship = ships[id.Value];
            var snapshot = ship.Motor.Snapshot;
            var resources = snapshot.Resources;
            double availableMJ = snapshot.P3WeaponEnergyMJ;
            if (costMJ > availableMJ)
                return false;
            double remaining = costMJ == availableMJ ? 0d : resources.EnergyJoules - P3ResourceProfile.ToJoules(costMJ);
            if (remaining < 0d || remaining == resources.EnergyJoules)
                return false;
            Spend(ship, resources, remaining, Movement.StepNumber);
            return true;
        }

        internal bool TrySetDiagnosticP3Energy(InstanceId id, double energyMJ)
        {
            if (!TryGetLivingP3Target(id, out var snapshot) || !double.IsFinite(energyMJ) || energyMJ < 0 ||
                energyMJ > snapshot.Stats.P3Resources.MaxWeaponEnergyMJ)
                return false;
            Spend(ships[id.Value], snapshot.Resources, P3ResourceProfile.ToJoules(energyMJ), Movement.StepNumber);
            return true;
        }

        private static void Spend(Participant ship, ShipResources resources, double remainingJoules, int step)
        {
            ship.Motor.State.SetCombatResources(resources.Shield, resources.ExactHull, remainingJoules, resources.LifeStatus);
            ship.EnergyAfterSpend = remainingJoules;
            ship.LastSpendStep = step;
        }

        private void ResolveStep(int step)
        {
            FlightPhase?.Invoke();
            hits.Sort(CompareHits);
            foreach (var hit in hits)
                ApplyHit(hit, step);
            hits.Clear();
            OrdinaryFlightPhase?.Invoke();

            foreach (var fact in resolvedHits)
                if (fact.Destroyed)
                    Movement.RemoveDestroyedShip(ships[fact.After.Id.Value].Motor);

            foreach (var ship in ships.Values)
                Recover(ship, step);

            foreach (var fact in resolvedHits)
                Damaged?.Invoke(fact);
            foreach (var fact in resolvedHits)
                if (fact.Destroyed)
                    Destroyed?.Invoke(fact);
            resolvedHits.Clear();

            foreach (var (id, cost, accepted) in resolvedSpends)
                EnergySpendResolved?.Invoke(id, cost, accepted);
            resolvedSpends.Clear();
            StepCompleted?.Invoke();
        }

        private void ApplyHit(Hit hit, int step)
        {
            var ship = ships[hit.Target.Value];
            if (!ship.Alive)
                return;

            var before = ship.Motor.Snapshot;
            if (hit.Cause is not (DamageCause.Projectile or DamageCause.Explosion or DamageCause.Beam) && EnemyDamageRadius is float radius &&
                before.Side == ShipSide.Enemy && before.Kinematics.Position.sqrMagnitude > radius * radius)
                return;
            var res = before.Resources;
            float shield = Math.Max(0f, res.Shield - hit.Shield);
            float hullDamage = res.Shield == 0f ? hit.Hull
                : hit.Shield > res.Shield ? (float)(hit.Hull * (((double)hit.Shield - res.Shield) / hit.Shield)) : 0f;
            double hull = res.ExactHull == res.Hull
                ? Math.Max(0f, res.Hull - hullDamage)
                : Math.Max(0d, res.ExactHull - hullDamage);
            if (res.Shield == shield && res.ExactHull == hull)
                return;

            var status = hull == 0f ? ShipLifeStatus.Destroyed : ShipLifeStatus.Alive;
            ship.Motor.State.SetCombatResources(shield, hull, res.EnergyJoules, status);
            ship.LastDamageStep = step;
            ship.ShieldRecoveryAnchorStep = step;
            ship.ShieldAtAnchor = shield;
            resolvedHits.Add(new CombatDamage(before, ship.Motor.Snapshot, hit.Source, hit.Cause, step,
                hit.Shield, hit.Hull, DelayRemaining(ship, step), hit.Ram, hit.Projectile));
        }

        private static void Recover(Participant ship, int step)
        {
            if (!ship.Alive)
                return;

            var snapshot = ship.Motor.Snapshot;
            var resources = snapshot.Resources;
            var stats = snapshot.Stats;
            float shield = resources.Shield;
            if (ship.ShieldRecoveryAnchorStep is int anchor && shield < stats.MaxShield)
            {
                double elapsed = (step - anchor) * MovementSimulation.StepSeconds;
                double delayAtAnchor = DelayRemaining(ship, anchor);
                double recovery = Math.Max(0d, elapsed - delayAtAnchor);
                shield = (float)Math.Min(stats.MaxShield, ship.ShieldAtAnchor + recovery * stats.ShieldRecoveryPerSecond);
            }

            double energySeconds = (step - ship.LastSpendStep) * MovementSimulation.StepSeconds;
            double energy = Math.Min(stats.EnergyCapacityJoules,
                ship.EnergyAfterSpend + energySeconds * stats.EnergyGenerationWatts);
            if (!ship.UsesP3Resources)
                energy = (float)energy;
            if (shield != resources.Shield || energy != resources.EnergyJoules)
                ship.Motor.State.SetCombatResources(shield, resources.ExactHull, energy, resources.LifeStatus);
        }

        private static double DelayRemaining(Participant ship, int step)
        {
            if (!ship.Alive || ship.LastDamageStep is not int damageStep)
                return 0d;
            double elapsed = (step - damageStep) * MovementSimulation.StepSeconds;
            return Math.Max(0d, ship.Motor.Snapshot.Stats.ShieldRecoveryDelaySeconds - elapsed);
        }

        private static int CompareHits(Hit a, Hit b)
        {
            int order = a.Target.Value.CompareTo(b.Target.Value);
            if (order != 0)
                return order;
            order = a.Cause.CompareTo(b.Cause);
            if (order != 0)
                return order;
            if (a.Cause == DamageCause.Ram)
            {
                order = a.Source.Value.Value.CompareTo(b.Source.Value.Value);
                if (order != 0)
                    return order;
            }
            return a.Sequence.CompareTo(b.Sequence);
        }
    }
}
