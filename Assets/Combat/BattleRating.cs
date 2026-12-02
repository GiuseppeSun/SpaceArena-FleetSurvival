using System;
using FleetSurvival.Core;
using UnityEngine;

using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal readonly struct BattleRating
    {
        internal readonly double Actual, Firepower, Durability, Mobility, Energy;

        internal BattleRating(double actual, double firepower, double durability, double mobility, double energy)
        {
            Actual = actual;
            Firepower = firepower;
            Durability = durability;
            Mobility = mobility;
            Energy = energy;
        }
    }

    internal sealed class BattleRatingCalculator
    {
        [Serializable]
        private sealed class Data
        {
            public double scale, horizonSeconds, rangeExponent, velocityExponent;
            public double firepowerWeight, durabilityWeight, mobilityWeight, hullDpsWeight, shieldDpsWeight;
            public double hullWeight, shieldWeight, shieldRecoveryWeight, speedWeight, accelerationWeight, turnWeight;
            public double nominalLight, nominalHeavy;
            public Reference reference;
        }

        [Serializable]
        private sealed class Reference
        {
            public float hull, shield, shieldRecovery, shieldDelay, speed, acceleration, turnRadiansPerSecond;
            public float weaponEnergyJoules, weaponGenerationWatts;
            public float weaponHullDamage, weaponShieldDamage, weaponRange, weaponVelocity, weaponCostJoules;
            public double weaponRpm;
        }

        private readonly struct Guns
        {
            private readonly double freeHull, freeShield, poweredHull, poweredShield, consumption;

            private Guns(double freeHull, double freeShield, double poweredHull, double poweredShield,
                double consumption)
            {
                this.freeHull = freeHull;
                this.freeShield = freeShield;
                this.poweredHull = poweredHull;
                this.poweredShield = poweredShield;
                this.consumption = consumption;
            }

            internal Guns Add(double hullDps, double shieldDps, double watts) => watts > 0d
                ? new Guns(freeHull, freeShield, poweredHull + hullDps, poweredShield + shieldDps, consumption + watts)
                : new Guns(freeHull + hullDps, freeShield + shieldDps, poweredHull, poweredShield, consumption);

            internal (double hull, double shield, double energy) Effective(double capacity, double generation,
                double seconds)
            {
                double energy = consumption == 0d ? 1d : Math.Min(1d, (capacity + generation * seconds) /
                    (consumption * seconds));
                return (freeHull + poweredHull * energy, freeShield + poweredShield * energy, energy);
            }
        }

        internal const string CatalogName = "SurvivalBattleRating";
        internal static BattleRatingCalculator Stock => SurvivalCatalog.Stock.Rating;

        private readonly Data data;
        private readonly double referenceHullDps, referenceShieldDps, referenceRecovery;
        internal double HorizonSeconds => data.horizonSeconds;
        internal double NominalLight => data.nominalLight;
        internal double NominalHeavy => data.nominalHeavy;

        internal BattleRatingCalculator(CatalogDocument document)
        {
            data = document.Read<Data>();
            var reference = data.reference;
            foreach (var (field, value) in new (string, double)[] { ("scale", data.scale),
                ("horizonSeconds", data.horizonSeconds), ("nominalLight", data.nominalLight),
                ("nominalHeavy", data.nominalHeavy), ("reference.hull", reference.hull),
                ("reference.shield", reference.shield), ("reference.shieldRecovery", reference.shieldRecovery),
                ("reference.speed", reference.speed), ("reference.acceleration", reference.acceleration),
                ("reference.turnRadiansPerSecond", reference.turnRadiansPerSecond), ("reference.weaponRange", reference.weaponRange),
                ("reference.weaponVelocity", reference.weaponVelocity), ("reference.weaponRpm", reference.weaponRpm) })
                Require(CatalogName, "$", field, value > 0, "expected positive value");
            foreach (var (field, value) in new (string, double)[] { ("rangeExponent", data.rangeExponent),
                ("velocityExponent", data.velocityExponent), ("firepowerWeight", data.firepowerWeight),
                ("durabilityWeight", data.durabilityWeight), ("mobilityWeight", data.mobilityWeight),
                ("hullDpsWeight", data.hullDpsWeight), ("shieldDpsWeight", data.shieldDpsWeight), ("hullWeight", data.hullWeight),
                ("shieldWeight", data.shieldWeight), ("shieldRecoveryWeight", data.shieldRecoveryWeight),
                ("speedWeight", data.speedWeight), ("accelerationWeight", data.accelerationWeight), ("turnWeight", data.turnWeight),
                ("reference.shieldDelay", reference.shieldDelay), ("reference.weaponCostJoules", reference.weaponCostJoules),
                ("reference.weaponEnergyJoules", reference.weaponEnergyJoules), ("reference.weaponGenerationWatts", reference.weaponGenerationWatts) })
                Require(CatalogName, "$", field, value >= 0, "expected nonnegative value");

            var guns = AddGun(default, reference.weaponHullDamage, reference.weaponShieldDamage, reference.weaponRange,
                reference.weaponVelocity, reference.weaponRpm, reference.weaponCostJoules);
            (referenceHullDps, referenceShieldDps, _) =
                guns.Effective(reference.weaponEnergyJoules, reference.weaponGenerationWatts, data.horizonSeconds);
            referenceRecovery = ShieldRecovery(reference.shield, reference.shieldRecovery, reference.shieldDelay);
            Require(CatalogName, "$", "reference.weaponHullDamage", AllPositive(referenceHullDps), "unusable hull DPS reference");
            Require(CatalogName, "$", "reference.weaponShieldDamage", AllPositive(referenceShieldDps), "unusable shield DPS reference");
            Require(CatalogName, "$", "reference.shieldRecovery", AllPositive(referenceRecovery), "unusable recovery reference");
        }

        internal BattleRating Calculate(in ShipStats stats, ReadOnlySpan<WeaponMountSpec> mounts, bool stationary = false)
        {
            var reference = data.reference;
            Guns guns = default;
            foreach (ref readonly var mount in mounts)
            {
                var gun = mount.Gun;
                double rpm = gun.IntervalMilliseconds > 0d ? 60_000d / gun.IntervalMilliseconds : 0d;
                guns = AddGun(guns, gun.HullDamage, gun.ShieldDamageMegajoules, gun.Range, gun.Speed, rpm, gun.CostJoules);
            }

            var effective = guns.Effective(stats.MaxWeaponEnergyJoules, stats.WeaponEnergyRecoveryPerSecond,
                data.horizonSeconds);
            double firepower = Nonnegative(data.hullDpsWeight * (effective.hull / referenceHullDps) +
                data.shieldDpsWeight * (effective.shield / referenceShieldDps));
            double durability = Nonnegative(data.hullWeight * (stats.MaxHull / (double)reference.hull) +
                data.shieldWeight * (stats.MaxShield / (double)reference.shield) +
                data.shieldRecoveryWeight * (ShieldRecovery(stats.MaxShield, stats.ShieldRecoveryPerSecond,
                    stats.ShieldRecoveryDelaySeconds) / referenceRecovery));
            var motion = stats.Motion;
            double mobility = stationary ? 0d : Nonnegative(
                data.speedWeight * (motion.NominalSpeed / (double)reference.speed) +
                data.accelerationWeight * ((motion.ForwardThrust / (double)motion.MassKilograms) / reference.acceleration) +
                data.turnWeight * (motion.MaxAngularSpeed / (double)reference.turnRadiansPerSecond));

            double actual = Nonnegative(data.scale * (data.firepowerWeight * firepower +
                data.durabilityWeight * durability + data.mobilityWeight * mobility));
            return new BattleRating(actual, firepower, durability, mobility, Nonnegative(effective.energy));
        }

        private Guns AddGun(Guns guns, double hullDamage, double shieldDamage, double range, double velocity, double rpm,
            double cost)
        {
            double shotsPerSecond = Nonnegative(rpm / 60d);
            double factor = Nonnegative(shotsPerSecond * Math.Pow(range / data.reference.weaponRange, data.rangeExponent) *
                Math.Pow(velocity / data.reference.weaponVelocity, data.velocityExponent));
            return guns.Add(Nonnegative(hullDamage * factor), Nonnegative(shieldDamage * factor),
                Nonnegative(cost * shotsPerSecond));
        }

        private double ShieldRecovery(double capacity, double rate, double delay) =>
            Math.Min(capacity, rate * Math.Max(0d, data.horizonSeconds - delay));

        private static double Nonnegative(double value) => double.IsFinite(value) && value > 0d ? value : 0d;

        private static bool AllPositive(params double[] values)
        {
            foreach (double value in values)
                if (Nonnegative(value) == 0d)
                    return false;
            return true;
        }
    }
}
