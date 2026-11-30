using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using FleetSurvival.Combat;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using BigInteger = System.Numerics.BigInteger;

namespace FleetSurvival.Tests
{
    public sealed class WaveLifecycleTests
    {
        private static readonly DefinitionId Fighter = MixedShipProfile.LaserFighter.Configuration.Hull.Id;

        [Test]
        public void AllTwentyWavesSettleOnceAndVictoryFreezesTheRun()
        {
            using var run = NewRun();
            var survival = run.Survival;
            var manifests = new HashSet<string>();
            var participants = new HashSet<InstanceId>();
            int destroyed = 0;
            BigInteger earned = 0;
            var first = survival.Wave;
            Assert.That(first.Count, Is.EqualTo(10));
            Assert.That(first.Directions.Count, Is.EqualTo(1));
            Assert.That(first.ActualBr, Is.EqualTo(Enumerable.Repeat(SurvivalEconomyTests.StarterFighterRating, 10).Sum()));

            for (int number = 1; number <= 20; number++)
            {
                Assert.That(survival.Phase, Is.EqualTo(RunPhase.Preparation));
                var manifest = survival.Wave;
                Assert.That(manifest.Number, Is.EqualTo(number));
                Assert.That(manifests.Add(manifest.Id), Is.True);
                Assert.That(survival.CompletedWaves, Is.EqualTo(number - 1));
                Assert.That(run.StartBattle(), Is.True);
                Assert.That(run.StartBattle(), Is.False);
                var battle = survival.Battle;
                Assert.That(battle.Manifest, Is.SameAs(manifest));
                Assert.That(battle.Pending, Is.EqualTo(manifest.Count));
                run.Combat.AdvanceStep();
                Assert.That(battle.Approaching, Is.EqualTo(manifest.Count));
                Assert.That(battle.Pending, Is.Zero);
                foreach (var entry in battle.Roster)
                {
                    Assert.That(participants.Add(entry.Ship), Is.True);
                    Assert.That(run.TryGetLiving(entry.Ship, out var enemy), Is.True);
                    var pose = enemy.Motor.Snapshot.Kinematics;
                    Assert.That(Vector3.Angle(pose.Position, manifest.Directions[entry.Direction].Outward), Is.LessThan(15));
                    MoveInside(enemy, entry.Ordinal);
                    Kill(run, entry.Ship);
                    Kill(run, entry.Ship);
                }

                if (number == 1)
                {
                    Kill(run, run.Lead.Id);
                    Kill(run, run.Lead.Id);
                }

                run.Combat.AdvanceStep();
                destroyed += manifest.Count;
                earned += manifest.TotalReward;
                Assert.That(battle.Destroyed, Is.EqualTo(battle.Total));
                Assert.That(survival.EnemiesDestroyed, Is.EqualTo(destroyed));
                Assert.That(survival.Economy.Balance, Is.EqualTo(1000 + earned));
                Assert.That(survival.EarnedScrap, Is.EqualTo(earned));
                Assert.That(survival.LastCompletion.Value.Manifest, Is.SameAs(manifest));
                Assert.That(survival.LastCompletion.Value.KillReward, Is.EqualTo(manifest.KillReward));
                Assert.That(survival.LastCompletion.Value.Bonus, Is.EqualTo(manifest.CompletionReward));
                Assert.That(survival.CompletedWaves, Is.EqualTo(number));
                Assert.That(survival.Battle, Is.Null);
                var next = survival.Wave;
                run.Combat.AdvanceStep();
                Assert.That(survival.Wave, Is.SameAs(next));
                Assert.That(survival.Economy.Balance, Is.EqualTo(1000 + earned));
            }

            Assert.That(survival.Phase, Is.EqualTo(RunPhase.Terminal));
            Assert.That(survival.End, Is.EqualTo(RunEnd.Victory));
            Assert.That(survival.Wave, Is.Null);
            Assert.That(survival.Time.Stopped, Is.True);
            Assert.That(run.StartBattle(), Is.False);
            Assert.That(run.EndRun(), Is.False);
            var result = survival.Summary.Value;
            Assert.That(result.CompletedWaves, Is.EqualTo(20));
            Assert.That(result.EnemiesDestroyed, Is.EqualTo(destroyed));
            Assert.That(result.AlliedLosses, Is.EqualTo(1));
            Assert.That(result.EarnedScrap, Is.EqualTo(earned));
            Assert.That(result.Seconds, Is.EqualTo(59 * MovementSimulation.StepSeconds));
            Assert.That(result.BaseHull, Is.EqualTo(Dreadnought.MaxHull));
            var before = run.Shipyard.Read(Fighter).Progress;
            Assert.That(run.Combat.QueueDiagnosticHit(run.BaseId, 1, 1), Is.False);
            run.Combat.AdvanceFrame(60);
            Assert.That(survival.Seconds, Is.EqualTo(result.Seconds));
            Assert.That(run.Shipyard.Read(Fighter).Progress, Is.EqualTo(before));
            TestContext.WriteLine($"Waves {manifests.Count}, participants {destroyed}, scrap {earned}, game time {result.Seconds:F2}s");
        }

        [Test]
        public void BlockedArrivalRetriesAndEnemiesOutsideRemainInTheRoster()
        {
            using var run = NewRun();
            Assert.That(run.StartBattle(), Is.True);
            var battle = run.Survival.Battle;
            var entry = battle.Roster[0];
            var obstacle = run.Combat.Movement.AddObstacle(entry.Arrival.Position, Vector3.one * 60f);
            run.Combat.AdvanceStep();
            Assert.That(battle.Pending, Is.EqualTo(1));
            Assert.That(battle.Approaching, Is.EqualTo(9));
            Assert.That(entry.Ship.IsValid, Is.False);
            foreach (var other in battle.Roster.Skip(2))
            {
                Assert.That(run.TryGetLiving(other.Ship, out var ship), Is.True);
                MoveInside(ship, other.Ordinal);
                Kill(run, ship.Id);
            }

            var outside = battle.Roster[1];
            Kill(run, outside.Ship);
            run.Combat.AdvanceStep();
            Assert.That(battle.Approaching, Is.EqualTo(1));
            Assert.That(battle.Destroyed, Is.EqualTo(8));
            Assert.That(battle.Remaining, Is.EqualTo(2));
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Active));
            Assert.That(run.StartBattle(), Is.False);

            obstacle.enabled = false;
            Assert.That(run.TryGetLiving(outside.Ship, out var traveller), Is.True);
            MoveInside(traveller, outside.Ordinal);
            run.Combat.AdvanceStep();
            Assert.That(battle.Pending, Is.Zero);
            Assert.That(battle.Approaching, Is.EqualTo(1));
            Assert.That(battle.InArena, Is.EqualTo(1));
            Assert.That(run.TryGetLiving(entry.Ship, out var arrived), Is.True);
            var id = arrived.Id;
            FleetMountTests.Place(traveller, outside.Arrival.Position);
            run.Combat.AdvanceStep();
            Assert.That(entry.Ship, Is.EqualTo(id));
            Assert.That(battle.InArena, Is.Zero);
            Assert.That(battle.Approaching, Is.EqualTo(2));
            Assert.That(battle.Total, Is.EqualTo(battle.Pending + battle.Approaching + battle.InArena + battle.Destroyed));

            MoveInside(traveller, outside.Ordinal);
            MoveInside(arrived, entry.Ordinal);
            Kill(run, traveller.Id);
            Kill(run, arrived.Id);
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Wave.Number, Is.EqualTo(2));
            Assert.That(run.Survival.EarnedScrap, Is.EqualTo(new BigInteger(1200)));
        }

        [Test]
        public void PausedCallLocksRepairsAndRefitImmediately()
        {
            using var run = NewRun();
            var survival = run.Survival;
            Assert.That(run.Combat.QueueDiagnosticHit(run.BaseId, 6e6f, 2e6f), Is.True);
            run.Combat.AdvanceStep();
            var draft = run.Loadouts.BeginDraft(Fighter);
            Assert.That(run.Loadouts.Assign(draft, 0, null), Is.True);
            survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = survival.Time.Paused;
            Assert.That(run.StartBattle(), Is.True);
            Assert.That(survival.Phase, Is.EqualTo(RunPhase.Active));
            Assert.That(run.StartBattle(), Is.False);
            Assert.That(survival.Time.TacticalPause, Is.True);
            Assert.That(survival.Battle.Pending, Is.EqualTo(10));
            Assert.That(run.LiveShips, Is.EqualTo(2));
            double before = survival.Seconds;
            run.Combat.AdvanceFrame(5);
            Assert.That(survival.Seconds, Is.EqualTo(before));
            Assert.That(survival.Battle.Seconds, Is.Zero);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 100_000), Is.False);
            Assert.That(run.Loadouts.Apply(draft), Is.EqualTo(RefitAvailability.ActiveBattle));
            Assert.That(run.Equipment.RequestCraft(Guid.NewGuid(), run.Equipment.StarterWeapon.Definition.Id),
                Is.EqualTo(CraftResult.Crafted));

            survival.Time.TogglePause(true);
            run.Combat.Movement.Paused = survival.Time.Paused;
            run.Combat.AdvanceStep();
            Assert.That(survival.Battle.Approaching, Is.EqualTo(10));
            Assert.That(survival.Battle.Seconds, Is.EqualTo(MovementSimulation.StepSeconds));
        }

        [Test]
        public void BaseDeathWinsTheLastEnemyStepAndKeepsEarnedKills()
        {
            using var run = NewRun();
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            QueueWaveKills(run);
            Kill(run, run.BaseId);
            run.Combat.AdvanceStep();
            var survival = run.Survival;
            Assert.That(survival.End, Is.EqualTo(RunEnd.Defeat));
            Assert.That(survival.Economy.LastCompletionReward, Is.Null);
            Assert.That(survival.Summary.Value.CompletedWaves, Is.Zero);
            Assert.That(survival.Summary.Value.EnemiesDestroyed, Is.EqualTo(10));
            Assert.That(survival.Summary.Value.EarnedScrap, Is.EqualTo(new BigInteger(1000)));
            Assert.That(survival.Summary.Value.BaseHull, Is.Zero);
        }

        [Test]
        public void BaseDestroyedDuringFinalWaveStopsTheRunWithoutCompletionBonus()
        {
            using var run = new MixedRun(MixedLane.Survival, survivalSeed: 41, diagnosticWaveNumber: 20);
            var survival = run.Survival;
            Assert.That(survival.Wave.IsFinal, Is.True);
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            Kill(run, run.BaseId);
            run.Combat.AdvanceStep();

            Assert.That(survival.End, Is.EqualTo(RunEnd.Defeat));
            Assert.That(survival.Battle.Remaining, Is.EqualTo(survival.Battle.Total));
            Assert.That(survival.Economy.CompletionIncome, Is.EqualTo(BigInteger.Zero));
            Assert.That(survival.Economy.KillIncome, Is.EqualTo(BigInteger.Zero));
            int stopped = run.Combat.Movement.StepNumber;
            run.Combat.AdvanceFrame(5);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(stopped));
            Assert.That(run.Allows(RunAction.NewRun), Is.True);
        }

        [Test]
        public void AShotFromTheCompletedWaveCanDestroyTheBaseDuringPreparation()
        {
            using var run = NewRun();
            Assert.That(run.StartBattle(), Is.True);
            run.Combat.AdvanceStep();
            var source = run.Survival.Battle.Roster[0].Ship;
            run.Flights.Spawn(source, ShipSide.Enemy, ShotOrigin.Diagnostic, new double3(0, 0, 1550),
                default, new double3(0, 0, -1000), 1, 1e12f, 1e12f);
            QueueWaveKills(run);
            run.Combat.AdvanceStep();
            Assert.That(run.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(run.Flights.Count, Is.EqualTo(1));
            run.Combat.AdvanceFrame(0.1);
            Assert.That(run.Survival.End, Is.EqualTo(RunEnd.Defeat));
            Assert.That(run.Survival.Summary.Value.CompletedWaves, Is.EqualTo(1));
            Assert.That(run.Survival.Summary.Value.EarnedScrap, Is.EqualTo(new BigInteger(1200)));
        }

        [Test]
        public void VoluntaryEndFreezesPendingArrivalsAndFreshRunResetsState()
        {
            using var run = new MixedRun(MixedLane.Survival);
            Assert.That(run.FleetRights.TrySetDesired(Fighter, 0), Is.True);
            Kill(run, run.Lead.Id);
            run.Combat.AdvanceStep();
            Assert.That(run.AlliedShipCount, Is.Zero);
            Assert.That(run.StartBattle(), Is.True);
            var survival = run.Survival;
            Assert.That(run.EndRun(), Is.True);
            Assert.That(survival.End, Is.EqualTo(RunEnd.VoluntaryEnd));
            Assert.That(survival.Summary.Value.AlliedLosses, Is.EqualTo(1));
            Assert.That(survival.Summary.Value.EarnedScrap, Is.EqualTo(BigInteger.Zero));
            Assert.That(survival.Economy.LastCompletionReward, Is.Null);
            Assert.That(run.FleetRights.TrySetDesired(Fighter, 1), Is.False);
            Assert.That(run.Shipyard.TryUpgrade(Guid.NewGuid()), Is.False);
            Assert.That(run.TryRepairBase(Guid.NewGuid(), 100_000), Is.False);
            var stopped = run.Combat.Movement.StepNumber;
            survival.Time.TogglePause(true);
            survival.Time.ChangeSpeed(1);
            run.Combat.AdvanceFrame(5);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(stopped));
            Assert.That(survival.Battle.Pending, Is.EqualTo(10));
            Assert.That(run.Flights.Created, Is.Zero);

            using var fresh = new MixedRun(MixedLane.Survival);
            Assert.That(fresh.Survival.Seed, Is.Not.EqualTo(survival.Seed));
            Assert.That(fresh.Survival.Phase, Is.EqualTo(RunPhase.Preparation));
            Assert.That(fresh.Survival.Wave.Number, Is.EqualTo(1));
            Assert.That(fresh.Survival.CompletedWaves, Is.Zero);
            Assert.That(fresh.Survival.Seconds, Is.Zero);
            Assert.That(fresh.Survival.Battle, Is.Null);
            Assert.That(fresh.Survival.Summary, Is.Null);
            Assert.That(fresh.Survival.LastCompletion, Is.Null);
            Assert.That(fresh.Survival.AlliedLosses, Is.Zero);
            Assert.That(fresh.Survival.Economy.Balance, Is.EqualTo(new BigInteger(1000)));
            Assert.That(fresh.AlliedShipCount, Is.EqualTo(1));
            Assert.That(fresh.FleetRights.ReadHull(Fighter).DesiredCount, Is.EqualTo(BigInteger.One));
            Assert.That(fresh.Shipyard.Upgraded, Is.False);
            Assert.That(fresh.Equipment.Stock, Is.Empty);
        }

        private static MixedRun NewRun() => new(MixedLane.Survival, survivalSeed: 41);

        private static void QueueWaveKills(MixedRun run)
        {
            foreach (var entry in run.Survival.Battle.Roster)
            {
                Assert.That(run.TryGetLiving(entry.Ship, out var ship), Is.True);
                MoveInside(ship, entry.Ordinal);
                Kill(run, entry.Ship);
            }
        }

        private static void MoveInside(MixedRun.Participant ship, int index) =>
            FleetMountTests.Place(ship, new Vector3((index % 12 - 6) * 1500, (index / 12 - 2) * 1500, 40_000));

        private static void Kill(MixedRun run, InstanceId ship) =>
            Assert.That(run.Combat.QueueDiagnosticHit(ship, 1e12f, 1e12f), Is.True);
    }
}
