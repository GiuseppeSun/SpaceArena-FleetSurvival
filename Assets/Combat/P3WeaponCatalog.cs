using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using FleetSurvival.Ballistics;
using FleetSurvival.Movement;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    [Flags]
    internal enum P3TargetClasses { F = 1, D = 2, C = 4, U = 8, O = 16, E = 32, A = 64, Base = 128 }

    internal enum P3WeaponFamily { Energy, Ballistic, Missile, Torpedo, Beam }
    internal enum P3WeaponMechanism { Ordinary, Guided, Beam }
    internal enum P3FireMode { Single, Pulse, Continuous, Charged, Burst }
    internal enum P3BarrelSequence { Synchronous, Sequential }

    internal readonly struct P3FirePattern
    {
        internal readonly P3FireMode Mode;
        internal readonly double CooldownSeconds, DurationSeconds, ShotIntervalSeconds, BarrelIntervalSeconds;
        internal readonly int Shots;
        internal readonly P3BarrelSequence Sequence;

        internal P3FirePattern(P3FireMode mode, double cooldownSeconds, double durationSeconds = 0, int shots = 0,
            double shotIntervalSeconds = 0, P3BarrelSequence sequence = P3BarrelSequence.Synchronous,
            double barrelIntervalSeconds = 0)
        {
            Mode = mode;
            CooldownSeconds = cooldownSeconds;
            DurationSeconds = durationSeconds;
            Shots = shots;
            ShotIntervalSeconds = shotIntervalSeconds;
            Sequence = sequence;
            BarrelIntervalSeconds = barrelIntervalSeconds;
        }

        internal bool IsBeam => Mode is P3FireMode.Pulse or P3FireMode.Continuous or P3FireMode.Charged;

        internal bool IsValid => Time(CooldownSeconds) &&
            (Mode is P3FireMode.Continuous or P3FireMode.Charged ? Time(DurationSeconds) : DurationSeconds == 0) &&
            (Mode == P3FireMode.Burst ? Shots > 0 && Time(ShotIntervalSeconds) &&
                Time((Shots - 1d) * ShotIntervalSeconds + CooldownSeconds) : Shots == 0 && ShotIntervalSeconds == 0) &&
            (Sequence == P3BarrelSequence.Sequential ? Mode == P3FireMode.Single && Time(BarrelIntervalSeconds) :
                Sequence == P3BarrelSequence.Synchronous && BarrelIntervalSeconds == 0) &&
            Mode is >= P3FireMode.Single and <= P3FireMode.Burst;

        private static bool Time(double value) => double.IsFinite(value / MovementSimulation.StepSeconds) && value > 0;
    }

    internal readonly struct P3WeaponStats
    {
        internal readonly double ShotCostMJ, RoundsPerMinute;
        internal readonly float RangeMetres, SpeedMetresPerSecond, ShieldDamageF, HullDamageHP, SpreadDegrees;
        internal readonly GuidedParameters? Guided;
        internal readonly P3FirePattern? Pattern;

        internal P3WeaponStats(double shotCostMJ, double roundsPerMinute, float rangeMetres,
            float speedMetresPerSecond, float shieldDamageF, float hullDamageHP, float spreadDegrees = 0,
            GuidedParameters? guided = null, P3FirePattern? pattern = null)
        {
            ShotCostMJ = shotCostMJ;
            RoundsPerMinute = roundsPerMinute;
            RangeMetres = rangeMetres;
            SpeedMetresPerSecond = speedMetresPerSecond;
            ShieldDamageF = shieldDamageF;
            HullDamageHP = hullDamageHP;
            SpreadDegrees = spreadDegrees;
            Guided = guided;
            Pattern = pattern;
        }

        internal bool IsValid => Positive(ShotCostMJ) && Positive(P3ResourceProfile.ToJoules(ShotCostMJ)) &&
            (Pattern is { } pattern ? pattern.IsValid && !Guided.HasValue && RoundsPerMinute == 0 &&
                (pattern.Mode != P3FireMode.Continuous ||
                    Positive(P3ResourceProfile.ToJoules(ShotCostMJ * Math.Min(pattern.DurationSeconds, 0.1))) &&
                    Positive(P3ResourceProfile.ToJoules(ShotCostMJ * pattern.DurationSeconds)) &&
                    float.IsFinite((float)(ShieldDamageF * pattern.DurationSeconds)) &&
                    float.IsFinite((float)(HullDamageHP * pattern.DurationSeconds))) :
                Positive(RoundsPerMinute) && Positive(60d / RoundsPerMinute / MovementSimulation.StepSeconds)) &&
            Positive(RangeMetres) && (Guided is { } guided
                ? guided.IsValid && guided.InitialSpeed == SpeedMetresPerSecond && SpreadDegrees == 0
                : Pattern?.IsBeam == true ? SpeedMetresPerSecond == 0 : Positive(SpeedMetresPerSecond)) &&
            Nonnegative(ShieldDamageF) && Nonnegative(HullDamageHP) && ValidSpread(SpreadDegrees);

        internal bool Matches(P3WeaponStats other) =>
            ShotCostMJ == other.ShotCostMJ && RoundsPerMinute == other.RoundsPerMinute &&
            RangeMetres == other.RangeMetres && SpeedMetresPerSecond == other.SpeedMetresPerSecond &&
            ShieldDamageF == other.ShieldDamageF && HullDamageHP == other.HullDamageHP &&
            SpreadDegrees == other.SpreadDegrees && Nullable.Equals(Guided, other.Guided) &&
            Nullable.Equals(Pattern, other.Pattern);

        private static bool Positive(double value) => double.IsFinite(value) && value > 0;
        private static bool Nonnegative(float value) => float.IsFinite(value) && value >= 0;
        internal static bool ValidSpread(float value) => float.IsFinite(value) && value is >= 0 and <= 180;
    }

    internal sealed class P3WeaponModel
    {
        internal DefinitionId Id { get; }
        internal string Name { get; }
        internal InstallationCalibre Calibre { get; }
        internal P3WeaponStats BaseStats { get; }
        internal P3WeaponFamily Family { get; }
        internal bool Diagnostic { get; }
        internal bool SaveWhenActive { get; }
        internal P3WeaponMechanism Mechanism => BaseStats.Pattern?.IsBeam == true ? P3WeaponMechanism.Beam :
            BaseStats.Guided.HasValue ? P3WeaponMechanism.Guided : P3WeaponMechanism.Ordinary;
        internal P3TargetClasses Preferences => BaseStats.Guided?.Family switch
        {
            GuidedFamily.Missile => P3TargetClasses.F | P3TargetClasses.D | P3TargetClasses.C | P3TargetClasses.U,
            GuidedFamily.Torpedo => P3TargetClasses.U | P3TargetClasses.O | P3TargetClasses.E | P3TargetClasses.A | P3TargetClasses.Base,
            _ => CalibrePreferences
        };

        private P3TargetClasses CalibrePreferences => Calibre switch
        {
            InstallationCalibre.S => P3TargetClasses.F | P3TargetClasses.D | P3TargetClasses.C,
            InstallationCalibre.M => P3TargetClasses.F | P3TargetClasses.D | P3TargetClasses.C | P3TargetClasses.U,
            InstallationCalibre.L => P3TargetClasses.U | P3TargetClasses.O | P3TargetClasses.E,
            InstallationCalibre.XL => P3TargetClasses.E | P3TargetClasses.A | P3TargetClasses.Base,
            _ => 0
        };

        internal P3WeaponModel(DefinitionId id, string name, InstallationCalibre calibre, P3WeaponStats stats,
            P3WeaponFamily? family = null, bool diagnostic = true, bool saveWhenActive = true)
        {
            if (!id.IsValid || string.IsNullOrWhiteSpace(name) || !KnownCalibre(calibre) || !stats.IsValid)
                throw new ArgumentException("Invalid P3 weapon model.");
            Id = id;
            Name = name;
            Calibre = calibre;
            BaseStats = stats;
            Family = family ?? (stats.Guided?.Family switch
            {
                GuidedFamily.Missile => P3WeaponFamily.Missile,
                GuidedFamily.Torpedo => P3WeaponFamily.Torpedo,
                _ => stats.Pattern?.IsBeam == true ? P3WeaponFamily.Beam : P3WeaponFamily.Energy
            });
            Diagnostic = diagnostic;
            SaveWhenActive = stats.Guided.HasValue || saveWhenActive;
            if (!(Family switch
            {
                P3WeaponFamily.Energy or P3WeaponFamily.Ballistic => Mechanism == P3WeaponMechanism.Ordinary,
                P3WeaponFamily.Missile => stats.Guided?.Family == GuidedFamily.Missile,
                P3WeaponFamily.Torpedo => stats.Guided?.Family == GuidedFamily.Torpedo,
                P3WeaponFamily.Beam => Mechanism == P3WeaponMechanism.Beam,
                _ => false
            }))
                throw new ArgumentException("Incompatible P3 weapon family and mechanism.");
        }

        internal static bool KnownCalibre(InstallationCalibre calibre) =>
            calibre is >= InstallationCalibre.S and <= InstallationCalibre.XL;

        internal static bool Fits(InstallationCalibre weapon, InstallationCalibre mount) =>
            KnownCalibre(weapon) && KnownCalibre(mount) && weapon <= mount;
    }

    internal sealed class P3DiagnosticWeaponCatalog
    {
        internal const string ResourceName = "P3DiagnosticWeapons";
        internal IReadOnlyList<P3WeaponModel> Models { get; }

        [Serializable] private sealed class Document { public Model[] weapons; }
        [Serializable] private sealed class Model
        {
            public string id, name, calibre;
            public bool diagnostic, saveWhenActive;
            public double shotCostMJ, roundsPerMinute;
            public float rangeMetres, speedMetresPerSecond, shieldDamageF, hullDamageHP, spreadDegrees;
        }

        internal P3DiagnosticWeaponCatalog(CatalogDocument document)
        {
            var models = new P3WeaponModel[4];
            foreach (var row in document.Read<Document>().weapons)
            {
                var calibre = EnumValue<InstallationCalibre>(ResourceName, row.id, "calibre", row.calibre);
                var id = Id(ResourceName, row.id, "id", row.id);
                var stats = new P3WeaponStats(row.shotCostMJ, row.roundsPerMinute, row.rangeMetres,
                    row.speedMetresPerSecond, row.shieldDamageF, row.hullDamageHP, row.spreadDegrees);
                Require(ResourceName, row.id, "diagnostic", row.diagnostic, "expected a diagnostic model");
                Require(ResourceName, row.id, "id", row.id == "weapon.b4.test." + row.calibre.ToLowerInvariant(),
                    "unexpected diagnostic model ID");
                Require(ResourceName, row.id, "name", row.name == "B4 Test " + row.calibre,
                    "unexpected diagnostic display name");
                Require(ResourceName, row.id, "spreadDegrees", P3WeaponStats.ValidSpread(row.spreadDegrees),
                    "expected a finite cone half-angle from 0 to 180 degrees");
                Require(ResourceName, row.id, "stats", stats.IsValid && row.shieldDamageF > 0 && row.hullDamageHP > 0,
                    "expected strictly positive diagnostic stats in P3 units");
                Require(ResourceName, row.id, "calibre", models[(int)calibre] == null, "duplicate calibre");
                models[(int)calibre] = new P3WeaponModel(id, row.name, calibre, stats, saveWhenActive: row.saveWhenActive);
            }
            Require(ResourceName, "weapons", "calibre", Array.TrueForAll(models, model => model != null),
                "expected one model per physical calibre");
            Models = Array.AsReadOnly(models);
        }
    }
}
