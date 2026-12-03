using System;
using System.Collections.Generic;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal readonly struct P3EquipmentStatRule
    {
        internal readonly string Unit;
        internal readonly double Min, Max;

        internal P3EquipmentStatRule(string unit, double min, double max) { Unit = unit; Min = min; Max = max; }
    }

    internal static class P3EquipmentStats
    {
        private const double SiMaximum = float.MaxValue / 1_000_000d * (1 - 1e-7);
        private const double MotionMaximum = 1e12;
        private const double MotionMinimum = 1e-6;
        private const double MaximumDuration = int.MaxValue * 0.02;
        private const int FirstWeapon = (int)P3EquipmentStat.WeaponShieldDamage;
        private const int Count = (int)P3EquipmentStat.WeaponSpread + 1;

        internal static P3EquipmentStatRule Rule(P3EquipmentStat stat) => stat switch
        {
            P3EquipmentStat.Hull => new("HP", 1e-6, float.MaxValue),
            P3EquipmentStat.Shield => new("F", 0, float.MaxValue),
            P3EquipmentStat.ShieldRecovery => new("F/s", 0, float.MaxValue),
            P3EquipmentStat.ShieldDelay => new("s", 0, MaximumDuration),
            P3EquipmentStat.EnergyCapacity => new("MJ", 0, SiMaximum),
            P3EquipmentStat.EnergyGeneration => new("MW", 0, SiMaximum),
            P3EquipmentStat.ForwardSpeed or P3EquipmentStat.LateralSpeed or P3EquipmentStat.ReverseSpeed =>
                new("m/s", MotionMinimum, MotionMaximum),
            P3EquipmentStat.Acceleration => new("m/s²", MotionMinimum, MotionMaximum),
            P3EquipmentStat.TurnRate => new("rad/s", MotionMinimum, MotionMaximum),
            P3EquipmentStat.WeaponShieldDamage => new("F or F/s", 0, float.MaxValue),
            P3EquipmentStat.WeaponHullDamage => new("HP or HP/s", 0, float.MaxValue),
            P3EquipmentStat.WeaponRange => new("m", 1e-6, MotionMaximum),
            P3EquipmentStat.WeaponRate => new("1/min", 60 / MaximumDuration, 1e9),
            P3EquipmentStat.WeaponCost => new("MJ", 1e-9, SiMaximum),
            P3EquipmentStat.BeamPower => new("MW", 1e-9, SiMaximum),
            P3EquipmentStat.WeaponSpread => new("°", 0, 180),
            _ => throw new ArgumentOutOfRangeException(nameof(stat))
        };

        internal static bool Valid(P3EquipmentEffect effect) => effect.Id.IsValid && double.IsFinite(effect.Value) &&
            (uint)effect.Stat < Count && effect.Kind is P3ModifierKind.Absolute or P3ModifierKind.Relative &&
            (effect.Selector == null || (int)effect.Stat >= FirstWeapon &&
             (!effect.Selector.Family.HasValue || Enum.IsDefined(typeof(P3WeaponFamily), effect.Selector.Family.Value)) &&
             (!effect.Selector.Calibre.HasValue || P3WeaponModel.KnownCalibre(effect.Selector.Calibre.Value)) &&
             (!effect.Selector.Mount.HasValue || Enum.IsDefined(typeof(InstallationKind), effect.Selector.Mount.Value)) &&
             (!effect.Selector.Model.HasValue || effect.Selector.Model.Value.IsValid));

        private sealed class Totals
        {
            private readonly double[] absolute = new double[Count], relative = new double[Count];

            internal Totals(IReadOnlyList<P3ResolvedEffect> effects, P3WeaponModel model = null,
                InstallationKind mount = default, bool continuous = false)
            {
                foreach (var effect in effects)
                {
                    int stat = (int)effect.Original.Stat;
                    if (model == null ? stat >= FirstWeapon : stat < FirstWeapon ||
                            effect.Original.Selector?.Matches(model, mount) == false ||
                            (continuous ? effect.Original.Stat == P3EquipmentStat.WeaponCost : effect.Original.Stat == P3EquipmentStat.BeamPower) ||
                            model.Mechanism == P3WeaponMechanism.Guided && effect.Original.Stat == P3EquipmentStat.WeaponSpread)
                        continue;
                    var values = effect.Original.Kind == P3ModifierKind.Absolute ? absolute : relative;
                    values[stat] += effect.Value;
                    if (!double.IsFinite(values[stat]))
                        throw new ArithmeticException("The modifier sum is not finite.");
                }
            }

            internal bool Changes(P3EquipmentStat stat) => absolute[(int)stat] != 0 || relative[(int)stat] != 0;

            internal double Apply(P3EquipmentStat stat, double baseline, double scale = 1)
            {
                if (!Changes(stat))
                    return baseline;
                var rule = Rule(stat);
                double raw = (baseline + absolute[(int)stat]) * (1 + relative[(int)stat]);
                double maximum = rule.Max / scale;
                if (!double.IsFinite(raw) || maximum < rule.Min)
                    throw new ArithmeticException($"{stat} is not finite.");
                return Math.Clamp(raw, rule.Min, maximum);
            }
        }

        internal static ShipStats Ship(in ShipStats baseline, IReadOnlyList<P3ResolvedEffect> effects)
        {
            if (effects.Count == 0)
                return baseline;
            var totals = new Totals(effects);
            float Stat(P3EquipmentStat stat, float value) => (float)totals.Apply(stat, value);
            var original = baseline.P3Resources;
            var resources = new P3ResourceProfile(Stat(P3EquipmentStat.Hull, original.MaxHullHP),
                Stat(P3EquipmentStat.Shield, original.MaxShieldF), Stat(P3EquipmentStat.ShieldRecovery, original.ShieldRecoveryFPerSecond),
                Stat(P3EquipmentStat.ShieldDelay, original.ShieldRecoveryDelaySeconds),
                Stat(P3EquipmentStat.EnergyCapacity, original.MaxWeaponEnergyMJ), Stat(P3EquipmentStat.EnergyGeneration, original.GeneratorPowerMW));
            var motion = baseline.Motion;
            if (motion.Flight is HullFlightProfile flight && (totals.Changes(P3EquipmentStat.ForwardSpeed) ||
                totals.Changes(P3EquipmentStat.LateralSpeed) || totals.Changes(P3EquipmentStat.ReverseSpeed) ||
                totals.Changes(P3EquipmentStat.Acceleration) || totals.Changes(P3EquipmentStat.TurnRate)))
            {
                float forward = Stat(P3EquipmentStat.ForwardSpeed, flight.ForwardSpeed);
                float lateral = Stat(P3EquipmentStat.LateralSpeed, flight.LateralSpeed);
                float reverse = Stat(P3EquipmentStat.ReverseSpeed, flight.ReverseSpeed);
                float acceleration = Stat(P3EquipmentStat.Acceleration, flight.ForwardAcceleration);
                float turnRate = Stat(P3EquipmentStat.TurnRate, flight.MaxAngularSpeed);
                motion = new HullMotion(flight.WithDynamics(forward, lateral, reverse, acceleration, turnRate));
                if (!float.IsFinite(motion.ForwardThrust) || !float.IsFinite(motion.AngularAcceleration))
                    throw new ArithmeticException("Motion profile is outside the physics representation.");
            }
            return new ShipStats(motion, resources);
        }

        internal static P3WeaponStats Weapon(P3WeaponModel model, InstallationKind mount, in P3WeaponStats baseline,
            IReadOnlyList<P3ResolvedEffect> effects)
        {
            if (effects.Count == 0)
                return baseline;
            bool continuous = baseline.Pattern?.Mode == P3FireMode.Continuous;
            var totals = new Totals(effects, model, mount, continuous);
            double durationScale = continuous ? Math.Max(1, baseline.Pattern.Value.DurationSeconds) : 1;
            var pattern = baseline.Pattern;
            double rate = baseline.RoundsPerMinute;
            if (!pattern.HasValue)
                rate = totals.Apply(P3EquipmentStat.WeaponRate, rate);
            else if (totals.Changes(P3EquipmentStat.WeaponRate))
            {
                var old = pattern.Value;
                double cooldown = 60 / totals.Apply(P3EquipmentStat.WeaponRate, 60 / old.CooldownSeconds);
                pattern = new P3FirePattern(old.Mode, cooldown, old.DurationSeconds, old.Shots, old.ShotIntervalSeconds,
                    old.Sequence, old.BarrelIntervalSeconds);
            }
            var result = new P3WeaponStats(totals.Apply(continuous ? P3EquipmentStat.BeamPower : P3EquipmentStat.WeaponCost,
                    baseline.ShotCostMJ, durationScale), rate,
                (float)totals.Apply(P3EquipmentStat.WeaponRange, baseline.RangeMetres), baseline.SpeedMetresPerSecond,
                (float)totals.Apply(P3EquipmentStat.WeaponShieldDamage, baseline.ShieldDamageF, durationScale),
                (float)totals.Apply(P3EquipmentStat.WeaponHullDamage, baseline.HullDamageHP, durationScale),
                baseline.Guided.HasValue ? baseline.SpreadDegrees : (float)totals.Apply(P3EquipmentStat.WeaponSpread, baseline.SpreadDegrees),
                baseline.Guided, pattern);
            if (!result.IsValid)
                throw new ArithmeticException("Effective weapon statistics are invalid.");
            return result;
        }
    }
}
