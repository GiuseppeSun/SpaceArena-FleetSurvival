using System;
using System.Linq;
using System.Numerics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using NUnit.Framework;

namespace FleetSurvival.Tests
{
    public sealed class FleetRightsTests
    {
        private static DefinitionId Fighter => MixedShipProfile.LaserFighter.Configuration.Hull.Id;
        private static DefinitionId Frigate => MixedShipProfile.LaserFrigate.Configuration.Hull.Id;

        [Test]
        public void StartsWithOneFighterRightAndAddsOneDesiredPerPurchase()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var fleet = run.FleetRights;
            AssertHull(fleet, Fighter, true, 1, 1, 1, 0, 0);
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);
            AssertScrap(run, 1000);

            var offer = fleet.QuotePurchase(Fighter, HullPurchaseKind.AdditionalSlot);
            Assert.That(offer.Cost, Is.EqualTo(new BigInteger(500)));
            Assert.That(offer.RequiresConfirmation, Is.False);
            Assert.That(fleet.TrySetDesired(Fighter, 0), Is.True);
            var command = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(command, Fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Applied));
            Assert.That(fleet.RequestPurchase(command, Fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Rejected));
            AssertHull(fleet, Fighter, true, 2, 1, 1, 0, 1);
            AssertScrap(run, 500);
        }

        [Test]
        public void LargePurchaseRechecksFundsAndGrantsUnlockWithFirstSlotOnce()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var fleet = run.FleetRights;
            var unlock = HullPurchaseKind.Unlock;
            Assert.That(fleet.RequestPurchase(Guid.NewGuid(), Frigate, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Rejected));
            var rejected = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(rejected, Frigate, unlock), Is.EqualTo(HullPurchaseResult.Rejected));
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);
            AssertScrap(run, 1000);
            CreditSyntheticBattle(run.Survival, new InstanceId(10000), 16_000d);
            AssertScrap(run, 20200);
            Assert.That(fleet.RequestPurchase(rejected, Frigate, unlock), Is.EqualTo(HullPurchaseResult.Rejected));

            var cancelled = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(cancelled, Frigate, unlock),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            Assert.That(fleet.ConfirmPurchase(Guid.NewGuid()), Is.False);
            Assert.That(fleet.CancelPurchase(cancelled), Is.True);
            Assert.That(fleet.ConfirmPurchase(cancelled), Is.False);
            Assert.That(fleet.RequestPurchase(cancelled, Frigate, unlock), Is.EqualTo(HullPurchaseResult.Rejected));
            AssertScrap(run, 20200);
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);

            var stale = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(stale, Frigate, unlock), Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            var station = run.DreadnoughtUnit;
            Assert.That(run.Combat.QueueDiagnosticHit(station.Id, station.Motor.Snapshot.Resources.Shield, 0f), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(station.Id, 0f, 500_000f), Is.True);
            run.Combat.AdvanceStep();
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 500_000d), Is.True);
            Assert.That(fleet.ConfirmPurchase(stale), Is.False);
            AssertScrap(run, 19950);
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);

            CreditSyntheticBattle(run.Survival, new InstanceId(10001), 100d);
            var command = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(command, Frigate, unlock), Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            AssertScrap(run, 20070);
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);
            Assert.That(fleet.ConfirmPurchase(command), Is.True);
            Assert.That(fleet.ConfirmPurchase(command), Is.False);
            Assert.That(fleet.RequestPurchase(command, Frigate, unlock), Is.EqualTo(HullPurchaseResult.Rejected));
            Assert.That(fleet.QuotePurchase(Frigate, unlock).Availability,
                Is.EqualTo(HullPurchaseAvailability.AlreadyUnlocked));
            Assert.That(fleet.RequestPurchase(Guid.NewGuid(), Frigate, unlock), Is.EqualTo(HullPurchaseResult.Rejected));
            AssertHull(fleet, Frigate, true, 1, 1, 0, 1, 0);
            AssertScrap(run, 70);
        }

        [Test]
        public void DesiredCountAndLossChangeDemandWhileKeepingRights()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var fleet = run.FleetRights;
            BuyFighterSlot(fleet);
            BuyFighterSlot(fleet);
            Assert.That(fleet.TrySetDesired(Frigate, 0), Is.False);
            Assert.That(fleet.TrySetDesired(Fighter, -1), Is.False);
            Assert.That(fleet.TrySetDesired(Fighter, 4), Is.False);
            AssertHull(fleet, Fighter, true, 3, 3, 1, 2, 0);

            Assert.That(fleet.TrySetDesired(Fighter, 0), Is.True);
            AssertHull(fleet, Fighter, true, 3, 0, 1, 0, 2);
            Assert.That(run.Lead.Alive, Is.True);
            AssertScrap(run, 0);

            QueueDefeat(run, run.Lead);
            run.Combat.AdvanceStep();
            AssertHull(fleet, Fighter, true, 3, 0, 0, 0, 3);
            Assert.That(fleet.TrySetDesired(Fighter, 2), Is.True);
            AssertHull(fleet, Fighter, true, 3, 2, 0, 2, 1);
            AssertScrap(run, 0);
        }

        [Test]
        public void PreparationAndPausedActiveAllowManagementUntilTerminalAndNewRunResetsIt()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            var fleet = run.FleetRights;
            BuyFighterSlot(fleet);
            CreditSyntheticBattle(run.Survival, new InstanceId(10000), 30_000d);
            Assert.That(run.StartBattle(), Is.True);
            Assert.That(fleet.TrySetDesired(Fighter, 1), Is.True);
            BuyFighterSlot(fleet);
            run.Survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = run.Survival.Time.Paused;
            Assert.That(run.Combat.Movement.Paused, Is.True);
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Active));
            BuyFighterSlot(fleet);
            Assert.That(fleet.TrySetDesired(Fighter, 4), Is.True);
            var command = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(command, Frigate, HullPurchaseKind.Unlock),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            Assert.That(fleet.ConfirmPurchase(command), Is.True);
            AssertHull(fleet, Frigate, true, 1, 1, 0, 1, 0);
            var pending = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(pending, Frigate, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));

            Assert.That(run.EndRun(), Is.True);
            Assert.That(fleet.ConfirmPurchase(pending), Is.False);
            Assert.That(fleet.QuotePurchase(Fighter, HullPurchaseKind.AdditionalSlot).Availability,
                Is.EqualTo(HullPurchaseAvailability.RunEnded));
            Assert.That(fleet.RequestPurchase(Guid.NewGuid(), Fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Rejected));
            Assert.That(fleet.RequestPurchase(Guid.NewGuid(), Frigate, HullPurchaseKind.Unlock),
                Is.EqualTo(HullPurchaseResult.Rejected));
            Assert.That(fleet.TrySetDesired(Fighter, 0), Is.False);
            AssertHull(fleet, Fighter, true, 4, 4, 1, 3, 0);
            AssertHull(fleet, Frigate, true, 1, 1, 0, 1, 0);
            AssertScrap(run, 15500);

            using var fresh = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            AssertHull(fresh.FleetRights, Fighter, true, 1, 1, 1, 0, 0);
            AssertHull(fresh.FleetRights, Frigate, false, 0, 0, 0, 0, 0);
            AssertScrap(fresh, 1000);
        }

        [Test]
        public void DiagnosticBattleFundsFrigateRightsWithoutCreatingShips()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41, diagnosticWaveNumber: 17);
            var fleet = run.FleetRights;
            int waveReward = (int)run.Survival.Wave.TotalReward;
            BuyFighterSlot(fleet);
            BuyFighterSlot(fleet);
            AssertScrap(run, 0);
            AssertHull(fleet, Fighter, true, 3, 3, 1, 2, 0);

            Assert.That(run.StartBattle(), Is.True);
            AssertHull(fleet, Fighter, true, 3, 3, 1, 2, 0);
            AssertHull(fleet, Frigate, false, 0, 0, 0, 0, 0);
            run.Combat.AdvanceStep();
            foreach (var enemy in run.Participants.Skip(SurvivalRun.FirstEnemy))
            {
                FleetMountTests.Place(enemy, enemy.Motor.Snapshot.Kinematics.Position.normalized * 49_000f);
                QueueDefeat(run, enemy);
            }
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            AssertScrap(run, waveReward);

            var unlock = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(unlock, Frigate, HullPurchaseKind.Unlock),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            Assert.That(fleet.ConfirmPurchase(unlock), Is.True);
            AssertScrap(run, waveReward - 20000);
            AssertHull(fleet, Frigate, true, 1, 1, 0, 1, 0);

            var quote = fleet.QuotePurchase(Frigate, HullPurchaseKind.AdditionalSlot);
            Assert.That(quote.Cost, Is.EqualTo(new BigInteger(15000)));
            Assert.That(quote.RequiresConfirmation, Is.True);
            var slot = Guid.NewGuid();
            Assert.That(fleet.RequestPurchase(slot, Frigate, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.AwaitingConfirmation));
            AssertScrap(run, waveReward - 20000);
            Assert.That(fleet.ConfirmPurchase(slot), Is.True);
            AssertScrap(run, waveReward - 35000);
            AssertHull(fleet, Frigate, true, 2, 2, 0, 2, 0);

            Assert.That(fleet.TrySetDesired(Fighter, 0), Is.True);
            Assert.That(fleet.TrySetDesired(Frigate, 1), Is.True);
            run.Combat.AdvanceStep();
            AssertHull(fleet, Fighter, true, 3, 0, 1, 0, 1);
            Assert.That(fleet.ReadHull(Fighter).BuildingCount, Is.EqualTo(1));
            AssertHull(fleet, Frigate, true, 2, 1, 0, 0, 1);
            Assert.That(run.FleetRights.ReadHull(Frigate).BuildingCount, Is.EqualTo(1));
            Assert.That(run.LiveShips, Is.EqualTo(2));
            AssertScrap(run, waveReward - 35000);
        }

        private static void CreditSyntheticBattle(SurvivalRun run, InstanceId ship, double br)
        {
            run.StartDiagnosticBattle(new[] { (ship, br) });
            run.EnemyDestroyed(ship);
            run.CompleteStep(true);
        }

        private static void BuyFighterSlot(FleetRights fleet) =>
            Assert.That(fleet.RequestPurchase(Guid.NewGuid(), Fighter, HullPurchaseKind.AdditionalSlot),
                Is.EqualTo(HullPurchaseResult.Applied));

        private static void QueueDefeat(MixedRun run, MixedRun.Participant ship) =>
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, ship.Motor.Snapshot.Resources.Shield + 1f, 1e15f),
                Is.True);

        private static void AssertScrap(MixedRun run, int expected) =>
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(expected)));

        private static void AssertHull(FleetRights fleet, DefinitionId id, bool unlocked, int slots, int desired,
            int alive, int deficit, int unused)
        {
            var hull = fleet.ReadHull(id);
            Assert.That(hull.Hull, Is.EqualTo(id));
            Assert.That(hull.Unlocked, Is.EqualTo(unlocked));
            Assert.That(hull.PurchasedSlots, Is.EqualTo(new BigInteger(slots)));
            Assert.That(hull.DesiredCount, Is.EqualTo(new BigInteger(desired)));
            Assert.That(hull.AliveCount, Is.EqualTo(alive));
            Assert.That(hull.Deficit, Is.EqualTo(new BigInteger(deficit)));
            Assert.That(hull.UnusedSlots, Is.EqualTo(new BigInteger(unused)));
        }
    }
}
