using System;
using System.Linq;
using System.Text.RegularExpressions;
using FleetSurvival.Combat;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class P3FireCatalogTests
    {
        [Test]
        public void B8_T01_To_T06_ModelsCoverFamiliesWithStableLegacyIds()
        {
            var stock = SurvivalCatalog.Stock;
            var all = stock.P3Weapons.Models;
            Assert.That(all.Select(model => model.Family).Distinct(), Is.EquivalentTo(Enum.GetValues(typeof(P3WeaponFamily))));
            Assert.That(all.Take(6), Is.EqualTo(stock.DiagnosticWeapons.Models.Concat(stock.GuidedWeapons.Models)));
            Assert.That(all.Select(model => model.Id).Distinct().Count(), Is.EqualTo(all.Count));
            Assert.That(stock.P3Weapons.B8Models.Count, Is.EqualTo(7));
            Assert.That(stock.P3Weapons.B8Models.All(model => model.Diagnostic), Is.True);
            Assert.That(all.Where(model => model.Family == P3WeaponFamily.Beam).Select(model => model.BaseStats.Pattern.Value.Mode),
                Is.EquivalentTo(new[] { P3FireMode.Continuous, P3FireMode.Pulse, P3FireMode.Charged }));
        }

        [Test]
        public void B8_T06_GuidedVariantCanBeAddedWithoutChangingLegacyFixtureIndices()
        {
            string json = Resources.Load<TextAsset>(P3GuidedWeaponCatalog.ResourceName).text;
            var missile = Regex.Match(json, @"\{[^{}]+weapon\.b6\.test\.missile[^{}]+\}");
            string extra = missile.Value.Replace("weapon.b6.test.missile", "weapon.test.another-missile");
            string extended = json.Insert(missile.Index, extra + ",");
            var models = new P3GuidedWeaponCatalog(new CatalogDocument(P3GuidedWeaponCatalog.ResourceName, extended)).Models;
            Assert.That(models.Select(model => model.Id.Value), Is.EqualTo(new[]
            {
                "weapon.b6.test.missile", "weapon.b6.test.torpedo", "weapon.test.another-missile"
            }));
            Assert.That(models[2].Family, Is.EqualTo(P3WeaponFamily.Missile));
        }

        [TestCase("family", "\"Other\"", "energy")]
        [TestCase("calibre", "\"M1\"", "energy")]
        [TestCase("costMJ", "0", "energy")]
        [TestCase("costMJ", "1e309", "energy")]
        [TestCase("costMJ", "\"300\"", "energy")]
        [TestCase("rangeMetres", "-1", "energy")]
        [TestCase("hullDamageHP", "-1", "energy")]
        [TestCase("shieldDamageF", "NaN", "energy")]
        [TestCase("shieldDamageF", "1e100", "energy")]
        [TestCase("spreadDegrees", "181", "energy")]
        [TestCase("speedMps", "0", "energy")]
        [TestCase("diagnostic", null, "energy")]
        [TestCase("durationSeconds", "0", "beam.continuous")]
        [TestCase("durationSeconds", null, "beam.continuous")]
        [TestCase("durationSeconds", "-1", "beam.charged")]
        [TestCase("shots", "3.5", "burst")]
        [TestCase("shots", "0", "burst")]
        [TestCase("shots", "2147483648", "burst")]
        [TestCase("intervalSeconds", "-0.1", "burst")]
        [TestCase("cooldownSeconds", "0", "energy")]
        [TestCase("barrelIntervalSeconds", "0", "sequential")]
        [TestCase("mode", "\"Burst\"", "energy")]
        [TestCase("mechanism", "\"Beam\"", "energy")]
        [TestCase("id", "\"weapon.b4.test.s\"", "energy")]
        public void B8_T07_To_T11_StrictValidation(string field, string replacement, string model)
        {
            string json = Resources.Load<TextAsset>(P3FireCatalog.ResourceName).text;
            string id = "weapon.b8.test." + model;
            int row = json.IndexOf(id, StringComparison.Ordinal);
            var property = new Regex($"\"{field}\"\\s*:\\s*(\"[^\"]*\"|[^,}}\\s]+)\\s*(,?)");
            var match = property.Match(json, row);
            if (field == "id") match = property.Match(json, row - 12);
            string text = replacement == null ? "" : $"\"{field}\": {replacement}{match.Groups[2].Value}";
            string broken = json.Remove(match.Index, match.Length).Insert(match.Index, text);
            if (replacement == null)
                broken = Regex.Replace(broken, @",\s*}", "}");
            var stock = SurvivalCatalog.Stock;
            var error = Assert.Throws<InvalidOperationException>(() => new P3FireCatalog(
                new CatalogDocument(P3FireCatalog.ResourceName, broken), stock.DiagnosticWeapons.Models, stock.GuidedWeapons.Models));
            Assert.That(error.Message, Does.Contain(field == "id" ? "duplicate model ID" : id));
        }
    }
}
