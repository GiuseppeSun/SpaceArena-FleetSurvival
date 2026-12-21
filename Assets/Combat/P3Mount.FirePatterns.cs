using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum P3MountPhase { Ready, Charging, ActiveBeam, Burst, SequentialVolley, Cooldown }
    internal enum P3ActionEventKind { Started, Finished, Cancelled }

    internal readonly struct P3WeaponActionEvent
    {
        internal readonly InstanceId Source;
        internal readonly DefinitionId Installation, Model;
        internal readonly int Step;
        internal readonly ShotOrigin Origin;
        internal readonly P3MountPhase Phase;
        internal readonly P3ActionEventKind Kind;
        internal readonly P3ShotStatus Reason;

        internal P3WeaponActionEvent(InstanceId source, DefinitionId installation, DefinitionId model, int step,
            ShotOrigin origin, P3MountPhase phase, P3ActionEventKind kind, P3ShotStatus reason)
        {
            Source = source;
            Installation = installation;
            Model = model;
            Step = step;
            Origin = origin;
            Phase = phase;
            Kind = kind;
            Reason = reason;
        }
    }

    internal sealed class P3MountSnapshot
    {
        internal InstanceId Source { get; }
        internal DefinitionId Installation { get; }
        internal IReadOnlyList<P3InstalledWeapon> Equipped { get; }
        internal P3MountPhase Phase { get; }
        internal ShotOrigin? Origin { get; }
        internal ShotOrigin? Pending { get; }
        internal bool RepeatAutomatic { get; }
        internal InstanceId LockedTarget { get; }
        internal Vector3? TargetPoint { get; }
        internal Vector3 LocalAim { get; }
        internal P3WeaponStats? ActiveStats { get; }
        internal DefinitionId? ActiveModel { get; }
        internal double NextStep { get; }
        internal double ChargeSeconds { get; }
        internal double BeamSecondsRemaining { get; }
        internal IReadOnlyList<double3> BeamOffsets { get; }
        internal int Fired { get; }
        internal int Remaining { get; }
        internal int NextBarrel { get; }
        internal bool Prepaid => Phase == P3MountPhase.SequentialVolley;
        internal P3ShotStatus? Cancellation { get; }

        internal P3MountSnapshot(InstanceId source, P3Mount mount, P3InstalledWeapon[] equipped, P3MountPhase phase,
            ShotOrigin? origin, P3InstalledWeapon activeWeapon, double nextStep, double chargeSeconds, double beamSeconds,
            double3[] offsets, int fired, int remaining, int nextBarrel, P3ShotStatus? cancellation)
        {
            Source = source;
            Installation = mount.Definition.Id;
            Equipped = Array.AsReadOnly((P3InstalledWeapon[])equipped.Clone());
            Phase = phase;
            Origin = origin;
            Pending = mount.Pending;
            RepeatAutomatic = mount.RepeatAutomatic;
            LockedTarget = mount.LockedTarget;
            TargetPoint = mount.Target;
            LocalAim = mount.LocalAim;
            ActiveStats = activeWeapon?.Stats;
            ActiveModel = activeWeapon?.Model.Id;
            NextStep = nextStep;
            ChargeSeconds = chargeSeconds;
            BeamSecondsRemaining = beamSeconds;
            BeamOffsets = Array.AsReadOnly(offsets ?? Array.Empty<double3>());
            Fired = fired;
            Remaining = remaining;
            NextBarrel = nextBarrel;
            Cancellation = cancellation;
        }
    }

    internal sealed partial class P3Mount
    {
        private const double WeaponSeconds = WeaponBattery.UpdateTicks * MovementSimulation.StepSeconds;
        private P3MountPhase action;
        private ShotOrigin actionOrigin;
        private P3InstalledWeapon actionWeapon;
        private P3InstalledWeapon[] actionSlots;
        private double actionCost;
        private P3ShotStatus? cancellation;
        private double beamSeconds, nextActionStep;
        private double3[] beamOffsets;
        private int startedStep, performed, nextBarrel = -1;

        [Serializable]
        internal sealed class SavedMount
        {
            public string Installation;
            public string[] Models;
            public long[] Weapons;
            public long TargetShip;
            public bool HasTarget, Repeat, Track;
            public Vector3 Target, Aim;
            public P3MountPhase Action;
            public ShotOrigin Origin;
            public int Started, Performed, NextBarrel, BarrelCount, Cancellation, Pending;
            public double FireAt, ActionAt, Cost, BeamSeconds;
            public double3[] Offsets;
        }

        internal SavedMount CaptureForSave() => new()
        {
            Installation = Definition.Id.Value,
            Models = Array.ConvertAll(slots, slot => slot?.Model.Id.Value ?? ""),
            Weapons = Array.ConvertAll(slots, slot => slot?.Id.Value ?? 0L),
            TargetShip = LockedTarget.Value,
            HasTarget = Target.HasValue, Target = Target.GetValueOrDefault(), Aim = LocalAim,
            Repeat = RepeatAutomatic, Track = TrackAiTarget, Action = action, Origin = actionOrigin,
            Started = startedStep, Performed = performed, NextBarrel = nextBarrel, BarrelCount = actionBarrelCount,
            Cancellation = cancellation.HasValue ? (int)cancellation.Value : -1,
            Pending = Pending.HasValue ? (int)Pending.Value : -1,
            FireAt = nextFireStep, ActionAt = nextActionStep, Cost = actionCost, BeamSeconds = beamSeconds,
            Offsets = beamOffsets == null ? Array.Empty<double3>() : (double3[])beamOffsets.Clone()
        };

        internal void RestoreFromSave(SavedMount row, P3EquipmentRun equipment, long lastId, HashSet<long> used,
            Func<long, bool> living, int step)
        {
            if (row == null || row.Installation != Definition.Id.Value || row.Models == null || row.Weapons == null ||
                row.Models.Length != slots.Length || row.Weapons.Length != slots.Length ||
                !double.IsFinite(row.FireAt) || row.FireAt < 0 || !double.IsFinite(row.ActionAt) || row.ActionAt < 0 ||
                !double.IsFinite(row.Cost) || row.Cost < 0 || !double.IsFinite(row.BeamSeconds) || row.BeamSeconds < 0 ||
                !Enum.IsDefined(typeof(P3MountPhase), row.Action) || row.Action == P3MountPhase.Cooldown ||
                row.Started < 0 || row.Started > step || row.Performed < 0 ||
                row.BarrelCount < 0 || row.BarrelCount > slots.Length || row.NextBarrel < -1 ||
                row.NextBarrel >= slots.Length || row.TargetShip < 0 || row.TargetShip > lastId ||
                !Body.Finite((double3)(float3)row.Target) || !Body.Finite((double3)(float3)row.Aim) ||
                row.Aim.sqrMagnitude < .5f || row.Offsets == null || row.Offsets.Length > slots.Length ||
                Array.Exists(row.Offsets, value => !Body.Finite(value)))
                throw new ArgumentException("Invalid installation snapshot.");
            var models = SurvivalCatalog.Stock.P3Weapons.Models;
            var restored = new P3InstalledWeapon[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                if (row.Weapons[i] == 0 && string.IsNullOrEmpty(row.Models[i])) continue;
                var model = models.FirstOrDefault(m => m.Id.Value == row.Models[i]);
                if (model == null || row.Weapons[i] <= 0 || row.Weapons[i] > lastId || !used.Add(row.Weapons[i]))
                    throw new ArgumentException("Invalid installed weapon.");
                restored[i] = equipment.ForLoadout(this,
                    new P3InstalledWeapon(new InstanceId(row.Weapons[i]), model, model.BaseStats));
            }
            if (!TryEquip(restored) || row.Action != P3MountPhase.Ready && representative?.Stats.Pattern == null)
                throw new ArgumentException("Invalid saved weapon action.");
            LocalAim = row.Aim.normalized;
            LockedTarget = living(row.TargetShip) ? new InstanceId(row.TargetShip) : default;
            Target = row.HasTarget ? row.Target : null;
            TrackAiTarget = row.Track;
            RepeatAutomatic = row.Repeat;
            Pending = row.Pending == (int)ShotOrigin.Automatic ? ShotOrigin.Automatic : null;
            nextFireStep = row.FireAt;
            if (row.Action == P3MountPhase.Ready) return;
            if (row.Origin is not (ShotOrigin.Automatic or ShotOrigin.Manual) ||
                row.Cancellation != -1 && !Enum.IsDefined(typeof(P3ShotStatus), row.Cancellation))
                throw new ArgumentException("Invalid saved weapon origin.");
            action = row.Action;
            actionOrigin = row.Origin;
            actionWeapon = representative;
            actionSlots = (P3InstalledWeapon[])slots.Clone();
            actionCost = row.Cost;
            actionBarrelCount = row.BarrelCount;
            // A sequential salvo paid for all barrels on the first release. Resume its
            // remaining barrels only, without restoring a trigger or debiting again.
            bool paid = action == P3MountPhase.SequentialVolley;
            if (paid && (representative.Stats.Pattern?.Sequence != P3BarrelSequence.Sequential ||
                row.BarrelCount != EquippedCount || row.Performed < 1 || row.Performed >= EquippedCount ||
                row.NextBarrel < 0 || slots[row.NextBarrel] == null ||
                Array.FindAll(slots, x => x != null)[row.Performed] != slots[row.NextBarrel]))
                throw new ArgumentException("Invalid prepaid salvo.");
            cancellation = row.Origin == ShotOrigin.Manual && !paid ? P3ShotStatus.InvalidOrigin :
                row.Cancellation < 0 ? null : (P3ShotStatus)row.Cancellation;
            beamSeconds = row.BeamSeconds;
            nextActionStep = row.ActionAt;
            beamOffsets = row.Offsets.Length == 0 ? null : row.Offsets;
            startedStep = row.Started;
            performed = row.Performed;
            nextBarrel = row.NextBarrel;
        }

        internal P3InstalledWeapon ActiveBarrel(int slot) => FiringSlots[slot];
        internal double ActionAt => nextActionStep;
        internal ShotOrigin ActiveOrigin => actionOrigin;
        internal P3BeamRay CurrentRay(in ShipKinematics pose,int slot)
        {
            var b=Barrel(pose,slot);
            var gun=FiringSlots[slot];
            var direction=b.Direction;
            if(gun.Stats.SpreadDegrees!=0 && beamOffsets!=null)
            {
                Geometry(pose,out _,out var frame);
                direction=BarrelFrame(frame)*(Vector3)(float3)beamOffsets[slot];
            }
            return new P3BeamRay(gun,(float3)b.Muzzle,math.normalize((double3)(float3)direction));
        }

        internal double FireAt => nextFireStep;
        internal int ActionStart => startedStep;
        internal int NextSlot => nextBarrel;
        internal bool HasAction => action != P3MountPhase.Ready;
        internal bool UsesPattern => representative?.Stats.Pattern.HasValue == true;
        internal bool IsBeamMount => representative?.Stats.Pattern?.IsBeam == true;

        internal P3MountPhase Phase(int step) => HasAction ? action :
            step < nextFireStep ? P3MountPhase.Cooldown : P3MountPhase.Ready;

        internal P3MountSnapshot Snapshot(InstanceId source, int step)
        {
            var pattern = actionWeapon?.Stats.Pattern;
            double charged = action == P3MountPhase.Charging
                ? Math.Min(pattern.Value.DurationSeconds, (step - startedStep) * MovementSimulation.StepSeconds) : 0;
            int remaining = action switch
            {
                P3MountPhase.Burst => pattern.Value.Shots - performed,
                P3MountPhase.SequentialVolley => actionBarrelCount - performed,
                _ => 0
            };
            return new P3MountSnapshot(source, this, slots, Phase(step), HasAction ? actionOrigin : null,
                actionWeapon, HasAction ? nextActionStep : nextFireStep, charged, beamSeconds, beamOffsets,
                performed, remaining, nextBarrel, cancellation);
        }

        internal void CancelManualAction()
        {
            if (HasAction && actionOrigin == ShotOrigin.Manual)
                cancellation = P3ShotStatus.InvalidOrigin;
        }

        private int actionBarrelCount;
        private static double After(int step, double seconds) => step + seconds / MovementSimulation.StepSeconds;
        private static bool Due(int step, double deadline) => step + 1e-8 >= deadline;

        internal P3Volley TickPattern(CombatRun combat, P3WeaponRun weapons, ShipMotor motor, int step,
            ShotOrigin origin, bool request, ref P3WeaponSpread spread)
        {
            var snapshot = motor.Snapshot;
            if (HasAction)
            {
                ContinueAction(combat, weapons, motor, snapshot, step, origin, request, ref spread);
                return LastAttempt == P3ShotStatus.Fired && LastVolley?.Step == step ? LastVolley : null;
            }
            if (!request)
                return null;
            if (step < nextFireStep)
            {
                LastAttempt = P3ShotStatus.Cooldown;
                return null;
            }

            var pattern = representative.Stats.Pattern.Value;
            if (pattern.IsBeam)
            {
                StartBeam(combat, weapons, motor, snapshot, step, origin, pattern, ref spread);
                return LastAttempt == P3ShotStatus.Fired && LastVolley?.Step == step ? LastVolley : null;
            }

            if (pattern.Sequence == P3BarrelSequence.Sequential)
            {
                var tentative = spread;
                LastAttempt = CheckPatternBarrels(motor, snapshot, false, ref tentative, null, null);
                if (LastAttempt != P3ShotStatus.None)
                    return null;
                LastAttempt = TryFire(combat, weapons.Flights, motor, snapshot, step, origin, ref spread,
                    OccupiedAfter(-1), CostMJ);
                if (LastAttempt != P3ShotStatus.Fired)
                    return null;
                BeginAction(weapons, snapshot.Id, step, origin, P3MountPhase.SequentialVolley, pattern.BarrelIntervalSeconds);
                performed = 1;
                nextBarrel = OccupiedAfter(OccupiedAfter(-1));
                if (nextBarrel < 0)
                    FinishAction(weapons, snapshot.Id, step, P3ShotStatus.None);
                return LastVolley;
            }

            LastAttempt = TryFire(combat, weapons.Flights, motor, snapshot, step, origin, ref spread);
            if (LastAttempt != P3ShotStatus.Fired)
                return null;
            if (pattern.Mode == P3FireMode.Burst)
            {
                BeginAction(weapons, snapshot.Id, step, origin, P3MountPhase.Burst, pattern.ShotIntervalSeconds);
                performed = 1;
                if (performed == pattern.Shots)
                    FinishAction(weapons, snapshot.Id, step, P3ShotStatus.None);
            }
            else
                nextFireStep = After(step, pattern.CooldownSeconds);
            return LastVolley;
        }

        private int OccupiedAfter(int previous)
        {
            for (int i = previous + 1; i < slots.Length; i++)
                if (slots[i] != null) return i;
            return -1;
        }

        private void BeginAction(P3WeaponRun weapons, InstanceId source, int step, ShotOrigin origin,
            P3MountPhase phase, double delay)
        {
            action = phase;
            actionOrigin = origin;
            actionWeapon = representative;
            actionSlots = (P3InstalledWeapon[])slots.Clone();
            actionCost = CostMJ;
            actionBarrelCount = EquippedCount;
            startedStep = step;
            nextActionStep = After(step, delay);
            performed = 0;
            weapons.RecordAction(new P3WeaponActionEvent(source, Definition.Id, actionWeapon.Model.Id, step,
                actionOrigin, action, P3ActionEventKind.Started, P3ShotStatus.None));
        }

        private void FinishAction(P3WeaponRun weapons, InstanceId source, int step, P3ShotStatus reason)
        {
            var kind = reason == P3ShotStatus.None ? P3ActionEventKind.Finished : P3ActionEventKind.Cancelled;
            weapons.RecordAction(new P3WeaponActionEvent(source, Definition.Id, actionWeapon.Model.Id, step,
                actionOrigin, action, kind, reason));
            bool failedCharge = action == P3MountPhase.Charging && kind == P3ActionEventKind.Cancelled;
            nextFireStep = failedCharge ? step + WeaponBattery.UpdateTicks :
                After(step, actionWeapon.Stats.Pattern.Value.CooldownSeconds);
            action = P3MountPhase.Ready;
            actionWeapon = null;
            actionSlots = null;
            cancellation = null;
            nextBarrel = -1;
            beamSeconds = 0;
            beamOffsets = null;
        }

        private void ContinueAction(CombatRun combat, P3WeaponRun weapons, ShipMotor motor,
            in ShipSnapshot snapshot, int step, ShotOrigin origin, bool request, ref P3WeaponSpread spread)
        {
            var failure = cancellation ?? (snapshot.Resources.LifeStatus != ShipLifeStatus.Alive
                ? P3ShotStatus.InvalidLaunch : origin != actionOrigin ? P3ShotStatus.InvalidOrigin : P3ShotStatus.None);
            if (failure != P3ShotStatus.None)
            {
                LastAttempt = failure;
                FinishAction(weapons, snapshot.Id, step, failure);
                return;
            }
            if (!Due(step, nextActionStep))
                return;
            var pattern = actionWeapon.Stats.Pattern.Value;
            switch (action)
            {
                case P3MountPhase.Charging:
                    LastAttempt = FireBeam(combat, weapons, motor, snapshot, step, origin, pattern.Mode, 0, null, ref spread);
                    break;
                case P3MountPhase.ActiveBeam:
                    double slice = Math.Min(WeaponSeconds, beamSeconds);
                    LastAttempt = FireBeam(combat, weapons, motor, snapshot, step, origin, pattern.Mode, slice, beamOffsets, ref spread);
                    if (LastAttempt == P3ShotStatus.Fired)
                    {
                        beamSeconds = Math.Max(0, pattern.DurationSeconds - ++performed * WeaponSeconds);
                        if (beamSeconds > 0)
                        {
                            nextActionStep = step + WeaponBattery.UpdateTicks;
                            return;
                        }
                    }
                    break;
                case P3MountPhase.Burst:
                    LastAttempt = request ? TryFire(combat, weapons.Flights, motor, snapshot, step, origin, ref spread)
                        : P3ShotStatus.InvalidOrigin;
                    if (LastAttempt == P3ShotStatus.Fired && ++performed < pattern.Shots)
                    {
                        ScheduleNext(step, pattern.ShotIntervalSeconds);
                        return;
                    }
                    break;
                case P3MountPhase.SequentialVolley:
                    LastAttempt = TryFire(combat, weapons.Flights, motor, snapshot, step, origin, ref spread, nextBarrel, 0);
                    if (LastAttempt == P3ShotStatus.Fired)
                    {
                        performed++;
                        nextBarrel = OccupiedAfter(nextBarrel);
                        if (nextBarrel >= 0)
                        {
                            ScheduleNext(step, pattern.BarrelIntervalSeconds);
                            return;
                        }
                    }
                    break;
            }
            FinishAction(weapons, snapshot.Id, step, LastAttempt == P3ShotStatus.Fired ? P3ShotStatus.None : LastAttempt);
        }

        private void ScheduleNext(int step, double interval) =>
            nextActionStep = Math.Max(step + 1d, nextActionStep + interval / MovementSimulation.StepSeconds);

        private void StartBeam(CombatRun combat, P3WeaponRun weapons, ShipMotor motor, in ShipSnapshot snapshot,
            int step, ShotOrigin origin, P3FirePattern pattern, ref P3WeaponSpread spread)
        {
            if (pattern.Mode == P3FireMode.Charged)
            {
                var tentative = spread;
                LastAttempt = CheckPatternBarrels(motor, snapshot, true, ref tentative, null, null, sample: false);
                if (LastAttempt == P3ShotStatus.None)
                {
                    BeginAction(weapons, snapshot.Id, step, origin, P3MountPhase.Charging, pattern.DurationSeconds);
                    LastAttempt = P3ShotStatus.Charging;
                }
                return;
            }

            bool continuous = pattern.Mode == P3FireMode.Continuous;
            double slice = continuous ? Math.Min(WeaponSeconds, pattern.DurationSeconds) : 0;
            var offsets = continuous ? new double3[slots.Length] : null;
            LastAttempt = FireBeam(combat, weapons, motor, snapshot, step, origin, pattern.Mode, slice, offsets,
                ref spread, captureOffsets: continuous);
            if (LastAttempt != P3ShotStatus.Fired)
                return;
            if (continuous)
            {
                beamOffsets = offsets;
                performed = 1;
                beamSeconds = Math.Max(0, pattern.DurationSeconds - slice);
                if (beamSeconds > 0)
                    return;
                FinishAction(weapons, snapshot.Id, step, P3ShotStatus.None);
            }
            else
                nextFireStep = After(step, pattern.CooldownSeconds);
        }

        private P3ShotStatus FireBeam(CombatRun combat, P3WeaponRun weapons, ShipMotor motor, in ShipSnapshot snapshot,
            int step, ShotOrigin origin, P3FireMode mode, double seconds, double3[] offsets, ref P3WeaponSpread spread,
            bool captureOffsets = false)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var tentative = spread;
            var rays = new P3BeamRay[EquippedCount];
            var status = CheckPatternBarrels(motor, snapshot, true, ref tentative, rays, offsets, captureOffsets);
            if (status != P3ShotStatus.None)
                return status;
            double scale = mode == P3FireMode.Continuous ? seconds : 1;
            double cost = FiringCost * scale;
            Span<(InstanceId Target, double3 End, double3 Normal, bool Blocked)> contacts =
                stackalloc (InstanceId, double3, double3, bool)[rays.Length];
            if (mode != P3FireMode.Continuous)
                for (int i = 0; i < rays.Length; i++)
                    contacts[i] = weapons.TraceBeam(rays[i], snapshot, origin);
            if (snapshot.P3WeaponEnergyMJ < cost || !combat.TrySpendP3Energy(snapshot.Id, cost))
                return P3ShotStatus.NoEnergy;
            spread = tentative;
            if (captureOffsets)
                BeginAction(weapons, snapshot.Id, step, origin, P3MountPhase.ActiveBeam, WeaponSeconds);
            if (mode == P3FireMode.Continuous)
                for (int i = 0; i < rays.Length; i++)
                    contacts[i] = weapons.TraceBeam(rays[i], snapshot, origin);
            var stats = FiringWeapon.Stats;
            for (int i = 0; i < rays.Length; i++)
                weapons.ApplyBeam(rays[i], snapshot, Definition.Id, origin, mode, seconds, step, cost / rays.Length,
                    (float)(stats.ShieldDamageF * scale), (float)(stats.HullDamageHP * scale), contacts[i]);
            weapons.RecordBeamTime(System.Diagnostics.Stopwatch.GetTimestamp() - start);
            LastVolley = new P3Volley(snapshot.Id, Definition.Id, step, origin, cost, stats, Array.Empty<InstanceId>());
            return P3ShotStatus.Fired;
        }

        private P3ShotStatus CheckPatternBarrels(ShipMotor motor, in ShipSnapshot snapshot, bool beam,
            ref P3WeaponSpread generator, P3BeamRay[] rays, double3[] offsets, bool captureOffsets = false,
            bool sample = true)
        {
            if (snapshot.Resources.LifeStatus != ShipLifeStatus.Alive || motor.HullCollider is not BoxCollider hull)
                return P3ShotStatus.InvalidLaunch;
            if (AimStatus != P3ShotStatus.None)
                return AimStatus;
            Geometry(snapshot.Kinematics, out _, out var frame);
            var pointing = BarrelFrame(frame);
            int emitted = 0;
            var firingSlots = FiringSlots;
            for (int i = 0; i < firingSlots.Length; i++)
            {
                var weapon = firingSlots[i];
                if (weapon == null)
                    continue;
                var (breech, muzzle, axis) = Barrel(snapshot.Kinematics, i);
                var worldAxis = math.normalize((double3)(float3)axis);
                var direction = worldAxis;
                if (sample && beam && weapon.Stats.SpreadDegrees != 0)
                {
                    var local = offsets != null && !captureOffsets ? offsets[i]
                        : generator.Sample(new double3(0, 0, 1), weapon.Stats.SpreadDegrees, out _);
                    if (captureOffsets)
                        offsets[i] = local;
                    direction = math.normalize((double3)(float3)(pointing * (Vector3)(float3)local));
                }
                else if (sample && !beam)
                    direction = generator.Sample(worldAxis, weapon.Stats.SpreadDegrees, out _);
                var safety = CheckBarrel(hull, frame, breech, muzzle, axis, (Vector3)(float3)direction,
                    weapon.Stats.RangeMetres);
                if (safety != P3ShotStatus.None)
                    return safety;
                if (rays != null)
                    rays[emitted++] = new P3BeamRay(weapon, (float3)muzzle, direction);
            }
            return P3ShotStatus.None;
        }
    }
}
