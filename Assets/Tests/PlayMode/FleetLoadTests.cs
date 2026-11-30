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
        [TestCase(100)]
        [TestCase(200)]
        [TestCase(500)]
        [TestCase(1000)]
        public void AcceptanceLoadUsesTheB04RosterAndSeed(int ships)
        {
            var options = FleetLoadOptions.FromArguments(
                new[] { "-fleet-benchmark", $"Load-{ships}", "-fleet-results", "Benchmark" }, false);
            Assert.That(options.IsAcceptanceLoad && options.Profile.Replenish &&
                options.Profile.RandomSpawn && options.Profile.MixedWeapons, Is.True);
            Assert.That(options.Profile.SpawnSeed, Is.EqualTo(41));
            Assert.That(options.Profile.PerSide.Fighters, Is.EqualTo(ships * 4 / 10));
            Assert.That(options.Profile.PerSide.Frigates, Is.EqualTo(ships / 10));
        }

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
        public void ContinuousB04HasMixedFireAndReplacesItsHeavyLossInTheSameStep()
        {
            var options = FleetLoadOptions.FromArguments(new[] { "-fleet-seed", "4217" }, false, continuousByDefault: true);
            Assert.That(options.IsBenchmark, Is.False);
            Assert.That(options.Profile.Replenish, Is.True);
            Assert.That(options.Profile.SpawnSeed, Is.EqualTo(4217));
            using var run = new MixedRun(MixedLane.Autonomous, options.Profile);
            Assert.That(run.LiveShips, Is.EqualTo(200));
            Assert.That(run.ArenaRadius, Is.EqualTo(50000f));
            Assert.That(run.MountCount, Is.EqualTo(360));
            Assert.That(run.GunCount, Is.EqualTo(480));
            var guns = run.Participants.SelectMany(ship => ship.Battery.Mounts).ToArray();
            Assert.That(guns.Count(gun => gun.Spec.Gun.Style == ProjectileStyle.Laser), Is.EqualTo(200));
            Assert.That(guns.Count(gun => gun.Spec.Gun.Style == ProjectileStyle.Cannon), Is.EqualTo(120));
            Assert.That(guns.Count(gun => gun.Spec.Gun.Style == ProjectileStyle.Autocannon), Is.EqualTo(160));
            foreach (var ship in run.Participants.Where(ship => ship.Class == ShipContactClass.Small))
                Assert.That(ship.Battery.Mounts.Single().Spec.Gun.Style, Is.EqualTo(ProjectileStyle.Autocannon));
            Assert.That(run.Frigate.Ai.MainRange, Is.EqualTo(6376f));
            var blueZone = FleetSpawnZones.Zone(ShipSide.Player);
            var orangeZone = FleetSpawnZones.Zone(ShipSide.Enemy);
            Assert.That(Vector3.Distance(blueZone.center, orangeZone.center), Is.EqualTo(15000f));
            Assert.That(blueZone.Intersects(orangeZone), Is.False);
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            {
                var fleet = run.LiveStrength(side).Composition;
                Assert.That(fleet.Fighters, Is.EqualTo(80));
                Assert.That(fleet.Frigates, Is.EqualTo(20));
            }
            foreach (var ship in run.Participants)
                CheckSpawn(ship, run.Participants.Take(ship.Index));
            using (var sameSeed = new MixedRun(MixedLane.Autonomous, options.Profile))
                Assert.That(sameSeed.Participants.Select(ship => ship.Motor.Snapshot.Kinematics),
                    Is.EqualTo(run.Participants.Select(ship => ship.Motor.Snapshot.Kinematics)));

            var old = run.Frigate;
            var spawn = old.Motor.Snapshot.Kinematics.Position;
            var enemy = run.EnemyFighter;
            FleetMountTests.Place(enemy, spawn + Vector3.forward * 650f, Quaternion.Euler(0f, 180f, 0f));
            var styles = new System.Collections.Generic.HashSet<ProjectileStyle>();
            run.FlightAdvanced += () =>
            {
                foreach (var shot in FleetMountTests.SourceShots(run, old))
                    styles.Add(shot.Style);
            };
            for (int i = 0; i < 100; i++)
                run.Combat.AdvanceFrame(MovementSimulation.StepSeconds);
            Assert.That(styles, Is.EquivalentTo(new[] { ProjectileStyle.Cannon, ProjectileStyle.Laser }));

            var eye = new GameObject("B04 HUD test camera");
            var camera = eye.AddComponent<Camera>();
            camera.enabled = false;
            var bounds = new Bounds(Vector3.zero, new Vector3(16f, 16f, 42f));
            var lastPosition = old.Motor.Snapshot.Kinematics.Position;
            eye.transform.position = lastPosition - Vector3.forward * 150f;
            try
            {
                Assert.That(FleetHud.TryProject(camera, bounds, old.Motor.Snapshot, out _), Is.True);
                CheckReplacement();
            }
            finally
            {
                Object.Destroy(eye);
            }

            void CheckReplacement()
            {
                int replacementsBeforeLoss = run.Replacements;
                Assert.That(run.Combat.QueueDiagnosticHit(old.Id, 100000f, 1000000f), Is.True);
                run.Combat.AdvanceFrame(MovementSimulation.StepSeconds);
                var replacement = run.Frigate;
                Assert.That(replacement.Id, Is.Not.EqualTo(old.Id));
                Assert.That(replacement.Class, Is.EqualTo(old.Class));
                Assert.That(replacement.Ai, Is.Not.Null);
                var fresh = replacement.Motor.Snapshot;
                Assert.That(fresh.Side, Is.EqualTo(ShipSide.Player));
                Assert.That(fresh.Kinematics.Position, Is.Not.EqualTo(spawn));
                CheckSpawn(replacement, run.Participants.Where(ship => ship != replacement));
                Assert.That(fresh.Resources.Hull, Is.EqualTo(fresh.Stats.MaxHull));
                Assert.That(fresh.Resources.Shield, Is.EqualTo(fresh.Stats.MaxShield));
                Assert.That(fresh.Resources.WeaponEnergyJoules, Is.EqualTo(fresh.Stats.MaxWeaponEnergyJoules));
                Assert.That(replacement.Battery.Mounts.Length, Is.EqualTo(8));
                Assert.That(run.Replacements, Is.GreaterThan(replacementsBeforeLoss));
                Assert.That(run.Replacements, Is.EqualTo(run.Destroyed));
                Assert.That(run.LiveShips, Is.EqualTo(200));
                Assert.That(run.LiveMounts, Is.EqualTo(360));
                Assert.That(run.IndexedShips, Is.EqualTo(200));
                Assert.That(run.Combat.Movement.ActorCount, Is.EqualTo(200));
                Assert.That(run.Participants.Select(ship => ship.Id).Distinct().Count(), Is.EqualTo(200));
                Assert.That(run.TryGetLiving(old.Id, out _), Is.False);
                Assert.That(run.PrimaryAttackerCount(old.Id), Is.Zero);
                Assert.That(FleetHud.TryProject(camera, bounds, old.Motor.Snapshot, out _), Is.False);
                eye.transform.position = fresh.Kinematics.Position - Vector3.forward * 150f;
                Assert.That(FleetHud.TryProject(camera, bounds, fresh, out _), Is.True);
                Assert.That(FleetHud.ResourceFractions(fresh), Is.EqualTo(Vector2.one));

                bool replacementHit = false;
                run.Combat.Damaged += damage =>
                    replacementHit |= damage.Cause == DamageCause.Projectile && damage.After.Id == replacement.Id;
                run.Flights.Spawn(enemy.Id, ShipSide.Enemy, ShotOrigin.Automatic,
                    (float3)(fresh.Kinematics.Position + Vector3.forward * 25f), default,
                    new double3(0, 0, -550), 0.2, Laser.ShieldDamageMegajoules, Laser.HullDamage);
                run.Combat.AdvanceFrame(MovementSimulation.StepSeconds);
                Assert.That(run.Combat.Movement.StepNumber, Is.EqualTo(102));
                Assert.That(replacementHit, Is.True);
                Assert.That(replacement.Ai.Target.IsValid, Is.True);
                Assert.That(run.PrimaryAttackerCount(replacement.Ai.Target), Is.Positive);
                Assert.That(FleetHud.ResourceFractions(replacement.Motor.Snapshot).x, Is.LessThan(1f));
            }
        }

        private static void CheckSpawn(MixedRun.Participant ship,
            System.Collections.Generic.IEnumerable<MixedRun.Participant> others)
        {
            var state = ship.Motor.Snapshot;
            var pose = state.Kinematics;
            var hull = state.Stats.Motion;
            var margin = new Vector3(hull.RadiusMetres, hull.RadiusMetres, hull.LengthMetres * 0.5f);
            var zone = FleetSpawnZones.Zone(state.Side);
            Assert.That(zone.Contains(pose.Position - margin) && zone.Contains(pose.Position + margin), Is.True);
            Assert.That(Vector3.Distance(pose.Orientation * Vector3.forward,
                state.Side == ShipSide.Player ? Vector3.forward : Vector3.back), Is.LessThan(1e-5f));
            var collider = ship.Motor.Body.GetComponent<CapsuleCollider>();
            foreach (var other in others)
            {
                var otherPose = other.Motor.Snapshot.Kinematics;
                if ((pose.Position - otherPose.Position).sqrMagnitude > 42f * 42f)
                    continue;
                var otherCollider = other.Motor.Body.GetComponent<CapsuleCollider>();
                Assert.That(Physics.ComputePenetration(collider, pose.Position, pose.Orientation, otherCollider,
                    otherPose.Position, otherPose.Orientation, out _, out _), Is.False);
            }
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
