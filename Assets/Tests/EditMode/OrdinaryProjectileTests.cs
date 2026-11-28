using FleetSurvival.Ballistics;
using FleetSurvival.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class OrdinaryProjectileTests
    {
        [TestCase(Algorithm.Grid)]
        [TestCase(Algorithm.Exhaustive)]
        public void EqualContactsUseGeometryThenStableIdRegardlessOfBodyOrder(Algorithm algorithm)
        {
            var ids = new RunInstanceIds();
            var shooter = Capsule(ids.Issue(), ShipSide.Player, 0);
            var earlierId = Capsule(ids.Issue(), ShipSide.Player, 5, ShipContactClass.Large);
            var laterId = Capsule(ids.Issue(), ShipSide.Enemy, 5);
            var diagnosticBase = Body.DiagnosticBase(ids.Issue(), ShipSide.Player,
                new double3(-1, -1, 4), new double3(1, 1, 6));

            Verify(earlierId.Id, EndReason.Obstacle, shooter, earlierId, laterId);
            Verify(earlierId.Id, EndReason.Obstacle, laterId, earlierId, shooter);
            Verify(diagnosticBase.Id, EndReason.Obstacle, shooter, earlierId, laterId, diagnosticBase);
            Verify(diagnosticBase.Id, EndReason.Obstacle, diagnosticBase, laterId, earlierId, shooter);

            void Verify(InstanceId target, EndReason reason, params Body[] bodies)
            {
                var run = new ProjectileRun(1, bodies.Length, ids, algorithm, 128);
                run.Spawn(shooter.Id, shooter.Side, ShotOrigin.Automatic, double3.zero, double3.zero,
                    new double3(0, 0, 500), 0.6);
                run.AdvanceOrdinary(bodies, bodies.Length);
                Assert.That(run.EventCount, Is.EqualTo(1));
                Assert.That(run.Events[0].Target, Is.EqualTo(target));
                Assert.That(run.Events[0].Reason, Is.EqualTo(reason));
                Assert.That(run.Events[0].Time, Is.EqualTo(0.008).Within(1e-10));
            }
        }

        [TestCase(ShotOrigin.Manual)]
        [TestCase(ShotOrigin.Automatic)]
        public void OwnHullIsExcludedEvenWhenFlightStartsInsideIt(ShotOrigin origin)
        {
            var ids = new RunInstanceIds();
            var shooter = Capsule(ids.Issue(), ShipSide.Enemy, 0, ShipContactClass.Large);
            var target = Capsule(ids.Issue(), ShipSide.Player, 5);
            var run = new ProjectileRun(1, 2, ids, Algorithm.Grid, 128);
            run.Spawn(shooter.Id, shooter.Side, origin, double3.zero, double3.zero, new double3(0, 0, 500), 0.6);
            run.AdvanceOrdinary(new[] { shooter, target }, 2);
            Assert.That(run.EventCount, Is.EqualTo(1));
            Assert.That(run.Events[0].Target, Is.EqualTo(target.Id));
            Assert.That(run.Events[0].Reason, Is.EqualTo(EndReason.Hit));
        }

        private static Body Capsule(InstanceId id, ShipSide side, double z,
            ShipContactClass shipClass = ShipContactClass.Small)
        {
            var center = new double3(0, 0, z);
            return Body.Capsule(id, side, center, center, Quaternion.identity, Quaternion.identity, 2, 1, shipClass);
        }
    }
}
