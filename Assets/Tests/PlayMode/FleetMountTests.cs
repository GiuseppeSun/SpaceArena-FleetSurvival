using System;
using System.Collections.Generic;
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
    public sealed class FleetMountTests
    {
        private const double Step = MovementSimulation.StepSeconds;
        private static readonly Bounds RemoteObstacle = new(Vector3.up * 10000f, Vector3.one);

        [TestCase(false, 12f)]
        [TestCase(true, 6f)]
        public void WeaponTraverseUsesItsRateAcrossTheFiveTickInterval(bool turret, float angle)
        {
            var spec = turret ? FleetMounts.Heavy[0] : FleetMounts.Light[0];
            var mount = new WeaponMount(spec);
            var target = new InstanceId(1);
            var aim = Aim(29f, 0f);
            var interval = WeaponBattery.UpdateTicks * MovementSimulation.FixedStep;
            mount.Track(0, target, aim, true, interval);
            Assert.That(Vector3.Angle(Vector3.forward, mount.LocalDirection), Is.EqualTo(angle).Within(0.01f));
            Assert.That(mount.ReadySince, Is.EqualTo(-1));
        }

        [Test]
        public void B04FighterFiresOnlyInItsScheduledWeaponPhase()
        {
            using var run = new MixedRun(MixedLane.Autonomous, FleetLoadProfile.B04(4217));
            var fighter = run.Lead;
            var target = run.EnemyFighter;
            var position = new Vector3(1200f, 0f, -1200f);
            Place(fighter, position);
            Place(target, position + Vector3.forward * 3500f, Quaternion.Euler(0f, 180f, 0f));
            Assert.That(run.SetControl(fighter.Id, ShotOrigin.Manual), Is.True);
            run.SamplePilot(PilotButtons.Fire, PilotButtons.Fire, Vector2.zero, 1000f);
            var launchSteps = new List<int>();
            for (int step = 0; step < 15; step++)
            {
                run.Combat.AdvanceFrame(Step);
                if (SourceShots(run, fighter).Count() > launchSteps.Count)
                    launchSteps.Add(step);
            }
            int phase = fighter.Index % WeaponBattery.UpdateTicks;
            Assert.That(launchSteps, Is.EqualTo(new[] { phase, phase + 5, phase + 10 }));
        }

        [Test]
        public void B04FighterFiresAutocannonBeyondLaserRangeAtItsOwnCadence()
        {
            using var run = new MixedRun(MixedLane.Autonomous, FleetLoadProfile.B04(4217));
            var fighter = run.Lead;
            var target = run.EnemyFighter;
            var gun = fighter.Battery.Mounts.Single().Spec.Gun;
            Assert.That(gun.Style, Is.EqualTo(ProjectileStyle.Autocannon));
            Assert.That(gun.Range, Is.EqualTo(4000f));
            Assert.That(gun.IntervalMilliseconds, Is.EqualTo(60_000d / 638d));
            Assert.That(gun.CostJoules, Is.EqualTo(138_000_000f));
            var position = new Vector3(1200f, 0f, -1200f);
            FleetMountTests.Place(fighter, position);
            FleetMountTests.Place(target, position + Vector3.forward * 4100f, Quaternion.Euler(0f, 180f, 0f));
            Assert.That(run.SetControl(fighter.Id, ShotOrigin.Manual), Is.True);
            run.SamplePilot(PilotButtons.Fire, PilotButtons.Fire, Vector2.zero, 1000f);
            run.Combat.AdvanceFrame(Step);
            Assert.That(SourceShots(run, fighter), Is.Empty);

            FleetMountTests.Place(target, position + Vector3.forward * 3500f, Quaternion.Euler(0f, 180f, 0f));
            var launchSteps = new List<int>();
            const int observationTicks = 51;
            int first = TicksBeforeWeaponUpdate(run, fighter);
            for (int step = 0; step < observationTicks; step++)
            {
                run.Combat.AdvanceFrame(Step);
                if (SourceShots(run, fighter).Count() > launchSteps.Count)
                    launchSteps.Add(step);
            }
            var expected = Enumerable.Range(first, observationTicks - first)
                .Where(step => (step - first) % WeaponBattery.UpdateTicks == 0).ToArray();
            Assert.That(launchSteps, Is.EqualTo(expected));
            foreach (var shot in SourceShots(run, fighter))
            {
                Assert.That(shot.Style, Is.EqualTo(ProjectileStyle.Autocannon));
                Assert.That(shot.Origin, Is.EqualTo(ShotOrigin.Manual));
                Assert.That(math.length(shot.Velocity), Is.EqualTo(1560d).Within(0.001d));
                Assert.That(shot.Shield, Is.EqualTo(0.68f));
                Assert.That(shot.Hull, Is.EqualTo(72f));
            }
            var snapshot = fighter.Motor.Snapshot;
            Assert.That(snapshot.Resources.WeaponEnergyJoules,
                Is.EqualTo(snapshot.Stats.MaxWeaponEnergyJoules - expected.Length * 138_000_000f +
                    (observationTicks - first) * snapshot.Stats.WeaponEnergyRecoveryPerSecond * (float)Step).Within(4096f));

            CombatDamage? impact = null;
            run.Combat.Damaged += damage =>
            {
                if (damage.Cause == DamageCause.Projectile && damage.Source == fighter.Id && damage.After.Id == target.Id)
                    impact ??= damage;
            };
            run.SamplePilot(0, 0, Vector2.zero, 1000f);
            run.Combat.AdvanceFrame(1.6d);
            Assert.That(impact.HasValue, Is.True);
            Assert.That(impact.Value.ShieldLost, Is.EqualTo(0.68f).Within(1e-5f));

            Assert.That(run.Combat.QueueDiagnosticHit(fighter.Id, 1000f, 20000f), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.Lead.Id, Is.Not.EqualTo(fighter.Id));
            Assert.That(run.Lead.Battery.Mounts.Single().Spec.Gun.Style, Is.EqualTo(ProjectileStyle.Autocannon));
        }

        [Test]
        public void GimbalUsesOneSpatialConeAndSlewsInTheMountFrame()
        {
            var spec = FleetMounts.Light[0];
            var diagonal = Quaternion.Euler(-24f, 24f, 0f) * Vector3.forward;
            Assert.That(spec.Contains(diagonal), Is.False);
            var edge = Quaternion.Euler(0f, 30f, 0f) * Vector3.forward;
            Assert.That(spec.Contains(edge), Is.True);
            Assert.That(spec.Contains(Quaternion.Euler(0f, 30.1f, 0f) * Vector3.forward), Is.False);

            var mount = new WeaponMount(spec);
            mount.Track(0, new InstanceId(1), edge, true);
            Assert.That(Vector3.Angle(Vector3.forward, mount.LocalDirection), Is.EqualTo(2.4f).Within(0.01f));
            Assert.That(mount.ReadySince, Is.EqualTo(-1));
            for (int step = 1; step < 15; step++)
            {
                var previous = mount.LocalDirection;
                mount.Track(step, new InstanceId(1), edge, true);
                Assert.That(Vector3.Angle(previous, mount.LocalDirection), Is.LessThan(2.41f));
                Assert.That(spec.Contains(mount.LocalDirection), Is.True);
            }
            Assert.That(Vector3.Angle(edge, mount.LocalDirection), Is.LessThan(0.02f));
            var pose = new ShipKinematics(new Vector3(12f, -7f, 18f), Quaternion.Euler(30f, 90f, 15f),
                Vector3.zero, Vector3.zero);
            var pivot = pose.Position + pose.Orientation * spec.Pivot;
            Assert.That(Vector3.Distance((mount.Muzzle(pose) - pivot).normalized, pose.Orientation * edge),
                Is.LessThan(1e-5f));
        }

        [Test]
        public void TurretTraversesThroughAFullCircleWithElevationLimitsAndShortestTurns()
        {
            var spec = FleetMounts.Heavy[0];
            Assert.That(spec.Contains(Aim(180f, -20f)), Is.True);
            Assert.That(spec.Contains(Aim(180f, 70f)), Is.True);
            Assert.That(spec.Contains(Aim(180f, -20.1f)), Is.False);
            Assert.That(spec.Contains(Aim(180f, 70.1f)), Is.False);
            var mount = new WeaponMount(spec);
            var target = new InstanceId(1);
            var bearing = Aim(179f, 0f);
            mount.Track(0, target, bearing, true);
            Assert.That(Vector3.Angle(Vector3.forward, mount.LocalDirection), Is.EqualTo(1.2f).Within(0.015f));
            for (int i = 1; i < 160; i++)
                mount.Track(i, target, bearing, true);
            Assert.That(Vector3.Angle(mount.LocalDirection, bearing), Is.LessThan(0.02f));

            var next = Aim(-179f, 0f);
            mount.Track(160, target, next, true);
            Assert.That(Vector3.Angle(next, mount.LocalDirection), Is.EqualTo(0.8f).Within(0.015f));
            mount.Track(161, target, next, true);
            Assert.That(Vector3.Angle(next, mount.LocalDirection), Is.LessThan(0.02f));
            next = Aim(-128f, 70f);
            for (int i = 162; i < 252; i++)
            {
                var previous = mount.LocalDirection;
                mount.Track(i, target, next, true);
                Assert.That(Vector3.Angle(previous, mount.LocalDirection), Is.LessThan(1.22f));
                Assert.That(spec.Contains(mount.LocalDirection), Is.True);
            }
            Assert.That(Vector3.Angle(next, mount.LocalDirection), Is.LessThan(0.03f));
        }

        [Test]
        public void ActualMuzzleAndBarrelDirectionLaunchTheInterceptingProjectile()
        {
            using var combat = new CombatRun();
            var pose = new ShipKinematics(new Vector3(10f, 11f, 12f), Quaternion.Euler(20f, 70f, 40f),
                new Vector3(5f, 8f, 11f), Vector3.zero);
            var source = combat.AddShip(MixedShipProfile.LaserFighter.Configuration, pose, ShipSide.Player).Snapshot;
            var own = CombatContact.Observe(source, ShipContactClass.Small);
            var spec = FleetMounts.Light[0];
            var battery = new WeaponBattery(new[] { spec }, 1);
            var flights = Flights(combat);
            var pivot = pose.Position + pose.Orientation * spec.Pivot;
            var contact = Enemy(100, pivot + pose.Orientation * Aim(20f, 7f) * 600f,
                pose.Orientation * Vector3.right * 35f);
            var contacts = new[] { contact };
            Track(0, pose, own, contact, contacts, battery);
            battery.Resolve(combat, flights, source, ShotOrigin.Automatic, 0);
            Assert.That(flights.Created, Is.Zero);

            for (int step = 1; step <= 20; step++)
                Track(step, pose, own, contact, contacts, battery);
            battery.Resolve(combat, flights, source, ShotOrigin.Automatic, 20);
            Assert.That(flights.Created, Is.EqualTo(1));
            var flight = flights.At(0);
            var direction = pose.Orientation * battery.Mounts[0].HullDirection;
            Assert.That(Vector3.Distance((Vector3)(float3)flight.Position, pivot + direction * spec.BarrelLength),
                Is.LessThan(1e-5f));
            var relativeVelocity = (Vector3)(float3)flight.Velocity - pose.LinearVelocity;
            Assert.That(Vector3.Distance(relativeVelocity, direction * Laser.Speed), Is.LessThan(1e-4f));
            Assert.That(Vector3.Angle(relativeVelocity, contact.Position - (Vector3)(float3)flight.Position),
                Is.GreaterThan(2f));
            var delta = contact.Position - (Vector3)(float3)flight.Position;
            var closing = (Vector3)(float3)flight.Velocity - contact.Velocity;
            float impactTime = Vector3.Dot(delta, closing) / closing.sqrMagnitude;
            Assert.That((delta - closing * impactTime).magnitude, Is.LessThan(0.01f));
        }

        [Test]
        public void MountReacquiresItsPrimaryAndRejectsOutOfRangeOutOfSectorAndUncatchableTargets()
        {
            var pose = Pose(Vector3.zero);
            var own = new CombatContact(new InstanceId(1), ShipSide.Player, ShipContactClass.Small,
                Vector3.zero, Vector3.zero, 2.5f, 7.5f, true);
            var battery = new WeaponBattery(new[] { FleetMounts.Light[0] }, 2);
            var fallback = Enemy(3, Vector3.forward * 600f);
            var contacts = new[] { Enemy(2, Vector3.right * 400f), fallback };
            Track(0, pose, own, contacts[0], contacts, battery);
            Assert.That(battery.Mounts[0].Target, Is.EqualTo(fallback.Id));
            contacts[0] = Enemy(2, Vector3.forward * 900f);
            Track(1, pose, own, contacts[0], contacts, battery);
            Assert.That(battery.Mounts[0].Target, Is.EqualTo(contacts[0].Id));
            contacts[0] = Enemy(2, Vector3.forward * 2304f, Vector3.back * 30f);
            Track(2, pose, own, contacts[0], contacts, battery);
            Assert.That(battery.Mounts[0].Target, Is.EqualTo(fallback.Id));
            contacts[0] = Enemy(2, Vector3.forward * 700f, Vector3.forward * 565f);
            contacts[1] = Enemy(3, fallback.Position, available: false);
            Track(3, pose, own, contacts[0], contacts, battery);
            Assert.That(battery.Mounts[0].Target.IsValid, Is.False);
            Assert.That(battery.Mounts[0].ReadySince, Is.EqualTo(-1));
        }

        [Test]
        public void HeavyShipSimultaneouslyFiresItsTwoSideMountsAtDifferentEnemies()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var ship = run.Frigate;
            var position = ship.Motor.Snapshot.Kinematics.Position;
            Place(run.EnemyFighter, position + Vector3.left * 650f);
            Place(run.EnemyFrigate, position + Vector3.right * 420f);
            Assert.That(run.SetControl(ship.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.RequestShot(ship.Id), Is.False);
            run.Combat.AdvanceFrame(Step);
            var mounts = ship.Battery.Mounts;
            Assert.That(mounts[3].Target, Is.EqualTo(run.EnemyFighter.Id));
            Assert.That(mounts[4].Target, Is.EqualTo(run.EnemyFrigate.Id));
            var shots = SourceShots(run, ship).ToArray();
            Assert.That(shots.Length, Is.EqualTo(2));
            Assert.That(shots.All(shot => shot.Origin == ShotOrigin.Automatic), Is.True);
            Assert.That(shots.Any(shot => shot.Velocity.x < -549f), Is.True);
            Assert.That(shots.Any(shot => shot.Velocity.x > 549f), Is.True);
            Assert.That(run.Combat.QueueDiagnosticHit(run.EnemyFighter.Id, 5000f, 100000f), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(run.EnemyFighter.Alive, Is.False);
            Assert.That(mounts[3].Target.IsValid, Is.False);
            Assert.That(mounts[4].Target, Is.EqualTo(run.EnemyFrigate.Id));
        }

        [Test]
        public void DestroyedTargetClearsOnlyItsMountAndReadinessBetweenWeaponPhases()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var ship = run.Frigate;
            run.Combat.AdvanceFrame(Step);
            Assert.That(TicksBeforeWeaponUpdate(run, ship), Is.Positive);
            int step = run.Combat.Movement.StepNumber;
            var cleared = ship.Battery.Mounts[0];
            var retained = ship.Battery.Mounts[1];
            var killed = run.EnemyFighter;
            var survivor = run.EnemyFrigate;
            cleared.Track(step, killed.Id, Vector3.forward, true);
            retained.Track(step, survivor.Id, Vector3.forward, true);
            Assert.That(cleared.ReadySince, Is.EqualTo(step));
            Assert.That(retained.ReadySince, Is.EqualTo(step));

            Assert.That(run.Combat.QueueDiagnosticHit(killed.Id, 5000f, 100000f), Is.True);
            run.Combat.AdvanceFrame(Step);

            Assert.That(killed.Alive, Is.False);
            Assert.That(cleared.Target.IsValid, Is.False);
            Assert.That(cleared.ReadySince, Is.EqualTo(-1));
            Assert.That(retained.Target, Is.EqualTo(survivor.Id));
            Assert.That(retained.ReadySince, Is.EqualTo(step));
            Assert.That(SourceShots(run, ship), Is.Empty);
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void EnergyPriorityFiresMainPrimaryThenMainAlternativeThenSecondary(int affordable)
        {
            using var combat = new CombatRun();
            var energy = Laser.CostJoules * affordable;
            var ship = combat.AddShip(Profile(0f, energy), Pose(Vector3.zero), ShipSide.Player);
            var source = ship.Snapshot;
            var own = CombatContact.Observe(source, ShipContactClass.Small);
            var primary = Enemy(20, Vector3.forward * 600f);
            var alternative = Enemy(21, Vector3.right * 600f);
            var mounts = new[] { Spec(1), Spec(2, 90f), Spec(2) };
            var battery = new WeaponBattery(mounts, 2);
            var flights = Flights(combat);
            Track(0, source.Kinematics, own, primary, new[] { primary, alternative }, battery);
            battery.Resolve(combat, flights, source, ShotOrigin.Automatic, 0);
            Assert.That(flights.Created, Is.EqualTo(affordable));
            Assert.That(ship.Snapshot.Resources.WeaponEnergyJoules, Is.Zero);
            Assert.That(battery.Mounts[2].NextShotStep, Is.EqualTo(10));
            Assert.That(battery.Mounts[1].NextShotStep, Is.EqualTo(affordable >= 2 ? 10 : 0));
            Assert.That(battery.Mounts[0].NextShotStep, Is.EqualTo(affordable == 3 ? 10 : 0));
            Assert.That(flights.At(0).Velocity.z, Is.GreaterThan(549f));
            if (affordable >= 2)
                Assert.That(flights.At(1).Velocity.x, Is.GreaterThan(549f));
        }

        [Test]
        public void EqualRequestsUseMountOrderThenOldestWaitAndResumeAfterRecharge()
        {
            using var combat = new CombatRun();
            var ship = combat.AddShip(Profile(0f, Laser.CostJoules, Laser.CostJoules / 0.2f),
                Pose(Vector3.zero), ShipSide.Player);
            var source = ship.Snapshot;
            var own = CombatContact.Observe(source, ShipContactClass.Small);
            var target = Enemy(100, Vector3.forward * 600f);
            var contacts = new[] { target };
            var battery = new WeaponBattery(new[] { Spec(1), Spec(1) }, 1);
            var flights = Flights(combat);
            combat.StepStarting += step =>
            {
                Track(step, source.Kinematics, own, target, contacts, battery);
                battery.Resolve(combat, flights, ship.Snapshot, ShotOrigin.Automatic, step);
            };
            combat.AdvanceFrame(Step);
            Assert.That(battery.Mounts[0].NextShotStep, Is.EqualTo(10));
            Assert.That(battery.Mounts[1].ReadySince, Is.Zero);
            combat.AdvanceFrame(9 * Step);
            Assert.That(flights.Created, Is.EqualTo(1));
            Assert.That(battery.Mounts[1].Target, Is.EqualTo(target.Id));
            combat.AdvanceFrame(Step);
            Assert.That(flights.Created, Is.EqualTo(2));
            Assert.That(battery.Mounts[1].NextShotStep, Is.EqualTo(20));
            Assert.That(battery.Mounts[0].ReadySince, Is.EqualTo(10));
            Assert.That(ship.Snapshot.Resources.WeaponEnergyJoules, Is.EqualTo(0.1f * Laser.CostJoules));
        }

        [Test]
        public void LightPilotTracksWithoutFiringAndSwitchesModeWithoutResettingMounts()
        {
            using var run = new MixedRun(MixedLane.Autonomous);
            var lead = run.Lead;
            var start = lead.Motor.Snapshot.Kinematics.Position;
            Assert.That(run.SetControl(lead.Id, ShotOrigin.Manual), Is.True);
            Assert.That(run.RequestShot(lead.Id), Is.True);
            run.Combat.AdvanceFrame(Step);
            Assert.That(SourceShots(run, lead), Is.Empty);
            Place(run.EnemyFighter, start + Aim(15f, 0f) * 650f);
            run.Combat.AdvanceFrame(12 * Step);
            var mount = lead.Battery.Mounts[0];
            Assert.That(mount.Target, Is.EqualTo(run.EnemyFighter.Id));
            Assert.That(Vector3.Angle(mount.LocalDirection, Vector3.forward), Is.GreaterThan(10f));
            Assert.That(SourceShots(run, lead), Is.Empty);
            Assert.That(run.RequestShot(lead.Id), Is.True);
            run.Combat.AdvanceFrame(TicksBeforeWeaponUpdate(run, lead) * Step);
            Assert.That(SourceShots(run, lead), Is.Empty);
            run.Combat.AdvanceFrame(Step);
            Assert.That(SourceShots(run, lead).Count(), Is.EqualTo(2));
            Assert.That(SourceShots(run, lead).All(shot => shot.Origin == ShotOrigin.Manual), Is.True);
            var before = (mount.Target, mount.LocalDirection, mount.NextShotStep, lead.Motor.Snapshot.Resources);
            Assert.That(run.RequestShot(lead.Id), Is.True);
            Assert.That(run.SetControl(run.Frigate.Id, ShotOrigin.Manual), Is.True);
            Assert.That(lead.PendingShot, Is.Null);
            Assert.That((mount.Target, mount.LocalDirection, mount.NextShotStep, lead.Motor.Snapshot.Resources),
                Is.EqualTo(before));
            run.Combat.AdvanceFrame(10 * Step);
            Assert.That(SourceShots(run, lead).Any(shot => shot.Origin == ShotOrigin.Automatic), Is.True);
            Assert.That(SourceShots(run, lead).Any(shot => shot.Origin == ShotOrigin.Manual), Is.True);
        }

        [Test]
        public void AutomaticPermissionPassesLightAlliesAndBlocksHeavyAlliesWhileManualCanHitBoth()
        {
            using var combat = new CombatRun();
            var source = combat.AddShip(Profile(0f, 4f * Laser.CostJoules), Pose(Vector3.zero),
                ShipSide.Player).Snapshot;
            var target = Enemy(100, Vector3.forward * 600f);
            var light = new CombatContact(new InstanceId(2), ShipSide.Player, ShipContactClass.Small,
                Vector3.forward * 200f, Vector3.zero, 2.5f, 7.5f, true);
            var heavy = new CombatContact(light.Id, light.Side, ShipContactClass.Large, light.Position,
                light.Velocity, 8f, 21f, true);
            var own = CombatContact.Observe(source, ShipContactClass.Small);
            var battery = new WeaponBattery(new[] { Spec(1) }, 2);
            Track(0, source.Kinematics, own, target, new[] { target, light }, battery);
            Assert.That(battery.Mounts[0].ReadySince, Is.Zero);
            Track(1, source.Kinematics, own, target, new[] { target, heavy }, battery);
            Assert.That(battery.Mounts[0].Target.IsValid, Is.False);
            foreach (var ally in new[] { light, heavy })
            {
                battery.Track(2, source.Kinematics, own, target, new[] { target, ally }, CombatTask.Engage,
                    RemoteObstacle, ShotOrigin.Manual, true);
                Assert.That(battery.Mounts[0].ReadySince, Is.EqualTo(2));
                var flights = Flights(combat);
                flights.Spawn(source.Id, ShipSide.Player, ShotOrigin.Manual, default, default,
                    new double3(0d, 0d, Laser.Speed), Laser.Lifetime);
                var hullClass = ally.Class;
                var body = new Body[2];
                body[0] = Body.FromSnapshots(source, source, ShipContactClass.Small);
                var stranger = ShipState.Create(combat.Movement.RunIds, Profile(0f, 0f), ShipSide.Player,
                    Pose(ally.Position)).Read();
                body[1] = Body.FromSnapshots(stranger, stranger, hullClass);
                for (int i = 0; i < 50 && flights.Count > 0; i++)
                    flights.AdvanceOrdinary(body, 2);
                Assert.That(flights.EventCount, Is.EqualTo(1));
                Assert.That(flights.Events[0].Target, Is.EqualTo(stranger.Id));
                Assert.That(flights.Events[0].Reason, Is.EqualTo(EndReason.Hit));
            }
        }

        [Test]
        public void CannonTracksAndHitsWithItsOwnBallisticsCadenceAndEnergyCost()
        {
            const float energy = 400_000_000f;
            using var combat = new CombatRun();
            var pose = Pose(Vector3.zero);
            var ship = combat.AddShip(Profile(0f, energy), pose, ShipSide.Player);
            var targetPosition = new Vector3(250f, 7.5f, 900f);
            var targetVelocity = Vector3.right * 110f;
            ShipKinematics TargetPose(float time) =>
                new(targetPosition + targetVelocity * time, Quaternion.identity, targetVelocity, Vector3.zero);
            var enemy = combat.AddShip(MixedShipProfile.LaserFighter.Configuration, TargetPose(0f), ShipSide.Enemy);
            var own = CombatContact.Observe(ship.Snapshot, ShipContactClass.Large);
            var target = CombatContact.Observe(enemy.Snapshot, ShipContactClass.Small);
            var specs = new[] { FleetMounts.MixedHeavy[1], FleetMounts.MixedHeavy[6] };
            var battery = new WeaponBattery(specs, 1);
            var flights = Flights(combat);
            var gun = specs[1].Gun;
            Assert.That(gun.Range, Is.EqualTo(6376f));
            Assert.That(gun.Speed, Is.EqualTo(2561f));
            Assert.That(gun.FlightLifetime, Is.EqualTo(6376.0 / 2561.0).Within(1e-9));
            Assert.That(gun.IntervalMilliseconds, Is.EqualTo(60000.0 / 142.0).Within(1e-9));
            Assert.That(gun.CostJoules, Is.EqualTo(278e6 * 60 / 142).Within(8));
            Assert.That(gun.HullDamage, Is.EqualTo(2970f));
            Assert.That(gun.ShieldDamageMegajoules, Is.EqualTo(3.969f));

            var contacts = new[] { target };
            Track(0, pose, own, target, contacts, battery);
            battery.Resolve(combat, flights, ship.Snapshot, ShotOrigin.Automatic, 0);
            Assert.That(flights.Created, Is.Zero);
            for (int i = 1; i <= 80; i++)
                Track(i, pose, own, target, contacts, battery);
            battery.Resolve(combat, flights, ship.Snapshot, ShotOrigin.Automatic, 80);

            Assert.That(flights.Created, Is.EqualTo(2));
            Assert.That(ship.Snapshot.Resources.WeaponEnergyJoules,
                Is.EqualTo(energy - gun.CostJoules - Laser.CostJoules).Within(32));
            Assert.That(battery.Mounts[0].NextShotStep, Is.EqualTo(90));
            Assert.That(battery.Mounts[1].NextShotStep, Is.EqualTo(102));
            Assert.That(Vector3.Angle(battery.Mounts[0].HullDirection, battery.Mounts[1].HullDirection),
                Is.GreaterThan(5f));
            var cannon = flights.At(0);
            Assert.That(cannon.Style, Is.EqualTo(ProjectileStyle.Cannon));
            Assert.That(cannon.Hull, Is.EqualTo(2970f));
            Assert.That(cannon.Shield, Is.EqualTo(3.969f));
            Assert.That((Vector3)(float3)cannon.Position, Is.EqualTo(battery.Mounts[1].Muzzle(pose)));
            Assert.That(Vector3.Distance((Vector3)(float3)cannon.Velocity, battery.Mounts[1].HullDirection * 2561f),
                Is.LessThan(0.001f));

            var bodies = new Body[1];
            var hits = new List<FlightEnd>();
            for (int i = 1; i <= 100 && flights.Count > 0; i++)
            {
                var before = enemy.Snapshot;
                enemy.State.SetKinematics(TargetPose(i * MovementSimulation.FixedStep));
                bodies[0] = Body.FromSnapshots(before, enemy.Snapshot, ShipContactClass.Small);
                flights.AdvanceOrdinary(bodies, 1);
                hits.AddRange(flights.Events.Take(flights.EventCount));
            }
            Assert.That(hits.Count, Is.EqualTo(2));
            Assert.That(hits.All(hit => hit.Reason == EndReason.Hit && hit.Target == enemy.Snapshot.Id), Is.True);
            Assert.That(hits[0].Shot.Style, Is.EqualTo(ProjectileStyle.Cannon));
            Assert.That(hits[1].Shot.Style, Is.EqualTo(ProjectileStyle.Laser));
        }

        internal static ShipConfiguration Profile(float shield, float energy, float energyRate = 0f)
        {
            var hull = MixedShipProfile.LaserFighter.Configuration.Hull;
            var equipment = new EquipmentDefinition(new DefinitionId("mount.test.resources"), "Test resources",
                shield, energy, 0f, 3f, energyRate);
            var catalog = new DefinitionCatalog();
            catalog.Register(hull);
            catalog.Register(equipment);
            return new ShipConfiguration(catalog, hull.Id, equipment.Id);
        }

        internal static void Place(MixedRun.Participant ship, Vector3 position, Quaternion? orientation = null)
        {
            var pose = new ShipKinematics(position, orientation ?? Quaternion.identity, Vector3.zero, Vector3.zero);
            var motor = ship.Motor;
            motor.Body.position = pose.Position;
            motor.Body.rotation = pose.Orientation;
            motor.Body.linearVelocity = Vector3.zero;
            motor.Body.angularVelocity = Vector3.zero;
            motor.State.SetKinematics(pose);
        }

        internal static int TicksBeforeWeaponUpdate(MixedRun run, MixedRun.Participant ship)
        {
            const int period = WeaponBattery.UpdateTicks;
            int current = run.Combat.Movement.StepNumber % period;
            return (ship.Index % period - current + period) % period;
        }

        internal static IEnumerable<Projectile> SourceShots(MixedRun run, MixedRun.Participant ship) =>
            Enumerable.Range(0, run.Flights.Count).Select(index => run.Flights.At(index))
                .Where(shot => shot.Source == ship.Id);

        private static CombatContact Enemy(long id, Vector3 position, Vector3 velocity = default,
            bool available = true) =>
            new(new InstanceId(id), ShipSide.Enemy, ShipContactClass.Small, position, velocity, 2.5f, 7.5f, available);

        private static void Track(int step, ShipKinematics pose, CombatContact own, CombatContact primary,
            CombatContact[] contacts, WeaponBattery battery) =>
            battery.Track(step, pose, own, primary, contacts, CombatTask.Engage, RemoteObstacle, ShotOrigin.Automatic, true);

        private static ProjectileRun Flights(CombatRun combat) =>
            new(16, 2, combat.Movement.RunIds, Algorithm.Grid, 128);

        private static WeaponMountSpec Spec(int tier, float yaw = 0f) =>
            new(WeaponTraverse.Gimbal, Vector3.zero, yaw, 1f, new FixedGun(tier, Laser.Speed, Laser.Lifetime));

        private static ShipKinematics Pose(Vector3 position) =>
            new(position, Quaternion.identity, Vector3.zero, Vector3.zero);

        private static Vector3 Aim(float yaw, float elevation) =>
            Quaternion.Euler(-elevation, yaw, 0f) * Vector3.forward;
    }
}
