using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class CoreDataContractTests
    {
        private static ShipKinematics AtRest => new(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero);

        [Test]
        public void CatalogResolvesDefinitionsByIdIndependentOfDisplayName()
        {
            var original = new HullDefinition(new DefinitionId("hull.test.first"), "Same name", 23f);
            var other = new HullDefinition(new DefinitionId("hull.test.second"), "Same name", 42f);
            var equipment = new EquipmentDefinition(new DefinitionId("equipment.test.module"), "Same name", 4f, 5f);
            var catalog = new DefinitionCatalog();
            catalog.Register(original);
            catalog.Register(other);
            catalog.Register(equipment);

            Assert.That(catalog.GetHull(new DefinitionId("hull.test.first")), Is.SameAs(original));
            Assert.That(catalog.GetHull(other.Id), Is.SameAs(other));
            Assert.That(catalog.GetEquipment(equipment.Id), Is.SameAs(equipment));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("hull. Test")]
        [TestCase("Hull.test")]
        [TestCase("hull..light")]
        [TestCase("hull.")]
        [TestCase("hull.test\n")]
        public void RejectsMalformedDefinitionIds(string value)
        {
            Assert.Throws<ArgumentException>(() => new DefinitionId(value));
        }

        [Test]
        public void RejectsInvalidOrMissingIdsAtContractBoundaries()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new InstanceId(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new InstanceId(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunInstanceIds(-1));

            var ids = new RunInstanceIds();
            Assert.Throws<ArgumentException>(() => ids.Register(default));
            Assert.That(ids.LastReserved, Is.Zero);
            Assert.Throws<ArgumentException>(() => new HullDefinition(default, "Hull", 1f));
            Assert.Throws<ArgumentException>(() => new EquipmentDefinition(default, "Module", 0f, 0f));

            var configuration = DiagnosticShipProfile.Create();
            var catalog = new DefinitionCatalog();
            catalog.Register(configuration.Hull);
            Assert.Throws<ArgumentException>(() => new ShipConfiguration(catalog, default));
            Assert.Throws<ArgumentException>(() => new ShipConfiguration(catalog, configuration.Hull.Id, default(DefinitionId)));
            Assert.Throws<KeyNotFoundException>(() => new ShipConfiguration(catalog, configuration.Equipment.Id));
            Assert.Throws<KeyNotFoundException>(() =>
                new ShipConfiguration(catalog, configuration.Hull.Id, configuration.Equipment.Id));
        }

        [Test]
        public void CatalogAndRunRejectDuplicateIds()
        {
            var configuration = DiagnosticShipProfile.Create();
            var catalog = new DefinitionCatalog();
            catalog.Register(configuration.Hull);
            catalog.Register(configuration.Equipment);
            Assert.Throws<ArgumentException>(() => catalog.Register(new HullDefinition(configuration.Hull.Id, "Other", 2f)));
            Assert.Throws<ArgumentException>(() => catalog.Register(new EquipmentDefinition(configuration.Equipment.Id, "Other", 0f, 0f)));
            Assert.That(catalog.GetHull(configuration.Hull.Id), Is.SameAs(configuration.Hull));
            Assert.That(catalog.GetEquipment(configuration.Equipment.Id), Is.SameAs(configuration.Equipment));

            var ids = new RunInstanceIds();
            var id = ids.Issue();
            Assert.Throws<InvalidOperationException>(() => ids.Register(id));
            Assert.That(ids.LastReserved, Is.EqualTo(id.Value));
        }

        [Test]
        public void RunDoesNotReissueIdsAfterObjectsGoOutOfScopeOrTheCounterIsRestored()
        {
            var configuration = DiagnosticShipProfile.Create();
            var ids = new RunInstanceIds();
            InstanceId formerShipId = ShipState.Create(ids, configuration, ShipSide.Player, AtRest).Read().Id;
            var registered = new InstanceId(100);
            ids.Register(registered);

            var restored = new RunInstanceIds(ids.LastReserved);
            Assert.Throws<InvalidOperationException>(() => restored.Register(formerShipId));
            Assert.Throws<InvalidOperationException>(() => restored.Register(registered));
            Assert.Throws<InvalidOperationException>(() => restored.Register(new InstanceId(99)));
            Assert.That(restored.Issue().Value, Is.EqualTo(101));
            Assert.That(new RunInstanceIds().Issue(), Is.EqualTo(formerShipId));

            var exhausted = new RunInstanceIds(long.MaxValue);
            Assert.Throws<OverflowException>(() => exhausted.Issue());
            Assert.That(exhausted.LastReserved, Is.EqualTo(long.MaxValue));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(-1f)]
        public void RejectsInvalidCapacityAndResourceNumbers(float value)
        {
            var id = new DefinitionId("test.invalid");
            Assert.Throws<ArgumentOutOfRangeException>(() => new HullDefinition(id, "Hull", value));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EquipmentDefinition(id, "Module", value, 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EquipmentDefinition(id, "Module", 0f, value));

            var ship = ShipState.Create(new RunInstanceIds(), DiagnosticShipProfile.Create(), ShipSide.Player, AtRest);
            var initial = ship.Read().Resources;
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(value, 90f, 40f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(10f, value, 40f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(10f, 90f, value, ShipLifeStatus.Alive));
            Assert.That(ship.Read().Resources, Is.EqualTo(initial));
        }

        [Test]
        public void ValidatesKinematicsAndResourceBoundsBeforeMutation()
        {
            var configuration = DiagnosticShipProfile.Create();
            var ids = new RunInstanceIds();
            var nonFinite = new Vector3(0f, float.NaN, float.PositiveInfinity);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ShipKinematics(nonFinite, Quaternion.identity, Vector3.zero, Vector3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ShipKinematics(Vector3.zero, Quaternion.identity, nonFinite, Vector3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, nonFinite));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ShipKinematics(Vector3.zero, new Quaternion(0f, 0f, 0f, 2f), Vector3.zero, Vector3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new ShipKinematics(Vector3.zero, new Quaternion(float.NaN, 0f, 0f, 1f), Vector3.zero, Vector3.zero));
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipState.Create(ids, configuration, default, AtRest));
            Assert.Throws<ArgumentException>(() => ShipState.Create(ids, configuration, ShipSide.Player, default));
            Assert.That(ids.LastReserved, Is.Zero);
            Assert.Throws<ArgumentOutOfRangeException>(() => new HullDefinition(configuration.Hull.Id, "Hull", 0f));

            var ship = ShipState.Create(ids, configuration, ShipSide.Player, AtRest);
            var initial = ship.Read();
            Assert.Throws<ArgumentException>(() => ship.SetKinematics(default));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(26f, 100f, 50f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(25f, 101f, 50f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(25f, 100f, 51f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentOutOfRangeException>(() => ship.SetResources(0f, 0f, 0f, default));
            Assert.Throws<ArgumentException>(() => ship.SetResources(0f, 0f, 0f, ShipLifeStatus.Alive));
            Assert.Throws<ArgumentException>(() => ship.SetResources(0f, 1f, 0f, ShipLifeStatus.Destroyed));
            Assert.That(ship.Read().Resources, Is.EqualTo(initial.Resources));
            Assert.That(ship.Read().Kinematics, Is.EqualTo(initial.Kinematics));

            ship.SetResources(0f, 0f, 0f, ShipLifeStatus.Destroyed);
            Assert.That(ship.Read().Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(ship.Read().Id, Is.EqualTo(initial.Id));
        }

        [Test]
        public void CalculationIsRepeatableAndPreservesDefinitions()
        {
            var configuration = DiagnosticShipProfile.Create();
            var stats = ShipStats.Calculate(configuration);
            var repeated = ShipStats.Calculate(DiagnosticShipProfile.Create());
            Assert.That(repeated, Is.EqualTo(stats));
            Assert.That(ShipStats.Calculate(configuration), Is.EqualTo(stats));
            Assert.That(stats.MaxHull, Is.EqualTo(100f));
            Assert.That(stats.MaxShield, Is.EqualTo(25f));
            Assert.That(stats.MaxWeaponEnergyJoules, Is.EqualTo(50f));

            var owner = ShipState.Create(new RunInstanceIds(), configuration, ShipSide.Player, AtRest);
            owner.SetResources(1f, 2f, 3f, ShipLifeStatus.Alive);
            Assert.That(owner.Read().Stats, Is.EqualTo(stats));
            Assert.That(configuration.Hull.HullCapacity, Is.EqualTo(100f));
            Assert.That(configuration.Equipment.ShieldCapacity, Is.EqualTo(25f));
            Assert.That(configuration.Equipment.WeaponEnergyCapacityJoules, Is.EqualTo(50f));

            var catalog = new DefinitionCatalog();
            catalog.Register(configuration.Hull);
            var unarmed = new ShipConfiguration(catalog, configuration.Hull.Id);
            var unarmedState = ShipState.Create(new RunInstanceIds(), unarmed, ShipSide.Player, AtRest).Read();
            Assert.That(unarmedState.Stats.MaxShield, Is.Zero);
            Assert.That(unarmedState.Stats.MaxWeaponEnergyJoules, Is.Zero);
            Assert.That(unarmedState.Resources.Shield, Is.Zero);
        }

        [Test]
        public void ShipsHaveIndependentStateAndReadersReceiveImmutableSnapshots()
        {
            var configuration = DiagnosticShipProfile.Create();
            var ids = new RunInstanceIds();
            var first = ShipState.Create(ids, configuration, ShipSide.Player, AtRest);
            var second = ShipState.Create(ids, configuration, ShipSide.Enemy, AtRest);
            var initial = first.Read();
            var moved = new ShipKinematics(new Vector3(10f, 20f, 30f), new Quaternion(0f, 1f, 0f, 0f),
                Vector3.right, Vector3.up);
            first.SetKinematics(moved);
            first.SetResources(5f, 75f, 13f, ShipLifeStatus.Alive);

            var updated = first.Read();
            var peer = second.Read();
            Assert.That(updated.Id, Is.EqualTo(initial.Id));
            Assert.That(peer.Id, Is.Not.EqualTo(initial.Id));
            Assert.That(peer.HullId, Is.EqualTo(updated.HullId));
            Assert.That(peer.Configuration, Is.SameAs(configuration));
            Assert.That(peer.Side, Is.EqualTo(ShipSide.Enemy));
            Assert.That(updated.Side, Is.EqualTo(ShipSide.Player));
            Assert.That(updated.Kinematics, Is.EqualTo(moved));
            Assert.That(updated.Resources.Shield, Is.EqualTo(5f));
            Assert.That(updated.Resources.Hull, Is.EqualTo(75f));
            Assert.That(updated.Resources.WeaponEnergyJoules, Is.EqualTo(13f));
            Assert.That(initial.Kinematics, Is.EqualTo(AtRest));
            Assert.That(initial.Resources.Hull, Is.EqualTo(100f));
            Assert.That(peer.Kinematics, Is.EqualTo(initial.Kinematics));
            Assert.That(peer.Resources, Is.EqualTo(initial.Resources));

            var detachedPosition = updated.Kinematics.Position;
            detachedPosition.x = -50f;
            Assert.That(detachedPosition.x, Is.EqualTo(-50f));
            Assert.That(first.Read().Kinematics.Position.x, Is.EqualTo(10f));
            foreach (var type in new[] { typeof(ShipSnapshot), typeof(ShipKinematics), typeof(ShipResources),
                         typeof(ShipConfiguration), typeof(ShipStats), typeof(HullDefinition), typeof(EquipmentDefinition) })
            {
                Assert.That(type.GetProperties().Any(property => property.GetSetMethod() != null), Is.False,
                    type.FullName);
            }
        }

        [Test]
        public void RepresentsAnAddressedCommandAndACreationFactWithoutSceneObjects()
        {
            var ship = ShipState.Create(new RunInstanceIds(), DiagnosticShipProfile.Create(), ShipSide.Player, AtRest);
            var state = ship.Read();
            var command = new InspectShipCommand(state.Id);
            var created = new ShipCreatedEvent(state);

            Assert.That(command.TargetId, Is.EqualTo(state.Id));
            Assert.That(created.ShipId, Is.EqualTo(state.Id));
            Assert.That(created.HullId, Is.EqualTo(state.HullId));
            Assert.Throws<ArgumentException>(() => new InspectShipCommand(default));
            Assert.Throws<ArgumentException>(() => new ShipCreatedEvent(default));
        }

        [Test]
        public void CoreHasNoProjectOrPresentationDependencies()
        {
            var assembly = typeof(ShipState).Assembly;
            var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name);
            Assert.That(assembly.GetName().Name, Is.EqualTo("FleetSurvival.Core"));
            Assert.That(references.Where(name => name != "UnityEngine.CoreModule" &&
                name != "mscorlib" && name != "netstandard" &&
                name != "System" && !name.StartsWith("System.", StringComparison.Ordinal)), Is.Empty);
            Assert.That(assembly.GetTypes().Where(type => typeof(UnityEngine.Object).IsAssignableFrom(type)), Is.Empty);
        }
    }
}
