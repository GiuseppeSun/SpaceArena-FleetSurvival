using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;

namespace FleetSurvival.Tests
{
    public sealed class MixedFleetTests
    {
        private const double Step = MovementSimulation.StepSeconds;

        [Test]
        public void MixedBattleSpawnsBothClassesOnBothSidesAndKeepsFiringAfterFirstLoss()
        {
            using var run = new MixedRun(MixedLane.Battle);
            Assert.That(run.Participants.Count, Is.EqualTo(5));
            Assert.That(run.Participants.Select(ship => ship.Id).Append(run.BaseId).Distinct().Count(), Is.EqualTo(6));
            Assert.That(run.LiveStrength(ShipSide.Player).Composition, Is.EqualTo(new FleetComposition(2, 1)));
            Assert.That(run.LiveStrength(ShipSide.Enemy).Composition, Is.EqualTo(new FleetComposition(1, 1)));
            var leadStart = run.Lead.Motor.Snapshot.Kinematics.Position;
            for (int i = 0; i < 125 && run.Destroyed == 0; i++)
                run.Combat.AdvanceFrame(Step);

            Assert.That(run.Destroyed, Is.GreaterThan(0));
            Assert.That(run.Lead.Motor.Snapshot.Kinematics.Position, Is.Not.EqualTo(leadStart));
            Assert.That(run.Participants.Any(ship => ship.Alive && ship.Motor.Snapshot.Side == ShipSide.Player), Is.True);
            Assert.That(run.Participants.Any(ship => ship.Alive && ship.Motor.Snapshot.Side == ShipSide.Enemy), Is.True);
            int step = run.Combat.Movement.StepNumber;
            long shots = run.Flights.Created;
            run.Combat.AdvanceFrame(10 * Step);
            Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(step + 10));
            Assert.That(run.Flights.Created, Is.GreaterThan(shots));
        }

        [TestCase((int)MixedLane.SmallAlly, ShotOrigin.Automatic, EndReason.Hit)]
        [TestCase((int)MixedLane.SmallAlly, ShotOrigin.Manual, EndReason.Hit)]
        [TestCase((int)MixedLane.LargeAlly, ShotOrigin.Automatic, EndReason.Obstacle)]
        [TestCase((int)MixedLane.LargeAlly, ShotOrigin.Manual, EndReason.Hit)]
        [TestCase((int)MixedLane.AlliedBase, ShotOrigin.Automatic, EndReason.Obstacle)]
        [TestCase((int)MixedLane.AlliedBase, ShotOrigin.Manual, EndReason.Obstacle)]
        public void OrdinaryShotsResolveTheApprovedMatrix(int lane, ShotOrigin origin, EndReason reason)
        {
            using var run = new MixedRun((MixedLane)lane);
            Assert.That(run.SetControl(run.Lead.Id, origin), Is.True);
            Assert.That(run.RequestShot(run.Lead.Id), Is.True);
            run.Combat.AdvanceFrame(20 * Step);

            var target = run.Lane switch
            {
                MixedLane.SmallAlly when origin == ShotOrigin.Automatic => run.EnemyFrigate.Id,
                MixedLane.SmallAlly => run.Wing.Id,
                MixedLane.LargeAlly => run.Frigate.Id,
                _ => run.BaseId
            };
            Assert.That(run.Flights.Created, Is.EqualTo(1));
            Assert.That(run.LastContact.HasValue, Is.True);
            Assert.That(run.LastContact.Value.Target, Is.EqualTo(target));
            Assert.That(run.LastContact.Value.Reason, Is.EqualTo(reason));
            Assert.That(run.LastContact.Value.Shot.Origin, Is.EqualTo(origin));
            foreach (var ship in run.Participants)
            {
                var snapshot = ship.Motor.Snapshot;
                float loss = reason == EndReason.Hit && ship.Id == target ? 2.5f : 0;
                Assert.That(snapshot.Resources.Shield, Is.EqualTo(snapshot.Stats.MaxShield - loss));
                Assert.That(snapshot.Resources.Hull, Is.EqualTo(snapshot.Stats.MaxHull));
            }
        }

        [TestCase(ShotOrigin.Automatic, ShotOrigin.Manual)]
        [TestCase(ShotOrigin.Manual, ShotOrigin.Automatic)]
        public void CommandAndInFlightAttributionSurviveControlSwapAndShooterDestruction(ShotOrigin origin,
            ShotOrigin swapped)
        {
            using var run = new MixedRun(MixedLane.SmallAlly);
            CombatDamage? projectileDamage = null;
            run.Combat.Damaged += damage =>
            {
                if (damage.Cause == DamageCause.Projectile)
                    projectileDamage = damage;
            };

            var shooter = run.Lead.Id;
            Assert.That(run.SetControl(shooter, origin), Is.True);
            Assert.That(run.RequestShot(shooter), Is.True);
            Assert.That(run.SetControl(shooter, swapped), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.Flights.Count, Is.EqualTo(1));
            var shot = run.Flights.At(0);
            Assert.That(shot.Origin, Is.EqualTo(origin));
            Assert.That(run.SetControl(shooter, origin), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.SetControl(shooter, swapped), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(shooter, 1000, 1000), Is.True);
            run.Combat.AdvanceFrame(18 * Step);

            Assert.That(run.TryGetLiving(shooter, out _), Is.False);
            Assert.That(projectileDamage.HasValue, Is.True);
            var damage = projectileDamage.Value;
            Assert.That(damage.Source, Is.EqualTo(shooter));
            Assert.That(damage.Projectile, Is.EqualTo(new ProjectileAttribution(shot.Id, ShipSide.Player, origin)));
            Assert.That(damage.After.Id, Is.EqualTo(origin == ShotOrigin.Manual ? run.Wing.Id : run.EnemyFrigate.Id));
            Assert.That(damage.Step, Is.GreaterThan(3));
        }

        [Test]
        public void DestroyedShipIsRemovedFromContactsAndOnlyLiveStrengthChanges()
        {
            using var run = new MixedRun(MixedLane.SmallAlly);
            var id = run.Wing.Id;
            var budget = run.NominalBudget(ShipSide.Player);
            var before = run.LiveStrength(ShipSide.Player);
            var capacity = run.Capacity;
            Assert.That(run.TryGetLiving(id, out var wing), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(id, 1000, 1000), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.TryGetLiving(id, out _), Is.False);
            Assert.That(run.RequestShot(id), Is.False);
            Assert.That(run.SetControl(id, ShotOrigin.Manual), Is.False);
            Assert.That(run.Combat.QueueDiagnosticHit(id, 1000, 1000), Is.False);
            Assert.That(run.Combat.QueueEnergySpend(id, 1), Is.False);
            Assert.That(wing.Motor.Snapshot.Id, Is.EqualTo(id));
            Assert.That(wing.Motor.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            Assert.That(run.NominalBudget(ShipSide.Player), Is.EqualTo(budget));
            Assert.That(run.Capacity, Is.EqualTo(capacity));
            Assert.That(run.LiveStrength(ShipSide.Player), Is.EqualTo(new LiveFleetStrength(
                new FleetComposition(1, 1), before.Shield - 25, before.Hull - 100, before.WeaponEnergyJoules - 50)));

            Assert.That(run.SetControl(run.Lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.RequestShot(run.Lead.Id), Is.True);
            run.Combat.AdvanceFrame(20 * Step);
            Assert.That(run.Destroyed, Is.EqualTo(1));
            Assert.That(run.LastContact.Value.Target, Is.EqualTo(run.EnemyFrigate.Id));
        }

        [Test]
        public void DiagnosticGunAchievesTenfoldCadenceAndOneTenthDamagePerShot()
        {
            using var run = new MixedRun(MixedLane.SmallAlly);
            run.LeadTriggerHeld = true;
            var launchSteps = new System.Collections.Generic.List<int>();
            int peakInFlight = 0;
            for (int step = 0; step <= 25; step++)
            {
                long shots = run.Flights.Created;
                run.Combat.AdvanceFrame(Step);
                if (run.Flights.Created > shots)
                    launchSteps.Add(step);
                peakInFlight = System.Math.Max(peakInFlight, run.Flights.Count);
                if (step == 0)
                {
                    var shot = run.Flights.At(0);
                    Assert.That(shot.Shield * 10, Is.EqualTo(DiagnosticGun.ShieldDamage));
                    Assert.That(shot.Hull * 10, Is.EqualTo(DiagnosticGun.HullDamage));
                    Assert.That(shot.Velocity.z, Is.EqualTo(DiagnosticGun.Speed));
                    Assert.That(shot.Lifetime + Step, Is.EqualTo(DiagnosticGun.Lifetime).Within(1e-10));
                    Assert.That(run.Lead.Motor.Snapshot.Resources.WeaponEnergyJoules,
                        Is.EqualTo(50 - DiagnosticGun.Cost / 10 + 10 * Step).Within(1e-5));
                }
            }

            Assert.That(launchSteps, Is.EqualTo(new[] { 0, 3, 5, 8, 10, 13, 15, 18, 20, 23, 25 }));
            Assert.That(peakInFlight, Is.GreaterThan(2));
        }
    }
}
