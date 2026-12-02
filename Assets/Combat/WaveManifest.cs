using System;
using System.Collections.Generic;
using System.Numerics;
using FleetSurvival.Core;
using Vector3 = UnityEngine.Vector3;

namespace FleetSurvival.Combat
{
    internal sealed class WaveEnemyPreset
    {
        internal string Id { get; }
        internal EquipmentLayout Layout { get; }
        internal ShipStats Stats => Layout.Baseline;
        internal BattleRating Rating { get; }
        internal IReadOnlyList<EquipmentItemDefinition> Weapons { get; }
        internal ReadOnlyMemory<WeaponMountSpec> Mounts { get; }
        internal int ProjectileSlots { get; }

        internal WaveEnemyPreset(string id, EquipmentLayout layout, EquipmentItemDefinition[] weapons,
            BattleRatingCalculator rating = null)
        {
            if (string.IsNullOrWhiteSpace(id) || weapons.Length != layout.Weapons.Count || weapons.Length == 0)
                throw new InvalidOperationException($"Invalid weapon positions for enemy preset {id}.");

            Id = id;
            Layout = layout;
            Weapons = Array.AsReadOnly((EquipmentItemDefinition[])weapons.Clone());
            var mounts = new WeaponMountSpec[weapons.Length];
            long slots = 0;
            for (int i = 0; i < mounts.Length; i++)
            {
                if (weapons[i]?.Weapon is not FixedGun gun)
                    throw new InvalidOperationException($"Unknown weapon in enemy preset {id}, position {i + 1}.");
                var mount = layout.Weapons[i].Mount;
                mounts[i] = new WeaponMountSpec(mount, gun, mount.AdditionalBarrel, mount.InstallationPivot);
                slots += MixedGun.SlotsPerMount(gun.FlightLifetime, gun.IntervalMilliseconds);
            }
            SurvivalCatalog.Require(WaveGenerator.CatalogName, id, "weapons", slots <= int.MaxValue,
                "projectile capacity overflows");
            ProjectileSlots = (int)slots;
            Mounts = mounts;
            Rating = (rating ?? BattleRatingCalculator.Stock).Calculate(Stats, mounts);
            if (!double.IsFinite(Rating.Actual) || Rating.Actual <= 0d)
                throw CatalogDocument.Error(WaveGenerator.CatalogName, id, "weapons", "effective BR must be finite and positive");
        }
    }

    internal sealed class WaveEnemyClass
    {
        internal readonly int Hierarchy;
        internal readonly string Name;
        internal readonly IReadOnlyList<WaveEnemyPreset> Presets;

        internal WaveEnemyClass(int hierarchy, string name, WaveEnemyPreset[] presets)
        {
            Hierarchy = hierarchy;
            Name = name;
            Presets = Array.AsReadOnly((WaveEnemyPreset[])presets.Clone());
        }
    }

    internal sealed class WaveEnemyGroup
    {
        internal readonly WaveEnemyClass Class;
        internal readonly WaveEnemyPreset Preset;
        internal readonly IReadOnlyList<int> ByDirection;
        internal int Count { get; }
        internal double ActualBr => Count * Preset.Rating.Actual;

        internal WaveEnemyGroup(WaveEnemyClass enemyClass, WaveEnemyPreset preset, int[] counts)
        {
            Class = enemyClass;
            Preset = preset;
            ByDirection = Array.AsReadOnly((int[])counts.Clone());
            foreach (int count in counts)
                Count += count;
        }
    }

    internal readonly struct WaveDirection
    {
        internal readonly Vector3 Outward;
        internal readonly int Count;

        internal WaveDirection(Vector3 outward, int count)
        {
            Outward = outward;
            Count = count;
        }
    }

    internal sealed class WaveManifest
    {
        internal readonly string Id;
        internal readonly int Number, WaveCount, Seed, Count, ProjectileSlots;
        internal readonly double TargetBr, ActualBr;
        internal readonly IReadOnlyList<WaveEnemyGroup> Groups;
        internal readonly IReadOnlyList<WaveDirection> Directions;
        internal readonly BigInteger KillReward, CompletionReward;
        internal BigInteger TotalReward => KillReward + CompletionReward;
        internal bool IsFinal => Number == WaveCount;

        internal WaveManifest(int number, int waveCount, int seed, int version, double target,
            WaveEnemyGroup[] groups, Vector3[] directions, RunEconomy.Settings economy)
        {
            Id = FormattableString.Invariant($"wave-v{version}-{seed}-{number}");
            Number = number;
            WaveCount = waveCount;
            Seed = seed;
            TargetBr = target;
            Groups = Array.AsReadOnly((WaveEnemyGroup[])groups.Clone());
            var entries = new WaveDirection[directions.Length];
            for (int i = 0; i < directions.Length; i++)
            {
                int count = 0;
                foreach (var group in groups)
                {
                    int assigned = group.ByDirection[i];
                    count += assigned;
                    // Match the order in which the battle roster accumulates BR.
                    for (int ship = 0; ship < assigned; ship++)
                        ActualBr += group.Preset.Rating.Actual;
                }
                entries[i] = new WaveDirection(directions[i], count);
                Count = checked(Count + count);
            }
            Directions = Array.AsReadOnly(entries);
            foreach (var group in groups)
            {
                KillReward += group.Count * economy.QuoteKill(group.Preset.Rating.Actual);
                ProjectileSlots = checked(ProjectileSlots + group.Count * group.Preset.ProjectileSlots);
            }
            CompletionReward = economy.QuoteCompletion(ActualBr);
        }
    }
}
