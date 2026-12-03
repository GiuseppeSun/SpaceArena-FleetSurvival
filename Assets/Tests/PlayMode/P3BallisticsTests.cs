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

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3BallisticsTests
    {
        private static readonly InstanceId Source = new(1);
        private static readonly DefinitionId ModelId = new("weapon.b4.test.s");
        private static readonly DefinitionId MountId = new("nose.1");
        private static readonly double3 Forward = new(0, 0, 1);

        private static FleetHull Hull(int index) => SurvivalCatalog.Stock.FleetHulls.Ships[index];
        private static ShipKinematics Pose(Vector3 position, Vector3 velocity = default) =>
            new(position, Quaternion.identity, velocity, Vector3.zero);

        private static ProjectileRun Flights(Algorithm algorithm = Algorithm.Grid, double radius = ContinuousContact.Arena)
        {
            var ids = new RunInstanceIds();
            ids.Register(new InstanceId(100));
            return new ProjectileRun(16, 8, ids, algorithm, 128, radius, elasticCapacity: true);
        }

        private static OrdinaryShot Shot(double3 position, ShotOrigin origin = ShotOrigin.Automatic,
            float speed = 1000, float range = 4000, double3 carrier = default, ShipSide side = ShipSide.Player) =>
            new(Source, side, origin, ModelId, MountId, new InstanceId(20), 0, 0,
                position, Forward, carrier, speed, range, 0, 0, 1000, 600, ProjectileStyle.Laser);

        private static void Launch(ProjectileRun run, params OrdinaryShot[] shots) =>
            Assert.That(run.TryLaunchOrdinaryBatch(shots, new InstanceId[shots.Length], () => true), Is.True);

        private static Body Box(long id, double3 center, double3 half, ShipSide side = ShipSide.Enemy,
            ShipContactClass hullClass = ShipContactClass.Small, bool isBase = false) =>
            Body.OrientedBox(new InstanceId(id), side, center, center, Quaternion.identity, Quaternion.identity,
                half, default, hullClass, isBase);

        private static void Step(CombatRun combat, int steps)
        {
            for (int i = 0; i < steps; i++) combat.AdvanceStep();
        }

        [TestCase("")]
        [TestCase(", \"spreadDegrees\": -0.5")]
        [TestCase(", \"spreadDegrees\": 180.5")]
        [TestCase(", \"spreadDegrees\": \"0\"")]
        [TestCase(", \"spreadDegrees\": 1e100")]
        public void DiagnosticCatalogueRequiresValidSpread(string field)
        {
            const string valid = ", \"spreadDegrees\": 0.0";
            var json = Resources.Load<TextAsset>(P3DiagnosticWeaponCatalog.ResourceName).text;
            Assert.That(SurvivalCatalog.Stock.DiagnosticWeapons.Models.Select(m => m.BaseStats.SpreadDegrees),
                Is.EqualTo(new[] { 0f, 0f, 0f, 0f }));
            var malformed = new CatalogDocument(P3DiagnosticWeaponCatalog.ResourceName, json.Replace(valid, field));
            Assert.That(() => new P3DiagnosticWeaponCatalog(malformed), Throws.InvalidOperationException
                .With.Message.Contains("spreadDegrees"));
        }

        [Test]
        public void T01_T02_ConstantWorldVelocityAndOriginalLaunchSnapshot()
        {
            var run = Flights();
            var start = new double3(10, -5, 0);
            var carrier = new double3(50, -10, -30);
            Launch(run, Shot(start, carrier: carrier));
            for (int i = 1; i <= 30; i++)
            {
                run.AdvanceOrdinary(Array.Empty<Body>(), 0);
                var shot = run.At(0);
                Assert.That(math.distance(shot.Position, start + (carrier + Forward * 1000) * (i * 0.02)), Is.LessThan(1e-8));
                Assert.That(shot.Ordinary.Launch.Position, Is.EqualTo(start));
                Assert.That(shot.Ordinary.Launch.Lifetime, Is.EqualTo(4));
                Assert.That(shot.Ordinary.Id, Is.EqualTo(shot.Id));
            }
        }

        [TestCase(15, 20, 10, EndReason.Hit, 0.010)]
        [TestCase(15, 20, 15, EndReason.Hit, 0.015)]
        [TestCase(15, 20, 16, EndReason.Lifetime, 0.015)]
        [TestCase(20, 15, 15, EndReason.Hit, 0.015)]
        [TestCase(20, 15, 16, EndReason.Boundary, 0.015)]
        [TestCase(15, 15, 16, EndReason.Lifetime, 0.015)]
        public void T05_T07_T38_CompetingTerminationTimes(float range, double arena, double entry,
            EndReason reason, double time)
        {
            var run = Flights(radius: arena);
            Launch(run, Shot(default, range: range));
            run.AdvanceOrdinary(new[] { Box(2, new double3(0, 0, entry + 1), new double3(1)) }, 1);
            Assert.That(run.Count, Is.Zero);
            Assert.That(run.EventCount, Is.EqualTo(1));
            Assert.That(run.Events[0].Reason, Is.EqualTo(reason));
            Assert.That(run.Events[0].Time, Is.EqualTo(time).Within(1e-12));
        }

        [TestCase(0)]
        [TestCase(550)]
        [TestCase(625)]
        public void T08_T09_T50_TranslatedOrientedBoxAgainstAnalyticPlane(double boxSpeed)
        {
            var rotation = Quaternion.Euler(0, 90, 0);
            var run = Flights();
            Launch(run, Shot(default));
            double predictedTime = 8 / (1000 - boxSpeed);
            int hitTick = (int)Math.Ceiling(predictedTime / ContinuousContact.Step);
            for (int tick = 0; tick < hitTick; tick++)
            {
                var start = Forward * (10 + boxSpeed * tick * ContinuousContact.Step);
                var body = Body.OrientedBox(new InstanceId(2), ShipSide.Enemy, start,
                    start + Forward * boxSpeed * ContinuousContact.Step, rotation, rotation,
                    new double3(2, 1, 6), default, ShipContactClass.Small);
                run.AdvanceOrdinary(new[] { body }, 1);
                Assert.That(run.EventCount, Is.EqualTo(tick + 1 == hitTick ? 1 : 0));
            }
            var end = run.Events[0];
            Assert.That(end.Time + (hitTick - 1) * ContinuousContact.Step, Is.EqualTo(predictedTime).Within(1e-11));
            Assert.That(math.distance(end.Normal, -Forward), Is.LessThan(1e-7));
        }

        [TestCase(0)]
        [TestCase(300)]
        public void T10_T11_T50_RotationAgainstIndependentlyDerivedFaceCrossing(double travel)
        {
            var rotation = Quaternion.Euler(0, 90, 0);
            var body = Body.OrientedBox(new InstanceId(2), ShipSide.Enemy, default, Forward * travel * 0.02,
                Quaternion.identity, rotation, new double3(1, 1, 5), default, ShipContactClass.Small);
            var run = Flights();
            Launch(run, Shot(new double3(3, 0, 0), carrier: Forward * (travel - 1000)));
            run.AdvanceOrdinary(new[] { body }, 1);
            Assert.That(run.EventCount, Is.EqualTo(1));
            var end = run.Events[0];
            double angle = Math.Acos(1d / 3);
            double time = 0.02 * angle / (Math.PI / 2);
            Assert.That(end.Time, Is.EqualTo(time).Within(2e-9));
            Assert.That(math.distance(end.Normal, new double3(1d / 3, 0, -Math.Sin(angle))), Is.LessThan(1e-6));
        }

        [TestCase(0)]
        [TestCase(6)]
        public void T12_T13_T20_ActualHullDimensionsAtHighSpeed(int hull)
        {
            var run = Flights();
            var half = (double3)(float3)(Hull(hull).Flight.Size * 0.5f);
            Launch(run, Shot(default, speed: 500000));
            run.AdvanceOrdinary(new[] { Box(2, Forward * 3000, half) }, 1);
            Assert.That(run.EventCount, Is.EqualTo(1));
            var end = run.Events[0];
            Assert.That(end.Shot.Position.z, Is.EqualTo(3000 - half.z).Within(1e-8));
            Assert.That(end.Normal, Is.EqualTo(-Forward));
        }

        [TestCase(1, 0, true)]
        [TestCase(0, 1, true)]
        [TestCase(1, 1, true)]
        [TestCase(1.00001, 1, false)]
        public void T14_T16_T20_ClosedFacesEdgesCornersAndNearMiss(double x, double y, bool hit)
        {
            var run = Flights();
            Launch(run, Shot(new double3(x, y, 0)));
            run.AdvanceOrdinary(new[] { Box(2, Forward * 10, new double3(1)) }, 1);
            Assert.That(run.EventCount, Is.EqualTo(hit ? 1 : 0));
            if (hit)
            {
                var end = run.Events[0];
                Assert.That(end.Shot.Position.z, Is.EqualTo(9).Within(1e-10));
                Assert.That(end.Normal, Is.EqualTo(x == 1 ? new double3(1, 0, 0) : new double3(0, 1, 0)));
            }
        }

        [Test]
        public void T17_T19_T27_T51_FirstContactBlockerPriorityAndStableEvents()
        {
            var run = Flights();
            Launch(run, Shot(default), Shot(default), Shot(default, ShotOrigin.Manual));
            var half = new double3(1);
            var bodies = new[]
            {
                Box(3, Forward * 12, half), Box(6, Forward * 12, half, ShipSide.Player, ShipContactClass.Large),
                Box(4, Forward * 12, half, ShipSide.Player, ShipContactClass.Large),
                Box(5, Forward * 8, half, ShipSide.Player), Box(1, Forward * 4, half, ShipSide.Player)
            };
            run.AdvanceOrdinary(bodies, bodies.Length);
            Assert.That(run.Count, Is.Zero);
            CollectionAssert.AreEqual(new long[] { 5, 4, 4 }, run.Events.Take(run.EventCount).Select(e => e.Target.Value));
            CollectionAssert.AreEqual(new long[] { 103, 101, 102 }, run.Events.Take(run.EventCount).Select(e => e.Shot.Id.Value));
            CollectionAssert.AreEqual(new[] { EndReason.Hit, EndReason.Obstacle, EndReason.Obstacle },
                run.Events.Take(run.EventCount).Select(e => e.Reason));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        public void T21_T26_AllSevenHullClassesAndBothSides(int hull)
        {
            var spec = Hull(hull);
            var half = (double3)(float3)(spec.Flight.Size * 0.5f);
            foreach (var side in new[] { ShipSide.Player, ShipSide.Enemy })
            foreach (var origin in new[] { ShotOrigin.Automatic, ShotOrigin.Manual })
            foreach (bool allied in new[] { false, true })
            {
                var run = Flights();
                var targetSide = allied ? side : side == ShipSide.Player ? ShipSide.Enemy : ShipSide.Player;
                var target = Box(2, Forward * 650, half, targetSide,
                    spec.Class <= FleetHullClass.C ? ShipContactClass.Small : ShipContactClass.Large);
                Launch(run, Shot(default, origin, speed: 100000, side: side));
                run.AdvanceOrdinary(new[] { target }, 1);
                bool autoAlly = origin == ShotOrigin.Automatic && allied;
                if (autoAlly && spec.Class <= FleetHullClass.C)
                    Assert.That(run.Count, Is.EqualTo(1));
                else
                {
                    Assert.That(run.Count, Is.Zero);
                    Assert.That(run.Events[0].Reason, Is.EqualTo(autoAlly ? EndReason.Obstacle : EndReason.Hit));
                }
            }
        }

        [TestCase(ShotOrigin.Automatic, ShipSide.Player, EndReason.Obstacle)]
        [TestCase(ShotOrigin.Manual, ShipSide.Player, EndReason.Obstacle)]
        [TestCase(ShotOrigin.Automatic, ShipSide.Enemy, EndReason.Hit)]
        public void T23_T25_AlliedBaseIsProtected(ShotOrigin origin, ShipSide targetSide, EndReason reason)
        {
            var run = Flights();
            Launch(run, Shot(default, origin));
            run.AdvanceOrdinary(new[] { Box(2, Forward * 10, new double3(1), targetSide, isBase: true) }, 1);
            Assert.That(run.Events[0].Reason, Is.EqualTo(reason));
        }

        [Test]
        public void T03_T04_T28_T31_T32_T36_T37_T56_RefitAndDestroyedShooterDoNotChangeAnInFlightShot()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(0);
            var shooter = hull.Spawn(combat, Pose(Vector3.zero, Vector3.forward * 10));
            var target = hull.Spawn(combat, Pose(Vector3.forward * 320), ShipSide.Player);
            var targetProfile = target.Snapshot.Stats.P3Resources;
            Assert.That(combat.TrySetP3Resources(target.Snapshot.Id, new P3ResourceProfile(targetProfile.MaxHullHP,
                500, 0, targetProfile.ShieldRecoveryDelaySeconds, targetProfile.MaxWeaponEnergyMJ, 0)), Is.True);
            var battery = weapons.Attach(shooter, hull.Class, hull.Installations);
            var mount = battery.Mounts[0];
            mount.Target = Vector3.forward * 320;
            var stats = new P3WeaponStats(300, 60, 4000, 900, 1000, 600);
            Assert.That(weapons.Equip(mount, 0, new P3WeaponModel(ModelId, "Test", InstallationCalibre.S, stats)), Is.True);
            battery.Piloted = true;
            Assert.That(battery.Request(0, ShotOrigin.Manual), Is.True);
            Step(combat, 5);
            Assert.That(weapons.Flights.Count, Is.EqualTo(1));
            var old = weapons.Flights.At(0).Ordinary;
            Assert.That(old.Launch.Velocity.z, Is.EqualTo(900d + shooter.Snapshot.Kinematics.LinearVelocity.z).Within(1e-5));

            battery.Piloted = false;
            Assert.That(weapons.Equip(mount, 0, SurvivalCatalog.Stock.DiagnosticWeapons.Models[0]), Is.True);
            Assert.That(combat.QueueP3DiagnosticHit(shooter.Snapshot.Id, 99999, 99999), Is.True);
            combat.Movement.Paused = true;
            Step(combat, 30);
            Assert.That(weapons.Flights.At(0).Position, Is.EqualTo(old.Launch.Position));
            combat.Movement.Paused = false;
            var outcomes = new List<P3FlightResult>();
            weapons.FlightFinished += outcomes.Add;
            Step(combat, 35);

            Assert.That(shooter.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            var result = outcomes.Single();
            Assert.That(result.Flight.Target, Is.EqualTo(target.Snapshot.Id));
            Assert.That(result.Flight.Shot.Ordinary, Is.SameAs(old));
            Assert.That(old.Launch.Origin, Is.EqualTo(ShotOrigin.Manual));
            Assert.That(old.Launch.Calibre, Is.Zero);
            Assert.That(old.Launch.HullHP, Is.EqualTo(600));
            Assert.That(old.Launch.Speed, Is.EqualTo(900));
            Assert.That(result.ShieldLostF, Is.EqualTo(500));
            Assert.That(result.HullLostHP, Is.EqualTo(300));
        }

        [Test]
        public void T39_T45_T52_UniformSolidAngleAndReproducibleAzimuth()
        {
            var rng = new P3WeaponSpread(41);
            var replay = new P3WeaponSpread(41);
            var axis = math.normalize(new double3(0.7, -0.5, 0.2));
            Assert.That(math.distance(rng.Sample(axis, 0, out float zero), axis), Is.LessThan(1e-12));
            Assert.That(zero, Is.Zero);
            Assert.That(rng.State, Is.EqualTo(41));
            const int sampleCount = 10000;
            const float alpha = 22;
            double angularWidth = 1 - Math.Cos(alpha * Math.PI / 180);
            var bins = new int[10];
            double3 azimuthMean = default;
            for (int i = 0; i < sampleCount; i++)
            {
                var direction = rng.Sample(axis, alpha, out float deviation);
                Assert.That(direction, Is.EqualTo(replay.Sample(axis, alpha, out float repeatedDeviation)));
                Assert.That(deviation, Is.EqualTo(repeatedDeviation).And.InRange(0, alpha));
                Assert.That(math.length(direction), Is.EqualTo(1).Within(1e-12));
                double cosine = math.dot(axis, direction);
                double u = (1 - cosine) / angularWidth;
                Assert.That(u, Is.InRange(-1e-12, 1 + 1e-12));
                bins[Math.Clamp((int)(u * bins.Length), 0, bins.Length - 1)]++;
                azimuthMean += math.normalize(direction - cosine * axis) / sampleCount;
            }
            double chiSquared = bins.Sum(n => (n - 1000d) * (n - 1000d) / 1000d);
            Assert.That(chiSquared, Is.LessThan(27.88));
            Assert.That(math.length(azimuthMean), Is.LessThan(0.03));
            TestContext.WriteLine($"Seed 41, n={sampleCount}, χ²={chiSquared:F3}, |mean azimuth|={math.length(azimuthMean):F4}");
        }

        [Test]
        public void T29_T41_T46_T48_VolleyUsesIndependentSamplesAndCommitsOnlyOnSuccess()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat, seed: 41);
            var spec = Hull(4);
            var motor = spec.Spawn(combat, Pose(Vector3.zero));
            var turret = spec.Installations.Last(mount => mount.Kind == InstallationKind.Turret);
            var battery = weapons.Attach(motor, spec.Class, new[] { turret });
            battery.Piloted = true;
            Assert.That(battery.AllowedOrigin(battery.Mounts[0]), Is.EqualTo(ShotOrigin.Automatic));
            var mount = battery.Mounts[0];
            var nominal = SurvivalCatalog.Stock.DiagnosticWeapons.Models[(int)turret.Calibre];
            var stats = new P3WeaponStats(300, 60, 4000, 900, 1, 1, 180);
            var wide = new P3WeaponModel(nominal.Id, nominal.Name, nominal.Calibre, stats);
            for (int i = 0; i < turret.Barrels; i++) Assert.That(weapons.Equip(mount, i, wide), Is.True);
            mount.Geometry(motor.Snapshot.Kinematics, out var pivot, out var frame);
            mount.Target = pivot + frame * Vector3.forward * 1000;
            double energy = motor.Snapshot.P3WeaponEnergyMJ;
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat, 5);
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.SelfBlocked).Or.EqualTo(P3ShotStatus.OutsideSector));
            Assert.That(weapons.SpreadState, Is.EqualTo(41));
            Assert.That(weapons.Flights.Created, Is.Zero);
            Assert.That(motor.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(energy));

            stats = new P3WeaponStats(300, 60, 4000, 900, 1, 1, 0.1f);
            var narrow = new P3WeaponModel(nominal.Id, nominal.Name, nominal.Calibre, stats);
            var replacement = Enumerable.Range(0, turret.Barrels)
                .Select(i => new P3InstalledWeapon(mount.At(i).Id, narrow, stats)).ToArray();
            Assert.That(mount.TryEquip(replacement), Is.True);
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Step(combat, 5);
            Assert.That(mount.LastAttempt, Is.EqualTo(P3ShotStatus.Fired));
            Assert.That(weapons.Flights.Count, Is.EqualTo(turret.Barrels));
            Assert.That(weapons.Flights.At(0).Ordinary.Launch.Direction,
                Is.Not.EqualTo(weapons.Flights.At(1).Ordinary.Launch.Direction));
            Assert.That(weapons.SpreadState, Is.Not.EqualTo(41));
        }

        [Test]
        public void T30_BlockedShotDoesNotResetShieldRegeneration()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            Hull(0).Spawn(combat, Pose(Vector3.left * 2000));
            var ally = Hull(3).Spawn(combat, Pose(Vector3.forward * 400));
            var id = ally.Snapshot.Id;
            Assert.That(combat.QueueP3DiagnosticHit(id, 500, 0), Is.True);
            Step(combat, 2);
            double delay = combat.ShieldDelayRemaining(id);
            var before = ally.Snapshot.Resources;
            Launch(weapons.Flights, Shot(default, speed: 50000));
            var events = new List<P3FlightResult>();
            weapons.FlightFinished += events.Add;
            Step(combat, 1);
            Assert.That(events.Single().Flight.Reason, Is.EqualTo(EndReason.Obstacle));
            Assert.That(events.Single().ShieldLostF, Is.Zero);
            Assert.That(ally.Snapshot.Resources.Shield, Is.EqualTo(before.Shield));
            Assert.That(ally.Snapshot.Resources.Hull, Is.EqualTo(before.Hull));
            Assert.That(combat.ShieldDelayRemaining(id), Is.EqualTo(delay - ContinuousContact.Step).Within(1e-10));
        }

        [Test]
        public void T33_T35_SequentialHitsUseRemainingResourcesAndDestroyOnce()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            Hull(0).Spawn(combat, Pose(Vector3.left * 2000));
            var enemy = Hull(0).Spawn(combat, Pose(Vector3.forward * 300), ShipSide.Enemy);
            Assert.That(combat.TrySetP3Resources(enemy.Snapshot.Id, new P3ResourceProfile(700, 500, 0, 2, 3000, 0)), Is.True);
            var results = new List<P3FlightResult>();
            var destroyed = new List<CombatDamage>();
            weapons.FlightFinished += results.Add;
            combat.Destroyed += destroyed.Add;
            Launch(weapons.Flights, Shot(default, speed: 30000), Shot(default, speed: 50000),
                Shot(default, speed: 40000));
            Step(combat, 3);

            Assert.That(results.Count, Is.EqualTo(3));
            CollectionAssert.AreEqual(new[] { 500f, 0f, 0f }, results.Select(x => x.ShieldLostF));
            CollectionAssert.AreEqual(new[] { 300f, 400f, 0f }, results.Select(x => x.HullLostHP));
            CollectionAssert.AreEqual(new[] { false, true, false }, results.Select(x => x.Destroyed));
            Assert.That(results.Select(x => x.Flight.Shot.Id).Distinct().Count(), Is.EqualTo(3));
            Assert.That(destroyed.Single().After.Id, Is.EqualTo(enemy.Snapshot.Id));
            Assert.That(weapons.Flights.Count, Is.Zero);
        }

        [Test]
        public void T45_FramePartitionDoesNotChangeTheWeaponSequence()
        {
            static double3[] Fire(int frames, double dt)
            {
                using var combat = new CombatRun();
                using var weapons = new P3WeaponRun(combat, seed: 41);
                var hull = Hull(0);
                var ship = hull.Spawn(combat, Pose(Vector3.zero));
                var battery = weapons.Attach(ship, hull.Class, hull.Installations);
                var mount = battery.Mounts[0];
                var stats = new P3WeaponStats(300, 600, 4000, 900, 1, 1, 12);
                Assert.That(weapons.Equip(mount, 0, new P3WeaponModel(ModelId, "Test", InstallationCalibre.S, stats)), Is.True);
                mount.Target = Vector3.forward * 1000;
                mount.RepeatAutomatic = true;
                for (int frame = 0; frame < frames; frame++) combat.AdvanceFrame(dt);
                return Enumerable.Range(0, weapons.Flights.Count)
                    .Select(i => weapons.Flights.At(i).Ordinary.Launch.Direction).ToArray();
            }

            var slow = Fire(20, 0.05);
            var fast = Fire(120, 1d / 120);
            Assert.That(slow.Length, Is.GreaterThan(2));
            CollectionAssert.AreEqual(slow, fast);
        }

        [Test]
        public void T49_T52_IndexedAndExhaustiveAgreeAcrossAReproducibleShortWorkload()
        {
            var grid = Flights();
            var reference = Flights(Algorithm.Exhaustive);
            var bodies = new Body[7];
            for (int i = 0; i < bodies.Length; i++)
            {
                var position = new double3((i - 3) * 290, 0, 350 + i * 120);
                var half = (double3)(float3)(Hull(i).Flight.Size * 0.5f);
                bodies[i] = Body.OrientedBox(new InstanceId(2 + i), i % 2 == 0 ? ShipSide.Enemy : ShipSide.Player,
                    position, position + new double3(2, 1, -3), Quaternion.Euler(0, i * 18, 0),
                    Quaternion.Euler(0, i * 18 + 1.5f, 0), half, default,
                    i <= 2 ? ShipContactClass.Small : ShipContactClass.Large);
            }

            var rng = new System.Random(41);
            var shots = new OrdinaryShot[600];
            for (int i = 0; i < shots.Length; i++)
                shots[i] = Shot(new double3(rng.Next(-1050, 1050), rng.Next(-65, 65), rng.Next(-128, 128)),
                    speed: rng.Next(850, 2200), range: rng.Next(300, 1800));
            Launch(grid, shots);
            Launch(reference, shots);
            long candidates = 0, checks = 0;
            int hits = 0, blocked = 0;
            double millis = 0;
            for (int step = 0; step < 120 && grid.Count > 0; step++)
            {
                grid.AdvanceOrdinary(bodies, bodies.Length);
                reference.AdvanceOrdinary(bodies, bodies.Length);
                Assert.That(grid.Count, Is.EqualTo(reference.Count));
                Assert.That(grid.EventCount, Is.EqualTo(reference.EventCount));
                for (int i = 0; i < grid.EventCount; i++)
                {
                    var a = grid.Events[i];
                    var b = reference.Events[i];
                    Assert.That((a.Tick, a.Shot.Id, a.Target, a.Reason), Is.EqualTo((b.Tick, b.Shot.Id, b.Target, b.Reason)));
                    Assert.That(a.Time, Is.EqualTo(b.Time));
                    Assert.That(a.Shot.Position, Is.EqualTo(b.Shot.Position));
                    Assert.That(math.all(math.isfinite(a.Shot.Position)), Is.True);
                }
                var metrics = grid.Metrics;
                candidates += metrics.Candidates;
                checks += metrics.Exact;
                millis += metrics.Milliseconds;
                hits += metrics.Hits;
                blocked += metrics.Blocked;
            }
            Assert.That(grid.Finished, Is.EqualTo(shots.Length));
            Assert.That(hits, Is.GreaterThan(0));
            Assert.That(blocked, Is.GreaterThan(0));
            TestContext.WriteLine($"Seed 41, 7 hulls, {shots.Length} peak active, {grid.Tick} ticks, {candidates} candidates, " +
                $"{checks} exact checks, {millis:F3} ms total, {hits} hits, {blocked} blocks, {grid.Finished} finished.");
        }
    }
}
