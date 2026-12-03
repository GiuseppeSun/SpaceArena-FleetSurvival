using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal enum DamageCause
    {
        Diagnostic,
        Ram,
        Projectile,
        Explosion,
        Beam
    }

    internal readonly struct ProjectileAttribution
    {
        public InstanceId Id { get; }
        public ShipSide Side { get; }
        public ShotOrigin Origin { get; }

        public ProjectileStyle Style { get; }

        public ProjectileAttribution(InstanceId id, ShipSide side, ShotOrigin origin,
            ProjectileStyle style = ProjectileStyle.Laser)
        {
            Id = id;
            Side = side;
            Origin = origin;
            Style = style;
        }
    }

    internal readonly struct CombatDamage
    {
        public ShipSnapshot Before { get; }
        public ShipSnapshot After { get; }
        public InstanceId? Source { get; }
        public DamageCause Cause { get; }
        public ProjectileAttribution? Projectile { get; }
        public int Step { get; }
        public float PotentialShield { get; }
        public float PotentialHull { get; }
        public double RecoveryDelay { get; }
        public RamMeasurement Ram { get; }
        public float ShieldLost => Before.Resources.Shield - After.Resources.Shield;
        public float HullLost => (float)(Before.Resources.ExactHull - After.Resources.ExactHull);
        public bool Destroyed => After.Resources.LifeStatus == ShipLifeStatus.Destroyed;

        public CombatDamage(ShipSnapshot before, ShipSnapshot after, InstanceId? source, DamageCause cause, int step,
            float potentialShield, float potentialHull, double recoveryDelay, RamMeasurement ram,
            ProjectileAttribution? projectile)
        {
            Before = before;
            After = after;
            Source = source;
            Cause = cause;
            Projectile = projectile;
            Step = step;
            PotentialShield = potentialShield;
            PotentialHull = potentialHull;
            RecoveryDelay = recoveryDelay;
            Ram = ram;
        }
    }

    internal readonly struct RamMeasurement
    {
        public float FirstMass { get; }
        public float SecondMass { get; }
        public float NormalClosingSpeed { get; }
        public float Damage { get; }

        public RamMeasurement(float firstMass, float secondMass, float normalClosingSpeed)
        {
            FirstMass = firstMass;
            SecondMass = secondMass;
            NormalClosingSpeed = normalClosingSpeed;
            double speed = Math.Max(0d, normalClosingSpeed);
            double reducedMass = firstMass * (double)secondMass / (firstMass + (double)secondMass);
            double damage = 0.000001d * reducedMass / 2d * Math.Max(0d, speed * speed - 20d * 20d);
            Damage = (float)Math.Min(float.MaxValue, damage);
        }
    }
}
