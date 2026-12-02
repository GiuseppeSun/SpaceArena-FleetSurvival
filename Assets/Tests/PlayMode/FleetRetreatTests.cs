using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class FleetRetreatTests
    {
        private const double Step = MovementSimulation.StepSeconds;
        private static readonly Bounds RemoteObstacle = new(Vector3.up * 5000f, Vector3.one);

        [Test]
        public void RestoresBothResourcesThenResumesTheLatestOrderWhileWeaponsCanFireDuringRetreat()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var ship = run.Lead;
            var start = ship.Motor.Snapshot;
            var position = start.Kinematics.Position;
            var opponentPosition = run.EnemyFighter.Motor.Snapshot.Kinematics.Position;
            FleetMountTests.Place(run.EnemyFighter, position + Vector3.forward * 1000f);
            Assert.That(run.SetControl(ship.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, 60f, 0f), Is.True);
            Assert.That(run.Combat.QueueEnergySpend(ship.Id, 0.85f * start.Stats.MaxWeaponEnergyJoules), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(ship.Motor.Snapshot.Resources.Shield, Is.EqualTo(15f));
            Assert.That(ship.Ai.Maneuver, Is.Not.EqualTo(CombatManeuver.Retreat));

            Assert.That(run.SetMoveOrder(ship.Id, position + Vector3.right * 800f), Is.True);
            run.ReleasePilot();
            run.Combat.AdvanceFrame(Step);
            Assert.That(ship.Ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
            int wait = FleetMountTests.TicksBeforeWeaponUpdate(run, ship);
            run.Combat.AdvanceFrame(wait * Step);
            Assert.That(FleetMountTests.SourceShots(run, ship), Is.Empty);
            run.Combat.AdvanceFrame(Step);
            Assert.That(ship.Ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
            var shots = FleetMountTests.SourceShots(run, ship);
            Assert.That(shots, Has.Exactly(2).Matches<Projectile>(shot => shot.Origin == ShotOrigin.Automatic));

            FleetMountTests.Place(run.EnemyFighter, opponentPosition);
            Assert.That(run.SetMoveOrder(ship.Id, position + Vector3.left * 800f), Is.True);
            run.Combat.AdvanceFrame(4.5d - (wait + 1) * Step);
            Assert.That(ship.Motor.Snapshot.Resources.Shield, Is.LessThan(0.80f * start.Stats.MaxShield));
            Assert.That(ship.Motor.Snapshot.Resources.WeaponEnergyJoules,
                Is.LessThan(0.60f * start.Stats.MaxWeaponEnergyJoules));
            Assert.That(ship.Ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
            Assert.That(ship.Motor.Snapshot.Kinematics.Position.z, Is.LessThan(position.z - 80f));

            run.Combat.AdvanceFrame(18d);
            Assert.That(ship.Motor.Snapshot.Resources.WeaponEnergyJoules,
                Is.GreaterThanOrEqualTo(0.60f * start.Stats.MaxWeaponEnergyJoules));
            Assert.That(ship.Motor.Snapshot.Resources.Shield, Is.LessThan(0.80f * start.Stats.MaxShield));
            Assert.That(ship.Ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
            run.Combat.AdvanceFrame(5d);
            Assert.That(ship.Motor.Snapshot.Resources.Shield, Is.GreaterThanOrEqualTo(0.80f * start.Stats.MaxShield));
            Assert.That(ship.Ai.Maneuver, Is.EqualTo(CombatManeuver.MoveOrder));
            Assert.That(ship.Motor.Command.Translation.z, Is.GreaterThan(0f));
        }

        [Test]
        public void ShieldAndEnergyTriggerAtTheirInclusiveLowerThresholdsAndResumeAtBothUpperThresholds()
        {
            var ship = State(75f, 5600f, ShipSide.Player);
            Assert.That(Update(15.01f, 560.01f, retreating: false), Is.False);
            Assert.That(Update(15f, 5600f, retreating: false), Is.True);
            Assert.That(Update(75f, 560f, retreating: false), Is.True);
            Assert.That(Update(59.99f, 5600f, retreating: true), Is.True);
            Assert.That(Update(75f, 3359.99f, retreating: true), Is.True);
            Assert.That(Update(60f, 3360f, retreating: true), Is.False);
            Assert.That(Update(75f, 5600f, retreating: false, hull: 1f), Is.False);

            bool Update(float shield, float energy, bool retreating, float hull = 12000f)
            {
                ship.SetResources(shield, hull, energy, ShipLifeStatus.Alive);
                return RetreatPolicy.Allied.ShouldRetreat(ship.Read(), retreating);
            }
        }

        [TestCase(0f, 5600f)]
        [TestCase(75f, 0f)]
        [TestCase(0f, 0f)]
        public void MissingResourcesAreExcludedInBothDirections(float shield, float energy)
        {
            var ship = State(shield, energy, ShipSide.Player);
            Assert.That(RetreatPolicy.Allied.ShouldRetreat(ship.Read(), false), Is.False);
            ship.SetResources(0f, 1f, 0f, ShipLifeStatus.Alive);
            Assert.That(RetreatPolicy.Allied.ShouldRetreat(ship.Read(), false), Is.EqualTo(shield > 0 || energy > 0));
            Assert.That(RetreatPolicy.Allied.ShouldRetreat(ship.Read(), true), Is.EqualTo(shield > 0 || energy > 0));
            ship.SetResources(shield, 1f, energy, ShipLifeStatus.Alive);
            Assert.That(RetreatPolicy.Allied.ShouldRetreat(ship.Read(), true), Is.False);
        }

        [Test]
        public void EnemyAndPilotedAllyKeepTheirMovementWhenBothResourcesAreLow()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var player = run.Lead;
            var enemy = run.EnemyFighter;
            Assert.That(run.SetControl(player.Id, ShotOrigin.Manual), Is.True);
            foreach (var ship in new[] { player, enemy })
            {
                Assert.That(run.Combat.QueueDiagnosticHit(ship.Id, 150f, 200f), Is.True);
                Assert.That(run.Combat.QueueEnergySpend(ship.Id, ship.Motor.Snapshot.Stats.MaxWeaponEnergyJoules), Is.True);
            }
            run.SamplePilot(PilotButtons.Right, 0, Vector2.zero, 1000f);
            run.Combat.AdvanceFrame(3 * Step);
            Assert.That(player.Motor.Command.Translation.x, Is.Positive);
            Assert.That(player.Ai.Maneuver, Is.Not.EqualTo(CombatManeuver.Retreat));
            Assert.That(enemy.Ai.Target.IsValid, Is.True);
            Assert.That(enemy.Ai.Maneuver, Is.EqualTo(CombatManeuver.Approach));
            Assert.That(enemy.Motor.Command.Translation.z, Is.Positive);
            Assert.That(RetreatPolicy.Allied.ShouldRetreat(enemy.Motor.Snapshot, false), Is.False);
            run.ReleasePilot();
            run.Combat.AdvanceFrame(Step);
            Assert.That(player.Ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
        }

        [Test]
        public void EnemyContinuesTheAttackAndResumesFireAfterItsReserveRecharges()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var lead = run.Lead;
            var enemy = run.EnemyFighter;
            var position = lead.Motor.Snapshot.Kinematics.Position;
            FleetMountTests.Place(enemy, position + Vector3.forward * 900f, Quaternion.LookRotation(Vector3.back));
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(enemy.Id, 75f, 0f), Is.True);
            Assert.That(run.Combat.QueueEnergySpend(enemy.Id, enemy.Motor.Snapshot.Stats.MaxWeaponEnergyJoules), Is.True);
            run.Combat.AdvanceFrame(10 * Step);
            Assert.That(FleetMountTests.SourceShots(run, enemy), Is.Empty);
            Assert.That(enemy.Ai.Maneuver, Is.EqualTo(CombatManeuver.AttackPass));
            run.Combat.AdvanceFrame(65 * Step);
            Assert.That(enemy.Ai.Maneuver, Is.Not.EqualTo(CombatManeuver.Retreat));
            Assert.That(FleetMountTests.SourceShots(run, enemy).Any(shot => shot.Origin == ShotOrigin.Automatic),
                Is.True);
        }

        [Test]
        public void RetreatDirectionUsesNearestThreatsAndHasADeterministicSymmetricFallback()
        {
            var own = Contact(1, ShipSide.Player, Vector3.zero);
            var left = Contact(2, ShipSide.Enemy, Vector3.left * 500f);
            var right = Contact(3, ShipSide.Enemy, Vector3.right * 500f);
            var forward = Contact(4, ShipSide.Enemy, Vector3.forward * 600f);
            var distant = Contact(5, ShipSide.Enemy, Vector3.back * 3600f);
            Assert.That(Vector3.Dot(RetreatPolicy.Direction(own, new[] { left, right, forward, distant },
                Vector3.up), Vector3.back), Is.GreaterThan(0.99f));
            var symmetric = RetreatPolicy.Direction(own, new[] { right, left }, Vector3.up);
            Assert.That(symmetric, Is.EqualTo(RetreatPolicy.Direction(own, new[] { left, right }, Vector3.up)));
            Assert.That(Vector3.Dot(symmetric, Vector3.right), Is.Zero);
            Assert.That(RetreatPolicy.Direction(own, new[] { distant }, Vector3.up), Is.EqualTo(Vector3.up));
        }

        [Test]
        public void RetreatReturnsInsideTheArenaEvenWhenTheThreatPushesOutward()
        {
            using var movement = new MovementSimulation();
            var position = Vector3.right * ((float)ContinuousContact.Arena + 40f);
            var pose = new ShipKinematics(position, Quaternion.LookRotation(Vector3.left), Vector3.zero, Vector3.zero);
            var ship = movement.AddShip(FleetMountTests.Profile(75f, 5600f), pose);
            ship.State.SetResources(10f, 12000f, 560f, ShipLifeStatus.Alive);
            var ai = new FleetCombatAi(CombatTask.Engage, FleetMounts.Light, RetreatPolicy.Allied);
            var enemy = Contact(2, ShipSide.Enemy, position + Vector3.left * 1500f);
            var contacts = new[] { enemy };
            movement.AdvanceFrame(6d, step =>
            {
                var source = ship.Snapshot;
                ship.Command = ai.Update(step, source, CombatContact.Observe(source, ShipContactClass.Small),
                    contacts, ai.Target == enemy.Id ? enemy : default, RemoteObstacle);
            });
            Assert.That(ai.Maneuver, Is.EqualTo(CombatManeuver.Retreat));
            Assert.That(ai.Target, Is.EqualTo(enemy.Id));
            Assert.That(ship.Snapshot.Kinematics.Position.x, Is.LessThan((float)ContinuousContact.Arena - 100f));
        }

        private static ShipState State(float shield, float energy, ShipSide side) =>
            ShipState.Create(new RunInstanceIds(1), FleetMountTests.Profile(shield, energy), side,
                new ShipKinematics(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero));

        private static CombatContact Contact(long id, ShipSide side, Vector3 position) =>
            new(new InstanceId(id), side, ShipContactClass.Small, position, Vector3.zero, 2.5f, 7.5f, true);
    }
}
