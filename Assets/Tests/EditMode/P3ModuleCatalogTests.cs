using System;
using System.Linq;
using System.Text.RegularExpressions;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class P3ModuleCatalogTests
    {
        [Test]
        public void B7_T01_DiagnosticModelsUseStableIdsAndStayOutOfStock()
        {
            var stock = SurvivalCatalog.Stock;
            var modules = stock.DiagnosticModules;
            Assert.That(modules.Models.Select(model => model.Id.Value), Is.EquivalentTo(new[]
            {
                "module.b7.test.pd.1x1", "module.b7.test.pd.2x2", "module.b7.test.pd.3x3", "module.b7.test.repair"
            }));
            foreach (var model in modules.Models)
            {
                Assert.That(model.Diagnostic, Is.True);
                Assert.That(modules.Find(model.Id), Is.SameAs(model));
                Assert.That(stock.Equipment.Items.Any(item => item.Id == model.Id), Is.False);
            }
        }

        [TestCase("localPoint", null)]
        [TestCase("damageHP", null)]
        [TestCase("repairHPPerSecond", null)]
        [TestCase("rechargeSeconds", null)]
        [TestCase("diagnostic", null)]
        [TestCase("radiusMetres", "0")]
        [TestCase("radiusMetres", "1e90")]
        [TestCase("radiusMetres", "NaN")]
        [TestCase("damageHP", "-1")]
        [TestCase("damageHP", "1e90")]
        [TestCase("maxCharges", "2.5")]
        [TestCase("maxCharges", "0")]
        [TestCase("maxCharges", "2147483648")]
        [TestCase("rechargeSeconds", "1e309")]
        [TestCase("rechargeSeconds", "-0.1")]
        [TestCase("repairHPPerSecond", "Infinity")]
        [TestCase("repairHPPerSecond", "0")]
        [TestCase("repairHPPerSecond", "1e-323")]
        [TestCase("size", "4")]
        [TestCase("localPoint", "[0, 0]")]
        [TestCase("localPoint", "[0, 0, 1e40]")]
        [TestCase("localPoint", "[0, 0, 25001]")]
        [TestCase("type", "\"Weapons\"")]
        [TestCase("type", "\"Repair\"")]
        [TestCase("carriers", "[\"F\", \"D\", \"C\", \"U\", \"O\", \"E\", \"A\", \"Base\"]")]
        [TestCase("carriers", "[\"D\", \"D\"]")]
        [TestCase("carriers", "[\"Other\"]")]
        public void B7_T02_T03_StrictCatalogErrorsIdentifyModelAndField(string field, string replacement)
        {
            string json = Resources.Load<TextAsset>(P3ModuleCatalog.ResourceName).text;
            var pattern = new Regex("\"" + field + "\"\\s*:\\s*(\\[[^\\]]*\\]|\"[^\"]*\"|[^,}\\s]+)\\s*(,?)");
            string broken = pattern.Replace(json, match =>
                replacement == null ? "" : $"\"{field}\": {replacement}{match.Groups[2].Value}", 1);
            if (replacement == null && field is "damageHP" or "repairHPPerSecond" or "rechargeSeconds")
                broken = Regex.Replace(broken, @",\s*}", "}");
            var error = Assert.Throws<InvalidOperationException>(() =>
                new P3ModuleCatalog(new CatalogDocument(P3ModuleCatalog.ResourceName, broken)));
            Assert.That(error.Message, Does.Contain(field).And.Contain(
                field == "repairHPPerSecond" ? "module.b7.test.repair" : "module.b7.test.pd.1x1"));
        }

        [Test]
        public void B7_T02_DuplicateModelIdIsRejected()
        {
            string json = Resources.Load<TextAsset>(P3ModuleCatalog.ResourceName).text;
            var match = Regex.Match(json, @"\{[^{}]+module\.b7\.test\.pd\.1x1[^{}]+\}");
            Assert.That(match.Success, Is.True);
            string broken = json.Insert(match.Index, match.Value + ",");
            var error = Assert.Throws<InvalidOperationException>(() =>
                new P3ModuleCatalog(new CatalogDocument(P3ModuleCatalog.ResourceName, broken)));
            Assert.That(error.Message, Does.Contain("module.b7.test.pd.1x1").And.Contain("duplicate model ID"));
        }
    }
}
