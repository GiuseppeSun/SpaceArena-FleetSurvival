using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Movement;

namespace FleetSurvival.Combat
{
    internal sealed class MixedShipProfile
    {
        private const float RadiansPerDegree = MathF.PI / 180f;
        internal ShipConfiguration Configuration { get; }
        internal ShipContactClass ContactClass { get; }

        private MixedShipProfile(ShipConfiguration configuration, ShipContactClass contactClass)
        {
            Configuration = configuration;
            ContactClass = contactClass;
        }

        internal static readonly MixedShipProfile Fighter = Create("fighter", "Fighter", ShipContactClass.Small,
            new HullMotion(10000f, 15f, 2.5f, 350f, 1008000f, 403200f, 403200f, 403200f,
                0.4f, 0.288f, 90f * RadiansPerDegree, 120f * RadiansPerDegree),
            hull: 100f, shield: 25f, shieldRecovery: 5f, energy: 50f, energyRecovery: 10f);

        internal static readonly MixedShipProfile Frigate = Create("frigate", "Frigate", ShipContactClass.Large,
            new HullMotion(60000f, 42f, 8f, 180f, 3110400f, 1244160f, 864000f, 864000f,
                0.4f, 0.288f, 35f * RadiansPerDegree, 45f * RadiansPerDegree),
            hull: 300f, shield: 100f, shieldRecovery: 10f, energy: 100f, energyRecovery: 20f);

        private static MixedShipProfile Create(string key, string name, ShipContactClass contactClass,
            HullMotion motion, float hull, float shield, float shieldRecovery, float energy, float energyRecovery)
        {
            var hullId = new DefinitionId($"hull.test.{key}");
            var equipmentId = new DefinitionId($"equipment.test.{key}");
            var catalog = new DefinitionCatalog();
            catalog.Register(new HullDefinition(hullId, name, hull, motion));
            catalog.Register(new EquipmentDefinition(equipmentId, $"{name} resource module", shield, energy,
                shieldRecovery, 3f, energyRecovery));
            return new MixedShipProfile(new ShipConfiguration(catalog, hullId, equipmentId), contactClass);
        }
    }

    internal static class MixedGun
    {
        internal const int StepMilliseconds = (int)(MovementSimulation.StepSeconds * 1000);
        internal const int IntervalMilliseconds = DiagnosticGun.IntervalTicks * StepMilliseconds / 10;
        internal const float Cost = DiagnosticGun.Cost / 10, Speed = DiagnosticGun.Speed;
        internal const float ShieldDamage = DiagnosticGun.ShieldDamage / 10, HullDamage = DiagnosticGun.HullDamage / 10;
        internal const double Lifetime = DiagnosticGun.Lifetime;
        internal static readonly FixedGun AutonomousMount = new(1, Speed, 1500f / Speed);

        // Reserve a slot for a launch before the flight phase retires the oldest shot.
        internal static int SlotsPerMount(double lifetime) =>
            (int)Math.Ceiling(lifetime * 1000 / IntervalMilliseconds) + 1;
    }
}
