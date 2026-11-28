using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum MixedLane { Battle, SmallAlly, LargeAlly, AlliedBase, Autonomous }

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
            internal readonly int Index;
            internal readonly FleetCombatAi Ai;
            internal readonly WeaponBattery Battery;
            internal InstanceId Id => Motor.Snapshot.Id;
            internal bool Alive => Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;
            internal ShotOrigin? PendingShot;
            internal long NextShotMilliseconds;

            internal Participant(ShipMotor motor, ShipContactClass hullClass, int index, FleetCombatAi ai,
                WeaponBattery battery)
            {
                Motor = motor;
                Class = hullClass;
                Index = index;
                Ai = ai;
                Battery = battery;
            }
        }

        internal static readonly Vector3 BaseSize = new(28, 16, 12);
        internal readonly CombatRun Combat = new();
        internal readonly ProjectileRun Flights;
        internal readonly MixedLane Lane;
        internal readonly Vector3 BaseCenter;
        internal readonly InstanceId BaseId;
        internal readonly MixedCapacity Capacity;
        internal Participant Lead => participants[0];
        internal Participant Wing => participants[1];
        internal Participant Frigate => participants[usesLaser ? autonomousBudget.Fighters : 2];
        internal Participant EnemyFrigate => participants[usesLaser ? participants.Length / 2 + autonomousBudget.Fighters : 3];
        internal Participant EnemyFighter => participants[usesLaser ? participants.Length / 2 : 4];
        internal IReadOnlyList<Participant> Participants => participants;
        internal int MountCount { get; }
        internal int GunCount { get; }
        internal int LiveShips { get; private set; }
        internal int LiveMounts { get; private set; }
        internal int Replacements { get; private set; }
        internal int IndexedShips => byId.Count;
        internal int PrimaryAttackerCount(InstanceId target) => assignments.Count(target);
        internal float ArenaRadius { get; }
        internal long AiTicks { get; private set; }
        internal long WeaponTicks { get; private set; }
        internal long ReplenishTicks { get; private set; }
        internal bool MeasureSubsystems { get; set; }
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
        private readonly FleetComposition autonomousBudget;
        private readonly PrimaryTargetAssignments assignments;
        private readonly FleetSpawnZones spawnZones;
        private readonly ShipKinematics[] spawnSlots;
        private readonly List<int> vacantSlots;
        private readonly Collider[] overlapResult;
        private static readonly Lazy<Vector3[]> SpawnOffsets = new(BuildSpawnOffsets);
        private readonly Participant[] participants;
        private readonly Dictionary<InstanceId, Participant> byId = new();
        private readonly ShipSnapshot[] starts;
        private readonly CombatContact[] contacts;
        private readonly Body[] bodies;
        private readonly Body diagnosticBase;
        private readonly Bounds obstacle;
        private readonly bool usesLaser, mixedWeapons;
        private readonly MixedPilotFlight pilotFlight = new();

        internal MixedRun(MixedLane lane, FleetLoadProfile? load = null)
        {
            Lane = lane;
            usesLaser = lane == MixedLane.Autonomous;
            mixedWeapons = load?.MixedWeapons == true;
            if (load.HasValue && !usesLaser)
                throw new ArgumentException("A load profile requires the autonomous lane.", nameof(load));
            ArenaRadius = load.HasValue ? FleetLoadProfile.ArenaRadius : (float)ContinuousContact.Arena;
            autonomousBudget = load?.PerSide ?? new FleetComposition(10, 3);
            if (usesLaser)
            {
                assignments = new PrimaryTargetAssignments();
                if (load?.RandomSpawn == true)
                    spawnZones = new FleetSpawnZones(load.Value.SpawnSeed);
                int perSide = autonomousBudget.Fighters + autonomousBudget.Frigates;
                participants = new Participant[2 * perSide];
                if (load?.Replenish == true)
                {
                    vacantSlots = new List<int>(participants.Length);
                    if (spawnZones == null)
                    {
                        spawnSlots = new ShipKinematics[participants.Length];
                        overlapResult = new Collider[1];
                    }
                    Combat.StepCompleted += Replenish;
                }
                if (load is FleetLoadProfile profile)
                {
                    AddLoadFleet(ShipSide.Player, 0, profile);
                    AddLoadFleet(ShipSide.Enemy, perSide, profile);
                }
                else
                {
                    AddAutonomousFleet(ShipSide.Player, -5000f, 0);
                    AddAutonomousFleet(ShipSide.Enemy, 5000f, perSide);
                }
            }
            else
            {
                var lead = Add(MixedShipProfile.Fighter, ShipSide.Player, -25, 0);
                var wing = Add(MixedShipProfile.Fighter, ShipSide.Player, lane switch
                {
                    MixedLane.Battle or MixedLane.SmallAlly => -25,
                    _ => -52
                }, lane == MixedLane.Battle ? -28 : 46);
                var frigate = Add(MixedShipProfile.Frigate, ShipSide.Player,
                    lane == MixedLane.LargeAlly ? -25 : 25, lane == MixedLane.LargeAlly ? 58 : 0);
                var enemyFrigate = Add(MixedShipProfile.Frigate, ShipSide.Enemy, -25, 135);
                var enemyFighter = Add(MixedShipProfile.Fighter, ShipSide.Enemy, 25, 135);
                participants = new[] { lead, wing, frigate, enemyFrigate, enemyFighter };
            }

            BaseCenter = lane == MixedLane.Autonomous ? new Vector3(-125, 0, -35)
                : new Vector3(lane == MixedLane.AlliedBase ? -25 : 64, 0, 72);
            obstacle = new Bounds(BaseCenter, BaseSize);
            var ids = Combat.Movement.RunIds;
            BaseId = ids.Issue();
            diagnosticBase = Body.DiagnosticBase(BaseId, ShipSide.Player,
                (float3)(BaseCenter - BaseSize / 2), (float3)(BaseCenter + BaseSize / 2));
            Combat.Movement.AddObstacle(BaseCenter, BaseSize);

            int projectileSlots = 0;
            foreach (var participant in participants)
            {
                MountCount += participant.Battery?.InstallationCount ?? 1;
                GunCount += participant.Battery?.Mounts.Length ?? 1;
                projectileSlots += participant.Battery?.ProjectileSlots ?? MixedGun.SlotsPerMount(MixedGun.Lifetime);
            }
            Capacity = new MixedCapacity(participants.Length + 1, projectileSlots);
            starts = new ShipSnapshot[participants.Length];
            contacts = lane == MixedLane.Autonomous ? new CombatContact[participants.Length] : null;
            bodies = new Body[Capacity.BodySlots];
            LiveShips = participants.Length;
            LiveMounts = MountCount;
            Flights = new ProjectileRun(Capacity.ProjectileSlots, Capacity.BodySlots, ids, Algorithm.Grid, 128,
                ArenaRadius, elasticCapacity: load.HasValue);
            Combat.StepStarting += BeforeMovement;
            Combat.FlightPhase += ResolveFlights;
            Combat.Destroyed += OnDestroyed;
        }

        internal FleetComposition NominalBudget(ShipSide side) =>
            usesLaser ? autonomousBudget : side == ShipSide.Player ? PlayerBudget : EnemyBudget;

        internal bool SetMoveOrder(InstanceId id, Vector3? position)
        {
            if (!TryGetLiving(id, out var participant) || participant.Ai == null ||
                (position.HasValue && !(position.Value.sqrMagnitude <= ArenaRadius * ArenaRadius)))
                return false;
            participant.Ai.OrderMove(position);
            return true;
        }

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
                ReleasePilot();
                if (participant.Ai != null)
                    assignments.Release(participant.Ai, FindContact(participant.Ai.Target));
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
            if (Piloted != null)
            {
                if (usesLaser)
                    Piloted.PendingShot = null;
                Piloted.Ai?.Resume();
                Piloted = null;
            }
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
            if (Combat.Movement.Paused || !TryGetLiving(id, out var participant) || participant.PendingShot.HasValue ||
                (usesLaser && (participant != Piloted || participant.Class != ShipContactClass.Small)))
                return false;
            participant.PendingShot = participant == Piloted ? ShotOrigin.Manual : ShotOrigin.Automatic;
            return true;
        }

        private void AddAutonomousFleet(ShipSide side, float centerZ, int start)
        {
            // Two symmetric light rows surround the heavy row. The centroid is (0, 0, centerZ).
            int rowSize = autonomousBudget.Fighters / 2;
            float forward = side == ShipSide.Player ? 1f : -1f;
            for (int row = 0; row < 2; row++)
            {
                float offset = row == 0 ? 1f : -1f;
                for (int column = 0; column < rowSize; column++)
                    participants[start++] = Add(MixedShipProfile.LaserFighter, side,
                        (column - (rowSize - 1) * 0.5f) * 440f, centerZ + offset * forward * 550f, offset * 110f);
            }
            for (int column = 0; column < autonomousBudget.Frigates; column++)
                participants[start++] = Add(MixedShipProfile.LaserFrigate, side,
                    (column - (autonomousBudget.Frigates - 1) * 0.5f) * 640f, centerZ);
        }

        private void AddLoadFleet(ShipSide side, int slot, FleetLoadProfile load)
        {
            foreach (var profile in new[] { MixedShipProfile.LaserFighter, MixedShipProfile.LaserFrigate })
            {
                bool fighter = profile.ContactClass == ShipContactClass.Small;
                int count = fighter ? autonomousBudget.Fighters : autonomousBudget.Frigates;
                for (int i = 0; i < count; i++, slot++)
                {
                    if (spawnZones != null)
                    {
                        var pose = spawnZones.FindFree(Combat.Movement, side, profile.Configuration.Hull.Motion);
                        participants[slot] = Add(profile, side, pose, slot);
                        continue;
                    }
                    var position = load.SpawnPosition(side, fighter, i);
                    var participant = Add(profile, side, position.x, position.z, position.y);
                    participants[slot] = participant;
                    if (spawnSlots != null)
                        spawnSlots[slot] = participant.Motor.Snapshot.Kinematics;
                }
            }
        }

        private Participant Add(MixedShipProfile profile, ShipSide side, float x, float z, float y = 0)
        {
            var orientation = side == ShipSide.Player ? Quaternion.identity : Quaternion.Euler(0, 180, 0);
            var velocity = Lane == MixedLane.Battle ? Vector3.right * 5f : Vector3.zero;
            var pose = new ShipKinematics(new Vector3(x, y, z), orientation, velocity, Vector3.zero);
            return Add(profile, side, pose, byId.Count);
        }

        private Participant Add(MixedShipProfile profile, ShipSide side, ShipKinematics pose, int slot)
        {
            FleetCombatAi ai = null;
            WeaponBattery battery = null;
            if (usesLaser)
            {
                var specs = profile.ContactClass == ShipContactClass.Small
                    ? (mixedWeapons ? FleetMounts.AutocannonLight : FleetMounts.Light)
                    : (mixedWeapons ? FleetMounts.MixedHeavy : FleetMounts.Heavy);
                bool allied = side == ShipSide.Player;
                ai = new FleetCombatAi(allied ? CombatTask.DefendArea : CombatTask.Engage, specs,
                    allied ? RetreatPolicy.Allied : default, ArenaRadius, assignments);
                battery = new WeaponBattery(specs, participants.Length);
            }
            var participant = new Participant(Combat.AddShip(profile.Configuration, pose, side), profile.ContactClass,
                slot, ai, battery);
            byId.Add(participant.Id, participant);
            return participant;
        }

        private void BeforeMovement(int step)
        {
            AiTicks = WeaponTicks = ReplenishTicks = 0;
            assignments?.BeginStep();
            for (int i = 0; i < participants.Length; i++)
            {
                starts[i] = participants[i].Motor.Snapshot;
                if (contacts != null)
                {
                    contacts[i] = CombatContact.Observe(starts[i], participants[i].Class, ArenaRadius);
                    assignments.Observe(contacts[i]);
                }
            }

            float phase = (float)(step * MovementSimulation.StepSeconds * 0.55);
            for (int i = 0; i < participants.Length; i++)
            {
                var participant = participants[i];
                var snapshot = starts[i];
                if (snapshot.Resources.LifeStatus != ShipLifeStatus.Alive)
                    continue;

                var requested = participant.PendingShot;
                participant.PendingShot = null;
                bool piloted = participant == Piloted;
                if (usesLaser)
                {
                    UpdateAutonomous(participant, snapshot, contacts[i], piloted, requested.HasValue, step);
                    continue;
                }

                participant.Motor.Command = piloted ? pilotFlight.Consume(snapshot.Stats.Motion)
                    : Lane == MixedLane.Battle ? MoveLaterally(snapshot, phase) : default;
                bool trigger = piloted ? pilotFlight.TriggerHeld
                    : Lane == MixedLane.Battle || (participant == Lead && LeadTriggerHeld);
                if (requested.HasValue || trigger)
                    TryFire(participant, snapshot, requested ??
                        (piloted ? ShotOrigin.Manual : ShotOrigin.Automatic), step);
            }
        }

        private void UpdateAutonomous(Participant participant, in ShipSnapshot source, in CombatContact own,
            bool piloted, bool requested, int step)
        {
            long started = MeasureSubsystems ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            var ai = participant.Ai;
            var tracked = FindContact(ai.Target);
            int perSide = contacts.Length / 2;
            var opponents = contacts.AsSpan(own.Side == ShipSide.Player ? perSide : 0, perSide);
            CombatContact primary;
            if (piloted)
            {
                participant.Motor.Command = pilotFlight.Consume(source.Stats.Motion);
                primary = ai.RefreshTarget(step, own, opponents, tracked, obstacle.center, piloted: true);
            }
            else
            {
                participant.Motor.Command = ai.Update(step, source, own, contacts, tracked, obstacle, opponents);
                primary = FindContact(ai.Target);
            }

            if (MeasureSubsystems)
            {
                long afterAi = System.Diagnostics.Stopwatch.GetTimestamp();
                AiTicks += afterAi - started;
                started = afterAi;
            }
            bool manual = piloted && participant.Class == ShipContactClass.Small;
            var origin = manual ? ShotOrigin.Manual : ShotOrigin.Automatic;
            participant.Battery.Track(step, source.Kinematics, own, primary, contacts, ai.Task, obstacle,
                origin, !manual || requested || pilotFlight.TriggerHeld, ArenaRadius);
            participant.Battery.Resolve(Combat, Flights, source, origin, step);
            if (MeasureSubsystems)
                WeaponTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
        }

        private CombatContact FindContact(InstanceId id) =>
            byId.TryGetValue(id, out var target) ? contacts[target.Index] : default;

        private static MovementCommand MoveLaterally(ShipSnapshot snapshot, float phase)
        {
            var motion = snapshot.Stats.Motion;
            float acceleration = 5f * motion.DragRate * Mathf.Cos(phase) - 2.75f * Mathf.Sin(phase);
            var force = Vector3.right * (acceleration * motion.MassKilograms);
            var localAxes = Quaternion.Inverse(snapshot.Kinematics.Orientation) * force / motion.LateralThrust;
            return new MovementCommand(localAxes, Vector3.zero);
        }

        private void TryFire(Participant participant, ShipSnapshot source, ShotOrigin origin, int step)
        {
            long now = (long)step * MixedGun.StepMilliseconds;
            long due = participant.NextShotMilliseconds;
            if (now < due)
                return;

            var pose = source.Kinematics;
            var forward = pose.Orientation * Vector3.forward;
            var muzzle = FixedGun.Muzzle(pose, source.Stats.Motion);
            if (muzzle.sqrMagnitude > ArenaRadius * ArenaRadius ||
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
            if (participant.Ai != null)
            {
                assignments.Release(participant.Ai, FindContact(participant.Ai.Target));
                assignments.RemoveTarget(participant.Id, damage.After.Side);
                participant.Ai.ForgetTarget();
            }
            participant.PendingShot = null;
            if (participant == Piloted)
                ReleasePilot();
            Destroyed++;
            LiveShips--;
            LiveMounts -= participant.Battery?.InstallationCount ?? 1;
            vacantSlots?.Add(participant.Index);
        }

        private void Replenish()
        {
            if (vacantSlots.Count == 0)
                return;

            long started = MeasureSubsystems ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            foreach (int slot in vacantSlots)
            {
                var retired = participants[slot];
                var side = retired.Motor.Snapshot.Side;
                var profile = retired.Class == ShipContactClass.Small
                    ? MixedShipProfile.LaserFighter : MixedShipProfile.LaserFrigate;
                var hull = profile.Configuration.Hull.Motion;
                var pose = spawnZones != null
                    ? spawnZones.FindFree(Combat.Movement, side, hull, retired.Motor.Snapshot.Kinematics.Position)
                    : FindSlotSpawn(spawnSlots[slot], hull);
                byId.Remove(retired.Id);
                Combat.ForgetDestroyedShip(retired.Id);
                var replacement = Add(profile, side, pose, slot);
                participants[slot] = replacement;
                LiveShips++;
                LiveMounts += replacement.Battery.InstallationCount;
                Replacements++;
            }
            if (overlapResult != null)
                Array.Clear(overlapResult, 0, overlapResult.Length);
            vacantSlots.Clear();
            if (MeasureSubsystems)
                ReplenishTicks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        }

        private ShipKinematics FindSlotSpawn(ShipKinematics original, HullMotion hull)
        {
            Physics.SyncTransforms();
            var position = Combat.Movement.IsSpawnFree(original.Position, original.Orientation, hull, overlapResult)
                ? original.Position : FindFreeSpawn(original, hull);
            return new ShipKinematics(position, original.Orientation, Vector3.zero, Vector3.zero);
        }

        private Vector3 FindFreeSpawn(ShipKinematics original, HullMotion hull)
        {
            foreach (var offset in SpawnOffsets.Value)
            {
                var position = original.Position + offset;
                if (Combat.Movement.IsSpawnFree(position, original.Orientation, hull, overlapResult))
                    return position;
            }
            throw new InvalidOperationException("No free position near the diagnostic spawn slot.");
        }

        private static Vector3[] BuildSpawnOffsets()
        {
            var offsets = new List<Vector3>();
            for (int x = -4; x <= 4; x++)
            for (int y = -4; y <= 4; y++)
            for (int z = -4; z <= 4; z++)
            {
                if (x == 0 && y == 0 && z == 0)
                    continue;
                var cell = new Vector3(x, y, z);
                offsets.Add(cell * 12f);
                // The wider lattice leaves more candidates than hulls even in a crowd.
                offsets.Add(cell * 90f);
            }
            // Stable ordering puts the nearest candidate first and resolves ties by coordinates.
            offsets.Sort((a, b) =>
            {
                int distance = a.sqrMagnitude.CompareTo(b.sqrMagnitude);
                if (distance != 0) return distance;
                int horizontal = a.x.CompareTo(b.x);
                if (horizontal != 0) return horizontal;
                int vertical = a.y.CompareTo(b.y);
                return vertical != 0 ? vertical : a.z.CompareTo(b.z);
            });
            return offsets.ToArray();
        }

        public void Dispose() => Combat.Dispose();
    }
}
