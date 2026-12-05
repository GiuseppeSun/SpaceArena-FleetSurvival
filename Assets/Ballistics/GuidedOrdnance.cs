using System;
using FleetSurvival.Core;
using Unity.Mathematics;

namespace FleetSurvival.Ballistics
{
    public enum GuidedFamily { Missile, Torpedo }
    public enum GuidedFuse { Contact, Proximity }

    public readonly struct GuidedParameters : IEquatable<GuidedParameters>
    {
        public readonly GuidedFamily Family;
        public readonly GuidedFuse Fuse;
        public readonly float InitialSpeed, MaxSpeed, Acceleration, TurnRate, Lifetime, MaxPath;
        public readonly float MaxHP, ProximityRadius, BlastRadius, ReacquireAngle;
        public readonly bool SaveWhenActive;

        public GuidedParameters(GuidedFamily family, GuidedFuse fuse, float initialSpeed, float maxSpeed,
            float acceleration, float turnRate, float lifetime, float maxPath, float maxHP,
            float proximityRadius, float blastRadius, float reacquireAngle, bool saveWhenActive)
        {
            Family = family;
            Fuse = fuse;
            InitialSpeed = initialSpeed;
            MaxSpeed = maxSpeed;
            Acceleration = acceleration;
            TurnRate = turnRate;
            Lifetime = lifetime;
            MaxPath = maxPath;
            MaxHP = maxHP;
            ProximityRadius = proximityRadius;
            BlastRadius = blastRadius;
            ReacquireAngle = reacquireAngle;
            SaveWhenActive = saveWhenActive;
        }

        public bool IsValid => Family is GuidedFamily.Missile or GuidedFamily.Torpedo &&
            float.IsFinite(InitialSpeed) && InitialSpeed >= 0 && InitialSpeed <= MaxSpeed &&
            Positive(MaxSpeed) && Positive(Acceleration) && Positive(TurnRate) &&
            Positive(Lifetime) && Positive(MaxPath) && Positive(MaxHP) && Positive(BlastRadius) &&
            ValidCone(ReacquireAngle) && SaveWhenActive &&
            (Fuse == GuidedFuse.Contact && ProximityRadius == 0 ||
             Fuse == GuidedFuse.Proximity && Positive(ProximityRadius));

        public bool Equals(GuidedParameters other) =>
            Family == other.Family && Fuse == other.Fuse &&
            InitialSpeed == other.InitialSpeed && MaxSpeed == other.MaxSpeed &&
            Acceleration == other.Acceleration && TurnRate == other.TurnRate &&
            Lifetime == other.Lifetime && MaxPath == other.MaxPath && MaxHP == other.MaxHP &&
            ProximityRadius == other.ProximityRadius && BlastRadius == other.BlastRadius &&
            ReacquireAngle == other.ReacquireAngle && SaveWhenActive == other.SaveWhenActive;

        public override bool Equals(object obj) => obj is GuidedParameters other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Family, Fuse, MaxSpeed, Acceleration, MaxHP, BlastRadius);

        public static bool Positive(float value) => float.IsFinite(value) && value > 0;
        public static bool ValidCone(float value) => float.IsFinite(value) && value is >= 0 and <= 180;
    }

    public readonly struct GuidedLaunch
    {
        public readonly InstanceId Source, WeaponInstance, OriginalTarget;
        public readonly ShipSide Side;
        public readonly ShotOrigin Origin;
        public readonly DefinitionId Model, Installation;
        public readonly int Barrel, Calibre;
        public readonly double3 Position, Direction, InitialDirection, Velocity;
        public readonly float LaunchRange, ShieldF, HullHP;
        public readonly double ShotCostMJ, RoundsPerMinute;
        public readonly GuidedParameters Parameters;

        public GuidedLaunch(InstanceId source, ShipSide side, ShotOrigin origin, DefinitionId model,
            DefinitionId installation, InstanceId weaponInstance, int barrel, int calibre, InstanceId target,
            double3 position, double3 direction, double3 carrierVelocity, float launchRange,
            float shieldF, float hullHP, in GuidedParameters parameters, double shotCostMJ, double roundsPerMinute)
        {
            Source = source;
            Side = side;
            Origin = origin;
            Model = model;
            Installation = installation;
            WeaponInstance = weaponInstance;
            Barrel = barrel;
            Calibre = calibre;
            OriginalTarget = target;
            Position = position;
            Direction = direction;
            Velocity = carrierVelocity + direction * parameters.InitialSpeed;
            InitialDirection = math.normalizesafe(Velocity, direction);
            LaunchRange = launchRange;
            ShieldF = shieldF;
            HullHP = hullHP;
            Parameters = parameters;
            ShotCostMJ = shotCostMJ;
            RoundsPerMinute = roundsPerMinute;
        }

        internal Projectile Begin() => new()
        {
            Source = Source, Side = Side, Origin = Origin, Style = ProjectileStyle.Cannon,
            Position = Position, Velocity = Velocity, Lifetime = Parameters.Lifetime,
            Shield = ShieldF, Hull = HullHP
        };
    }

    public readonly struct GuidedSnapshot
    {
        public readonly InstanceId Id, Target;
        public readonly GuidedLaunch Launch;
        public readonly double3 Position, Velocity, Direction;
        public readonly double Lifetime, Path;
        public readonly float HP;
        public readonly bool ReacquireUsed;
        public readonly EndReason? End;
        public bool Active => Id.IsValid && !End.HasValue;
        public bool IsGuided => Target.IsValid;
        public float MaxHP => Launch.Parameters.MaxHP;

        internal GuidedSnapshot(in Projectile shot)
        {
            var flight = shot.Guided;
            Id = shot.Id;
            Target = flight.Target;
            Launch = flight.Launch;
            Position = shot.Position;
            Velocity = shot.Velocity;
            Direction = flight.Direction;
            Lifetime = shot.Lifetime;
            Path = flight.Path;
            HP = flight.HP;
            ReacquireUsed = flight.ReacquireUsed;
            End = flight.End;
        }
    }

    internal sealed class GuidedFlight
    {
        internal readonly GuidedLaunch Launch;
        internal InstanceId Target;
        internal double3 Direction;
        internal double Path;
        internal float HP;
        internal bool ReacquireUsed;
        internal EndReason? End;

        internal GuidedFlight(in GuidedLaunch launch)
        {
            Launch = launch;
            Target = launch.OriginalTarget;
            Direction = launch.InitialDirection;
            HP = launch.Parameters.MaxHP;
        }

        internal void Steer(ref Projectile shot, in Body target)
        {
            var targetVelocity = (target.End - target.Start) / ContinuousContact.Step;
            shot.Velocity = SteeredVelocity(Launch.Parameters, Direction, shot.Velocity, target.Start - shot.Position,
                targetVelocity, shot.Lifetime, Path, ContinuousContact.Step, out var direction);
            Direction = direction;
        }

        internal static double3 SteeredVelocity(in GuidedParameters settings, double3 direction, double3 velocity,
            double3 offset, double3 targetVelocity, double lifetime, double path, double seconds, out double3 nextDirection)
        {
            double speed = math.length(velocity);
            double acceleration = settings.Acceleration * seconds;
            double nextSpeed = speed > settings.MaxSpeed
                ? Math.Max(settings.MaxSpeed, speed - acceleration)
                : Math.Min(settings.MaxSpeed, speed + acceleration);
            var desired = Aim(offset, targetVelocity, nextSpeed, Math.Min(lifetime,
                (settings.MaxPath - path) / nextSpeed), direction);
            nextDirection = RotateTowards(direction, desired, math.radians((double)settings.TurnRate) * seconds);
            return nextDirection * nextSpeed;
        }

        private static double3 Aim(double3 offset, double3 targetVelocity, double speed, double horizon, double3 fallback)
        {
            // Solve |offset + targetVelocity * t| = speed * t for the earliest future point.
            double a = math.lengthsq(targetVelocity) - speed * speed;
            double b = math.dot(offset, targetVelocity);
            double c = math.lengthsq(offset);
            double discriminant = b * b - a * c;
            if (discriminant >= 0 && c > 0)
            {
                double q = -b - (b >= 0 ? 1 : -1) * Math.Sqrt(discriminant);
                double first = a == 0 ? double.PositiveInfinity : q / a;
                double second = q == 0 ? double.PositiveInfinity : c / q;
                double time = Math.Min(PositiveTime(first), PositiveTime(second));
                if (double.IsFinite(time) && time <= horizon)
                    return math.normalizesafe(offset + targetVelocity * time, fallback);
            }
            return math.normalizesafe(offset, fallback);
        }

        private static double PositiveTime(double value) => value > 0 ? value : double.PositiveInfinity;

        private static double3 RotateTowards(double3 from, double3 to, double maximum)
        {
            var cross = math.cross(from, to);
            double sine = math.length(cross);
            double cosine = math.clamp(math.dot(from, to), -1, 1);
            if (Math.Atan2(sine, cosine) <= maximum)
                return to;
            var axis = sine > 1e-14 ? cross / sine : math.normalize(math.cross(from,
                Math.Abs(from.x) < 0.9 ? new double3(1, 0, 0) : new double3(0, 1, 0)));
            return math.normalize(from * Math.Cos(maximum) + math.cross(axis, from) * Math.Sin(maximum));
        }
    }
}
