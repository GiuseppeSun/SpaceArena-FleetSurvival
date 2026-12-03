using System;

namespace FleetSurvival.Core
{
    public sealed class P3ResourceProfile
    {
        private const double JoulesPerMegajoule = 1_000_000d;
        public float MaxHullHP { get; }
        public float MaxShieldF { get; }
        public float ShieldRecoveryFPerSecond { get; }
        public float ShieldRecoveryDelaySeconds { get; }
        public float MaxWeaponEnergyMJ { get; }
        public float GeneratorPowerMW { get; }

        public P3ResourceProfile(float maxHullHP, float maxShieldF, float shieldRecoveryFPerSecond,
            float shieldRecoveryDelaySeconds, float maxWeaponEnergyMJ, float generatorPowerMW)
        {
            MaxHullHP = Validate(maxHullHP, nameof(maxHullHP), positive: true);
            MaxShieldF = Validate(maxShieldF, nameof(maxShieldF));
            ShieldRecoveryFPerSecond = Validate(shieldRecoveryFPerSecond, nameof(shieldRecoveryFPerSecond));
            ShieldRecoveryDelaySeconds = Validate(shieldRecoveryDelaySeconds, nameof(shieldRecoveryDelaySeconds));
            MaxWeaponEnergyMJ = Validate(maxWeaponEnergyMJ, nameof(maxWeaponEnergyMJ), usesSI: true);
            GeneratorPowerMW = Validate(generatorPowerMW, nameof(generatorPowerMW), usesSI: true);
        }

        public P3ResourceProfile WithMaximums(float hullHP, float shieldF, float energyMJ) =>
            new(hullHP, shieldF, ShieldRecoveryFPerSecond, ShieldRecoveryDelaySeconds, energyMJ, GeneratorPowerMW);

        internal static double ToJoules(double megajoules) => megajoules * JoulesPerMegajoule;
        internal static double ToMegajoules(double joules) => joules / JoulesPerMegajoule;
        internal double GeneratorPowerWatts => GeneratorPowerMW * JoulesPerMegajoule;
        internal static bool FitsSharedSIStorage(float value) => ToJoules(value) <= float.MaxValue;

        private static float Validate(float value, string name, bool positive = false, bool usesSI = false)
        {
            if (!float.IsFinite(value) || value < 0f || (positive && value == 0f) ||
                (usesSI && !FitsSharedSIStorage(value)))
                throw new ArgumentOutOfRangeException(name);
            return value;
        }
    }
}
