using System;
using System.Linq;
using FleetSurvival.Combat;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class P3AiCatalogTests
    {
        private static string Stock => Resources.Load<TextAsset>(P3AiCatalog.ResourceName).text;

        [Test]
        public void C1_T01_T04_T05_OnlyCompatibleProfilesAndBroilerDefaultsToPositional()
        {
            var catalog = SurvivalCatalog.Stock.AiProfiles;
            var attack = catalog.Profiles.Single(profile => profile.Behavior == P3AiBehavior.AttackRun);
            var position = catalog.Profiles.Single(profile => profile.Behavior == P3AiBehavior.Positional);
            Assert.That(attack.Classes, Is.EqualTo(new[] { FleetHullClass.F, FleetHullClass.D, FleetHullClass.C, FleetHullClass.U }));
            Assert.That(position.Classes, Is.EqualTo(new[] { FleetHullClass.U, FleetHullClass.O, FleetHullClass.E, FleetHullClass.A }));
            Assert.That(catalog.DefaultFor(FleetHullClass.U), Is.SameAs(position));
            Assert.That(attack.SearchTicks, Is.EqualTo(25));
            Assert.That(position.ReassessTicks, Is.EqualTo(50));
            Assert.That(attack.Concentration, Is.EqualTo(2));
        }

        [TestCase("\"behavior\": \"AttackRun\",", "")]
        [TestCase("ai.c1.positional", "ai.c1.attack-run")]
        [TestCase("\"AttackRun\"", "\"Unknown\"")]
        [TestCase("\"F\",", "\"A\",")]
        [TestCase("\"priorities\": []", "\"priorities\": [\"Base\", \"Base\"]")]
        [TestCase("\"priorities\": []", "\"priorities\": [\"Invalid\"]")]
        [TestCase("\"priorities\": []", "\"priorities\": [], \"calibreOverride\": \"XXL\"")]
        [TestCase("\"priorities\": []", "\"priorities\": [], \"rangeOverride\": 0")]
        [TestCase("\"rangeFactor\": 0.9", "\"rangeFactor\": 1e999")]
        [TestCase("\"searchSeconds\": 0.5", "\"searchSeconds\": 0")]
        [TestCase("\"reassessSeconds\": 1", "\"reassessSeconds\": -1")]
        [TestCase("\"shieldReturn\": 0.8", "\"shieldReturn\": 0.2")]
        [TestCase("\"energyExit\": 0.1", "\"energyExit\": -0.01")]
        [TestCase("\"energyReturn\": 0.6", "\"energyReturn\": 1.01")]
        [TestCase("\"minimumThreatDistance\": 20", "\"minimumThreatDistance\": 15000")]
        public void C1_T02_T03_RejectsMissingFieldsAndInvalidData(string from, string to)
        {
            string json = Stock;
            Assert.That(json, Does.Contain(from));
            Assert.Throws<InvalidOperationException>(() => new P3AiCatalog(new CatalogDocument(P3AiCatalog.ResourceName,
                json.Replace(from, to))));
        }

        [TestCase(0, 2, 3)]
        [TestCase(1, 3, 5)]
        [TestCase(2, 4, 0)]
        [TestCase(3, 7, 4)]
        public void C1_T26_T29_CalibreCategories(int calibre, int preferred, int fallback)
        {
            Assert.That(P3AiProfile.CalibrePriority((P3ModuleCarrier)preferred, (InstallationCalibre)calibre), Is.Zero);
            Assert.That(P3AiProfile.CalibrePriority((P3ModuleCarrier)fallback, (InstallationCalibre)calibre), Is.EqualTo(1));
        }
    }
}
