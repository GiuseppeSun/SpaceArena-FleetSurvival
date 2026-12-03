using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;
using UnityEngine;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal sealed class P3EquipmentCatalog
    {
        internal const string ResourceName = "P3EquipmentModules";
        private readonly Dictionary<DefinitionId, P3EquipmentModel> byId = new();
        internal IReadOnlyList<P3EquipmentModel> Models { get; }
        internal P3EquipmentModel Find(DefinitionId id) => byId.TryGetValue(id, out var model) ? model : null;

        [Serializable] private sealed class Document { public Row[] modules; }
        [Serializable] private sealed class Row
        {
            public string id, name, category;
            public Cell[] cells;
            public string[] carriers;
            public int[] rotations;
            public int limit;
            public Effect[] permanent;
            public Neighbor[] local;
            public Condition[] conditions;
        }
        [Serializable] private sealed class Cell { public int x, y; }
        [Serializable] private sealed class Effect
        {
            public string id, stat, kind, family, calibre, mount, model;
            public double value;
        }
        [Serializable] private sealed class Neighbor
        {
            public string id, targetEffect, mode, change;
            public double fraction;
        }
        [Serializable] private sealed class Condition
        {
            public string id, resource, comparison;
            public double threshold, duration, cooldown;
            public Effect[] effects;
        }

        internal P3EquipmentCatalog(CatalogDocument document, P3ModuleCatalog functional, P3FireCatalog weapons)
        {
            var data = document.Read<Document>("limit", "family", "calibre", "mount", "model");
            var models = new List<P3EquipmentModel>();
            foreach (var module in functional.Models)
                Add(P3EquipmentModel.FromFunctional(module));
            Require(ResourceName, "modules", "modules", data.modules.Length != 0, "expected diagnostic equipment models");
            for (int i = 0; i < data.modules.Length; i++)
            {
                var row = data.modules[i];
                int carriers = 0, rotations = 0;
                foreach (string value in row.carriers)
                {
                    int bit = 1 << (int)EnumValue<P3ModuleCarrier>(ResourceName, row.id, "carriers", value);
                    Require(ResourceName, row.id, "carriers", (carriers & bit) == 0, "duplicate class");
                    carriers |= bit;
                }
                foreach (int angle in row.rotations)
                {
                    Require(ResourceName, row.id, "rotations", angle is 0 or 90 or 180 or 270, "invalid angle");
                    int bit = 1 << (angle / 90);
                    Require(ResourceName, row.id, "rotations", (rotations & bit) == 0, "duplicate angle");
                    rotations |= bit;
                }
                try
                {
                    Add(new P3EquipmentModel(Id(ResourceName, row.id, "id", row.id), row.name,
                        EnumValue<P3EquipmentCategory>(ResourceName, row.id, "category", row.category),
                        row.cells.Select(cell => new Vector2Int(cell.x, cell.y)), carriers, rotations,
                        document.HasArrayField("modules", i, "limit") ? row.limit : null,
                        row.permanent.Select(effect => Modifier(row.id, effect, weapons)),
                        row.local.Select(effect => new P3LocalEffect(Id(ResourceName, row.id, "local.id", effect.id),
                            Id(ResourceName, row.id, "local.targetEffect", effect.targetEffect),
                            EnumValue<P3AdjacencyMode>(ResourceName, row.id, "local.mode", effect.mode),
                            EnumValue<P3LocalChange>(ResourceName, row.id, "local.change", effect.change), effect.fraction)),
                        row.conditions.Select(condition => new P3ConditionDefinition(
                            Id(ResourceName, row.id, "conditions.id", condition.id),
                            EnumValue<P3ConditionResource>(ResourceName, row.id, "conditions.resource", condition.resource),
                            EnumValue<P3ConditionOperator>(ResourceName, row.id, "conditions.comparison", condition.comparison),
                            condition.threshold, condition.duration, condition.cooldown,
                            condition.effects.Select(effect => Modifier(row.id, effect, weapons))))));
                }
                catch (ArgumentException error) { throw Error(ResourceName, row.id, "model", error.Message); }
            }
            var effects = new HashSet<DefinitionId>(models.SelectMany(model => model.Permanent
                .Concat(model.Conditions.SelectMany(condition => condition.Effects))).Select(effect => effect.Id));
            effects.UnionWith(models.SelectMany(model => model.Local).Select(effect => effect.Id));
            foreach (var model in models)
                foreach (var local in model.Local)
                    Require(ResourceName, model.Id.Value, "local.targetEffect", effects.Contains(local.TargetEffect),
                        "target modifier is missing from the catalog");
            Models = models.AsReadOnly();

            void Add(P3EquipmentModel model)
            {
                Require(ResourceName, model.Id.Value, "id", byId.TryAdd(model.Id, model), "duplicate model ID");
                models.Add(model);
            }
        }

        private static P3EquipmentEffect Modifier(string row, Effect effect, P3FireCatalog weapons)
        {
            T? Optional<T>(string field, string value) where T : struct, Enum => value == null ? null :
                EnumValue<T>(ResourceName, row, field, value);
            var model = effect.model == null ? (DefinitionId?)null : Id(ResourceName, row, "model", effect.model);
            Require(ResourceName, row, "model", !model.HasValue || weapons.Models.Any(weapon => weapon.Id == model),
                "unknown weapon model");
            var selector = effect.family == null && effect.calibre == null && effect.mount == null && !model.HasValue
                ? null : new P3WeaponSelector(Optional<P3WeaponFamily>("family", effect.family),
                    Optional<InstallationCalibre>("calibre", effect.calibre), Optional<InstallationKind>("mount", effect.mount), model);
            return new P3EquipmentEffect(Id(ResourceName, row, "effect.id", effect.id),
                EnumValue<P3EquipmentStat>(ResourceName, row, "effect.stat", effect.stat),
                EnumValue<P3ModifierKind>(ResourceName, row, "effect.kind", effect.kind), effect.value, selector);
        }
    }
}
