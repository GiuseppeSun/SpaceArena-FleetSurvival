using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed record P3Trophy(string Model, int Rarity);

    internal static class P3WaveLoot
    {
        internal static P3Trophy[] Roll(int seed, int wave, P3WaveEntry enemy, IEnumerable<string> moduleCatalog)
        {
            var catalog = moduleCatalog.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (catalog.Length == 0) return Array.Empty<P3Trophy>();
            var equipment = (enemy.Design.Modules ?? Array.Empty<string>()).Where(catalog.Contains)
                .Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var random = new P3WaveRandom(seed, wave, enemy.Id, 2);
            decimal br = enemy.Design.Rating.Units;
            int chance = 10 + (int)Math.Min(75, br / 20);
            int maximum = 1 + (int)Math.Min(2, br / 500);
            var results = new List<P3Trophy>();
            for (int i = 0; i < maximum; i++)
            {
                if (random.Index(100) >= chance) continue;
                var source = equipment.Length > 0 && random.Index(100) < 70 ? equipment : catalog;
                results.Add(new P3Trophy(source[random.Index(source.Length)], Rarity(br, ref random)));
            }
            return results.ToArray();
        }

        internal static P3Trophy BossAward(int seed, P3WavePlan wave, IEnumerable<string> moduleCatalog)
        {
            if ((int)wave.Profile < (int)P3WaveProfile.SoloBoss) return null;
            var catalog = moduleCatalog.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (catalog.Length == 0) return null;
            var random = new P3WaveRandom(seed, wave.Number, 0, 3);
            int rarity = Rarity(wave.Budget - wave.Unspent, ref random);
            return new P3Trophy(catalog[random.Index(catalog.Length)], Math.Max(2, rarity));
        }

        internal static string Blueprint(int seed, int wave, P3WaveEntry enemy, IEnumerable<string> models)
        {
            var random = new P3WaveRandom(seed, wave, enemy.Id, 5);
            int chance = 2 + (int)Math.Min(18, enemy.Design.Rating.Units / 100);
            if (random.Index(100) >= chance) return null;
            var catalog = models.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            return catalog.Length == 0 ? null : catalog[random.Index(catalog.Length)];
        }

        private static int Rarity(decimal br, ref P3WaveRandom random)
        {
            int roll = random.Index(1000);
            int bonus = (int)Math.Min(200, br / 30);
            return roll < 1 + bonus / 20 ? 4 : roll < 15 + bonus / 4 ? 3 :
                roll < 90 + bonus ? 2 : roll < 300 + bonus ? 1 : 0;
        }
    }
}
