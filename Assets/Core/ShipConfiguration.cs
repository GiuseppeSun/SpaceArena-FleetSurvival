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

        private ShipStats(float maxHull, float maxShield, float maxWeaponEnergyJoules)
        {
            MaxHull = maxHull;
            MaxShield = maxShield;
            MaxWeaponEnergyJoules = maxWeaponEnergyJoules;
        }

        public static ShipStats Calculate(ShipConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            return new ShipStats(configuration.Hull.HullCapacity,
                configuration.Equipment?.ShieldCapacity ?? 0f,
                configuration.Equipment?.WeaponEnergyCapacityJoules ?? 0f);
        }
    }

    public static class DiagnosticShipProfile
    {
        public static ShipConfiguration Create()
        {
            var hull = new HullDefinition(new DefinitionId("hull.test.light"), "Diagnostic Light Hull", 100f);
            var equipment = new EquipmentDefinition(new DefinitionId("equipment.test.resources"),
                "Diagnostic Resource Module", 25f, 50f);
            var catalog = new DefinitionCatalog();
            catalog.Register(hull);
            catalog.Register(equipment);
            return new ShipConfiguration(catalog, hull.Id, equipment.Id);
        }
    }
}
