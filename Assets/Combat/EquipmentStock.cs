using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using BigInteger = System.Numerics.BigInteger;
using System.Linq;
using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum EquipmentCategory { Weapon, Module }
    internal enum EquipmentEffect { WeaponDamage, ShieldCapacity }
    internal enum EquipmentEffectScope { Global }
    internal enum EquipmentLocation { Stock, Installed }
    internal enum CraftAvailability { Available, UnknownItem, RunEnded, InsufficientScrap, InvalidQuantity, StockCapacity }
    internal enum CraftResult { Rejected, Crafted, AwaitingConfirmation }

    internal sealed class EquipmentItemDefinition
    {
        internal readonly DefinitionId Id;
        internal readonly string Name;
        internal readonly int Price;
        internal readonly FixedGun? Weapon;
        internal readonly (int Width, int Height, EquipmentEffect Effect, EquipmentEffectScope Scope, double BonusFraction)? Module;
        internal EquipmentCategory Category => Weapon.HasValue ? EquipmentCategory.Weapon : EquipmentCategory.Module;

        internal EquipmentItemDefinition(DefinitionId id, string name, int price, FixedGun? weapon,
            (int Width, int Height, EquipmentEffect Effect, EquipmentEffectScope Scope, double BonusFraction)? module)
        {
            Id = id;
            Name = name;
            Price = price;
            Weapon = weapon;
            Module = module;
        }
    }

    internal readonly struct EquipmentPlacement
    {
        internal readonly DefinitionId Preset, Position;

        internal EquipmentPlacement(DefinitionId preset, DefinitionId position)
        {
            if (!preset.IsValid || !position.IsValid)
                throw new ArgumentException("Equipment placement requires a preset and a position.");
            Preset = preset;
            Position = position;
        }
    }

    internal sealed class EquipmentInstance
    {
        // Preserve the existing cross-run identity for callers that compare equipment from different runs.
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly InstanceId RuntimeId;
        internal readonly Guid OwnerRun;
        internal readonly EquipmentItemDefinition Definition;
        internal EquipmentPlacement? Placement { get; private set; }
        internal EquipmentLocation Location => Placement.HasValue ? EquipmentLocation.Installed : EquipmentLocation.Stock;

        internal EquipmentInstance(InstanceId id, Guid ownerRun, EquipmentItemDefinition definition, EquipmentPlacement? placement = null)
        {
            RuntimeId = id;
            OwnerRun = ownerRun;
            Definition = definition;
            Placement = placement;
        }

        internal void SetPlacement(EquipmentPlacement? placement) => Placement = placement;
    }

    internal sealed class EquipmentStock
    {
        [Serializable]
        private sealed class Data
        {
            public ItemData[] items;
            public string starterItem, starterPreset, starterPosition;
        }

        [Serializable]
        private sealed class ItemData
        {
            public string id, name, weaponProfile, effect, scope;
            public int price, width, height;
            public double bonusFraction;
            public string[] mask;
        }

        internal const string CatalogName = "SurvivalEquipment";
        private readonly RunInstanceIds ids;
        // The AI's existing rally pattern uses the ordinal of combat objects.
        internal long IssuedIds { get; private set; }
        private readonly SurvivalRun run;
        private readonly Guid owner = Guid.NewGuid();
        private readonly List<EquipmentInstance> stock = new();
        private readonly HashSet<Guid> requests = new();
        private readonly Dictionary<DefinitionId, int> counts = new();
        private static (IReadOnlyList<EquipmentItemDefinition> Items, DefinitionId Starter, EquipmentPlacement Placement) StockCatalog => SurvivalCatalog.Stock.Equipment;
        internal static IReadOnlyList<EquipmentItemDefinition> Definitions => StockCatalog.Items;
        internal IReadOnlyList<EquipmentItemDefinition> Catalog => Definitions;
        internal IReadOnlyList<EquipmentInstance> Stock { get; }
        internal EquipmentInstance StarterWeapon { get; }
        internal (Guid Command, EquipmentItemDefinition Item, BigInteger Price, BigInteger Quantity)? PendingCraft { get; private set; }

        internal EquipmentStock(SurvivalRun run, RunInstanceIds ids)
        {
            this.run = run;
            this.ids = ids;
            Stock = stock.AsReadOnly();
            var data = StockCatalog;
            foreach (var item in data.Items)
                counts.Add(item.Id, 0);
            StarterWeapon = CreateInstance(Find(data.Starter), data.Placement);
        }

        internal BigInteger MaxQuantity(EquipmentItemDefinition item) => run.Economy.Balance / item.Price;

        internal CraftAvailability Availability(DefinitionId id) => Availability(id, BigInteger.One);

        internal CraftAvailability Availability(DefinitionId id, BigInteger quantity)
        {
            var item = Find(id);
            if (item == null)
                return CraftAvailability.UnknownItem;
            if (run.Phase == RunPhase.Terminal)
                return CraftAvailability.RunEnded;
            if (quantity <= 0)
                return CraftAvailability.InvalidQuantity;
            if (quantity > MaxQuantity(item))
                return CraftAvailability.InsufficientScrap;
            return quantity > int.MaxValue - stock.Count ? CraftAvailability.StockCapacity : CraftAvailability.Available;
        }

        internal int Count(DefinitionId id) => counts.GetValueOrDefault(id);

        internal CraftResult RequestCraft(Guid command, DefinitionId id) => RequestCraft(command, id, BigInteger.One);

        internal CraftResult RequestCraft(Guid command, DefinitionId id, BigInteger quantity)
        {
            if (command == Guid.Empty || !requests.Add(command) || Availability(id, quantity) != CraftAvailability.Available)
                return CraftResult.Rejected;
            var item = Find(id);
            var price = item.Price * quantity;
            if (!RunEconomy.RequiresConfirmation(price))
                return Craft(command, item, (int)quantity, price) ? CraftResult.Crafted : CraftResult.Rejected;
            if (PendingCraft.HasValue)
                return CraftResult.Rejected;

            PendingCraft = (command, item, price, quantity);
            return CraftResult.AwaitingConfirmation;
        }

        internal bool ConfirmCraft(Guid command)
        {
            if (PendingCraft is not { } pending || pending.Command != command)
                return false;
            PendingCraft = null;
            var current = Find(pending.Item.Id);
            return current != null && current.Price * pending.Quantity == pending.Price &&
                Availability(current.Id, pending.Quantity) == CraftAvailability.Available &&
                Craft(command, current, (int)pending.Quantity, pending.Price);
        }

        internal void CancelCraft(Guid command)
        {
            if (PendingCraft?.Command == command)
                PendingCraft = null;
        }

        private bool Craft(Guid command, EquipmentItemDefinition item, int quantity, BigInteger price)
        {
            EquipmentInstance[] batch;
            try
            {
                batch = new EquipmentInstance[quantity];
                for (int i = 0; i < batch.Length; i++)
                    batch[i] = CreateInstance(item);
                int needed = stock.Count + quantity;
                if (needed > stock.Capacity)
                    stock.Capacity = Math.Max(needed, (int)Math.Min(int.MaxValue, Math.Max(4L, stock.Capacity * 2L)));
            }
            catch (OutOfMemoryException)
            {
                return false;
            }
            return run.Economy.TrySpend(command, price, item.Weapon.HasValue ? RunExpense.Weapons : RunExpense.Modules, () =>
            {
                stock.AddRange(batch);
                counts[item.Id] += quantity;
            });
        }

        internal bool Contains(EquipmentInstance item) =>
            item.OwnerRun == owner && item.Location == EquipmentLocation.Stock && stock.Contains(item);

        internal bool IsInstalledAt(EquipmentInstance item, EquipmentPlacement position) =>
            item.OwnerRun == owner && item.Placement is { } current &&
            current.Preset == position.Preset && current.Position == position.Position;

        internal void Transfer(IReadOnlyList<EquipmentInstance> removed,
            IReadOnlyList<(EquipmentInstance Item, EquipmentPlacement Placement)> installed)
        {
            stock.Capacity = Math.Max(stock.Capacity, stock.Count + removed.Count);
            foreach (var (item, _) in installed)
            {
                if (stock.Remove(item))
                    counts[item.Definition.Id]--;
            }
            foreach (var item in removed)
            {
                item.SetPlacement(null);
                stock.Add(item);
                counts[item.Definition.Id]++;
            }
            foreach (var (item, placement) in installed)
                item.SetPlacement(placement);
        }

        private EquipmentInstance CreateInstance(EquipmentItemDefinition definition, EquipmentPlacement? placement = null)
        {
            var id = ids.Issue();
            IssuedIds++;
            return new EquipmentInstance(id, owner, definition, placement);
        }

        private EquipmentItemDefinition Find(DefinitionId id)
        {
            foreach (var item in Catalog)
                if (item.Id == id)
                    return item;
            return null;
        }

        internal static (IReadOnlyList<EquipmentItemDefinition>, DefinitionId, EquipmentPlacement) LoadCatalog(
            CatalogDocument document, IReadOnlyDictionary<DefinitionId, FixedGun> guns, IReadOnlyList<EquipmentLayout> layouts)
        {
            var data = document.Read<Data>("weaponProfile", "effect", "scope", "width", "height", "bonusFraction", "mask");
            var items = new List<EquipmentItemDefinition>();
            var ids = new HashSet<DefinitionId>();
            foreach (var item in data.items)
            {
                string key = item.id;
                var id = Id(CatalogName, key, "id", key);
                Require(CatalogName, key, "id", ids.Add(id), "duplicate equipment ID");
                Require(CatalogName, key, "name", !string.IsNullOrWhiteSpace(item.name), "display name is empty");
                Require(CatalogName, key, "price", item.price > 0, "expected positive price");
                if (item.weaponProfile != null)
                {
                    var weaponId = Id(CatalogName, key, "weaponProfile", item.weaponProfile);
                    Require(CatalogName, key, "weaponProfile", guns.TryGetValue(weaponId, out var weapon),
                        $"missing weapon '{weaponId}'");
                    Require(CatalogName, key, "weaponProfile", item.effect == null && item.scope == null &&
                        item.width == 0 && item.height == 0 && item.bonusFraction == 0 && item.mask == null,
                        "weapon entries cannot specify module fields");
                    items.Add(new EquipmentItemDefinition(id, item.name, item.price, weapon, null));
                    continue;
                }

                var effect = EnumValue<EquipmentEffect>(CatalogName, key, "effect", item.effect);
                var scope = EnumValue<EquipmentEffectScope>(CatalogName, key, "scope", item.scope);
                Require(CatalogName, key, "width", item.width > 0, "expected positive width");
                Require(CatalogName, key, "height", item.height > 0, "expected positive height");
                Require(CatalogName, key, "mask", item.mask == null || item.mask.Length == item.height &&
                    item.mask.All(row => row.Length == item.width && row.All(cell => cell is '0' or '1')) &&
                    item.mask.Any(row => row.Contains('1')),
                    "mask must match the dimensions and contain at least one occupied cell");
                Require(CatalogName, key, "bonusFraction", item.bonusFraction > 0, "expected positive bonus");

                var definition = new EquipmentItemDefinition(id, item.name, item.price, null,
                    (item.width, item.height, effect, scope, item.bonusFraction));
                Require(CatalogName, key, "width/height", layouts.Any(layout =>
                    layout.Accepts(layout.Weapons.Count, definition)), "module cannot be installed in any supported P2 grid");
                foreach (var layout in layouts)
                {
                    double multiplier = 1 + (layout.PositionCount - layout.Weapons.Count) * item.bonusFraction;
                    float scale = effect == EquipmentEffect.ShieldCapacity ? layout.Baseline.MaxShield :
                        guns.Values.Max(gun => Math.Max(gun.HullDamage, gun.ShieldDamageMegajoules));
                    Require(CatalogName, key, "bonusFraction", double.IsFinite(multiplier) &&
                        float.IsFinite((float)(scale * multiplier)), "stacked module bonuses overflow effective stats");
                }
                items.Add(definition);
            }

            var starter = Id(CatalogName, "$", "starterItem", data.starterItem);
            var definitionId = Id(CatalogName, starter.Value, "starterPreset", data.starterPreset);
            var position = Id(CatalogName, starter.Value, "starterPosition", data.starterPosition);
            var starterItem = items.Find(item => item.Id == starter);
            var preset = layouts.FirstOrDefault(layout => layout.Id == definitionId);
            Require(CatalogName, starter.Value, "starterItem", starterItem != null, "missing starter equipment");
            Require(CatalogName, starter.Value, "starterPreset", preset != null &&
                preset.Hull.Value == "hull.test.laser.fighter", "starter preset must belong to the starting fighter");
            int slot = preset.Find(position);
            Require(CatalogName, starter.Value, "starterPosition", preset.Accepts(slot, starterItem) &&
                starterItem.Weapon is FixedGun gun && gun.Equals(preset.Weapons[slot].Mount.Gun),
                "starter item must match the stock weapon at the referenced position");
            return (items.AsReadOnly(), starter, new EquipmentPlacement(definitionId, position));
        }
    }
}
