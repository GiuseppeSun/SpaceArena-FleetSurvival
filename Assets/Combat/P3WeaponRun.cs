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

        internal P3Volley Fire(CombatRun combat, ProjectileRun flights, ShipMotor motor, int step, ShotOrigin origin)
        {
            var snapshot = motor.Snapshot;
            LastAttempt = TryFire(combat, flights, motor, snapshot, step, origin);
            return LastAttempt == P3ShotStatus.Fired ? LastVolley : null;
        }

        private P3ShotStatus TryFire(CombatRun combat, ProjectileRun flights, ShipMotor motor,
            in ShipSnapshot snapshot, int step, ShotOrigin origin)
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

            Span<Projectile> shots = stackalloc Projectile[EquippedCount];
            int count = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null)
                    continue;
                var stats = slots[i].Stats;
                var (breech, muzzle, direction) = Barrel(snapshot.Kinematics, i);
                if (P3OwnHullLine.Blocked(hull, breech, direction, stats.RangeMetres + (muzzle - breech).magnitude))
                    return P3ShotStatus.SelfBlocked;
                shots[count++] = new Projectile
                {
                    Source = snapshot.Id, Side = snapshot.Side, Origin = origin,
                    Position = (float3)muzzle,
                    Velocity = (double3)(float3)snapshot.Kinematics.LinearVelocity +
                        (double3)(float3)(direction * stats.SpeedMetresPerSecond),
                    Lifetime = (double)stats.RangeMetres / stats.SpeedMetresPerSecond
                };
            }

            if (snapshot.P3WeaponEnergyMJ < CostMJ)
                return P3ShotStatus.NoEnergy;
            var projectiles = new InstanceId[count];
            var source = snapshot.Id;
            bool spendingAttempted = false;
            if (!flights.TryLaunchDiagnosticBatch(shots, projectiles, () =>
                {
                    spendingAttempted = true;
                    return combat.TrySpendP3Energy(source, CostMJ);
                }))
                return spendingAttempted ? P3ShotStatus.NoEnergy : P3ShotStatus.InvalidLaunch;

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

        internal void Tick(CombatRun combat, ProjectileRun flights, int step)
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
                var volley = mount.Fire(combat, flights, motor, step, origin);
                if (volley != null)
                    VolleyFired?.Invoke(volley);
            }
        }
    }

    internal sealed class P3WeaponRun : IDisposable
    {
        private readonly CombatRun combat;
        private readonly List<P3Battery> batteries = new();
        internal ProjectileRun Flights { get; }
        internal event Action FlightsAdvanced;

        internal P3WeaponRun(CombatRun combat, int projectileCapacity = 32, bool elasticCapacity = true)
        {
            this.combat = combat;
            Flights = new ProjectileRun(projectileCapacity, 1, combat.Movement.RunIds, Algorithm.Exhaustive, 128,
                elasticCapacity: elasticCapacity);
            combat.FlightPhase += Advance;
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
            Flights.Advance(Array.Empty<Body>(), 0);
            FlightsAdvanced?.Invoke();
            int step = combat.Movement.StepNumber;
            if (step % WeaponBattery.UpdateTicks != 0)
                return;
            foreach (var battery in batteries)
                battery.Tick(combat, Flights, step);
        }

        public void Dispose() => combat.FlightPhase -= Advance;
    }
}
