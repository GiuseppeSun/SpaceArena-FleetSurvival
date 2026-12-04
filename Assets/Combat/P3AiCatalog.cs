using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum P3AiBehavior { AttackRun, Positional }
    internal enum P3MainCalibreRule { LargestInstalled }

    internal readonly struct P3AiThresholds
    {
        internal readonly double ShieldExit, ShieldReturn, EnergyExit, EnergyReturn;

        internal P3AiThresholds(double shieldExit, double shieldReturn, double energyExit, double energyReturn)
        {
            ShieldExit = shieldExit;
            ShieldReturn = shieldReturn;
            EnergyExit = energyExit;
            EnergyReturn = energyReturn;
        }

        internal bool IsValid => Pair(ShieldExit, ShieldReturn) && Pair(EnergyExit, EnergyReturn);
        private static bool Pair(double lower, double upper) => lower >= 0 && upper <= 1 && upper > lower;
    }

    internal sealed class P3AiProfile
    {
        internal readonly DefinitionId Id;
        internal readonly P3AiBehavior Behavior;
        internal readonly P3MainCalibreRule CalibreRule;
        internal readonly IReadOnlyList<FleetHullClass> Classes;
        internal readonly IReadOnlyList<P3ModuleCarrier> Priorities;
        internal readonly InstallationCalibre? CalibreOverride;
        internal readonly double RangeFactor, Hysteresis, Concentration, ThreatRadius, MinimumThreatDistance;
        internal readonly double? RangeOverride;
        internal readonly P3AiThresholds Thresholds;
        internal readonly int SearchTicks, ReassessTicks, ThreatCount;
        private readonly int[] priorityRanks = new int[8];

        internal P3AiProfile(DefinitionId id, P3AiBehavior behavior, P3MainCalibreRule calibreRule,
            FleetHullClass[] classes, P3ModuleCarrier[] priorities, InstallationCalibre? calibreOverride,
            double rangeFactor, double? rangeOverride, P3AiThresholds thresholds, int searchTicks,
            int reassessTicks, double hysteresis, double concentration, int threatCount, double threatRadius,
            double minimumThreatDistance)
        {
            void Check(string field, bool ok, string detail) =>
                Require(P3AiCatalog.ResourceName, id.ToString(), field, ok, detail);

            Check("id", id.IsValid, "required");
            Check("behavior", Enum.IsDefined(typeof(P3AiBehavior), behavior), "unknown behavior");
            Check("calibreRule", calibreRule == P3MainCalibreRule.LargestInstalled, "unknown calibre rule");
            Check("classes", classes != null && classes.Length > 0, "required");
            var uniqueClasses = new HashSet<FleetHullClass>();
            foreach (var hullClass in classes)
                Check("classes", Compatible(behavior, hullClass) && uniqueClasses.Add(hullClass),
                    "incompatible or repeated class");
            Check("priorities", priorities != null, "required");
            Array.Fill(priorityRanks, priorities.Length);
            for (int i = 0; i < priorities.Length; i++)
            {
                int category = (int)priorities[i];
                Check("priorities", (uint)category < (uint)priorityRanks.Length &&
                    priorityRanks[category] == priorities.Length, "invalid or repeated category");
                priorityRanks[category] = i;
            }
            Check("calibreOverride", !calibreOverride.HasValue ||
                Enum.IsDefined(typeof(InstallationCalibre), calibreOverride.Value), "unknown calibre");
            Check("rangeFactor", Positive(rangeFactor) && rangeFactor <= double.MaxValue / float.MaxValue,
                "positive factor with a representable derived distance required");
            Check("rangeOverride", !rangeOverride.HasValue || Positive(rangeOverride.Value),
                "positive finite range required");
            Check("thresholds", thresholds.IsValid, "expected 0 <= retreat < return <= 1");
            Check("searchSeconds", searchTicks > 0, "positive finite interval required");
            Check("reassessSeconds", reassessTicks > 0, "positive finite interval required");
            Check("hysteresis", hysteresis >= 0 && hysteresis < 1, "expected a fraction in [0, 1)");
            Check("concentration", Positive(concentration), "positive finite factor required");
            Check("threatCount", threatCount > 0, "positive count required");
            Check("threatRadius", Positive(threatRadius), "positive finite radius required");
            Check("minimumThreatDistance", Positive(minimumThreatDistance) && minimumThreatDistance <= threatRadius,
                "expected positive distance within the threat radius");

            Id = id;
            Behavior = behavior;
            CalibreRule = calibreRule;
            Classes = Array.AsReadOnly((FleetHullClass[])classes.Clone());
            Priorities = Array.AsReadOnly((P3ModuleCarrier[])priorities.Clone());
            CalibreOverride = calibreOverride;
            RangeFactor = rangeFactor;
            RangeOverride = rangeOverride;
            Thresholds = thresholds;
            SearchTicks = searchTicks;
            ReassessTicks = reassessTicks;
            Hysteresis = hysteresis;
            Concentration = concentration;
            ThreatCount = threatCount;
            ThreatRadius = threatRadius;
            MinimumThreatDistance = minimumThreatDistance;
        }

        internal P3AiProfile WithDiagnostics(P3ModuleCarrier[] priorities, InstallationCalibre? calibre,
            double? range, double concentration) =>
            new(Id, Behavior, CalibreRule, Copy(Classes), priorities, calibre, RangeFactor, range, Thresholds,
                SearchTicks, ReassessTicks, Hysteresis, concentration, ThreatCount, ThreatRadius, MinimumThreatDistance);

        internal bool Allows(FleetHullClass hullClass)
        {
            foreach (var allowed in Classes)
                if (allowed == hullClass)
                    return true;
            return false;
        }

        internal int MainPriority(P3ModuleCarrier target, InstallationCalibre? calibre) =>
            Priorities.Count == 0 ? CalibrePriority(target, calibre) : priorityRanks[(int)target];

        internal static int CalibrePriority(P3ModuleCarrier target, InstallationCalibre? calibre) =>
            calibre switch
            {
                InstallationCalibre.S => target is P3ModuleCarrier.F or P3ModuleCarrier.D or P3ModuleCarrier.C ? 0 : 1,
                InstallationCalibre.M => target <= P3ModuleCarrier.U ? 0 : 1,
                InstallationCalibre.L => target is P3ModuleCarrier.U or P3ModuleCarrier.O or P3ModuleCarrier.E ? 0 : 1,
                InstallationCalibre.XL => target is P3ModuleCarrier.E or P3ModuleCarrier.A or P3ModuleCarrier.Base ? 0 : 1,
                _ => 0
            };

        internal static bool Positive(double value) => double.IsFinite(value) && value > 0;

        private static bool Compatible(P3AiBehavior behavior, FleetHullClass hullClass) =>
            behavior == P3AiBehavior.AttackRun
                ? hullClass is FleetHullClass.F or FleetHullClass.D or FleetHullClass.C or FleetHullClass.U
                : hullClass is FleetHullClass.U or FleetHullClass.O or FleetHullClass.E or FleetHullClass.A;

        private static FleetHullClass[] Copy(IReadOnlyList<FleetHullClass> source)
        {
            var result = new FleetHullClass[source.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = source[i];
            return result;
        }
    }

    internal sealed class P3AiCatalog
    {
        internal const string ResourceName = "P3AiProfiles";
        internal readonly IReadOnlyList<P3AiProfile> Profiles;

        [Serializable] private sealed class Document { public Row[] profiles; }

        [Serializable] private sealed class Row
        {
            public string id, behavior, calibreRule, calibreOverride;
            public string[] classes, priorities;
            public double rangeFactor, rangeOverride, searchSeconds, reassessSeconds, hysteresis, concentration;
            public double shieldExit, shieldReturn, energyExit, energyReturn, threatRadius, minimumThreatDistance;
            public int threatCount;
        }

        internal P3AiCatalog(CatalogDocument document)
        {
            var rows = document.Read<Document>("calibreOverride", "rangeOverride").profiles;
            Require(ResourceName, "$", "profiles", rows.Length > 0, "at least one profile required");
            var ids = new HashSet<DefinitionId>();
            var profiles = new P3AiProfile[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var id = Id(ResourceName, row.id, "id", row.id);
                Require(ResourceName, row.id, "id", ids.Add(id), "duplicate ID");
                T Select<T>(string field, string text) where T : struct, Enum =>
                    EnumValue<T>(ResourceName, row.id, field, text);
                int Period(double seconds, string field)
                {
                    double ticks = Math.Ceiling(seconds * (1d / MovementSimulation.StepSeconds));
                    Require(ResourceName, row.id, field, P3AiProfile.Positive(seconds) && ticks <= int.MaxValue,
                        "positive finite interval in the supported tick range required");
                    return Math.Max(1, (int)ticks);
                }
                profiles[i] = new P3AiProfile(id, Select<P3AiBehavior>("behavior", row.behavior),
                    Select<P3MainCalibreRule>("calibreRule", row.calibreRule),
                    Array.ConvertAll(row.classes, value => Select<FleetHullClass>("classes", value)),
                    Array.ConvertAll(row.priorities, value => Select<P3ModuleCarrier>("priorities", value)),
                    document.HasArrayField("profiles", i, "calibreOverride")
                        ? Select<InstallationCalibre>("calibreOverride", row.calibreOverride) : null,
                    row.rangeFactor, document.HasArrayField("profiles", i, "rangeOverride") ? row.rangeOverride : null,
                    new P3AiThresholds(row.shieldExit, row.shieldReturn, row.energyExit, row.energyReturn),
                    Period(row.searchSeconds, "searchSeconds"), Period(row.reassessSeconds, "reassessSeconds"),
                    row.hysteresis, row.concentration, row.threatCount, row.threatRadius, row.minimumThreatDistance);
            }
            Profiles = Array.AsReadOnly(profiles);
        }

        internal P3AiProfile DefaultFor(FleetHullClass hullClass)
        {
            P3AiProfile first = null;
            foreach (var profile in Profiles)
            {
                if (!profile.Allows(hullClass))
                    continue;
                if (hullClass != FleetHullClass.U || profile.Behavior == P3AiBehavior.Positional)
                    return profile;
                first ??= profile;
            }
            return first;
        }
    }
}
