using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal sealed class P3FireCatalog
    {
        internal const string ResourceName = "P3FireWeapons";
        internal IReadOnlyList<P3WeaponModel> Models { get; }
        internal IReadOnlyList<P3WeaponModel> B8Models { get; }

        [Serializable] private sealed class Document { public Model[] weapons; }
        [Serializable] private sealed class Model
        {
            public string id, name, family, calibre, mechanism, mode;
            public bool diagnostic, saveWhenActive;
            public double costMJ, cooldownSeconds;
            public float rangeMetres, shieldDamageF, hullDamageHP, spreadDegrees;
            public Ordinary ordinary;
            public Timed timed;
            public Burst burst;
            public Sequential sequential;
        }
        [Serializable] private sealed class Ordinary { public float speedMps; }
        [Serializable] private sealed class Timed { public double durationSeconds; }
        [Serializable] private sealed class Burst { public int shots; public double intervalSeconds; }
        [Serializable] private sealed class Sequential { public double barrelIntervalSeconds; }

        internal P3FireCatalog(CatalogDocument document, IReadOnlyList<P3WeaponModel> ordinary,
            IReadOnlyList<P3WeaponModel> guided)
        {
            var ids = new HashSet<DefinitionId>();
            var models = new List<P3WeaponModel>();
            void Add(P3WeaponModel model)
            {
                Require(ResourceName, model.Id.Value, "id", ids.Add(model.Id), "duplicate model ID");
                models.Add(model);
            }
            foreach (var model in ordinary) Add(model);
            foreach (var model in guided) Add(model);
            var additions = new List<P3WeaponModel>();
            var rows = document.Read<Document>("ordinary", "timed", "burst", "sequential").weapons;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                void Field(string field, bool valid, string message) => Require(ResourceName, row.id, field, valid, message);
                bool Has(string field) => document.HasArrayField("weapons", i, field);
                var id = Id(ResourceName, row.id, "id", row.id);
                var calibre = EnumValue<InstallationCalibre>(ResourceName, row.id, "calibre", row.calibre);
                var family = EnumValue<P3WeaponFamily>(ResourceName, row.id, "family", row.family);
                var mechanism = EnumValue<P3WeaponMechanism>(ResourceName, row.id, "mechanism", row.mechanism);
                var mode = EnumValue<P3FireMode>(ResourceName, row.id, "mode", row.mode);
                bool beam = family == P3WeaponFamily.Beam;
                Field("name", !string.IsNullOrWhiteSpace(row.name), "expected a display name");
                Field("mechanism", beam ? mechanism == P3WeaponMechanism.Beam :
                    (family is P3WeaponFamily.Energy or P3WeaponFamily.Ballistic) &&
                    mechanism == P3WeaponMechanism.Ordinary, "family and mechanism are incompatible for this catalog");
                Field("ordinary", Has("ordinary") == !beam, "required only for ordinary weapons");
                Field("timed", Has("timed") == (mode is P3FireMode.Continuous or P3FireMode.Charged),
                    "required only for continuous or charged modes");
                Field("burst", Has("burst") == (mode == P3FireMode.Burst), "required only for burst mode");
                bool sequential = Has("sequential");
                Field("sequential", !sequential || !beam && mode == P3FireMode.Single,
                    "sequential barrels require ordinary single fire");
                var pattern = new P3FirePattern(mode, row.cooldownSeconds, row.timed?.durationSeconds ?? 0,
                    row.burst?.shots ?? 0, row.burst?.intervalSeconds ?? 0,
                    sequential ? P3BarrelSequence.Sequential : P3BarrelSequence.Synchronous,
                    sequential ? row.sequential.barrelIntervalSeconds : 0);
                Field("mode", beam == pattern.IsBeam && pattern.IsValid, "invalid mode, duration, count or interval");
                var stats = new P3WeaponStats(row.costMJ, 0, row.rangeMetres, row.ordinary?.speedMps ?? 0,
                    row.shieldDamageF, row.hullDamageHP, row.spreadDegrees, pattern: pattern);
                Field("stats", stats.IsValid, "invalid cost, range, speed, damage or spread");
                var model = new P3WeaponModel(id, row.name, calibre, stats, family, row.diagnostic, row.saveWhenActive);
                Add(model);
                additions.Add(model);
            }
            foreach (P3WeaponFamily family in Enum.GetValues(typeof(P3WeaponFamily)))
                Require(ResourceName, "$", "family", models.Exists(model => model.Family == family),
                    $"missing weapon family {family}");
            Models = models.AsReadOnly();
            B8Models = additions.AsReadOnly();
        }
    }
}
