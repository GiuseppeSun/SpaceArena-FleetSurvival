using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum MixedLane { Battle, SmallAlly, LargeAlly, AlliedBase }

    internal readonly struct FleetComposition
    {
        internal readonly int Fighters, Frigates;

        internal FleetComposition(int fighters, int frigates)
        {
            Fighters = fighters;
            Frigates = frigates;
        }
    }

    internal readonly struct LiveFleetStrength
    {
        internal readonly FleetComposition Composition;
        internal readonly float Shield, Hull, WeaponEnergyJoules;

        internal LiveFleetStrength(FleetComposition composition, float shield, float hull, float energy)
        {
            Composition = composition;
            Shield = shield;
            Hull = hull;
            WeaponEnergyJoules = energy;
        }
    }

    internal readonly struct MixedCapacity
    {
        internal readonly int BodySlots, ProjectileSlots;

        internal MixedCapacity(int bodySlots, int projectileSlots)
        {
            BodySlots = bodySlots;
            ProjectileSlots = projectileSlots;
        }
    }

    internal sealed class MixedRun : IDisposable
    {
        internal sealed class Participant
        {
            internal readonly ShipMotor Motor;
            internal readonly ShipContactClass Class;
            internal InstanceId Id => Motor.Snapshot.Id;
            internal bool Alive => Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;
            internal ShotOrigin? PendingShot;
            internal long NextShotMilliseconds;

            internal Participant(ShipMotor motor, ShipContactClass hullClass)
            {
                Motor = motor;
                Class = hullClass;
            }
        }

        internal static readonly Vector3 BaseSize = new(28, 16, 12);
        internal readonly CombatRun Combat = new();
        internal readonly ProjectileRun Flights;
        internal readonly MixedLane Lane;
        internal readonly Vector3 BaseCenter;
        internal readonly InstanceId BaseId;
        internal readonly MixedCapacity Capacity;
        internal readonly Participant Lead, Wing, Frigate, EnemyFrigate, EnemyFighter;
        internal IReadOnlyList<Participant> Participants => participants;
        internal FlightEnd? LastContact { get; private set; }
        internal int Hits { get; private set; }
        internal int Blocks { get; private set; }
        internal int Destroyed { get; private set; }
        internal bool LeadTriggerHeld { get; set; }
        internal Participant Piloted { get; private set; }
        internal Vector2 VirtualStick => pilotFlight.VirtualStick;
        internal event Action FlightAdvanced;

        private static readonly FleetComposition PlayerBudget = new(2, 1);
        private static readonly FleetComposition EnemyBudget = new(1, 1);
        private readonly Participant[] participants;
        private readonly Dictionary<InstanceId, Participant> byId = new();
        private readonly ShipSnapshot[] starts;
        private readonly Body[] bodies;
        private readonly Body diagnosticBase;
        private readonly MixedPilotFlight pilotFlight = new();

        internal MixedRun(MixedLane lane)
        {
            Lane = lane;
            Lead = Add(MixedShipProfile.Fighter, ShipSide.Player, -25, 0);
            Wing = Add(MixedShipProfile.Fighter, ShipSide.Player, lane switch
            {
                MixedLane.Battle or MixedLane.SmallAlly => -25,
                _ => -52
            }, lane == MixedLane.Battle ? -28 : 46);
            Frigate = Add(MixedShipProfile.Frigate, ShipSide.Player,
                lane == MixedLane.LargeAlly ? -25 : 25, lane == MixedLane.LargeAlly ? 58 : 0);
            EnemyFrigate = Add(MixedShipProfile.Frigate, ShipSide.Enemy, -25, 135);
            EnemyFighter = Add(MixedShipProfile.Fighter, ShipSide.Enemy, 25, 135);
            participants = new[] { Lead, Wing, Frigate, EnemyFrigate, EnemyFighter };

            BaseCenter = new Vector3(lane == MixedLane.AlliedBase ? -25 : 64, 0, 72);
            var ids = Combat.Movement.RunIds;
            BaseId = ids.Issue();
            diagnosticBase = Body.DiagnosticBase(BaseId, ShipSide.Player,
                (float3)(BaseCenter - BaseSize / 2), (float3)(BaseCenter + BaseSize / 2));
            Combat.Movement.AddObstacle(BaseCenter, BaseSize);

            Capacity = new MixedCapacity(participants.Length + 1, participants.Length * MixedGun.SlotsPerMount);
            starts = new ShipSnapshot[participants.Length];
            bodies = new Body[Capacity.BodySlots];
            Flights = new ProjectileRun(Capacity.ProjectileSlots, Capacity.BodySlots, ids, Algorithm.Grid, 128);
            Combat.StepStarting += BeforeMovement;
            Combat.FlightPhase += ResolveFlights;
            Combat.Destroyed += OnDestroyed;
        }

        internal FleetComposition NominalBudget(ShipSide side) => side == ShipSide.Player ? PlayerBudget : EnemyBudget;

        internal LiveFleetStrength LiveStrength(ShipSide side)
        {
            int fighters = 0, frigates = 0;
            float shield = 0, hull = 0, energy = 0;
            foreach (var participant in participants)
            {
                var snapshot = participant.Motor.Snapshot;
                if (snapshot.Side != side || snapshot.Resources.LifeStatus != ShipLifeStatus.Alive)
                    continue;
                if (participant.Class == ShipContactClass.Small)
                    fighters++;
                else
                    frigates++;
                shield += snapshot.Resources.Shield;
                hull += snapshot.Resources.Hull;
                energy += snapshot.Resources.WeaponEnergyJoules;
            }
            return new LiveFleetStrength(new FleetComposition(fighters, frigates), shield, hull, energy);
        }

        internal bool TryGetLiving(InstanceId id, out Participant participant)
        {
            if (byId.TryGetValue(id, out participant) && participant.Alive)
                return true;
            participant = null;
            return false;
        }

        internal bool SetControl(InstanceId id, ShotOrigin origin)
        {
            if (origin is not (ShotOrigin.Manual or ShotOrigin.Automatic) || !TryGetLiving(id, out var participant))
                return false;
            if (origin == ShotOrigin.Automatic)
            {
                if (Piloted == participant)
                    ReleasePilot();
                return true;
            }

            if (participant.Motor.Snapshot.Side != ShipSide.Player)
                return false;
            if (Piloted != participant)
            {
                Piloted = participant;
                pilotFlight.Adopt(participant.Motor.Snapshot);
            }
            return true;
        }

        internal bool CyclePilot(int direction)
        {
            int index = Piloted == null ? (direction > 0 ? -1 : 0) : Array.IndexOf(participants, Piloted);
            for (int i = 0; i < participants.Length; i++)
            {
                index = (index + direction + participants.Length) % participants.Length;
                var candidate = participants[index];
                if (candidate == Piloted)
                    return false;
                if (SetControl(candidate.Id, ShotOrigin.Manual))
                    return true;
            }
            return false;
        }

        internal void ReleasePilot()
        {
            Piloted = null;
            ClearPilotInput();
        }

        internal void ClearPilotInput() => pilotFlight.ClearInput();

        internal void SamplePilot(PilotButtons held, PilotButtons pressed, Vector2 look, float screenHeight)
        {
            if (Piloted == null || Combat.Movement.Paused)
                return;
            pilotFlight.Sample(held, pressed, look, screenHeight);
            if ((pressed & PilotButtons.Fire) != 0)
                RequestShot(Piloted.Id);
        }

        internal bool RequestShot(InstanceId id)
        {
            if (Combat.Movement.Paused || !TryGetLiving(id, out var participant) || participant.PendingShot.HasValue)
                return false;
            participant.PendingShot = participant == Piloted ? ShotOrigin.Manual : ShotOrigin.Automatic;
            return true;
        }

        private Participant Add(MixedShipProfile profile, ShipSide side, float x, float z)
        {
            var orientation = side == ShipSide.Player ? Quaternion.identity : Quaternion.Euler(0, 180, 0);
            var velocity = Lane == MixedLane.Battle ? Vector3.right * 5f : Vector3.zero;
            var pose = new ShipKinematics(new Vector3(x, 0, z), orientation, velocity, Vector3.zero);
            var participant = new Participant(Combat.AddShip(profile.Configuration, pose, side), profile.ContactClass);
            byId.Add(participant.Id, participant);
            return participant;
        }

        private void BeforeMovement(int step)
        {
            float phase = (float)(step * MovementSimulation.StepSeconds * 0.55);
            for (int i = 0; i < participants.Length; i++)
            {
                var participant = participants[i];
                var snapshot = starts[i] = participant.Motor.Snapshot;
                if (!participant.Alive)
                    continue;

                var requested = participant.PendingShot;
                participant.PendingShot = null;
                if (participant == Piloted)
                {
                    participant.Motor.Command = pilotFlight.Consume(snapshot.Stats.Motion);
                    if (pilotFlight.TriggerHeld)
                        requested ??= ShotOrigin.Manual;
                }
                else
                {
                    if (Lane == MixedLane.Battle)
                        MoveLaterally(participant.Motor, snapshot, phase);
                    else
                        participant.Motor.Command = default;
                    if (Lane == MixedLane.Battle || (participant == Lead && LeadTriggerHeld))
                        requested ??= ShotOrigin.Automatic;
                }
                if (requested is ShotOrigin origin)
                    TryFire(participant, snapshot, origin, step);
            }
        }

        private static void MoveLaterally(ShipMotor motor, ShipSnapshot snapshot, float phase)
        {
            var motion = snapshot.Stats.Motion;
            float acceleration = 5f * motion.DragRate * Mathf.Cos(phase) - 2.75f * Mathf.Sin(phase);
            var force = Vector3.right * (acceleration * motion.MassKilograms);
            var localAxes = Quaternion.Inverse(snapshot.Kinematics.Orientation) * force / motion.LateralThrust;
            motor.Command = new MovementCommand(localAxes, Vector3.zero);
        }

        private void TryFire(Participant participant, ShipSnapshot source, ShotOrigin origin, int step)
        {
            long now = (long)step * MixedGun.StepMilliseconds;
            long due = participant.NextShotMilliseconds;
            if (now < due)
                return;

            var pose = source.Kinematics;
            var forward = pose.Orientation * Vector3.forward;
            var muzzle = pose.Position + forward * (source.Stats.Motion.LengthMetres / 2 + 0.5f);
            if (muzzle.sqrMagnitude > ContinuousContact.Arena * ContinuousContact.Arena ||
                !Combat.TrySpend(source.Id, MixedGun.Cost, step))
                return;

            Flights.Spawn(source.Id, source.Side, origin, (float3)muzzle, (float3)pose.LinearVelocity,
                (float3)(forward * MixedGun.Speed), MixedGun.Lifetime, MixedGun.ShieldDamage, MixedGun.HullDamage);
            // Keep the nominal cadence across quantization. Restart the cadence after a dry or idle interval.
            participant.NextShotMilliseconds = (now - due < MixedGun.StepMilliseconds ? due : now)
                + MixedGun.IntervalMilliseconds;
        }

        private void ResolveFlights()
        {
            int count = 0;
            for (int i = 0; i < participants.Length; i++)
                if (starts[i].Resources.LifeStatus == ShipLifeStatus.Alive)
                    bodies[count++] = Body.FromSnapshots(starts[i], participants[i].Motor.Snapshot, participants[i].Class);
            bodies[count++] = diagnosticBase;
            Flights.AdvanceOrdinary(bodies, count);

            for (int i = 0; i < Flights.EventCount; i++)
            {
                ref var end = ref Flights.Events[i];
                switch (end.Reason)
                {
                    case EndReason.Hit:
                        Hits++;
                        LastContact = end;
                        Combat.QueueProjectileHit(end);
                        break;
                    case EndReason.Obstacle:
                        Blocks++;
                        LastContact = end;
                        break;
                }
            }
            FlightAdvanced?.Invoke();
        }

        private void OnDestroyed(CombatDamage damage)
        {
            var participant = byId[damage.After.Id];
            participant.PendingShot = null;
            if (participant == Piloted)
                ReleasePilot();
            Destroyed++;
        }

        public void Dispose() => Combat.Dispose();
    }
}
