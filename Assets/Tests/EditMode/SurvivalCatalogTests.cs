using System;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class SurvivalCatalogTests
    {
        private const string Equipment = "SurvivalEquipment", Weapons = "SurvivalWeapons",
            Loadouts = "SurvivalLoadouts", Research = "SurvivalResearch", Waves = "SurvivalWaves";

        private static string StockJson(string name) => Resources.Load<TextAsset>(name)?.text;

        private static SurvivalCatalog Load(string name = null, Func<string, string> change = null) =>
            SurvivalCatalog.Load(key => key == name ? change(StockJson(key)) : StockJson(key),
                path => Resources.Load<TextAsset>(path) != null);

        private static void Reject(string name, Func<string, string> change, params string[] diagnostics)
        {
            var error = Assert.Throws<InvalidOperationException>(() => Load(name, change));
            Assert.That(error.Message, Does.StartWith(name + " "));
            foreach (string diagnostic in diagnostics)
                Assert.That(error.Message, Does.Contain(diagnostic));
        }

        [Test]
        public void B1_T01_StockCatalogsPreserveP2Models()
        {
            var catalog = Load();
            var fighter = catalog.Hull("hull.test.laser.fighter");
            Assert.That(fighter.Configuration.Hull.HullCapacity, Is.EqualTo(12000f));
            Assert.That(fighter.Configuration.Hull.Motion.MaxAngularSpeed, Is.EqualTo(2.251474618911743f));
            Assert.That(catalog.Hull("hull.survival.dreadnought").Mounts.Length, Is.EqualTo(48));
            Assert.That(catalog.Equipment.Items.Count, Is.EqualTo(5));
            Assert.That(catalog.Weapon("autocannon").IntervalMilliseconds, Is.EqualTo(60000d / 638));
            Assert.That(catalog.Weapon("laser").CostJoules, Is.EqualTo(160000000f));
            Assert.That(catalog.Waves.Generate(41, 1).Count, Is.EqualTo(10));
        }

        [Test]
        public void B1_T02_RejectsMalformedJsonAndMissingExplicitFields()
        {
            Reject(Research, _ => "{\"research\":[],\"resources\":[],}", "JSON");
            Reject(Research, _ => "{,\"research\":[],\"resources\":[]}", "JSON");
            Reject(Research, _ => "{\"research\":[],\"research\":[],\"resources\":[]}", "duplicate JSON property");
            Reject(Loadouts, json => json.Replace(", \"mount\": 0", ""), "weapon-slot.nose", ".mount", "required field");
        }

        [Test]
        public void B1_T03_RejectsDuplicateModelIds() =>
            Reject(Equipment, json => json.Replace("equipment.weapon.laser", "equipment.weapon.autocannon"),
                "equipment.weapon.autocannon", "duplicate equipment ID");

        [Test]
        public void B1_T04_RejectsDanglingReferences()
        {
            Reject(Equipment, json => json.Replace("\"weaponProfile\": \"laser\"", "\"weaponProfile\": \"missing\""),
                "equipment.weapon.laser", "weaponProfile", "missing weapon");
            Reject(Waves, json => json.Replace("\"firstPreset\": \"Fighter-Autocannon\"", "\"firstPreset\": \"missing\""),
                "firstPreset", "missing enemy preset");
        }

        [TestCase("NaN", "invalid JSON")]
        [TestCase("Infinity", "invalid JSON")]
        [TestCase("1e400", ".speed")]
        [TestCase("1e39", ".speed")]
        [TestCase("1e-500", ".speed")]
        [TestCase("-1", "expected positive speed")]
        public void B1_T05_RejectsInvalidNumericValues(string value, string diagnostic) =>
            Reject(Weapons, json => json.Replace("\"speed\": 550", "\"speed\": " + value), diagnostic);

        [Test]
        public void B1_T06_RejectsInvalidEquipmentPlacementsAndMasks()
        {
            Reject(Waves, json => json.Replace("[\"autocannon\"]", "[\"equipment.module.weapon-amplifier\"]"),
                "Fighter-Autocannon", "weapons[0]", "incompatible");
            Reject(Equipment, json => json.Replace("\"width\": 1", "\"width\": 2"),
                "width/height", "cannot be installed");
            Reject(Equipment, json => json.Replace("\"width\": 1", "\"width\": 1, \"mask\": [\"0\"]"),
                "mask", "occupied cell");
            Reject(Loadouts, json => json.Replace("\"installation\": 0", "\"installation\": 99"),
                "preset.survival.starter-fighter", "installation", "incompatible");
        }

        [Test]
        public void B1_T07_RejectsCyclesAndMissingResearchPrerequisites()
        {
            const string cyclic = "{\"research\":[{\"id\":\"a\",\"prerequisites\":[\"b\"],\"resourceIds\":[]}," +
                "{\"id\":\"b\",\"prerequisites\":[\"a\"],\"resourceIds\":[]}],\"resources\":[]}";
            Reject(Research, _ => cyclic, "[b]", "prerequisites", "cyclic");
            Reject(Research, _ => cyclic.Replace("[\"a\"]", "[\"missing\"]"), "[b]", "prerequisites", "unknown research");
        }

        [Test]
        public void B1_T08_RequiresRegisteredResources()
        {
            const string fixture = "{\"research\":[{\"id\":\"a\",\"prerequisites\":[],\"resourceIds\":[\"fixture\"]}]," +
                "\"resources\":[{\"id\":\"fixture\",\"path\":\"missing/path\"}]}";
            Reject(Research, _ => fixture, "[fixture]", "path", "missing required resource");
            Assert.DoesNotThrow(() => Load(Research, _ => fixture.Replace("missing/path", Weapons)));
            Reject(Research, _ => fixture.Replace("missing/path", Weapons).Replace("[\"fixture\"]", "[\"unregistered\"]"),
                "[a]", "resourceIds", "unknown resource");
        }

        [Test]
        public void B1_T09_IdentitySurvivesReorderAndDisplayNameChange()
        {
            var id = new DefinitionId("equipment.weapon.autocannon");
            var original = Load().Equipment.Items.Single(entry => entry.Id == id);
            var changed = Load(Equipment, json =>
            {
                var lines = json.Split('\n');
                int first = Array.FindIndex(lines, line => line.Contains("\"id\": \"equipment.weapon.autocannon\""));
                int second = Array.FindIndex(lines, line => line.Contains("\"id\": \"equipment.weapon.laser\""));
                (lines[first], lines[second]) = (lines[second], lines[first].Replace("\"Autocannon\"", "\"Переименован\""));
                return string.Join("\n", lines);
            });
            var model = changed.Equipment.Items.Single(entry => entry.Id == id);
            Assert.That(changed.Equipment.Items[0].Id, Is.Not.EqualTo(id));
            Assert.That(model.Id, Is.EqualTo(original.Id));
            Assert.That(model.Name, Is.EqualTo("Переименован"));
            Assert.That(model.Weapon, Is.EqualTo(original.Weapon));
        }

        [Test]
        public void B1_T12_AddsModelThroughJsonAndResolvesItsPresetReference()
        {
            const string fixture = "equipment.weapon.b1-fixture";
            var catalog = SurvivalCatalog.Load(name => name switch
            {
                Weapons => AddFirst(StockJson(name), "weapons", "{\"id\":\"b1-fixture\",\"style\":\"Autocannon\"," +
                    "\"tier\":1,\"speed\":1560,\"range\":3900,\"roundsPerMinute\":600," +
                    "\"costJoules\":138000000,\"shieldDamageMegajoules\":0.68,\"hullDamage\":72}"),
                Equipment => AddFirst(StockJson(name), "items", "{\"id\":\"" + fixture +
                    "\",\"name\":\"B1 fixture\",\"price\":1,\"weaponProfile\":\"b1-fixture\"}"),
                Waves => StockJson(name).Replace("[\"autocannon\"]", "[\"" + fixture + "\"]"),
                _ => StockJson(name)
            }, _ => false);

            var item = catalog.Equipment.Items.Single(entry => entry.Id == new DefinitionId(fixture));
            Assert.That(item.Weapon.Value.IntervalMilliseconds, Is.EqualTo(100));
            Assert.That(catalog.Waves.Generate(41, 1).Groups.Single().Preset.Weapons.Single(), Is.SameAs(item));
            Assert.That(SurvivalCatalog.Stock.Equipment.Items.Any(entry => entry.Id == item.Id), Is.False);
        }

        private static string AddFirst(string json, string array, string item)
        {
            string marker = "\"" + array + "\": [";
            return json.Replace(marker, marker + item + ",");
        }

        [Test]
        public void B1_T13_LateFailurePublishesNoPartialSnapshot()
        {
            var previous = SurvivalCatalog.Stock;
            var originalEquipment = previous.Equipment.Items;
            Reject(Research, _ => "{\"research\":[],\"resources\":[]", "expected");
            Assert.That(SurvivalCatalog.Stock, Is.SameAs(previous));
            Assert.That(SurvivalCatalog.Stock.Equipment.Items, Is.SameAs(originalEquipment));
            Assert.That(Load().Waves, Is.Not.Null);
        }
    }
}
