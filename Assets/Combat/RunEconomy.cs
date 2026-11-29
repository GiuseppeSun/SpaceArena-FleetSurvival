using System;
using System.Collections.Generic;
using System.Numerics;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using UnityEngine;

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

        private static readonly Lazy<Data> settings = new(() =>
        {
            var asset = Resources.Load<TextAsset>("SurvivalEconomy");
            var data = asset == null ? null : JsonUtility.FromJson<Data>(asset.text);
            if (data == null || data.startingScrap < 0 || data.repairScrapPerPercent <= 0 || data.confirmationThreshold <= 0 ||
                !double.IsFinite(data.killMultiplier) || data.killMultiplier < 0d ||
                !double.IsFinite(data.completionMultiplier) || data.completionMultiplier < 0d)
                throw new InvalidOperationException("SurvivalEconomy requires valid prices and reward multipliers.");
            return data;
        });

        private readonly SurvivalRun run;
        private readonly HashSet<Guid> spendingCommands = new();
        private readonly BigInteger[] expenses = new BigInteger[Enum.GetValues(typeof(RunExpense)).Length];
        internal BigInteger StartingCapital => settings.Value.startingScrap;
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
            RoundReward(actualBr * settings.Value.killMultiplier);

        internal static BigInteger QuoteCompletion(double totalBr) =>
            RoundReward(totalBr * settings.Value.completionMultiplier);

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
            var cost = new BigInteger(Math.Ceiling(restored * (100d * settings.Value.repairScrapPerPercent) / maximum));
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

        internal static bool RequiresConfirmation(BigInteger cost) => cost >= settings.Value.confirmationThreshold;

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
