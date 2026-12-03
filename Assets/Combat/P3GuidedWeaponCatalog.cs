using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal sealed class P3GuidedWeaponCatalog
    {
        internal const string ResourceName = "P3GuidedDiagnosticWeapons";
        internal IReadOnlyList<P3WeaponModel> Models { get; }

        [Serializable] private sealed class Document { public Model[] weapons; }

        [Serializable] private sealed class Model
        {
            public string id, name, family, calibre, fuse;
            public bool diagnostic, saveWhenActive;
            public double shotCostMJ, roundsPerMinute;
            public float launchRangeMetres, initialSpeedMps, maxSpeedMps, accelerationMps2, turnRateDegreesPerSecond;
            public float lifetimeSeconds, maxPathMetres, shieldDamageF, hullDamageHP, maxHP;
            public float proximityRadiusMetres, blastRadiusMetres, reacquireHalfAngleDegrees;
        }

        internal P3GuidedWeaponCatalog(CatalogDocument document)
        {
            var fixtures = new P3WeaponModel[2];
            var additions = new List<P3WeaponModel>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in document.Read<Document>().weapons)
            {
                void Field(string field, bool valid, string message) => Require(ResourceName, row.id, field, valid, message);
                void Positive(string field, float value) => Field(field, GuidedParameters.Positive(value),
                    "expected a finite positive value");
                void Nonnegative(string field, float value) => Field(field, float.IsFinite(value) && value >= 0,
                    "expected a finite nonnegative value");

                var id = Id(ResourceName, row.id, "id", row.id);
                var family = EnumValue<GuidedFamily>(ResourceName, row.id, "family", row.family);
                var calibre = EnumValue<InstallationCalibre>(ResourceName, row.id, "calibre", row.calibre);
                var fuse = EnumValue<GuidedFuse>(ResourceName, row.id, "fuse", row.fuse);
                Field("id", ids.Add(row.id), "duplicate model ID");
                Field("name", !string.IsNullOrWhiteSpace(row.name), "expected a display name");
                bool fixture = row.id == "weapon.b6.test." + row.family.ToLowerInvariant();
                if (fixture)
                    Field("diagnostic", row.diagnostic, "expected a diagnostic model for the B6 fixture");
                Field("saveWhenActive", row.saveWhenActive, "active guided ordnance requires saving");
                Field("shotCostMJ", row.shotCostMJ > 0 && double.IsFinite(P3ResourceProfile.ToJoules(row.shotCostMJ)),
                    "expected a positive cost representable in joules");
                Field("roundsPerMinute", row.roundsPerMinute > 0 && double.IsFinite(60 / row.roundsPerMinute / MovementSimulation.StepSeconds),
                    "expected a positive rate representable as a cooldown");
                Positive("launchRangeMetres", row.launchRangeMetres);
                Positive("maxSpeedMps", row.maxSpeedMps);
                Field("initialSpeedMps", row.initialSpeedMps >= 0 && row.initialSpeedMps <= row.maxSpeedMps,
                    "expected a speed between zero and maxSpeedMps");
                Positive("accelerationMps2", row.accelerationMps2);
                Positive("turnRateDegreesPerSecond", row.turnRateDegreesPerSecond);
                Positive("lifetimeSeconds", row.lifetimeSeconds);
                Positive("maxPathMetres", row.maxPathMetres);
                Nonnegative("shieldDamageF", row.shieldDamageF);
                Nonnegative("hullDamageHP", row.hullDamageHP);
                Positive("maxHP", row.maxHP);
                Positive("blastRadiusMetres", row.blastRadiusMetres);
                Field("proximityRadiusMetres", fuse == GuidedFuse.Contact
                    ? row.proximityRadiusMetres == 0 : GuidedParameters.Positive(row.proximityRadiusMetres),
                    "expected zero for Contact and positive for Proximity");
                Field("reacquireHalfAngleDegrees", GuidedParameters.ValidCone(row.reacquireHalfAngleDegrees),
                    "expected a cone half-angle from 0 to 180 degrees");

                var guided = new GuidedParameters(family, fuse, row.initialSpeedMps, row.maxSpeedMps,
                    row.accelerationMps2, row.turnRateDegreesPerSecond, row.lifetimeSeconds, row.maxPathMetres,
                    row.maxHP, row.proximityRadiusMetres, row.blastRadiusMetres, row.reacquireHalfAngleDegrees,
                    row.saveWhenActive);
                var stats = new P3WeaponStats(row.shotCostMJ, row.roundsPerMinute, row.launchRangeMetres,
                    row.initialSpeedMps, row.shieldDamageF, row.hullDamageHP, guided: guided);
                var model = new P3WeaponModel(id, row.name, calibre, stats, diagnostic: row.diagnostic);
                if (fixture)
                    fixtures[(int)family] = model;
                else
                    additions.Add(model);
            }
            Require(ResourceName, "weapons", "family", Array.TrueForAll(fixtures, model => model != null),
                "the required B6 missile and torpedo fixtures are missing");
            additions.InsertRange(0, fixtures);
            Models = additions.AsReadOnly();
        }
    }
}
