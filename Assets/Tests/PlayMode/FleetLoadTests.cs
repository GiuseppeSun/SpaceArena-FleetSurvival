using System.Linq;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class FleetLoadTests
    {
        [TestCase(100, 260)]
        [TestCase(500, 1300)]
        public void NominalLoadHasEqualFleetsWithExactCentresAndExistingMounts(int count, int mounts)
        {
            var profile = new FleetLoadProfile(count);
            Vector3 Centre(ShipSide side) =>
                (Enumerable.Range(0, profile.PerSide.Fighters).Select(i => profile.SpawnPosition(side, true, i))
                  .Concat(Enumerable.Range(0, profile.PerSide.Frigates).Select(i => profile.SpawnPosition(side, false, i)))
                  .Aggregate(Vector3.zero, (sum, p) => sum + p)) / (count / 2);

            Assert.That(profile.PerSide.Fighters, Is.EqualTo(count * 4 / 10));
            Assert.That(profile.PerSide.Frigates, Is.EqualTo(count / 10));
            Assert.That(2 * (profile.PerSide.Fighters * FleetMounts.Light.Length +
                profile.PerSide.Frigates * FleetMounts.Heavy.Length), Is.EqualTo(mounts));
            Assert.That(Centre(ShipSide.Player), Is.EqualTo(Vector3.back * 5000f));
            Assert.That(Centre(ShipSide.Enemy), Is.EqualTo(Vector3.forward * 5000f));
        }

        [Test]
        public void AReplacementUsesAFreeSlotAndTheOriginalOwnersShotStillHits()
        {
            using var run = new MixedRun(MixedLane.Autonomous, new FleetLoadProfile(100, replenish: true));
            var old = run.Lead;
            var spawn = old.Motor.Snapshot.Kinematics.Position;
            var survivor = run.Wing;
            var victim = run.EnemyFighter;
            var victimPosition = victim.Motor.Snapshot.Kinematics.Position;
            FleetMountTests.Place(survivor, spawn);
            FleetMountTests.Place(old, spawn + 85f * Vector3.up);
            var muzzle = (float3)(victimPosition + 20f * Vector3.back);
            run.Flights.Spawn(old.Id, ShipSide.Player, ShotOrigin.Automatic, muzzle, default,
                new double3(0, 0, 550), 0.2, Laser.ShieldDamageMegajoules, Laser.HullDamage);
            CombatDamage? impact = null;
            run.Combat.Damaged += damage =>
            {
                if (damage.Cause == DamageCause.Projectile)
                    impact = damage;
            };

            Assert.That(run.Combat.QueueDiagnosticHit(old.Id, 100000f, 100000f), Is.True);
            run.Combat.AdvanceFrame(MovementSimulation.StepSeconds);
            var replacement = run.Lead;
            Assert.That(replacement.Id.Value, Is.GreaterThan(old.Id.Value));
            Assert.That(replacement.Class, Is.EqualTo(old.Class));
            var fresh = replacement.Motor.Snapshot;
            Assert.That(fresh.Side, Is.EqualTo(ShipSide.Player));
            Assert.That(fresh.Kinematics.Position, Is.Not.EqualTo(spawn));
            Assert.That(Vector3.Distance(fresh.Kinematics.Position, spawn), Is.EqualTo(12f));
            Assert.That(fresh.Resources.Hull, Is.EqualTo(fresh.Stats.MaxHull));
            Assert.That(fresh.Resources.Shield, Is.EqualTo(fresh.Stats.MaxShield));
            Assert.That(fresh.Resources.WeaponEnergyJoules, Is.EqualTo(fresh.Stats.MaxWeaponEnergyJoules));
            Assert.That(run.Piloted, Is.Null);
            Assert.That(run.Wing, Is.SameAs(survivor));
            Assert.That(Vector3.Distance(survivor.Motor.Snapshot.Kinematics.Position, spawn), Is.LessThan(1f));
            Assert.That(run.TryGetLiving(old.Id, out _), Is.False);
            Assert.That(run.Combat.TrackedShipCount, Is.EqualTo(100));
            Assert.That(run.Combat.Movement.ActorCount, Is.EqualTo(100));
            Assert.That(run.Replacements, Is.EqualTo(1));
            Assert.That(impact, Is.Null);

            run.Combat.AdvanceFrame(MovementSimulation.StepSeconds);
            Assert.That(impact?.Source, Is.EqualTo(old.Id));
            Assert.That(impact?.After.Id, Is.EqualTo(victim.Id));
        }

        [Test]
        public void LoadProjectilesUseTheFiftyKilometreBoundaryAndCanGrow()
        {
            var ids = new RunInstanceIds();
            var source = ids.Issue();
            var flights = new ProjectileRun(1, 1, ids, Algorithm.Grid, 128, FleetLoadProfile.ArenaRadius, true);
            for (int i = 0; i < 2; i++)
                flights.Spawn(source, ShipSide.Player, ShotOrigin.Automatic, new double3(49999, i, 0), default,
                    new double3(550, 0, 0), Laser.Lifetime);
            Assert.That(flights.Count, Is.EqualTo(2));

            flights.AdvanceOrdinary(System.Array.Empty<Body>(), 0);
            Assert.That(flights.Count, Is.Zero);
            Assert.That(flights.Finished, Is.EqualTo(2));
            Assert.That(flights.Events.Take(flights.EventCount).All(e => e.Reason == EndReason.Boundary), Is.True);
        }
    }
}
