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
        public P3ResourceProfile P3Resources { get; }

        public HullDefinition(DefinitionId id, string displayName, float hullCapacity)
            : this(id, displayName, hullCapacity, null)
        {
        }

        public HullDefinition(DefinitionId id, string displayName, float hullCapacity, HullMotion motion)
            : this(id, displayName, hullCapacity, motion, null)
        {
        }

        public HullDefinition(DefinitionId id, string displayName, P3ResourceProfile resources, HullMotion motion)
            : this(id, displayName, (resources ?? throw new ArgumentNullException(nameof(resources))).MaxHullHP,
                motion, resources)
        {
        }

        private HullDefinition(DefinitionId id, string displayName, float hullCapacity, HullMotion motion,
            P3ResourceProfile p3Resources)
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
            P3Resources = p3Resources;
        }
    }

    public sealed class EquipmentDefinition
    {
        public DefinitionId Id { get; }
        public string DisplayName { get; }
        public float ShieldCapacity { get; }
        public float WeaponEnergyCapacityJoules { get; }
        public float ShieldRecoveryPerSecond { get; }
        public float ShieldRecoveryDelaySeconds { get; }
        public float WeaponEnergyRecoveryPerSecond { get; }

        public EquipmentDefinition(DefinitionId id, string displayName, float shieldCapacity,
            float weaponEnergyCapacityJoules)
            : this(id, displayName, shieldCapacity, weaponEnergyCapacityJoules, 0f, 0f, 0f)
        {
        }

        public EquipmentDefinition(DefinitionId id, string displayName, float shieldCapacity,
            float weaponEnergyCapacityJoules, float shieldRecoveryPerSecond, float shieldRecoveryDelaySeconds,
            float weaponEnergyRecoveryPerSecond)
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
            ShieldRecoveryPerSecond = Nonnegative(shieldRecoveryPerSecond, nameof(shieldRecoveryPerSecond));
            ShieldRecoveryDelaySeconds = Nonnegative(shieldRecoveryDelaySeconds, nameof(shieldRecoveryDelaySeconds));
            WeaponEnergyRecoveryPerSecond = Nonnegative(weaponEnergyRecoveryPerSecond,
                nameof(weaponEnergyRecoveryPerSecond));
        }

        private static float Nonnegative(float value, string name)
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(name);
            return value;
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
