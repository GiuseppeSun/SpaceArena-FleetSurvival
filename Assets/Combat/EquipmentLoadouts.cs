using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using UnityEngine;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal sealed class EquipmentLayout
    {
        [Serializable]
        private sealed class LayoutData
        {
            public HullData[] hulls;
        }

        [Serializable]
        private sealed class HullData
        {
            public string hullId, presetId;
            public int width, height;
            public WeaponData[] weapons;
        }

        [Serializable]
        private sealed class WeaponData
        {
            public string id, name;
            public int mount, installation;
        }

        internal const string CatalogName = "SurvivalLoadouts";
        internal static IReadOnlyList<EquipmentLayout> All => SurvivalCatalog.Stock.Layouts;

        internal readonly DefinitionId Id;
        internal readonly MixedShipProfile Profile;
        internal readonly ShipStats Baseline;
        internal readonly int Width, Height;
        internal readonly IReadOnlyList<(string Name, WeaponMountSpec Mount, int Installation, Vector3 Pivot)> Weapons;
        private readonly DefinitionId[] positions;
        internal DefinitionId Hull => Profile.Configuration.Hull.Id;
        internal int PositionCount => positions.Length;

        private EquipmentLayout(HullData data, MixedShipProfile profile)
        {
            var mounts = profile.Mounts.Span;
            string key = data.presetId;
            // The approved fleet and base grid definitions range from 3x3 through 16x16.
            const int largestApprovedGridAxis = 16;
            Require(CatalogName, key, "width", data.width is > 0 and <= largestApprovedGridAxis,
                "width exceeds the supported grid envelope");
            Require(CatalogName, key, "height", data.height is > 0 and <= largestApprovedGridAxis,
                "height exceeds the supported grid envelope");
            Require(CatalogName, key, "weapons", data.weapons.Length == mounts.Length,
                "every physical weapon position requires a slot");

            Id = CatalogDocument.Id(CatalogName, key, "presetId", key);
            Profile = profile;
            Baseline = ShipStats.Calculate(profile.Configuration);
            Width = data.width;
            Height = data.height;
            positions = new DefinitionId[mounts.Length + Width * Height];
            var weapons = new (string, WeaponMountSpec, int, Vector3)[mounts.Length];
            var usedMounts = new HashSet<int>();
            var usedIds = new HashSet<DefinitionId>();
            for (int i = 0; i < weapons.Length; i++)
            {
                var slot = data.weapons[i];
                string path = $"weapons[{i}]";
                var id = CatalogDocument.Id(CatalogName, key, path + ".id", slot.id);
                Require(CatalogName, key, path + ".id", usedIds.Add(id), $"duplicate weapon slot '{id}'");
                Require(CatalogName, key, path + ".name", !string.IsNullOrWhiteSpace(slot.name), "display name is empty");
                Require(CatalogName, key, path + ".mount", (uint)slot.mount < mounts.Length && usedMounts.Add(slot.mount),
                    "missing or duplicate physical mount index");
                Require(CatalogName, key, path + ".installation", (uint)slot.installation < mounts.Length &&
                    !mounts[slot.installation].AdditionalBarrel && (mounts[slot.mount].AdditionalBarrel
                        ? mounts[slot.mount].Traverse == mounts[slot.installation].Traverse
                        : slot.installation == slot.mount), "incompatible physical installation");
                positions[i] = id;
                weapons[i] = (slot.name, mounts[slot.mount], slot.installation, mounts[slot.installation].Pivot);
            }
            Weapons = Array.AsReadOnly(weapons);
            for (int row = 0; row < Height; row++)
                for (int column = 0; column < Width; column++)
                {
                    var cell = new DefinitionId($"module-slot.r{row + 1}-c{column + 1}");
                    Require(CatalogName, key, "weapons.id", usedIds.Add(cell), $"weapon slot collides with grid cell '{cell}'");
                    positions[weapons.Length + row * Width + column] = cell;
                }
        }

        internal int Find(DefinitionId position) => Array.IndexOf(positions, position);
        internal EquipmentPlacement Placement(int position) => new(Id, positions[position]);

        internal bool Accepts(int position, EquipmentItemDefinition item) => (uint)position < positions.Length &&
            (position < Weapons.Count ? item.Weapon.HasValue : item.Module is { Width: 1, Height: 1 });

        internal static IReadOnlyList<EquipmentLayout> Load(CatalogDocument document,
            IReadOnlyDictionary<DefinitionId, MixedShipProfile> profiles)
        {
            var data = document.Read<LayoutData>();
            var result = new List<EquipmentLayout>();
            var presets = new HashSet<DefinitionId>();
            var hulls = new HashSet<DefinitionId>();
            foreach (var entry in data.hulls)
            {
                var hull = CatalogDocument.Id(CatalogName, entry.presetId, "hullId", entry.hullId);
                Require(CatalogName, entry.presetId, "hullId", profiles.TryGetValue(hull, out var profile),
                    $"unknown hull '{hull}'");
                Require(CatalogName, entry.presetId, "hullId", hulls.Add(hull), $"duplicate hull '{hull}'");
                var layout = new EquipmentLayout(entry, profile);
                Require(CatalogName, entry.presetId, "presetId", presets.Add(layout.Id), "duplicate preset ID");
                result.Add(layout);
            }
            foreach (string hull in new[] { "hull.test.laser.fighter", "hull.test.laser.frigate" })
                Require(CatalogName, hull, "hullId", hulls.Contains(new DefinitionId(hull)), "required stock preset missing");
            return result.AsReadOnly();
        }
    }

    // A confirmed snapshot or a preview. Both resolve the same stats and installed guns from base definitions.
    internal sealed class EquipmentPreset
    {
        internal readonly EquipmentLayout Layout;
        internal readonly IReadOnlyList<EquipmentInstance> Items;
        internal readonly ShipStats Stats;
        internal readonly BattleRating Rating;
        internal readonly double TotalHullDps, TotalShieldDps, WeaponPowerWatts;
        private readonly int[] mountIndices;
        private readonly WeaponMountSpec[] mounts;
        internal ReadOnlyMemory<WeaponMountSpec> Mounts => mounts;

        internal EquipmentPreset(EquipmentLayout layout, EquipmentInstance[] items)
        {
            Layout = layout;
            Items = Array.AsReadOnly((EquipmentInstance[])items.Clone());
            double damage = 1d, shield = 1d;
            for (int i = layout.Weapons.Count; i < items.Length; i++)
            {
                if (items[i]?.Definition.Module is not { } module)
                    continue;
                if (module.Effect == EquipmentEffect.WeaponDamage)
                    damage += module.BonusFraction;
                else if (module.Effect == EquipmentEffect.ShieldCapacity)
                    shield += module.BonusFraction;
            }
            Stats = layout.Baseline.WithShieldMultiplier(shield);

            var guns = new List<WeaponMountSpec>(layout.Weapons.Count);
            var installations = new HashSet<int>();
            mountIndices = new int[layout.Weapons.Count];
            Array.Fill(mountIndices, -1);
            for (int i = 0; i < layout.Weapons.Count; i++)
            {
                if (items[i]?.Definition.Weapon is not FixedGun gun)
                    continue;
                var position = layout.Weapons[i];
                var effective = new FixedGun(gun.Tier, gun.Speed, gun.FlightLifetime, gun.IntervalMilliseconds,
                    gun.CostJoules, (float)(gun.ShieldDamageMegajoules * damage), (float)(gun.HullDamage * damage), gun.Style);
                double shotsPerSecond = 1000d / effective.IntervalMilliseconds;
                TotalHullDps += effective.HullDamage * shotsPerSecond;
                TotalShieldDps += effective.ShieldDamageMegajoules * shotsPerSecond;
                WeaponPowerWatts += effective.CostJoules * shotsPerSecond;
                mountIndices[i] = guns.Count;
                guns.Add(new WeaponMountSpec(position.Mount, effective,
                    additionalBarrel: !installations.Add(position.Installation), position.Pivot));
            }
            mounts = guns.ToArray();
            Rating = BattleRatingCalculator.Stock.Calculate(Stats, mounts);
        }

        internal FixedGun? GunAt(int position)
        {
            int index = mountIndices[position];
            return index < 0 ? null : mounts[index].Gun;
        }

        internal WeaponBattery CreateBattery(int capacity, EquipmentPreset previous = null,
            WeaponBattery battery = null, int? installedAt = null)
        {
            WeaponMount[] retained = null;
            if (previous != null)
            {
                retained = new WeaponMount[mounts.Length];
                for (int i = 0; i < mountIndices.Length; i++)
                    if (mountIndices[i] >= 0 && Items[i] == previous.Items[i])
                        retained[mountIndices[i]] = battery.Mounts[previous.mountIndices[i]];
            }
            return new WeaponBattery(mounts, capacity, retained, installedAt);
        }
    }

    internal sealed class EquipmentDraft
    {
        internal readonly EquipmentPreset Original;
        internal readonly IReadOnlyList<EquipmentInstance> Items;
        private readonly EquipmentInstance[] items;
        private EquipmentPreset preview;
        internal bool Closed { get; private set; }
        internal bool Changed => !ReferenceEquals(Preview, Original);
        internal EquipmentPreset Preview => preview ??= Resolve();

        internal EquipmentDraft(EquipmentPreset original)
        {
            Original = original;
            items = new EquipmentInstance[original.Items.Count];
            for (int i = 0; i < items.Length; i++)
                items[i] = original.Items[i];
            Items = Array.AsReadOnly(items);
            preview = original;
        }

        internal void Set(int position, EquipmentInstance item)
        {
            items[position] = item;
            preview = null;
        }

        internal void Close() => Closed = true;

        private EquipmentPreset Resolve()
        {
            for (int i = 0; i < items.Length; i++)
                if (items[i] != Original.Items[i])
                    return new EquipmentPreset(Original.Layout, items);
            return Original;
        }
    }

    internal enum RefitAvailability
    {
        Available, NoChanges, ActiveBattle, RunEnded, BaseDestroyed, HullUnavailable, StaleDraft, InvalidEquipment
    }

    internal sealed class EquipmentLoadouts
    {
        private readonly MixedRun run;
        private readonly Dictionary<DefinitionId, EquipmentPreset> confirmed = new();
        internal bool CanEdit => run.Survival.Phase != RunPhase.Terminal;

        internal EquipmentLoadouts(MixedRun run)
        {
            this.run = run;
            var starter = run.Equipment.StarterWeapon;
            var placement = starter.Placement.Value;
            bool placed = false;
            foreach (var layout in EquipmentLayout.All)
            {
                var items = new EquipmentInstance[layout.PositionCount];
                if (layout.Id == placement.Preset)
                {
                    int position = layout.Find(placement.Position);
                    if (!layout.Accepts(position, starter.Definition))
                        throw new InvalidOperationException("Invalid starter equipment position.");
                    items[position] = starter;
                    placed = true;
                }
                confirmed.Add(layout.Hull, new EquipmentPreset(layout, items));
            }
            if (!placed)
                throw new InvalidOperationException("Missing starter equipment preset.");
        }

        internal EquipmentPreset ReadConfirmed(DefinitionId hull) =>
            confirmed.TryGetValue(hull, out var preset) && run.FleetRights.ReadHull(hull).Unlocked ? preset : null;

        internal EquipmentDraft BeginDraft(DefinitionId hull) =>
            CanEdit && ReadConfirmed(hull) is { } preset ? new EquipmentDraft(preset) : null;

        internal void Cancel(EquipmentDraft draft) => draft.Close();

        internal bool CanAssign(EquipmentDraft draft, int position, EquipmentInstance item)
        {
            if (!CanEdit || !IsCurrent(draft) || (uint)position >= draft.Items.Count)
                return false;
            if (item == null)
                return true;
            if (!draft.Original.Layout.Accepts(position, item.Definition) ||
                (!run.Equipment.Contains(item) && !IsFromPreset(draft.Original, item)))
                return false;
            for (int i = 0; i < draft.Items.Count; i++)
                if (i != position && draft.Items[i] == item)
                    return false;
            return true;
        }

        internal bool Assign(EquipmentDraft draft, int position, EquipmentInstance item)
        {
            if (!CanAssign(draft, position, item))
                return false;
            draft.Set(position, item);
            return true;
        }

        internal bool Move(EquipmentDraft draft, int from, int to)
        {
            if (!CanEdit || !IsCurrent(draft) || (uint)from >= draft.Items.Count ||
                (uint)to >= draft.Items.Count || from == to || draft.Items[from] is not { } first)
                return false;
            var layout = draft.Original.Layout;
            var second = draft.Items[to];
            if (!layout.Accepts(to, first.Definition) || (second != null && !layout.Accepts(from, second.Definition)))
                return false;
            draft.Set(to, first);
            draft.Set(from, second);
            return true;
        }

        internal RefitAvailability Availability(EquipmentDraft draft)
        {
            if (run.Survival.Phase == RunPhase.Terminal)
                return RefitAvailability.RunEnded;
            if (run.Survival.Phase == RunPhase.Active)
                return RefitAvailability.ActiveBattle;
            if (!run.DreadnoughtUnit.Alive)
                return RefitAvailability.BaseDestroyed;
            if (draft == null)
                return RefitAvailability.NoChanges;
            if (ReadConfirmed(draft.Original.Layout.Hull) == null)
                return RefitAvailability.HullUnavailable;
            if (!IsCurrent(draft))
                return RefitAvailability.StaleDraft;
            if (!draft.Changed)
                return RefitAvailability.NoChanges;
            return RefitAvailability.Available;
        }

        internal RefitAvailability Apply(EquipmentDraft draft)
        {
            var availability = Availability(draft);
            if (availability != RefitAvailability.Available)
                return availability;
            var original = draft.Original;
            var layout = original.Layout;
            var requested = new HashSet<InstanceId>();
            var installed = new List<(EquipmentInstance, EquipmentPlacement)>();
            var removed = new List<EquipmentInstance>();
            for (int i = 0; i < draft.Items.Count; i++)
            {
                if (original.Items[i] is { } previous && !run.Equipment.IsInstalledAt(previous, layout.Placement(i)))
                    return RefitAvailability.InvalidEquipment;
                if (draft.Items[i] is not { } item)
                    continue;
                if (!requested.Add(item.RuntimeId) || !layout.Accepts(i, item.Definition) ||
                    (!IsFromPreset(original, item) && !run.Equipment.Contains(item)))
                    return RefitAvailability.InvalidEquipment;
                if (item != original.Items[i])
                    installed.Add((item, layout.Placement(i)));
            }
            foreach (var item in original.Items)
                if (item != null && !requested.Contains(item.RuntimeId))
                    removed.Add(item);

            // Simulation and HUD commands share one thread. Validate and build every replacement before committing.
            var next = draft.Preview;
            var refits = run.PrepareRefits(original, next);
            run.Equipment.Transfer(removed, installed);
            confirmed[layout.Hull] = next;
            run.CommitRefits(next, refits);
            draft.Close();
            return RefitAvailability.Available;
        }

        private bool IsCurrent(EquipmentDraft draft) => draft != null && !draft.Closed &&
            ReadConfirmed(draft.Original.Layout.Hull) == draft.Original;

        private bool IsFromPreset(EquipmentPreset original, EquipmentInstance item)
        {
            if (item.Placement is not { } placement || placement.Preset != original.Layout.Id)
                return false;
            int position = original.Layout.Find(placement.Position);
            return position >= 0 && original.Items[position] == item &&
                run.Equipment.IsInstalledAt(item, original.Layout.Placement(position));
        }
    }
}
