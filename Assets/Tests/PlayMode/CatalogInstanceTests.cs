using System;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;

namespace FleetSurvival.Tests
{
    public sealed class CatalogInstanceTests
    {
        private static readonly DefinitionId AutocannonId = new("equipment.weapon.autocannon");

        [Test]
        public void B1_T10_RunIdsCoverEquipmentAndCombatObjectsWithoutReuse()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var ids = run.Combat.Movement.RunIds;
            var starter = run.Equipment.StarterWeapon;
            Assert.That(new[] { starter.RuntimeId.Value, run.Lead.Id.Value, run.BaseId.Value }.Distinct().Count(), Is.EqualTo(3));
            long before = ids.LastReserved;
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), AutocannonId), Is.EqualTo(CraftResult.Crafted));
            var item = run.Equipment.Stock.Single();
            Assert.That(item.RuntimeId.Value, Is.EqualTo(before + 1));
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var enemy = run.Participants[SurvivalRun.FirstEnemy];
            Assert.That(enemy.Id.Value, Is.GreaterThan(item.RuntimeId.Value));
            var projectile = run.Flights.Spawn(run.Lead.Id, ShipSide.Player, ShotOrigin.Diagnostic,
                default, default, new Unity.Mathematics.double3(1, 0, 0), 0);
            Assert.That(projectile.Value, Is.GreaterThan(enemy.Id.Value));
            run.Combat.AdvanceStep();
            Assert.Throws<InvalidOperationException>(() => ids.Register(projectile));
            var resumed = new RunInstanceIds(ids.LastReserved);
            Assert.That(resumed.Issue().Value, Is.EqualTo(ids.LastReserved + 1));
        }

        [Test]
        public void B1_T11_InstanceStateAndEffectiveStatsAreIsolated()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            using var other = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var starter = run.Equipment.StarterWeapon;
            var otherStarter = other.Equipment.StarterWeapon;
            Assert.That(starter.Definition, Is.SameAs(otherStarter.Definition));

            var original = run.Loadouts.ReadConfirmed(MixedShipProfile.LaserFighter.Configuration.Hull.Id);
            var draft = run.Loadouts.BeginDraft(original.Layout.Hull);
            Assert.That(run.Loadouts.Assign(draft, 0, null), Is.True);
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            Assert.That(starter.Placement, Is.Null);
            Assert.That(otherStarter.Placement, Is.Not.Null);
            Assert.That(other.Lead.Battery.Mounts.Length, Is.EqualTo(1));
            Assert.That(run.Lead.Battery.Mounts, Is.Empty);
            Assert.That(starter.Definition.Weapon, Is.EqualTo(SurvivalCatalog.Stock.Weapon("autocannon")));
        }
    }
}
