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
            hull: 100f, shield: 25f, energy: 50f, energyRecovery: 10f);

        internal static readonly MixedShipProfile Frigate = Create("frigate", "Frigate", ShipContactClass.Large,
            new HullMotion(60000f, 42f, 8f, 180f, 3110400f, 1244160f, 864000f, 864000f,
                0.4f, 0.288f, 35f * RadiansPerDegree, 45f * RadiansPerDegree),
            hull: 300f, shield: 100f, energy: 100f, energyRecovery: 20f);

        internal static readonly MixedShipProfile LaserFighter = WithLaser(Fighter, "laser.fighter",
            180f, 27f, 129f, 75f, 5600f, 140f, 12000f);
        internal static readonly MixedShipProfile LaserFrigate = WithLaser(Frigate, "laser.frigate",
            100f, 10f, 24f, 1000f, 63000f, 1575f, 120000f);

        private static MixedShipProfile WithLaser(MixedShipProfile source, string key, float speed,
            float acceleration, float turnDegreesPerSecond, float shieldMegajoules,
            float weaponMegajoules, float weaponMegawatts, float hullCapacity)
        {
            var hull = source.Configuration.Hull;
            var old = hull.Motion;
            float thrust = acceleration * old.MassKilograms;
            // Keep the directional and braking ratios while setting the new peak acceleration.
            float scale = thrust / old.ForwardThrust;
            var motion = new HullMotion(old.MassKilograms, old.LengthMetres, old.RadiusMetres, speed, thrust,
                old.ReverseThrust * scale, old.LateralThrust * scale, old.VerticalThrust * scale,
                old.BrakeThrust / old.ForwardThrust, acceleration / speed,
                turnDegreesPerSecond * RadiansPerDegree, old.AngularAcceleration);
            // Shield is stored in MJ in this lane. The generic weapon reservoir is always in J.
            return Create(key, hull.DisplayName, source.ContactClass, motion, hullCapacity,
                shieldMegajoules, weaponMegajoules * Laser.JoulesPerMegajoule,
                weaponMegawatts * Laser.JoulesPerMegajoule);
        }

        private static MixedShipProfile Create(string key, string name, ShipContactClass contactClass,
            HullMotion motion, float hull, float shield, float energy, float energyRecovery)
        {
            var hullId = new DefinitionId($"hull.test.{key}");
            var equipmentId = new DefinitionId($"equipment.test.{key}");
            var catalog = new DefinitionCatalog();
            catalog.Register(new HullDefinition(hullId, name, hull, motion));
            catalog.Register(new EquipmentDefinition(equipmentId, $"{name} resource module", shield, energy,
                shield * DiagnosticShipProfile.ShieldRechargeFraction,
                DiagnosticShipProfile.ShieldRechargeDelaySeconds, energyRecovery));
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
        // Reserve a slot for a launch before the flight phase retires the oldest shot.
        internal static int SlotsPerMount(double lifetime, double intervalMilliseconds = IntervalMilliseconds) =>
            (int)Math.Ceiling(lifetime * 1000 / intervalMilliseconds) + 1;
    }

    internal static class Cannon
    {
        internal const float Range = 6376f;
        internal const float Speed = 2561f;
        internal const int RoundsPerMinute = 30;
        internal const double IntervalMilliseconds = 60000.0 / RoundsPerMinute;
        internal const float PowerMegawatts = 278f;
        internal const float CostJoules = (float)(PowerMegawatts * Laser.JoulesPerMegajoule * IntervalMilliseconds / 1000.0);
        internal const double Lifetime = Range / (double)Speed;
        internal const float ShieldDamagePoints = 18_786.6f;
        internal const float ShieldDamageMegajoules = ShieldDamagePoints / 1000f;
        internal const float HullDamage = 14_058f;
        internal static readonly FixedGun Mount = new(2, Speed, Lifetime, IntervalMilliseconds,
            CostJoules, ShieldDamageMegajoules, HullDamage, ProjectileStyle.Cannon);
    }

    internal static class Autocannon
    {
        internal const float Range = 4000f;
        internal const float Speed = 1560f;
        internal const int RoundsPerMinute = 300;
        internal const double IntervalMilliseconds = 60000.0 / RoundsPerMinute;
        internal const float CostJoules = 293.48f * Laser.JoulesPerMegajoule;
        internal const float ShieldDamageMegajoules = 1.4461333f;
        internal const float HullDamage = 153.12f;
        internal static readonly FixedGun Mount = new(1, Speed, Range / (double)Speed, IntervalMilliseconds,
            CostJoules, ShieldDamageMegajoules, HullDamage, ProjectileStyle.Autocannon);
    }

    internal static class Laser
    {
        internal const float JoulesPerMegajoule = 1_000_000f;
        internal const float Range = 2300f;
        internal const float Speed = 550f;
        internal const int RoundsPerMinute = 150;
        internal const int IntervalMilliseconds = 60_000 / RoundsPerMinute;
        internal const float PowerMegawatts = 800f;
        internal const float CostJoules = PowerMegawatts * JoulesPerMegajoule * IntervalMilliseconds / 1000f;
        internal const double Lifetime = Range / (double)Speed;
        internal const float ShieldDamagePoints = 16_000f;
        // One diagnostic shield damage point removes one kJ of shield energy.
        internal const float ShieldDamageMegajoules = ShieldDamagePoints / 1000f;
        internal const float HullDamage = 2400f;
        internal static readonly FixedGun Mount = new(1, Speed, Lifetime);
    }
}
