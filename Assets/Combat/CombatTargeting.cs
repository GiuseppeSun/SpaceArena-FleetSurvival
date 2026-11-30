using System;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal enum CombatTask { Engage, DefendArea }

    // This is the complete view of other ships passed to the AI.
    internal readonly struct CombatContact
    {
        internal readonly InstanceId Id;
        internal readonly ShipSide Side;
        internal readonly ShipContactClass Class;
        internal readonly Vector3 Position, Velocity;
        internal readonly float Radius, HalfLength;
        internal readonly bool Available, StationaryBase;

        internal CombatContact(InstanceId id, ShipSide side, ShipContactClass hullClass,
            Vector3 position, Vector3 velocity, float radius, float halfLength, bool available, bool stationaryBase = false)
        {
            Id = id;
            Side = side;
            Class = hullClass;
            Position = position;
            Velocity = velocity;
            Radius = radius;
            HalfLength = halfLength;
            Available = available;
            StationaryBase = stationaryBase;
        }

        internal CombatContact ForAim(Vector3 from, Bounds obstacle)
        {
            if (!StationaryBase)
                return this;
            var surface = obstacle.ClosestPoint(from);
            var point = Vector3.MoveTowards(surface, obstacle.center, 2f);
            return new CombatContact(Id, Side, Class, point, Velocity, Radius, 0f, Available, true);
        }

        internal static CombatContact Observe(ShipSnapshot ship, ShipContactClass hullClass,
            double arenaRadius = ContinuousContact.Arena, bool stationaryBase = false)
        {
            var pose = ship.Kinematics;
            var hull = ship.Stats.Motion;
            return new CombatContact(ship.Id, ship.Side, hullClass, pose.Position, pose.LinearVelocity,
                hull.RadiusMetres, hull.LengthMetres * 0.5f,
                ship.Resources.LifeStatus == ShipLifeStatus.Alive &&
                pose.Position.sqrMagnitude <= arenaRadius * arenaRadius, stationaryBase);
        }
    }

    internal sealed class CombatBlockers
    {
        private CombatContact[] player = Array.Empty<CombatContact>();
        private CombatContact[] enemy = Array.Empty<CombatContact>();
        private int playerCount, enemyCount;

        internal void Refresh(ReadOnlySpan<CombatContact> contacts)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.BlockerCollection);
#endif
            playerCount = enemyCount = 0;
            foreach (ref readonly var contact in contacts)
            {
                if (!contact.Available || contact.Class != ShipContactClass.Large || contact.StationaryBase)
                    continue;
                if (contact.Side == ShipSide.Player)
                    Append(ref player, ref playerCount, contact);
                else
                    Append(ref enemy, ref enemyCount, contact);
            }
        }

        internal ReadOnlySpan<CombatContact> For(ShipSide side) =>
            side == ShipSide.Player ? player.AsSpan(0, playerCount) : enemy.AsSpan(0, enemyCount);

        private static void Append(ref CombatContact[] buffer, ref int count, in CombatContact contact)
        {
            if (count == buffer.Length)
                Array.Resize(ref buffer, Math.Max(4, checked(buffer.Length * 2)));
            buffer[count++] = contact;
        }
    }

    internal static class CombatTargeting
    {
        internal static CombatContact Select(CombatContact own, InstanceId current, ReadOnlySpan<CombatContact> contacts,
            CombatTask task, Vector3 defendedPoint)
        {
            CombatContact best = default;
            float bestCost = float.PositiveInfinity;
            foreach (var contact in contacts)
            {
                if (!contact.Available || contact.Side == own.Side)
                    continue;
                if (contact.Id == current)
                    return contact;

                float cost = Cost(own, contact, task, defendedPoint);

                if (cost < bestCost || (cost == bestCost && contact.Id.Value < best.Id.Value))
                {
                    best = contact;
                    bestCost = cost;
                }
            }
            return best;
        }

        internal static float Cost(in CombatContact own, in CombatContact contact, CombatTask task,
            Vector3 defendedPoint)
        {
            float cost = Vector3.Distance(own.Position, contact.Position);
            if (task == CombatTask.DefendArea)
                cost += 0.25f * Vector3.Distance(defendedPoint, contact.Position);
            if (own.Class != contact.Class)
                cost += 60f;
            return cost;
        }

        internal static bool HasFiringLine(Vector3 muzzle, Vector3 velocity, in CombatContact target,
            FixedGun gun, ReadOnlySpan<CombatContact> blockers, Bounds obstacle,
            double arenaRadius = ContinuousContact.Arena, InstanceId source = default)
        {
#if FS_TECH_01_PROFILE
            using var probe = new FleetTechProbe(FleetTechProbe.Section.FiringLine);
#endif
            if ((double)muzzle.x * muzzle.x + (double)muzzle.y * muzzle.y + (double)muzzle.z * muzzle.z >
                arenaRadius * arenaRadius)
                return false;
            var ray = new Ray(muzzle, velocity.normalized);
            float time;
            if (target.StationaryBase)
            {
                if (obstacle.Contains(muzzle) || !obstacle.IntersectRay(ray, out float entry))
                    return false;
                time = entry / velocity.magnitude;
                if (!(time > 0f && time <= gun.Lifetime))
                    return false;
            }
            else
            {
                var offset = target.Position - muzzle;
                if (offset.sqrMagnitude > gun.Range * gun.Range)
                    return false;
                var relativeVelocity = velocity - target.Velocity;
                time = Vector3.Dot(offset, relativeVelocity) / relativeVelocity.sqrMagnitude;
                if (!(time > 0f && time <= gun.Lifetime) ||
                    (offset - time * relativeVelocity).sqrMagnitude > target.Radius * target.Radius ||
                    obstacle.Contains(muzzle) ||
                    (obstacle.IntersectRay(ray, out float distance) && distance <= time * velocity.magnitude))
                    return false;
            }
            foreach (ref readonly var contact in blockers)
                if (contact.Available && CombatNavigation.CrossesSphere(muzzle - contact.Position,
                    (velocity - contact.Velocity) * time, contact.HalfLength) && (!source.IsValid || contact.Id != source))
                    return false;
            return true;
        }
    }

    internal readonly struct FixedGun
    {
        internal readonly int Tier;
        internal readonly float Speed;
        internal readonly double FlightLifetime, IntervalMilliseconds;
        internal readonly float CostJoules, ShieldDamageMegajoules, HullDamage;
        internal readonly ProjectileStyle Style;
        internal float Lifetime => (float)FlightLifetime;
        internal float Range => (float)(Speed * FlightLifetime);

        internal FixedGun(int tier, float speed, double lifetime, double intervalMilliseconds = Laser.IntervalMilliseconds,
            float costJoules = Laser.CostJoules, float shieldDamageMegajoules = Laser.ShieldDamageMegajoules,
            float hullDamage = Laser.HullDamage, ProjectileStyle style = ProjectileStyle.Laser)
        {
            Tier = tier;
            Speed = speed;
            FlightLifetime = lifetime;
            IntervalMilliseconds = intervalMilliseconds;
            CostJoules = costJoules;
            ShieldDamageMegajoules = shieldDamageMegajoules;
            HullDamage = hullDamage;
            Style = style;
        }

        internal static Vector3 Muzzle(ShipKinematics pose, HullMotion hull) =>
            pose.Position + pose.Orientation * Vector3.forward * (hull.LengthMetres * 0.5f + 0.5f);

        internal bool TryAim(ShipKinematics pose, HullMotion hull, CombatContact target, out Vector3 direction)
        {
            bool found = InterceptSolver.TrySolve(target.Position - Muzzle(pose, hull),
                target.Velocity - pose.LinearVelocity, Speed, Lifetime, out var aim);
            direction = aim.Direction;
            return found;
        }

    }
}
