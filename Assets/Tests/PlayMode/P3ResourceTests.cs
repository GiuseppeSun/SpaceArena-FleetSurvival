using System;
using System.Collections.Generic;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3ResourceTests
    {
        private static FleetHull Ship(string id = "wasp") =>
            SurvivalCatalog.Stock.FleetHulls.Get(new DefinitionId("hull.p3." + id));

        private static ShipKinematics Pose(Vector3 position = default) =>
            new(position, Quaternion.identity, Vector3.zero, Vector3.zero);

        private static void Tick(CombatRun run, int steps)
        {
            for (int i = 0; i < steps; i++)
                run.AdvanceStep();
        }

        private static void Hit(CombatRun run, ShipMotor ship, float shieldF, float hullHP)
        {
            Assert.That(run.QueueP3DiagnosticHit(ship.Snapshot.Id, shieldF, hullHP), Is.True);
            run.AdvanceStep();
        }

        [TestCase("wasp", 1500, 3000, 150, 2, 3000, 150, 22)]
        [TestCase("ural", 5500, 15000, 600, 2.5, 10000, 400, 27.5)]
        [TestCase("mercury", 20000, 75000, 2250, 3, 27000, 900, 36 + 1d / 3)]
        [TestCase("broiler", 50000, 200000, 5000, 4, 70000, 2000, 44)]
        [TestCase("kurdyches", 120000, 800000, 16000, 5, 200000, 5000, 55)]
        [TestCase("viser", 200000, 2000000, 30000, 6, 540000, 12000, 72 + 2d / 3)]
        [TestCase("gautam", 500000, 6000000, 60000, 8, 1500000, 30000, 108)]
        public void B3_T01_T17_T18_T21_T22_ProfileAndFullRefill(string name, float hp, float shield, float recovery,
            double delay, float energy, float generator, double expectedShieldSeconds)
        {
            using var run = new CombatRun();
            var hull = Ship(name);
            var ship = hull.Spawn(run, Pose());
            var start = ship.Snapshot;
            var stats = start.Stats.P3Resources;
            Assert.That(stats, Is.SameAs(hull.Configuration.Hull.P3Resources));
            Assert.That(new[] {stats.MaxHullHP, stats.MaxShieldF, stats.ShieldRecoveryFPerSecond,
                stats.ShieldRecoveryDelaySeconds, stats.MaxWeaponEnergyMJ, stats.GeneratorPowerMW},
                Is.EqualTo(new[] {hp, shield, recovery, (float)delay, energy, generator}));
            Assert.That(start.Resources.Hull, Is.EqualTo(hp));
            Assert.That(start.Resources.Shield, Is.EqualTo(shield));
            Assert.That(start.P3WeaponEnergyMJ, Is.EqualTo(energy));
            Hit(run, ship, shield, 0f);
            Assert.That(run.TrySpendP3Energy(start.Id, energy), Is.True);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.Zero);
            int afterHit = run.Movement.StepNumber;
            double shieldSeconds = 0d, energySeconds = 0d;
            int maximumSteps = (int)Math.Ceiling(expectedShieldSeconds / MovementSimulation.StepSeconds) + 2;
            for (int tick = 1; tick <= maximumSteps; tick++)
            {
                run.AdvanceStep();
                var sample = ship.Snapshot;
                double elapsed = (run.Movement.StepNumber - afterHit) * MovementSimulation.StepSeconds;
                Assert.That(sample.Resources.Shield,
                    Is.EqualTo(Math.Min(shield, Math.Max(0d, elapsed - delay) * recovery)).Within(shield * 1e-7));
                Assert.That(sample.P3WeaponEnergyMJ, Is.EqualTo(Math.Min(energy, elapsed * generator)).Within(1e-8));
                Assert.That(sample.Resources.Shield, Is.LessThanOrEqualTo(shield));
                Assert.That(sample.P3WeaponEnergyMJ, Is.LessThanOrEqualTo(energy));
                if (shieldSeconds == 0d && sample.Resources.Shield == shield)
                    shieldSeconds = elapsed;
                if (energySeconds == 0d && sample.P3WeaponEnergyMJ == energy)
                    energySeconds = elapsed;
            }
            Assert.That(shieldSeconds, Is.EqualTo(expectedShieldSeconds).Within(MovementSimulation.StepSeconds + 1e-9));
            Assert.That(energySeconds, Is.EqualTo((double)energy / generator).Within(MovementSimulation.StepSeconds + 1e-9));
            TestContext.WriteLine(FormattableString.Invariant(
                $"{name}: shield {shieldSeconds:F2} s, energy {energySeconds:F2} s, first tick {generator * 0.02:G} MJ."));
        }

        [Test]
        public void B3_T02_IndependentInstances()
        {
            using var run = new CombatRun();
            var hull = Ship();
            var first = hull.Spawn(run, Pose());
            var second = hull.Spawn(run, Pose(Vector3.right * 1000));
            var baseline = hull.Configuration.Hull.P3Resources;
            Hit(run, first, 3500f, 600f);
            Assert.That(run.TrySpendP3Energy(first.Snapshot.Id, 1d), Is.True);
            Assert.That(run.TrySetP3Resources(first.Snapshot.Id, baseline.WithMaximums(1600, 4000, 4000)), Is.True);
            Assert.That(first.Snapshot.Resources.Hull, Is.LessThan(baseline.MaxHullHP));
            Assert.That(second.Snapshot.Resources.Hull, Is.EqualTo(baseline.MaxHullHP));
            Assert.That(second.Snapshot.Resources.Shield, Is.EqualTo(baseline.MaxShieldF));
            Assert.That(second.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(baseline.MaxWeaponEnergyMJ));
            Assert.That(second.Snapshot.Stats.P3Resources, Is.SameAs(baseline));
            Assert.That(hull.Configuration.Hull.P3Resources, Is.SameAs(baseline));
            Assert.That(run.ShieldDelayRemaining(second.Snapshot.Id), Is.Zero);
        }

        [TestCase("\"maxHullHP\": 0", "maxHullHP")]
        [TestCase("\"maxShieldF\": -1", "maxShieldF")]
        [TestCase("\"shieldRecoveryFPerSecond\": NaN", "shieldRecoveryFPerSecond")]
        [TestCase("\"shieldRecoveryDelaySeconds\": 1e999", "shieldRecoveryDelaySeconds")]
        [TestCase("\"maxWeaponEnergyMJ\": 1e38", "maxWeaponEnergyMJ")]
        [TestCase("\"generatorPowerMW\": \"150 W\"", "generatorPowerMW")]
        [TestCase("\"maxHullHP\": 1500, \"shieldDamageJ\": 0", "shieldDamageJ")]
        [TestCase(null, "maxShieldF")]
        public void B3_T03_InvalidCatalogFields(string replacement, string field)
        {
            string source = Resources.Load<TextAsset>(FleetHullCatalog.ResourceName).text;
            string original = field switch
            {
                "maxHullHP" or "shieldDamageJ" => "\"maxHullHP\": 1500",
                "maxShieldF" => "\"maxShieldF\": 3000",
                "shieldRecoveryFPerSecond" => "\"shieldRecoveryFPerSecond\": 150",
                "shieldRecoveryDelaySeconds" => "\"shieldRecoveryDelaySeconds\": 2",
                "maxWeaponEnergyMJ" => "\"maxWeaponEnergyMJ\": 3000",
                _ => "\"generatorPowerMW\": 150"
            };
            int offset = source.IndexOf(original, StringComparison.Ordinal);
            Assert.That(offset, Is.GreaterThanOrEqualTo(0));
            string invalid = replacement == null
                ? source.Remove(offset, original.Length + 2)
                : source.Remove(offset, original.Length).Insert(offset, replacement);
            var failure = Assert.Throws<InvalidOperationException>(() =>
                new FleetHullCatalog(new CatalogDocument(FleetHullCatalog.ResourceName, invalid)));
            Assert.That(failure.Message, Does.Contain("FleetHulls [hull.p3.wasp]").And.Contain("resources." + field));
        }

        [TestCase(500, 300, 600, 200, 1500, TestName = "B3_T04_FullAbsorption")]
        [TestCase(500, 1000, 600, 0, 1200, TestName = "B3_T05_PartialAbsorption")]
        [TestCase(500, 500, 600, 0, 1500, TestName = "B3_T06_ExactDepletion")]
        [TestCase(0, 1000, 600, 0, 900, TestName = "B3_T07_NoShield")]
        [TestCase(500, 0, 600, 500, 1500, TestName = "B3_T08_ZeroShieldDamage_Charged")]
        [TestCase(0, 0, 600, 0, 900, TestName = "B3_T08_ZeroShieldDamage_Empty")]
        [TestCase(500, 1000, 0, 0, 1500, TestName = "B3_T09_ZeroHullDamage")]
        [TestCase(500, float.MaxValue, float.MaxValue, 0, 0, TestName = "B3_T10_Overkill")]
        public void StandardDamage(float initialShield, float shieldDamage, float hullDamage,
            float expectedShield, float expectedHull)
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            Hit(run, ship, ship.Snapshot.Resources.Shield - initialShield, 0f);
            var facts = new List<CombatDamage>();
            run.Damaged += facts.Add;
            Hit(run, ship, shieldDamage, hullDamage);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(expectedShield));
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(expectedHull));
            if (expectedShield == initialShield && expectedHull == 1500)
                Assert.That(facts, Is.Empty);
            else
            {
                Assert.That(facts, Has.Count.EqualTo(1));
                Assert.That(facts[0].ShieldLost, Is.EqualTo(initialShield - expectedShield));
                Assert.That(facts[0].HullLost, Is.EqualTo(1500 - expectedHull));
            }
        }

        [TestCase(-1f, 60f)]
        [TestCase(150f, -1f)]
        [TestCase(float.NaN, 60f)]
        [TestCase(150f, float.NaN)]
        [TestCase(float.PositiveInfinity, 60f)]
        [TestCase(150f, float.NegativeInfinity)]
        public void B3_T11_RejectsInvalidHitAtomically(float ds, float dh)
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var start = ship.Snapshot;
            Assert.That(run.QueueP3DiagnosticHit(start.Id, ds, dh), Is.False);
            Tick(run, 1);
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(start.Resources));
            Assert.That(run.ShieldDelayRemaining(start.Id), Is.Zero);
        }

        [Test]
        public void B3_T12_T20_DestroyedOnceAndNeverRefilled()
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var id = ship.Snapshot.Id;
            int destroyed = 0;
            run.Destroyed += _ => destroyed++;
            Assert.That(run.TrySpendP3Energy(id, 500), Is.True);
            Assert.That(run.QueueP3DiagnosticHit(id, 3000, 0), Is.True);
            Assert.That(run.QueueP3DiagnosticHit(id, 0, 1500), Is.True);
            Assert.That(run.QueueP3DiagnosticHit(id, 0, 1500), Is.True);
            Tick(run, 1);
            var final = ship.Snapshot;
            Assert.That(final.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(destroyed, Is.EqualTo(1));
            Assert.That(run.Movement.ShipCount, Is.Zero);
            Assert.That(run.QueueP3DiagnosticHit(id, 0, 1), Is.False);
            Assert.That(run.TrySpendP3Energy(id, 1), Is.False);
            Assert.That(run.TrySetP3Resources(id, final.Stats.P3Resources.WithMaximums(2000, 3000, 4000)), Is.False);
            Tick(run, 3000);
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(final.Resources));
            Assert.That(destroyed, Is.EqualTo(1));
        }

        [Test]
        public void B3_T13_T14_T15_T16_T19_DelayAndTickOrdering()
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var id = ship.Snapshot.Id;
            Hit(run, ship, 3100, 310);
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(1490));
            Tick(run, 99);
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(0.02).Within(1e-10));
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Hit(run, ship, 0, 0);
            Assert.That(run.ShieldDelayRemaining(id), Is.Zero);
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Tick(run, 1);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(3));
            Hit(run, ship, 0, 100); // Active shield blocks this; recovery continues.
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(6));
            Assert.That(run.ShieldDelayRemaining(id), Is.Zero);
            Hit(run, ship, 3, 0); // Resolve damage against 6 F before the tick's recovery.
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(3));
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(2));
            Tick(run, 10);
            Hit(run, ship, 3, 0);
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(2));
            Hit(run, ship, 0, 1); // Hull-only damage also restarts the delay.
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(1489));
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(2));
            Tick(run, 2000);
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(1489));
        }

        [Test]
        public void B3_T23_T24_T25_EnergySpendAndIndependentGeneration()
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var id = ship.Snapshot.Id;
            var idle = Ship().Spawn(run, Pose(Vector3.right * 1000));
            Assert.That(run.TrySpendP3Energy(id, 12.5), Is.True);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(2987.5));
            foreach (double invalid in new[] {0d, -1d, double.NaN, double.PositiveInfinity, double.Epsilon, 2987.50001})
                Assert.That(run.TrySpendP3Energy(id, invalid), Is.False);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(2987.5));
            Assert.That(run.TrySpendP3Energy(id, 2987.5), Is.True);
            Assert.That(run.TrySpendP3Energy(idle.Snapshot.Id, idle.Snapshot.P3WeaponEnergyMJ), Is.True);
            ship.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            Hit(run, ship, 3000, 0);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(3));
            Tick(run, 110);
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity.z, Is.Positive);
            Assert.That(ship.Snapshot.Resources.Shield, Is.GreaterThan(0));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(333));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(idle.Snapshot.P3WeaponEnergyMJ));
        }

        [Test]
        public void B3_T26_T27_RefitPreservesAbsoluteResourcesAndDelay()
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var id = ship.Snapshot.Id;
            var profile = ship.Snapshot.Stats.P3Resources;
            Hit(run, ship, 3000, 0);
            Hit(run, ship, 0, 900);
            Tick(run, 10);
            Assert.That(run.TrySpendP3Energy(id, 2000), Is.True);
            double delay = run.ShieldDelayRemaining(id);
            Assert.That(run.TrySetP3Resources(id, profile.WithMaximums(2000, 6000, 4000)), Is.True);
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(delay));
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(600));
            Assert.That(ship.Snapshot.Resources.Shield, Is.Zero);
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(1000));
            Tick(run, 100);
            var recovering = ship.Snapshot;
            Assert.That(recovering.Resources.Shield, Is.EqualTo(30).Within(1e-5));
            Assert.That(run.TrySetP3Resources(id, profile.WithMaximums(400, 20, 500)), Is.True);
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(400));
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(20));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(500));
            Assert.That(ship.Snapshot.Stats.P3Resources.ShieldRecoveryFPerSecond, Is.EqualTo(150));
            Assert.That(run.TrySetP3Resources(id, profile), Is.True);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(20));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(500));
            Tick(run, 1);
            Assert.That(ship.Snapshot.Resources.Shield, Is.EqualTo(23));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(503));
        }

        [Test]
        public void B3_T28_T29_HullDamageAndTacticalPause()
        {
            using var run = new CombatRun();
            var ship = Ship().Spawn(run, Pose());
            var full = Ship().Spawn(run, Pose(Vector3.right * 1000));
            var id = ship.Snapshot.Id;
            Hit(run, ship, 3000, 0);
            Hit(run, ship, 0, 1499);
            Assert.That(ship.Snapshot.Resources.Hull, Is.EqualTo(1));
            full.Command = ship.Command = new MovementCommand(Vector3.forward, Vector3.up);
            Assert.That(run.TrySpendP3Energy(id, 1000), Is.True);
            Assert.That(run.TrySpendP3Energy(full.Snapshot.Id, 1000), Is.True);
            Tick(run, 25);
            var paused = ship.Snapshot;
            double delay = run.ShieldDelayRemaining(id);
            int step = run.Movement.StepNumber;
            run.Movement.Paused = true;
            run.AdvanceFrame(500);
            run.AdvanceStep();
            Assert.That(run.Movement.StepNumber, Is.EqualTo(step));
            Assert.That(run.ShieldDelayRemaining(id), Is.EqualTo(delay));
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(paused.Resources));
            run.Movement.Paused = false;
            run.AdvanceFrame(0.02);
            Assert.That(run.Movement.StepNumber, Is.EqualTo(step + 1));
            Assert.That(run.ShieldDelayRemaining(id), Is.LessThan(delay));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(paused.P3WeaponEnergyMJ + 3));
            Assert.That(ship.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(full.Snapshot.P3WeaponEnergyMJ));
            Assert.That(ship.Snapshot.Kinematics.LinearVelocity, Is.EqualTo(full.Snapshot.Kinematics.LinearVelocity));
            Assert.That(ship.Snapshot.Kinematics.AngularVelocity, Is.EqualTo(full.Snapshot.Kinematics.AngularVelocity));
        }

        [Test]
        public void B3_T30_T31_P3ContactAndLegacyUnitBoundary()
        {
            using var run = new CombatRun();
            var a = Ship().Spawn(run, Pose(Vector3.back * 24));
            var b = Ship().Spawn(run, Pose(Vector3.forward * 24), ShipSide.Enemy);
            var legacy = run.AddShip(DiagnosticShipProfile.Create(), Pose(Vector3.up * 1000), ShipSide.Player);
            Assert.That(run.QueueDiagnosticHit(a.Snapshot.Id, 6, 0), Is.False);
            Assert.That(run.QueueEnergySpend(a.Snapshot.Id, 6), Is.False);
            Assert.That(run.QueueP3DiagnosticHit(legacy.Snapshot.Id, 6, 0), Is.False);
            Assert.That(run.TrySpendP3Energy(legacy.Snapshot.Id, 6), Is.False);
            Assert.That(run.QueueDiagnosticHit(legacy.Snapshot.Id, 6, 0), Is.True);
            Assert.That(run.QueueEnergySpend(legacy.Snapshot.Id, 6), Is.True);
            int contacts = 0;
            run.Movement.ContactStarted += _ => contacts++;
            a.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            Tick(run, 150);
            Assert.That(contacts, Is.Positive);
            foreach (var ship in new[] { a, b })
            {
                var state = ship.Snapshot;
                Assert.That(state.Resources.Hull, Is.EqualTo(state.Stats.P3Resources.MaxHullHP));
                Assert.That(state.Resources.Shield, Is.EqualTo(state.Stats.P3Resources.MaxShieldF));
            }
            Assert.That(legacy.Snapshot.Resources.Shield, Is.LessThan(legacy.Snapshot.Stats.MaxShield));
        }

        [Test]
        public void B3_P3ProfileAlsoSupportsStationaryActors()
        {
            using var run = new CombatRun();
            var prototype = Ship();
            var definitions = new DefinitionCatalog();
            var id = new DefinitionId("base.test.p3");
            var profile = new P3ResourceProfile(20, 0, 0, 0, 0, 0);
            definitions.Register(new HullDefinition(id, "Stationary test actor", profile, prototype.Configuration.Hull.Motion));
            var station = run.AddShip(new ShipConfiguration(definitions, id), Pose(), ShipSide.Player,
                stationaryBox: Vector3.one);
            Assert.That(station.Stationary, Is.True);
            Hit(run, station, 0, 10);
            Assert.That(station.Snapshot.Resources.Hull, Is.EqualTo(10));
            Assert.That(station.Snapshot.HullId, Is.EqualTo(id));
        }
    }
}
