using System;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;
using BigInteger = System.Numerics.BigInteger;

namespace FleetSurvival.Tests
{
    public sealed class ShipyardTests
    {
        private static DefinitionId Fighter => MixedShipProfile.LaserFighter.Configuration.Hull.Id;
        private static DefinitionId Frigate => MixedShipProfile.LaserFrigate.Configuration.Hull.Id;
        private static readonly DefinitionId Auto = new("equipment.weapon.autocannon");
        private static readonly DefinitionId LaserId = new("equipment.weapon.laser");

        [Test]
        public void IndependentLinesReserveOneSlotAndMeasureBaseCycles()
        {
            using var run = NewRun();
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Fund(run);
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            double start = GameTime(run);
            Steps(run, 1);
            var light = run.FleetRights.ReadHull(Fighter);
            var heavy = run.FleetRights.ReadHull(Frigate);
            Assert.That((light.AliveCount, light.BuildingCount, light.ReadyCount), Is.EqualTo((1, 1, 0)));
            Assert.That((light.OccupiedSlots, light.FreeSlots, light.Deficit), Is.EqualTo(
                (new BigInteger(2), BigInteger.One, BigInteger.One)));
            Assert.That((heavy.AliveCount, heavy.BuildingCount, heavy.ReadyCount), Is.EqualTo((0, 1, 0)));

            Until(run, () => run.Shipyard.Read(Fighter).State == LineState.Ready, 749);
            Assert.That(GameTime(run) - start, Is.EqualTo(15d).Within(1e-8));
            Assert.That(run.Shipyard.Read(Frigate).Progress, Is.EqualTo(0.125d).Within(1e-8));
            var fighter = StepLaunch(run, Fighter);
            AssertPoseAndResources(fighter, 360, 919.5f, -600, Vector3.right);
            Assert.That(run.FleetRights.ReadHull(Fighter).OccupiedSlots, Is.EqualTo(new BigInteger(2)));
            Until(run, () => run.FleetRights.ReadHull(Fighter).AliveCount == 3, 800);
            Until(run, () => run.Shipyard.Read(Frigate).State == LineState.Ready, 6000);
            Assert.That(GameTime(run) - start, Is.EqualTo(120d).Within(1e-8));
            var frigate = StepLaunch(run, Frigate);
            AssertPoseAndResources(frigate, 200, -933f, 600, Vector3.left);
            Assert.That(frigate.Battery.Mounts, Is.Empty);
            Assert.That(run.FleetRights.ReadHull(Frigate).OccupiedSlots, Is.EqualTo(BigInteger.One));
            TestContext.WriteLine("Base construction 15.00 s and 120.00 s; release +0.02 s. Velocity 360 m/s and 200 m/s.");
        }

        [Test]
        public void LossTriggersFreeReplacementAndReducingDemandPreservesCurrentWork()
        {
            using var run = NewRun();
            var starter = run.Equipment.StarterWeapon;
            var original = run.Loadouts.ReadConfirmed(Fighter);
            var lost = run.Lead.Id;
            var balance = run.Survival.Economy.Balance;
            Defeat(run, run.Lead);
            Steps(run, 1);
            Assert.That(run.FleetRights.ReadHull(Fighter).BuildingCount, Is.EqualTo(1));
            Assert.That(run.FleetRights.TrySetDesired(Fighter, 0), Is.True);
            Until(run, () => run.Shipyard.Read(Fighter).State == LineState.Ready, 749);
            var replacement = StepLaunch(run, Fighter);
            Assert.That(replacement.Id.Value, Is.GreaterThan(lost.Value));
            Assert.That(replacement.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(Autocannon.Mount));
            Assert.That(run.Loadouts.ReadConfirmed(Fighter), Is.SameAs(original));
            Assert.That(starter.Location, Is.EqualTo(EquipmentLocation.Installed));
            Assert.That(run.Equipment.Stock, Is.Empty);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(balance));
            Assert.That(run.FleetRights.ReadHull(Fighter).PurchasedSlots, Is.EqualTo(BigInteger.One));
            Defeat(run, replacement);
            Steps(run, 1);
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Waiting));
            Assert.That(run.FleetRights.ReadHull(Fighter).FreeSlots, Is.EqualTo(BigInteger.One));
        }

        [Test]
        public void StopPauseAndUpgradePreserveWorkAndUpgradedCycles()
        {
            using var run = NewRun();
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.False);
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Fund(run);
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            Steps(run, 250);
            var before = run.Shipyard.Read(Fighter).Progress;
            Assert.That(before, Is.EqualTo(1d / 3).Within(1e-8));
            Assert.That(run.Shipyard.SetEnabled(Fighter, false), Is.True);
            Steps(run, 25);
            Assert.That(run.Shipyard.Read(Fighter).Progress, Is.EqualTo(before));
            var heavyBefore = run.Shipyard.Read(Frigate).Progress;
            Assert.That(heavyBefore, Is.GreaterThan(5d / 120d));
            TogglePause(run);
            var balance = run.Survival.Economy.Balance;
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.False);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(balance - 10000));
            Assert.That(run.Shipyard.SetEnabled(Fighter, true), Is.True);
            Steps(run, 400);
            Assert.That(run.Shipyard.Read(Fighter).Progress, Is.EqualTo(before));
            Assert.That(run.Shipyard.Read(Frigate).Progress, Is.EqualTo(heavyBefore));
            Assert.That(run.Shipyard.Read(Fighter).Remaining, Is.EqualTo(10d / 1.5d).Within(1e-8));
            TogglePause(run);
            Steps(run, 333);
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Building));
            Steps(run, 1);
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Ready));
            StepLaunch(run, Fighter);

            using var fresh = NewRun();
            Buy(fresh, Fighter, HullPurchaseKind.AdditionalSlot);
            Fund(fresh);
            Buy(fresh, Frigate, HullPurchaseKind.Unlock);
            Assert.That(fresh.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            Until(fresh, () => fresh.Shipyard.Read(Fighter).State == LineState.Ready, 500);
            Assert.That(GameTime(fresh), Is.EqualTo(10d).Within(1e-8));
            StepLaunch(fresh, Fighter);
            Until(fresh, () => fresh.Shipyard.Read(Frigate).State == LineState.Ready, 3499);
            Assert.That(GameTime(fresh), Is.EqualTo(80d).Within(1e-8));
            TestContext.WriteLine("Improved construction 10.00 s and 80.00 s; 5.00 fighter work seconds survived upgrade.");
        }

        [Test]
        public void CorridorBlocksReadyShipUntilClearAndOverspeedDecaysUnderPhysics()
        {
            using var run = NewRun();
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            var obstacle = run.Combat.Movement.AddObstacle(new Vector3(1020, 0, -600), new Vector3(20, 30, 30));
            Physics.SyncTransforms();
            Steps(run, 760);
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Blocked));
            Assert.That(run.FleetRights.ReadHull(Fighter).ReadyCount, Is.EqualTo(1));
            Assert.That(run.FleetRights.ReadHull(Fighter).AliveCount, Is.EqualTo(1));
            Assert.That(run.Shipyard.SetEnabled(Fighter, false), Is.True);
            obstacle.enabled = false;
            Steps(run, 5);
            Assert.That(run.FleetRights.ReadHull(Fighter).ReadyCount, Is.EqualTo(1));
            Assert.That(run.Shipyard.SetEnabled(Fighter, true), Is.True);
            TogglePause(run);
            Steps(run, 5);
            Assert.That(run.FleetRights.ReadHull(Fighter).ReadyCount, Is.EqualTo(1));
            TogglePause(run);

            var fighter = StepLaunch(run, Fighter);
            AssertPoseAndResources(fighter, 360, 919.5f, -600, Vector3.right);
            Assert.That(run.SetControl(fighter.Id, ShotOrigin.Manual), Is.False);
            Steps(run, 1);
            var speed = fighter.Motor.Snapshot.Kinematics.LinearVelocity.magnitude;
            Assert.That(speed, Is.InRange(180.001f, 359.999f));
            Until(run, () => !fighter.Launch.HasValue, 350);
            var pose = fighter.Motor.Snapshot.Kinematics;
            Assert.That(pose.Position.x, Is.GreaterThan(1039.5f));
            Assert.That(pose.LinearVelocity.magnitude, Is.LessThanOrEqualTo(180f));
            Assert.That(fighter.Ai.Task, Is.EqualTo(CombatTask.DefendArea));
            Assert.That(fighter.Alive, Is.True);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(500)));
            TestContext.WriteLine($"First decelerated tick {speed:F2} m/s; AI handoff {pose.LinearVelocity.magnitude:F2} m/s.");
        }

        [Test]
        public void ReleaseUsesLatestConfirmedPresetAndTerminalStopsAllOperations()
        {
            using var run = NewRun();
            Fund(run);
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            var blocker = run.Combat.Movement.AddObstacle(new Vector3(-1000, 0, 600), Vector3.one * 24f);
            var stock = run.Equipment;
            Assert.That(stock.RequestCraft(Guid.NewGuid(), LaserId, 2), Is.EqualTo(CraftResult.Crafted));
            var draft = run.Loadouts.BeginDraft(Frigate);
            Assert.That(run.Loadouts.Assign(draft, 0, stock.Stock[0]), Is.True);
            Steps(run, 400);
            var before = run.Shipyard.Read(Frigate).Progress;
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            Assert.That(run.Shipyard.Read(Frigate).Progress, Is.EqualTo(before));
            Until(run, () => run.Shipyard.Read(Frigate).State == LineState.Blocked, 5601);
            draft = run.Loadouts.BeginDraft(Frigate);
            Assert.That(run.Loadouts.Assign(draft, 1, stock.Stock.Single()), Is.True);
            Assert.That(run.Loadouts.Move(draft, 0, 2), Is.True);
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            var latest = run.Loadouts.ReadConfirmed(Frigate);
            draft = run.Loadouts.BeginDraft(Frigate);
            Assert.That(run.Loadouts.Assign(draft, 1, null), Is.True);
            blocker.enabled = false;
            var frigate = StepLaunch(run, Frigate);
            Assert.That(frigate.Battery.Mounts.Select(mount => mount.Spec), Is.EqualTo(latest.Mounts.ToArray()));
            Assert.That(frigate.Rating.Actual, Is.EqualTo(latest.Rating.Actual));
            Assert.That(frigate.Motor.Snapshot.Stats, Is.EqualTo(latest.Stats));
            Assert.That(stock.Stock, Is.Empty);
            Assert.That(stock.Count(LaserId), Is.Zero);
            Assert.That(ReferenceEquals(latest, run.Loadouts.ReadConfirmed(Frigate)), Is.True);

            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Steps(run, 30);
            var progress = run.Shipyard.Read(Fighter).Progress;
            Defeat(run, run.DreadnoughtUnit);
            Steps(run, 1);
            Assert.That(run.Survival.End, Is.EqualTo(RunEnd.Defeat));
            Steps(run, 1000);
            Assert.That(run.Shipyard.Read(Fighter).Progress, Is.EqualTo(progress));
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.False);
            Assert.That(run.Shipyard.SetEnabled(Fighter, false), Is.False);
        }

        [Test]
        public void BatchCraftCommitsUniqueStockAtomicallyAndRechecksStaleConfirmation()
        {
            using var run = NewRun();
            var stock = run.Equipment;
            var cmd = Guid.NewGuid();
            Assert.That(stock.MaxQuantity(stock.Catalog.First()), Is.EqualTo(new BigInteger(2)));
            Assert.That(stock.RequestCraft(Guid.NewGuid(), Auto, 3), Is.EqualTo(CraftResult.Rejected));
            Assert.That(stock.RequestCraft(Guid.NewGuid(), Auto, 0), Is.EqualTo(CraftResult.Rejected));
            Assert.That(stock.RequestCraft(Guid.NewGuid(), Auto, BigInteger.Pow(10, 30)), Is.EqualTo(CraftResult.Rejected));
            Assert.That(stock.Stock, Is.Empty);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(1000)));
            Assert.That(stock.RequestCraft(cmd, Auto, 2), Is.EqualTo(CraftResult.Crafted));
            Assert.That(stock.RequestCraft(cmd, Auto, 2), Is.EqualTo(CraftResult.Rejected));
            Assert.That(stock.Count(Auto), Is.EqualTo(2));
            Assert.That(stock.Stock.Select(item => item.Id).Distinct().Count(), Is.EqualTo(2));
            Assert.That(stock.Stock.All(item => item.Location == EquipmentLocation.Stock), Is.True);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(BigInteger.Zero));

            Fund(run, 20000);
            cmd = Guid.NewGuid();
            Assert.That(stock.RequestCraft(cmd, LaserId, 20), Is.EqualTo(CraftResult.AwaitingConfirmation));
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            Assert.That(stock.ConfirmCraft(cmd), Is.False);
            Assert.That(stock.Count(LaserId), Is.Zero);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(4000)));
            Fund(run, 20000);
            var command = Guid.NewGuid();
            Assert.That(stock.RequestCraft(command, LaserId, 20), Is.EqualTo(CraftResult.AwaitingConfirmation));
            Assert.That(run.StartBattle(), Is.True);
            TogglePause(run);
            Assert.That(stock.ConfirmCraft(command), Is.True);
            Assert.That(stock.ConfirmCraft(command), Is.False);
            Assert.That(stock.Stock.Select(item => item.Id).Distinct().Count(), Is.EqualTo(22));
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(8000)));
            Assert.That(run.EndRun(), Is.True);
            Assert.That(stock.RequestCraft(Guid.NewGuid(), Auto, 2), Is.EqualTo(CraftResult.Rejected));
        }

        [Test]
        public void IntegratedRunProducesReplenishesRefitsLaunchesAndFreezes()
        {
            using var run = NewRun();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(run.AlliedShipCount, Is.EqualTo(1));
            Assert.That(run.EnemiesRemaining, Is.Zero);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(new BigInteger(1000)));
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Buy(run, Fighter, HullPurchaseKind.AdditionalSlot);
            Until(run, () => run.AlliedShipCount == 3, 1600);
            Defeat(run, run.Lead);
            Steps(run, 1);
            Assert.That(run.AlliedShipCount, Is.EqualTo(2));
            Assert.That(run.FleetRights.ReadHull(Fighter).BuildingCount, Is.EqualTo(1));
            Until(run, () => run.AlliedShipCount == 3, 800);
            Assert.That(run.Survival.Economy.Balance, Is.EqualTo(BigInteger.Zero));

            Fund(run);
            Defeat(run, Latest(run, Fighter));
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            Steps(run, 100);
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Building));
            Assert.That(run.Shipyard.Read(Frigate).State, Is.EqualTo(LineState.Building));
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), LaserId, 3), Is.EqualTo(CraftResult.Crafted));
            var draft = run.Loadouts.BeginDraft(Frigate);
            var gun = run.Equipment.Stock[0];
            Assert.That(run.Loadouts.Assign(draft, 0, gun), Is.True);
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            var progress = run.Shipyard.Read(Frigate).Progress;
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            Assert.That(run.Shipyard.Read(Frigate).Progress, Is.EqualTo(progress));
            Until(run, () => run.FleetRights.ReadHull(Frigate).AliveCount == 1, 4000);
            var frigate = Latest(run, Frigate);
            Assert.That(frigate.Battery.Mounts.Single().Spec.Gun, Is.EqualTo(Laser.Mount));
            Assert.That(run.Loadouts.ReadConfirmed(Frigate).Items[0], Is.SameAs(gun));
            Until(run, () => !frigate.Launch.HasValue, 400);

            Assert.That(run.StartBattle(), Is.True);
            Assert.That(run.EnemiesRemaining, Is.EqualTo(10));
            Steps(run, 1);
            Assert.That(run.CyclePilot(-1), Is.True);
            Assert.That(run.Piloted, Is.SameAs(frigate));
            var light = Latest(run, Fighter);
            var target = run.DreadnoughtUnit.Motor.Snapshot.Kinematics.Position;
            Assert.That(MixedArena.TargetDistanceLabel(target + new Vector3(0, 350, 0), target), Is.EqualTo("350 м"));
            Assert.That(MixedArena.TargetDistanceLabel(target + new Vector3(0, 1250, 0), target), Is.EqualTo("1,25 км"));
            Assert.That(run.SetControl(light.Id, ShotOrigin.Manual), Is.True);
            Assert.That(MixedArena.TargetDistanceLabel(light.Motor.Snapshot.Kinematics.Position, target), Does.EndWith(" км"));

            Assert.That(run.Shipyard.SetEnabled(Fighter, false), Is.True);
            run.Survival.Time.ChangeSpeed(3);
            Assert.That(run.Survival.Time.Requested, Is.EqualTo(8d));
            TogglePause(run);
            Assert.That(run.Survival.Time.Effective, Is.Zero);
            Assert.That(run.Loadouts.Availability(draft), Is.EqualTo(RefitAvailability.ActiveBattle));
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 5000), Is.False);
            int tick = run.Combat.Movement.StepNumber;
            Assert.That(run.EndRun(), Is.True);
            Steps(run, 500);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(tick));
            Assert.That(run.Shipyard.Read(Fighter).State, Is.EqualTo(LineState.Ended));
            using var fresh = NewRun();
            Assert.That(fresh.Shipyard.Read(Fighter).Enabled, Is.True);
            Assert.That(fresh.Shipyard.Upgraded, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProducedFrigateRespondsToWaveWithItsConfirmedEquipment(bool armed)
        {
            using var run = NewRun();
            Fund(run);
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            if (armed)
            {
                var cannon = new DefinitionId("equipment.weapon.cannon");
                Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), cannon), Is.EqualTo(CraftResult.Crafted));
                var draft = run.Loadouts.BeginDraft(Frigate);
                Assert.That(run.Loadouts.Assign(draft, 0, run.Equipment.Stock.Single()), Is.True);
                Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            }

            Until(run, () => run.FleetRights.ReadHull(Frigate).AliveCount == 1, 4001);
            var frigate = Latest(run, Frigate);
            Until(run, () => !frigate.Launch.HasValue, 400);
            Until(run, () => frigate.Motor.Snapshot.Kinematics.LinearVelocity.magnitude < 0.5f, 1200);
            var beforeWave = frigate.Motor.Snapshot.Kinematics.Position;
            Assert.That(run.StartBattle(), Is.True);

            if (!armed)
            {
                // With hostiles still outside the arena, take cover near the dreadnought.
                Steps(run, 150);
                var inCover = frigate.Motor.Snapshot.Kinematics.Position;
                Assert.That(Vector3.Distance(beforeWave, inCover), Is.GreaterThan(5f));
                Assert.That(inCover.magnitude, Is.LessThan(3000f));
                var order = new FleetOrder(FleetOrderKind.AttackEnemies);
                Assert.That(run.Command.SetIndividual(new[] { frigate.Id }, order), Is.EqualTo(1));
                var nearbyEnemy = run.Participants[SurvivalRun.FirstEnemy];
                // The armed fleet can engage, while the unarmed frigate continues to take cover.
                FleetMountTests.Place(nearbyEnemy, inCover + Vector3.down * 2300f);
                Steps(run, 125);
                Assert.That(frigate.Motor.Snapshot.Kinematics.Position.y - inCover.y, Is.GreaterThan(2f));
                Assert.That(frigate.Ai.Target.IsValid, Is.False);
                Assert.That(frigate.Battery.Mounts, Is.Empty);
                Assert.That(FleetMountTests.SourceShots(run, frigate), Is.Empty);
                return;
            }

            Until(run, () => frigate.Ai.Target.IsValid, 2000);
            Assert.That(run.TryGetLiving(frigate.Ai.Target, out var target), Is.True);
            Assert.That(target.Motor.Snapshot.Kinematics.Position.magnitude, Is.LessThanOrEqualTo(run.ArenaRadius));
            Until(run, () => Vector3.Distance(beforeWave, frigate.Motor.Snapshot.Kinematics.Position) > 30f, 750);
            // Keep the acquired target outside the dreadnought's range so its volley cannot mask the frigate's fire.
            var testPosition = Vector3.right * 18_000f;
            FleetMountTests.Place(frigate, testPosition);
            FleetMountTests.Place(target, testPosition + new Vector3(0, 300f, 3500f));
            Until(run, () => FleetMountTests.SourceShots(run, frigate).Any(), 450);
        }

        [Test]
        public void AdditionalFrigateBarrelsRaisePeakDpsAndRatingUntilEnergySaturates()
        {
            using var run = NewRun();
            Fund(run);
            Buy(run, Frigate, HullPurchaseKind.Unlock);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.True);
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), LaserId, 8), Is.EqualTo(CraftResult.Crafted));
            var lasers = run.Equipment.Stock.ToArray();

            var draft = run.Loadouts.BeginDraft(Frigate);
            Assert.That(run.Loadouts.Assign(draft, 0, lasers[0]), Is.True);
            var single = draft.Preview;
            Assert.That(run.Loadouts.Assign(draft, 1, lasers[1]), Is.True);
            var twin = draft.Preview;
            Assert.That(twin.Mounts.Span[1].AdditionalBarrel, Is.True);
            Assert.That(twin.Rating.Actual, Is.GreaterThan(single.Rating.Actual));
            Assert.That(twin.TotalHullDps, Is.EqualTo(2 * single.TotalHullDps));
            for (int i = 2; i < 4; i++)
                Assert.That(run.Loadouts.Assign(draft, i, lasers[i]), Is.True);
            var four = draft.Preview;
            Assert.That(four.Rating.Energy, Is.EqualTo(1d));
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));

            Until(run, () => run.FleetRights.ReadHull(Frigate).AliveCount == 1, 4001);
            var frigate = Latest(run, Frigate);
            Assert.That(frigate.Battery.Mounts.Length, Is.EqualTo(4));
            Assert.That(frigate.Rating.Actual, Is.EqualTo(four.Rating.Actual));

            draft = run.Loadouts.BeginDraft(Frigate);
            Assert.That(run.Loadouts.Assign(draft, 4, lasers[4]), Is.True);
            var five = draft.Preview;
            Assert.That(five.Rating.Actual, Is.GreaterThan(four.Rating.Actual));
            Assert.That(five.Rating.Energy, Is.EqualTo(0.91875d).Within(1e-6));
            for (int i = 5; i < lasers.Length; i++)
                Assert.That(run.Loadouts.Assign(draft, i, lasers[i]), Is.True);
            var eight = draft.Preview;
            Assert.That(eight.TotalHullDps, Is.EqualTo(48_000d));
            Assert.That(five.TotalHullDps, Is.EqualTo(30_000d));
            Assert.That(eight.TotalShieldDps, Is.EqualTo(320d));
            Assert.That(eight.WeaponPowerWatts, Is.EqualTo(6_400e6));
            Assert.That(eight.Rating.Energy, Is.EqualTo(0.57421875d).Within(1e-6));
            Assert.That(eight.Rating.Actual, Is.EqualTo(five.Rating.Actual).Within(1e-7));
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.Available));
            Assert.That(frigate.Battery.Mounts.Length, Is.EqualTo(8));
            Assert.That(frigate.Rating.Actual, Is.EqualTo(eight.Rating.Actual));
            TestContext.WriteLine($"Frigate BR with 4/5/8 Laser: {four.Rating.Actual:F2} / {five.Rating.Actual:F2} / " +
                $"{eight.Rating.Actual:F2}. Peak hull DPS with 5/8: {five.TotalHullDps:F0} / {eight.TotalHullDps:F0}.");
        }

        private static MixedRun NewRun() => new(MixedLane.Survival, survivalSeed: 41);

        private static void Buy(MixedRun run, DefinitionId hull, HullPurchaseKind kind)
        {
            var command = Guid.NewGuid();
            var result = run.FleetRights.RequestPurchase(command, hull, kind);
            if (result == HullPurchaseResult.AwaitingConfirmation)
                Assert.That(run.FleetRights.ConfirmPurchase(command), Is.True);
            else
                Assert.That(result, Is.EqualTo(HullPurchaseResult.Applied));
        }

        private static void Fund(MixedRun run, double actualBr = 50_000)
        {
            var enemy = run.Combat.Movement.RunIds.Issue();
            run.Survival.StartDiagnosticBattle(new[] { (enemy, actualBr) });
            run.Survival.EnemyDestroyed(enemy);
            run.Survival.CompleteStep(true);
        }

        private static void Defeat(MixedRun run, MixedRun.Participant ship) =>
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, 1e12f, 1e12f), Is.True);

        private static void TogglePause(MixedRun run)
        {
            run.Survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = run.Survival.Time.Paused;
        }

        private static double GameTime(MixedRun run) => run.Combat.Movement.TimeSeconds;

        private static void Steps(MixedRun run, int count)
        {
            for (int i = 0; i < count; i++)
                run.Combat.AdvanceStep();
        }

        private static void Until(MixedRun run, Func<bool> condition, int maxSteps)
        {
            for (int i = 0; i < maxSteps && !condition(); i++)
                Steps(run, 1);
            Assert.That(condition(), Is.True, $"Unreached at {GameTime(run):F2} s");
        }

        private static MixedRun.Participant Latest(MixedRun run, DefinitionId hull) =>
            run.Participants.Where(participant => participant != null && participant.Alive &&
                participant.Motor.Snapshot.Side == ShipSide.Player && participant.Motor.Snapshot.HullId == hull)
                .OrderBy(participant => participant.Id.Value).Last();

        private static MixedRun.Participant StepLaunch(MixedRun run, DefinitionId hull)
        {
            var before = run.FleetRights.ReadHull(hull);
            Assert.That(before.ReadyCount, Is.EqualTo(1));
            Steps(run, 1);
            var after = run.FleetRights.ReadHull(hull);
            Assert.That(after.ReadyCount, Is.Zero);
            Assert.That(after.AliveCount, Is.EqualTo(before.AliveCount + 1));
            return Latest(run, hull);
        }

        private static void AssertPoseAndResources(MixedRun.Participant launched, float speed, float x, float z, Vector3 direction)
        {
            var snapshot = launched.Motor.Snapshot;
            var pose = snapshot.Kinematics;
            Assert.That(pose.Position, Is.EqualTo(new Vector3(x, 0, z)));
            Assert.That(Vector3.Dot(pose.Orientation * Vector3.forward, direction), Is.GreaterThan(0.9999f));
            Assert.That(pose.LinearVelocity, Is.EqualTo(direction * speed));
            Assert.That(pose.LinearVelocity.magnitude, Is.EqualTo(snapshot.Stats.Motion.NominalSpeed * 2));
            Assert.That(snapshot.Resources.Hull, Is.EqualTo(snapshot.Stats.MaxHull));
            Assert.That(snapshot.Resources.Shield, Is.EqualTo(snapshot.Stats.MaxShield));
            Assert.That(snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(snapshot.Stats.MaxWeaponEnergyJoules));
        }
    }
}
