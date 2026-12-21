using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal sealed class P3InstalledWeapon
    {
        internal InstanceId Id { get; }
        internal P3WeaponModel Model { get; }
        internal P3WeaponStats BaseStats { get; }
        internal P3WeaponStats Stats { get; }

        internal P3InstalledWeapon(InstanceId id, P3WeaponModel model, P3WeaponStats effective)
            : this(id, model, effective, effective) { }

        private P3InstalledWeapon(InstanceId id, P3WeaponModel model, P3WeaponStats baseline, P3WeaponStats effective)
        {
            Id = id;
            Model = model;
            BaseStats = baseline;
            Stats = effective;
        }

        internal P3InstalledWeapon WithStats(in P3WeaponStats stats) => Stats.Matches(stats)
            ? this : new(Id, Model, BaseStats, stats);
    }

    internal enum P3ShotStatus
    {
        None, Fired, Empty, InvalidLoadout, Cooldown, InvalidTarget, OutsideSector, Traversing,
        SelfBlocked, NoEnergy, InvalidLaunch, InvalidOrigin, Charging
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

    internal sealed partial class P3Mount
    {
        private readonly P3InstalledWeapon[] slots;
        private P3InstalledWeapon representative;
        private P3InstalledWeapon FiringWeapon => actionWeapon ?? representative;
        private P3InstalledWeapon[] FiringSlots => actionSlots ?? slots;
        private double FiringCost => HasAction ? actionCost : CostMJ;
        private double nextFireStep;
        internal HullInstallation Definition { get; }
        internal InstanceId Carrier { get; }
        internal int EquippedCount { get; private set; }
        internal double CostMJ { get; private set; }
        internal Vector3 LocalAim { get; private set; } = Vector3.forward;
        internal Vector3? Target { get; set; }
        internal InstanceId LockedTarget { get; set; }
        internal P3ShotStatus AimStatus { get; private set; } = P3ShotStatus.InvalidTarget;
        internal P3ShotStatus LastAttempt { get; private set; }
        internal P3Volley LastVolley { get; private set; }
        internal ShotOrigin? Pending { get; set; }
        internal bool RepeatAutomatic { get; set; }
        internal bool TrackAiTarget { get; set; }
        internal P3InstalledWeapon EquippedWeapon => representative;
        private readonly Action loadoutChanged;

        internal P3Mount(HullInstallation definition, InstanceId carrier = default, Action loadoutChanged = null)
        {
            Definition = definition;
            Carrier = carrier;
            this.loadoutChanged = loadoutChanged;
            slots = new P3InstalledWeapon[definition.Barrels];
        }

        internal P3InstalledWeapon At(int slot) => slots[slot];

        internal P3InstalledWeapon[] PrepareEquipmentStats(IReadOnlyList<P3ResolvedEffect> effects)
        {
            var candidate = (P3InstalledWeapon[])slots.Clone();
            for (int i = 0; i < candidate.Length; i++)
                if (candidate[i] is { } weapon)
                    candidate[i] = weapon.WithStats(P3EquipmentStats.Weapon(weapon.Model, Definition.Kind,
                        weapon.BaseStats, effects));
            if (!Validate(candidate, out _, out _, out _))
                throw new ArithmeticException("Invalid effective weapon installation.");
            return candidate;
        }

        internal void ApplyEquipmentStats(P3InstalledWeapon[] prepared)
        {
            ReportLoadoutChange(prepared);
            _ = Validate(prepared, out representative, out int occupied, out double cost);
            prepared.CopyTo(slots, 0);
            EquippedCount = occupied;
            CostMJ = cost;
        }
        internal bool Ready(int step) => !HasAction && EquippedCount > 0 && AimStatus == P3ShotStatus.None && step >= nextFireStep;

        internal void RefitSlots(P3WeaponRun weapons, int step, P3InstalledWeapon[] replacement)
        {
            if (HasAction) FinishAction(weapons, Carrier, step, P3ShotStatus.InvalidLoadout);
            if (!TryEquip(replacement)) throw new InvalidOperationException("Invalid prepared installation");
            if (representative == null) return;
            var stats = representative.Stats;
            double seconds = stats.Pattern?.CooldownSeconds ?? 60d / stats.RoundsPerMinute;
            nextFireStep = Math.Max(nextFireStep, After(step, seconds));
        }

        internal bool TrySetSlot(int slot, P3InstalledWeapon replacement)
        {
            if ((uint)slot >= (uint)slots.Length)
                return false;
            var candidate = (P3InstalledWeapon[])slots.Clone();
            candidate[slot] = replacement;
            return TryEquip(candidate);
        }

        internal Action<InstanceId> PermanentChanged;

        internal bool TryEquip(ReadOnlySpan<P3InstalledWeapon> candidate)
        {
            if (!Validate(candidate, out var first, out int occupied, out double cost))
                return false;
            if (HasAction)
                for (int i = 0; i < slots.Length; i++)
                    if (candidate[i] != slots[i])
                    {
                        cancellation = P3ShotStatus.InvalidLoadout;
                        break;
                    }
            ReportLoadoutChange(candidate);
            PermanentChanged?.Invoke(Carrier);
            candidate.CopyTo(slots);
            representative = first;
            EquippedCount = occupied;
            CostMJ = cost;
            Pending = null;
            return true;
        }

        private void ReportLoadoutChange(ReadOnlySpan<P3InstalledWeapon> candidate)
        {
            for (int i = 0; i < slots.Length; i++)
                if (candidate[i] != slots[i])
                {
                    loadoutChanged?.Invoke();
                    return;
                }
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
                    weapon.Stats.Guided?.Family != weapon.Model.BaseStats.Guided?.Family ||
                    weapon.Stats.Pattern?.Mode != weapon.Model.BaseStats.Pattern?.Mode ||
                    weapon.Stats.Pattern?.Sequence != weapon.Model.BaseStats.Pattern?.Sequence ||
                    !P3WeaponModel.Fits(weapon.Model.Calibre, Definition.Calibre))
                    return false;
                if (first != null && (weapon.Model.Id != first.Model.Id || weapon.Model.Calibre != first.Model.Calibre ||
                    !weapon.BaseStats.Matches(first.BaseStats) || !weapon.Stats.Matches(first.Stats)))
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

        private Vector3? AimPoint(CombatRun combat, in ShipSnapshot source)
        {
            if (!TrackAiTarget && FiringWeapon?.Stats.Guided == null && (!UsesPattern || !LockedTarget.IsValid))
                return Target;
            return combat.TryGetLivingP3Target(LockedTarget, out var target) &&
                (!TrackAiTarget && FiringWeapon?.Stats.Guided == null || target.Side != source.Side)
                ? target.Kinematics.Position : null;
        }

        internal void Track(CombatRun combat, in ShipSnapshot source)
        {
            Geometry(source.Kinematics, out var pivot, out var frame);
            var aim = AimPoint(combat, source);
            var offset = aim.GetValueOrDefault() - pivot;
            float distance = offset.magnitude;
            if (!aim.HasValue || !float.IsFinite(distance) || distance < 0.001f ||
                (FiringWeapon != null && distance > FiringWeapon.Stats.RangeMetres))
            {
                AimStatus = P3ShotStatus.InvalidTarget;
                return;
            }
            // Ordinary shots inherit the firing ship's velocity. Aim in that frame.
            var direction = offset / distance;
            if (TrackAiTarget && FiringWeapon is { } gun && gun.Model.Mechanism == P3WeaponMechanism.Ordinary &&
                combat.TryGetLivingP3Target(LockedTarget, out var moving) &&
                InterceptSolver.TrySolve(offset, moving.Kinematics.LinearVelocity - source.Kinematics.LinearVelocity,
                    gun.Stats.SpeedMetresPerSecond, gun.Stats.RangeMetres / gun.Stats.SpeedMetresPerSecond,
                    Definition.MuzzleOffset(0).z, out var intercept))
                direction = intercept.Direction;
            var desired = Quaternion.Inverse(frame) * direction;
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

        private Quaternion BarrelFrame(Quaternion frame) => frame * Quaternion.LookRotation(LocalAim, Vector3.up);

        internal (Vector3 Breech, Vector3 Muzzle, Vector3 Direction) Barrel(in ShipKinematics pose, int slot)
        {
            Geometry(pose, out var pivot, out var frame);
            var pointing = BarrelFrame(frame);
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
            in ShipSnapshot snapshot, int step, ShotOrigin origin, ref P3WeaponSpread spread,
            int releaseSlot = -1, double? releaseCost = null)
        {
            if (EquippedCount == 0)
                return P3ShotStatus.Empty;
            var firingSlots = FiringSlots;
            if (!Validate(firingSlots, out _, out _, out _))
                return P3ShotStatus.InvalidLoadout;
            if (step < nextFireStep)
                return P3ShotStatus.Cooldown;
            if (snapshot.Resources.LifeStatus != ShipLifeStatus.Alive || motor.HullCollider is not BoxCollider hull)
                return P3ShotStatus.InvalidLaunch;
            if (AimStatus != P3ShotStatus.None)
                return AimStatus;

            bool guided = FiringWeapon.Stats.Guided.HasValue;
            if (guided && !AimPoint(combat, snapshot).HasValue)
                return P3ShotStatus.InvalidTarget;
            int amount = releaseSlot < 0 ? EquippedCount : 1;
            var shots = guided ? null : new OrdinaryShot[amount];
            var ordnance = guided ? new GuidedLaunch[amount] : null;
            var tentativeSpread = spread;
            Geometry(snapshot.Kinematics, out _, out var frame);
            int count = 0;
            for (int i = 0; i < firingSlots.Length; i++)
            {
                if (firingSlots[i] == null || releaseSlot >= 0 && releaseSlot != i)
                    continue;
                var weapon = firingSlots[i];
                var stats = weapon.Stats;
                var (breech, muzzle, axis) = Barrel(snapshot.Kinematics, i);
                var direction = tentativeSpread.Sample(math.normalize((double3)(float3)axis), stats.SpreadDegrees,
                    out float deviation);
                var directionVector = (Vector3)(float3)direction;
                var safety = CheckBarrel(hull, frame, breech, muzzle, axis, directionVector, stats.RangeMetres);
                if (safety != P3ShotStatus.None)
                    return safety;
                if (stats.Guided is { } guidance)
                    ordnance[count] = new GuidedLaunch(snapshot.Id, snapshot.Side, origin, weapon.Model.Id,
                        Definition.Id, weapon.Id, i, (int)weapon.Model.Calibre, LockedTarget, (float3)muzzle,
                        direction, (float3)snapshot.Kinematics.LinearVelocity, stats.RangeMetres,
                        stats.ShieldDamageF, stats.HullDamageHP, guidance, stats.ShotCostMJ, stats.RoundsPerMinute);
                else
                    shots[count] = new OrdinaryShot(snapshot.Id, snapshot.Side, origin, weapon.Model.Id, Definition.Id,
                        weapon.Id, i, (int)weapon.Model.Calibre, (float3)muzzle, direction,
                        (float3)snapshot.Kinematics.LinearVelocity, stats.SpeedMetresPerSecond, stats.RangeMetres,
                        stats.SpreadDegrees, deviation, stats.ShieldDamageF, stats.HullDamageHP,
                        weapon.Model.Family == P3WeaponFamily.Ballistic ? ProjectileStyle.Cannon : ProjectileStyle.Laser);
                count++;
            }

            double cost = releaseCost ?? FiringCost;
            if (snapshot.P3WeaponEnergyMJ < cost)
                return P3ShotStatus.NoEnergy;
            var projectiles = new InstanceId[count];
            var source = snapshot.Id;
            bool spendingAttempted = false;
            bool Spend()
            {
                spendingAttempted = true;
                return cost == 0 || combat.TrySpendP3Energy(source, cost);
            }
            bool launched = guided
                ? flights.TryLaunchGuidedBatch(ordnance, projectiles, Spend)
                : flights.TryLaunchOrdinaryBatch(shots, projectiles, Spend);
            if (!launched)
                return spendingAttempted ? P3ShotStatus.NoEnergy : P3ShotStatus.InvalidLaunch;

            spread = tentativeSpread;
            var effective = FiringWeapon.Stats;
            if (!effective.Pattern.HasValue)
                nextFireStep = step + 60d / effective.RoundsPerMinute / MovementSimulation.StepSeconds;
            LastVolley = new P3Volley(source, Definition.Id, step, origin, cost, effective, projectiles);
            return P3ShotStatus.Fired;
        }

        internal void RejectOrigin() => LastAttempt = P3ShotStatus.InvalidOrigin;

        private P3ShotStatus CheckBarrel(BoxCollider hull, Quaternion frame, Vector3 breech, Vector3 muzzle,
            Vector3 axis, Vector3 direction, float range)
        {
            if (!P3MountAim.Contains(Definition, Quaternion.Inverse(frame) * direction))
                return P3ShotStatus.OutsideSector;
            return P3OwnHullLine.Blocked(hull, breech, axis, (muzzle - breech).magnitude) ||
                P3OwnHullLine.Blocked(hull, muzzle, direction, range) ? P3ShotStatus.SelfBlocked : P3ShotStatus.None;
        }
    }

    internal sealed class P3Battery
    {
        private readonly ShipMotor motor;
        private readonly FleetHullClass? hullClass;
        private bool piloted;
        internal IReadOnlyList<P3Mount> Mounts { get; }
        internal long LoadoutRevision { get; private set; }
        internal InstanceId Source => motor.Snapshot.Id;
        internal bool Destroyed => motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Destroyed;
        internal event Action<P3Volley> VolleyFired;

        internal P3Battery(ShipMotor motor, FleetHullClass? hullClass, IReadOnlyList<HullInstallation> definitions)
        {
            this.motor = motor;
            this.hullClass = hullClass;
            var mounts = new P3Mount[definitions.Count];
            for (int i = 0; i < mounts.Length; i++)
                mounts[i] = new P3Mount(definitions[i], motor.Snapshot.Id, LoadoutChanged);
            Mounts = Array.AsReadOnly(mounts);
        }

        private void LoadoutChanged() => LoadoutRevision++;

        internal bool Piloted
        {
            get => piloted;
            set
            {
                // Entering an already restored cockpit is not a transfer away.
                if (piloted != value)
                    CancelManual(loseControl: piloted);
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

        internal void CancelManual(bool loseControl = false)
        {
            foreach (var mount in Mounts)
            {
                if (mount.Pending == ShotOrigin.Manual)
                    mount.Pending = null;
                if (loseControl)
                    mount.CancelManualAction();
            }
        }

        internal void Tick(CombatRun combat, P3WeaponRun weapons, int step, ref P3WeaponSpread spread)
        {
            foreach (var mount in Mounts)
            {
                mount.Track(combat, motor.Snapshot);
                var pending = mount.Pending;
                mount.Pending = null;
                var origin = AllowedOrigin(mount);
                if (mount.HasAction || mount.UsesPattern)
                {
                    bool request = pending == origin || mount.RepeatAutomatic && origin == ShotOrigin.Automatic;
                    var result = mount.TickPattern(combat, weapons, motor, step, origin, request, ref spread);
                    if (result != null)
                        VolleyFired?.Invoke(result);
                    continue;
                }
                if (pending.HasValue && pending.Value != origin)
                {
                    mount.RejectOrigin();
                    continue;
                }
                if (!pending.HasValue && !(mount.RepeatAutomatic && origin == ShotOrigin.Automatic && mount.Ready(step)))
                    continue;
                var volley = mount.Fire(combat, weapons.Flights, motor, step, origin, ref spread);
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

        internal readonly int ImpactBegin, ImpactEnd;

        internal P3FlightResult(in FlightEnd flight, CombatDamage? damage, int impactBegin = 0, int impactEnd = 0)
        {
            Flight = flight;
            IncomingDirection = flight.Shot.Guided?.Direction ??
                math.normalizesafe(flight.Shot.Velocity, flight.Shot.Ordinary?.Launch.Direction ?? default);
            ImpactBegin = impactBegin;
            ImpactEnd = impactEnd;
            ShieldLostF = damage?.ShieldLost ?? 0;
            HullLostHP = damage?.HullLost ?? 0;
            Destroyed = damage?.Destroyed ?? false;
        }
    }

    internal sealed partial class P3WeaponRun : IDisposable
    {
        private readonly CombatRun combat;
        private readonly List<P3Battery> batteries = new();
        private readonly List<P3FlightResult> finished = new();
        private readonly List<GuidedImpact> impacts = new();
        private readonly List<int> blastCandidates = new();
        private Body[] bodies = new Body[8];
        private P3WeaponSpread spread;
        internal ulong Seed { get; }
        internal ulong SpreadState => spread.State;
        internal void RestoreSpread(ulong state) => spread = new P3WeaponSpread(state);
        internal ProjectileRun Flights { get; }
        internal P3FunctionalModules Modules { get; }
        internal P3RatingCache Ratings { get; }
        internal P3EquipmentRun Equipment { get; }
        internal P3AiRun Ai { get; private set; }
        internal P3ManeuverRun Maneuvers { get; private set; }
        internal event Action FlightsAdvanced;
        internal event Action<P3FlightResult> FlightFinished;
        internal event Action<FlightEnd> GuidedFinished;
        internal event Action<GuidedExplosion> Explosion;
        internal event Action<GuidedImpact> ExplosionImpact;
        internal P3BattleMetrics BattleMetrics { get; private set; }

        internal P3WeaponRun(CombatRun combat, int projectileCapacity = 32, bool elasticCapacity = true,
            ulong seed = 41, Algorithm algorithm = Algorithm.Grid)
        {
            this.combat = combat;
            Seed = seed;
            spread = new P3WeaponSpread(seed);
            Flights = new ProjectileRun(projectileCapacity, 8, combat.Movement.RunIds, algorithm, 128,
                elasticCapacity: elasticCapacity);
            Modules = new P3FunctionalModules(combat, this);
            Ratings = new P3RatingCache(this);
            Equipment = new P3EquipmentRun(combat, this);
            combat.Equipment = Equipment;
            combat.StepStarting += combat.CaptureOrdinaryStart;
            combat.OrdinaryFlightPhase += Advance;
            // Finish interrupted bursts and beams on their scheduled weapon tick.
            combat.StepCompleted += PublishFinished;
        }

        internal P3Battery Attach(ShipMotor motor, FleetHullClass? hullClass, IReadOnlyList<HullInstallation> mounts)
        {
            var battery = new P3Battery(motor, hullClass, mounts);
            foreach (var mount in battery.Mounts) mount.PermanentChanged = Ratings.Invalidate;
            batteries.Add(battery);
            return battery;
        }

        internal P3AiRun EnableAi(IP3AiBattleRating rating, bool stagger = true) =>
            Ai ??= new P3AiRun(combat, rating, stagger, batteries, (float)Flights.ArenaRadius);

        internal P3ManeuverRun EnableManeuvers(int seed, bool stagger = true, bool evasion = true, bool exhaustive = false) =>
            Maneuvers ??= new P3ManeuverRun(combat, Ai ?? throw new InvalidOperationException("Configure P3 AI first."),
                Flights, seed, stagger, evasion, exhaustive);

        internal IEnumerable<P3Mount> MountsOn(InstanceId carrier)
        {
            foreach (var battery in batteries)
                if (battery.Source == carrier)
                    foreach (var mount in battery.Mounts)
                        yield return mount;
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
            try
            {
                if (!mount.TrySetSlot(slot, Equipment.ForLoadout(mount, new P3InstalledWeapon(id, model, model.BaseStats))))
                    return false;
            }
            catch (ArithmeticException) { return false; }
            ids.Register(id);
            return true;
        }

        internal bool EquipVolley(P3Mount mount, P3WeaponModel model, P3WeaponStats stats, int count)
        {
            var ids = combat.Movement.RunIds;
            if (count < 1 || count > mount.Definition.Barrels || ids.LastReserved > long.MaxValue - count)
                return false;
            var loadout = new P3InstalledWeapon[mount.Definition.Barrels];
            if (model == null || !stats.IsValid)
                return false;
            try
            {
                for (int i = 0; i < count; i++)
                    loadout[i] = Equipment.ForLoadout(mount,
                        new P3InstalledWeapon(new InstanceId(ids.LastReserved + i + 1), model, stats));
            }
            catch (ArithmeticException) { return false; }
            if (!mount.TryEquip(loadout))
                return false;
            ids.Register(loadout[count - 1].Id);
            return true;
        }

        internal void CancelManual(bool loseControl = false)
        {
            foreach (var battery in batteries)
                battery.CancelManual(loseControl);
        }

        internal bool DamageGuided(InstanceId id, float hp, bool deferEvent = false)
        {
            if (!Flights.TryDamageGuided(id, hp, out var end))
                return false;
            if (end is FlightEnd intercepted)
            {
                if (deferEvent)
                    finished.Add(new P3FlightResult(intercepted, null));
                else
                    GuidedFinished?.Invoke(intercepted);
            }
            return true;
        }

        private void Advance()
        {
            long start = Clock.GetTimestamp();
            int step = combat.Movement.StepNumber;
            bool moduleTick = Modules.Count != 0 && step % P3FunctionalModules.UpdateTicks == 0;
            bool weaponTick = step % WeaponBattery.UpdateTicks == 0;
            int count = Flights.Count == 0 && !moduleTick && !(weaponTick && HasBeamMount())
                ? 0 : combat.WriteOrdinaryBodies(ref bodies);
            var metrics = new P3BattleMetrics { Targets = count, Ordinary = Flights.Count - Flights.GuidedCount };
            if (Flights.GuidedCount != 0)
            {
                for (int i = 0; i < Flights.Count; i++)
                    switch (Flights.At(i).Guided?.Launch.Parameters.Family)
                    {
                        case GuidedFamily.Missile: metrics.Missiles++; break;
                        case GuidedFamily.Torpedo: metrics.Torpedoes++; break;
                    }
            }

            Flights.AdvanceOrdinary(bodies, count);
            for (int i = 0; i < Flights.EventCount; i++)
            {
                ref readonly var end = ref Flights.Events[i];
                if (!end.Shot.IsGuided)
                {
                    finished.Add(new P3FlightResult(end, combat.ApplyOrdinaryContact(end)));
                    continue;
                }

                int impactBegin = impacts.Count;
                if (Detonates(end.Reason))
                    ResolveExplosion(new GuidedExplosion(end), count, ref metrics);
                finished.Add(new P3FlightResult(end, null, impactBegin, impacts.Count));
            }
            FlightsAdvanced?.Invoke();
            if (step % P3EquipmentRun.UpdateTicks == 0)
                Equipment.Tick();
            Ai?.UpdateStrategic(step);
            if (moduleTick)
                Modules.Tick(step, bodies, count);
            if (weaponTick)
            {
                BeginWeaponTick(count);
                Ai?.UpdateLocal(step);
                foreach (var battery in batteries)
                {
                    battery.Tick(combat, this, step, ref spread);
                    hasLosses |= battery.Destroyed;
                }
                WriteWeaponMetrics(ref metrics);
            }
            metrics.BattleTime = Clock.GetTimestamp() - start;
            BattleMetrics = metrics;
        }

        private static bool Detonates(EndReason reason) =>
            reason is EndReason.Hit or EndReason.Obstacle or EndReason.Proximity;

        private void ResolveExplosion(in GuidedExplosion explosion, int bodyCount, ref P3BattleMetrics metrics)
        {
            long start = Clock.GetTimestamp();
            metrics.Explosions++;
            var center = explosion.Position;
            var radius = (double)explosion.Radius;
            var shot = explosion.Flight.Shot;
            long raw = 0;
            metrics.BlastCandidates += Flights.QueryBodyBounds(bodies, bodyCount, center - radius,
                center + radius, blastCandidates, ref raw);
            // CombatRun writes Body snapshots in stable ID order.
            blastCandidates.Sort();
            foreach (int index in blastCandidates)
            {
                ref readonly var body = ref bodies[index];
                bool friendly = body.Side == shot.Side;
                if (friendly && body.IsArmedBase || !combat.TryGetLivingP3Target(body.Id, out _))
                    continue;

                metrics.BlastExact++;
                var closest = OrientedBoxContact.ClosestPoint(center, body, explosion.Flight.Time);
                double distance = math.distance(center, closest);
                if (distance >= radius)
                    continue;

                double factor = math.clamp(1 - distance / radius, 0, 1);
                float shield = (float)(shot.Shield * factor);
                float hull = friendly ? 0 : (float)(shot.Hull * factor);
                var damage = combat.ApplyExplosionImpact(explosion.Flight, body.Id, shield, hull);
                impacts.Add(new GuidedImpact(shot.Id, body, closest, distance, factor, shield, hull, damage));
                metrics.Impacts++;
            }
            metrics.BlastTime += Clock.GetTimestamp() - start;
        }

        private bool hasLosses;


        private void PublishFinished()
        {
            foreach (var result in finished)
            {
                var end = result.Flight;
                if (!end.Shot.IsGuided)
                {
                    FlightFinished?.Invoke(result);
                    continue;
                }
                GuidedFinished?.Invoke(end);
                if (Detonates(end.Reason))
                    Explosion?.Invoke(new GuidedExplosion(end));
                for (int i = result.ImpactBegin; i < result.ImpactEnd; i++)
                    ExplosionImpact?.Invoke(impacts[i]);
            }
            finished.Clear();
            impacts.Clear();
            Modules.Publish();
            PublishWeaponEvents();
            if (hasLosses)
            {
                batteries.RemoveAll(b => b.Destroyed);
                hasLosses = false;
            }
        }

        public void Dispose()
        {
            combat.StepStarting -= combat.CaptureOrdinaryStart;
            combat.OrdinaryFlightPhase -= Advance;

            combat.StepCompleted -= PublishFinished;
            Modules.Dispose();
            Equipment.Dispose();
            Maneuvers?.Dispose();
            Ai?.Dispose();
            if (combat.Equipment == Equipment)
                combat.Equipment = null;
        }
    }
}
