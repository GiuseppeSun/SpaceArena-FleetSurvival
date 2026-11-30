using System;
using System.Linq;
using System.Numerics;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;

namespace FleetSurvival.Tests
{
    public sealed class EquipmentStockTests
    {
        private static readonly DefinitionId AutocannonId = new("equipment.weapon.autocannon");
        private static readonly DefinitionId ShieldId = new("equipment.module.shield-amplifier");

        [Test]
        public void CatalogContainsStockWeaponsAndGlobalModulesWithFixedPrices()
        {
            using var run = new MixedRun(MixedLane.Survival);
            var catalog = run.Equipment.Catalog.ToArray();
            Assert.That(catalog.Select(item => item.Name), Is.EqualTo(new[]
                { "Autocannon", "Laser", "Cannon", "Усилитель вооружения", "Усилитель щитов" }));
            Assert.That(catalog.Select(item => item.Price), Is.EqualTo(new[] { 500, 1000, 2500, 1500, 1500 }));
            Assert.That(catalog.Take(3).Select(item => item.Weapon.Value),
                Is.EqualTo(new[] { Autocannon.Mount, Laser.Mount, Cannon.Mount }));
            Assert.That(catalog[3].Module, Is.EqualTo((1, 1, EquipmentEffect.WeaponDamage, EquipmentEffectScope.Global, 0.2d)));
            Assert.That(catalog[4].Module, Is.EqualTo((1, 1, EquipmentEffect.ShieldCapacity, EquipmentEffectScope.Global, 0.2d)));
            Assert.That(RunEconomy.RequiresConfirmation(14999), Is.False);
            Assert.That(RunEconomy.RequiresConfirmation(15000), Is.True);
        }

        [Test]
        public void CraftCreatesUniqueStockInstancesAndRejectsInvalidOrRepeatedCommands()
        {
            using var run = new MixedRun(MixedLane.Survival);
            var equipment = run.Equipment;
            var command = Guid.NewGuid();
            var gun = run.Lead.Battery.Mounts.Single().Spec.Gun;
            Assert.That(equipment.RequestCraft(command, AutocannonId), Is.EqualTo(CraftResult.Crafted));
            Assert.That(equipment.RequestCraft(command, AutocannonId), Is.EqualTo(CraftResult.Rejected));
            Assert.That(equipment.RequestCraft(Guid.Empty, AutocannonId), Is.EqualTo(CraftResult.Rejected));
            Assert.That(equipment.RequestCraft(Guid.NewGuid(), new DefinitionId("equipment.unknown")),
                Is.EqualTo(CraftResult.Rejected));
            Assert.That(equipment.RequestCraft(Guid.NewGuid(), ShieldId), Is.EqualTo(CraftResult.Rejected));
            Assert.That(equipment.Stock, Has.Count.EqualTo(1));
            Assert.That(equipment.Stock[0].Placement, Is.Null);
            Assert.That(equipment.Stock[0].Id, Is.Not.EqualTo(equipment.StarterWeapon.Id));
            Assert.That(equipment.Stock[0].OwnerRun, Is.EqualTo(equipment.StarterWeapon.OwnerRun));
            Assert.That(run.Lead.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(gun));
            Balance(run, 500);

            Assert.That(run.EndRun(), Is.True);
            Assert.That(equipment.RequestCraft(Guid.NewGuid(), AutocannonId), Is.EqualTo(CraftResult.Rejected));
            Assert.That(equipment.Stock, Has.Count.EqualTo(1));
            Balance(run, 500);
        }

        [Test]
        public void NewRunOwnsOneInstalledStarterSeparateFromEmptyStock()
        {
            using var run = new MixedRun(MixedLane.Survival);
            var starter = run.Equipment.StarterWeapon;
            Assert.That(run.Equipment.Stock, Is.Empty);
            Assert.That(starter.Location, Is.EqualTo(EquipmentLocation.Installed));
            Assert.That(starter.Placement.Value.Preset.IsValid, Is.True);
            Assert.That(starter.Placement.Value.Position.IsValid, Is.True);
            Assert.That(starter.Definition.Id, Is.EqualTo(AutocannonId));
            Assert.That(starter.Definition.Weapon.Value, Is.EqualTo(run.Lead.Battery.Mounts.Single().Spec.Gun));
            Balance(run, 1000);
            using var fresh = new MixedRun(MixedLane.Survival);
            Assert.That(fresh.Equipment.StarterWeapon.Id, Is.Not.EqualTo(starter.Id));
            Assert.That(fresh.Equipment.StarterWeapon.OwnerRun, Is.Not.EqualTo(starter.OwnerRun));
            Assert.That(fresh.Equipment.Stock, Is.Empty);
        }

        [Test]
        public void BattleRewardsFundCraftWhileActiveAndNextRunStartsEmpty()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41, diagnosticWaveNumber: 14);
            var equipment = run.Equipment;
            var fighter = run.Lead;
            var originalGun = fighter.Battery.Mounts.Single().Spec.Gun;
            var originalStats = fighter.Motor.Snapshot.Stats;
            for (int i = 0; i < 2; i++)
                Assert.That(equipment.RequestCraft(Guid.NewGuid(), AutocannonId), Is.EqualTo(CraftResult.Crafted));
            Balance(run, 0);
            Assert.That(equipment.Count(AutocannonId), Is.EqualTo(2));
            Assert.That(equipment.Stock.Select(item => item.Id).Distinct().Count(), Is.EqualTo(2));
            Assert.That(fighter.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(originalGun));
            Assert.That(equipment.RequestCraft(Guid.NewGuid(), ShieldId), Is.EqualTo(CraftResult.Rejected));

            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var heavy = run.Participants.First(ship => ship.Class == ShipContactClass.Large && ship.Index >= SurvivalRun.FirstEnemy);
            FleetMountTests.Place(heavy, heavy.Motor.Snapshot.Kinematics.Position.normalized * 49_000f);
            Assert.That(run.Combat.QueueDiagnosticHit(heavy.Id, heavy.Motor.Snapshot.Resources.Shield + 1, 1e15f), Is.True);
            run.Combat.AdvanceStep();
            var loot = RunEconomy.QuoteKill(heavy.Rating.Actual);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(loot));
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Active));
            run.Survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = run.Survival.Time.Paused;
            Assert.That(equipment.RequestCraft(Guid.NewGuid(), ShieldId), Is.EqualTo(CraftResult.Crafted));
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(loot - 1500));
            Assert.That(equipment.Count(ShieldId), Is.EqualTo(1));
            Assert.That(equipment.Stock.All(item => item.Location == EquipmentLocation.Stock), Is.True);
            Assert.That(fighter.Motor.Snapshot.Stats, Is.EqualTo(originalStats));
            Assert.That(fighter.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(originalGun));
            Assert.That(fighter.Rating.Actual, Is.EqualTo(SurvivalEconomyTests.StarterFighterRating));
            Assert.That(run.EndRun(), Is.True);

            using var fresh = new MixedRun(MixedLane.Survival);
            Assert.That(fresh.Equipment.Stock, Is.Empty);
            Assert.That(fresh.Equipment.StarterWeapon.Location, Is.EqualTo(EquipmentLocation.Installed));
            Balance(fresh, 1000);
        }

        private static void Balance(MixedRun run, int expected) =>
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(expected)));
    }
}
