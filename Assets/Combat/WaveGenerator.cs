using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FleetSurvival.Combat
{
    internal sealed class WaveGenerator
    {
        [Serializable]
        internal sealed class Settings
        {
            public int version, waveCount, wavesPerDirection, maxDirections, firstCount;
            public double initialBudget, growthMultiplier, minimumBudgetFraction, maximumBudgetFraction,
                singleShipFraction, seniorClassFraction;
            public float minimumDirectionAngle;
            public string firstPreset;
            public ClassData[] classes;
        }

        [Serializable]
        internal sealed class ClassData
        {
            public int hierarchy;
            public string name, hull;
            public PresetData[] presets;
        }

        [Serializable]
        internal sealed class PresetData
        {
            public string id;
            public string[] weapons;
        }

        internal static WaveGenerator Stock => stock.Value;
        private static readonly Lazy<WaveGenerator> stock = new(Load);
        private readonly int version, waveCount, wavesPerDirection, maxDirections, firstCount;
        private readonly double initialBudget, growth, minimumFraction, maximumFraction, singleFraction, seniorFraction;
        private readonly float maximumDirectionDot;
        private readonly (WaveEnemyClass Class, WaveEnemyPreset Preset) first;
        internal IReadOnlyList<WaveEnemyClass> Classes { get; }

        internal WaveGenerator(Settings settings, IEnumerable<WaveEnemyClass> classes)
        {
            if (settings.version <= 0 || settings.waveCount <= 0 || settings.wavesPerDirection <= 0 ||
                settings.maxDirections is < 1 or > 4 || !(settings.minimumDirectionAngle > 0 && settings.minimumDirectionAngle <= 109) ||
                !double.IsFinite(settings.initialBudget) || settings.initialBudget <= 0 ||
                !double.IsFinite(settings.growthMultiplier) || settings.growthMultiplier <= 1 ||
                !(settings.minimumBudgetFraction > 0 && settings.minimumBudgetFraction <= 1) ||
                !double.IsFinite(settings.maximumBudgetFraction) || settings.maximumBudgetFraction < 1 ||
                !(settings.singleShipFraction > 0 && settings.singleShipFraction <= 1) ||
                !(settings.seniorClassFraction > 0 && settings.seniorClassFraction < 1) || settings.firstCount <= 0)
                throw new InvalidOperationException("SurvivalWaves has invalid generator settings.");

            version = settings.version;
            waveCount = settings.waveCount;
            wavesPerDirection = settings.wavesPerDirection;
            maxDirections = settings.maxDirections;
            firstCount = settings.firstCount;
            initialBudget = settings.initialBudget;
            growth = settings.growthMultiplier;
            minimumFraction = settings.minimumBudgetFraction;
            maximumFraction = settings.maximumBudgetFraction;
            singleFraction = settings.singleShipFraction;
            seniorFraction = settings.seniorClassFraction;
            maximumDirectionDot = Mathf.Cos(settings.minimumDirectionAngle * Mathf.Deg2Rad);

            var ordered = classes.OrderByDescending(c => c.Hierarchy).ToArray();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var ranks = new HashSet<int>();
            double lowest = double.PositiveInfinity;
            int largestProjectileSlots = 0;
            foreach (var enemyClass in ordered)
            {
                if (!ranks.Add(enemyClass.Hierarchy) || enemyClass.Presets.Count == 0 || string.IsNullOrWhiteSpace(enemyClass.Name))
                    throw new InvalidOperationException("SurvivalWaves requires unique class ranks and nonempty classes.");
                foreach (var preset in enemyClass.Presets)
                {
                    if (!ids.Add(preset.Id))
                        throw new InvalidOperationException($"Duplicate enemy preset {preset.Id}.");
                    if (preset.Id == settings.firstPreset)
                        first = (enemyClass, preset);
                    lowest = Math.Min(lowest, preset.Rating.Actual);
                    largestProjectileSlots = Math.Max(largestProjectileSlots, preset.ProjectileSlots);
                }
            }
            var maximum = Target(waveCount) * maximumFraction;
            if (first.Preset == null || first.Preset.Rating.Actual > initialBudget * singleFraction ||
                first.Preset.Rating.Actual * firstCount > initialBudget * maximumFraction ||
                lowest > initialBudget * singleFraction || !double.IsFinite(maximum) ||
                maximum / lowest >= int.MaxValue / Math.Max(1, largestProjectileSlots))
                throw new InvalidOperationException("SurvivalWaves cannot form a representable enemy roster with these settings.");
            Classes = Array.AsReadOnly(ordered);
        }

        internal double Target(int number)
        {
            if (number < 1 || number > waveCount)
                throw new ArgumentOutOfRangeException(nameof(number));
            return initialBudget * Math.Pow(growth, number - 1);
        }

        internal WaveManifest Generate(int seed, int number)
        {
            double target = Target(number);
            int directionCount = Math.Min(maxDirections, 1 + (number - 1) / wavesPerDirection);
            var random = new WaveRandom(seed, number, version);
            var directions = MakeDirections(directionCount, ref random);
            if (number == 1)
                return new WaveManifest(number, waveCount, seed, version, target,
                    new[] { new WaveEnemyGroup(first.Class, first.Preset, new[] { firstCount }) }, directions);

            var eligible = new List<(WaveEnemyClass Class, WaveEnemyPreset[] Presets)>();
            foreach (var enemyClass in Classes)
            {
                var presets = enemyClass.Presets.Where(p => p.Rating.Actual <= target * singleFraction).ToArray();
                if (presets.Length > 0)
                    eligible.Add((enemyClass, presets));
            }

            var groups = new List<WaveEnemyGroup>();
            double remaining = target;
            for (int i = 0; i < eligible.Count; i++)
            {
                var (enemyClass, presets) = eligible[i];
                bool last = i == eligible.Count - 1;
                double allocated = last ? remaining : remaining * seniorFraction;
                double available = allocated;
                var counts = new int[presets.Length][];
                var fitting = new int[presets.Length];
                var order = Enumerable.Range(0, directionCount).ToArray();
                for (int j = directionCount - 1; j > 0; j--)
                {
                    int k = random.Index(j + 1);
                    (order[j], order[k]) = (order[k], order[j]);
                }

                int next = 0;
                while (true)
                {
                    int fits = 0;
                    for (int p = 0; p < presets.Length; p++)
                        if (presets[p].Rating.Actual <= available)
                            fitting[fits++] = p;
                    if (fits == 0)
                        break;
                    int selected = fitting[random.Index(fits)];
                    (counts[selected] ??= new int[directionCount])[order[next++ % directionCount]]++;
                    available -= presets[selected].Rating.Actual;
                }
                remaining -= allocated - available;

                if (last && target - remaining < target * minimumFraction)
                {
                    // Every eligible junior preset already costs more than the remaining target.
                    // The cheapest single addition is the closest feasible improvement into the tolerance band.
                    int cheapest = 0;
                    for (int p = 1; p < presets.Length; p++)
                        if (presets[p].Rating.Actual < presets[cheapest].Rating.Actual)
                            cheapest = p;
                    if (presets[cheapest].Rating.Actual <= target * maximumFraction - (target - remaining))
                        (counts[cheapest] ??= new int[directionCount])[order[next % directionCount]]++;
                }
                for (int p = 0; p < presets.Length; p++)
                    if (counts[p] != null)
                        groups.Add(new WaveEnemyGroup(enemyClass, presets[p], counts[p]));
            }
            return new WaveManifest(number, waveCount, seed, version, target, groups.ToArray(), directions);
        }

        private Vector3[] MakeDirections(int count, ref WaveRandom random)
        {
            var directions = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                bool placed = false;
                for (int attempt = 0; attempt < 32 && !placed; attempt++)
                {
                    directions[i] = random.UnitVector();
                    placed = true;
                    for (int previous = 0; previous < i; previous++)
                        placed &= Vector3.Dot(directions[previous], directions[i]) <= maximumDirectionDot;
                }
                if (!placed)
                {
                    // A randomly oriented tetrahedron separates any four directions by about 109.47 degrees.
                    var axis = directions[0];
                    var right = CombatNavigation.Perpendicular(axis);
                    var up = Vector3.Cross(axis, right);
                    double phase = 2 * Math.PI * random.Unit();
                    for (int j = 1; j < count; j++)
                    {
                        double angle = phase + (j - 1) * (2 * Math.PI / 3);
                        directions[j] = -axis / 3f + Mathf.Sqrt(8f / 9f) *
                            ((float)Math.Cos(angle) * right + (float)Math.Sin(angle) * up);
                    }
                    break;
                }
            }
            return directions;
        }

        private static WaveGenerator Load()
        {
            var asset = Resources.Load<TextAsset>("SurvivalWaves");
            var data = asset == null ? null : JsonUtility.FromJson<Settings>(asset.text);
            if (data?.classes == null || data.classes.Length == 0)
                throw new InvalidOperationException("SurvivalWaves requires a class catalog.");
            var catalog = EquipmentStock.Definitions.ToDictionary(item => item.Id.Value, StringComparer.Ordinal);
            var classes = new List<WaveEnemyClass>();
            foreach (var enemyClass in data.classes)
            {
                var layout = EquipmentLayout.All.FirstOrDefault(candidate => candidate.Hull.Value == enemyClass?.hull);
                if (layout == null || enemyClass.presets == null)
                    throw new InvalidOperationException($"Unknown enemy hull or missing presets for {enemyClass?.hull}.");
                var presets = new List<WaveEnemyPreset>();
                foreach (var preset in enemyClass.presets)
                {
                    if (preset?.weapons == null || preset.weapons.Any(string.IsNullOrWhiteSpace))
                        throw new InvalidOperationException($"Missing weapons for enemy preset {preset?.id}.");
                    var weapons = preset.weapons.Select(name => catalog.GetValueOrDefault("equipment.weapon." + name)).ToArray();
                    presets.Add(new WaveEnemyPreset(preset.id, layout, weapons));
                }
                classes.Add(new WaveEnemyClass(enemyClass.hierarchy, enemyClass.name, presets.ToArray()));
            }
            return new WaveGenerator(data, classes);
        }

        // SplitMix64 specifies the same stream regardless of the runtime's default PRNG.
        private struct WaveRandom
        {
            private ulong state;

            internal WaveRandom(int seed, int number, int version)
            {
                state = ((ulong)unchecked((uint)seed) << 32) | (uint)number;
                state ^= unchecked((ulong)version * 0xD6E8FEB86659FD93UL);
                state = Next();
            }

            private ulong Next()
            {
                unchecked
                {
                    ulong value = state += 0x9E3779B97F4A7C15UL;
                    value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                    value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                    return value ^ (value >> 31);
                }
            }

            internal int Index(int count)
            {
                // Rejection removes modulo bias. Bound retries so even a faulty stream cannot stall generation.
                ulong size = (uint)count;
                ulong threshold = unchecked(0UL - size) % size;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    ulong value = Next();
                    if (value >= threshold)
                        return (int)(value % size);
                }
                throw new InvalidOperationException("Wave generator could not sample a preset index.");
            }

            internal double Unit() => (Next() >> 11) * (1d / (1UL << 53));

            internal Vector3 UnitVector()
            {
                double y = 2 * Unit() - 1;
                double azimuth = 2 * Math.PI * Unit();
                double horizontal = Math.Sqrt(1 - y * y);
                return new Vector3((float)(horizontal * Math.Cos(azimuth)), (float)y,
                    (float)(horizontal * Math.Sin(azimuth)));
            }
        }
    }
}
