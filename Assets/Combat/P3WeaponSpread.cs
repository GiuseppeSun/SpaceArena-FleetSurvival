using System;
using Unity.Mathematics;

namespace FleetSurvival.Combat
{
    internal struct P3WeaponSpread
    {
        internal ulong State { get; private set; }

        internal P3WeaponSpread(ulong seed) => State = seed;

        internal double3 Sample(double3 axis, float degrees, out float deviation)
        {
            deviation = 0;
            if (degrees == 0) return axis;

            double sinHalf = Math.Sin(degrees * Math.PI / 360);
            double oneMinusCos = Next() * 2 * sinHalf * sinHalf;
            double phi = 2 * Math.PI * Next();
            double sine = Math.Sqrt(oneMinusCos * (2 - oneMinusCos));
            double cosine = 1 - oneMinusCos;
            var reference = Math.Abs(axis.y) < 0.9 ? new double3(0, 1, 0) : new double3(1, 0, 0);
            var tangent = math.normalize(math.cross(reference, axis));
            var bitangent = math.cross(axis, tangent);
            deviation = (float)(Math.Atan2(sine, cosine) * (180 / Math.PI));
            return math.normalize(cosine * axis + sine * (Math.Cos(phi) * tangent + Math.Sin(phi) * bitangent));
        }

        private double Next()
        {
            // SplitMix64 state is explicit and copied before each tentative volley.
            unchecked
            {
                State += 0x9E3779B97F4A7C15UL;
                ulong z = State;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return ((z ^ (z >> 31)) >> 11) * (1d / (1UL << 53));
            }
        }
    }
}
