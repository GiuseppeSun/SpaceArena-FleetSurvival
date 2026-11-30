using System;
using System.Linq;
using FleetSurvival.Core;

namespace FleetSurvival.Combat
{
    internal sealed class SurvivalTrialOptions
    {
        internal string Strategy { get; private set; }
        internal string Output { get; private set; }
        internal int Seed => 41;

        internal static SurvivalTrialOptions FromArguments(string[] args)
        {
            int index = Array.IndexOf(args, "-survival-trial");
            if (index < 0)
                return null;
            int output = Array.IndexOf(args, "-survival-results");
            if (index + 1 >= args.Length || args[index + 1] is not ("A" or "B" or "C" or "D") ||
                output < 0 || output + 1 >= args.Length || args[output + 1].StartsWith("-"))
                throw new ArgumentException("Use -survival-trial A|B|C|D -survival-results <directory>.");
            return new SurvivalTrialOptions { Strategy = args[index + 1], Output = args[output + 1] };
        }
    }

    internal sealed class SurvivalTrialPolicy
    {
        internal static readonly DefinitionId Fighter = MixedShipProfile.LaserFighter.Configuration.Hull.Id;
        internal static readonly DefinitionId Frigate = MixedShipProfile.LaserFrigate.Configuration.Hull.Id;
        private static readonly DefinitionId Auto = new("equipment.weapon.autocannon");
        private static readonly DefinitionId Laser = new("equipment.weapon.laser");
        private static readonly DefinitionId Cannon = new("equipment.weapon.cannon");
        private static readonly DefinitionId Damage = new("equipment.module.weapon-amplifier");
        private static readonly DefinitionId Shield = new("equipment.module.shield-amplifier");
        private readonly MixedRun run;
        private readonly string strategy;
        private bool firstFrigate;
        private double PreparationLimit => firstFrigate ? run.Shipyard.Read(Frigate).Cycle + 15 : 45;
        private RunEconomy Economy => run.Survival.Economy;

        internal SurvivalTrialPolicy(MixedRun run, string strategy)
        {
            this.run = run;
            this.strategy = strategy;
        }

        internal void Prepare(int wave)
        {
            firstFrigate = false;
            if (strategy == "D")
            {
                Require(run.FleetRights.TrySetDesired(Fighter, 0), "Set desired");
                Order(FleetOrderKind.RetreatToBase);
                return;
            }

            var station = run.DreadnoughtUnit.Motor.Snapshot;
            if (station.Resources.Hull <= station.Stats.MaxHull * 0.9f &&
                Economy.QuoteRepair(station, station.Stats.MaxHull).Availability == RepairAvailability.Available)
                Require(run.TryRepairBase(Guid.NewGuid(), station.Stats.MaxHull), "Repair");

            if (strategy == "A")
            {
                BuySlots(Fighter, 4);
                Outfit(Fighter, new[] { Auto }, 4, 2);
                Upgrade(wave);
                BuySlots(Fighter, wave < 10 ? 12 : 100);
            }
            else if (strategy == "B")
            {
                if (wave == 1)
                    BuySlots(Fighter, 2);
                if (wave >= 3 && Economy.Balance < 5000 && !run.FleetRights.ReadHull(Frigate).Unlocked)
                    BuySlots(Fighter, 4);
                if (UnlockFrigates())
                {
                    Outfit(Frigate, new[] { Laser, Cannon, Laser, Cannon, Laser, Cannon, Laser, Laser }, 4, 2);
                    Upgrade(wave);
                    BuySlots(Frigate, 16);
                }
            }
            else
            {
                BuySlots(Fighter, 8);
                Outfit(Fighter, new[] { Laser }, 1, 1);
                if (run.FleetRights.ReadHull(Fighter).PurchasedSlots >= 8 && UnlockFrigates())
                {
                    Outfit(Frigate, new[] { Laser, Cannon, Laser, Cannon, Laser, Auto, Laser, Laser }, 4, 2);
                    Upgrade(wave);
                    while (true)
                    {
                        var light = run.FleetRights.ReadHull(Fighter).PurchasedSlots;
                        var heavy = run.FleetRights.ReadHull(Frigate).PurchasedSlots;
                        if (heavy < 10 && light >= 6 * heavy && Purchase(Frigate, HullPurchaseKind.AdditionalSlot))
                            continue;
                        if (light < 48 && Purchase(Fighter, HullPurchaseKind.AdditionalSlot))
                            continue;
                        break;
                    }
                }
            }

            Order(strategy == "B" && !run.FleetRights.ReadHull(Frigate).Unlocked
                ? FleetOrderKind.AttackEnemies : FleetOrderKind.DefendBase);
        }

        internal bool Ready(double seconds)
        {
            if (strategy == "D" || seconds >= PreparationLimit)
                return true;
            var station = run.DreadnoughtUnit.Motor.Snapshot;
            if (station.Resources.Shield < station.Stats.MaxShield * 0.95f)
                return false;

            var fighters = run.FleetRights.ReadHull(Fighter);
            if (fighters.AliveCount < fighters.DesiredCount &&
                (seconds < 2 * run.Shipyard.Read(Fighter).Cycle || run.Survival.Wave.Number == 1))
                return false;

            return !firstFrigate || run.FleetRights.ReadHull(Frigate).AliveCount != 0;
        }

        private void Order(FleetOrderKind kind) => Require(run.Command.SetGeneral(new FleetOrder(kind)), "Fleet order");

        private bool UnlockFrigates()
        {
            if (run.FleetRights.ReadHull(Frigate).Unlocked)
                return true;
            firstFrigate = Purchase(Frigate, HullPurchaseKind.Unlock);
            return firstFrigate;
        }

        private void BuySlots(DefinitionId hull, int cap)
        {
            while (run.FleetRights.ReadHull(hull).PurchasedSlots < cap && Purchase(hull, HullPurchaseKind.AdditionalSlot))
            {
            }
        }

        private bool Purchase(DefinitionId hull, HullPurchaseKind kind)
        {
            if (run.FleetRights.QuotePurchase(hull, kind).Availability != HullPurchaseAvailability.Available)
                return false;
            var command = Guid.NewGuid();
            var result = run.FleetRights.RequestPurchase(command, hull, kind);
            Require(result == HullPurchaseResult.Applied ||
                result == HullPurchaseResult.AwaitingConfirmation && run.FleetRights.ConfirmPurchase(command), "Purchase");
            return true;
        }

        private void Upgrade(int wave)
        {
            if (wave >= 6 && !run.Shipyard.Upgraded && Economy.Balance >= run.Shipyard.UpgradeCost + 2000)
                Require(run.Shipyard.TryUpgrade(Guid.NewGuid()), "Upgrade");
        }

        private void Outfit(DefinitionId hull, DefinitionId[] weapons, int damageModules, int shieldModules)
        {
            var current = run.Loadouts.ReadConfirmed(hull);
            var draft = run.Loadouts.BeginDraft(hull);
            for (int i = 0; i < weapons.Length; i++)
                Install(i, weapons[i]);
            for (int i = 0; i < damageModules + shieldModules; i++)
                Install(weapons.Length + i, i < damageModules ? Damage : Shield);
            if (draft.Changed)
                Require(run.Loadouts.Apply(draft) == RefitAvailability.Available, "Apply refit");
            else
                run.Loadouts.Cancel(draft);

            void Install(int position, DefinitionId item)
            {
                if (current.Items[position]?.Definition.Id == item)
                    return;
                var stock = run.Equipment.Stock.FirstOrDefault(candidate => candidate.Definition.Id == item &&
                    run.Loadouts.CanAssign(draft, position, candidate));
                if (stock == null)
                {
                    if (run.Equipment.Availability(item) != CraftAvailability.Available)
                        return;
                    var command = Guid.NewGuid();
                    var result = run.Equipment.RequestCraft(command, item);
                    Require(result == CraftResult.Crafted ||
                        result == CraftResult.AwaitingConfirmation && run.Equipment.ConfirmCraft(command), "Craft");
                    stock = run.Equipment.Stock[run.Equipment.Stock.Count - 1];
                }
                Require(run.Loadouts.Assign(draft, position, stock), "Assign equipment");
            }
        }

        private static void Require(bool ok, string action)
        {
            if (!ok)
                throw new InvalidOperationException("Survival trial rejected command: " + action);
        }
    }
}
