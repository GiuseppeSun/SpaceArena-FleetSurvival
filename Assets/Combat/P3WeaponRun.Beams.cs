using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using Unity.Mathematics;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.Combat
{
    internal readonly struct P3BeamRay
    {
        internal readonly P3InstalledWeapon Weapon;
        internal readonly double3 Start, Direction;

        internal P3BeamRay(P3InstalledWeapon weapon, double3 start, double3 direction)
        {
            Weapon = weapon;
            Start = start;
            Direction = direction;
        }
    }

    internal enum P3BeamContact { Miss, Blocked, Hit }

    internal readonly struct P3BeamEvent
    {
        internal readonly int Step;
        internal readonly InstanceId Source, Barrel, Target;
        internal readonly ShipSide Side;
        internal readonly ShotOrigin Origin;
        internal readonly DefinitionId Model, Installation;
        internal readonly P3WeaponFamily Family;
        internal readonly InstallationCalibre Calibre;
        internal readonly P3FireMode Mode;
        internal readonly double3 Start, Direction, End, Normal;
        internal double3? ContactPoint => Contact == P3BeamContact.Miss ? null : End;
        internal readonly P3BeamContact Contact;
        internal readonly double Seconds, CostMJ;
        internal readonly float ShieldF, HullHP, ShieldLostF, HullLostHP;
        internal readonly bool Destroyed;

        internal P3BeamEvent(in P3BeamRay ray, in ShipSnapshot source, DefinitionId installation, ShotOrigin origin,
            P3FireMode mode, int step, double seconds, double cost, float shield, float hull,
            (InstanceId Target, double3 End, double3 Normal, bool Blocked) contact, CombatDamage? damage)
        {
            Step = step;
            Source = source.Id;
            Barrel = ray.Weapon.Id;
            Target = contact.Target;
            Side = source.Side;
            Origin = origin;
            Model = ray.Weapon.Model.Id;
            Installation = installation;
            Family = ray.Weapon.Model.Family;
            Calibre = ray.Weapon.Model.Calibre;
            Mode = mode;
            Start = ray.Start;
            Direction = ray.Direction;
            End = contact.End;
            Normal = contact.Normal;
            Contact = !Target.IsValid ? P3BeamContact.Miss : contact.Blocked ? P3BeamContact.Blocked : P3BeamContact.Hit;
            Seconds = seconds;
            CostMJ = cost;
            ShieldF = shield;
            HullHP = hull;
            ShieldLostF = damage?.ShieldLost ?? 0;
            HullLostHP = damage?.HullLost ?? 0;
            Destroyed = damage?.Destroyed ?? false;
        }
    }

    internal sealed partial class P3WeaponRun
    {
        private readonly List<(P3BeamEvent? Beam, P3WeaponActionEvent? Action)> weaponEvents = new();
        private P3BattleMetrics weaponMetrics;
        private int weaponBodyCount;
        private long weaponStart;
        internal event Action<P3BeamEvent> BeamApplied;
        internal event Action<P3WeaponActionEvent> ActionChanged;

        internal (int Step, ulong SpreadState, IReadOnlyList<P3MountSnapshot> Mounts) CaptureWeaponState()
        {
            int step = combat.Movement.StepNumber;
            var mounts = new List<P3MountSnapshot>();
            foreach (var battery in batteries)
                foreach (var mount in battery.Mounts)
                    mounts.Add(mount.Snapshot(battery.Source, step));
            return (step, SpreadState, mounts.AsReadOnly());
        }

        // A paused restore has no populated broad phase. Scan a private snapshot with B's ray query.
        internal P3BeamEvent InspectBeam(P3Mount mount,in ShipSnapshot source,int slot)
        {
            var copy=Array.Empty<Body>();
            int count=combat.WriteOrdinaryBodies(ref copy);
            var ray=mount.CurrentRay(source.Kinematics,slot);
            long candidates=0,exact=0;
            var hit=Flights.TraceDirectRay(copy,count,source.Id,source.Side,mount.ActiveOrigin,
                ray.Start,ray.Direction,ray.Weapon.Stats.RangeMetres,Living,ref candidates,ref exact,true);
            return new P3BeamEvent(ray,source,mount.Definition.Id,mount.ActiveOrigin,P3FireMode.Continuous,
                combat.Movement.StepNumber,0,0,0,0,hit,null);
        }

        private bool HasBeamMount()
        {
            foreach (var battery in batteries)
                foreach (var mount in battery.Mounts)
                    if (mount.IsBeamMount)
                        return true;
            return false;
        }

        private void BeginWeaponTick(int count)
        {
            weaponBodyCount = count;
            weaponMetrics = default;
            weaponStart = Clock.GetTimestamp();
        }

        private void WriteWeaponMetrics(ref P3BattleMetrics metrics)
        {
            foreach (var battery in batteries)
                foreach (var mount in battery.Mounts)
                {
                    metrics.Installations++;
                    switch (mount.Phase(combat.Movement.StepNumber))
                    {
                        case P3MountPhase.ActiveBeam: metrics.ActiveBeams++; break;
                        case P3MountPhase.Charging: metrics.Charging++; break;
                        case P3MountPhase.Burst: metrics.Bursts++; break;
                        case P3MountPhase.SequentialVolley: metrics.Sequential++; break;
                    }
                }
            metrics.BeamImpulses = weaponMetrics.BeamImpulses;
            metrics.BeamHits = weaponMetrics.BeamHits;
            metrics.BeamCandidates = weaponMetrics.BeamCandidates;
            metrics.BeamExact = weaponMetrics.BeamExact;
            metrics.BeamTime = weaponMetrics.BeamTime;
            metrics.WeaponTime = Clock.GetTimestamp() - weaponStart;
        }

        internal void RecordBeamTime(long ticks) => weaponMetrics.BeamTime += ticks;
        internal void RecordAction(in P3WeaponActionEvent action) => weaponEvents.Add((null, action));

        private bool Living(InstanceId id) => combat.TryGetLivingP3Target(id, out _);

        internal (InstanceId Target, double3 End, double3 Normal, bool Blocked) TraceBeam(in P3BeamRay ray,
            in ShipSnapshot source, ShotOrigin origin) =>
            Flights.TraceDirectRay(bodies, weaponBodyCount, source.Id, source.Side, origin,
                ray.Start, ray.Direction, ray.Weapon.Stats.RangeMetres, Living,
                ref weaponMetrics.BeamCandidates, ref weaponMetrics.BeamExact);

        internal void ApplyBeam(in P3BeamRay ray, in ShipSnapshot source, DefinitionId installation,
            ShotOrigin origin, P3FireMode mode, double seconds, int step, double cost, float shield, float hull,
            (InstanceId Target, double3 End, double3 Normal, bool Blocked) contact)
        {
            CombatDamage? damage = contact.Target.IsValid && !contact.Blocked
                ? combat.ApplyBeamContact(source.Id, contact.Target, shield, hull) : null;
            if (mode != P3FireMode.Continuous) weaponMetrics.BeamImpulses++;
            if (contact.Target.IsValid && !contact.Blocked) weaponMetrics.BeamHits++;
            weaponEvents.Add((new P3BeamEvent(ray, source, installation, origin, mode, step, seconds, cost,
                shield, hull, contact, damage), null));
        }

        private void PublishWeaponEvents()
        {
            foreach (var entry in weaponEvents)
            {
                if (entry.Beam is { } beam) BeamApplied?.Invoke(beam);
                if (entry.Action is { } action) ActionChanged?.Invoke(action);
            }
            weaponEvents.Clear();
        }
    }
}
