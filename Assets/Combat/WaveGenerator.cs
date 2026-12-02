using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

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

        internal const string CatalogName = "SurvivalWaves";
        internal static WaveGenerator Stock => SurvivalCatalog.Stock.Waves;
        private readonly int version, waveCount, wavesPerDirection, maxDirections, firstCount;
        private readonly RunEconomy.Settings economy;
        private readonly double initialBudget, growth, minimumFraction, maximumFraction, singleFraction, seniorFraction;
        private readonly float maximumDirectionDot;
        private readonly (WaveEnemyClass Class, WaveEnemyPreset Preset) first;
        internal IReadOnlyList<WaveEnemyClass> Classes { get; }

        internal WaveGenerator(Settings settings, IEnumerable<WaveEnemyClass> classes, RunEconomy.Settings economy = null)
        {
            Require(CatalogName, "$", "version", settings.version > 0, "expected positive version");
            Require(CatalogName, "$", "waveCount", settings.waveCount > 0, "expected positive number of waves");
            Require(CatalogName, "$", "wavesPerDirection", settings.wavesPerDirection > 0, "expected positive interval");
            Require(CatalogName, "$", "maxDirections", settings.maxDirections is >= 1 and <= 4, "expected 1 to 4 directions");
            Require(CatalogName, "$", "minimumDirectionAngle", settings.minimumDirectionAngle > 0 &&
                settings.minimumDirectionAngle <= 109, "expected an angle in (0, 109]");
            Require(CatalogName, "$", "initialBudget", double.IsFinite(settings.initialBudget) &&
                settings.initialBudget > 0, "expected finite positive budget");
            Require(CatalogName, "$", "growthMultiplier", double.IsFinite(settings.growthMultiplier) &&
                settings.growthMultiplier > 1, "expected finite growth above one");
            Require(CatalogName, "$", "minimumBudgetFraction", settings.minimumBudgetFraction > 0 &&
                settings.minimumBudgetFraction <= 1, "expected a fraction in (0, 1]");
            Require(CatalogName, "$", "maximumBudgetFraction", double.IsFinite(settings.maximumBudgetFraction) &&
                settings.maximumBudgetFraction >= 1, "expected a finite fraction at least one");
            Require(CatalogName, "$", "singleShipFraction", settings.singleShipFraction > 0 &&
                settings.singleShipFraction <= 1, "expected a fraction in (0, 1]");
            Require(CatalogName, "$", "seniorClassFraction", settings.seniorClassFraction > 0 &&
                settings.seniorClassFraction < 1, "expected a fraction in (0, 1)");
            Require(CatalogName, "$", "firstCount", settings.firstCount > 0, "expected positive fleet size");

            this.economy = economy ?? SurvivalCatalog.Stock.Economy;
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
                string key = enemyClass.Hierarchy.ToString();
                Require(CatalogName, key, "hierarchy", ranks.Add(enemyClass.Hierarchy), "duplicate hierarchy");
                Require(CatalogName, key, "presets", enemyClass.Presets.Count > 0, "class requires at least one preset");
                Require(CatalogName, key, "name", !string.IsNullOrWhiteSpace(enemyClass.Name), "display name is empty");
                foreach (var preset in enemyClass.Presets)
                {
                    Require(CatalogName, preset.Id, "id", ids.Add(preset.Id), "duplicate enemy preset ID");
                    if (preset.Id == settings.firstPreset)
                        first = (enemyClass, preset);
                    lowest = Math.Min(lowest, preset.Rating.Actual);
                    largestProjectileSlots = Math.Max(largestProjectileSlots, preset.ProjectileSlots);
                }
            }
            var maximum = Target(waveCount) * maximumFraction;
            Require(CatalogName, settings.firstPreset, "firstPreset", first.Preset != null, "missing enemy preset");
            Require(CatalogName, settings.firstPreset, "initialBudget", first.Preset.Rating.Actual <= initialBudget *
                singleFraction && lowest <= initialBudget * singleFraction, "first ship exceeds the per-ship budget");
            Require(CatalogName, settings.firstPreset, "firstCount", first.Preset.Rating.Actual * firstCount <= initialBudget *
                maximumFraction, "first fleet exceeds its budget");
            Require(CatalogName, "$", "growthMultiplier/waveCount", double.IsFinite(maximum) &&
                maximum / lowest < int.MaxValue / Math.Max(1, largestProjectileSlots), "roster capacity is unrepresentable");
            Require(RunEconomy.CatalogName, "$", "killMultiplier", double.IsFinite(maximum * this.economy.KillMultiplier),
                "maximum wave BR yields unrepresentable kill rewards");
            Require(RunEconomy.CatalogName, "$", "completionMultiplier",
                double.IsFinite(maximum * this.economy.CompletionMultiplier),
                "maximum wave BR yields unrepresentable completion rewards");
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
                    new[] { new WaveEnemyGroup(first.Class, first.Preset, new[] { firstCount }) }, directions, economy);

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
            return new WaveManifest(number, waveCount, seed, version, target, groups.ToArray(), directions, economy);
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

        internal static WaveGenerator Load(CatalogDocument document, IReadOnlyList<EquipmentItemDefinition> equipment,
            IReadOnlyList<EquipmentLayout> layouts, BattleRatingCalculator rating, RunEconomy.Settings economy)
        {
            var data = document.Read<Settings>();
            var catalog = equipment.ToDictionary(item => item.Id.Value, StringComparer.Ordinal);
            var classes = new List<WaveEnemyClass>();
            var hulls = new HashSet<string>(StringComparer.Ordinal);
            foreach (var enemyClass in data.classes)
            {
                var layout = layouts.FirstOrDefault(candidate => candidate.Hull.Value == enemyClass.hull);
                Require(CatalogName, enemyClass.hull, "hull", layout != null && hulls.Add(enemyClass.hull),
                    "missing or duplicate class hull");
                var presets = new List<WaveEnemyPreset>();
                foreach (var preset in enemyClass.presets)
                {
                    Require(CatalogName, preset.id, "id", !string.IsNullOrWhiteSpace(preset.id) &&
                        !preset.id.Any(char.IsWhiteSpace), "expected a stable, whitespace-free enemy preset ID");
                    Require(CatalogName, preset.id, "weapons", preset.weapons.Length == layout.Weapons.Count &&
                        preset.weapons.Length > 0, "weapon count must match physical positions");
                    var weapons = new EquipmentItemDefinition[preset.weapons.Length];
                    for (int i = 0; i < weapons.Length; i++)
                    {
                        string reference = preset.weapons[i];
                        if (!catalog.TryGetValue(reference, out var item))
                            catalog.TryGetValue("equipment.weapon." + reference, out item);
                        Require(CatalogName, preset.id, $"weapons[{i}]", item != null, $"missing equipment '{reference}'");
                        Require(CatalogName, preset.id, $"weapons[{i}]", layout.Accepts(i, item),
                            $"equipment '{reference}' is incompatible with a weapon position");
                        weapons[i] = item;
                    }
                    presets.Add(new WaveEnemyPreset(preset.id, layout, weapons, rating));
                }
                classes.Add(new WaveEnemyClass(enemyClass.hierarchy, enemyClass.name, presets.ToArray()));
            }
            return new WaveGenerator(data, classes, economy);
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
