using System;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.EditMode.Tests
{
    public sealed class P3EquipmentTests
    {
        private static readonly Vector2Int[] Single = { Vector2Int.zero };
        private static readonly Vector2Int[] Bend = { new(0, 0), new(1, 0), new(0, 1) };
        private static readonly Vector2Int[] Column = { new(0, 0), new(0, 1) };
        private static P3EquipmentModel Model(string key) => SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId(key));
        private static P3EquipmentModel TestModel(string id, Vector2Int[] cells = null, int carriers = 255,
            int rotations = 15, int? limit = null, P3EquipmentEffect[] permanent = null, P3LocalEffect[] local = null) =>
            new(new DefinitionId(id), id, P3EquipmentCategory.Shield, cells ?? Single, carriers, rotations, limit, permanent, local);
        private static P3EquipmentEffect Effect(string id, P3EquipmentStat stat, P3ModifierKind kind, double value,
            P3WeaponSelector selector = null) => new(new DefinitionId(id), stat, kind, value, selector);
        private static P3LocalEffect Local(string id, string target, P3AdjacencyMode mode = P3AdjacencyMode.Orthogonal,
            P3LocalChange change = P3LocalChange.IncreaseMagnitude, double fraction = 0.5) =>
            new(new DefinitionId(id), new DefinitionId(target), mode, change, fraction);
        private static P3EquipmentPlacement At(int id, P3EquipmentModel model, int x, int y, int angle = 0) =>
            new(new InstanceId(id), model, new Vector2Int(x, y), angle);
        private static P3EquipmentGrid Grid(params P3EquipmentPlacement[] draft)
        {
            Assert.That(P3EquipmentGrid.TryBuild(new Vector2Int(6, 6), P3ModuleCarrier.U, draft,
                out var grid, out var error), Is.True, error);
            return grid;
        }

        [Test]
        public void B9_T01_T03_ApprovedDimsAndUniqueCatalogModels()
        {
            var stock = SurvivalCatalog.Stock;
            Assert.That(stock.FleetHulls.Ships.Select(hull => hull.Grid), Is.EqualTo(new[] { 3, 4, 5, 6, 8, 10, 12 }
                .Select(width => new Vector2Int(width, width))));
            Assert.That(stock.FleetHulls.Base.Grid, Is.EqualTo(new Vector2Int(16, 16)));
            Assert.That(stock.EquipmentModules.Models.Select(model => model.Id), Is.Unique);
            foreach (var functional in stock.DiagnosticModules.Models)
            {
                var model = stock.EquipmentModules.Find(functional.Id);
                Assert.That(model.Functional, Is.SameAs(functional));
                Assert.That(model.Mask(0).Count, Is.EqualTo(functional.Size * functional.Size));
            }
        }

        [TestCase("\"name\": \"Щитовая матрица\", ", "")]
        [TestCase("\"x\":1", "\"x\":1.25")]
        [TestCase("module.b9.test.reserve", "module.b9.test.shield")]
        [TestCase("\"value\":20000", "\"value\":1e999")]
        [TestCase("\"limit\":2", "\"limit\":0")]
        public void B9_T02_T03_StrictFieldsIntegersIDsAndNumbers(string from, string to)
        {
            var stock = SurvivalCatalog.Stock;
            string json = Resources.Load<TextAsset>(P3EquipmentCatalog.ResourceName).text;
            Assert.That(json, Does.Contain(from));
            Assert.Throws<InvalidOperationException>(() => new P3EquipmentCatalog(new CatalogDocument(
                P3EquipmentCatalog.ResourceName, json.Replace(from, to)), stock.DiagnosticModules, stock.P3Weapons));
        }

        [Test]
        public void B9_T05_T06_MaskMustContainUniqueNormalizedCells()
        {
            Assert.Throws<ArgumentException>(() => TestModel("empty", Array.Empty<Vector2Int>()));
            Assert.Throws<ArgumentException>(() => TestModel("dup", new[] { Vector2Int.zero, Vector2Int.zero }));
            Assert.Throws<ArgumentException>(() => TestModel("wide", new[] { Vector2Int.zero, new Vector2Int(16, 0) }));
            Assert.Throws<ArgumentException>(() => TestModel("offset", new[] { new Vector2Int(1, 0) }));
            Assert.Throws<ArgumentException>(() => TestModel("negative", new[] { new Vector2Int(-1, 0) }));
        }

        [TestCase(0, 1, 1)]
        [TestCase(1, 0, 1)]
        [TestCase(2, 0, 0)]
        [TestCase(3, 1, 0)]
        [TestCase(4, 1, 1)]
        public void B9_T07_T09_T16_T20_RotatedMaskKeepsItsHole(int angle, int freeX, int freeY)
        {
            var bend = TestModel("bend", Bend);
            var grid = Grid(At(1, bend, 2, 2, angle % 4), At(2, TestModel("filler"), 2 + freeX, 2 + freeY));
            Assert.That(grid.OccupiedCount, Is.EqualTo(4));
            Assert.That(grid.At(new Vector2Int(2 + freeX, 2 + freeY)), Is.EqualTo(new InstanceId(2)));
            Assert.That(bend.Mask(angle % 4).Count, Is.EqualTo(3));
        }

        [TestCase("duplicate")]
        [TestCase("outside")]
        [TestCase("overflow")]
        [TestCase("overlap")]
        [TestCase("carrier")]
        [TestCase("limit")]
        [TestCase("rotation")]
        public void B9_T04_T10_T13_T21_RejectInvalidPlacement(string reason)
        {
            var model = TestModel("limit", limit: 1);
            var plain = TestModel("plain");
            var draft = reason switch
            {
                "duplicate" => new[] { At(1, plain, 0, 0), At(1, plain, 0, 1) },
                "outside" => new[] { At(1, TestModel("bend", Bend), 5, 5) },
                "overflow" => new[] { At(1, TestModel("bend", Bend), int.MaxValue, 0) },
                "overlap" => new[] { At(1, plain, 0, 0), At(2, plain, 0, 0) },
                "carrier" => new[] { At(1, TestModel("fighter", carriers: 1), 0, 0) },
                "limit" => new[] { At(1, model, 0, 0), At(2, model, 0, 1) },
                _ => new[] { At(1, TestModel("fixed", rotations: 1), 0, 0, 1) }
            };
            Assert.That(P3EquipmentGrid.TryBuild(new Vector2Int(6, 6), P3ModuleCarrier.U, draft, out var grid,
                out var error), Is.False);
            Assert.That(grid, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void B9_T14_MultipleCopiesUpToFreeSpace()
        {
            var model = TestModel("repeat");
            var grid = Grid(Enumerable.Range(0, 36).Select(i => At(i + 1, model, i % 6, i / 6)).ToArray());
            Assert.That(grid.OccupiedCount, Is.EqualTo(36));
            Assert.That(grid.Placements.Count, Is.EqualTo(36));
        }

        [TestCase("Orthogonal", 0, 2, 15, 1)]
        [TestCase("PerSide", 0, 2, 20, 2)]
        [TestCase("Orthogonal", 2, 0, 10, 0)]
        [TestCase("IncludingDiagonal", 2, 0, 15, 1)]
        public void B9_T24_T29_ContactGeometryAndMultiplicity(string mode, int y, int sides,
            double expected, int applications)
        {
            var first = TestModel("first", Column, local: new[] { Local("support", "clip", Enum.Parse<P3AdjacencyMode>(mode)) });
            var second = TestModel("second", Column, permanent: new[] { Effect("clip", P3EquipmentStat.Shield, P3ModifierKind.Absolute, 10) });
            var grid = Grid(At(1, first, 1, 0), At(2, second, 2, y));
            // Orthogonal contact uses two aligned columns. The diagonal case offsets the right column by two rows.
            Assert.That(grid.Neighbors.Count, Is.EqualTo(1));
            Assert.That(grid.Neighbors[0].Sides, Is.EqualTo(sides));
            Assert.That(grid.Adjustments.Sum(adjustment => adjustment.Applications), Is.EqualTo(applications));
            Assert.That(grid.Permanent.Single().Value, Is.EqualTo(expected));
        }

        [Test]
        public void B9_T29_T34_RotationSeveralSourcesAndMutualNonCascadingEffects()
        {
            var a = TestModel("a", Bend, local: new[] { Local("to-b", "from-b"), Local("to-c", "capacity") });
            var b = TestModel("b", local: new[] { Local("from-b", "capacity"), Local("mutual", "to-b") });
            var c = TestModel("c", permanent: new[] { Effect("capacity", P3EquipmentStat.Shield, P3ModifierKind.Absolute, 100) });
            var grid = Grid(At(1, a, 0, 0), At(2, b, 2, 0), At(3, c, 2, 1));
            Assert.That(grid.LocalMagnitude(new InstanceId(2), new DefinitionId("from-b")), Is.EqualTo(0.75));
            Assert.That(grid.LocalMagnitude(new InstanceId(1), new DefinitionId("to-b")), Is.EqualTo(0.75));
            Assert.That(grid.Permanent.Single().Value, Is.EqualTo(150));
            var changed = Grid(At(1, a, 0, 0, 1), At(2, b, 2, 0), At(3, c, 2, 1));
            Assert.That(changed.Permanent.Single().Value, Is.EqualTo(200));
            Assert.That(changed.Adjustments.Count, Is.EqualTo(4));
        }

        [Test]
        public void B9_T35_T42_T49_FormulaSpecificMagnitudeAndPenaltyCompensation()
        {
            var shield = Model("module.b9.test.shield");
            var grid = Grid(At(1, shield, 1, 1), At(2, Model("module.b9.test.coupler"), 0, 1),
                At(3, Model("module.b9.test.regenerator"), 2, 2), At(4, Model("module.b9.test.stabilizer"), 1, 3));
            var stock = ShipStats.Calculate(SurvivalCatalog.Stock.FleetHulls.Ships[3].Configuration);
            var baseline = new ShipStats(stock.Motion, stock.P3Resources.WithMaximums(stock.MaxHull, 200000, 1000));
            var permanent = P3EquipmentStats.Ship(baseline, grid.Permanent);
            Assert.That(grid.Effect(new InstanceId(1), new DefinitionId("shield.capacity")).Value, Is.EqualTo(30000));
            Assert.That(grid.Effect(new InstanceId(1), new DefinitionId("shield.speed-penalty")).Value, Is.EqualTo(-0.05));
            Assert.That(permanent.MaxShield, Is.EqualTo(276000));
            Assert.That(baseline.MaxShield, Is.EqualTo(200000));
            var penalty = TestModel("penalty", permanent: new[] { Effect("drag", P3EquipmentStat.ForwardSpeed, P3ModifierKind.Relative, -0.1) });
            var amplifier = TestModel("amp", local: new[] { Local("amplify", "drag") });
            var result = Grid(At(1, penalty, 0, 0), At(2, amplifier, 1, 0), At(3, amplifier, 0, 1));
            Assert.That(result.Permanent.Single().Value, Is.EqualTo(-0.2).Within(1e-10));
        }

        [Test]
        public void B9_T43_T46_ClampAndRejectInvalidArithmetic()
        {
            var baseline = ShipStats.Calculate(SurvivalCatalog.Stock.FleetHulls.Ships[0].Configuration);
            var starvation = TestModel("starve", permanent: new[]
            {
                Effect("zero-hull", P3EquipmentStat.Hull, P3ModifierKind.Relative, -2),
                Effect("zero-energy", P3EquipmentStat.EnergyCapacity, P3ModifierKind.Absolute, -1e20)
            });
            var safe = P3EquipmentStats.Ship(baseline, Grid(At(1, starvation, 0, 0)).Permanent);
            Assert.That(safe.MaxHull, Is.EqualTo(1e-6f));
            Assert.That(safe.P3Resources.MaxWeaponEnergyMJ, Is.Zero);
            Assert.Throws<ArgumentException>(() => TestModel("nan", permanent: new[]
                { Effect("gain", P3EquipmentStat.Hull, P3ModifierKind.Absolute, double.NaN) }));
            Assert.Throws<ArgumentException>(() => TestModel("inf", permanent: new[]
                { Effect("gain", P3EquipmentStat.Hull, P3ModifierKind.Absolute, double.PositiveInfinity) }));
            var extreme = TestModel("extreme", permanent: new[] { Effect("gain", P3EquipmentStat.Hull, P3ModifierKind.Absolute, double.MaxValue) });
            var grid = Grid(At(1, extreme, 0, 0), At(2, extreme, 1, 0));
            Assert.Throws<ArithmeticException>(() => P3EquipmentStats.Ship(baseline, grid.Permanent));
        }

        [Test]
        public void B9_T40_T44_T64_T74_CombinesPercentAndMatchesPhysicalWeaponDescriptors()
        {
            var stock = SurvivalCatalog.Stock;
            var pulse = stock.P3Weapons.Models.Single(model => model.Id.Value == "weapon.b8.test.beam.pulse");
            var continuous = stock.P3Weapons.Models.Single(model => model.Id.Value == "weapon.b8.test.beam.continuous");
            var amp = Model("module.b9.test.targeting");
            var effects = Grid(At(1, amp, 0, 0), At(2, amp, 0, 1)).Permanent;
            var turret = P3EquipmentStats.Weapon(pulse, InstallationKind.Turret, pulse.BaseStats, effects);
            var gimbal = P3EquipmentStats.Weapon(pulse, InstallationKind.Gimbal, pulse.BaseStats, effects);
            var sustained = P3EquipmentStats.Weapon(continuous, InstallationKind.Turret, continuous.BaseStats, effects);
            Assert.That(turret.ShieldDamageF, Is.EqualTo(1500));
            Assert.That(gimbal.ShieldDamageF, Is.EqualTo(1000));
            Assert.That(turret.RangeMetres, Is.EqualTo(7200));
            Assert.That(turret.ShotCostMJ, Is.EqualTo(240));
            Assert.That(sustained.ShotCostMJ, Is.EqualTo(400));
            Assert.That(sustained.Pattern.Value.DurationSeconds, Is.EqualTo(continuous.BaseStats.Pattern.Value.DurationSeconds));
            Assert.That(gimbal.Pattern.Value.CooldownSeconds, Is.EqualTo(2 / 1.2).Within(1e-10));
            var timed = new P3ConditionDefinition(new DefinitionId("timed"), P3ConditionResource.Hull,
                P3ConditionOperator.Below, 0.5, 0.15, 0.01, new[] { amp.Permanent[0] });
            Assert.That(timed.DurationTicks, Is.EqualTo(2));
            Assert.That(timed.CooldownTicks, Is.EqualTo(1));
        }
    }
}
