using System;
using System.Collections.Generic;
using System.Numerics;
using FleetSurvival.Core;
using UnityEngine;

using static FleetSurvival.Combat.CatalogDocument;
using static FleetSurvival.Combat.SurvivalCatalog;

namespace FleetSurvival.Combat
{
    internal enum HullPurchaseKind { Unlock, AdditionalSlot }
    internal enum HullPurchaseAvailability { Available, RunEnded, UnknownOffer, Locked, AlreadyUnlocked, InsufficientScrap }
    internal enum HullPurchaseResult { Rejected, Applied, AwaitingConfirmation }

    internal readonly struct HullRightsSnapshot
    {
        internal readonly DefinitionId Hull;
        internal readonly bool Unlocked;
        internal readonly BigInteger PurchasedSlots, DesiredCount;
        internal readonly int AliveCount, BuildingCount, ReadyCount;
        internal BigInteger OccupiedSlots => (BigInteger)AliveCount + BuildingCount + ReadyCount;
        internal BigInteger Deficit => BigInteger.Max(BigInteger.Zero, DesiredCount - OccupiedSlots);
        internal BigInteger FreeSlots => BigInteger.Max(BigInteger.Zero, PurchasedSlots - OccupiedSlots);
        internal BigInteger UnusedSlots => BigInteger.Max(BigInteger.Zero,
            PurchasedSlots - BigInteger.Max(DesiredCount, OccupiedSlots));

        internal HullRightsSnapshot(DefinitionId hull, bool unlocked, BigInteger purchasedSlots,
            BigInteger desiredCount, int aliveCount, int buildingCount = 0, int readyCount = 0)
        {
            Hull = hull;
            Unlocked = unlocked;
            PurchasedSlots = purchasedSlots;
            DesiredCount = desiredCount;
            AliveCount = aliveCount;
            BuildingCount = buildingCount;
            ReadyCount = readyCount;
        }
    }

    internal readonly struct HullPurchaseQuote
    {
        internal readonly DefinitionId Hull;
        internal readonly HullPurchaseKind Kind;
        internal readonly BigInteger Cost;
        internal readonly HullPurchaseAvailability Availability;
        internal readonly bool RequiresConfirmation;

        internal HullPurchaseQuote(DefinitionId hull, HullPurchaseKind kind, BigInteger cost,
            HullPurchaseAvailability availability, bool requiresConfirmation)
        {
            Hull = hull;
            Kind = kind;
            Cost = cost;
            Availability = availability;
            RequiresConfirmation = requiresConfirmation;
        }
    }

    internal sealed class FleetRights
    {
        [Serializable]
        private sealed class Data
        {
            public OfferData[] hulls;
        }

        [Serializable]
        private sealed class OfferData
        {
            public string hullId, displayName;
            public bool initiallyUnlocked;
            public int startingSlots, startingDesired, unlockCost, additionalSlotCost;
        }

        internal sealed class Offer
        {
            internal readonly string hullId, displayName;
            internal readonly bool initiallyUnlocked;
            internal readonly int startingSlots, startingDesired, unlockCost, additionalSlotCost;

            internal Offer(string hullId, string name, bool unlocked, int slots, int desired, int unlockCost, int slotCost)
            {
                this.hullId = hullId;
                displayName = name;
                initiallyUnlocked = unlocked;
                startingSlots = slots;
                startingDesired = desired;
                this.unlockCost = unlockCost;
                additionalSlotCost = slotCost;
            }
        }

        private sealed class Rights
        {
            internal readonly Offer Offer;
            internal bool Unlocked;
            internal BigInteger Slots, Desired;

            internal Rights(Offer offer)
            {
                Offer = offer;
                Unlocked = offer.initiallyUnlocked;
                Slots = offer.startingSlots;
                Desired = offer.startingDesired;
            }

            internal void ApplyPurchase(HullPurchaseKind kind)
            {
                if (kind == HullPurchaseKind.Unlock)
                {
                    Unlocked = true;
                    Slots = Desired = BigInteger.One;
                }
                else
                {
                    var slots = Slots + BigInteger.One;
                    var desired = Desired + BigInteger.One;
                    Slots = slots;
                    Desired = desired;
                }
            }
        }

        internal const string CatalogName = "SurvivalFleetRights";

        internal static IReadOnlyList<Offer> Load(CatalogDocument document, IReadOnlyList<EquipmentLayout> layouts)
        {
            var data = document.Read<Data>();
            var offers = new List<Offer>();
            var remaining = new HashSet<DefinitionId>();
            foreach (var layout in layouts)
                remaining.Add(layout.Hull);
            foreach (var offer in data.hulls)
            {
                string key = offer.hullId;
                var id = Id(CatalogName, key, "hullId", key);
                Require(CatalogName, key, "hullId", remaining.Remove(id), "unknown or duplicate hull offer");
                Require(CatalogName, key, "displayName", !string.IsNullOrWhiteSpace(offer.displayName), "display name is empty");
                Require(CatalogName, key, "unlockCost", offer.unlockCost >= 0 &&
                    (offer.initiallyUnlocked || offer.unlockCost > 0), "invalid unlock price");
                Require(CatalogName, key, "additionalSlotCost", offer.additionalSlotCost > 0, "expected positive price");
                Require(CatalogName, key, "startingSlots", offer.initiallyUnlocked ? offer.startingSlots > 0 :
                    offer.startingSlots == 0, "slots conflict with initial unlock state");
                Require(CatalogName, key, "startingDesired", offer.startingDesired >= 0 &&
                    offer.startingDesired <= offer.startingSlots, "desired count exceeds available slots or is negative");
                offers.Add(new Offer(key, offer.displayName, offer.initiallyUnlocked, offer.startingSlots, offer.startingDesired,
                    offer.unlockCost, offer.additionalSlotCost));
            }
            foreach (var id in remaining)
                throw Error(CatalogName, id.Value, "hullId", "missing hull offer");
            return offers.AsReadOnly();
        }

        private readonly SurvivalRun run;
        private readonly Func<DefinitionId, int> countLivingAllies;
        private readonly Func<DefinitionId, (int Building, int Ready)> reservations;
        private readonly Dictionary<DefinitionId, Rights> rights = new();
        private readonly HashSet<Guid> requestedPurchases = new();
        internal IReadOnlyList<(DefinitionId Id, string Name)> Hulls { get; }
        internal (Guid Command, HullPurchaseQuote Quote)? PendingPurchase { get; private set; }
        internal bool CanManage => run.Phase is RunPhase.Preparation or RunPhase.Active;

        internal FleetRights(SurvivalRun run, Func<DefinitionId, int> countLivingAllies,
            Func<DefinitionId, (int Building, int Ready)> reservations)
        {
            this.run = run;
            this.countLivingAllies = countLivingAllies;
            this.reservations = reservations;
            var offers = SurvivalCatalog.Stock.Rights;
            var hulls = new (DefinitionId, string)[offers.Count];
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                var hull = new DefinitionId(offer.hullId);
                hulls[i] = (hull, offer.displayName);
                rights.Add(hull, new Rights(offer));
            }
            Hulls = Array.AsReadOnly(hulls);
        }

        internal HullRightsSnapshot ReadHull(DefinitionId hull)
        {
            var state = rights[hull];
            var (building, ready) = reservations(hull);
            return new HullRightsSnapshot(hull, state.Unlocked, state.Slots, state.Desired,
                countLivingAllies(hull), building, ready);
        }

        internal bool TrySetDesired(DefinitionId hull, BigInteger desired)
        {
            if (!CanManage || !rights.TryGetValue(hull, out var state) || !state.Unlocked ||
                desired < BigInteger.Zero || desired > state.Slots)
                return false;
            state.Desired = desired;
            return true;
        }

        internal HullPurchaseQuote QuotePurchase(DefinitionId hull, HullPurchaseKind kind)
        {
            if (!rights.TryGetValue(hull, out var state) ||
                kind is not (HullPurchaseKind.Unlock or HullPurchaseKind.AdditionalSlot))
                return new HullPurchaseQuote(hull, kind, BigInteger.Zero, HullPurchaseAvailability.UnknownOffer, false);

            bool unlock = kind == HullPurchaseKind.Unlock;
            int cost = unlock ? state.Offer.unlockCost : state.Offer.additionalSlotCost;
            var availability = !CanManage ? HullPurchaseAvailability.RunEnded :
                unlock && state.Unlocked ? HullPurchaseAvailability.AlreadyUnlocked :
                !unlock && !state.Unlocked ? HullPurchaseAvailability.Locked :
                run.Economy.Balance < cost ? HullPurchaseAvailability.InsufficientScrap :
                HullPurchaseAvailability.Available;
            return new HullPurchaseQuote(hull, kind, cost, availability, RunEconomy.RequiresConfirmation(cost));
        }

        internal HullPurchaseResult RequestPurchase(Guid command, DefinitionId hull, HullPurchaseKind kind)
        {
            if (command == Guid.Empty || !requestedPurchases.Add(command))
                return HullPurchaseResult.Rejected;

            var quote = QuotePurchase(hull, kind);
            if (quote.Availability != HullPurchaseAvailability.Available)
                return HullPurchaseResult.Rejected;
            if (!quote.RequiresConfirmation)
                return Purchase(command, quote) ? HullPurchaseResult.Applied : HullPurchaseResult.Rejected;
            if (PendingPurchase.HasValue)
                return HullPurchaseResult.Rejected;

            PendingPurchase = (command, quote);
            return HullPurchaseResult.AwaitingConfirmation;
        }

        internal bool ConfirmPurchase(Guid command)
        {
            if (PendingPurchase is not { } pending || pending.Command != command)
                return false;
            PendingPurchase = null;
            var current = QuotePurchase(pending.Quote.Hull, pending.Quote.Kind);
            return current.Cost == pending.Quote.Cost && current.Availability == HullPurchaseAvailability.Available &&
                Purchase(command, current);
        }

        internal bool CancelPurchase(Guid command)
        {
            if (PendingPurchase?.Command != command)
                return false;
            PendingPurchase = null;
            return true;
        }

        private bool Purchase(Guid command, HullPurchaseQuote quote) =>
            run.Economy.TrySpend(command, quote.Cost, RunExpense.FleetRights, () => rights[quote.Hull].ApplyPurchase(quote.Kind));
    }
}
