using System;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Clock = System.Diagnostics.Stopwatch;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3EquipmentPlayTests
    {
        private static P3EquipmentModel Stock(string key) => SurvivalCatalog.Stock.EquipmentModules
            .Find(new DefinitionId(key.StartsWith("module.", StringComparison.Ordinal) ? key : "module.b9.test." + key));
        private static P3EquipmentEffect Effect(string id, P3EquipmentStat stat, P3ModifierKind kind, double value) =>
            new(new DefinitionId(id), stat, kind, value);
        private static P3EquipmentModel Model(string key, params P3EquipmentEffect[] effects) => new(new DefinitionId(key),
            key, P3EquipmentCategory.Structure, new[] { Vector2Int.zero }, 255, permanent: effects);
        private static P3EquipmentPlacement At(P3EquipmentModel model, int x = 0, int y = 0, int rotation = 0,
            InstanceId id = default) => new(id, model, new Vector2Int(x, y), rotation);

        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal P3EquipmentRun Equipment => Weapons.Equipment;
            internal Battle() => Weapons = new P3WeaponRun(Combat, seed: 41);
            internal ShipMotor Add(int index = 3, Vector3 position = default, bool station = false, ShipSide side = ShipSide.Player,
                Vector3 speed = default)
            {
                var hull = SurvivalCatalog.Stock.FleetHulls.Ships[index];
                var pose = new ShipKinematics(position, Quaternion.identity, speed, Vector3.zero);
                return station ? Combat.AddShip(hull.Configuration, pose, side, new Vector3(100, 100, 100)) : hull.Spawn(Combat, pose, side);
            }
            internal void Set(in ShipSnapshot ship, float hull, float shield, float energy, float recovery = 0,
                float generator = 0, float delay = 3) => Assert.That(Combat.TrySetP3Resources(ship.Id,
                new P3ResourceProfile(hull, shield, recovery, delay, energy, generator)), Is.True);
            internal void Advance(int count = 5)
            {
                for (int i = 0; i < count; i++) Combat.AdvanceStep();
            }
            internal P3EquipmentState Apply(in ShipSnapshot ship, params P3EquipmentPlacement[] draft)
            {
                Assert.That(Equipment.TryApplyDiagnostic(ship.Id, draft, out var error), Is.True, error);
                return Equipment.Read(ship.Id);
            }
            public void Dispose() { Weapons.Dispose(); Combat.Dispose(); }
        }

        [Test]
        public void B9_T04_T15_T22_T47_T48_T108_T109_AtomicMoveStableIDsAndIdenticalDraft()
        {
            using var battle = new Battle();
            var ship = battle.Add();
            var other = battle.Add(1, new Vector3(5000, 0, 0));
            var shield = Stock("shield");
            var grid = battle.Apply(ship.Snapshot, At(shield), At(Stock("regenerator"), 1, 1));
            var first = grid.Grid.Placements[0];
            var second = grid.Grid.Placements[1];
            long ids = battle.Combat.Movement.RunIds.LastReserved;
            var before = ship.Snapshot;
            var extreme = Model("extreme", Effect("extreme-gain", P3EquipmentStat.Shield, P3ModifierKind.Absolute, double.MaxValue));
            Assert.That(battle.Equipment.TryApplyDiagnostic(before.Id,
                new[] { first, second, At(extreme, 4), At(extreme, 5) }, out _), Is.False);
            Assert.That(battle.Equipment.TryApplyDiagnostic(before.Id,
                new[] { At(shield, 5, 5, 1, first.Id), second }, out _), Is.False);
            Assert.That(battle.Equipment.TryApplyDiagnostic(other.Snapshot.Id, new[] { first }, out _), Is.False);
            Assert.That(battle.Equipment.Read(before.Id), Is.SameAs(grid));
            Assert.That(battle.Combat.Movement.RunIds.LastReserved, Is.EqualTo(ids));
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(before.Resources.Shield));
            Assert.That(battle.Apply(before, second, first), Is.SameAs(grid));
            var moved = battle.Apply(before, At(shield, 2, 2, 1, first.Id), second);
            Assert.That(moved.Grid.At(new Vector2Int(2, 2)), Is.EqualTo(first.Id));
            Assert.That(moved.Version, Is.EqualTo(grid.Version + 1));
            Assert.That(moved.Permanent.MaxShield, Is.EqualTo(grid.Permanent.MaxShield));
            Assert.That(battle.Combat.Movement.RunIds.LastReserved, Is.EqualTo(ids));
        }

        [Test]
        public void B9_T50_T57_T60_T112_ClampsAllResourcesAndNeverRefillsOrResurrects()
        {
            using var battle = new Battle();
            var ship = battle.Add();
            var original = ship.Snapshot;
            var id = original.Id;
            battle.Set(original, 1000, 1000, 1000);
            battle.Combat.QueueP3DiagnosticHit(id, 400, 0);
            battle.Advance(1);
            Assert.That(battle.Combat.TrySetDiagnosticP3Energy(id, 650), Is.True);
            var before = ship.Snapshot;
            var raise = Model("raise", Effect("raise-hull", P3EquipmentStat.Hull, P3ModifierKind.Absolute, 1000),
                Effect("raise-shield", P3EquipmentStat.Shield, P3ModifierKind.Absolute, 1000),
                Effect("raise-energy", P3EquipmentStat.EnergyCapacity, P3ModifierKind.Absolute, 1000));
            var lower = Model("lower", Effect("lower-hull", P3EquipmentStat.Hull, P3ModifierKind.Absolute, -600),
                Effect("lower-shield", P3EquipmentStat.Shield, P3ModifierKind.Absolute, -600),
                Effect("lower-energy", P3EquipmentStat.EnergyCapacity, P3ModifierKind.Absolute, -600));
            var raised = battle.Apply(before, At(raise));
            Assert.That(raised.Effective.MaxShield, Is.EqualTo(2000));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(650));
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(before.Resources.Hull));
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(600));
            battle.Apply(before, At(lower));
            battle.Apply(before, At(raise));
            var now = ship.Snapshot;
            Assert.That(now.Resources.Hull, Is.EqualTo(400));
            Assert.That(now.Resources.Shield, Is.EqualTo(400));
            Assert.That(now.P3WeaponEnergyMJ, Is.EqualTo(400));
            battle.Combat.QueueP3DiagnosticHit(id, float.MaxValue, 4000);
            battle.Advance(5);
            Assert.That(ship.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(battle.Equipment.TryApplyDiagnostic(id, new[] { At(raise) }, out _), Is.False);
            Assert.That(ship.Snapshot.Resources.Hull, Is.Zero);
        }

        [Test]
        public void B9_T58_T59_RefitPreservesDamageClockAndAnchorsNewGeneration()
        {
            using var battle = new Battle();
            var ship = battle.Add();
            var id = ship.Snapshot.Id;
            battle.Set(ship.Snapshot, 1000, 1000, 1000, 40, 100, 3);
            battle.Combat.QueueP3DiagnosticHit(id, 500, 0);
            battle.Advance(51);
            Assert.That(battle.Combat.TrySetDiagnosticP3Energy(id, 500), Is.True);
            battle.Advance(25);
            double delay = battle.Combat.ShieldDelayRemaining(id);
            double energy = ship.Snapshot.P3WeaponEnergyMJ;
            var energyModule = Stock("reactor");
            battle.Apply(ship.Snapshot, At(energyModule));
            Assert.That(battle.Combat.ShieldDelayRemaining(id), Is.EqualTo(delay));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(energy));
            battle.Advance(25);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(energy + 125).Within(1e-8));
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(500));
        }

        [Test]
        public void B9_T61_T63_MotionUpdatesWithNoVelocityMassOrGeometryReset()
        {
            using var battle = new Battle();
            var ship = battle.Add(speed: new Vector3(0, 0, 50));
            var baseline = ship.Snapshot;
            var mass = ship.Body.mass;
            var limits = baseline.Stats.Motion.Flight;
            var state = battle.Apply(baseline, At(Stock("drive")));
            var flight = ship.Snapshot.Stats.Motion.Flight;
            Assert.That(flight.ForwardSpeed, Is.EqualTo(limits.ForwardSpeed * 1.2).Within(0.001));
            Assert.That(flight.LateralSpeed, Is.GreaterThan(limits.LateralSpeed));
            Assert.That(flight.ReverseSpeed, Is.GreaterThan(limits.ReverseSpeed));
            Assert.That(flight.ForwardAcceleration, Is.EqualTo(limits.ForwardAcceleration * 1.25).Within(0.001));
            Assert.That(flight.MaxAngularSpeed, Is.GreaterThan(limits.MaxAngularSpeed));
            Assert.That(flight.Size, Is.EqualTo(limits.Size));
            Assert.That(ship.Body.mass, Is.EqualTo(mass));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(baseline.Kinematics.LinearVelocity));
            var brake = Model("slower", Effect("slow", P3EquipmentStat.ForwardSpeed, P3ModifierKind.Relative, -0.99));
            battle.Apply(baseline, At(brake));
            Assert.That(ship.Body.linearVelocity.z, Is.EqualTo(50));
            battle.Advance(1);
            Assert.That(ship.Body.linearVelocity.z, Is.LessThan(50).And.GreaterThan(2));
            Assert.That(state.Base.Motion.Flight, Is.SameAs(limits));
        }

        [TestCase("beam.continuous", "ActiveBeam", 5)]
        [TestCase("beam.charged", "Charging", 100)]
        [TestCase("burst", "Burst", 10)]
        [TestCase("sequential", "SequentialVolley", 10)]
        public void B9_T68_T79_ActiveActionsKeepOriginalBarrelsStatsAndCooldown(string key, string phase, int followup)
        {
            using var battle = new Battle();
            var ship = battle.Add(1);
            battle.Add(0, new Vector3(0, 250, 600), side: ShipSide.Enemy);
            battle.Set(ship.Snapshot, 5000, 0, 5000);
            var install = new HullInstallation(new DefinitionId("diagnostic.b9.mount"), InstallationKind.Turret,
                InstallationCalibre.XL, new Vector3(0, 250, 0), Quaternion.identity, 2, 180, 0, 180, -20, 70);
            var battery = battle.Weapons.Attach(ship, FleetHullClass.D, new[] { install });
            var mount = battery.Mounts[0];
            var weapon = SurvivalCatalog.Stock.P3Weapons.Models.Single(entry => entry.Id.Value == $"weapon.b8.test.{key}");
            int barrels = key == "sequential" ? 2 : 1;
            Assert.That(battle.Weapons.EquipVolley(mount, weapon, weapon.BaseStats, barrels), Is.True);
            mount.Target = new Vector3(0, 250, 600);
            mount.RepeatAutomatic = true;
            battery.Request(0, ShotOrigin.Automatic);
            battle.Advance();
            var id = ship.Snapshot.Id;
            var initial = mount.Snapshot(id, battle.Combat.Movement.StepNumber);
            Assert.That(initial.Phase.ToString(), Is.EqualTo(phase));
            var patch = battle.Apply(ship.Snapshot, At(Stock("targeting")));
            var updated = mount.Snapshot(id, battle.Combat.Movement.StepNumber);
            Assert.That(updated.NextStep, Is.EqualTo(initial.NextStep));
            Assert.That(updated.Equipped[0].Id, Is.EqualTo(initial.Equipped[0].Id));
            Assert.That(updated.ActiveStats.Value.Matches(initial.ActiveStats.Value), Is.True);
            Assert.That(updated.Equipped[0].Stats.Matches(weapon.BaseStats), Is.False);
            if (barrels == 2)
                Assert.That(updated.Equipped[1].Stats.Matches(updated.Equipped[0].Stats), Is.True);
            battle.Advance(followup);
            Assert.That(mount.LastVolley.WeaponStats.Matches(weapon.BaseStats), Is.True);
            if (battle.Weapons.Flights.Count > 0)
                Assert.That(battle.Weapons.Flights.At(0).Hull, Is.EqualTo(weapon.BaseStats.HullDamageHP));
            if (mount.Phase(battle.Combat.Movement.StepNumber) != P3MountPhase.Cooldown)
                battle.Advance(key == "beam.continuous" ? 90 : 10);
            var cooldown = mount.Snapshot(id, battle.Combat.Movement.StepNumber);
            Assert.That(cooldown.Phase, Is.EqualTo(P3MountPhase.Cooldown));
            battle.Apply(ship.Snapshot, patch.Grid.Placements.ToArray());
            battle.Apply(ship.Snapshot);
            Assert.That(mount.Snapshot(id, battle.Combat.Movement.StepNumber).NextStep, Is.EqualTo(cooldown.NextStep));
        }

        [Test]
        public void B9_T80_T88_FunctionalModulesUseOneIDAndKeepSpentChargesAcrossMoves()
        {
            using var battle = new Battle();
            var ship = battle.Add(3);
            var target = battle.Add(0, new Vector3(0, 0, 400));
            var repair = Stock("module.b7.test.repair");
            var defense = Stock("module.b7.test.pd.1x1");
            var fitted = battle.Apply(ship.Snapshot, At(defense), At(repair, 2));
            var launcher = new InstanceId(1000);
            var fixture = new DefinitionId("diagnostic.b9.flight");
            var guidance = new GuidedParameters(GuidedFamily.Missile, GuidedFuse.Contact, 0, 1, 1, 25,
                20, 18000, 100, 0, 250, 0, true);
            var launch = new GuidedLaunch(launcher, ShipSide.Enemy, ShotOrigin.Manual, fixture, fixture, launcher,
                0, 1, target.Snapshot.Id, new double3(0, 200, 200), new double3(0, 0, 1), default, 2500, 100, 100,
                guidance, 100, 60);
            Assert.That(battle.Weapons.Flights.TryLaunchGuidedBatch(new[] { launch }, new InstanceId[1], () => true), Is.True);
            double healed = 0;
            battle.Weapons.Modules.RepairApplied += repairEvent => healed += repairEvent.Actual;
            battle.Combat.QueueP3DiagnosticHit(target.Snapshot.Id, float.MaxValue, 700);
            battle.Advance(10);
            Assert.That(healed, Is.Positive);
            var defenseId = fitted.Grid.Placements[0].Id;
            var initial = battle.Weapons.Modules.Read(defenseId).Value;
            Assert.That(initial.Charges, Is.LessThan(2));
            battle.Apply(ship.Snapshot, At(defense, 1, 4, 1, defenseId), fitted.Grid.Placements[1]);
            var after = battle.Weapons.Modules.Read(defenseId).Value;
            Assert.That(after.Charges, Is.EqualTo(initial.Charges));
            Assert.That(after.RechargeElapsed, Is.EqualTo(initial.RechargeElapsed));
            Assert.That(battle.Weapons.Modules.Count, Is.EqualTo(2));
            Assert.That(battle.Equipment.Read(ship.Snapshot.Id).Grid.At(new Vector2Int(1, 4)), Is.EqualTo(defenseId));
            var snapshot = battle.Equipment.Capture(ship.Snapshot.Id);
            Assert.That(snapshot.Functional.Select(module => module.Id), Does.Contain(defenseId));
            Assert.That(snapshot.WorkingTick, Is.EqualTo(2));
        }

        [Test]
        public void B9_T89_T105_ConditionClocksPermanentDenominatorAndIndependentInstances()
        {
            using var battle = new Battle();
            var ship = battle.Add();
            var id = ship.Snapshot.Id;
            battle.Set(ship.Snapshot, 100000, 100000, 1000);
            var reserve = Stock("reserve");
            var state = battle.Apply(ship.Snapshot, At(reserve));
            var first = state.Grid.Placements[0];
            var shield = new DefinitionId("reserve.shield");
            var energy = new DefinitionId("reserve.energy");
            var hull = new DefinitionId("reserve.hull");
            battle.Combat.QueueP3DiagnosticHit(id, 70000, 0);
            Assert.That(battle.Combat.TrySetDiagnosticP3Energy(id, 250), Is.True);
            battle.Advance();
            state = battle.Equipment.Read(id);
            Assert.That(state.Conditions[(first.Id, shield)].Phase, Is.EqualTo(P3ConditionPhase.Active));
            Assert.That(state.Conditions[(first.Id, energy)].Phase, Is.EqualTo(P3ConditionPhase.Active));
            Assert.That(state.Conditions[(first.Id, hull)].Phase, Is.EqualTo(P3ConditionPhase.Ready));
            Assert.That(state.Conditions[(first.Id, shield)].Until, Is.EqualTo(31));
            Assert.That(ship.Snapshot.Stats.MaxShield, Is.EqualTo(150000));
            Assert.That(reserve.Conditions[0].ReadRatio(ship.Snapshot, state.Permanent.P3Resources), Is.EqualTo(0.3));

            var withSecond = battle.Apply(ship.Snapshot, At(reserve, 1, 0, 1, first.Id), At(reserve, 2, 0));
            var second = withSecond.Grid.Placements[1];
            Assert.That(withSecond.Conditions[(first.Id, shield)].Until, Is.EqualTo(31));
            Assert.That(withSecond.Conditions[(second.Id, shield)].Phase, Is.EqualTo(P3ConditionPhase.Ready));
            battle.Advance();
            state = battle.Equipment.Read(id);
            Assert.That(state.Conditions[(second.Id, shield)].Until, Is.EqualTo(32));
            Assert.That(ship.Snapshot.Stats.MaxShield, Is.EqualTo(200000));
            battle.Combat.Movement.Paused = true;
            battle.Advance(50);
            battle.Combat.AdvanceFrame(1);
            Assert.That(battle.Equipment.WorkingTick, Is.EqualTo(2));
            Assert.That(battle.Equipment.Read(id), Is.SameAs(state));
            battle.Combat.Movement.Paused = false;
            battle.Advance(29 * 5);
            state = battle.Equipment.Read(id);
            Assert.That(state.Conditions[(first.Id, shield)].Phase, Is.EqualTo(P3ConditionPhase.Cooldown));
            Assert.That(state.Conditions[(first.Id, shield)].Until, Is.EqualTo(81));
            Assert.That(ship.Snapshot.Stats.MaxShield, Is.EqualTo(150000));
            battle.Advance(5);
            Assert.That(ship.Snapshot.Stats.MaxShield, Is.EqualTo(100000));
            battle.Advance(49 * 5);
            Assert.That(battle.Equipment.Read(id).Conditions[(first.Id, shield)].Phase, Is.EqualTo(P3ConditionPhase.Active));

            battle.Combat.QueueP3DiagnosticHit(id, float.MaxValue, 10000);
            battle.Advance(5);
            Assert.That(battle.Equipment.Read(id).Conditions[(first.Id, hull)].Phase, Is.EqualTo(P3ConditionPhase.Active));
            battle.Combat.QueueP3DiagnosticHit(id, float.MaxValue, 200000);
            battle.Advance(5);
            Assert.That(battle.Equipment.Read(id), Is.Null);
        }

        [Test]
        public void B9_T94_T104_T110_T111_ZeroResourcesAndTemporaryCapacityClampOnExpiry()
        {
            using var battle = new Battle();
            var ship = battle.Add();
            var id = ship.Snapshot.Id;
            battle.Set(ship.Snapshot, 100000, 0, 1000);
            var reserve = Stock("reserve");
            var timer = new P3ConditionDefinition(new DefinitionId("timer"), P3ConditionResource.Hull,
                P3ConditionOperator.AtLeast, 0, 0.2, 5,
                new[] { Effect("buffer", P3EquipmentStat.EnergyCapacity, P3ModifierKind.Absolute, 500) });
            var device = new P3EquipmentModel(new DefinitionId("buffer"), "Buffer", P3EquipmentCategory.Conditional,
                new[] { Vector2Int.zero }, 255, conditions: new[] { timer });
            var fitted = battle.Apply(ship.Snapshot, At(reserve), At(device, 1));
            battle.Advance();
            var state = battle.Equipment.Read(id);
            Assert.That(reserve.Conditions[0].ReadRatio(ship.Snapshot, state.Permanent.P3Resources), Is.Null);
            Assert.That(state.Conditions[(fitted.Grid.Placements[0].Id, reserve.Conditions[0].Id)].Phase,
                Is.EqualTo(P3ConditionPhase.Ready));
            Assert.That(state.Carrier, Is.EqualTo(id));
            Assert.That(state.Hull, Is.EqualTo(ship.Snapshot.HullId));
            Assert.That(state.Permanent.P3Resources.MaxWeaponEnergyMJ, Is.EqualTo(1000));
            Assert.That(state.Effective.P3Resources.MaxWeaponEnergyMJ, Is.EqualTo(1500));
            Assert.That(battle.Combat.TrySetDiagnosticP3Energy(id, 1300), Is.True);
            battle.Advance(10);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(1000));
            Assert.That(battle.Equipment.Read(id).Grid, Is.SameAs(state.Grid));
        }

        [Test]
        public void B9_T107_ConditionTimelineIndependentOfFrameSize()
        {
            string Run(int frames)
            {
                using var battle = new Battle();
                var ship = battle.Add();
                battle.Set(ship.Snapshot, 1000, 1000, 1000);
                battle.Combat.QueueP3DiagnosticHit(ship.Snapshot.Id, 850, 0);
                battle.Apply(ship.Snapshot, At(Stock("reserve")));
                for (int i = 0; i < frames * 9; i++) battle.Combat.AdvanceFrame(1d / frames);
                var end = battle.Equipment.Read(ship.Snapshot.Id);
                return $"{battle.Equipment.WorkingTick}/{end.Effective.MaxShield}/{battle.Equipment.Metrics.ConditionTransitions}/" +
                    string.Join(",", end.Conditions.Values.Select(state => $"{state.Phase}:{state.Until}"));
            }
            Assert.That(Run(120), Is.EqualTo(Run(20)));
        }

        [Test]
        public void B9_T113_T115_FiveWeaponFamiliesUseOneCombatPhaseWithEquipment()
        {
            using var battle = new Battle();
            var stock = SurvivalCatalog.Stock.P3Weapons.Models;
            var target = battle.Add(3, new Vector3(0, 250, 1400), side: ShipSide.Enemy);
            var support = battle.Add(3, new Vector3(0, 0, -350));
            var ally = battle.Add(0, new Vector3(0, 0, -550));
            battle.Combat.QueueP3DiagnosticHit(ally.Snapshot.Id, float.MaxValue, 500);
            battle.Apply(support.Snapshot, At(Stock("module.b7.test.pd.1x1")), At(Stock("module.b7.test.repair"), 2),
                At(Stock("reserve"), 4));
            Assert.That(battle.Combat.TrySetDiagnosticP3Energy(support.Snapshot.Id, 0), Is.True);
            int hits = 0, repairs = 0;
            battle.Weapons.BeamApplied += _ => hits++;
            battle.Weapons.Modules.RepairApplied += _ => repairs++;
            var mounts = new System.Collections.Generic.List<P3Mount>();
            string[] keys = { "weapon.b8.test.energy", "weapon.b8.test.ballistic", "weapon.b6.test.missile",
                "weapon.b6.test.torpedo", "weapon.b8.test.beam.pulse" };
            for (int i = 0; i < keys.Length; i++)
            {
                var model = stock.Single(entry => entry.Id.Value == keys[i]);
                var ship = battle.Add(1, new Vector3((i - 2) * 145, 0, 0));
                var installation = new HullInstallation(new DefinitionId("diagnostic.b9.mixed"), InstallationKind.Turret,
                    InstallationCalibre.XL, new Vector3(0, 250, 0), Quaternion.identity, 1, 180, 0, 180, -20, 70);
                var battery = battle.Weapons.Attach(ship, FleetHullClass.D, new[] { installation });
                var mount = battery.Mounts[0];
                var loadout = battle.Apply(ship.Snapshot, At(Stock("targeting")));
                Assert.That(battle.Weapons.EquipVolley(mount, model, model.BaseStats, 1), Is.True);
                Assert.That(mount.At(0).Model.Family, Is.EqualTo(model.Family));
                Assert.That(loadout.Grid.OccupiedCount, Is.EqualTo(1));
                mount.LockedTarget = target.Snapshot.Id;
                mount.Target = target.Snapshot.Kinematics.Position;
                battery.Request(0, ShotOrigin.Automatic);
                mounts.Add(mount);
            }
            battle.Advance();
            Assert.That(mounts.Select(mount => mount.LastAttempt), Is.All.EqualTo(P3ShotStatus.Fired));
            Assert.That(hits, Is.EqualTo(1));
            Assert.That(repairs, Is.EqualTo(1));
            Assert.That(battle.Weapons.Flights.Count, Is.EqualTo(4));
            Assert.That(battle.Weapons.Flights.GuidedCount, Is.EqualTo(2));
            Assert.That(battle.Equipment.Read(support.Snapshot.Id).Conditions.Values.Any(state => state.Phase == P3ConditionPhase.Active), Is.True);
        }

        [Test]
        public void B9_T106_T114_ProfileFilledGridsAndSeveralTimedCarriersSeed41()
        {
            using var battle = new Battle();
            var cell = Model("profile", Effect("profile-shield", P3EquipmentStat.Shield, P3ModifierKind.Absolute, 10));
            var reserve = Stock("reserve");
            var carriers = new[] { battle.Add(0), battle.Add(3, new Vector3(3000, 0, 0)),
                battle.Add(6, new Vector3(7000, 0, 0)), battle.Add(0, new Vector3(12000, 0, 0), station: true) };
            foreach (var ship in carriers)
            {
                var snapshot = ship.Snapshot;
                var size = battle.Equipment.Read(snapshot.Id).Grid.Size;
                var draft = Enumerable.Range(0, size.x * size.y)
                    .Select(index => At(index == 0 ? reserve : cell, index % size.x, index / size.x)).ToArray();
                if (size.x == 6)
                {
                    draft = draft.Take(1).Concat(new[] { At(Stock("shield"), 1, 1), At(Stock("coupler"), 0, 1),
                        At(Stock("regenerator"), 2, 2), At(Stock("reactor"), 0, 4), At(Stock("module.b7.test.repair"), 3, 0) }).ToArray();
                }
                var state = battle.Apply(snapshot, draft);
                var grid = state.Grid;
                battle.Combat.QueueP3DiagnosticHit(snapshot.Id, float.MaxValue, 0);
                Debug.Log(FormattableString.Invariant($"B9 profile size={size.x} modules={draft.Length} cells={grid.OccupiedCount} pairs={grid.Neighbors.Count} local={grid.Adjustments.Sum(local => local.Applications)} permanent={grid.Permanent.Count} conditions={state.Conditions.Count} gridMs={grid.MapTime * 1000d / Clock.Frequency:F4} adjacencyMs={grid.AdjacencyTime * 1000d / Clock.Frequency:F4}"));
            }
            battle.Advance(5);
            var start = Clock.GetTimestamp();
            var stable = battle.Equipment.Metrics;
            battle.Advance(100);
            var end = battle.Equipment.Metrics;
            Assert.That(end.GeometryBuilds, Is.EqualTo(4));
            Assert.That(end.PermanentBuilds, Is.EqualTo(4));
            Assert.That(end.EffectiveBuilds, Is.EqualTo(stable.EffectiveBuilds));
            Assert.That(end.ConditionTransitions, Is.EqualTo(4));
            Debug.Log(FormattableString.Invariant($"B9 profile ticks=105 seed=41 checks={end.ConditionChecks} transitions={end.ConditionTransitions} geometry={end.GeometryBuilds} permanent={end.PermanentBuilds} effective={end.EffectiveBuilds} permanentMs={end.PermanentTime * 1000d / Clock.Frequency:F4} effectiveMs={end.EffectiveTime * 1000d / Clock.Frequency:F4} applyMs={end.ApplyTime * 1000d / Clock.Frequency:F4} stableCombatMs={(Clock.GetTimestamp() - start) * 1000d / Clock.Frequency:F4}"));
        }
    }
}
