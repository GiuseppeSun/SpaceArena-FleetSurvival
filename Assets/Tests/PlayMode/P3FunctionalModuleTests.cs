using System;
using System.Collections.Generic;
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
    public sealed class P3FunctionalModuleTests
    {
        private static readonly DefinitionId Fixture = new("diagnostic.b7.fixture");
        private static readonly double3 Forward = new(0, 0, 1);
        private static readonly InstanceId Missing = new(100000);
        private static FleetHull Hull(int index) => SurvivalCatalog.Stock.FleetHulls.Ships[index];
        private static P3ModuleModel Model(string key) =>
            SurvivalCatalog.Stock.DiagnosticModules.Find(new DefinitionId("module.b7.test." + key));
        private static P3ModuleModel Defense(float radius = 750, float damage = 60,
            int charges = 2, double interval = 5, Vector3 point = default) =>
            Model("pd.1x1").WithDiagnosticStats(new P3ModuleStats(radius, point, damage, charges, interval));
        private static P3ModuleModel Repair(double rate = 300, float radius = 650, Vector3 point = default) =>
            Model("repair").WithDiagnosticStats(new P3ModuleStats(radius, point, repairPerSecond: rate));

        private sealed class Battle : IDisposable
        {
            public readonly CombatRun Combat = new();
            public readonly P3WeaponRun Weapons;
            public readonly List<P3PointDefenseEvent> Pulses = new();
            public readonly List<P3RepairEvent> Repairs = new();
            public readonly List<FlightEnd> Ends = new();
            public int Explosions;
            public P3FunctionalModules Modules => Weapons.Modules;
            public ProjectileRun Flights => Weapons.Flights;

            public Battle()
            {
                Weapons = new P3WeaponRun(Combat, seed: 41);
                Modules.Interception += Pulses.Add;
                Modules.RepairApplied += Repairs.Add;
                Weapons.GuidedFinished += Ends.Add;
                Weapons.Explosion += _ => Explosions++;
            }

            public void Step(int steps = 5)
            {
                for (int i = 0; i < steps; i++)
                    Combat.AdvanceStep();
            }

            public ShipMotor Ship(int index, float x = 0, float z = 0, ShipSide side = ShipSide.Player,
                Quaternion? orientation = null) =>
                Hull(index).Spawn(Combat, new ShipKinematics(new Vector3(x, 0, z),
                    orientation ?? Quaternion.identity, Vector3.zero, Vector3.zero), side);

            public ShipMotor Base(float x = 0, float z = 0) =>
                Combat.AddShip(Hull(0).Configuration, new ShipKinematics(new Vector3(x, 0, z),
                    Quaternion.identity, Vector3.zero, Vector3.zero), ShipSide.Player, new Vector3(40, 40, 40));

            public InstanceId Install(ShipMotor carrier, P3ModuleModel model)
            {
                Assert.That(Modules.TryEquip(carrier.Snapshot.Id, model, out var id), Is.True);
                return id;
            }

            public void Hurt(ShipMotor target, float hullDamage)
            {
                var id = target.Snapshot.Id;
                Assert.That(Combat.QueueP3DiagnosticHit(id, float.MaxValue, 0), Is.True);
                Assert.That(Combat.QueueP3DiagnosticHit(id, 0, hullDamage), Is.True);
            }

            public void EmptyEnergy(ShipMotor ship)
            {
                var old = ship.Snapshot.Stats.P3Resources;
                Assert.That(Combat.TrySetP3Resources(ship.Snapshot.Id, new P3ResourceProfile(old.MaxHullHP,
                    old.MaxShieldF, old.ShieldRecoveryFPerSecond, old.ShieldRecoveryDelaySeconds, 0, 0)), Is.True);
            }

            public InstanceId Launch(double x = 0, double y = 200, double z = 200, float hp = 100,
                ShipSide side = ShipSide.Enemy, GuidedFamily family = GuidedFamily.Missile,
                InstanceId target = default, float life = 20, float speed = 0)
            {
                var source = new InstanceId(100001);
                var settings = new GuidedParameters(family, GuidedFuse.Contact, speed, Math.Max(1, speed), 1, 25,
                    life, 18000, hp, 0, 250, 0, true);
                var shot = new GuidedLaunch(source, side, ShotOrigin.Manual, Fixture, Fixture, source, 0,
                    family == GuidedFamily.Missile ? 1 : 2, target.IsValid ? target : Missing,
                    new double3(x, y, z), Forward, default, 2500, 6000, 6000, settings, 100, 60);
                var issued = new InstanceId[1];
                Assert.That(Flights.TryLaunchGuidedBatch(new[] { shot }, issued, () => true), Is.True);
                return issued[0];
            }

            public InstanceId LaunchOrdinary(double3 position, ShipSide side = ShipSide.Enemy, float speed = 10,
                float damage = 1)
            {
                var source = new InstanceId(100001);
                var shot = new OrdinaryShot(source, side, ShotOrigin.Manual, Fixture, Fixture, source, 0, 0,
                    position, Forward, default, speed, 18000, 0, 0, damage, damage, ProjectileStyle.Cannon);
                var issued = new InstanceId[1];
                Assert.That(Flights.TryLaunchOrdinaryBatch(new[] { shot }, issued, () => true), Is.True);
                return issued[0];
            }

            public GuidedSnapshot Guided(InstanceId id)
            {
                Assert.That(Flights.TryGetGuided(id, out var snapshot), Is.True);
                return snapshot;
            }

            public P3ModuleSnapshot State(InstanceId id) => Enumerable.Range(0, Modules.Count).Select(Modules.SnapshotAt)
                .Single(module => module.Id == id);

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        [TestCase(0, false, false, false, false)]
        [TestCase(1, true, false, false, false)]
        [TestCase(2, true, true, false, false)]
        [TestCase(3, true, true, false, true)]
        [TestCase(4, true, true, true, true)]
        [TestCase(5, true, true, true, true)]
        [TestCase(6, true, true, true, true)]
        [TestCase(7, true, true, true, true)]
        public void B7_T04_T08_CompatibilityAndTransactionalIds(int carrier, bool one, bool two, bool three, bool repair)
        {
            using var battle = new Battle();
            var ship = carrier == 7 ? battle.Base() : battle.Ship(carrier);
            string[] keys = { "pd.1x1", "pd.2x2", "pd.3x3", "repair" };
            bool[] expected = { one, two, three, repair };
            for (int i = 0; i < keys.Length; i++)
            {
                long before = battle.Combat.Movement.RunIds.LastReserved;
                int count = battle.Modules.Count;
                Assert.That(battle.Modules.TryEquip(ship.Snapshot.Id, Model(keys[i]), out var id), Is.EqualTo(expected[i]));
                Assert.That(battle.Combat.Movement.RunIds.LastReserved, Is.EqualTo(before + (expected[i] ? 1 : 0)));
                Assert.That(battle.Modules.Count, Is.EqualTo(count + (expected[i] ? 1 : 0)));
                Assert.That(id.IsValid, Is.EqualTo(expected[i]));
            }
            if (!one)
                return;
            var first = battle.Install(ship, Defense(damage: 100));
            var second = battle.Install(ship, Defense(damage: 100));
            Assert.That(first.Value, Is.LessThan(second.Value));
            foreach (int i in Enumerable.Range(0, battle.Modules.Count).Reverse())
            {
                var id = battle.Modules.SnapshotAt(i).Id;
                if (id != first && id != second)
                    battle.Modules.Remove(id);
            }
            battle.Launch(y: 300);
            battle.Step();
            Assert.That(battle.State(first).Charges, Is.EqualTo(1));
            Assert.That(battle.State(second).Charges, Is.EqualTo(2));
            Assert.That(battle.State(first).Model.Id, Is.EqualTo(battle.State(second).Model.Id));
        }

        [Test]
        public void B7_T09_T18_TargetFiltersDistanceStableTieAndPreservedFlight()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(1);
            var other = battle.Ship(0, z: 1500);
            var missile = battle.Launch(-35, 200, 125, target: other.Snapshot.Id);
            var torpedo = battle.Launch(35, 200, 125, family: GuidedFamily.Torpedo, target: other.Snapshot.Id);
            var farther = battle.Launch(200, 200, 125, target: other.Snapshot.Id);
            var outside = battle.Launch(800, 200, 125);
            var friendly = battle.Launch(0, 100, 20, side: ShipSide.Player);
            var ordinary = battle.LaunchOrdinary(new double3(0, 180, 90));
            var module = battle.Install(carrier, Defense(radius: 500, damage: 20));
            battle.Step();
            Assert.That(battle.Pulses.Single().Ordnance, Is.EqualTo(missile));
            var current = battle.Guided(missile);
            Assert.That(current.HP, Is.EqualTo(80));
            Assert.That(current.Target, Is.EqualTo(other.Snapshot.Id));
            Assert.That(current.ReacquireUsed, Is.False);
            Assert.That(current.Launch.Parameters.BlastRadius, Is.EqualTo(250));
            Assert.That(current.Launch.Parameters.Fuse, Is.EqualTo(GuidedFuse.Contact));
            Assert.That(current.Path, Is.GreaterThan(0));
            battle.Step();
            Assert.That(battle.Pulses.Select(pulse => pulse.Ordnance), Is.EqualTo(new[] { missile, missile }));
            Assert.That(battle.State(module).Charges, Is.Zero);
            Assert.That(battle.Guided(torpedo).HP, Is.EqualTo(100));
            Assert.That(battle.Guided(farther).HP, Is.EqualTo(100));
            Assert.That(battle.Guided(outside).HP, Is.EqualTo(100));
            Assert.That(battle.Guided(friendly).HP, Is.EqualTo(100));
            Assert.That(Enumerable.Range(0, battle.Flights.Count).Any(i => battle.Flights.At(i).Id == ordinary), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void B7_T19_T30_SequentialInterceptsUseCurrentHpAndNeverDetonate(bool secondary)
        {
            using var battle = new Battle();
            var firstCarrier = battle.Ship(1);
            var nextCarrier = battle.Ship(2, x: 90);
            var ally = battle.Ship(0, z: 110);
            var enemy = battle.Ship(0, z: 130, side: ShipSide.Enemy);
            var thirdModule = battle.Install(nextCarrier, Defense());
            var firstModule = battle.Install(firstCarrier, Defense());
            var secondModule = battle.Install(firstCarrier, Defense());
            var missile = battle.Launch();
            var next = secondary ? battle.Launch(z: 400, family: GuidedFamily.Torpedo) : default;
            var expiry = battle.Launch(z: 500, life: 0.06f);
            battle.Step();
            Assert.That(battle.Pulses.Select(pulse => pulse.Module), Is.EqualTo(secondary
                ? new[] { firstModule, secondModule, thirdModule } : new[] { firstModule, secondModule }));
            Assert.That(battle.Pulses.Take(2).Select(pulse => pulse.Ordnance), Is.All.EqualTo(missile));
            Assert.That(battle.Pulses[0].HPAfter, Is.EqualTo(40));
            Assert.That(battle.Pulses[1].ActualDamage, Is.EqualTo(40));
            Assert.That(battle.Pulses[1].NominalDamage, Is.EqualTo(60));
            Assert.That(battle.Pulses[1].ChargesBefore, Is.EqualTo(2));
            Assert.That(battle.Pulses[1].ChargesAfter, Is.EqualTo(1));
            Assert.That(battle.Pulses[1].Destroyed, Is.True);
            Assert.That(battle.Ends.Single(end => end.Shot.Id == missile).Reason, Is.EqualTo(EndReason.Intercepted));
            Assert.That(battle.Ends.Single(end => end.Shot.Id == expiry).Reason, Is.EqualTo(EndReason.Lifetime));
            Assert.That(battle.Flights.TryGetGuided(missile, out _), Is.False);
            Assert.That(battle.Explosions, Is.Zero);
            Assert.That(ally.Snapshot.Resources.Shield, Is.EqualTo(ally.Snapshot.Stats.MaxShield));
            Assert.That(enemy.Snapshot.Resources.Shield, Is.EqualTo(enemy.Snapshot.Stats.MaxShield));
            if (secondary)
            {
                Assert.That(battle.Pulses[2].Ordnance, Is.EqualTo(next));
                Assert.That(battle.Pulses[2].Family, Is.EqualTo(GuidedFamily.Torpedo));
                Assert.That(battle.Pulses[2].Calibre, Is.EqualTo(InstallationCalibre.L));
            }
            Assert.That(battle.State(thirdModule).Charges, Is.EqualTo(secondary ? 1 : 2));
        }

        [Test]
        public void B7_T31_T40_SequentialRechargePreservesOverflowPauseAndExistingProgress()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(1);
            var id = battle.Install(carrier, Defense(damage: 100, interval: 0.25));
            battle.EmptyEnergy(carrier);
            battle.Step(50);
            Assert.That(battle.State(id).Charges, Is.EqualTo(2));
            Assert.That(battle.State(id).RechargeElapsed, Is.Zero);
            battle.Launch();
            battle.Launch();
            battle.Launch();
            battle.Step(); // first shot, recharge starts at 1.1 s
            Assert.That(battle.State(id).RechargeElapsed, Is.Zero);
            battle.Step(); // second shot does not restart interval
            Assert.That(battle.State(id).Charges, Is.Zero);
            Assert.That(battle.State(id).RechargeElapsed, Is.EqualTo(0.1).Within(1e-12));
            battle.Combat.Movement.Paused = true;
            battle.Combat.AdvanceFrame(30);
            Assert.That(battle.State(id).RechargeElapsed, Is.EqualTo(0.1).Within(1e-12));
            battle.Combat.Movement.Paused = false;
            battle.Step(); // 0.2 s, empty
            Assert.That(battle.Pulses.Count, Is.EqualTo(2));
            battle.Step(); // 0.3 s, recovered charge is used immediately
            Assert.That(battle.Pulses.Count, Is.EqualTo(3));
            Assert.That(battle.State(id).Charges, Is.Zero);
            Assert.That(battle.State(id).RechargeElapsed, Is.EqualTo(0.05).Within(1e-12));
            battle.Step(10); // 0.5 s, the second interval is exact
            Assert.That(battle.State(id).Charges, Is.EqualTo(1));
            battle.Step(15);
            Assert.That(battle.State(id).Charges, Is.EqualTo(2));
            Assert.That(battle.State(id).RechargeElapsed, Is.Zero);
            Assert.That(carrier.Snapshot.P3WeaponEnergyMJ, Is.Zero);
        }

        [Test]
        public void B7_T41_T51_SurfaceDistanceTiesFiltersAndRetargeting()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(3);
            var near = battle.Ship(0, x: 150);
            var tied = battle.Ship(0, x: -150);
            var full = battle.Ship(0, z: 100);
            var enemy = battle.Ship(0, z: 120, side: ShipSide.Enemy);
            var baseTarget = battle.Base(z: -120);
            var dead = battle.Ship(0, z: -175);
            var outside = battle.Ship(0, x: 900);
            var gautam = battle.Ship(6, z: 1250);
            battle.Hurt(carrier, 500);
            battle.Hurt(near, 20);
            battle.Hurt(tied, 60);
            battle.Hurt(enemy, 500);
            battle.Hurt(baseTarget, 500);
            battle.Hurt(dead, float.MaxValue);
            battle.Hurt(outside, 700);
            battle.Hurt(gautam, 300);
            var module = battle.Install(carrier, Repair(radius: 300));
            battle.Step();
            Assert.That(battle.Repairs.Single().Target, Is.EqualTo(near.Snapshot.Id));
            Assert.That(battle.Repairs[0].Actual, Is.EqualTo(20));
            battle.Step(15);
            Assert.That(battle.Repairs.Select(repair => repair.Target), Is.EqualTo(new[]
            {
                near.Snapshot.Id, tied.Snapshot.Id, tied.Snapshot.Id, gautam.Snapshot.Id
            }));
            Assert.That(battle.Repairs.Last().Distance, Is.EqualTo(250).Within(0.001));
            Assert.That(battle.Repairs.Last().ClosestPoint.z, Is.EqualTo(250).Within(0.001));
            Assert.That(battle.State(module).RepairTarget, Is.EqualTo(gautam.Snapshot.Id));
            Assert.That(full.Snapshot.Resources.Hull, Is.EqualTo(full.Snapshot.Stats.MaxHull));
            Assert.That(carrier.Snapshot.Resources.Hull, Is.EqualTo(carrier.Snapshot.Stats.MaxHull - 500));
            Assert.That(enemy.Snapshot.Resources.Hull, Is.EqualTo(enemy.Snapshot.Stats.MaxHull - 500));
            Assert.That(outside.Snapshot.Resources.Hull, Is.EqualTo(outside.Snapshot.Stats.MaxHull - 700));
            Assert.That(baseTarget.Snapshot.Resources.Hull, Is.EqualTo(baseTarget.Snapshot.Stats.MaxHull - 500));
            Assert.That(dead.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
        }

        [Test]
        public void B7_T46_T52_T62_BaseAndShipCooperateWithoutTouchingOtherResources()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(3, x: -160);
            var baseCarrier = battle.Base(x: 160);
            var target = battle.Ship(1);
            battle.EmptyEnergy(carrier);
            battle.EmptyEnergy(baseCarrier);
            battle.Hurt(target, 145);
            var baseModule = battle.Install(baseCarrier, Repair(700));
            var shipModule = battle.Install(carrier, Repair(300));
            battle.Step();
            Assert.That(battle.Repairs.Select(repair => repair.Module), Is.EqualTo(new[] { shipModule, baseModule }));
            Assert.That(battle.Repairs.Select(repair => repair.Requested), Is.EqualTo(new[] { 30d, 70d }));
            Assert.That(battle.Repairs.Select(repair => repair.Actual), Is.EqualTo(new[] { 30d, 70d }));
            Assert.That(battle.Repairs[1].HullBefore, Is.EqualTo(battle.Repairs[0].HullAfter));
            Assert.That(target.Snapshot.Resources.Hull, Is.EqualTo(target.Snapshot.Stats.MaxHull - 45));
            Assert.That(target.Snapshot.Resources.Shield, Is.Zero);
            Assert.That(target.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(target.Snapshot.Stats.P3Resources.MaxWeaponEnergyMJ));
            Assert.That(battle.Combat.ShieldDelayRemaining(target.Snapshot.Id), Is.EqualTo(2.42).Within(1e-12));
            battle.Step();
            Assert.That(battle.Repairs.Skip(2).Select(repair => repair.Actual), Is.EqualTo(new[] { 30d, 15d }));
            battle.Step();
            Assert.That(battle.Repairs.Count, Is.EqualTo(4));
            Assert.That(target.Snapshot.Resources.Hull, Is.EqualTo(target.Snapshot.Stats.MaxHull));
            Assert.That(carrier.Snapshot.P3WeaponEnergyMJ, Is.Zero);
            Assert.That(baseCarrier.Snapshot.P3WeaponEnergyMJ, Is.Zero);
        }

        [Test]
        public void B7_T61_T64_T69_SmallRepairsAndDeathBeforeFunctionalPhase()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(3);
            var target = battle.Ship(6, z: 1250);
            battle.Hurt(target, 4);
            var module = battle.Install(carrier, Repair(0.01));
            battle.Step(200);
            Assert.That(battle.Repairs.Sum(item => item.Actual), Is.EqualTo(0.04).Within(1e-8));
            Assert.That(target.Snapshot.Resources.Hull, Is.GreaterThan(target.Snapshot.Stats.MaxHull - 4));
            var before = battle.Repairs.Count;
            battle.Step(4);
            battle.Hurt(carrier, float.MaxValue);
            battle.Step(1);
            Assert.That(battle.Repairs.Count, Is.EqualTo(before));
            Assert.That(battle.State(module).Active, Is.False);
            Assert.That(battle.State(module).RepairTarget.IsValid, Is.False);
            battle.Combat.BeginNewRun();
            Assert.That(battle.Modules.Count, Is.Zero);
        }

        [Test]
        public void B7_T64_ModulesReevaluateMovedTargetAndUseRotatedLocalPoint()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(3, orientation: Quaternion.Euler(0, 90, 0));
            var first = battle.Ship(0, x: 230);
            var second = battle.Ship(0, x: 160);
            battle.Hurt(first, 200);
            battle.Hurt(second, 200);
            battle.Install(carrier, Repair(radius: 90, point: new Vector3(0, 0, 218)));
            battle.Step();
            Assert.That(battle.Repairs.Single().Target, Is.EqualTo(first.Snapshot.Id));
            Assert.That(battle.Repairs[0].Origin.x, Is.EqualTo(218).Within(0.001));
            first.Body.position = new Vector3(450, 0, 0);
            battle.Step();
            Assert.That(battle.Repairs.Last().Target, Is.EqualTo(second.Snapshot.Id));
        }

        [Test]
        public void B7_T49_T69_ColliderOffsetAndOrdinaryKillPrecedeRepair()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(3);
            var nearer = battle.Ship(0, z: 120);
            var rotated = battle.Ship(0, z: 180, orientation: Quaternion.Euler(0, 90, 0));
            ((BoxCollider)rotated.HullCollider).center = new Vector3(35, 0, 0);
            battle.Hurt(nearer, 100);
            battle.Hurt(rotated, 80);
            battle.Install(carrier, Repair(radius: 150));
            battle.Step(4);
            battle.LaunchOrdinary(new double3(0, 0, 105), speed: 900, damage: 2000);
            battle.Step(1);
            Assert.That(nearer.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(battle.Repairs.Single().Target, Is.EqualTo(rotated.Snapshot.Id));
            Assert.That(battle.Repairs[0].Distance, Is.EqualTo(142).Within(0.001));
        }

        [Test]
        public void B7_T23_T30_T69_DetonationAlreadyResolvedOnTheDefenseTick()
        {
            using var battle = new Battle();
            var carrier = battle.Ship(1, x: -120, z: 120);
            var target = battle.Ship(0, z: 120);
            var module = battle.Install(carrier, Defense(damage: 100));
            battle.Step(4);
            var missile = battle.Launch(y: 0, z: 105, target: target.Snapshot.Id, speed: 900);
            battle.Step(1);
            Assert.That(battle.Explosions, Is.EqualTo(1));
            Assert.That(battle.Ends.Single(end => end.Shot.Id == missile).Reason, Is.EqualTo(EndReason.Hit));
            Assert.That(battle.Pulses, Is.Empty);
            Assert.That(battle.State(module).Charges, Is.EqualTo(2));
        }

        [Test]
        public void B7_T65_T68_T71_FrameCadenceDoesNotChangeModuleState()
        {
            static (int[] ticks, int charges, double elapsed, float hull, double healed) Simulate(int fps)
            {
                using var battle = new Battle();
                var carrier = battle.Ship(3);
                var target = battle.Ship(0, x: 150);
                battle.Hurt(target, 600);
                battle.Install(carrier, Repair());
                var module = battle.Install(carrier, Defense(damage: 100, interval: 0.17));
                for (int i = 0; i < 10; i++)
                    battle.Launch(z: 250 + i * 10);
                for (int frame = 0; frame < fps; frame++)
                    battle.Combat.AdvanceFrame(1d / fps);
                var snapshot = battle.State(module);
                Assert.That(snapshot.Carrier, Is.EqualTo(carrier.Snapshot.Id));
                Assert.That(snapshot.Model.Stats.RechargeSeconds, Is.EqualTo(0.17));
                return (battle.Pulses.Select(pulse => pulse.Step).ToArray(), snapshot.Charges, snapshot.RechargeElapsed,
                    target.Snapshot.Resources.Hull, battle.Repairs.Sum(item => item.Actual));
            }
            var low = Simulate(20);
            var high = Simulate(120);
            Assert.That(low.ticks, Is.EqualTo(high.ticks));
            Assert.That(low.ticks, Is.Not.Empty);
            Assert.That(low.ticks, Is.All.Matches<int>(step => step % 5 == 0));
            Assert.That((low.charges, low.elapsed, low.hull, low.healed),
                Is.EqualTo((high.charges, high.elapsed, high.hull, high.healed)));
        }

        [Test]
        public void B7_T70_MixedPerformanceSeed41()
        {
            const int carriers = 6, targets = 12, shots = 120, missiles = 75, torps = 45;
            using var battle = new Battle();
            battle.Modules.Measure = true;
            var random = new System.Random(41);
            for (int i = 0; i < carriers; i++)
            {
                var ship = battle.Ship(3, x: i * 180 - 450);
                battle.Install(ship, Defense(radius: 650, damage: 100, charges: 8, interval: 0.3));
                battle.Install(ship, Repair());
            }
            for (int i = 0; i < targets; i++)
            {
                var ship = battle.Ship(0, x: i * 95 - 525, z: -250);
                battle.Hurt(ship, 900);
            }
            for (int i = 0; i < shots; i++)
                battle.LaunchOrdinary(new double3(random.Next(-450, 451), 200, random.Next(100, 451)));
            for (int i = 0; i < missiles + torps; i++)
                battle.Launch(random.Next(-450, 451), 200, random.Next(100, 451),
                    family: i < missiles ? GuidedFamily.Missile : GuidedFamily.Torpedo, hp: i < missiles ? 100 : 350);
            long dp = 0, dc = 0, rp = 0, rc = 0, ds = 0, da = 0, rs = 0, ra = 0, total = 0;
            for (int step = 1; step <= 120; step++)
            {
                battle.Step(1);
                total += battle.Weapons.BattleMetrics.BattleTime;
                if (step % 5 != 0)
                    continue;
                var metrics = battle.Modules.Metrics;
                dp += metrics.DefenseQueries; dc += metrics.DefenseCandidates;
                rp += metrics.RepairQueries; rc += metrics.RepairCandidates;
                ds += metrics.DefenseSearchTime; da += metrics.DefenseApplyTime;
                rs += metrics.RepairSearchTime; ra += metrics.RepairApplyTime;
            }
            static double Ms(long time) => time * 1000d / Clock.Frequency;
            int down = battle.Pulses.Count(pulse => pulse.Destroyed);
            double hp = battle.Repairs.Sum(repair => repair.Actual);
            Assert.That(down, Is.GreaterThan(0));
            Assert.That(hp, Is.GreaterThan(0));
            Assert.That(battle.Explosions, Is.Zero);
            Debug.Log($"B7 PERF seed=41 ships={carriers + targets} pd={carriers} " +
                $"repair={carriers} ordinary={shots} missiles={missiles} torpedoes={torps} pdQueries={dp} " +
                $"pdCandidates={dc} pulses={battle.Pulses.Count} intercepted={down} repairQueries={rp} " +
                $"repairCandidates={rc} repairs={battle.Repairs.Count} healedHP={hp:F3} " +
                $"pdSearchMs={Ms(ds):F3} pdApplyMs={Ms(da):F3} repairSearchMs={Ms(rs):F3} " +
                $"repairApplyMs={Ms(ra):F3} battleMs={Ms(total):F3}");
        }
    }
}
