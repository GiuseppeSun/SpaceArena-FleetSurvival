using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class P3AiGeometry
    {
        private readonly List<(double Distance, long Id, double3 Direction)> threats = new();

        internal static double Distance(Vector3 from, Vector3 to) =>
            math.length(Difference(from, to));

        private static double3 Difference(Vector3 from, Vector3 to) =>
            new((double)to.x - from.x, (double)to.y - from.y, (double)to.z - from.z);

        internal Vector3 Retreat(in P3AiContact source, IReadOnlyList<P3AiContact> contacts, P3AiProfile profile)
        {
            threats.Clear();
            foreach (var other in contacts)
            {
                if (other.Ship.Side == source.Ship.Side)
                    continue;
                var offset = Difference(other.Ship.Kinematics.Position, source.Ship.Kinematics.Position);
                double distance = math.length(offset);
                if (distance > 1e-8 && distance <= profile.ThreatRadius)
                    threats.Add((distance, other.Ship.Id.Value, offset / distance));
            }
            if (threats.Count == 0)
                return Vector3.zero;

            threats.Sort((a, b) => a.Distance == b.Distance ? a.Id.CompareTo(b.Id) : a.Distance.CompareTo(b.Distance));
            double3 sum = default;
            double referenceDistance = Math.Max(threats[0].Distance, profile.MinimumThreatDistance);
            for (int i = 0; i < Math.Min(profile.ThreatCount, threats.Count); i++)
            {
                var threat = threats[i];
                sum += threat.Direction * (referenceDistance / Math.Max(threat.Distance, profile.MinimumThreatDistance));
            }
            return (Vector3)(float3)(math.lengthsq(sum) > 1e-16 ? math.normalize(sum) : threats[0].Direction);
        }

        internal static Quaternion PreferredOrientation(in P3AiContact source, Vector3 target, P3Battery battery,
            InstallationCalibre calibre)
        {
            var pose = source.Ship.Kinematics;
            var best = pose.Orientation;
            int bestScore = ScoreOrientation(source, target, battery, calibre, best);
            float bestTurn = 0;
            var delta = Difference(pose.Position, target);
            if (math.lengthsq(delta) < 1e-12)
                return best;
            var towards = (Vector3)(float3)math.normalize(delta);
            var up = Mathf.Abs(Vector3.Dot(towards, Vector3.up)) < 0.99f ? Vector3.up : Vector3.forward;
            var facing = Quaternion.LookRotation(towards, up);
            for (int index = 0; index < 8; index++)
            {
                var candidate = facing * Quaternion.Euler(0, index * 45f, 0);
                int score = ScoreOrientation(source, target, battery, calibre, candidate);
                float turn = Quaternion.Angle(pose.Orientation, candidate);
                if (score > bestScore || score == bestScore && turn < bestTurn - 0.001f)
                {
                    best = candidate;
                    bestScore = score;
                    bestTurn = turn;
                }
            }
            return best;
        }

        private static int ScoreOrientation(in P3AiContact source, Vector3 target, P3Battery battery,
            InstallationCalibre calibre, Quaternion orientation)
        {
            int score = 0;
            foreach (var mount in battery.Mounts)
                if (mount.EquippedWeapon?.Model.Calibre == calibre)
                    score += AvailableBarrels(source, target, mount, orientation, respectRange: false);
            return score;
        }

        internal static int AvailableBarrels(in P3AiContact source, Vector3 target, P3Mount mount,
            Quaternion orientation, bool respectRange)
        {
            var weapon = mount.EquippedWeapon;
            if (weapon == null)
                return 0;

            var worldOffset = Difference(source.Ship.Kinematics.Position, target);
            double distance = math.length(worldOffset);
            if (distance < 1e-6)
                return 0;

            // Limit the conversion to metres representable by the single precision installation geometry.
            var inverse = Quaternion.Inverse(orientation);
            var targetOffset = inverse * ((Vector3)(float3)(worldOffset / distance) * (float)Math.Min(distance, 1e20));
            var definition = mount.Definition;
            var frame = definition.Orientation;
            var pivot = definition.Position + frame * definition.TraversePivot;
            var offset = targetOffset - pivot;
            // Keep the length computation stable even when strategic centres are very far apart.
            double length = Math.Sqrt((double)offset.x * offset.x + (double)offset.y * offset.y + (double)offset.z * offset.z);
            float range = weapon.Stats.RangeMetres;
            if (length < 0.001 || respectRange && length > range)
                return 0;
            var axis = offset / (float)length;
            var localAim = Quaternion.Inverse(frame) * axis;
            if (!P3MountAim.Contains(definition, localAim))
                return 0;
            var barrelFrame = frame * Quaternion.LookRotation(localAim, Vector3.up);
            var center = source.LocalColliderCenter;
            var half = source.ColliderHalfSize;
            int available = 0;
            for (int i = 0; i < definition.Barrels; i++)
            {
                if (mount.At(i) == null)
                    continue;
                var breech = pivot + barrelFrame * definition.BreechOffset(i) - center;
                var muzzle = pivot + barrelFrame * definition.MuzzleOffset(i) - center;
                if (!P3OwnHullLine.BlockedLocal(breech, muzzle - breech, half) &&
                    !P3OwnHullLine.BlockedLocal(muzzle, axis * range, half))
                    available++;
            }
            return available;
        }
    }
}
