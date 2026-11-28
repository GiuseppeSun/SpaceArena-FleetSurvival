using System;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal enum DamageCause
    {
        Diagnostic,
        Ram,
        Projectile
    }

    internal readonly struct CombatDamage
    {
        public ShipSnapshot Before { get; }
        public ShipSnapshot After { get; }
        public InstanceId? Source { get; }
        public DamageCause Cause { get; }
        public int Step { get; }
        public float PotentialShield { get; }
        public float PotentialHull { get; }
        public double RecoveryDelay { get; }
        public RamMeasurement Ram { get; }
        public float ShieldLost => Before.Resources.Shield - After.Resources.Shield;
        public float HullLost => Before.Resources.Hull - After.Resources.Hull;
        public bool Destroyed => After.Resources.LifeStatus == ShipLifeStatus.Destroyed;

        public CombatDamage(ShipSnapshot before, ShipSnapshot after, InstanceId? source, DamageCause cause, int step,
            float potentialShield, float potentialHull, double recoveryDelay, RamMeasurement ram)
        {
            Before = before;
            After = after;
            Source = source;
            Cause = cause;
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
