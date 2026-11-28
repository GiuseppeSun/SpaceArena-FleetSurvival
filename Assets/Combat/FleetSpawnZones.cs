using System;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class FleetSpawnZones
    {
        private const float HalfSeparation = 7500f;
        private const float LatticeSpacing = 90f;
        private static readonly Vector3 Size = new(3600f, 320f, 800f);
        private readonly System.Random random;
        private readonly Collider[] overlap = new Collider[1];

        internal FleetSpawnZones(int? seed) =>
            random = seed.HasValue ? new System.Random(seed.Value) : new System.Random();

        internal static Bounds Zone(ShipSide side) =>
            new(Vector3.forward * (side == ShipSide.Player ? -HalfSeparation : HalfSeparation), Size);

        internal ShipKinematics FindFree(MovementSimulation movement, ShipSide side, HullMotion hull,
            Vector3? previousPosition = null)
        {
            var orientation = side == ShipSide.Player ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
            var zone = Zone(side);
            var hullExtents = new Vector3(hull.RadiusMetres, hull.RadiusMetres, hull.LengthMetres * 0.5f);
            var min = zone.min + hullExtents;
            var max = zone.max - hullExtents;
            Physics.SyncTransforms();
            for (int i = 0; i < 64; i++)
            {
                var point = new Vector3(Sample(min.x, max.x), Sample(min.y, max.y), Sample(min.z, max.z));
                if (IsFree(point))
                    return new ShipKinematics(point, orientation, Vector3.zero, Vector3.zero);
            }

            // Widely separated points leave spare candidates even when the whole fleet is inside a zone.
            int columns = 1 + Mathf.FloorToInt((max.x - min.x) / LatticeSpacing);
            int levels = 1 + Mathf.FloorToInt((max.y - min.y) / LatticeSpacing);
            int rows = 1 + Mathf.FloorToInt((max.z - min.z) / LatticeSpacing);
            int count = columns * levels * rows;
            int start = random.Next(count);
            for (int i = 0; i < count; i++)
            {
                int cell = (start + i) % count;
                var point = min + LatticeSpacing * new Vector3(cell % columns, cell / columns % levels,
                    cell / (columns * levels));
                if (IsFree(point))
                    return new ShipKinematics(point, orientation, Vector3.zero, Vector3.zero);
            }
            throw new InvalidOperationException("No free position in the B04 spawn zone.");

            bool IsFree(Vector3 point) => (!previousPosition.HasValue || point != previousPosition.Value) &&
                movement.IsSpawnFree(point, orientation, hull, overlap);
        }

        private float Sample(float min, float max) => Mathf.Lerp(min, max, (float)random.NextDouble());
    }
}
