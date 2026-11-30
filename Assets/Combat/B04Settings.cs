using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FleetSurvival.Combat
{
    internal sealed class B04Settings
    {
        internal const int SideLimit = 500;
        internal const int DefaultSeed = 41;
        private const string StandardFighter = "Fighter-Autocannon";
        private const string StandardFrigate = "Frigate-Universal";

        internal sealed class Configuration
        {
            internal IReadOnlyList<(WaveEnemyPreset Preset, int Allies, int Enemies)> Entries { get; }
            internal int Allies { get; }
            internal int Enemies { get; }
            internal int Seed { get; }
            internal bool Replenish { get; }

            internal Configuration((WaveEnemyPreset Preset, int Allies, int Enemies)[] entries,
                int allies, int enemies, int seed, bool replenish)
            {
                Entries = Array.AsReadOnly(entries);
                Allies = allies;
                Enemies = enemies;
                Seed = seed;
                Replenish = replenish;
            }
        }

        internal sealed class Row
        {
            internal WaveEnemyPreset Preset { get; }
            internal string Allies = "0", Enemies = "0";

            internal Row(WaveEnemyPreset preset) => Preset = preset;
        }

        internal IReadOnlyList<Row> Rows { get; }
        internal string Seed = DefaultSeed.ToString(CultureInfo.InvariantCulture);
        internal bool Replenish = true;

        internal B04Settings()
        {
            Rows = Array.AsReadOnly(WaveGenerator.Stock.Classes.OrderBy(enemyClass => enemyClass.Hierarchy)
                .SelectMany(enemyClass => enemyClass.Presets).Select(preset => new Row(preset)).ToArray());
            RestoreStandardFleet();
        }

        internal void RestoreStandardFleet()
        {
            var standard = FleetLoadProfile.B04().PerSide;
            foreach (var row in Rows)
            {
                int count = row.Preset.Id switch
                {
                    StandardFighter => standard.Fighters,
                    StandardFrigate => standard.Frigates,
                    _ => 0
                };
                row.Allies = row.Enemies = count.ToString(CultureInfo.InvariantCulture);
            }
        }

        internal void CopyAllies()
        {
            foreach (var row in Rows)
                row.Enemies = row.Allies;
        }

        internal string Validate(out long? allies, out long? enemies, out int seed)
        {
            allies = enemies = 0;
            foreach (var row in Rows)
            {
                allies = ParseNumber(row.Allies, out int alliedCount) ? allies + alliedCount : null;
                enemies = ParseNumber(row.Enemies, out int enemyCount) ? enemies + enemyCount : null;
            }

            bool seedValid = ParseNumber(Seed, out seed);
            if (!allies.HasValue || !enemies.HasValue)
                return "Для каждого пресета введите целое число от 0 до 500.";
            if (allies is < 1 or > SideLimit || enemies is < 1 or > SideLimit)
                return "На каждой стороне должно быть от 1 до 500 кораблей.";
            return seedValid ? null : "Seed должен быть целым числом от 0 до 2 147 483 647.";
        }

        internal bool TryBuild(out Configuration configuration)
        {
            configuration = null;
            if (Validate(out long? allies, out long? enemies, out int seed) != null)
                return false;
            var entries = Rows.Select(row => (row.Preset, Allies: int.Parse(row.Allies, CultureInfo.InvariantCulture),
                    Enemies: int.Parse(row.Enemies, CultureInfo.InvariantCulture)))
                .Where(entry => entry.Allies > 0 || entry.Enemies > 0).ToArray();
            configuration = new Configuration(entries, (int)allies.Value, (int)enemies.Value, seed, Replenish);
            return true;
        }

        private static bool ParseNumber(string text, out int value) =>
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
