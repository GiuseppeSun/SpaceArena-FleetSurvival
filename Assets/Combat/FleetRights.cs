using System;
using System.Collections.Generic;
using System.Numerics;
using FleetSurvival.Core;
using UnityEngine;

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

        private sealed class Rights
        {
            internal readonly OfferData Offer;
            internal bool Unlocked;
            internal BigInteger Slots, Desired;

            internal Rights(OfferData offer)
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

        private static readonly Lazy<Data> settings = new(() =>
        {
            var asset = Resources.Load<TextAsset>("SurvivalFleetRights");
            var data = asset == null ? null : JsonUtility.FromJson<Data>(asset.text);
            if (data?.hulls == null)
                throw new InvalidOperationException("SurvivalFleetRights requires hull offers.");

            var stock = new HashSet<DefinitionId> { MixedShipProfile.LaserFighter.Configuration.Hull.Id,
                MixedShipProfile.LaserFrigate.Configuration.Hull.Id };
            foreach (var offer in data.hulls)
            {
                if (offer == null || !stock.Remove(new DefinitionId(offer.hullId)) ||
                    string.IsNullOrWhiteSpace(offer.displayName) || offer.unlockCost < 0 || offer.additionalSlotCost <= 0 ||
                    offer.startingSlots < 0 || offer.startingDesired < 0 || offer.startingDesired > offer.startingSlots ||
                    (offer.initiallyUnlocked ? offer.startingSlots == 0 :
                        offer.startingSlots != 0 || offer.unlockCost <= 0))
                    throw new InvalidOperationException("SurvivalFleetRights contains an invalid or duplicate hull offer.");
            }
            if (stock.Count != 0)
                throw new InvalidOperationException("SurvivalFleetRights must include both stock hull profiles.");
            return data;
        });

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
            var offers = settings.Value.hulls;
            var hulls = new (DefinitionId, string)[offers.Length];
            for (int i = 0; i < offers.Length; i++)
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
