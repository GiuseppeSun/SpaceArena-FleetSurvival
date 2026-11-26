using System;
using System.Collections.Generic;

namespace FleetSurvival.Core
{
    public sealed class HullDefinition
    {
        public DefinitionId Id { get; }
        public string DisplayName { get; }
        public float HullCapacity { get; }
        public HullMotion Motion { get; }

        public HullDefinition(DefinitionId id, string displayName, float hullCapacity)
            : this(id, displayName, hullCapacity, null)
        {
        }

        public HullDefinition(DefinitionId id, string displayName, float hullCapacity, HullMotion motion)
        {
            id.RequireValid(nameof(id));
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("A display name is required.", nameof(displayName));
            if (!float.IsFinite(hullCapacity) || hullCapacity <= 0f)
                throw new ArgumentOutOfRangeException(nameof(hullCapacity));

            Id = id;
            DisplayName = displayName;
            HullCapacity = hullCapacity;
            Motion = motion;
        }
    }

    public sealed class EquipmentDefinition
    {
        public DefinitionId Id { get; }
        public string DisplayName { get; }
        public float ShieldCapacity { get; }
        public float WeaponEnergyCapacityJoules { get; }

        public EquipmentDefinition(DefinitionId id, string displayName, float shieldCapacity,
            float weaponEnergyCapacityJoules)
        {
            id.RequireValid(nameof(id));
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("A display name is required.", nameof(displayName));
            if (!float.IsFinite(shieldCapacity) || shieldCapacity < 0f)
                throw new ArgumentOutOfRangeException(nameof(shieldCapacity));
            if (!float.IsFinite(weaponEnergyCapacityJoules) || weaponEnergyCapacityJoules < 0f)
                throw new ArgumentOutOfRangeException(nameof(weaponEnergyCapacityJoules));

            Id = id;
            DisplayName = displayName;
            ShieldCapacity = shieldCapacity;
            WeaponEnergyCapacityJoules = weaponEnergyCapacityJoules;
        }
    }

    public sealed class DefinitionCatalog
    {
        private readonly Dictionary<DefinitionId, HullDefinition> hulls = new();
        private readonly Dictionary<DefinitionId, EquipmentDefinition> equipment = new();

        public void Register(HullDefinition definition)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));
            hulls.Add(definition.Id, definition);
        }

        public void Register(EquipmentDefinition definition)
        {
            if (definition == null)
                throw new ArgumentNullException(nameof(definition));
            equipment.Add(definition.Id, definition);
        }

        public HullDefinition GetHull(DefinitionId id)
        {
            id.RequireValid(nameof(id));
            return hulls[id];
        }

        public EquipmentDefinition GetEquipment(DefinitionId id)
        {
            id.RequireValid(nameof(id));
            return equipment[id];
        }
    }
}
