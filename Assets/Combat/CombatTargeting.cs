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
        internal readonly bool Available;

        internal CombatContact(InstanceId id, ShipSide side, ShipContactClass hullClass,
            Vector3 position, Vector3 velocity, float radius, float halfLength, bool available)
        {
            Id = id;
            Side = side;
            Class = hullClass;
            Position = position;
            Velocity = velocity;
            Radius = radius;
            HalfLength = halfLength;
            Available = available;
        }

        internal static CombatContact Observe(ShipSnapshot ship, ShipContactClass hullClass)
        {
            var pose = ship.Kinematics;
            var hull = ship.Stats.Motion;
            return new CombatContact(ship.Id, ship.Side, hullClass, pose.Position, pose.LinearVelocity,
                hull.RadiusMetres, hull.LengthMetres * 0.5f,
                ship.Resources.LifeStatus == ShipLifeStatus.Alive &&
                pose.Position.sqrMagnitude <= ContinuousContact.Arena * ContinuousContact.Arena);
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

                float cost = Vector3.Distance(own.Position, contact.Position);
                if (task == CombatTask.DefendArea)
                    cost += 0.25f * Vector3.Distance(defendedPoint, contact.Position);
                if (own.Class != contact.Class)
                    cost += 60f;

                if (cost < bestCost || (cost == bestCost && contact.Id.Value < best.Id.Value))
                {
                    best = contact;
                    bestCost = cost;
                }
            }
            return best;
        }
    }

    internal readonly struct FixedGun
    {
        internal readonly int Tier;
        internal readonly float Speed, Lifetime;
        internal float Range => Speed * Lifetime;

        internal FixedGun(int tier, float speed, float lifetime)
        {
            Tier = tier;
            Speed = speed;
            Lifetime = lifetime;
        }

        internal static FixedGun MainBattery(ReadOnlySpan<FixedGun> installed)
        {
            FixedGun main = default;
            foreach (var gun in installed)
                if (gun.Tier > main.Tier || (gun.Tier == main.Tier && gun.Range > main.Range))
                    main = gun;
            return main;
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

        internal bool CanFire(ShipKinematics pose, HullMotion hull, CombatContact own, CombatContact target,
            ReadOnlySpan<CombatContact> contacts, Bounds obstacle)
        {
            var muzzle = Muzzle(pose, hull);
            var offset = target.Position - muzzle;
            if (offset.sqrMagnitude > Range * Range)
                return false;

            var velocity = pose.LinearVelocity + pose.Orientation * Vector3.forward * Speed;
            var relativeVelocity = velocity - target.Velocity;
            float time = Vector3.Dot(offset, relativeVelocity) / relativeVelocity.sqrMagnitude;
            if (!(time > 0f && time <= Lifetime) ||
                (offset - time * relativeVelocity).sqrMagnitude > target.Radius * target.Radius)
                return false;

            var ray = new Ray(muzzle, velocity.normalized);
            if (obstacle.IntersectRay(ray, out float distance) && distance <= time * velocity.magnitude)
                return false;
            foreach (var contact in contacts)
            {
                if (!contact.Available || contact.Id == own.Id || contact.Side != own.Side ||
                    contact.Class != ShipContactClass.Large)
                    continue;
                if (CombatNavigation.CrossesSphere(muzzle - contact.Position, (velocity - contact.Velocity) * time,
                    contact.HalfLength))
                    return false;
            }
            return true;
        }
    }
}
