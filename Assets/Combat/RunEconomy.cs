using System;
using System.Collections.Generic;
using System.Numerics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum RepairAvailability { Available, ActiveBattle, RunEnded, BaseDestroyed, FullHull, NoAmount, InsufficientScrap }

    internal enum RunExpense { FleetRights, Weapons, Modules, BaseRepair, Shipyard }

    internal readonly struct RepairQuote
    {
        internal readonly float TargetHull;
        internal readonly double RestoredHull;
        internal readonly BigInteger Cost;
        internal readonly RepairAvailability Availability;

        internal RepairQuote(float targetHull, double restoredHull, BigInteger cost, RepairAvailability availability)
        {
            TargetHull = targetHull;
            RestoredHull = restoredHull;
            Cost = cost;
            Availability = availability;
        }
    }

    internal sealed class RunEconomy
    {
        [Serializable]
        private sealed class Data
        {
            public int startingScrap, repairScrapPerPercent, confirmationThreshold;
            public double killMultiplier, completionMultiplier;
        }

        internal const string CatalogName = "SurvivalEconomy";
        private static Settings Stock => SurvivalCatalog.Stock.Economy;

        internal sealed class Settings
        {
            internal readonly int StartingScrap, RepairScrapPerPercent, ConfirmationThreshold;
            internal readonly double KillMultiplier, CompletionMultiplier;

            internal Settings(int startingScrap, int repairScrapPerPercent, int confirmationThreshold,
                double killMultiplier, double completionMultiplier)
            {
                StartingScrap = startingScrap;
                RepairScrapPerPercent = repairScrapPerPercent;
                ConfirmationThreshold = confirmationThreshold;
                KillMultiplier = killMultiplier;
                CompletionMultiplier = completionMultiplier;
            }

            internal BigInteger QuoteKill(double actualBr) => RoundReward(actualBr * KillMultiplier);
            internal BigInteger QuoteCompletion(double totalBr) => RoundReward(totalBr * CompletionMultiplier);
        }

        internal static Settings Load(CatalogDocument document)
        {
            var data = document.Read<Data>();
            Require(CatalogName, "$", "startingScrap", data.startingScrap >= 0, "expected nonnegative scrap");
            Require(CatalogName, "$", "repairScrapPerPercent", data.repairScrapPerPercent > 0, "expected positive price");
            Require(CatalogName, "$", "confirmationThreshold", data.confirmationThreshold > 0, "expected positive threshold");
            foreach (var (field, value) in new[] { ("killMultiplier", data.killMultiplier),
                ("completionMultiplier", data.completionMultiplier) })
                Require(CatalogName, "$", field, value >= 0, "expected nonnegative reward multiplier");
            return new Settings(data.startingScrap, data.repairScrapPerPercent, data.confirmationThreshold,
                data.killMultiplier, data.completionMultiplier);
        }

        private readonly SurvivalRun run;
        private readonly HashSet<Guid> spendingCommands = new();
        private readonly BigInteger[] expenses = new BigInteger[Enum.GetValues(typeof(RunExpense)).Length];
        internal BigInteger StartingCapital => Stock.StartingScrap;
        internal BigInteger KillIncome { get; private set; }
        internal BigInteger CompletionIncome { get; private set; }
        internal BigInteger DiagnosticAdjustment { get; private set; }
        internal BigInteger TotalIncome => StartingCapital + KillIncome + CompletionIncome;
        internal BigInteger TotalExpenses { get; private set; }
        internal BigInteger Expense(RunExpense category) => expenses[(int)category];

        internal BigInteger Balance { get; private set; }
        internal BigInteger? LastKillReward { get; private set; }
        internal BigInteger? LastCompletionReward { get; private set; }

        internal RunEconomy(SurvivalRun run)
        {
            this.run = run;
            Balance = StartingCapital;
        }

        internal BigInteger AwardKill(double actualBr, bool diagnostic)
        {
            var reward = Credit(QuoteKill(actualBr));
            if (diagnostic) DiagnosticAdjustment += reward;
            else KillIncome += reward;
            LastKillReward = reward;
            return reward;
        }

        internal BigInteger AwardCompletion(double totalBr, bool diagnostic)
        {
            var reward = Credit(QuoteCompletion(totalBr));
            if (diagnostic) DiagnosticAdjustment += reward;
            else CompletionIncome += reward;
            LastCompletionReward = reward;
            return reward;
        }

        internal static BigInteger QuoteKill(double actualBr) =>
            Stock.QuoteKill(actualBr);

        internal static BigInteger QuoteCompletion(double totalBr) =>
            Stock.QuoteCompletion(totalBr);

        private static BigInteger RoundReward(double reward) =>
            new(Math.Round(reward, MidpointRounding.AwayFromZero));

        private BigInteger Credit(BigInteger amount)
        {
            Balance += amount;
            return amount;
        }

        internal RepairQuote QuoteRepair(in ShipSnapshot ship, double requestedHull)
        {
            float current = ship.Resources.Hull, maximum = ship.Stats.MaxHull;
            float target = current;
            if (double.IsFinite(requestedHull) && requestedHull > 0d)
            {
                target = (float)Math.Min(maximum, current + requestedHull);
                // Round down to a representable hull value when the request falls between two float values.
                if ((double)target - current > requestedHull)
                    target = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(target) - 1);
            }
            double restored = (double)target - current;
            var cost = new BigInteger(Math.Ceiling(restored * (100d * Stock.RepairScrapPerPercent) / maximum));
            var availability = run.Phase switch
            {
                RunPhase.Terminal => RepairAvailability.RunEnded,
                RunPhase.Active => RepairAvailability.ActiveBattle,
                _ when ship.Resources.LifeStatus != ShipLifeStatus.Alive => RepairAvailability.BaseDestroyed,
                _ when current >= maximum => RepairAvailability.FullHull,
                _ when restored <= 0d => RepairAvailability.NoAmount,
                _ when cost > Balance => RepairAvailability.InsufficientScrap,
                _ => RepairAvailability.Available
            };
            return new RepairQuote(target, restored, cost, availability);
        }

        internal bool TryRepair(Guid command, ShipMotor station, double requestedHull)
        {
            var ship = station.Snapshot;
            var quote = QuoteRepair(ship, requestedHull);
            var cost = quote.Availability == RepairAvailability.Available ? quote.Cost : BigInteger.Zero;
            return TrySpend(command, cost, RunExpense.BaseRepair, () => station.State.SetResources(ship.Resources.Shield, quote.TargetHull,
                ship.Resources.WeaponEnergyJoules, ship.Resources.LifeStatus));
        }

        internal static bool RequiresConfirmation(BigInteger cost) => cost >= Stock.ConfirmationThreshold;

        internal bool TrySpend(Guid command, BigInteger cost, RunExpense category, Action apply)
        {
            if (run.Phase == RunPhase.Terminal || command == Guid.Empty || !spendingCommands.Add(command) ||
                cost <= BigInteger.Zero || cost > Balance)
                return false;

            // Run operations are synchronous on the simulation thread. No notifications run during the commit.
            var remaining = Balance - cost;
            apply();
            Balance = remaining;
            expenses[(int)category] += cost;
            TotalExpenses += cost;
            return true;
        }
    }
}
