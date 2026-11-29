using System;
using System.Collections.Generic;
using FleetSurvival.Core;
using BigInteger = System.Numerics.BigInteger;
using UnityEngine;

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
        internal readonly Guid Id = Guid.NewGuid();
        internal readonly Guid OwnerRun;
        internal readonly EquipmentItemDefinition Definition;
        internal EquipmentPlacement? Placement { get; private set; }
        internal EquipmentLocation Location => Placement.HasValue ? EquipmentLocation.Installed : EquipmentLocation.Stock;

        internal EquipmentInstance(Guid ownerRun, EquipmentItemDefinition definition, EquipmentPlacement? placement = null)
        {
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
        }

        private static readonly Lazy<(IReadOnlyList<EquipmentItemDefinition> Items, DefinitionId Starter,
            EquipmentPlacement Placement)> catalog = new(LoadCatalog);
        private readonly SurvivalRun run;
        private readonly Guid owner = Guid.NewGuid();
        private readonly List<EquipmentInstance> stock = new();
        private readonly HashSet<Guid> requests = new();
        private readonly Dictionary<DefinitionId, int> counts = new();
        internal static IReadOnlyList<EquipmentItemDefinition> Definitions => catalog.Value.Items;
        internal IReadOnlyList<EquipmentItemDefinition> Catalog => Definitions;
        internal IReadOnlyList<EquipmentInstance> Stock { get; }
        internal EquipmentInstance StarterWeapon { get; }
        internal (Guid Command, EquipmentItemDefinition Item, BigInteger Price, BigInteger Quantity)? PendingCraft { get; private set; }

        internal EquipmentStock(SurvivalRun run)
        {
            this.run = run;
            Stock = stock.AsReadOnly();
            var data = catalog.Value;
            foreach (var item in data.Items)
                counts.Add(item.Id, 0);
            StarterWeapon = new EquipmentInstance(owner, Find(data.Starter), data.Placement);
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
                    batch[i] = new EquipmentInstance(owner, item);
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

        private EquipmentItemDefinition Find(DefinitionId id)
        {
            foreach (var item in Catalog)
                if (item.Id == id)
                    return item;
            return null;
        }

        private static (IReadOnlyList<EquipmentItemDefinition>, DefinitionId, EquipmentPlacement) LoadCatalog()
        {
            var asset = Resources.Load<TextAsset>("SurvivalEquipment");
            var data = asset == null ? null : JsonUtility.FromJson<Data>(asset.text);
            if (data?.items == null)
                throw new InvalidOperationException("SurvivalEquipment requires catalog items.");
            var items = new List<EquipmentItemDefinition>();
            var ids = new HashSet<DefinitionId>();
            foreach (var item in data.items)
            {
                var id = new DefinitionId(item.id);
                if (!ids.Add(id) || string.IsNullOrWhiteSpace(item.name) || item.price <= 0)
                    throw new InvalidOperationException($"Invalid equipment definition {id}.");

                if (!string.IsNullOrEmpty(item.weaponProfile))
                {
                    FixedGun weapon = item.weaponProfile switch
                    {
                        "autocannon" => Autocannon.Mount,
                        "laser" => Laser.Mount,
                        "cannon" => Cannon.Mount,
                        _ => throw new InvalidOperationException($"Unknown weapon profile {item.weaponProfile}.")
                    };
                    items.Add(new EquipmentItemDefinition(id, item.name, item.price, weapon, null));
                }
                else
                {
                    if (!Enum.TryParse<EquipmentEffect>(item.effect, out var effect) ||
                        !Enum.IsDefined(typeof(EquipmentEffect), effect) || item.scope != nameof(EquipmentEffectScope.Global) ||
                        item.width <= 0 || item.height <= 0 ||
                        !double.IsFinite(item.bonusFraction) || item.bonusFraction <= 0)
                        throw new InvalidOperationException($"Invalid module {id}.");
                    items.Add(new EquipmentItemDefinition(id, item.name, item.price, null,
                        (item.width, item.height, effect, EquipmentEffectScope.Global, item.bonusFraction)));
                }
            }
            var starter = new DefinitionId(data.starterItem);
            if (items.Find(item => item.Id == starter)?.Weapon is not FixedGun gun ||
                !gun.Equals(FleetMounts.AutocannonLight[0].Gun))
                throw new InvalidOperationException("The starter inventory must match the fighter's stock Autocannon.");
            return (items.AsReadOnly(), starter,
                new EquipmentPlacement(new DefinitionId(data.starterPreset), new DefinitionId(data.starterPosition)));
        }
    }
}
