using System;
using UnityEngine;

namespace FleetSurvival.Core
{
    public enum ShipSide
    {
        Player = 1,
        Enemy = 2
    }

    public enum ShipLifeStatus
    {
        Alive = 1,
        Destroyed = 2
    }

    public readonly struct ShipKinematics
    {
        /// <summary>World position in metres.</summary>
        public Vector3 Position { get; }
        /// <summary>Unit quaternion representing the ship's world orientation.</summary>
        public Quaternion Orientation { get; }
        /// <summary>World linear velocity in metres per second.</summary>
        public Vector3 LinearVelocity { get; }
        /// <summary>World angular velocity in radians per second.</summary>
        public Vector3 AngularVelocity { get; }

        public ShipKinematics(Vector3 position, Quaternion orientation, Vector3 linearVelocity, Vector3 angularVelocity)
        {
            if (!IsFinite(position))
                throw new ArgumentOutOfRangeException(nameof(position));
            if (!IsFinite(linearVelocity))
                throw new ArgumentOutOfRangeException(nameof(linearVelocity));
            if (!IsFinite(angularVelocity))
                throw new ArgumentOutOfRangeException(nameof(angularVelocity));

            float normSquared = Quaternion.Dot(orientation, orientation);
            if (!float.IsFinite(normSquared) || Math.Abs(normSquared - 1f) > 0.0001f)
                throw new ArgumentOutOfRangeException(nameof(orientation), "Expected a unit quaternion.");

            Position = position;
            Orientation = orientation;
            LinearVelocity = linearVelocity;
            AngularVelocity = angularVelocity;
        }

        internal void RequireValid(string parameterName)
        {
            if (Orientation.Equals(default(Quaternion)))
                throw new ArgumentException("Expected initialized kinematics.", parameterName);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
    }

    public readonly struct ShipResources
    {
        public float Shield { get; }
        public float Hull => (float)ExactHull;
        internal double ExactHull { get; }
        public float WeaponEnergyJoules => (float)EnergyJoules;
        internal double EnergyJoules { get; }
        public ShipLifeStatus LifeStatus { get; }

        internal ShipResources(float shield, double hull, double weaponEnergyJoules, ShipLifeStatus lifeStatus)
        {
            Shield = shield;
            ExactHull = hull;
            EnergyJoules = weaponEnergyJoules;
            LifeStatus = lifeStatus;
        }
    }

    public readonly struct ShipSnapshot
    {
        public InstanceId Id { get; }
        public DefinitionId HullId { get; }
        public ShipSide Side { get; }
        public ShipConfiguration Configuration { get; }
        public ShipStats Stats { get; }
        public ShipKinematics Kinematics { get; }
        public ShipResources Resources { get; }
        public double P3WeaponEnergyMJ => Stats.P3Resources != null
            ? P3ResourceProfile.ToMegajoules(Resources.EnergyJoules)
            : throw new InvalidOperationException("The legacy ship uses joules.");

        internal ShipSnapshot(InstanceId id, ShipSide side, ShipConfiguration configuration, ShipStats stats,
            ShipKinematics kinematics, ShipResources resources)
        {
            Id = id;
            HullId = configuration.Hull.Id;
            Side = side;
            Configuration = configuration;
            Stats = stats;
            Kinematics = kinematics;
            Resources = resources;
        }
    }

    /// <summary>Mutable state held by the simulation owner. Consumers receive a ShipSnapshot.</summary>
    public sealed class ShipState
    {
        private readonly InstanceId id;
        private readonly ShipSide side;
        private readonly ShipConfiguration configuration;
        private ShipStats stats;
        private ShipKinematics kinematics;
        private ShipResources resources;

        private ShipState(InstanceId id, ShipSide side, ShipConfiguration configuration, ShipStats stats,
            ShipKinematics kinematics)
        {
            this.id = id;
            this.side = side;
            this.configuration = configuration;
            this.stats = stats;
            this.kinematics = kinematics;
            resources = new ShipResources(stats.MaxShield, stats.MaxHull, stats.EnergyCapacityJoules,
                ShipLifeStatus.Alive);
        }

        public static ShipState Create(RunInstanceIds ids, ShipConfiguration configuration, ShipSide side,
            ShipKinematics kinematics) => Create(ids, configuration, side, kinematics, null);

        internal static ShipState Create(RunInstanceIds ids, ShipConfiguration configuration, ShipSide side,
            ShipKinematics kinematics, ShipStats? effective, InstanceId restoredId = default)
        {
            if (ids == null)
                throw new ArgumentNullException(nameof(ids));
            if (side is not (ShipSide.Player or ShipSide.Enemy))
                throw new ArgumentOutOfRangeException(nameof(side));
            kinematics.RequireValid(nameof(kinematics));
            var stats = effective ?? ShipStats.Calculate(configuration);
            if ((configuration.Hull.P3Resources != null) != (stats.P3Resources != null))
                throw new ArgumentException("Effective resource units must match the hull.", nameof(effective));

            return new ShipState(restoredId.IsValid ? restoredId : ids.Issue(), side, configuration, stats, kinematics);
        }

        public ShipSnapshot Read() => new(id, side, configuration, stats, kinematics, resources);

        internal void Refit(in ShipStats effective)
        {
            RequireAlive();
            if ((stats.P3Resources != null) != (effective.P3Resources != null))
                throw new ArgumentException("Cannot change a ship's resource units.", nameof(effective));
            stats = effective;
            resources = new ShipResources(Math.Min(resources.Shield, stats.MaxShield),
                Math.Min(resources.ExactHull, stats.MaxHull),
                Math.Min(resources.EnergyJoules, stats.EnergyCapacityJoules), resources.LifeStatus);
        }

        public void SetKinematics(ShipKinematics value)
        {
            value.RequireValid(nameof(value));
            RequireAlive();
            kinematics = value;
        }

        public void SetResources(float shield, float hull, float weaponEnergyJoules, ShipLifeStatus lifeStatus)
        {
            if (stats.P3Resources != null)
                throw new InvalidOperationException("P3 resources are managed by the combat simulation.");
            SetCombatResources(shield, hull, weaponEnergyJoules, lifeStatus);
        }

        internal void SetCombatResources(float shield, double hull, double weaponEnergyJoules, ShipLifeStatus lifeStatus)
        {
            RequireAlive();
            CheckResource(shield, stats.MaxShield, nameof(shield));
            CheckResource(hull, stats.MaxHull, nameof(hull));
            if (!double.IsFinite(weaponEnergyJoules) || weaponEnergyJoules < 0d ||
                weaponEnergyJoules > stats.EnergyCapacityJoules)
                throw new ArgumentOutOfRangeException(nameof(weaponEnergyJoules));
            if (lifeStatus is not (ShipLifeStatus.Alive or ShipLifeStatus.Destroyed))
                throw new ArgumentOutOfRangeException(nameof(lifeStatus));
            if ((lifeStatus == ShipLifeStatus.Alive) != (hull > 0f))
                throw new ArgumentException("Alive ships require positive hull. Destroyed ships require zero hull.",
                    nameof(lifeStatus));

            resources = new ShipResources(shield, hull, weaponEnergyJoules, lifeStatus);
        }

        private void RequireAlive()
        {
            if (resources.LifeStatus == ShipLifeStatus.Destroyed)
                throw new InvalidOperationException("The destroyed ship's final state is immutable.");
        }

        private static void CheckResource(double value, float max, string parameterName)
        {
            if (!double.IsFinite(value) || value < 0d || value > max)
                throw new ArgumentOutOfRangeException(parameterName);
        }
    }
}
