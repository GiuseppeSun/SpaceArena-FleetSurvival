using FleetSurvival.Core;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class InterceptSolverTests
    {
        [TestCase(0f, 0f, 1000f, 1d, TestName = "T13_StationaryTarget")]
        [TestCase(0f, -350f, 1000f, 1000d / 1350d, TestName = "T13_HeadOnTarget")]
        [TestCase(350f, 0f, 1000f, 1000d / 1350d, TestName = "T13_InheritedShooterSpeed")]
        [TestCase(0f, -1000f, 1000f, .5d, TestName = "T13_ExactlyLinear")]
        [TestCase(0f, -999.99994f, 1000f, .500000015d, TestName = "T13_NearlyLinear")]
        [TestCase(0f, -1200f, 200f, 200d / 2200d, TestName = "T13_ChoosesEarlierPositiveRoot")]
        [TestCase(0f, 0f, 2000f, 2d, TestName = "T13_IncludesExactLifetime")]
        public void Collinear(float shooterSpeed, float targetSpeed, float distance, double time)
        {
            var muzzle = new Vector3(340f, -20f, 50f);
            var target = muzzle + Vector3.forward * distance;
            Assert.That(InterceptSolver.TrySolve(target - muzzle, Vector3.forward * (targetSpeed - shooterSpeed),
                1000f, 2f, out var solution), Is.True);
            Assert.That(solution.Time, Is.EqualTo(time).Within(1e-7));
            Assert.That(Vector3.Distance(solution.Direction, Vector3.forward), Is.LessThan(1e-6f));
        }

        [Test]
        public void T13_CrossingTargetMeetsTheWorldTrajectoryWithInheritedVelocity()
        {
            var muzzle = new Vector3(10f, 20f, 30f);
            var target = muzzle + Vector3.forward * 900f;
            var shooterVelocity = new Vector3(90f, -50f, 200f);
            var targetVelocity = new Vector3(270f, 70f, -100f);
            Assert.That(InterceptSolver.TrySolve(target - muzzle, targetVelocity - shooterVelocity,
                1000f, 2f, out var solution), Is.True);
            float time = (float)solution.Time;
            Vector3 projectileAtIntercept = muzzle + (shooterVelocity + solution.Direction * 1000f) * time;
            Vector3 targetAtIntercept = target + targetVelocity * time;
            Assert.That(Vector3.Distance(projectileAtIntercept, targetAtIntercept), Is.LessThan(.001f));
            Assert.That(solution.Direction.x, Is.Positive);
            Assert.That(solution.Direction.y, Is.Positive);
            Assert.That(solution.Direction.magnitude, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void T13_AcceptsDoubleRootAtTangency()
        {
            Assert.That(InterceptSolver.TrySolve(new Vector3(800, 600, 0), Vector3.left * 1000f,
                600f, 2f, out var solution), Is.True);
            Assert.That(solution.Time, Is.EqualTo(1.25d));
            Assert.That(Vector3.Distance(solution.Direction, new Vector3(-.6f, .8f, 0f)), Is.LessThan(1e-6f));
        }

        [TestCase(1000f, 1100f, 0f, 1000f, 2f, TestName = "T13_FasterRecedingTarget")]
        [TestCase(1000f, 0f, 1100f, 1000f, 2f, TestName = "T13_FasterCrossingTarget")]
        [TestCase(1000f, 1000f, 0f, 1000f, 2f, TestName = "T13_NonPositiveLinearRoot")]
        [TestCase(1000f, 0f, 1000f, 1000f, 2f, TestName = "T13_DegenerateLinearEquation")]
        [TestCase(1500f, 350f, 0f, 1000f, 2f, TestName = "T13_InterceptExceedsLifetimeInsideNominalRange")]
        [TestCase(2000.001f, 0f, 0f, 1000f, 2f, TestName = "T13_RejectsJustBeyondLifetime")]
        [TestCase(0f, 0f, 0f, 1000f, 2f, TestName = "T13_CoincidentMuzzleAndTarget")]
        [TestCase(float.NaN, 0f, 0f, 1000f, 2f, TestName = "T13_InvalidPosition")]
        [TestCase(1000f, float.PositiveInfinity, 0f, 1000f, 2f, TestName = "T13_InvalidVelocity")]
        [TestCase(1000f, 0f, 0f, 0f, 2f, TestName = "T13_ZeroProjectileSpeed")]
        [TestCase(1000f, 0f, 0f, -1000f, 2f, TestName = "T13_NegativeProjectileSpeed")]
        [TestCase(1000f, 0f, 0f, float.PositiveInfinity, 2f, TestName = "T13_InvalidProjectileSpeed")]
        [TestCase(1000f, 0f, 0f, 1000f, 0f, TestName = "T13_ZeroLifetime")]
        [TestCase(1000f, 0f, 0f, 1000f, float.NaN, TestName = "T13_InvalidLifetime")]
        public void Unavailable(float distance, float radial, float transverse, float speed, float lifetime)
        {
            Assert.That(InterceptSolver.TrySolve(Vector3.forward * distance, new Vector3(transverse, 0f, radial),
                speed, lifetime, out var solution), Is.False);
            Assert.That(solution.Time, Is.Zero);
            Assert.That(solution.Direction, Is.EqualTo(Vector3.zero));
        }
    }
}
