using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum MixedLane { Battle, SmallAlly, LargeAlly, AlliedBase, Autonomous, Survival }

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
            internal WeaponBattery Battery { get; private set; }
            internal BattleRating Rating { get; private set; }
            internal InstanceId Id => Motor.Snapshot.Id;
            internal WaveBattle.Entry WaveEntry { get; set; }
            internal readonly WaveEnemyPreset Preset;
            internal bool Returning;
            internal (Vector3 Origin, Vector3 Direction, float Distance)? Launch;
            internal bool Stationary => Motor.Stationary;
            internal bool Alive => Motor.Snapshot.Resources.LifeStatus == ShipLifeStatus.Alive;
            internal ShotOrigin? PendingShot;
            internal long NextShotMilliseconds;

            internal Participant(ShipMotor motor, ShipContactClass hullClass, int index, FleetCombatAi ai,
                WeaponBattery battery, BattleRating rating = default, WaveEnemyPreset preset = null)
            {
                Motor = motor;
                Class = hullClass;
                Index = index;
                Ai = ai;
                Battery = battery;
                Rating = rating;
                Preset = preset;
            }

            internal void Refit(WeaponBattery battery, EquipmentPreset preset)
            {
                Battery = battery;
                Rating = preset.Rating;
                Ai.Refit(preset.Mounts);
            }
        }

        internal static readonly Vector3 BaseSize = new(28, 16, 12);
        internal readonly CombatRun Combat = new();
        internal SurvivalRun Survival { get; }
        internal FleetCommand Command { get; }
        internal FleetRights FleetRights { get; }
        internal EquipmentStock Equipment { get; }
        internal EquipmentLoadouts Loadouts { get; }
        internal Shipyard Shipyard { get; }
        internal Participant DreadnoughtUnit => Survival == null ? null : participants[1];
        internal int EnemiesRemaining => Survival?.EnemiesRemaining ?? 0;
        internal int AlliedShipCount { get; private set; }
        internal BattleRating DiagnosticHeavyRating { get; }
        internal bool PilotAutopilot => Piloted?.Returning == true;
        internal bool PilotBoundaryWarning => Survival != null && Piloted != null &&
            Piloted.Motor.Snapshot.Kinematics.Position.magnitude >= ArenaRadius - SurvivalRun.WarningDistance;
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
        internal int MountCount { get; private set; }
        internal int GunCount { get; private set; }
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
        internal event Action<DefinitionId> ShipProduced;
        internal int RosterVersion { get; private set; }

        private static readonly FleetComposition PlayerBudget = new(2, 1);
        private static readonly FleetComposition EnemyBudget = new(1, 1);
        private readonly FleetComposition autonomousBudget;
        private readonly PrimaryTargetAssignments assignments;
        private readonly FleetSpawnZones spawnZones;
        private readonly ShipKinematics[] spawnSlots;
        private readonly List<int> vacantSlots;
        private readonly Collider[] overlapResult;
        private static readonly Lazy<Vector3[]> SpawnOffsets = new(BuildSpawnOffsets);
        private Participant[] participants;
        private readonly Stack<int> retiredLaunchSlots = new();
        private readonly Collider[] launchOverlap = new Collider[1];
        private readonly Dictionary<DefinitionId, int> livingAllies = new();
        private readonly int firstLaunchSlot;
        private int nextLaunchSlot;
        private readonly Dictionary<InstanceId, Participant> byId = new();
        private ShipSnapshot[] starts;
        private CombatContact[] contacts;
        private Body[] bodies;
        private readonly Body diagnosticBase;
        private readonly Bounds obstacle;
        private readonly bool usesLaser, mixedWeapons;
        private readonly Stack<int> freeWaveSlots = new();
        private CombatContact[] waveContacts;
        private readonly MixedPilotFlight pilotFlight = new();

        internal MixedRun(MixedLane lane, FleetLoadProfile? load = null, int? survivalSeed = null,
            IReadOnlyList<ShipKinematics> diagnosticAlliedFighters = null, int diagnosticWaveNumber = 1,
            B04Settings.Configuration manualB04 = null)
        {
            Lane = lane;
            if (lane == MixedLane.Survival)
                Survival = new SurvivalRun(survivalSeed, diagnosticWaveNumber);
            if (Survival != null)
                Command = new FleetCommand(this);
            if (diagnosticAlliedFighters != null && Survival == null)
                throw new ArgumentException("Diagnostic allies require a survival run.", nameof(diagnosticAlliedFighters));
            usesLaser = lane is MixedLane.Autonomous or MixedLane.Survival;
            mixedWeapons = Survival != null || load?.MixedWeapons == true;
            if (load.HasValue && lane != MixedLane.Autonomous)
                throw new ArgumentException("A load profile requires the autonomous lane.", nameof(load));
            if (manualB04 != null && (lane != MixedLane.Autonomous || load.HasValue))
                throw new ArgumentException("Manual B04 requires its own autonomous run.", nameof(manualB04));
            ArenaRadius = Survival != null ? SurvivalRun.ArenaRadius :
                load.HasValue || manualB04 != null ? FleetLoadProfile.ArenaRadius : (float)ContinuousContact.Arena;
            autonomousBudget = load?.PerSide ?? new FleetComposition(10, 3);
            if (Survival != null)
            {
                assignments = new PrimaryTargetAssignments();
                int extraAllies = diagnosticAlliedFighters?.Count ?? 0;
                int firstEnemySlot = SurvivalRun.FirstEnemy + extraAllies;
                participants = new Participant[firstEnemySlot + Survival.Wave.Count];
                firstLaunchSlot = nextLaunchSlot = participants.Length;
                for (int slot = firstLaunchSlot - 1; slot >= firstEnemySlot; slot--)
                    freeWaveSlots.Push(slot);
                FleetRights = new FleetRights(Survival, CountLivingAllies, hull => Shipyard?.Reservations(hull) ?? default);
                Equipment = new EquipmentStock(Survival);
                Loadouts = new EquipmentLoadouts(this);
                participants[0] = Add(MixedShipProfile.LaserFighter, ShipSide.Player, 0, -SurvivalRun.FighterDistance);
                var basePose = new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero);
                var motor = Combat.AddShip(Dreadnought.Configuration, basePose, ShipSide.Player, Dreadnought.Size);
                var rating = BattleRatingCalculator.Stock.Calculate(motor.Snapshot.Stats, Dreadnought.Mounts,
                    stationary: motor.Stationary);
                participants[1] = new Participant(motor, ShipContactClass.Large, 1, null,
                    new WeaponBattery(Dreadnought.Mounts, participants.Length), rating);
                var heavyStats = ShipStats.Calculate(MixedShipProfile.LaserFrigate.Configuration);
                DiagnosticHeavyRating = BattleRatingCalculator.Stock.Calculate(heavyStats, FleetMounts.MixedHeavy);
                byId.Add(participants[1].Id, participants[1]);
                for (int i = 0; i < extraAllies; i++)
                {
                    int slot = SurvivalRun.FirstEnemy + i;
                    participants[slot] = Add(MixedShipProfile.LaserFighter, ShipSide.Player, diagnosticAlliedFighters[i], slot);
                }
                Combat.ProtectedBase = participants[1].Id;
                Combat.EnemyDamageRadius = ArenaRadius;
                Shipyard = new Shipyard(this);
                Combat.StepCompleted += CompleteSurvivalStep;
            }
            else if (usesLaser)
            {
                assignments = new PrimaryTargetAssignments();
                if (manualB04 != null || load?.RandomSpawn == true)
                    spawnZones = new FleetSpawnZones(manualB04?.Seed ?? load?.SpawnSeed);
                int perSide = autonomousBudget.Fighters + autonomousBudget.Frigates;
                participants = new Participant[manualB04 == null ? 2 * perSide : manualB04.Allies + manualB04.Enemies];
                if (manualB04?.Replenish == true || load?.Replenish == true)
                {
                    vacantSlots = new List<int>(participants.Length);
                    if (spawnZones == null)
                    {
                        spawnSlots = new ShipKinematics[participants.Length];
                        overlapResult = new Collider[1];
                    }
                    Combat.StepCompleted += Replenish;
                }
                if (manualB04 != null)
                {
                    AddB04Fleet(ShipSide.Player, 0, manualB04);
                    AddB04Fleet(ShipSide.Enemy, manualB04.Allies, manualB04);
                }
                else if (load is FleetLoadProfile profile)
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

            BaseCenter = Survival != null ? Vector3.zero : lane == MixedLane.Autonomous ? new Vector3(-125, 0, -35)
                : new Vector3(lane == MixedLane.AlliedBase ? -25 : 64, 0, 72);
            obstacle = new Bounds(BaseCenter, Survival != null ? Dreadnought.Size : BaseSize);
            var ids = Combat.Movement.RunIds;
            if (Survival != null)
            {
                BaseId = DreadnoughtUnit.Id;
                diagnosticBase = Body.ArmedBase(BaseId, ShipSide.Player, (float3)obstacle.min, (float3)obstacle.max);
            }
            else
            {
                BaseId = ids.Issue();
                diagnosticBase = Body.DiagnosticBase(BaseId, ShipSide.Player, (float3)obstacle.min, (float3)obstacle.max);
                Combat.Movement.AddObstacle(BaseCenter, BaseSize);
            }

            int projectileSlots = 0;
            foreach (var participant in participants)
            {
                if (participant == null)
                    continue;
                MountCount += participant.Battery?.InstallationCount ?? 1;
                GunCount += participant.Battery?.Mounts.Length ?? 1;
                projectileSlots += participant.Battery?.ProjectileSlots ?? MixedGun.SlotsPerMount(MixedGun.Lifetime);
            }
            if (Survival != null)
            {
                projectileSlots += Survival.Wave.ProjectileSlots;
                double longestFlight = 0d, fastestInterval = double.PositiveInfinity;
                foreach (var item in Equipment.Catalog)
                    if (item.Weapon is FixedGun gun)
                    {
                        longestFlight = Math.Max(longestFlight, gun.FlightLifetime);
                        fastestInterval = Math.Min(fastestInterval, gun.IntervalMilliseconds);
                    }

                // Old shots coexist with new guns. Bound the total by the longest life and shortest interval
                // available at each physical barrel, even across multiple refits.
                projectileSlots += (firstLaunchSlot - Survival.Wave.Count - 1) *
                    (MixedGun.SlotsPerMount(longestFlight, fastestInterval) - Lead.Battery.ProjectileSlots);
            }
            Capacity = new MixedCapacity(participants.Length + (Survival == null ? 1 : 0), projectileSlots);
            starts = new ShipSnapshot[participants.Length];
            contacts = usesLaser ? new CombatContact[participants.Length] : null;
            bodies = new Body[Capacity.BodySlots];
            LiveShips = byId.Count;
            LiveMounts = MountCount;
            Flights = new ProjectileRun(Capacity.ProjectileSlots, Capacity.BodySlots, ids, Algorithm.Grid, 128,
                ArenaRadius, elasticCapacity: load.HasValue || manualB04 != null || Survival != null, protectOutsideEnemies: Survival != null);
            Combat.StepStarting += BeforeMovement;
            Combat.FlightPhase += ResolveFlights;
            Combat.Destroyed += OnDestroyed;
        }

        internal bool Allows(RunAction action) => Survival == null || (Survival.Allows(action) &&
            (action != RunAction.StartBattle || DreadnoughtUnit.Alive));

        internal bool StartBattle()
        {
            if (Survival?.LaunchWave(DreadnoughtUnit.Alive) != true)
                return false;

            waveContacts = new CombatContact[Survival.Battle.Total];
            return true;
        }

        private void PlaceWaveArrivals(WaveBattle battle)
        {
            if (battle.Pending == 0)
                return;

            Physics.SyncTransforms();
            foreach (var entry in battle.PendingArrivals)
            {
                var preset = entry.Group.Preset;
                var pose = entry.Arrival;
                if (!Combat.Movement.IsSpawnFree(pose.Position, pose.Orientation, preset.Stats.Motion, launchOverlap))
                    continue;

                int slot = freeWaveSlots.TryPop(out int free) ? free : AllocateParticipantSlot();
                var enemy = Add(preset.Layout.Profile, ShipSide.Enemy, pose, slot, preset);
                enemy.WaveEntry = entry;
                participants[slot] = enemy;
                battle.RegisterArrival(entry, enemy.Id, enemy.Rating.Actual);
                RosterVersion++;
                LiveShips++;
                LiveMounts += enemy.Battery.InstallationCount;
                MountCount += enemy.Battery.InstallationCount;
                GunCount += enemy.Battery.Mounts.Length;
            }

            // Formation cells are disjoint. Publish all bodies to the queries for this simulation step.
            Physics.SyncTransforms();
            battle.FinishArrivals();
        }

        internal bool EndRun()
        {
            if (Survival == null || !DreadnoughtUnit.Alive ||
                !Survival.EndVoluntarily(DreadnoughtUnit.Motor.Snapshot.Resources.Hull))
                return false;
            FreezeRun();
            return true;
        }

        internal bool TryRepairBase(Guid command, double requestedHull) =>
            Survival?.Economy.TryRepair(command, DreadnoughtUnit.Motor, requestedHull) == true;

        internal List<(Participant Ship, WeaponBattery Battery)> PrepareRefits(EquipmentPreset previous, EquipmentPreset next)
        {
            var refits = new List<(Participant, WeaponBattery)>();
            foreach (var ship in participants)
            {
                if (ship == null || ship.Stationary || !ship.Alive)
                    continue;
                var snapshot = ship.Motor.Snapshot;
                if (snapshot.Side == ShipSide.Player && snapshot.HullId == next.Layout.Hull)
                    refits.Add((ship, next.CreateBattery(participants.Length, previous, ship.Battery, Combat.Movement.StepNumber)));
            }
            return refits;
        }

        internal void CommitRefits(EquipmentPreset next, List<(Participant Ship, WeaponBattery Battery)> refits)
        {
            foreach (var (ship, battery) in refits)
            {
                int mountChange = battery.InstallationCount - ship.Battery.InstallationCount;
                MountCount += mountChange;
                LiveMounts += mountChange;
                GunCount += battery.Mounts.Length - ship.Battery.Mounts.Length;
                Combat.Refit(ship.Id, next.Stats);
                ship.Refit(battery, next);
            }
        }

        private void CompleteSurvivalStep()
        {
            if (Piloted != null)
                UpdateBoundaryControl(Piloted, Piloted.Motor.Snapshot);
            var battle = Survival.Battle;
            var station = DreadnoughtUnit;
            Survival.CompleteStep(station.Alive, station.Motor.Snapshot.Resources.Hull);
            if (battle?.Manifest != null && Survival.Battle == null)
                RetireWave(battle);
            if (Survival.Phase == RunPhase.Terminal)
                FreezeRun();
            else
                Shipyard.Step();
        }

        private void RetireWave(WaveBattle battle)
        {
            foreach (var entry in battle.Roster)
            {
                var ship = byId[entry.Ship];
                RetireShip(ship);
                freeWaveSlots.Push(ship.Index);
            }
            waveContacts = null;
        }

        private void RetireShip(Participant ship)
        {
            Command?.Remove(ship.Id);
            byId.Remove(ship.Id);
            Combat.ForgetDestroyedShip(ship.Id);
            MountCount -= ship.Battery.InstallationCount;
            GunCount -= ship.Battery.Mounts.Length;
            contacts[ship.Index] = default;
            participants[ship.Index] = null;
        }

        private int AllocateParticipantSlot()
        {
            int slot = nextLaunchSlot++;
            if (slot == participants.Length)
            {
                int capacity = checked(participants.Length * 2);
                Array.Resize(ref participants, capacity);
                Array.Resize(ref starts, capacity);
                Array.Resize(ref contacts, capacity);
                Array.Resize(ref bodies, capacity);
            }
            return slot;
        }

        internal bool TryLaunch(Shipyard.LineData exit, DefinitionId hull)
        {
            var preset = Loadouts.ReadConfirmed(hull);
            var motion = preset.Stats.Motion;
            var (pose, clearance) = exit.LaunchPose(DreadnoughtUnit.Motor.Snapshot.Kinematics, motion);
            Physics.SyncTransforms();
            if (!Combat.Movement.IsSpawnFree(pose.Position, pose.Orientation, motion, launchOverlap, clearance))
                return false;

            if (retiredLaunchSlots.TryPop(out int slot))
                RetireShip(participants[slot]);
            else
                slot = AllocateParticipantSlot();

            var profile = preset.Layout.Profile;
            var ship = Add(profile, ShipSide.Player, pose, slot);
            participants[slot] = ship;
            ship.Launch = (pose.Position, pose.LinearVelocity.normalized, clearance);
            RosterVersion++;
            MountCount += ship.Battery.InstallationCount;
            GunCount += ship.Battery.Mounts.Length;
            LiveMounts += ship.Battery.InstallationCount;
            LiveShips++;
            ShipProduced?.Invoke(hull);
            return true;
        }

        private void FreezeRun()
        {
            ReleasePilot();
            Combat.Movement.Paused = true;
        }

        private void UpdateBoundaryControl(Participant participant, in ShipSnapshot snapshot)
        {
            if (Survival == null || participant.Stationary)
                return;
            float radius = participant.Returning && snapshot.Side == ShipSide.Player
                ? ArenaRadius - SurvivalRun.ReturnMargin : ArenaRadius;
            bool returning = snapshot.Kinematics.Position.sqrMagnitude > radius * radius;
            if (returning == participant.Returning)
                return;
            participant.Returning = returning;
            if (returning)
            {
                assignments.Release(participant.Ai, FindContact(participant.Ai.Target));
                participant.PendingShot = null;
                if (participant == Piloted)
                    ClearPilotInput();
            }
            else
            {
                participant.Ai.Resume();
                if (participant == Piloted)
                    pilotFlight.Adopt(snapshot);
            }
        }

        internal FleetComposition NominalBudget(ShipSide side) =>
            usesLaser ? autonomousBudget : side == ShipSide.Player ? PlayerBudget : EnemyBudget;

        internal bool SetMoveOrder(InstanceId id, Vector3? position)
        {
            if (!Allows(RunAction.ControlShips) || !TryGetLiving(id, out var participant) || participant.Ai == null ||
                (position.HasValue && !(position.Value.sqrMagnitude <= ArenaRadius * ArenaRadius)))
                return false;
            participant.Ai.OrderMove(position);
            return true;
        }

        private int CountLivingAllies(DefinitionId hull) => livingAllies.GetValueOrDefault(hull);

        internal LiveFleetStrength LiveStrength(ShipSide side)
        {
            int fighters = 0, frigates = 0;
            float shield = 0, hull = 0, energy = 0;
            foreach (var participant in participants)
            {
                if (participant == null || participant.Stationary)
                    continue;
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
            if (!Allows(RunAction.ControlShips) || origin is not (ShotOrigin.Manual or ShotOrigin.Automatic) ||
                !TryGetLiving(id, out var participant) || participant.Stationary || participant.Launch.HasValue)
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
                if (candidate == null)
                    continue;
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
            if (!Allows(RunAction.ControlShips) || Piloted == null || PilotAutopilot || Combat.Movement.Paused)
                return;
            pilotFlight.Sample(held, pressed, look, screenHeight);
            if ((pressed & PilotButtons.Fire) != 0)
                RequestShot(Piloted.Id);
        }

        internal bool RequestShot(InstanceId id)
        {
            if (!Allows(RunAction.ControlShips) || Combat.Movement.Paused || !TryGetLiving(id, out var participant) ||
                participant.Returning || participant.PendingShot.HasValue ||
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

        private void AddB04Fleet(ShipSide side, int slot, B04Settings.Configuration configuration)
        {
            foreach (var entry in configuration.Entries)
            {
                int count = side == ShipSide.Player ? entry.Allies : entry.Enemies;
                var preset = entry.Preset;
                for (int i = 0; i < count; i++, slot++)
                {
                    var pose = spawnZones.FindFree(Combat.Movement, side, preset.Stats.Motion);
                    participants[slot] = Add(preset.Layout.Profile, side, pose, slot, preset);
                }
            }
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

        private Participant Add(MixedShipProfile profile, ShipSide side, ShipKinematics pose, int slot,
            WaveEnemyPreset catalogPreset = null)
        {
            FleetCombatAi ai = null;
            WeaponBattery battery = null;
            WeaponMountSpec[] specs = null;
            var preset = side == ShipSide.Player ? Loadouts?.ReadConfirmed(profile.Configuration.Hull.Id) : null;
            if (usesLaser)
            {
                specs = profile.ContactClass == ShipContactClass.Small
                    ? (mixedWeapons ? FleetMounts.AutocannonLight : FleetMounts.Light)
                    : (mixedWeapons ? FleetMounts.MixedHeavy : FleetMounts.Heavy);
                bool allied = side == ShipSide.Player;
                var mounts = catalogPreset?.Mounts ?? preset?.Mounts ?? specs;
                ai = new FleetCombatAi(allied ? CombatTask.DefendArea : CombatTask.Engage, mounts,
                    allied ? RetreatPolicy.Allied : default, ArenaRadius, assignments);
                if (Survival != null && !allied)
                    ai.PreferredTarget = BaseId;
                battery = preset?.CreateBattery(participants.Length) ?? new WeaponBattery(mounts.Span, participants.Length);
            }
            var motor = Combat.AddShip(profile.Configuration, pose, side, effective: catalogPreset?.Stats ?? preset?.Stats);
            var rating = catalogPreset?.Rating ?? preset?.Rating ??
                (Survival != null ? BattleRatingCalculator.Stock.Calculate(motor.Snapshot.Stats, specs) : default);
            var participant = new Participant(motor, profile.ContactClass, slot, ai, battery, rating, catalogPreset);
            byId.Add(participant.Id, participant);
            if (Survival != null && side == ShipSide.Player)
            {
                livingAllies[profile.Configuration.Hull.Id] = CountLivingAllies(profile.Configuration.Hull.Id) + 1;
                AlliedShipCount++;
            }
            return participant;
        }

        private void BeforeMovement(int step)
        {
            AiTicks = WeaponTicks = ReplenishTicks = 0;
            if (Survival?.Battle is { } battle)
                PlaceWaveArrivals(battle);
            assignments?.BeginStep();
            for (int i = 0; i < participants.Length; i++)
            {
                var participant = participants[i];
                if (participant == null)
                    continue;
                starts[i] = participant.Motor.Snapshot;
                if (contacts != null)
                {
                    contacts[i] = CombatContact.Observe(starts[i], participant.Class, ArenaRadius, participant.Stationary);
                    assignments.Observe(contacts[i]);
                    if (participant.WaveEntry is { } entry)
                        waveContacts[entry.Ordinal] = contacts[i];
                }
            }

            float phase = (float)(step * MovementSimulation.StepSeconds * 0.55);
            for (int i = 0; i < participants.Length; i++)
            {
                var participant = participants[i];
                var snapshot = starts[i];
                if (participant == null || snapshot.Resources.LifeStatus != ShipLifeStatus.Alive)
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
            if (participant.Stationary)
            {
                var target = CombatTargeting.Select(own, default, contacts, CombatTask.DefendArea, obstacle.center);
                participant.Battery.Track(step, source.Kinematics, own, target, contacts, CombatTask.DefendArea,
                    obstacle, ShotOrigin.Automatic, true, ArenaRadius);
                participant.Battery.Resolve(Combat, Flights, source, ShotOrigin.Automatic, step);
                return;
            }

            if (participant.Launch is { } launch)
            {
                var pose = source.Kinematics;
                float speed = source.Stats.Motion.NominalSpeed;
                bool clear = Vector3.Dot(pose.Position - launch.Origin, launch.Direction) >= launch.Distance;
                if (!clear || pose.LinearVelocity.sqrMagnitude > speed * speed)
                {
                    // Existing drag and brake forces remove overspeed without changing the hull profile.
                    participant.Motor.Command = clear
                        ? new MovementCommand(Vector3.zero, Vector3.zero, brake: true)
                        : new MovementCommand(Vector3.forward, Vector3.zero);
                    return;
                }
                participant.Launch = null;
            }

            var ai = participant.Ai;
            UpdateBoundaryControl(participant, source);
            if (participant.Returning)
            {
                participant.Motor.Command = ai.ReturnInside(source, participant.Class);
                return;
            }
            if (Command != null && own.Side == ShipSide.Player)
            {
                var order = piloted ? null : Command.Assigned(participant.Id);
                if (!Nullable.Equals(ai.Order, order))
                {
                    assignments.Release(ai, FindContact(ai.Target));
                    ai.ApplyOrder(order);
                }
            }
            var tracked = FindContact(ai.Target);
            int firstEnemy = contacts.Length / 2;
            ReadOnlySpan<CombatContact> opponents = Survival != null
                ? own.Side == ShipSide.Player ? waveContacts.AsSpan() : contacts.AsSpan(0, nextLaunchSlot)
                : own.Side == ShipSide.Player ? contacts.AsSpan(firstEnemy) : contacts.AsSpan(0, firstEnemy);
            CombatContact primary;
            if (piloted)
            {
                participant.Motor.Command = pilotFlight.Consume(source.Stats.Motion);
                primary = ai.RefreshTarget(step, own, opponents, tracked, obstacle.center, piloted: true);
            }
            else
            {
                bool coverWhenUnarmed = Survival?.Phase == RunPhase.Active && own.Side == ShipSide.Player &&
                    participant.Class == ShipContactClass.Large;
                participant.Motor.Command = ai.Update(step, source, own, contacts, tracked, obstacle, opponents,
                    coverWhenUnarmed, ai.Order is { Kind: FleetOrderKind.AttackTarget } direct
                        ? FindContact(direct.Target) : default);
                primary = FindContact(ai.Target);
            }

            if (MeasureSubsystems)
            {
                long afterAi = System.Diagnostics.Stopwatch.GetTimestamp();
                AiTicks += afterAi - started;
                started = afterAi;
            }
            if (participant.Battery.Mounts.Length == 0)
                return;
            bool manual = piloted && participant.Class == ShipContactClass.Small;
            var origin = manual ? ShotOrigin.Manual : ShotOrigin.Automatic;
            participant.Battery.Track(step, source.Kinematics, own, primary, contacts, ai.Task, obstacle,
                origin, !manual || requested || pilotFlight.TriggerHeld, ArenaRadius,
                ai.Order is { Kind: FleetOrderKind.AttackTarget } && !ai.Protecting);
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
            var battle = Survival?.Battle;
            for (int i = 0; i < participants.Length; i++)
            {
                var ship = participants[i];
                if (ship == null || starts[i].Resources.LifeStatus != ShipLifeStatus.Alive)
                    continue;
                var end = ship.Motor.Snapshot;
                if (ship.WaveEntry is { } entry)
                    battle.ObservePosition(entry, end.Kinematics.Position);
                bodies[count++] = ship.Stationary ? diagnosticBase : Body.FromSnapshots(starts[i], end, ship.Class);
            }
            if (Survival == null)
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
            RosterVersion++;
            Command?.Remove(participant.Id);
            if (participant.Ai != null)
                assignments.Release(participant.Ai, FindContact(participant.Ai.Target));
            if (usesLaser)
                assignments.RemoveTarget(participant.Id, damage.After.Side);
            participant.Ai?.ForgetTarget();
            if (damage.After.Side == ShipSide.Enemy)
                Survival?.EnemyDestroyed(participant.Id);
            else if (Survival != null && !participant.Stationary)
            {
                Survival.AllyDestroyed(participant.Id);
                var hull = damage.After.HullId;
                livingAllies[hull] = CountLivingAllies(hull) - 1;
                AlliedShipCount--;
                if (participant.Index >= firstLaunchSlot)
                    retiredLaunchSlots.Push(participant.Index);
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
                var preset = retired.Preset;
                var profile = preset?.Layout.Profile ?? (retired.Class == ShipContactClass.Small
                    ? MixedShipProfile.LaserFighter : MixedShipProfile.LaserFrigate);
                var hull = preset?.Stats.Motion ?? profile.Configuration.Hull.Motion;
                var pose = spawnZones != null
                    ? spawnZones.FindFree(Combat.Movement, side, hull, retired.Motor.Snapshot.Kinematics.Position)
                    : FindSlotSpawn(spawnSlots[slot], hull);
                byId.Remove(retired.Id);
                Combat.ForgetDestroyedShip(retired.Id);
                var replacement = Add(profile, side, pose, slot, preset);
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
