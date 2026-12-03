using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum P3ModuleKind { PointDefense, Repair }
    internal enum P3ModuleCarrier { F, D, C, U, O, E, A, Base }

    internal readonly struct P3ModuleStats
    {
        internal readonly float Radius, Damage;
        internal readonly int MaxCharges;
        internal readonly double RechargeSeconds, RepairPerSecond;
        internal readonly Vector3 LocalPoint;

        internal P3ModuleStats(float radius, Vector3 localPoint, float damage = 0, int maxCharges = 0,
            double rechargeSeconds = 0, double repairPerSecond = 0)
        {
            Radius = radius;
            LocalPoint = localPoint;
            Damage = damage;
            MaxCharges = maxCharges;
            RechargeSeconds = rechargeSeconds;
            RepairPerSecond = repairPerSecond;
        }

        internal static bool Positive(double value) => value > 0 && double.IsFinite(value);
        internal static bool ValidPoint(Vector3 point) =>
            Mathf.Abs(point.x) <= 25000 && Mathf.Abs(point.y) <= 25000 && Mathf.Abs(point.z) <= 25000;

        internal bool IsValid(P3ModuleKind kind) => Positive(Radius) && ValidPoint(LocalPoint) &&
            (kind == P3ModuleKind.PointDefense
                ? Positive(Damage) && MaxCharges > 0 && Positive(RechargeSeconds) && RepairPerSecond == 0
                : kind == P3ModuleKind.Repair && Damage == 0 && MaxCharges == 0 && RechargeSeconds == 0 &&
                  Positive(RepairPerSecond * P3FunctionalModules.SecondsPerTick));
    }

    internal sealed class P3ModuleModel
    {
        internal DefinitionId Id { get; }
        internal string Name { get; }
        internal P3ModuleKind Kind { get; }
        internal int Size { get; }
        internal bool Diagnostic { get; }
        internal P3ModuleStats Stats { get; }
        private readonly int compatible;

        internal P3ModuleModel(DefinitionId id, string name, P3ModuleKind kind, int size, bool diagnostic,
            int compatible, in P3ModuleStats stats)
        {
            Id = id;
            Name = name;
            Kind = kind;
            Size = size;
            Diagnostic = diagnostic;
            this.compatible = compatible;
            Stats = stats;
        }

        internal bool Allows(P3ModuleCarrier carrier) => (compatible & (1 << (int)carrier)) != 0;
        internal P3ModuleModel WithDiagnosticStats(in P3ModuleStats stats) =>
            Diagnostic && stats.IsValid(Kind) ? new(Id, Name, Kind, Size, true, compatible, stats) : null;
    }

    internal sealed class P3ModuleCatalog
    {
        internal const string ResourceName = "P3DiagnosticModules";
        internal IReadOnlyList<P3ModuleModel> Models { get; }
        private readonly Dictionary<DefinitionId, P3ModuleModel> byId = new();
        internal P3ModuleModel Find(DefinitionId id) => byId.TryGetValue(id, out var model) ? model : null;

        [Serializable] private sealed class Document
        {
            public PointDefenseRow[] pointDefense;
            public RepairRow[] repair;
        }

        [Serializable] private class CommonRow
        {
            public string id, name, type;
            public string[] carriers;
            public int size;
            public bool diagnostic;
            public float radiusMetres;
            public float[] localPoint;
        }

        [Serializable] private sealed class PointDefenseRow : CommonRow
        {
            public float damageHP;
            public int maxCharges;
            public double rechargeSeconds;
        }

        [Serializable] private sealed class RepairRow : CommonRow { public double repairHPPerSecond; }

        internal P3ModuleCatalog(CatalogDocument document)
        {
            var source = document.Read<Document>();
            var models = new List<P3ModuleModel>(4);
            foreach (var row in source.pointDefense)
            {
                Field(row, "damageHP", P3ModuleStats.Positive(row.damageHP), "expected finite positive damage");
                Field(row, "maxCharges", row.maxCharges > 0, "expected a positive integer");
                Field(row, "rechargeSeconds", P3ModuleStats.Positive(row.rechargeSeconds), "expected a finite positive interval");
                var stats = new P3ModuleStats(row.radiusMetres, ReadPoint(row), row.damageHP, row.maxCharges,
                    row.rechargeSeconds);
                models.Add(Add(row, P3ModuleKind.PointDefense, stats));
            }
            foreach (var row in source.repair)
            {
                Field(row, "repairHPPerSecond", P3ModuleStats.Positive(row.repairHPPerSecond *
                    P3FunctionalModules.SecondsPerTick), "expected a finite positive amount per working tick");
                var stats = new P3ModuleStats(row.radiusMetres, ReadPoint(row), repairPerSecond: row.repairHPPerSecond);
                models.Add(Add(row, P3ModuleKind.Repair, stats));
            }

            foreach (string key in new[] { "pd.1x1", "pd.2x2", "pd.3x3", "repair" })
            {
                string id = "module.b7.test." + key;
                Require(ResourceName, id, "id", byId.ContainsKey(new DefinitionId(id)), "required diagnostic model missing");
            }
            Models = models.AsReadOnly();
        }

        private P3ModuleModel Add(CommonRow row, P3ModuleKind kind, in P3ModuleStats stats)
        {
            var id = Id(ResourceName, row.id, "id", row.id);
            Field(row, "type", EnumValue<P3ModuleKind>(ResourceName, row.id, "type", row.type) == kind,
                "type does not match its catalog collection");
            bool defense = kind == P3ModuleKind.PointDefense;
            Field(row, "size", defense ? row.size is >= 1 and <= 3 : row.size == 2, "invalid diagnostic size");
            Field(row, "id", row.id == (defense ? $"module.b7.test.pd.{row.size}x{row.size}" : "module.b7.test.repair"),
                "unexpected diagnostic model ID");
            Field(row, "name", !string.IsNullOrWhiteSpace(row.name), "display name is empty");
            Field(row, "diagnostic", row.diagnostic, "expected a diagnostic model");
            Field(row, "radiusMetres", P3ModuleStats.Positive(row.radiusMetres), "expected a finite positive radius");
            int mask = 0;
            foreach (string value in row.carriers)
            {
                int flag = 1 << (int)EnumValue<P3ModuleCarrier>(ResourceName, row.id, "carriers", value);
                Field(row, "carriers", (mask & flag) == 0, "duplicate carrier class");
                mask |= flag;
            }
            var first = defense ? row.size switch
            {
                1 => P3ModuleCarrier.D,
                2 => P3ModuleCarrier.C,
                _ => P3ModuleCarrier.O
            } : P3ModuleCarrier.U;
            int expected = ((1 << ((int)P3ModuleCarrier.Base + 1)) - 1) & ~((1 << (int)first) - 1);
            Field(row, "carriers", mask == expected, "compatibility differs from the approved hull matrix");
            var model = new P3ModuleModel(id, row.name, kind, row.size, row.diagnostic, mask, stats);
            Field(row, "id", byId.TryAdd(id, model), "duplicate model ID");
            return model;
        }

        private static Vector3 ReadPoint(CommonRow row)
        {
            Field(row, "localPoint", row.localPoint.Length == 3, "expected three components in X, Y, Z order");
            var point = new Vector3(row.localPoint[0], row.localPoint[1], row.localPoint[2]);
            Field(row, "localPoint", P3ModuleStats.ValidPoint(point), "expected finite local offsets within the arena scale");
            return point;
        }

        private static void Field(CommonRow row, string field, bool valid, string message) =>
            Require(ResourceName, row.id, field, valid, message);
    }
}
