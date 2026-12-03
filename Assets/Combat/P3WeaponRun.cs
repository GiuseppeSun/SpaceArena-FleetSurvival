using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class P3InstalledWeapon
    {
        internal InstanceId Id { get; }
        internal P3WeaponModel Model { get; }
        internal P3WeaponStats Stats { get; }

        internal P3InstalledWeapon(InstanceId id, P3WeaponModel model, P3WeaponStats effective)
        {
            Id = id;
            Model = model;
            Stats = effective;
        }
    }

    internal enum P3ShotStatus
    {
        None, Fired, Empty, InvalidLoadout, Cooldown, InvalidTarget, OutsideSector, Traversing,
        SelfBlocked, NoEnergy, InvalidLaunch, InvalidOrigin
    }

    internal sealed class P3Volley
    {
        internal readonly InstanceId Source;
        internal readonly DefinitionId Installation;
        internal readonly int Step;
        internal readonly ShotOrigin Origin;
        internal readonly double CostMJ;
        internal readonly P3WeaponStats WeaponStats;
        internal readonly IReadOnlyList<InstanceId> Projectiles;

        internal P3Volley(InstanceId source, DefinitionId installation, int step, ShotOrigin origin, double costMJ,
            P3WeaponStats weaponStats, InstanceId[] projectiles)
        {
            Source = source;
            Installation = installation;
            Step = step;
            Origin = origin;
            CostMJ = costMJ;
            WeaponStats = weaponStats;
            Projectiles = Array.AsReadOnly(projectiles);
        }
    }

    internal sealed class P3Mount
    {
        private readonly P3InstalledWeapon[] slots;
        private P3InstalledWeapon representative;
        private double nextFireStep;
        internal HullInstallation Definition { get; }
        internal int EquippedCount { get; private set; }
        internal double CostMJ { get; private set; }
        internal Vector3 LocalAim { get; private set; } = Vector3.forward;
        internal Vector3? Target { get; set; }
        internal P3ShotStatus AimStatus { get; private set; } = P3ShotStatus.InvalidTarget;
        internal P3ShotStatus LastAttempt { get; private set; }
        internal P3Volley LastVolley { get; private set; }
        internal ShotOrigin? Pending { get; set; }
        internal bool RepeatAutomatic { get; set; }

        internal P3Mount(HullInstallation definition)
        {
            Definition = definition;
            slots = new P3InstalledWeapon[definition.Barrels];
        }

        internal P3InstalledWeapon At(int slot) => slots[slot];
        internal bool Ready(int step) => EquippedCount > 0 && AimStatus == P3ShotStatus.None && step >= nextFireStep;

        internal bool TrySetSlot(int slot, P3InstalledWeapon replacement)
        {
            if ((uint)slot >= (uint)slots.Length)
                return false;
            var candidate = (P3InstalledWeapon[])slots.Clone();
            candidate[slot] = replacement;
            return TryEquip(candidate);
        }

        internal bool TryEquip(ReadOnlySpan<P3InstalledWeapon> candidate)
        {
            if (!Validate(candidate, out var first, out int occupied, out double cost))
                return false;
            candidate.CopyTo(slots);
            representative = first;
            EquippedCount = occupied;
            CostMJ = cost;
            Pending = null;
            return true;
        }

        private bool Validate(ReadOnlySpan<P3InstalledWeapon> candidate, out P3InstalledWeapon first,
            out int occupied, out double cost)
        {
            first = null;
            occupied = 0;
            cost = 0;
            if (candidate.Length != slots.Length)
                return false;
            for (int i = 0; i < candidate.Length; i++)
            {
                var weapon = candidate[i];
                if (weapon == null)
                    continue;
                if (!weapon.Id.IsValid || weapon.Model == null || !weapon.Stats.IsValid ||
                    !P3WeaponModel.Fits(weapon.Model.Calibre, Definition.Calibre))
                    return false;
                if (first != null && (weapon.Model.Id != first.Model.Id || weapon.Model.Calibre != first.Model.Calibre ||
                    !weapon.Stats.Matches(first.Stats)))
                    return false;
                for (int j = 0; j < i; j++)
                    if (candidate[j]?.Id == weapon.Id)
                        return false;
                first ??= weapon;
                occupied++;
                cost += weapon.Stats.ShotCostMJ;
            }
            return double.IsFinite(P3ResourceProfile.ToJoules(cost));
        }

        internal void Geometry(in ShipKinematics pose, out Vector3 pivot, out Quaternion frame)
        {
            frame = pose.Orientation * Definition.Orientation;
            pivot = pose.Position + pose.Orientation * Definition.Position + frame * Definition.TraversePivot;
        }

        internal void Track(in ShipKinematics pose)
        {
            Geometry(pose, out var pivot, out var frame);
            var offset = Target.GetValueOrDefault() - pivot;
            float distance = offset.magnitude;
            if (!Target.HasValue || !float.IsFinite(distance) || distance < 0.001f ||
                (representative != null && distance > representative.Stats.RangeMetres))
            {
                AimStatus = P3ShotStatus.InvalidTarget;
                return;
            }
            var desired = Quaternion.Inverse(frame) * (offset / distance);
            if (!P3MountAim.Contains(Definition, desired))
            {
                AimStatus = P3ShotStatus.OutsideSector;
                return;
            }
            LocalAim = P3MountAim.Advance(Definition, LocalAim, desired,
                WeaponBattery.UpdateTicks * MovementSimulation.FixedStep);
            AimStatus = P3MountAim.Angle(LocalAim, desired) <= P3MountAim.AngleTolerance
                ? P3ShotStatus.None : P3ShotStatus.Traversing;
        }

        internal (Vector3 Breech, Vector3 Muzzle, Vector3 Direction) Barrel(in ShipKinematics pose, int slot)
        {
            Geometry(pose, out var pivot, out var frame);
            var pointing = frame * Quaternion.LookRotation(LocalAim, Vector3.up);
            return (pivot + pointing * Definition.BreechOffset(slot),
                pivot + pointing * Definition.MuzzleOffset(slot), pointing * Vector3.forward);
        }

        internal P3Volley Fire(CombatRun combat, ProjectileRun flights, ShipMotor motor, int step, ShotOrigin origin,
            ref P3WeaponSpread spread)
        {
            var snapshot = motor.Snapshot;
            LastAttempt = TryFire(combat, flights, motor, snapshot, step, origin, ref spread);
            return LastAttempt == P3ShotStatus.Fired ? LastVolley : null;
        }

        private P3ShotStatus TryFire(CombatRun combat, ProjectileRun flights, ShipMotor motor,
            in ShipSnapshot snapshot, int step, ShotOrigin origin, ref P3WeaponSpread spread)
        {
            if (EquippedCount == 0)
                return P3ShotStatus.Empty;
            if (!Validate(slots, out _, out _, out _))
                return P3ShotStatus.InvalidLoadout;
            if (step < nextFireStep)
                return P3ShotStatus.Cooldown;
            if (snapshot.Resources.LifeStatus != ShipLifeStatus.Alive || motor.HullCollider is not BoxCollider hull)
                return P3ShotStatus.InvalidLaunch;
            if (AimStatus != P3ShotStatus.None)
                return AimStatus;

            var shots = new OrdinaryShot[EquippedCount];
            var tentativeSpread = spread;
            Geometry(snapshot.Kinematics, out _, out var frame);
            int count = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null)
                    continue;
                var weapon = slots[i];
                var stats = weapon.Stats;
                var (breech, muzzle, axis) = Barrel(snapshot.Kinematics, i);
                var direction = tentativeSpread.Sample(math.normalize((double3)(float3)axis), stats.SpreadDegrees,
                    out float deviation);
                var directionVector = (Vector3)(float3)direction;
                if (!P3MountAim.Contains(Definition, Quaternion.Inverse(frame) * directionVector))
                    return P3ShotStatus.OutsideSector;
                if (P3OwnHullLine.Blocked(hull, breech, axis, (muzzle - breech).magnitude) ||
                    P3OwnHullLine.Blocked(hull, muzzle, directionVector, stats.RangeMetres))
                    return P3ShotStatus.SelfBlocked;
                shots[count++] = new OrdinaryShot(snapshot.Id, snapshot.Side, origin, weapon.Model.Id, Definition.Id,
                    weapon.Id, i, (int)weapon.Model.Calibre, (float3)muzzle, direction,
                    (float3)snapshot.Kinematics.LinearVelocity, stats.SpeedMetresPerSecond, stats.RangeMetres,
                    stats.SpreadDegrees, deviation, stats.ShieldDamageF, stats.HullDamageHP, ProjectileStyle.Laser);
            }

            if (snapshot.P3WeaponEnergyMJ < CostMJ)
                return P3ShotStatus.NoEnergy;
            var projectiles = new InstanceId[count];
            var source = snapshot.Id;
            bool spendingAttempted = false;
            if (!flights.TryLaunchOrdinaryBatch(shots, projectiles, () =>
                {
                    spendingAttempted = true;
                    return combat.TrySpendP3Energy(source, CostMJ);
                }))
                return spendingAttempted ? P3ShotStatus.NoEnergy : P3ShotStatus.InvalidLaunch;

            spread = tentativeSpread;
            var effective = representative.Stats;
            nextFireStep = step + 60d / effective.RoundsPerMinute / MovementSimulation.StepSeconds;
            LastVolley = new P3Volley(source, Definition.Id, step, origin, CostMJ, effective, projectiles);
            return P3ShotStatus.Fired;
        }

        internal void RejectOrigin() => LastAttempt = P3ShotStatus.InvalidOrigin;
    }

    internal sealed class P3Battery
    {
        private readonly ShipMotor motor;
        private readonly FleetHullClass? hullClass;
        private bool piloted;
        internal IReadOnlyList<P3Mount> Mounts { get; }
        internal event Action<P3Volley> VolleyFired;

        internal P3Battery(ShipMotor motor, FleetHullClass? hullClass, IReadOnlyList<HullInstallation> definitions)
        {
            this.motor = motor;
            this.hullClass = hullClass;
            var mounts = new P3Mount[definitions.Count];
            for (int i = 0; i < mounts.Length; i++)
                mounts[i] = new P3Mount(definitions[i]);
            Mounts = Array.AsReadOnly(mounts);
        }

        internal bool Piloted
        {
            get => piloted;
            set
            {
                if (piloted != value)
                    CancelManual();
                piloted = value;
            }
        }

        internal ShotOrigin AllowedOrigin(P3Mount mount) =>
            Piloted && hullClass is FleetHullClass.F or FleetHullClass.D or FleetHullClass.C or FleetHullClass.U &&
            mount.Definition.Kind == InstallationKind.Gimbal &&
            (mount.Definition.Orientation * Vector3.forward).z > 0.99f
                ? ShotOrigin.Manual : ShotOrigin.Automatic;

        internal bool Request(int index, ShotOrigin origin)
        {
            var mount = Mounts[index];
            if (origin != AllowedOrigin(mount))
            {
                mount.RejectOrigin();
                return false;
            }
            mount.Pending = origin;
            return true;
        }

        internal void CancelManual()
        {
            foreach (var mount in Mounts)
                if (mount.Pending == ShotOrigin.Manual)
                    mount.Pending = null;
        }

        internal void Tick(CombatRun combat, ProjectileRun flights, int step, ref P3WeaponSpread spread)
        {
            foreach (var mount in Mounts)
            {
                mount.Track(motor.Snapshot.Kinematics);
                var pending = mount.Pending;
                mount.Pending = null;
                var origin = AllowedOrigin(mount);
                if (pending.HasValue && pending.Value != origin)
                {
                    mount.RejectOrigin();
                    continue;
                }
                if (!pending.HasValue && !(mount.RepeatAutomatic && origin == ShotOrigin.Automatic && mount.Ready(step)))
                    continue;
                var volley = mount.Fire(combat, flights, motor, step, origin, ref spread);
                if (volley != null)
                    VolleyFired?.Invoke(volley);
            }
        }
    }

    internal readonly struct P3FlightResult
    {
        internal readonly FlightEnd Flight;
        internal readonly double3 IncomingDirection;
        internal readonly float ShieldLostF, HullLostHP;
        internal readonly bool Destroyed;

        internal P3FlightResult(in FlightEnd flight, CombatDamage? damage)
        {
            Flight = flight;
            IncomingDirection = math.normalizesafe(flight.Shot.Velocity, flight.Shot.Ordinary.Launch.Direction);
            ShieldLostF = damage?.ShieldLost ?? 0;
            HullLostHP = damage?.HullLost ?? 0;
            Destroyed = damage?.Destroyed ?? false;
        }
    }

    internal sealed class P3WeaponRun : IDisposable
    {
        private readonly CombatRun combat;
        private readonly List<P3Battery> batteries = new();
        private readonly List<P3FlightResult> finished = new();
        private Body[] bodies = new Body[8];
        private P3WeaponSpread spread;
        internal ulong Seed { get; }
        internal ulong SpreadState => spread.State;
        internal ProjectileRun Flights { get; }
        internal event Action FlightsAdvanced;
        internal event Action<P3FlightResult> FlightFinished;

        internal P3WeaponRun(CombatRun combat, int projectileCapacity = 32, bool elasticCapacity = true,
            ulong seed = 41, Algorithm algorithm = Algorithm.Grid)
        {
            this.combat = combat;
            Seed = seed;
            spread = new P3WeaponSpread(seed);
            Flights = new ProjectileRun(projectileCapacity, 8, combat.Movement.RunIds, algorithm, 128,
                elasticCapacity: elasticCapacity);
            combat.StepStarting += combat.CaptureOrdinaryStart;
            combat.OrdinaryFlightPhase += Advance;
            combat.StepCompleted += PublishFinished;
        }

        internal P3Battery Attach(ShipMotor motor, FleetHullClass? hullClass, IReadOnlyList<HullInstallation> mounts)
        {
            var battery = new P3Battery(motor, hullClass, mounts);
            batteries.Add(battery);
            return battery;
        }

        internal bool Equip(P3Mount mount, int slot, P3WeaponModel model)
        {
            if (model == null)
                return mount.TrySetSlot(slot, null);
            // Validate before reserving an instance ID, so a failed refit has no run-state side effect.
            var ids = combat.Movement.RunIds;
            if (ids.LastReserved == long.MaxValue)
                return false;
            var id = new InstanceId(ids.LastReserved + 1);
            if (!mount.TrySetSlot(slot, new P3InstalledWeapon(id, model, model.BaseStats)))
                return false;
            ids.Register(id);
            return true;
        }

        internal void CancelManual()
        {
            foreach (var battery in batteries)
                battery.CancelManual();
        }

        private void Advance()
        {
            int count = Flights.Count == 0 ? 0 : combat.WriteOrdinaryBodies(ref bodies);
            Flights.AdvanceOrdinary(bodies, count);
            for (int i = 0; i < Flights.EventCount; i++)
            {
                ref readonly var end = ref Flights.Events[i];
                finished.Add(new P3FlightResult(end, combat.ApplyOrdinaryContact(end)));
            }
            FlightsAdvanced?.Invoke();
            int step = combat.Movement.StepNumber;
            if (step % WeaponBattery.UpdateTicks != 0)
                return;
            foreach (var battery in batteries)
                battery.Tick(combat, Flights, step, ref spread);
        }

        private void PublishFinished()
        {
            foreach (var end in finished)
                FlightFinished?.Invoke(end);
            finished.Clear();
        }

        public void Dispose()
        {
            combat.StepStarting -= combat.CaptureOrdinaryStart;
            combat.OrdinaryFlightPhase -= Advance;
            combat.StepCompleted -= PublishFinished;
        }
    }
}
