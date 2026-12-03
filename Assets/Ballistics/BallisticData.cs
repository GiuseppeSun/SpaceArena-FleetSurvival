using System;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Ballistics
{
    public enum Algorithm { Exhaustive, Grid }
    public enum EndReason { Hit, Obstacle, Lifetime, Boundary, Proximity, MaxPath, Intercepted }
    public enum ShotOrigin { Diagnostic, Manual, Automatic }
    public enum ShipContactClass { Small, Large }

    public enum ProjectileStyle { Laser, Cannon, Autocannon, CannonDreadnought }

    public struct Projectile
    {
        public InstanceId Id, Source;
        public ShipSide Side;
        public ShotOrigin Origin;
        public ProjectileStyle Style;
        public double3 Position, Velocity;
        public double Lifetime;
        public float Shield, Hull;
        public OrdinaryFlight Ordinary;
        internal GuidedFlight Guided;
        public bool IsGuided => Guided != null;
    }

    public sealed class OrdinaryFlight
    {
        public InstanceId Id { get; }
        public OrdinaryShot Launch { get; }

        internal OrdinaryFlight(InstanceId id, in OrdinaryShot launch)
        {
            Id = id;
            Launch = launch;
        }
    }

    public readonly struct OrdinaryShot
    {
        public readonly InstanceId Source, WeaponInstance;
        public readonly ShipSide Side;
        public readonly ShotOrigin Origin;
        public readonly DefinitionId Model, Installation;
        public readonly int Barrel, Calibre;
        public readonly double3 Position, Direction, Velocity;
        public readonly float ShieldF, HullHP, Speed, Range, Spread, Deviation;
        public readonly ProjectileStyle Style;
        public double Lifetime => (double)Range / Speed;

        public OrdinaryShot(InstanceId source, ShipSide side, ShotOrigin origin, DefinitionId model,
            DefinitionId installation, InstanceId weaponInstance, int barrel, int calibre, double3 position,
            double3 direction, double3 carrierVelocity, float speed, float range, float spread, float deviation,
            float shieldF, float hullHP, ProjectileStyle style)
        {
            Source = source;
            Side = side;
            Origin = origin;
            Model = model;
            Installation = installation;
            WeaponInstance = weaponInstance;
            Barrel = barrel;
            Calibre = calibre;
            Position = position;
            Direction = direction;
            Velocity = carrierVelocity + direction * speed;
            Speed = speed;
            Range = range;
            Spread = spread;
            Deviation = deviation;
            ShieldF = shieldF;
            HullHP = hullHP;
            Style = style;
        }

        internal Projectile Begin() => new()
        {
            Source = Source, Side = Side, Origin = Origin, Style = Style,
            Position = Position, Velocity = Velocity, Lifetime = Lifetime, Shield = ShieldF, Hull = HullHP
        };
    }

    public struct FlightEnd : IComparable<FlightEnd>
    {
        public Projectile Shot;
        public InstanceId Target;
        public EndReason Reason;
        public int Tick;
        public double Time;
        public double3 Normal;
        public GuidedSnapshot? Guided => Shot.IsGuided ? new GuidedSnapshot(Shot) : null;
        public int CompareTo(FlightEnd other)
        {
            int order = Time.CompareTo(other.Time);
            if (order != 0)
                return order;
            order = Shot.Id.Value.CompareTo(other.Shot.Id.Value);
            return order == 0 ? Target.Value.CompareTo(other.Target.Value) : order;
        }
    }

    public struct Body
    {
        public InstanceId Id { get; private set; }
        public ShipSide Side { get; private set; }
        public bool IsBox { get; private set; }
        public bool IsArmedBase { get; private set; }
        public bool IsOrientedBox { get; private set; }
        public ShipContactClass ShipClass { get; private set; }
        public double3 Start, End, Min, Max;
        public double Radius, HalfSegment;
        internal double3 Axis, Spin;
        internal double Angle;
        internal double3 BoxHalf, BoxOffset;
        internal double4 BoxOrientation;

        public static Body OrientedBox(InstanceId id, ShipSide side, double3 start, double3 end,
            Quaternion q0, Quaternion q1, double3 half, double3 offset, ShipContactClass shipClass,
            bool isBase = false)
        {
            if (!id.IsValid || !ValidSide(side) || !Finite(start) || !Finite(end) || !Finite(half) ||
                !math.all(half > 0) || !Finite(offset) || shipClass is not (ShipContactClass.Small or ShipContactClass.Large))
                throw new ArgumentException("Invalid oriented box.");
            double4 a = Unit(q0), b = Unit(q1);
            if (math.dot(a, b) < 0) b = -b;
            var spin = a.w * b.xyz - b.w * a.xyz + math.cross(a.xyz, b.xyz);
            double sine = math.length(spin);
            double radius = math.length(half + math.abs(offset)) + OrientedBoxContact.SpatialTolerance;
            return new Body
            {
                Id = id, Side = side, IsBox = isBase, IsArmedBase = isBase, IsOrientedBox = true,
                ShipClass = shipClass, Start = start, End = end, BoxHalf = half, BoxOffset = offset,
                BoxOrientation = a, Spin = sine > 0 ? spin / sine : new double3(0, 0, 1),
                Angle = 2 * Math.Atan2(sine, math.dot(a, b)),
                Min = math.min(start, end) - radius, Max = math.max(start, end) + radius
            };
        }

        public static Body FromSnapshots(ShipSnapshot start, ShipSnapshot end,
            ShipContactClass shipClass = ShipContactClass.Small)
        {
            if (start.Id != end.Id || start.Resources.LifeStatus != ShipLifeStatus.Alive)
                throw new ArgumentException("Expected snapshots of the same live participant at step start.");
            var hull = start.Stats.Motion;
            return Capsule(start.Id, start.Side, (float3)start.Kinematics.Position, (float3)end.Kinematics.Position,
                start.Kinematics.Orientation, end.Kinematics.Orientation, hull.LengthMetres, hull.RadiusMetres,
                shipClass);
        }

        public static Body Capsule(InstanceId id, ShipSide side, double3 start, double3 end,
            Quaternion q0, Quaternion q1, double length, double radius,
            ShipContactClass shipClass = ShipContactClass.Small)
        {
            if (!id.IsValid || !ValidSide(side) || !(radius > 0 && length >= 2 * radius)
                || !double.IsFinite(length) || !Finite(start) || !Finite(end)
                || shipClass is not (ShipContactClass.Small or ShipContactClass.Large))
                throw new ArgumentException("Invalid capsule.");
            double4 a = Unit(q0), b = Unit(q1);
            if (math.dot(a,b) < 0) b = -b;
            // b * conjugate(a) gives the shortest world-space axis/angle of the slerp.
            var spin = a.w*b.xyz - b.w*a.xyz + math.cross(a.xyz,b.xyz);
            double sine = math.length(spin);
            var forward = new double3(0,0,1);
            var axis = forward + 2*math.cross(a.xyz, math.cross(a.xyz,forward) + a.w*forward);
            return new Body { Id=id, Side=side, ShipClass=shipClass, Start=start, End=end, Radius=radius,
                HalfSegment=length/2-radius, Axis=math.normalize(axis),
                Spin=sine>0 ? spin/sine : forward, Angle=2*Math.Atan2(sine, math.dot(a,b)),
                Min=math.min(start,end)-length/2, Max=math.max(start,end)+length/2 };
        }

        public static Body Box(InstanceId id, double3 min, double3 max)
            => CreateBox(id, min, max, default);

        public static Body DiagnosticBase(InstanceId id, ShipSide side, double3 min, double3 max)
        {
            if (!ValidSide(side))
                throw new ArgumentException("Invalid base side.", nameof(side));
            return CreateBox(id, min, max, side);
        }

        public static Body ArmedBase(InstanceId id, ShipSide side, double3 min, double3 max)
        {
            var body = DiagnosticBase(id, side, min, max);
            body.IsArmedBase = true;
            return body;
        }

        private static Body CreateBox(InstanceId id, double3 min, double3 max, ShipSide side)
        {
            if (!id.IsValid || !Finite(min) || !Finite(max) || !math.all(max>min))
                throw new ArgumentException("Invalid box.");
            return new Body { Id=id, Side=side, IsBox=true, Min=min, Max=max, Start=(min+max)/2, End=(min+max)/2 };
        }

        static double4 Unit(Quaternion q)
        {
            var value = new double4(q.x,q.y,q.z,q.w);
            double length = math.length(value);
            if (!(Math.Abs(length-1) < 0.0001)) throw new ArgumentException("Invalid orientation.");
            return value/length;
        }
        internal static bool Finite(double3 v) => math.all(math.isfinite(v));
        internal static bool ValidSide(ShipSide side) => side == ShipSide.Player || side == ShipSide.Enemy;
    }
}
