using System;

namespace FleetSurvival.Core
{
    public sealed class ShipConfiguration
    {
        public HullDefinition Hull { get; }
        public EquipmentDefinition Equipment { get; }

        public ShipConfiguration(DefinitionCatalog catalog, DefinitionId hullId, DefinitionId? equipmentId = null)
        {
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));

            Hull = catalog.GetHull(hullId);
            if (Hull.P3Resources != null && equipmentId.HasValue)
                throw new ArgumentException("P3 hulls cannot use legacy resource equipment.", nameof(equipmentId));
            Equipment = equipmentId.HasValue ? catalog.GetEquipment(equipmentId.Value) : null;
        }
    }

    public readonly struct ShipStats
    {
        public float MaxHull { get; }
        public float MaxShield { get; }
        public float MaxWeaponEnergyJoules { get; }
        public HullMotion Motion { get; }

        public float ShieldRecoveryPerSecond { get; }
        public float ShieldRecoveryDelaySeconds { get; }
        public float WeaponEnergyRecoveryPerSecond { get; }
        public P3ResourceProfile P3Resources { get; }
        internal double EnergyCapacityJoules => P3Resources is { } p3
            ? P3ResourceProfile.ToJoules(p3.MaxWeaponEnergyMJ) : MaxWeaponEnergyJoules;
        internal double EnergyGenerationWatts => P3Resources?.GeneratorPowerWatts ?? WeaponEnergyRecoveryPerSecond;

        private ShipStats(ShipConfiguration configuration)
        {
            P3Resources = null;
            var equipment = configuration.Equipment;
            MaxHull = configuration.Hull.HullCapacity;
            MaxShield = equipment?.ShieldCapacity ?? 0f;
            MaxWeaponEnergyJoules = equipment?.WeaponEnergyCapacityJoules ?? 0f;
            ShieldRecoveryPerSecond = MaxShield > 0f ? equipment.ShieldRecoveryPerSecond : 0f;
            ShieldRecoveryDelaySeconds = MaxShield > 0f ? equipment.ShieldRecoveryDelaySeconds : 0f;
            WeaponEnergyRecoveryPerSecond = MaxWeaponEnergyJoules > 0f ? equipment.WeaponEnergyRecoveryPerSecond : 0f;
            Motion = configuration.Hull.Motion;
        }

        public static ShipStats Calculate(ShipConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            return configuration.Hull.P3Resources is { } p3
                ? new ShipStats(configuration.Hull.Motion, p3) : new ShipStats(configuration);
        }

        internal ShipStats(HullMotion motion, P3ResourceProfile resources)
        {
            P3Resources = resources ?? throw new ArgumentNullException(nameof(resources));
            Motion = motion;
            MaxHull = resources.MaxHullHP;
            MaxShield = resources.MaxShieldF;
            ShieldRecoveryPerSecond = resources.ShieldRecoveryFPerSecond;
            ShieldRecoveryDelaySeconds = resources.ShieldRecoveryDelaySeconds;
            MaxWeaponEnergyJoules = (float)P3ResourceProfile.ToJoules(resources.MaxWeaponEnergyMJ);
            WeaponEnergyRecoveryPerSecond = (float)resources.GeneratorPowerWatts;
        }

        private ShipStats(in ShipStats baseline, float shield)
        {
            if (baseline.P3Resources != null)
                throw new InvalidOperationException("Use P3 effective resource profiles for P3 hulls.");
            P3Resources = null;
            MaxHull = baseline.MaxHull;
            MaxShield = shield;
            MaxWeaponEnergyJoules = baseline.MaxWeaponEnergyJoules;
            Motion = baseline.Motion;
            ShieldRecoveryPerSecond = shield * DiagnosticShipProfile.ShieldRechargeFraction;
            ShieldRecoveryDelaySeconds = baseline.ShieldRecoveryDelaySeconds;
            WeaponEnergyRecoveryPerSecond = baseline.WeaponEnergyRecoveryPerSecond;
        }

        internal ShipStats WithShieldMultiplier(double multiplier) => multiplier == 1d
            ? this : new ShipStats(this, (float)(MaxShield * multiplier));
    }

    public static class DiagnosticShipProfile
    {
        private const float DiagnosticMass = 10000f;
        internal const float ShieldRechargeFraction = 0.03f;
        internal const float ShieldRechargeDelaySeconds = 3f;

        public static ShipConfiguration Create() => Create(DiagnosticMass);

        public static ShipConfiguration Create(float massKilograms) => Create(massKilograms, hasShield: true);

        public static ShipConfiguration CreateWithoutShield() => Create(DiagnosticMass, hasShield: false);

        private static ShipConfiguration Create(float massKilograms, bool hasShield)
        {
            const float radiansPerDegree = MathF.PI / 180f;
            var motion = new HullMotion(massKilograms, lengthMetres: 15f, radiusMetres: 2.5f,
                nominalSpeed: 350f, forwardThrust: 1008000f, reverseThrust: 403200f, lateralThrust: 403200f,
                verticalThrust: 403200f, brakeFraction: 0.4f, dragRate: 0.288f,
                maxAngularSpeed: 90f * radiansPerDegree, angularAcceleration: 120f * radiansPerDegree);
            var hull = new HullDefinition(new DefinitionId("hull.test.light"), "Diagnostic Light Hull", 100f, motion);
            float shield = hasShield ? 25f : 0f;
            var equipment = new EquipmentDefinition(
                new DefinitionId(hasShield ? "equipment.test.resources" : "equipment.test.energy"),
                hasShield ? "Diagnostic Resource Module" : "Diagnostic Energy Module",
                shield, 50f, shield * ShieldRechargeFraction, hasShield ? ShieldRechargeDelaySeconds : 0f, 10f);
            var catalog = new DefinitionCatalog();
            catalog.Register(hull);
            catalog.Register(equipment);
            return new ShipConfiguration(catalog, hull.Id, equipment.Id);
        }
    }
}
