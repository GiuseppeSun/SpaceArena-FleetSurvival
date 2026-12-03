using System;
using System.Collections.Generic;
using System.Globalization;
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
    public sealed class P3GuidedOrdnanceTests
    {
        private static readonly InstanceId Source = new(1), InitialTarget = new(2);
        private static readonly DefinitionId Model = new("weapon.b6.test.missile"), Mount = new("nose.1");
        private static readonly double3 Forward = new(0, 0, 1);
        private static FleetHull Hull(int index) => SurvivalCatalog.Stock.FleetHulls.Ships[index];
        private static P3WeaponModel Missile => SurvivalCatalog.Stock.GuidedWeapons.Models[0];
        private static P3WeaponModel Torpedo => SurvivalCatalog.Stock.GuidedWeapons.Models[1];

        private static ShipKinematics Pose(Vector3 position, Vector3 velocity = default) =>
            new(position, Quaternion.identity, velocity, Vector3.zero);

        private static GuidedParameters Parameters(float speed = 1000, float maxSpeed = 1000, float acceleration = 1,
            float turn = 90, float ttl = 5, float path = 5000, float proximity = 0, float radius = 300,
            GuidedFamily family = GuidedFamily.Missile) => new(family,
                proximity == 0 ? GuidedFuse.Contact : GuidedFuse.Proximity, speed, maxSpeed, acceleration,
                turn, ttl, path, 100, proximity, radius, 45, true);

        private static GuidedLaunch Shot(GuidedParameters parameters, InstanceId target = default, double3 position = default,
            double3 carrier = default, InstanceId source = default, ShotOrigin origin = ShotOrigin.Automatic,
            float shield = 1000, float hull = 600) =>
            new(source.IsValid ? source : Source, ShipSide.Player, origin, Model, Mount, new InstanceId(50), 0, 1,
                target.IsValid ? target : InitialTarget, position, Forward, carrier, 4000, shield, hull, parameters, 300, 60);

        private static ProjectileRun Flights(double arena = ContinuousContact.Arena, Algorithm algorithm = Algorithm.Grid) =>
            new(8, 8, new RunInstanceIds(100), algorithm, 128, arena, elasticCapacity: true);

        private static InstanceId Launch(ProjectileRun run, GuidedLaunch shot)
        {
            var ids = new InstanceId[1];
            Assert.That(run.TryLaunchGuidedBatch(new[] { shot }, ids, () => true), Is.True);
            return ids[0];
        }

        private static GuidedSnapshot Current(ProjectileRun run, InstanceId id)
        {
            Assert.That(run.TryGetGuided(id, out var snapshot), Is.True);
            return snapshot;
        }

        private static Body Box(long id, double3 at, double3 velocity = default, ShipSide side = ShipSide.Enemy,
            bool isBase = false, ShipContactClass hullClass = ShipContactClass.Small) =>
            Body.OrientedBox(new InstanceId(id), side, at, at + velocity * ContinuousContact.Step,
                Quaternion.identity, Quaternion.identity, new double3(1), default, hullClass, isBase);

        private static void Steps(CombatRun combat, int steps = 5)
        {
            for (int i = 0; i < steps; i++)
                combat.AdvanceStep();
        }

        private static void Energy(CombatRun combat, ShipMotor motor, float amount)
        {
            var snapshot = motor.Snapshot;
            var old = snapshot.Stats.P3Resources;
            Assert.That(combat.TrySetP3Resources(snapshot.Id, new P3ResourceProfile(old.MaxHullHP, old.MaxShieldF,
                0, old.ShieldRecoveryDelaySeconds, amount, 0)), Is.True);
        }

        [Test]
        public void T01_T04_FamiliesAndPhysicalCalibres()
        {
            Assert.That(Missile.Id.Value, Is.EqualTo("weapon.b6.test.missile"));
            Assert.That(Torpedo.Id.Value, Is.EqualTo("weapon.b6.test.torpedo"));
            var missile = Missile.BaseStats.Guided.Value;
            var torpedo = Torpedo.BaseStats.Guided.Value;
            Assert.That(missile.Family, Is.EqualTo(GuidedFamily.Missile));
            Assert.That(torpedo.Family, Is.EqualTo(GuidedFamily.Torpedo));
            Assert.That(missile.TurnRate, Is.GreaterThan(torpedo.TurnRate));
            Assert.That(torpedo.MaxHP, Is.GreaterThan(missile.MaxHP));
            Assert.That(P3WeaponModel.Fits(Missile.Calibre, InstallationCalibre.S), Is.False);
            Assert.That(P3WeaponModel.Fits(Missile.Calibre, InstallationCalibre.M), Is.True);
            Assert.That(P3WeaponModel.Fits(Torpedo.Calibre, InstallationCalibre.M), Is.False);
            Assert.That(P3WeaponModel.Fits(Torpedo.Calibre, InstallationCalibre.L), Is.True);
        }

        [TestCase("family", "\"Other\"")]
        [TestCase("calibre", "\"T4\"")]
        [TestCase("fuse", "\"Timer\"")]
        [TestCase("id", "\"weapon.b6.test.missile\"")]
        [TestCase("saveWhenActive", "false")]
        [TestCase("shotCostMJ", "0")]
        [TestCase("shotCostMJ", "1e308")]
        [TestCase("roundsPerMinute", "1e-310")]
        [TestCase("lifetimeSeconds", null)]
        [TestCase("lifetimeSeconds", "0")]
        [TestCase("maxPathMetres", "-1")]
        [TestCase("launchRangeMetres", "\"4000\"")]
        [TestCase("initialSpeedMps", "700")]
        [TestCase("initialSpeedMps", "-1")]
        [TestCase("maxSpeedMps", "1e100")]
        [TestCase("accelerationMps2", "0")]
        [TestCase("turnRateDegreesPerSecond", "-1")]
        [TestCase("maxHP", "0")]
        [TestCase("proximityRadiusMetres", "0")]
        [TestCase("blastRadiusMetres", "0")]
        [TestCase("shieldDamageF", "-1")]
        [TestCase("hullDamageHP", "1e100")]
        [TestCase("reacquireHalfAngleDegrees", "180.001")]
        public void T02_T03_CatalogRejectsMalformedFields(string field, string value)
        {
            string json = Resources.Load<TextAsset>(P3GuidedWeaponCatalog.ResourceName).text;
            var pattern = new System.Text.RegularExpressions.Regex("\"" + field + "\"\\s*:\\s*(\"[^\"]*\"|[^,}\\s]+)\\s*(,?)");
            bool duplicateId = field == "id";
            string broken = duplicateId
                ? json.Replace("\"weapon.b6.test.torpedo\"", value)
                : pattern.Replace(json, match => value == null ? "" : "\"" + field + "\": " + value +
                    match.Groups[2].Value, 1);
            Assert.That(broken, Is.Not.EqualTo(json));
            Assert.That(() => new P3GuidedWeaponCatalog(new CatalogDocument(P3GuidedWeaponCatalog.ResourceName, broken)),
                Throws.InvalidOperationException.With.Message.Contains("weapon.b6.test.missile").And.Message.Contains(field));
        }

        [TestCase("valid")]
        [TestCase("none")]
        [TestCase("destroyed")]
        [TestCase("ally")]
        [TestCase("range")]
        [TestCase("sector")]
        public void T05_To_T12_T14_LockAndAtomicCost(string targetCase)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(1);
            var source = hull.Spawn(combat, Pose(Vector3.zero, new Vector3(3, 0, 2)));
            Energy(combat, source, 650);
            var mountPosition = targetCase switch
            {
                "range" => Vector3.forward * 4200,
                "sector" => Vector3.left * 900,
                _ => new Vector3(-2.75f, 0, 900)
            };
            var target = Hull(0).Spawn(combat, Pose(mountPosition),
                targetCase == "ally" ? ShipSide.Player : ShipSide.Enemy);
            var battery = weapons.Attach(source, hull.Class, hull.Installations);
            var mount = battery.Mounts[0];
            Assert.That(weapons.Equip(mount, 0, Missile), Is.True);
            if (targetCase != "none")
                mount.LockedTarget = target.Snapshot.Id;
            if (targetCase == "destroyed")
                Assert.That(combat.QueueP3DiagnosticHit(target.Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);

            long before = combat.Movement.RunIds.LastReserved;
            ulong spread = weapons.SpreadState;
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Steps(combat);
            bool valid = targetCase == "valid";
            Assert.That(mount.LastAttempt, Is.EqualTo(targetCase == "sector" ? P3ShotStatus.OutsideSector
                : valid ? P3ShotStatus.Fired : P3ShotStatus.InvalidTarget));
            Assert.That(weapons.Flights.Count, Is.EqualTo(valid ? 1 : 0));
            Assert.That(combat.Movement.RunIds.LastReserved, Is.EqualTo(before + (valid ? 1 : 0)));
            Assert.That(source.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(valid ? 350 : 650));
            Assert.That(weapons.SpreadState, Is.EqualTo(spread));
            if (valid)
            {
                var shot = Current(weapons.Flights, mount.LastVolley.Projectiles[0]);
                Assert.That(shot.Target, Is.EqualTo(target.Snapshot.Id));
                var velocity = (double3)(float3)source.Snapshot.Kinematics.LinearVelocity;
                Assert.That(shot.Velocity, Is.EqualTo(velocity + shot.Launch.Direction * shot.Launch.Parameters.InitialSpeed));
            }
        }

        [TestCase(299, false, P3ShotStatus.NoEnergy)]
        [TestCase(599, false, P3ShotStatus.NoEnergy)]
        [TestCase(600, false, P3ShotStatus.Fired)]
        [TestCase(600, true, P3ShotStatus.SelfBlocked)]
        public void T11_T13_T14_T67_WholeVolleyCommitsOrRejects(int energy, bool blocked, object status)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var source = Hull(1).Spawn(combat, Pose(Vector3.zero));
            Energy(combat, source, energy);
            var definition = new HullInstallation(new DefinitionId("edge"), InstallationKind.Turret, InstallationCalibre.L,
                new Vector3(4.7f, 2.5f, 0), Quaternion.identity, 2, 30, 0, 180, -20, 70);
            var battery = weapons.Attach(source, FleetHullClass.D, new[] { definition });
            var mount = battery.Mounts[0];
            mount.Geometry(source.Snapshot.Kinematics, out var pivot, out var frame);
            var target = Hull(0).Spawn(combat, Pose(pivot + frame * P3MountAim.Direction(0, blocked ? -12 : 20) * 950),
                ShipSide.Enemy);
            mount.LockedTarget = target.Snapshot.Id;
            for (int i = 0; i < 2; i++)
                Assert.That(weapons.Equip(mount, i, Missile), Is.True);
            Steps(combat, 50);
            long before = combat.Movement.RunIds.LastReserved;
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Steps(combat);
            int expected = (P3ShotStatus)status == P3ShotStatus.Fired ? 2 : 0;
            Assert.That(mount.LastAttempt, Is.EqualTo(status));
            Assert.That(weapons.Flights.Count, Is.EqualTo(expected));
            Assert.That(combat.Movement.RunIds.LastReserved, Is.EqualTo(before + expected));
            Assert.That(source.Snapshot.P3WeaponEnergyMJ, Is.EqualTo(energy - expected * 300));
            Assert.That(mount.Ready(combat.Movement.StepNumber), Is.EqualTo(expected == 0));
        }

        [Test]
        public void T15_T24_T72_RefitAndCarrierDestructionPreserveLaunch()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(1);
            var source = hull.Spawn(combat, Pose(Vector3.zero));
            var target = Hull(0).Spawn(combat, Pose(new Vector3(-2.75f, 0, 1200)), ShipSide.Enemy);
            var battery = weapons.Attach(source, hull.Class, hull.Installations);
            var mount = battery.Mounts[0];
            mount.LockedTarget = target.Snapshot.Id;
            Assert.That(weapons.Equip(mount, 0, Missile), Is.True);
            Assert.That(battery.Request(0, ShotOrigin.Automatic), Is.True);
            Steps(combat);
            var id = mount.LastVolley.Projectiles[0];
            var before = Current(weapons.Flights, id);
            Assert.That(weapons.Equip(mount, 0, SurvivalCatalog.Stock.DiagnosticWeapons.Models[0]), Is.True);
            Assert.That(combat.QueueP3DiagnosticHit(source.Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);
            Steps(combat);
            var after = Current(weapons.Flights, id);
            Assert.That(after.Launch.Model, Is.EqualTo(before.Launch.Model));
            Assert.That(after.Launch.WeaponInstance, Is.EqualTo(before.Launch.WeaponInstance));
            Assert.That(after.Launch.Parameters, Is.EqualTo(before.Launch.Parameters));
            Assert.That(after.Launch.Parameters.SaveWhenActive, Is.True);
            Assert.That(after.Launch.ShotCostMJ, Is.EqualTo(300));
            Assert.That(after.Target, Is.EqualTo(target.Snapshot.Id));
            Assert.That(after.HP, Is.EqualTo(before.HP));
            Assert.That(after.Path, Is.GreaterThan(0));
            Assert.That(after.Lifetime, Is.LessThan(before.Lifetime));
            Assert.That(after.Active, Is.True);
        }

        [Test]
        public void T16_To_T20_LimitedAccelerationRotationAndInheritedOverspeed()
        {
            var run = Flights();
            var id = Launch(run, Shot(Parameters(speed: 90, maxSpeed: 100, acceleration: 25, turn: 20),
                carrier: new double3(30, 0, 20)));
            var first = Current(run, id);
            Assert.That(first.Velocity, Is.EqualTo(new double3(30, 0, 110)));
            Assert.That(first.Direction, Is.EqualTo(first.Launch.InitialDirection));
            var target = Box(2, new double3(-100, 0, 800));
            var bodies = new[] { target };

            for (int i = 0; i < 40; i++)
            {
                run.AdvanceOrdinary(bodies, bodies.Length);
                var next = Current(run, id);
                double speed = math.length(first.Velocity);
                Assert.That(math.length(next.Velocity), Is.EqualTo(Math.Max(100, speed - 0.5)).Within(1e-10));
                double angle = Math.Atan2(math.length(math.cross(first.Direction, next.Direction)),
                    math.dot(first.Direction, next.Direction));
                Assert.That(math.degrees(angle), Is.LessThanOrEqualTo(0.40000001));
                Assert.That(next.Path - first.Path, Is.EqualTo(math.distance(first.Position, next.Position)).Within(1e-10));
                first = next;
            }

            var under = Flights();
            var another = Launch(under, Shot(Parameters(speed: 99, maxSpeed: 100, acceleration: 25)));
            for (int i = 1; i <= 3; i++)
            {
                under.AdvanceOrdinary(bodies, 1);
                Assert.That(math.length(Current(under, another).Velocity), Is.EqualTo(Math.Min(100, 99 + i * 0.5)).Within(1e-10));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void T21_T22_T25_LeadAndUnreachableTargetFallback(bool reachable)
        {
            var run = Flights();
            var id = Launch(run, Shot(Parameters(speed: 500, maxSpeed: 500, turn: 5000)));
            var speed = reachable ? 200 : 550;
            run.AdvanceOrdinary(new[] { Box(2, new double3(0, 0, 500), new double3(speed, 0, 0)) }, 1);
            var state = Current(run, id);
            Assert.That(math.all(math.isfinite(state.Velocity)), Is.True);
            Assert.That(state.Direction.x, Is.EqualTo(reachable ? 0.4 : 0).Within(1e-12));
        }

        [Test]
        public void T26_To_T33_OneReacquireWithStableTiesAndInertia()
        {
            var run = Flights();
            var id = Launch(run, Shot(Parameters(speed: 100, maxSpeed: 200, acceleration: 10)));
            var initial = Box(2, new double3(0, 0, 250));
            run.AdvanceOrdinary(new[] { initial }, 1);
            var best = Box(4, new double3(9, 0, 90));
            var tied = Box(5, new double3(-9, 0, 90));
            var ally = Box(6, new double3(0, 0, 40), side: ShipSide.Player);
            var behind = Box(7, new double3(0, 0, -20));
            var far = Box(8, new double3(0, 0, 340));
            run.AdvanceOrdinary(new[] { tied, ally, behind, far, best }, 5);
            var reacquired = Current(run, id);
            Assert.That(reacquired.Target, Is.EqualTo(best.Id));
            Assert.That(reacquired.ReacquireUsed, Is.True);
            Assert.That(run.Metrics.ReacquireQueries, Is.EqualTo(1));
            run.AdvanceOrdinary(new[] { tied, ally, behind, far }, 4);
            var inertial = Current(run, id);
            Assert.That(inertial.IsGuided, Is.False);
            Assert.That(inertial.Velocity, Is.EqualTo(reacquired.Velocity));
            Assert.That(run.Metrics.ReacquireQueries, Is.Zero);

            var missed = Flights();
            var other = Launch(missed, Shot(Parameters()));
            missed.AdvanceOrdinary(new[] { ally, behind }, 2);
            var lost = Current(missed, other);
            Assert.That(lost.ReacquireUsed && !lost.IsGuided, Is.True);
            missed.AdvanceOrdinary(new[] { far }, 1);
            Assert.That(Current(missed, other).IsGuided, Is.False);
            Assert.That(Current(missed, other).Velocity, Is.EqualTo(lost.Velocity));
            Assert.That(missed.Metrics.ReacquireQueries, Is.Zero);
        }

        [TestCase(0, 0, 0, EndReason.Hit, 0.011)]
        [TestCase(5, 0, 0, EndReason.Proximity, 0.006)]
        [TestCase(5, 0, 100, EndReason.Proximity, 0.006666666666666667)]
        [TestCase(5, 4, 0, EndReason.Proximity, 0.007)]
        [TestCase(5, 6, 0, EndReason.Proximity, 0.011)]
        public void T34_T35_T37_T38_T40_ContinuousSweepAgainstRoundedMovingBox(float proximity,
            double lateral, double targetSpeed, object kind, double time)
        {
            var run = Flights();
            // The original target is absent. A zero-angle lateral steering adjustment is avoided by using
            // an inertial flight with the one attempt already spent before placing the hull in this segment.
            var id = Launch(run, Shot(Parameters(proximity: proximity), position: -20 * Forward));
            run.AdvanceOrdinary(Array.Empty<Body>(), 0);
            var box = Box(3, new double3(lateral, 0, 12), Forward * targetSpeed);
            run.AdvanceOrdinary(new[] { box }, 1);
            Assert.That(run.EventCount, Is.EqualTo(1));
            var end = run.Events[0];
            Assert.That(end.Shot.Id, Is.EqualTo(id));
            Assert.That(end.Reason, Is.EqualTo(kind));
            Assert.That(end.Time, Is.EqualTo(time).Within(1e-12));
            Assert.That(end.Guided.Value.Active, Is.False);
        }

        [Test]
        public void T35_T37_RoundedCornersAndRotatingQueries()
        {
            var run = Flights();
            Launch(run, Shot(Parameters(proximity: 5), position: -20 * Forward));
            run.AdvanceOrdinary(Array.Empty<Body>(), 0);
            var cornerOutside = Box(3, new double3(5, 5, 10));
            run.AdvanceOrdinary(new[] { cornerOutside }, 1);
            Assert.That(run.EventCount, Is.Zero, "A padded box would accept this corner.");

            var spinning = Body.OrientedBox(new InstanceId(4), ShipSide.Enemy, new double3(8, 0, 34),
                new double3(8, 0, 34), Quaternion.identity, Quaternion.Euler(0, 90, 0), new double3(1, 1, 6),
                default, ShipContactClass.Small);
            run.AdvanceOrdinary(new[] { spinning }, 1);
            Assert.That(run.EventCount, Is.EqualTo(1));
            var detonation = run.Events[0];
            double d = math.distance(detonation.Shot.Position,
                OrientedBoxContact.ClosestPoint(detonation.Shot.Position, spinning, detonation.Time));
            Assert.That(d, Is.EqualTo(5).Within(1e-6));
        }

        [TestCase(ShotOrigin.Automatic, ShipContactClass.Small, false, false)]
        [TestCase(ShotOrigin.Automatic, ShipContactClass.Large, false, true)]
        [TestCase(ShotOrigin.Automatic, ShipContactClass.Small, true, true)]
        [TestCase(ShotOrigin.Manual, ShipContactClass.Small, false, true)]
        public void T36_T66_ProximityIgnoresAlliesAndContactRetainsB5Matrix(object origin, object size, bool isBase, bool contact)
        {
            var run = Flights();
            Launch(run, Shot(Parameters(proximity: 5), origin: (ShotOrigin)origin));
            run.AdvanceOrdinary(new[] { Box(1, Forward, side: ShipSide.Player, hullClass: ShipContactClass.Large),
                Box(3, Forward * 10, side: ShipSide.Player, isBase: isBase, hullClass: (ShipContactClass)size) }, 2);
            Assert.That(run.EventCount, Is.EqualTo(contact ? 1 : 0));
            if (contact)
            {
                Assert.That(run.Events[0].Target.Value, Is.EqualTo(3));
                Assert.That(run.Events[0].Time, Is.EqualTo(0.009).Within(1e-12));
                Assert.That(run.Events[0].Normal, Is.EqualTo(-Forward));
            }
        }

        [TestCase(0.015625f, 100, 100, 10, EndReason.Hit)]
        [TestCase(0.015625f, 100, 100, 17, EndReason.Lifetime)]
        [TestCase(5f, 10, 100, 10, EndReason.Hit)]
        [TestCase(5f, 10, 100, 11, EndReason.MaxPath)]
        [TestCase(5f, 100, 10, 10, EndReason.Hit)]
        [TestCase(5f, 100, 10, 11, EndReason.Boundary)]
        public void T39_T40_T41_T42_T43_ClosedContactAndFlightLimits(float ttl, float path, double arena, int contact,
            object reason)
        {
            var run = Flights(arena);
            Launch(run, Shot(Parameters(ttl: ttl, path: path)));
            run.AdvanceOrdinary(new[] { Box(2, Forward * (contact + 1)) }, 1);
            Assert.That(run.EventCount, Is.EqualTo(1));
            Assert.That(run.Events[0].Reason, Is.EqualTo(reason));
        }

        [Test]
        public void T39_ContactAtAnExactlyRepresentableTtlWins()
        {
            var run = Flights();
            Launch(run, Shot(Parameters(speed: 1024, maxSpeed: 1024, ttl: 0.015625f)));
            run.AdvanceOrdinary(new[] { Box(2, Forward * 17) }, 1);
            Assert.That(run.Events[0].Time, Is.EqualTo(0.015625));
            Assert.That(run.Events[0].Reason, Is.EqualTo(EndReason.Hit));
        }

        [TestCase(EndReason.Lifetime)]
        [TestCase(EndReason.MaxPath)]
        [TestCase(EndReason.Boundary)]
        public void T41_T42_T43_ExpiryNeverDetonates(EndReason reason)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            double3 start = reason == EndReason.Boundary ? Forward * (ContinuousContact.Arena - 5) : default;
            var parameters = Parameters(ttl: reason == EndReason.Lifetime ? 0.01f : 5,
                path: reason == EndReason.MaxPath ? 5 : 5000, proximity: 5);
            var results = new List<FlightEnd>();
            weapons.GuidedFinished += results.Add;
            weapons.Explosion += _ => Assert.Fail("Safe expiry triggered a blast.");
            weapons.ExplosionImpact += _ => Assert.Fail("Safe expiry damaged a ship.");
            Launch(weapons.Flights, Shot(parameters, position: start));
            Steps(combat, 1);
            Assert.That(results.Single().Reason, Is.EqualTo(reason));
            Assert.That(weapons.Flights.GuidedCount, Is.Zero);
        }

        [Test]
        public void T60_To_T65_PartialDamageInterceptionAndSpatialState()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var flights = weapons.Flights;
            var id = Launch(flights, Shot(Parameters()));
            var states = new List<GuidedSnapshot>();
            flights.CollectGuidedInSphere(default, 1, states);
            Assert.That(states.Single().Id, Is.EqualTo(id));
            Assert.That(states.Single().HP, Is.EqualTo(states[0].MaxHP));
            Assert.That(states.Single().Launch.Side, Is.EqualTo(ShipSide.Player));
            Assert.That(weapons.DamageGuided(id, float.NaN), Is.False);
            Assert.That(weapons.DamageGuided(id, 0), Is.False);

            var deaths = new List<FlightEnd>();
            weapons.GuidedFinished += deaths.Add;
            weapons.Explosion += _ => Assert.Fail("Interception must not trigger a blast.");
            Assert.That(weapons.DamageGuided(id, 30), Is.True);
            Assert.That(Current(flights, id).HP, Is.EqualTo(70));
            Steps(combat, 1);
            Assert.That(Current(flights, id).Path, Is.Positive);
            Assert.That(weapons.DamageGuided(id, 71), Is.True);
            Assert.That(deaths.Single().Reason, Is.EqualTo(EndReason.Intercepted));
            Assert.That(deaths.Single().Guided.Value.HP, Is.Zero);
            Assert.That(flights.Count, Is.Zero);
            Assert.That(weapons.DamageGuided(id, 1), Is.False);
            Steps(combat, 1);
            Assert.That(deaths.Count, Is.EqualTo(1));
        }

        [TestCase(ShotOrigin.Automatic)]
        [TestCase(ShotOrigin.Manual)]
        public void T44_To_T47_T50_To_T56_T58_T68_LinearDamageThroughB3(object launchOrigin)
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(0);
            var enemy = hull.Spawn(combat, Pose(Vector3.zero), ShipSide.Enemy);
            var carrier = hull.Spawn(combat, Pose(Vector3.left * 10));
            var ally = hull.Spawn(combat, Pose(Vector3.right * 24));
            var alliedBase = combat.AddShip(hull.Configuration, Pose(Vector3.left * 110),
                ShipSide.Player, new Vector3(6, 3, 10));
            var quarter = hull.Spawn(combat, Pose(Vector3.right * 78), ShipSide.Enemy);
            var half = hull.Spawn(combat, Pose(Vector3.left * 153), ShipSide.Enemy);
            var edge = hull.Spawn(combat, Pose(Vector3.right * 303), ShipSide.Enemy);
            var outside = hull.Spawn(combat, Pose(Vector3.left * 353), ShipSide.Enemy);
            combat.QueueP3DiagnosticHit(enemy.Snapshot.Id, 2500, 0);
            combat.QueueP3DiagnosticHit(ally.Snapshot.Id, 2875, 0);
            Steps(combat, 1);

            var blasts = new List<GuidedExplosion>();
            var impacts = new List<GuidedImpact>();
            weapons.Explosion += blasts.Add;
            weapons.ExplosionImpact += impacts.Add;
            var id = Launch(weapons.Flights, Shot(Parameters(), enemy.Snapshot.Id, source: carrier.Snapshot.Id,
                origin: (ShotOrigin)launchOrigin));
            Steps(combat, 1);
            Assert.That(blasts.Single().Ordnance.Id, Is.EqualTo(id));
            Assert.That(blasts[0].Position, Is.EqualTo(new double3()));
            Assert.That(blasts[0].Radius, Is.EqualTo(300));
            var byTarget = impacts.ToDictionary(impact => impact.Target);
            GuidedImpact For(ShipMotor motor) => byTarget[motor.Snapshot.Id];

            Assert.That(For(enemy).Factor, Is.EqualTo(1));
            Assert.That(For(enemy).ShieldLostF, Is.EqualTo(500));
            Assert.That(For(enemy).HullLostHP, Is.EqualTo(300));
            Assert.That(For(quarter).Distance, Is.EqualTo(75).Within(1e-8));
            Assert.That(For(quarter).ShieldLostF, Is.EqualTo(750));
            Assert.That(For(half).Distance, Is.EqualTo(150).Within(1e-8));
            Assert.That(For(half).ShieldLostF, Is.EqualTo(500));
            Assert.That(byTarget.ContainsKey(edge.Snapshot.Id), Is.False);
            Assert.That(byTarget.ContainsKey(outside.Snapshot.Id), Is.False);
            Assert.That(For(ally).ShieldLostF, Is.EqualTo(125));
            Assert.That(For(ally).HullHP, Is.Zero);
            Assert.That(For(ally).HullLostHP, Is.Zero);
            Assert.That(For(carrier).ShieldLostF, Is.Positive);
            Assert.That(For(carrier).HullLostHP, Is.Zero);
            Assert.That(byTarget.ContainsKey(alliedBase.Snapshot.Id), Is.False);
            Assert.That(alliedBase.Snapshot.Resources.Shield, Is.EqualTo(3000));
            Assert.That(impacts.Select(impact => impact.Target.Value), Is.Ordered);
        }

        [Test]
        public void T48_T49_T69_ClosestPointWithOffsetAndBlastNearGautam()
        {
            var rotation = Quaternion.Euler(0, 90, 0);
            var body = Body.OrientedBox(new InstanceId(2), ShipSide.Enemy, new double3(20, 0, 0),
                new double3(40, 0, 0), rotation, rotation, new double3(2, 1, 5), new double3(2, 0, 3),
                ShipContactClass.Large);
            var closest = OrientedBoxContact.ClosestPoint(new double3(46, 3, -6), body, 0.01);
            Assert.That(math.distance(closest, new double3(38, 1, -4)), Is.LessThan(1e-5));

            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var largeHull = Hull(6);
            float halfLength = largeHull.Flight.Size.z / 2;
            var source = Hull(0).Spawn(combat, Pose(Vector3.left * 50));
            var target = Hull(0).Spawn(combat, Pose(Vector3.zero), ShipSide.Enemy);
            var huge = largeHull.Spawn(combat, Pose(Vector3.forward * (halfLength + 150)), ShipSide.Enemy);
            Assert.That(huge.Snapshot.Kinematics.Position.magnitude, Is.GreaterThan(300));
            var impacts = new List<GuidedImpact>();
            weapons.ExplosionImpact += impacts.Add;
            Launch(weapons.Flights, Shot(Parameters(), target.Snapshot.Id, source: source.Snapshot.Id));
            Steps(combat, 1);
            var gautam = impacts.Single(hit => hit.Target == huge.Snapshot.Id);
            Assert.That(gautam.Distance, Is.EqualTo(150).Within(1e-6));
            Assert.That(gautam.Factor, Is.EqualTo(0.5).Within(1e-8));
            Assert.That(gautam.ShieldF, Is.EqualTo(500));
            Assert.That(gautam.ShieldLostF, Is.GreaterThan(0));
        }

        [Test]
        public void T57_ZeroFriendlyLossDoesNotDelayRecovery()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var hull = Hull(0);
            var ally = hull.Spawn(combat, Pose(Vector3.right * 20));
            var source = hull.Spawn(combat, Pose(Vector3.left * 20));
            var enemy = hull.Spawn(combat, Pose(Vector3.zero), ShipSide.Enemy);
            combat.QueueP3DiagnosticHit(ally.Snapshot.Id, 3000, 0);
            Steps(combat, 25);
            var impacts = new List<GuidedImpact>();
            weapons.ExplosionImpact += impacts.Add;
            Launch(weapons.Flights, Shot(Parameters(), enemy.Snapshot.Id, source: source.Snapshot.Id));
            Steps(combat, 1);
            Assert.That(impacts.Single(hit => hit.Target == ally.Snapshot.Id).ShieldLostF, Is.Zero);
            Assert.That(ally.Snapshot.Resources.Shield, Is.Zero);
            Steps(combat, 76);
            Assert.That(ally.Snapshot.Resources.Shield, Is.EqualTo(3).Within(0.0001));
        }

        [Test]
        public void T59_T71_MixedEventsUseTimeThenIdAndSkipSecondDestruction()
        {
            using var combat = new CombatRun();
            using var weapons = new P3WeaponRun(combat);
            var source = Hull(0).Spawn(combat, Pose(Vector3.left * 20));
            var target = Hull(0).Spawn(combat, Pose(Vector3.forward * 10), ShipSide.Enemy);
            var sourceId = source.Snapshot.Id;
            var targetId = target.Snapshot.Id;
            // Each guided contact is at 5 ms, while this ordinary projectile hits at 1 ms.
            var first = Launch(weapons.Flights, Shot(Parameters(), targetId, source: sourceId, shield: 6000, hull: 6000));
            var second = Launch(weapons.Flights, Shot(Parameters(), targetId, source: sourceId));
            var ordinaryIds = new InstanceId[1];
            var ordinary = new OrdinaryShot(sourceId, ShipSide.Player, ShotOrigin.Automatic, new DefinitionId("weapon.b4.test.s"),
                Mount, new InstanceId(60), 0, 0, Forward * 4, Forward, default, 1000, 500, 0, 0, 1000, 0, ProjectileStyle.Laser);
            Assert.That(weapons.Flights.TryLaunchOrdinaryBatch(new[] { ordinary }, ordinaryIds, () => true), Is.True);
            var order = new List<InstanceId>();
            var impacts = new List<GuidedImpact>();
            int kills = 0;
            combat.Destroyed += _ => kills++;
            weapons.FlightFinished += shot => order.Add(shot.Flight.Shot.Id);
            weapons.Explosion += shot => order.Add(shot.Ordnance.Id);
            weapons.ExplosionImpact += impacts.Add;
            Steps(combat, 1);
            Assert.That(order, Is.EqualTo(new[] { ordinaryIds[0], first, second }));
            var enemy = impacts.Single(impact => impact.Target == targetId);
            Assert.That(enemy.Ordnance, Is.EqualTo(first));
            Assert.That(enemy.ShieldLostF, Is.EqualTo(2000));
            Assert.That(enemy.Destroyed, Is.True);
            Assert.That(kills, Is.EqualTo(1));
        }

        [Test]
        public void T71_MixedFleetPerformanceAndIndexEquivalence()
        {
            (List<string> Sequence, string Metrics) Run(Algorithm algorithm)
            {
                const int ticks = 120, ordinary = 240, missiles = 120, torpedoes = 120;
                using var combat = new CombatRun();
                using var weapons = new P3WeaponRun(combat, algorithm: algorithm, seed: 41);
                var random = new System.Random(41);
                var targets = new ShipMotor[7];
                for (int i = 0; i < targets.Length; i++)
                    targets[i] = Hull(i).Spawn(combat, Pose(new Vector3((i - 3) * 950, 0, 300)),
                        ShipSide.Enemy);
                var source = Hull(0).Spawn(combat, Pose(new Vector3(0, 0, -1800)));
                var sequence = new List<string>();
                string Signature(FlightEnd end) => FormattableString.Invariant(
                    $"#{end.Shot.Id.Value}/#{end.Target.Value}/{end.Reason}/{end.Tick}/{end.Time:R}/{end.Shot.Position.x:R}/{end.Shot.Position.y:R}/{end.Shot.Position.z:R}");
                weapons.FlightFinished += end => sequence.Add(Signature(end.Flight));
                weapons.GuidedFinished += end => sequence.Add(Signature(end));
                weapons.ExplosionImpact += hit => sequence.Add(FormattableString.Invariant(
                    $"impact/{hit.Ordnance.Value}/{hit.Target.Value}/{hit.ShieldLostF:R}/{hit.HullLostHP:R}"));

                var normal = new OrdinaryShot[ordinary];
                var ordnance = new GuidedLaunch[missiles + torpedoes];
                for (int i = 0; i < Math.Max(normal.Length, ordnance.Length); i++)
                {
                    int targetIndex = random.Next(targets.Length);
                    var motor = targets[targetIndex];
                    var at = (double3)(float3)motor.Snapshot.Kinematics.Position;
                    var position = at - Forward * (Hull(targetIndex).Flight.Size.z / 2 + random.Next(180, 640))
                        + new double3(random.Next(-10, 11), 0, 0);
                    var id = source.Snapshot.Id;

                    if (i < normal.Length)
                        normal[i] = new OrdinaryShot(id, ShipSide.Player, ShotOrigin.Automatic,
                            new DefinitionId("weapon.b4.test.s"), Mount, new InstanceId(52), 0, 0, position,
                            Forward, default, 750, 1200, 0, 0, 1, 0, ProjectileStyle.Laser);
                    if (i < ordnance.Length)
                    {
                        bool missile = i < missiles;
                        var settings = Parameters(speed: missile ? 500 : 300, maxSpeed: missile ? 650 : 400,
                            turn: missile ? 110 : 35, acceleration: missile ? 220 : 90, proximity: missile ? 65 : 0,
                            family: missile ? GuidedFamily.Missile : GuidedFamily.Torpedo);
                        var lockId = i % 11 == 0 ? new InstanceId(100000) : motor.Snapshot.Id;
                        ordnance[i] = Shot(settings, lockId, position, source: id, shield: 1, hull: 0);
                    }
                }
                Assert.That(weapons.Flights.TryLaunchOrdinaryBatch(normal, new InstanceId[ordinary], () => true), Is.True);
                Assert.That(weapons.Flights.TryLaunchGuidedBatch(ordnance, new InstanceId[ordnance.Length], () => true), Is.True);

                long queries = 0, candidates = 0, exact = 0, guide = 0, contact = 0, blast = 0, total = 0;
                int explosions = 0, impacts = 0;
                for (int i = 0; i < ticks; i++)
                {
                    Steps(combat, 1);
                    var flight = weapons.Flights.Metrics;
                    var battle = weapons.BattleMetrics;
                    queries += flight.ReacquireQueries;
                    candidates += flight.Candidates + battle.BlastCandidates;
                    exact += flight.Exact + battle.BlastExact;
                    guide += flight.Guidance;
                    contact += flight.Broad + flight.Narrow;
                    blast += battle.BlastTime;
                    total += battle.BattleTime;
                    explosions += battle.Explosions;
                    impacts += battle.Impacts;
                }
                Assert.That(explosions, Is.Positive);
                Assert.That(queries, Is.Positive);
                string metrics = string.Format(CultureInfo.InvariantCulture,
                    "{0} seed=41 ticks={1} ordinary={2} missiles={3} torpedoes={4} targets={5} reacquire={6} " +
                    "candidates={7} exact={8} explosions={9} impacts={10} guidance_ms={11:F3} contact_ms={12:F3} " +
                    "blast_ms={13:F3} combat_ms={14:F3}",
                    algorithm, ticks, ordinary, missiles, torpedoes, targets.Length, queries, candidates, exact,
                    explosions, impacts, TickMetrics.Millis(guide), TickMetrics.Millis(contact),
                    TickMetrics.Millis(blast), TickMetrics.Millis(total));
                return (sequence, metrics);
            }

            Run(Algorithm.Grid);
            Run(Algorithm.Exhaustive);
            var indexed = Run(Algorithm.Grid);
            var full = Run(Algorithm.Exhaustive);
            TestContext.WriteLine(indexed.Metrics);
            TestContext.WriteLine(full.Metrics);
            Assert.That(indexed.Sequence, Is.EqualTo(full.Sequence));
        }

        [Test]
        public void T23_T70_PhysicalTimeIsFrameIndependentAndPauses()
        {
            double3 Simulate(int frames)
            {
                using var combat = new CombatRun();
                using var weapons = new P3WeaponRun(combat);
                var target = Hull(0).Spawn(combat, Pose(new Vector3(0, 0, 2500), new Vector3(16, 0, 0)), ShipSide.Enemy);
                var id = Launch(weapons.Flights, Shot(Parameters(speed: 120, maxSpeed: 500, acceleration: 120),
                    target.Snapshot.Id, source: new InstanceId(1000)));
                combat.Movement.Paused = true;
                combat.AdvanceFrame(1);
                Assert.That(Current(weapons.Flights, id).Lifetime, Is.EqualTo(5));
                Assert.That(Current(weapons.Flights, id).Path, Is.Zero);
                combat.Movement.Paused = false;
                for (int i = 0; i < frames; i++)
                    combat.AdvanceFrame(1d / frames);
                Assert.That(combat.Movement.StepNumber, Is.EqualTo(50));
                return Current(weapons.Flights, id).Position;
            }

            Assert.That(math.distance(Simulate(25), Simulate(100)), Is.LessThan(1e-7));
        }
    }
}
