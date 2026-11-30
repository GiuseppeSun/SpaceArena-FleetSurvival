using System;
using System.Linq;
using System.Numerics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;

namespace FleetSurvival.Tests
{
    public sealed class SurvivalEconomyTests
    {
        // Single-precision shell damage is rounded before the unchanged double-precision BR calculation.
        internal const double StarterFighterRating = 99.999997602203607d;

        [Test]
        public void RatingUsesFinalStatsAndAllInstalledWeapons()
        {
            using var run = new MixedRun(MixedLane.Survival);
            var calculator = BattleRatingCalculator.Stock;
            var lead = run.Lead;
            var stats = lead.Motor.Snapshot.Stats;
            var light = lead.Rating;
            var heavy = run.DiagnosticHeavyRating;
            Assert.That(light.Actual, Is.EqualTo(StarterFighterRating));
            Assert.That(light.Firepower, Is.EqualTo(0.9999999520440721d).Within(1e-12));
            Assert.That(new[] { light.Durability, light.Mobility }, Is.All.EqualTo(1d));
            Assert.That(light.Energy, Is.EqualTo(0.2226159647d).Within(1e-9));
            Assert.That(heavy.Actual, Is.EqualTo(7804.02175d).Within(0.0001d));
            Assert.That(heavy.Energy, Is.EqualTo(0.760239966d).Within(1e-8));
            Assert.That(calculator.NominalLight, Is.EqualTo(100d));
            Assert.That(calculator.NominalHeavy, Is.EqualTo(7804.02d));
            TestContext.WriteLine($"Light BR {light.Actual:R}, F {light.Firepower:R}, D {light.Durability:R}, " +
                $"M {light.Mobility:R}, energy {light.Energy:R}");
            TestContext.WriteLine($"Heavy BR {heavy.Actual:R}, F {heavy.Firepower:R}, D {heavy.Durability:R}, " +
                $"M {heavy.Mobility:R}, energy {heavy.Energy:R}");

            DamageHull(run, lead, 1000f);
            Assert.That(lead.Motor.Snapshot.Resources.Hull, Is.LessThan(stats.MaxHull));
            Assert.That(lead.Rating.Actual, Is.EqualTo(light.Actual));
            Assert.That(calculator.Calculate(lead.Motor.Snapshot.Stats, FleetMounts.AutocannonLight).Actual,
                Is.EqualTo(light.Actual));

            var configuration = lead.Motor.Snapshot.Configuration;
            var catalog = new DefinitionCatalog();
            catalog.Register(configuration.Hull);
            var equipment = configuration.Equipment;
            var shieldUpgrade = new EquipmentDefinition(new DefinitionId("equipment.test.rating"), "Rating shield",
                2f * stats.MaxShield, stats.MaxWeaponEnergyJoules, equipment.ShieldRecoveryPerSecond,
                equipment.ShieldRecoveryDelaySeconds, equipment.WeaponEnergyRecoveryPerSecond);
            catalog.Register(shieldUpgrade);
            var upgraded = ShipStats.Calculate(new ShipConfiguration(catalog, configuration.Hull.Id, shieldUpgrade.Id));
            var higher = calculator.Calculate(upgraded, FleetMounts.AutocannonLight);
            Assert.That(higher.Firepower, Is.EqualTo(light.Firepower));
            Assert.That(higher.Actual, Is.EqualTo(StarterFighterRating + 14d).Within(1e-10));

            var noEnergy = ShipStats.Calculate(new ShipConfiguration(catalog, configuration.Hull.Id));
            var powered = FleetMounts.AutocannonLight[0];
            var gun = powered.Gun;
            var free = new WeaponMountSpec(powered.Traverse, powered.Pivot, 0, powered.BarrelLength,
                new FixedGun(gun.Tier, gun.Speed, gun.FlightLifetime, gun.IntervalMilliseconds, 0f,
                    gun.ShieldDamageMegajoules, gun.HullDamage, gun.Style));
            var freeOnly = calculator.Calculate(noEnergy, new[] { free });
            var mixed = calculator.Calculate(noEnergy, new[] { free, powered });
            Assert.That(freeOnly.Energy, Is.EqualTo(1d));
            Assert.That(freeOnly.Firepower, Is.GreaterThan(0d));
            Assert.That(mixed.Energy, Is.Zero);
            Assert.That(mixed.Firepower, Is.EqualTo(freeOnly.Firepower));
            Assert.That(mixed.Durability, Is.EqualTo(0.5d));
            Assert.That(calculator.Calculate(noEnergy, Array.Empty<WeaponMountSpec>()).Firepower, Is.Zero);
            Assert.That(run.DreadnoughtUnit.Rating.Mobility, Is.Zero);
        }

        [Test]
        public void RewardsAreUniqueAndTerminalOutcomeHasPriority()
        {
            var run = new SurvivalRun(41);
            var economy = run.Economy;
            var first = new InstanceId(20);
            var second = new InstanceId(21);
            var third = new InstanceId(22);
            run.StartDiagnosticBattle(new[] { (first, 102.5d), (second, 200d) });
            run.EnemyDestroyed(third);
            AssertScrap(economy.Balance, 1000);
            run.EnemyDestroyed(first);
            run.EnemyDestroyed(first);
            Assert.That(run.EnemiesRemaining, Is.EqualTo(1));
            AssertScrap(economy.LastKillReward, 103);
            AssertScrap(economy.Balance, 1103);
            run.CompleteStep(true);
            Assert.That(economy.LastCompletionReward, Is.Null);

            // Both rewards use the actual BR recorded on arrival.
            run.EnemyDestroyed(second);
            AssertScrap(economy.LastKillReward, 200);
            AssertScrap(economy.Balance, 1303);
            run.CompleteStep(true);
            run.CompleteStep(true);
            Assert.That(run.Phase, Is.EqualTo(RunPhase.Preparation));
            AssertScrap(economy.LastCompletionReward, 61);
            AssertScrap(economy.Balance, 1364);

            run.StartDiagnosticBattle(new[] { (third, 50d) });
            run.EnemyDestroyed(third);
            run.CompleteStep(false);
            run.CompleteStep(true);
            Assert.That(run.End, Is.EqualTo(RunEnd.Defeat));
            AssertScrap(economy.Balance, 1414);
            AssertScrap(economy.LastCompletionReward, 61);
            AssertScrap(run.Summary.Value.EarnedScrap, 0);

            var voluntary = new SurvivalRun(41);
            voluntary.StartDiagnosticBattle(new[] { (first, 100d), (second, 100d) });
            voluntary.EnemyDestroyed(first);
            Assert.That(voluntary.EndVoluntarily(Dreadnought.MaxHull), Is.True);
            voluntary.EnemyDestroyed(second);
            voluntary.CompleteStep(true);
            AssertScrap(voluntary.Economy.Balance, 1100);
            Assert.That(voluntary.Economy.LastCompletionReward, Is.Null);
        }

        [Test]
        public void RepairChargesTheActualRestoredHullOnceInPreparation()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var station = run.DreadnoughtUnit;
            var economy = run.Survival.Economy;
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 2000d), Is.False);
            DamageHull(run, station, 2_400_000f);
            float hull = station.Motor.Snapshot.Resources.Hull;
            Assert.That(hull, Is.EqualTo(17_600_000f));
            var poor = economy.QuoteRepair(station.Motor.Snapshot, 2_400_000d);
            Assert.That(poor.Availability, Is.EqualTo(RepairAvailability.InsufficientScrap));
            AssertScrap(poor.Cost, 1200);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 2_400_000d), Is.False);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), double.NaN), Is.False);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 1d), Is.False); // One HP cannot be represented here.
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(hull));
            AssertScrap(economy.Balance, 1000);

            var command = Guid.NewGuid();
            Assert.That(run.TryRepairBase(command, 1_800_002d), Is.True);
            Assert.That(run.TryRepairBase(command, 2000d), Is.False);
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(19_400_002f));
            Assert.That(station.Motor.Snapshot.Resources.Shield, Is.Zero);
            AssertScrap(economy.Balance, 99);

            Assert.That(run.StartBattle(), Is.True);
            Assert.That(economy.QuoteRepair(station.Motor.Snapshot, 2000d).Availability,
                Is.EqualTo(RepairAvailability.ActiveBattle));
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 2000d), Is.False);
            Assert.That(run.EndRun(), Is.True);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 2000d), Is.False);
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(19_400_002f));
            AssertScrap(economy.Balance, 99);
        }

        [Test]
        public void FirstWavePaysAndFundsRepairBeforeFreshRun()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var economy = run.Survival.Economy;
            AssertScrap(economy.Balance, 1000);
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var enemies = run.Participants.Skip(SurvivalRun.FirstEnemy).ToArray();
            Assert.That(enemies, Has.Length.EqualTo(10));

            foreach (var enemy in enemies)
                FleetMountTests.Place(enemy, enemy.Motor.Snapshot.Kinematics.Position.normalized * 49_000f);
            DamageHull(run, enemies[0], 2f);
            AssertScrap(economy.Balance, 1000);
            var station = run.DreadnoughtUnit;
            QueueDefeat(run, run.Lead, station.Id);
            QueueDefeat(run, enemies[0], station.Id);
            run.Combat.AdvanceStep();
            Assert.That(run.EnemiesRemaining, Is.EqualTo(9));
            AssertScrap(economy.LastKillReward, 100);
            AssertScrap(economy.Balance, 1100);

            foreach (var enemy in enemies.Skip(1))
            {
                QueueDefeat(run, enemy);
                QueueDefeat(run, enemy);
            }
            run.Combat.AdvanceStep();
            Assert.That(run.EnemiesRemaining, Is.Zero);
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            AssertScrap(economy.LastKillReward, 100);
            AssertScrap(economy.LastCompletionReward, 200);
            AssertScrap(economy.Balance, 2200);
            AssertScrap(economy.KillIncome, 1000);
            AssertScrap(economy.CompletionIncome, 200);
            AssertScrap(economy.TotalIncome, 2200);
            AssertScrap(economy.DiagnosticAdjustment, 0);

            DamageHull(run, station, 200_002f);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 2d), Is.True);
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(19_800_000f));
            AssertScrap(economy.Balance, 2199);
            var quote = economy.QuoteRepair(station.Motor.Snapshot, 1_000_000d);
            Assert.That(quote.RestoredHull, Is.EqualTo(200_000d));
            AssertScrap(quote.Cost, 100);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 1_000_000d), Is.True);
            AssertScrap(economy.Balance, 2099);
            AssertScrap(economy.TotalExpenses, 101);
            Assert.That(economy.Balance, Is.EqualTo(economy.TotalIncome - economy.TotalExpenses));
            Assert.That(station.Motor.Snapshot.Resources.Hull, Is.EqualTo(station.Motor.Snapshot.Stats.MaxHull));
            Assert.That(station.Motor.Snapshot.Resources.Shield, Is.Zero);

            Assert.That(run.EndRun(), Is.True);
            using var fresh = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            AssertScrap(fresh.Survival.Economy.Balance, 1000);
            Assert.That(fresh.Survival.Economy.LastKillReward, Is.Null);
            Assert.That(fresh.Survival.Economy.LastCompletionReward, Is.Null);
        }

        [Test]
        public void SummaryUsesCommittedPurchasesAndSeparatesDiagnosticFunding()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var survival = run.Survival;
            var economy = survival.Economy;
            var fighter = MixedShipProfile.LaserFighter.Configuration.Hull.Id;
            var frigate = MixedShipProfile.LaserFrigate.Configuration.Hull.Id;
            var weapon = run.Equipment.Catalog.First(item => item.Category == EquipmentCategory.Weapon);
            var module = run.Equipment.Catalog.First(item => item.Category == EquipmentCategory.Module);

            var slot = Guid.NewGuid();
            Assert.That(run.FleetRights.RequestPurchase(slot, fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Applied));
            Assert.That(run.FleetRights.RequestPurchase(slot, fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Rejected));
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), module.Id, 1), Is.EqualTo(CraftResult.Rejected));

            var diagnosticEnemy = run.Combat.Movement.RunIds.Issue();
            survival.StartDiagnosticBattle(new[] { (diagnosticEnemy, 50_000d) });
            survival.EnemyDestroyed(diagnosticEnemy);
            survival.CompleteStep(true);
            AssertScrap(economy.DiagnosticAdjustment, 60_000);
            AssertScrap(economy.TotalIncome, 1000);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.False);

            var unlock = Guid.NewGuid();
            Assert.That(run.FleetRights.RequestPurchase(unlock, frigate, HullPurchaseKind.Unlock),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            AssertScrap(economy.Expense(RunExpense.FleetRights), 500);
            Assert.That(run.FleetRights.ConfirmPurchase(unlock), Is.True);
            Assert.That(run.FleetRights.ConfirmPurchase(unlock), Is.False);

            var batch = Guid.NewGuid();
            int quantity = 15_000 / weapon.Price;
            Assert.That(run.Equipment.RequestCraft(batch, weapon.Id, quantity),
                Is.EqualTo(CraftResult.AwaitingConfirmation));
            run.Equipment.CancelCraft(batch);
            Assert.That(run.Equipment.ConfirmCraft(batch), Is.False);
            AssertScrap(economy.Expense(RunExpense.Weapons), 0);
            batch = Guid.NewGuid();
            Assert.That(run.Equipment.RequestCraft(batch, weapon.Id, quantity),
                Is.EqualTo(CraftResult.AwaitingConfirmation));
            Assert.That(run.Equipment.ConfirmCraft(batch), Is.True);
            Assert.That(run.Equipment.ConfirmCraft(batch), Is.False);
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), module.Id, 1), Is.EqualTo(CraftResult.Crafted));

            DamageHull(run, run.DreadnoughtUnit, 200_000f);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 200_000), Is.True);
            AssertScrap(economy.Expense(RunExpense.FleetRights), 20_500);
            AssertScrap(economy.Expense(RunExpense.Weapons), 15_000);
            AssertScrap(economy.Expense(RunExpense.Modules), 1500);
            AssertScrap(economy.Expense(RunExpense.BaseRepair), 100);
            AssertScrap(economy.Expense(RunExpense.Shipyard), 10_000);
            AssertScrap(economy.TotalExpenses, 47_100);
            Assert.That(economy.Balance, Is.EqualTo(economy.TotalIncome - economy.TotalExpenses + economy.DiagnosticAdjustment));

            var fresh = new SurvivalRun(41).Economy;
            Assert.That(fresh.Balance, Is.EqualTo(fresh.StartingCapital));
            AssertScrap(fresh.TotalExpenses, 0);
            AssertScrap(fresh.DiagnosticAdjustment, 0);
        }

        private static void DamageHull(MixedRun run, MixedRun.Participant ship, float hullDamage)
        {
            var resources = ship.Motor.Snapshot.Resources;
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, resources.Shield, 0f), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, 0f, hullDamage), Is.True);
            run.Combat.AdvanceStep();
        }

        private static void QueueDefeat(MixedRun run, MixedRun.Participant ship, InstanceId? source = null) =>
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, ship.Motor.Snapshot.Resources.Shield + 1f, 1e15f, source),
                Is.True);

        private static void AssertScrap(BigInteger? actual, int expected) =>
            Assert.That(actual, Is.EqualTo(new BigInteger(expected)));
    }
}
