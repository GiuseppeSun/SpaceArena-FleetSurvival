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
            Equipment = equipmentId.HasValue ? catalog.GetEquipment(equipmentId.Value) : null;
        }
    }

    public readonly struct ShipStats
    {
        public float MaxHull { get; }
        public float MaxShield { get; }
        public float MaxWeaponEnergyJoules { get; }
        public HullMotion Motion { get; }

        private ShipStats(float maxHull, float maxShield, float maxWeaponEnergyJoules, HullMotion motion)
        {
            MaxHull = maxHull;
            MaxShield = maxShield;
            MaxWeaponEnergyJoules = maxWeaponEnergyJoules;
            Motion = motion;
        }

        public static ShipStats Calculate(ShipConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            return new ShipStats(configuration.Hull.HullCapacity,
                configuration.Equipment?.ShieldCapacity ?? 0f,
                configuration.Equipment?.WeaponEnergyCapacityJoules ?? 0f, configuration.Hull.Motion);
        }
    }

    public static class DiagnosticShipProfile
    {
        public static ShipConfiguration Create() => Create(10000f);

        public static ShipConfiguration Create(float massKilograms)
        {
            const float radiansPerDegree = MathF.PI / 180f;
            var motion = new HullMotion(massKilograms, lengthMetres: 15f, radiusMetres: 2.5f,
                nominalSpeed: 350f, forwardThrust: 1008000f, reverseThrust: 403200f, lateralThrust: 403200f,
                verticalThrust: 403200f, brakeFraction: 0.4f, dragRate: 0.288f,
                maxAngularSpeed: 90f * radiansPerDegree, angularAcceleration: 120f * radiansPerDegree);
            var hull = new HullDefinition(new DefinitionId("hull.test.light"), "Diagnostic Light Hull", 100f, motion);
            var equipment = new EquipmentDefinition(new DefinitionId("equipment.test.resources"),
                "Diagnostic Resource Module", 25f, 50f);
            var catalog = new DefinitionCatalog();
            catalog.Register(hull);
            catalog.Register(equipment);
            return new ShipConfiguration(catalog, hull.Id, equipment.Id);
        }
    }
}
