using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal sealed record RatingProfile(string Version, double Fire = 29, double Defense = 40,
        double Motion = 20, double Interception = 12, double Repair = 15, double PeakShare = .25,
        double Horizon = 30, double Range = 2000, double Speed = 900, double Spread = 3,
        double ShieldRate = 500, double HullRate = 300, double Gap = 6, double ThreatHP = 100,
        double AllyAvailability = .5, double Trigger = .7)
    {
        internal static readonly RatingProfile Default = new("D1-PROVISIONAL-1");

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(Version) || PeakShare > 1 || AllyAvailability > 1 || Trigger > 1 ||
                new[] { Fire, Defense, Motion, Interception, Repair, PeakShare, Horizon, Range, Speed,
                    Spread, ShieldRate, HullRate, Gap, ThreatHP, AllyAvailability, Trigger }
                    .Any(x => !double.IsFinite(x) || x <= 0))
                throw new ArgumentException("Invalid D1 profile");
        }
    }

    internal sealed record RatingGun(HullInstallation Mount, P3WeaponModel Model, P3WeaponStats Stats, int Count)
    {
        internal P3WeaponStats Baseline { get; init; } = Stats;
    }

    internal sealed record RatingInput(string Preset, ShipStats Ship, IReadOnlyList<RatingGun> Guns,
        IReadOnlyList<P3ModuleModel> Modules, P3EquipmentState Equipment = null);

    internal sealed record RatingResult(string Version, string Preset, double Peak, double Sustained,
        double Fire, double Defense, double Motion, double PD, double Repair, double Special)
    {
        internal double ShieldDps { get; init; }
        internal double HullDps { get; init; }
        internal double PowerDemand { get; init; }
        internal double Support => PD + Repair;
        internal double Total => Fire + Defense + Motion + Support + Special;
        internal FrozenRating Freeze() => new(Version, Preset, Total);
    }

    internal sealed class FrozenRating
    {
        internal string Version { get; }
        internal string Preset { get; }
        internal double Value { get; }
        internal decimal Units { get; }

        internal FrozenRating(string version, string preset, double value)
        {
            if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(preset) ||
                !double.IsFinite(value) || value <= 0) throw new ArgumentException("Invalid manifest entry");
            Version = version;
            Preset = preset;
            Value = value;
            Units = decimal.Round(checked((decimal)value), 0, MidpointRounding.AwayFromZero);
            if (Units == 0) throw new ArithmeticException("BR below settlement precision");
        }

        internal static (decimal spent, decimal completion) Settle(decimal budget, IEnumerable<FrozenRating> entries)
        {
            if (budget < 0 || decimal.Truncate(budget) != budget) throw new ArgumentOutOfRangeException(nameof(budget));
            decimal spent = 0;
            foreach (var entry in entries)
            {
                spent += entry.Units;
                if (spent > budget) throw new InvalidOperationException("Insufficient wave budget");
            }
            return (spent, decimal.Round(spent / 5m, 0, MidpointRounding.AwayFromZero));
        }
    }

    internal sealed class P3Rating
    {
        private readonly RatingProfile p;
        internal P3Rating(RatingProfile profile)
        {
            p = profile ?? throw new ArgumentNullException(nameof(profile));
            p.Validate();
        }

        internal static RatingInput Reference(FleetHull hull)
        {
            var catalog = SurvivalCatalog.Stock;
            var guns = hull.Installations.Select(m =>
            {
                var model = m.Calibre switch
                {
                    InstallationCalibre.S => catalog.P3Weapons.B8Models[1],
                    InstallationCalibre.M => catalog.GuidedWeapons.Models[0],
                    InstallationCalibre.L => catalog.GuidedWeapons.Models[1],
                    _ => catalog.DiagnosticWeapons.Models[(int)m.Calibre]
                };
                if (model.Calibre != m.Calibre) throw new ArgumentException("Reference calibre mismatch");
                return new RatingGun(m, model, model.BaseStats, 1);
            }).ToArray();
            return new RatingInput(hull.Configuration.Hull.Id.ToString(), ShipStats.Calculate(hull.Configuration),
                guns, Array.Empty<P3ModuleModel>());
        }

        internal RatingResult Calculate(RatingInput input)
        {
            if (string.IsNullOrWhiteSpace(input.Preset)) throw new ArgumentException("Missing preset");
            var result = Components(input);
            var state = input.Equipment;
            if (state == null || state.Conditions.Count == 0) return result;
            var effects = state.Grid.Permanent.ToList();
            foreach (var placement in state.Grid.Placements.OrderBy(x => x.Id.Value))
            foreach (var c in placement.Model.Conditions)
            {
                bool low = c.Operator is P3ConditionOperator.Below or P3ConditionOperator.AtMost;
                double available = low ? c.Threshold : 1 - c.Threshold;
                if (c.Resource == P3ConditionResource.Shield && state.Permanent.MaxShield == 0 ||
                    c.Resource == P3ConditionResource.Energy && state.Permanent.P3Resources.MaxWeaponEnergyMJ == 0)
                    available = 0;
                double duty = p.Trigger * available * c.DurationTicks / (c.DurationTicks + (double)c.CooldownTicks);
                foreach (var effect in c.Effects)
                    effects.Add(new P3ResolvedEffect(placement.Id, effect, state.Grid.Effect(placement.Id, effect.Id).Value * duty));
            }
            var expected = Components(input with {
                Ship = P3EquipmentStats.Ship(state.Base, effects),
                Guns = input.Guns.Select(g => g with { Stats = P3EquipmentStats.Weapon(g.Model,
                    g.Mount.Kind, g.Baseline, effects) }).ToArray()
            });
            return result with { Special = expected.Total - result.Total };
        }

        private RatingResult Components(RatingInput input)
        {
            var r = input.Ship.P3Resources ?? throw new ArgumentException("P3 resources required");
            var f = input.Ship.Motion.Flight ?? throw new ArgumentException("Dreadnought deferred to D5");
            double shieldRate = 0, hullRate = 0;
            double peak = 0, demand = 0, opening = 0;
            foreach (var gun in input.Guns.OrderBy(x => x.Mount.Id.ToString(), StringComparer.Ordinal))
            {
                var s = gun.Stats;
                var m = gun.Mount;
                if (!s.IsValid || gun.Count < 1 || gun.Count > m.Barrels || !P3WeaponModel.Fits(gun.Model.Calibre, m.Calibre))
                    throw new ArgumentException("Invalid installation");
                var pattern = s.Pattern;
                bool continuous = pattern?.Mode == P3FireMode.Continuous;
                int shots = pattern?.Mode == P3FireMode.Burst ? pattern.Value.Shots : 1;
                bool sequential = pattern?.Sequence == P3BarrelSequence.Sequential;
                double cycle = pattern is { } a ? a.CooldownSeconds + a.DurationSeconds +
                    (shots - 1) * a.ShotIntervalSeconds + (gun.Count - 1) * a.BarrelIntervalSeconds : 60 / s.RoundsPerMinute;
                double factor = continuous ? pattern.Value.DurationSeconds : shots;
                double volley = s.ShotCostMJ * (sequential ? 1 : gun.Count) *
                    (continuous ? Math.Min(.1, factor) : 1);
                if (volley > r.MaxWeaponEnergyMJ) continue;
                double arc = m.Kind == InstallationKind.Gimbal ? m.ConeHalfAngle / 90d :
                    m.AzimuthLimit / 180d * (m.MaximumElevation - m.MinimumElevation) / 180d;
                double reach = s.RangeMetres / (s.RangeMetres + p.Range);
                double speed = s.Guided?.MaxSpeed ?? s.SpeedMetresPerSecond;
                double travel = pattern?.IsBeam == true ? 1 : speed / (speed + p.Speed);
                if (s.Guided is { } g)
                    travel *= g.BlastRadius / (g.BlastRadius + 50d) * (1 + g.TurnRate / (1d + g.TurnRate));
                double realization = reach * travel * (.5 + .5 * arc) / (1 + s.SpreadDegrees / p.Spread);
                double damage = .5 * (s.ShieldDamageF / p.ShieldRate + s.HullDamageHP / p.HullRate);
                double rate = factor * gun.Count / Math.Max(.02, cycle);
                shieldRate += rate * s.ShieldDamageF;
                hullRate += rate * s.HullDamageHP;
                peak += realization * damage * rate;
                demand += rate * s.ShotCostMJ;
                opening += volley;
            }
            if (!double.IsFinite(demand + opening)) throw new ArithmeticException("Unrepresentable energy");
            double sustained = demand == 0 ? 0 : peak * Math.Min(1, (r.GeneratorPowerMW + r.MaxWeaponEnergyMJ / p.Horizon) / demand);
            if (opening > 0) peak *= Math.Min(1, r.MaxWeaponEnergyMJ / opening);
            double restored = Math.Min(r.MaxShieldF, r.ShieldRecoveryFPerSecond * Math.Max(0, p.Gap - r.ShieldRecoveryDelaySeconds));
            double life = r.MaxHullHP / p.HullRate + (r.MaxShieldF + .5 * restored) / p.ShieldRate;
            double motion = (f.ForwardSpeed / 600d + f.LateralSpeed / 180d + f.ReverseSpeed / 120d +
                f.ForwardAcceleration / 135d + f.ForwardAcceleration * f.BrakeRatio / 202.5 +
                f.MaxAngularSpeed / 2.327 + f.MaxAngularSpeed / f.AngularRiseTime / 15.51) / 7;
            double pd = 0, repair = 0;
            foreach (var module in input.Modules.OrderBy(x => x.Id.ToString(), StringComparer.Ordinal))
            {
                var s = module.Stats;
                if (!s.IsValid(module.Kind)) throw new ArgumentException("Invalid support module");
                double coverage = s.Radius / (s.Radius + 650d);
                if (module.Kind == P3ModuleKind.PointDefense)
                    pd += coverage * Math.Min(10, s.MaxCharges / p.Horizon + 1 / s.RechargeSeconds) /
                        Math.Ceiling(p.ThreatHP / s.Damage);
                else repair += coverage * p.AllyAvailability * s.RepairPerSecond / p.HullRate;
            }
            double duty = demand == 0 ? 1 : Math.Min(1, (r.GeneratorPowerMW + r.MaxWeaponEnergyMJ / p.Horizon) / demand);
            var result = new RatingResult(p.Version, input.Preset, peak, sustained,
                p.Fire * (p.PeakShare * peak + (1 - p.PeakShare) * sustained),
                p.Defense * Math.Sqrt(life / 11), p.Motion * motion, p.Interception * pd, p.Repair * repair, 0)
            { ShieldDps = shieldRate * duty, HullDps = hullRate * duty, PowerDemand = demand };
            if (!double.IsFinite(result.Total) || result.Total <= 0 || result.Fire < 0 ||
                !double.IsFinite(peak + sustained)) throw new ArithmeticException("Invalid D1 result");
            return result;
        }
    }
}

// Unity Mono profile lacks the compiler marker for init-only records.
namespace System.Runtime.CompilerServices { internal static class IsExternalInit { } }
