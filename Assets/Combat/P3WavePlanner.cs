using System;
using System.Collections.Generic;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal enum P3WaveProfile { Patrol, Mixed, SoloBoss, EscortBoss, BossGroup }

    internal sealed record P3EnemyDesign(string Key, int Hull, int FirstWave, FrozenRating Rating,
        bool Boss = false, IReadOnlyList<string> Modules = null);
    internal sealed record P3WaveEntry(int Id, P3EnemyDesign Design, int Direction);
    internal sealed record P3WavePlan(int Number, P3WaveProfile Profile, decimal Budget, decimal Unspent,
        bool Final, IReadOnlyList<P3WaveEntry> Entries);
    internal sealed record P3WaveRules(int FinalWave, int BossEvery, int ManifestLimit,
        decimal FirstBudget, decimal PerWave, decimal EndlessGrowth, decimal PerDifficulty,
        decimal BossFactor, decimal FinalFactor, decimal EscortFactor = 1m, decimal GroupFactor = 1m,
        uint Version = 1);

    internal static class P3WavePlanner
    {
        internal static P3WavePlan Generate(int seed, int number, int difficulty, bool endless,
            P3WaveRules rules, IEnumerable<P3EnemyDesign> catalog)
        {
            if (number < 1 || difficulty < 1 || rules.FinalWave < 1 || rules.BossEvery < 1 ||
                rules.ManifestLimit < 3 || rules.FirstBudget <= 0 || rules.PerWave < 0 ||
                rules.PerDifficulty < 0 || rules.EndlessGrowth < 0 || rules.BossFactor < 1 ||
                rules.FinalFactor < 1 || rules.EscortFactor <= 0 || rules.GroupFactor <= 0 ||
                rules.Version == 0 || endless != (number > rules.FinalWave))
                throw new ArgumentOutOfRangeException(nameof(number));
            var designs = catalog.Where(d => d.FirstWave <= number)
                .Select(d => d.Modules == null ? d : d with { Modules = Array.AsReadOnly(d.Modules.ToArray()) })
                .OrderBy(d => d.Key, StringComparer.Ordinal).ToArray();
            if (designs.Any(d => string.IsNullOrEmpty(d.Key) || d.Rating == null || d.Hull < 0 || d.Hull > 6) ||
                designs.Select(d => d.Key).Distinct().Count() != designs.Length)
                throw new ArgumentException("Invalid enemy catalog.", nameof(catalog));

            var random = new P3WaveRandom(seed, number, difficulty, rules.Version);
            bool final = number == rules.FinalWave;
            bool boss = final || number % rules.BossEvery == 0;
            var profile = boss ? (P3WaveProfile)(2 + random.Index(3)) : (P3WaveProfile)random.Index(2);
            decimal target = (rules.FirstBudget + (Math.Min(number, rules.FinalWave) - 1) * rules.PerWave +
                Math.Max(0, number - rules.FinalWave) * rules.EndlessGrowth) *
                (1 + (difficulty - 1) * rules.PerDifficulty);
            decimal profileFactor = profile switch
            {
                P3WaveProfile.EscortBoss => rules.EscortFactor,
                P3WaveProfile.BossGroup => rules.GroupFactor,
                _ => 1m
            };
            decimal budget = boss ? decimal.Floor(target * rules.BossFactor * profileFactor * (final ? rules.FinalFactor : 1)) :
                decimal.Round(target * (.90m + random.Index(21) / 100m), 0);
            if (!boss)
            {
                decimal minimum = decimal.Ceiling(target * .90m);
                decimal maximum = decimal.Floor(target * 1.10m);
                if (minimum > maximum) throw new InvalidOperationException("No integral budget within variance.");
                budget = Math.Max(minimum, Math.Min(maximum, budget));
            }

            int directions = profile switch
            {
                P3WaveProfile.Patrol or P3WaveProfile.SoloBoss => 1,
                P3WaveProfile.EscortBoss or P3WaveProfile.BossGroup => 2,
                _ => 4
            };
            int startDirection = random.Index(4);
            var entries = new List<P3WaveEntry>();
            decimal remaining = budget;
            var ordinary = designs.Where(d => !d.Boss).ToArray();
            var bosses = designs.Where(d => d.Boss).ToArray();
            decimal escort = profile == P3WaveProfile.EscortBoss ? Cheapest(ordinary) : 0;
            int bossCount = profile == P3WaveProfile.BossGroup ? 2 : boss ? 1 : 0;
            for (int i = 0; i < bossCount; i++)
                Add(Choose(bosses, remaining - escort - Cheapest(bosses) * (bossCount - i - 1)));
            if (!boss || profile == P3WaveProfile.EscortBoss)
            {
                if (profile == P3WaveProfile.Patrol)
                {
                    int hull = Choose(ordinary, remaining).Hull;
                    ordinary = ordinary.Where(d => d.Hull == hull).ToArray();
                }
                while (entries.Count < rules.ManifestLimit && ordinary.Any(d => d.Rating.Units <= remaining))
                    Add(Choose(ordinary, remaining));
            }
            if (entries.Count == 0) throw new InvalidOperationException("No enemy fits the wave budget.");
            return new P3WavePlan(number, profile, budget, remaining, final, entries.AsReadOnly());

            P3EnemyDesign Choose(IEnumerable<P3EnemyDesign> source, decimal available)
            {
                var fitting = source.Where(d => d.Rating.Units <= available).ToArray();
                if (fitting.Length == 0) throw new InvalidOperationException("No enemy fits the selected profile.");
                return fitting[random.Index(fitting.Length)];
            }

            void Add(P3EnemyDesign design)
            {
                remaining -= design.Rating.Units;
                int direction = (startDirection + (entries.Count % directions) * (4 / directions)) % 4;
                entries.Add(new P3WaveEntry(entries.Count + 1, design, direction));
            }
        }

        private static decimal Cheapest(P3EnemyDesign[] designs) =>
            designs.Length > 0 ? designs.Min(d => d.Rating.Units) :
            throw new InvalidOperationException("Missing enemy design for profile.");
    }

    // Versioned independent streams keep loot draws from changing wave composition.
    internal struct P3WaveRandom
    {
        private ulong state;
        internal ulong State => state;
        internal static P3WaveRandom Restore(ulong saved) => new() { state = saved };
        internal P3WaveRandom(int seed, int wave, int subject, uint stream)
        {
            state = (uint)seed;
            state = Mix(state ^ ((ulong)(uint)wave << 32));
            state = Mix(state ^ (uint)subject ^ ((ulong)stream << 32));
        }

        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        internal int Index(int count)
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                return (int)(Mix(state) % (uint)count);
            }
        }
    }
}
