using System;
using FleetSurvival.Core;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal readonly struct RetreatPolicy
    {
        internal static readonly RetreatPolicy Allied = new(20, 80, 10, 60);
        internal const int DirectionTicks = 25;
        internal const float BoundaryMargin = 600f;
        private const int NearbyLimit = 6;
        private const float NearbyRange = 3500f;
        private readonly bool enabled;
        private readonly int shieldLow, shieldHigh, energyLow, energyHigh;

        internal RetreatPolicy(int shieldLow, int shieldHigh, int energyLow, int energyHigh)
        {
            enabled = true;
            this.shieldLow = shieldLow;
            this.shieldHigh = shieldHigh;
            this.energyLow = energyLow;
            this.energyHigh = energyHigh;
        }

        internal bool ShouldRetreat(in ShipSnapshot ship, bool retreating)
        {
            if (!enabled || ship.Side != ShipSide.Player)
                return false;
            var stats = ship.Stats;
            var resources = ship.Resources;
            return Check(resources.Shield, stats.MaxShield, shieldLow, shieldHigh, retreating) ||
                Check(resources.WeaponEnergyJoules, stats.MaxWeaponEnergyJoules, energyLow, energyHigh, retreating);
        }

        private static bool Check(float amount, float capacity, int low, int high, bool retreating)
        {
            if (capacity <= 0f)
                return false;

            // Compare percentages without rounding the thresholds, including the exact boundary values.
            double scaled = (double)amount * 100d;
            return retreating ? scaled < (double)capacity * high : scaled <= (double)capacity * low;
        }

        internal static Vector3 Direction(in CombatContact own, ReadOnlySpan<CombatContact> contacts, Vector3 fallback)
        {
            Span<int> nearest = stackalloc int[NearbyLimit];
            Span<float> ranges = stackalloc float[NearbyLimit];
            int count = 0;
            for (int i = 0; i < contacts.Length; i++)
            {
                ref readonly var contact = ref contacts[i];
                if (!contact.Available || contact.Side == own.Side)
                    continue;
                float range = (contact.Position - own.Position).sqrMagnitude;
                if (range > NearbyRange * NearbyRange)
                    continue;

                int index = count;
                while (index > 0 && (range < ranges[index - 1] ||
                    (range == ranges[index - 1] && contact.Id.Value < contacts[nearest[index - 1]].Id.Value)))
                    index--;
                if (index == NearbyLimit)
                    continue;
                count = Math.Min(count + 1, NearbyLimit);
                for (int j = count - 1; j > index; j--)
                {
                    nearest[j] = nearest[j - 1];
                    ranges[j] = ranges[j - 1];
                }
                nearest[index] = i;
                ranges[index] = range;
            }

            if (count == 0)
                return fallback;

            var pressure = Vector3.zero;
            float total = 0f;
            for (int i = 0; i < count; i++)
            {
                var offset = contacts[nearest[i]].Position - own.Position;
                float weight = 1f / Mathf.Max(50f, Mathf.Sqrt(ranges[i]));
                pressure += offset.normalized * weight;
                total += weight;
            }

            if (pressure.sqrMagnitude > total * total * 0.0025f)
                return -pressure.normalized;

            var lateral = CombatNavigation.Perpendicular(contacts[nearest[0]].Position - own.Position);
            return Vector3.Dot(lateral, pressure) <= 0f ? lateral : -lateral;
        }
    }
}
