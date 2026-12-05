using System;
using System.Collections.Generic;
using FleetSurvival.Ballistics;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3ManeuverPlayTests
    {
        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly P3AiRun Ai;
            internal readonly P3ManeuverRun Maneuvers;
            internal readonly P3AiDiagnosticRating Ratings = new();
            internal readonly List<P3ManeuverEvent> Events = new();

            internal Battle(bool evasion = true, bool exhaustive = false, int seed = 41)
            {
                Weapons = new P3WeaponRun(Combat, seed: (ulong)seed);
                Ai = Weapons.EnableAi(Ratings);
                Maneuvers = Weapons.EnableManeuvers(seed, evasion: evasion, exhaustive: exhaustive);
                Maneuvers.Changed += Events.Add;
            }

            internal ShipMotor Add(FleetHullClass kind, Vector3 position, bool automatic = true,
                ShipSide side = ShipSide.Player, Vector3 velocity = default, Quaternion? orientation = null,
                double? range = null, P3AiBehavior? behavior = null, bool armed = false)
            {
                var stock = SurvivalCatalog.Stock;
                var hull = stock.FleetHulls.Ships[(int)kind];
                var motor = hull.Spawn(Combat, new ShipKinematics(position, orientation ?? Quaternion.identity,
                    velocity, Vector3.zero), side);
                var mounts = armed ? hull.Installations : range.HasValue
                    ? new[] { hull.Installations[0] } : Array.Empty<HullInstallation>();
                var battery = Weapons.Attach(motor, kind, mounts);
                if (armed)
                    foreach (var mount in battery.Mounts)
                        Weapons.Equip(mount, 0, stock.DiagnosticWeapons.Models[(int)mount.Definition.Calibre]);
                else if (range.HasValue)
                {
                    var mount = battery.Mounts[0];
                    var testWeapon = new P3WeaponModel(new DefinitionId("weapon.c2.test"), "P3 C2 fixture", mount.Definition.Calibre,
                        new P3WeaponStats(1, 60, (float)range.Value, 900, 1, 1));
                    Weapons.Equip(mount, 0, testWeapon);
                }
                Ratings.Set(motor.Snapshot.Id, automatic ? 400 : 1000);
                if (automatic)
                {
                    var profile = behavior.HasValue ? Profile(kind, behavior.Value) : stock.AiProfiles.DefaultFor(kind);
                    if (range.HasValue)
                        profile = profile.WithDiagnostics(Array.Empty<P3ModuleCarrier>(), null, range, 2);
                    Assert.That(Ai.Configure(battery, profile), Is.True);
                }
                return motor;
            }

            internal static P3AiProfile Profile(FleetHullClass kind, P3AiBehavior behavior)
            {
                foreach (var profile in SurvivalCatalog.Stock.AiProfiles.Profiles)
                    if (profile.Behavior == behavior && profile.Allows(kind))
                        return profile;
                throw new ArgumentOutOfRangeException(nameof(behavior));
            }

            internal P3ManeuverSnapshot Read(ShipMotor motor)
            {
                Assert.That(Maneuvers.TryCapture(motor.Snapshot.Id, out var state), Is.True);
                return state;
            }

            internal void Advance(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                    Combat.AdvanceStep();
            }

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        [Test]
        public void C2_ControllerMapsAnisotropicWorldSpeedAndBrakingThroughMotor()
        {
            using var battle = new Battle();
            var rotation = Quaternion.Euler(25, 70, 18);
            var motor = battle.Add(FleetHullClass.A, Vector3.zero, false, orientation: rotation);
            var snapshot = motor.Snapshot;
            var flight = snapshot.Stats.Motion.Flight;
            var desired = rotation * new Vector3(flight.LateralSpeed * 4, flight.LateralSpeed, -flight.ReverseSpeed * 2);
            motor.Command = P3ManeuverFlight.Command(new P3MotionIntent(desired, rotation), snapshot);
            Assert.That(Vector3.Distance(motor.Command.Translation, new Vector3(4, 1, -2).normalized), Is.LessThan(1e-5));
            battle.Advance(4000);
            var limited = P3ManeuverFlight.Limit(desired, rotation, flight);
            Assert.That(Vector3.Distance(motor.Snapshot.Kinematics.LinearVelocity, limited), Is.LessThan(0.05f));
            motor.Command = P3ManeuverFlight.Command(P3MotionIntent.Stop(rotation), motor.Snapshot);
            Assert.That(motor.Command.Translation, Is.EqualTo(Vector3.zero));
            Assert.That(motor.Command.Brake, Is.True);
            float previous = motor.Snapshot.Kinematics.LinearVelocity.magnitude;
            battle.Advance(1);
            Assert.That(previous - motor.Snapshot.Kinematics.LinearVelocity.magnitude,
                Is.EqualTo(P3ManeuverFlight.BrakeAcceleration(flight) * MovementSimulation.FixedStep).Within(0.01));
        }

        [Test]
        public void C2_AttackRunCompletesThreePhysicalCyclesAgainstMovingTarget()
        {
            using var battle = new Battle();
            var wasp = battle.Add(FleetHullClass.F, new Vector3(0, 0, -1800), range: 950);
            var target = battle.Add(FleetHullClass.O, Vector3.zero, false, ShipSide.Enemy, orientation: Quaternion.Euler(0, 90, 0));
            target.Command = new MovementCommand(Vector3.forward * 0.1f, Vector3.zero);
            float minimumGap = float.PositiveInfinity, maximumExit = 0, maxSpeed = 0;
            int stops = 0, collisions = 0;
            battle.Combat.Movement.ContactStarted += _ => collisions++;
            var phases = new HashSet<P3AttackPhase>();
            var durations = new List<string>();
            var previous = P3AttackPhase.Approach;
            int start = 1;
            for (int tick = 1; tick <= 9000; tick++)
            {
                var before = wasp.Snapshot.Kinematics;
                battle.Advance(1);
                var state = battle.Read(wasp);
                var after = wasp.Snapshot.Kinematics;
                var targetPose = target.Snapshot.Kinematics;
                var box = Body.OrientedBox(target.Snapshot.Id, target.Snapshot.Side, (float3)targetPose.Position,
                    (float3)targetPose.Position, targetPose.Orientation, targetPose.Orientation,
                    (float3)target.Snapshot.Stats.Motion.Flight.Size * 0.5f, default, ShipContactClass.Large);
                double gap = math.distance((float3)after.Position, OrientedBoxContact.ClosestPoint((float3)after.Position, box, 0));
                minimumGap = Mathf.Min(minimumGap, (float)gap - wasp.Snapshot.Stats.Motion.Flight.Size.magnitude * 0.5f);
                maximumExit = Mathf.Max(maximumExit, state.ExitDistance);
                phases.Add(state.Phase);
                if (state.Phase != previous)
                {
                    durations.Add($"{previous}={tick - start}");
                    previous = state.Phase;
                    start = tick;
                }
                float speed = after.LinearVelocity.magnitude;
                maxSpeed = Mathf.Max(maxSpeed, speed);
                if (state.Phase is P3AttackPhase.Attack or P3AttackPhase.Extend && speed < 1)
                    stops++;
                Assert.That(Vector3.Distance(before.Position, after.Position), Is.LessThan(12.1f));
                if (state.Cycles >= 3)
                {
                    Assert.That(state.Target, Is.EqualTo(target.Snapshot.Id));
                    break;
                }
            }
            TestContext.WriteLine($"C2-RUN cycles={battle.Read(wasp).Cycles} ticks={battle.Combat.Movement.StepNumber} " +
                $"gap={minimumGap:F2} exit={maximumExit:F2} speed={maxSpeed:F2} stops={stops} phases={string.Join(",", durations)}");
            Assert.That(battle.Read(wasp).Cycles, Is.GreaterThanOrEqualTo(3));
            Assert.That(phases.Count, Is.EqualTo(4));
            Assert.That(minimumGap, Is.Positive);
            Assert.That(collisions, Is.Zero);
            Assert.That(stops, Is.Zero);
            Assert.That(maxSpeed, Is.GreaterThan(150));
        }

        [Test]
        public void C2_OrbitKeepsRangeAndDirectionAroundDriftingTarget()
        {
            using var battle = new Battle();
            const float range = 1600;
            var own = battle.Add(FleetHullClass.O, new Vector3(0, 220, -1900), range: range,
                orientation: Quaternion.Euler(12, -70, 10), velocity: new Vector3(11, 6, 0));
            var target = battle.Add(FleetHullClass.E, Vector3.zero, false, ShipSide.Enemy);
            target.Command = new MovementCommand(new Vector3(0.16f, 0, 0), Vector3.zero);
            int within = 0, checkedTicks = 0, entered = 0;
            double totalError = 0;
            float worst = 0, angularTravel = 0;
            int sign = 0;
            Vector3 plane = default;
            var previous = own.Snapshot.Kinematics.Position - target.Snapshot.Kinematics.Position;
            for (int tick = 1; tick <= 6500; tick++)
            {
                battle.Advance(1);
                var state = battle.Read(own);
                var radial = own.Snapshot.Kinematics.Position - target.Snapshot.Kinematics.Position;
                var error = Mathf.Abs(radial.magnitude - range);
                if (entered == 0 && error <= range * 0.1f)
                    entered = tick;
                if (tick >= 2500)
                {
                    if (sign == 0)
                    {
                        sign = state.OrbitSign;
                        plane = state.OrbitNormal;
                    }
                    Assert.That(state.OrbitSign, Is.EqualTo(sign));
                    Assert.That(state.OrbitNormal, Is.EqualTo(plane));
                    angularTravel += Vector3.SignedAngle(previous, radial, plane) * sign;
                    totalError += error;
                    worst = Mathf.Max(worst, error);
                    checkedTicks++;
                    if (error <= range * 0.1f)
                        within++;
                }
                previous = radial;
            }
            double fraction = (double)within / checkedTicks;
            TestContext.WriteLine($"C2-ORBIT entryTick={entered} rangeFraction={fraction:F4} meanError={totalError / checkedTicks:F2} " +
                $"maxError={worst:F2} angle={angularTravel:F2} plane={plane:F3}");
            Assert.That(fraction, Is.GreaterThanOrEqualTo(0.8));
            Assert.That(angularTravel, Is.GreaterThan(15));
            Assert.That(Mathf.Abs(Vector3.Dot(plane, Vector3.up)), Is.LessThan(0.999f));
            var snapshot = battle.Read(own);
            Assert.That(snapshot.Applied.Heading.HasValue, Is.True);
            Assert.That(snapshot.RangeUnreachable, Is.False);
            Assert.That(Mathf.Abs(Vector3.Dot((snapshot.Applied.Heading.Value * Vector3.forward), snapshot.Applied.Velocity.normalized)),
                Is.LessThan(0.9f));
        }

        [Test]
        public void C2_FasterDisengagingTargetReportsUnattainableOrbitAndKeepsPursuing()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.O, Vector3.zero, range: 1200);
            var target = battle.Add(FleetHullClass.F, Vector3.forward * 2200, false, ShipSide.Enemy,
                Vector3.forward * 400);
            target.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            battle.Advance(10);
            var state = battle.Read(own);
            Assert.That(state.RangeUnreachable, Is.True);
            Assert.That(state.Target, Is.EqualTo(target.Snapshot.Id));
            Assert.That(Vector3.Dot(state.Applied.Velocity, Vector3.forward), Is.Positive);
            Assert.That(P3ManeuverFlight.Limit(state.Applied.Velocity, own.Snapshot.Kinematics.Orientation,
                own.Snapshot.Stats.Motion.Flight).magnitude, Is.LessThanOrEqualTo(110.01f));
        }

        [TestCase((int)InstallationCalibre.S, 0, 3500, false)]
        [TestCase((int)InstallationCalibre.M, 0, 3500, false)]
        [TestCase((int)InstallationCalibre.L, 90, 3500, false)]
        [TestCase((int)InstallationCalibre.L, 0, 1500, false)]
        [TestCase((int)InstallationCalibre.L, 0, 3500, true)]
        [TestCase((int)InstallationCalibre.XL, 0, 3500, true)]
        public void C2_OrdinaryThreatUsesCalibreLifetimeAndSweptGeometry(int calibre, float offset,
            float range, bool detected)
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero);
            var source = battle.Add(FleetHullClass.E, new Vector3(700, 0, -3400), false);
            var id = P3ManeuverFixture.LaunchOrdinary(battle.Weapons.Flights, source.Snapshot.Id, ShipSide.Player,
                ShotOrigin.Manual, new Vector3(offset, 0, -2505), Vector3.forward, (InstallationCalibre)calibre, range: range);
            battle.Advance(10);
            var state = battle.Read(own);
            Assert.That(state.Threat, Is.EqualTo(detected ? id : default));
            if (detected)
                Assert.That(state.ThreatTime, Is.InRange(2.4f, 2.7f));
        }

        [Test]
        public void C2_EvasionChangesRealHitOutcomeWithoutChangingWeaponPhysics()
        {
            float Control(bool enabled, bool exhaustive, out P3ManeuverMetrics metrics)
            {
                using var battle = new Battle(enabled, exhaustive);
                var own = battle.Add(FleetHullClass.U, Vector3.zero);
                var source = battle.Add(FleetHullClass.E, new Vector3(700, 0, -3400), false);
                var id = P3ManeuverFixture.LaunchOrdinary(battle.Weapons.Flights, source.Snapshot.Id,
                    ShipSide.Player, ShotOrigin.Manual, new Vector3(0, 0, -2505), Vector3.forward);
                float initial = own.Snapshot.Resources.Shield;
                battle.Advance(175);
                Assert.That(battle.Read(own).Threat.IsValid, Is.False);
                Assert.That(battle.Events.Exists(item => item.After.Threat == id), Is.EqualTo(enabled));
                metrics = battle.Maneuvers.Metrics;
                return initial - own.Snapshot.Resources.Shield;
            }
            float control = Control(false, false, out _);
            float evaded = Control(true, false, out var indexed);
            float full = Control(true, true, out var exhaustiveMetrics);
            TestContext.WriteLine($"C2-EVASION controlLoss={control:F0} activeLoss={evaded:F0} exhaustiveLoss={full:F0} " +
                $"queries={indexed.Queries} candidates={indexed.Candidates}/{exhaustiveMetrics.Candidates} evasions={indexed.Evasions}");
            Assert.That(control, Is.GreaterThan(evaded));
            Assert.That(full, Is.EqualTo(evaded));
            Assert.That(indexed.Evasions, Is.Positive);
        }

        [TestCase(GuidedFamily.Missile)]
        [TestCase(GuidedFamily.Torpedo)]
        public void C2_GuidedThreatDisappearsImmediatelyAfterInterception(GuidedFamily family)
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero);
            var source = battle.Add(FleetHullClass.E, new Vector3(800, 0, -3200), false, ShipSide.Enemy);
            var id = P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, source.Snapshot.Id, own.Snapshot.Id,
                ShipSide.Enemy, new Vector3(-35, 0, -960), family);
            battle.Advance(10);
            Assert.That(battle.Read(own).Threat, Is.EqualTo(id));
            var pd = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b7.test.pd.1x1"));
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(own.Snapshot.Id,
                new[] { new P3EquipmentPlacement(default, pd, Vector2Int.zero, 0) }, out var error), Is.True, error);
            EndReason? reason = null;
            battle.Weapons.GuidedFinished += end => { if (end.Shot.Id == id) reason = end.Reason; };
            for (int tick = 0; tick < 60 && !reason.HasValue; tick++)
                battle.Advance(1);
            Assert.That(reason, Is.EqualTo(EndReason.Intercepted));
            Assert.That(battle.Read(own).Threat.IsValid, Is.False);
        }

        [Test]
        public void C2_TorpedoAimedAtDifferentHullIsDetectedThroughSplash()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero);
            var source = battle.Add(FleetHullClass.E, new Vector3(800, 0, -3200), false, ShipSide.Enemy);
            var other = battle.Add(FleetHullClass.F, new Vector3(105, 0, 40), false);
            var id = P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, source.Snapshot.Id, other.Snapshot.Id,
                ShipSide.Enemy, new Vector3(105, 0, -975), GuidedFamily.Torpedo);
            battle.Advance(10);
            Assert.That(battle.Weapons.Flights.TryGetGuided(id, out var torpedo), Is.True);
            Assert.That(torpedo.Target, Is.EqualTo(other.Snapshot.Id));
            Assert.That(battle.Read(own).Threat, Is.EqualTo(id));
        }

        [TestCase(GuidedFamily.Missile)]
        [TestCase(GuidedFamily.Torpedo)]
        public void C2_SharedFuseForecastMatchesEachExcludedHullOnTheSameSnapshot(GuidedFamily family)
        {
            using var battle = new Battle();
            var source = battle.Add(FleetHullClass.E, new Vector3(700, 0, -3200), false, ShipSide.Enemy);
            var target = battle.Add(FleetHullClass.U, Vector3.zero, false, orientation: Quaternion.Euler(12, 19, -10));
            battle.Add(FleetHullClass.F, new Vector3(-105, 0, 40), false, velocity: Vector3.right * 30);
            battle.Add(FleetHullClass.F, new Vector3(105, 0, 40), false, velocity: Vector3.left * 30);
            var launch = new Vector3(-30, 0, -970);
            var first = P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, source.Snapshot.Id, target.Snapshot.Id,
                ShipSide.Enemy, launch, family);
            P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, source.Snapshot.Id, target.Snapshot.Id,
                ShipSide.Enemy, launch, family);

            var contacts = new List<P3AiContact>();
            battle.Combat.CaptureAiContacts(contacts);
            var bodies = new List<P3NavigationHull>();
            var indices = new Dictionary<InstanceId, int>();
            foreach (var contact in contacts)
            {
                indices.Add(contact.Ship.Id, bodies.Count);
                bodies.Add(new P3NavigationHull(contact));
            }
            var threats = new P3ManeuverThreats();
            var navigation = new P3ManeuverNavigation();
            P3ManeuverMetrics indexed = default, reference = default;
            navigation.Build(bodies, ref indexed);
            threats.Build(battle.Weapons.Flights, bodies, indices, ref indexed);
            foreach (var body in bodies)
            {
                if (body.Id == source.Snapshot.Id)
                    continue;
                var input = new P3MotionIntent(body.Pose.LinearVelocity);
                var actual = new P3ManeuverState(body.Id, 41);
                var expected = new P3ManeuverState(body.Id, 41);
                navigation.Find(body, false, ref indexed);
                var command = threats.Resolve(actual, body, input, navigation, false, ref indexed);
                navigation.Find(body, true, ref reference);
                var original = threats.Resolve(expected, body, input, navigation, true, ref reference);
                Assert.That(actual.Threat, Is.EqualTo(expected.Threat));
                Assert.That(actual.ThreatTime, Is.EqualTo(expected.ThreatTime));
                Assert.That(actual.EvasionActive, Is.EqualTo(expected.EvasionActive));
                Assert.That(actual.Reason, Is.EqualTo(expected.Reason));
                Assert.That(command.Velocity, Is.EqualTo(original.Velocity));
                Assert.That(command.Brake, Is.EqualTo(original.Brake));
                Assert.That(command.Heading, Is.EqualTo(original.Heading));
                if (body.Id == target.Snapshot.Id)
                    Assert.That(actual.Threat, Is.EqualTo(first));
            }
            Assert.That(indexed.FuseQueries, Is.EqualTo(reference.FuseQueries));
            Assert.That(indexed.FuseScans, Is.LessThan(reference.FuseScans));
        }

        [Test]
        public void C2_TooLateToEvadeCanStillBeHit()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero);
            var source = battle.Add(FleetHullClass.E, new Vector3(700, 0, -3400), false);
            P3ManeuverFixture.LaunchOrdinary(battle.Weapons.Flights, source.Snapshot.Id, ShipSide.Player,
                ShotOrigin.Manual, new Vector3(0, 0, -160), Vector3.forward);
            float before = own.Snapshot.Resources.Shield;
            battle.Advance(15);
            Assert.That(own.Snapshot.Resources.Shield, Is.LessThan(before));
            Assert.That(battle.Read(own).Threat.IsValid, Is.False);
        }

        [Test]
        public void C2_FastShotCanBeFoundBeyondAnInstantaneousNeighborRadius()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero);
            var source = battle.Add(FleetHullClass.E, new Vector3(700, 0, -9000), false);
            var shot = P3ManeuverFixture.LaunchOrdinary(battle.Weapons.Flights, source.Snapshot.Id, ShipSide.Player,
                ShotOrigin.Manual, new Vector3(0, 0, -8800), Vector3.forward, speed: 22000, range: 12000);
            battle.Advance(3);
            Assert.That(battle.Read(own).Threat, Is.EqualTo(shot));
            Assert.That(battle.Read(own).ThreatTime, Is.InRange(0.3f, 0.4f));
        }

        [Test]
        public void C2_GuidedProjectileCanRemainDangerousAfterLosingTarget()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, new Vector3(70, 0, 0), orientation: Quaternion.Euler(0, 90, 0));
            var target = battle.Add(FleetHullClass.F, Vector3.forward * 800, false);
            var source = battle.Add(FleetHullClass.E, new Vector3(800, 0, -3200), false, ShipSide.Enemy);
            var shot = P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, source.Snapshot.Id, target.Snapshot.Id,
                ShipSide.Enemy, new Vector3(0, 0, -225), GuidedFamily.Missile);
            Assert.That(battle.Combat.QueueP3DiagnosticHit(target.Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);
            battle.Advance(5);
            Assert.That(battle.Weapons.Flights.TryGetGuided(shot, out var inertial), Is.True);
            Assert.That(inertial.IsGuided, Is.False);
            Assert.That(battle.Read(own).Threat, Is.EqualTo(shot));
        }

        [TestCase((int)P3ModuleCarrier.F, (int)P3ModuleCarrier.A, true)]
        [TestCase((int)P3ModuleCarrier.A, (int)P3ModuleCarrier.F, false)]
        [TestCase((int)P3ModuleCarrier.U, (int)P3ModuleCarrier.U, true)]
        [TestCase((int)P3ModuleCarrier.U, (int)P3ModuleCarrier.F, false)]
        [TestCase((int)P3ModuleCarrier.E, (int)P3ModuleCarrier.U, false)]
        [TestCase((int)P3ModuleCarrier.O, (int)P3ModuleCarrier.Base, true)]
        [TestCase((int)P3ModuleCarrier.Base, (int)P3ModuleCarrier.O, false)]
        public void C2_AvoidanceResponsibilityIsAsymmetric(int own, int other, bool expected) =>
            Assert.That(P3ManeuverNavigation.Responsible((P3ModuleCarrier)own, (P3ModuleCarrier)other), Is.EqualTo(expected));

        [Test]
        public void C2_SweptIndexKeepsLargeHullWithCenterOutsideSmallSearchRegion()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.F, new Vector3(0, 0, -1450), false,
                velocity: Vector3.forward * 420);
            var blocker = battle.Add(FleetHullClass.A, Vector3.zero, false);
            var contacts = new List<P3AiContact>();
            battle.Combat.CaptureAiContacts(contacts);
            var nav = new P3ManeuverNavigation();
            var hull = new P3NavigationHull(contacts[0]);
            var bodies = new[] { hull, new P3NavigationHull(contacts[1]) };
            var command = new P3MotionIntent(Vector3.forward * 420);
            P3ManeuverMetrics metric = default;
            nav.Build(bodies, ref metric);
            nav.Find(hull, false, ref metric);
            var indexed = nav.Nearest(hull, command, out var predicted, ref metric);
            nav.Find(hull, true, ref metric);
            var exhaustive = nav.Nearest(hull, command, out var reference, ref metric);
            Assert.That(indexed.Id, Is.EqualTo(blocker.Snapshot.Id));
            Assert.That(exhaustive.Id, Is.EqualTo(indexed.Id));
            Assert.That(predicted, Is.EqualTo(reference));
            Assert.That(predicted, Is.InRange(0.9, 1.2));
            Assert.That(P3ManeuverNavigation.FirstContact(hull, bodies[1], new P3MotionIntent(Vector3.back * 120)),
                Is.GreaterThanOrEqualTo(predicted));
            Assert.That(own.Snapshot.Id, Is.EqualTo(hull.Id));
        }

        [Test]
        public void C2_BoundaryAndManualUseSingleOwnerOfMotion()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.F, new Vector3(0, 0, 24730), velocity: Vector3.forward * 150);
            battle.Add(FleetHullClass.D, new Vector3(0, 0, 23500), false, ShipSide.Enemy);
            battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, 0);
            battle.Advance(30);
            Assert.That(battle.Events.Exists(change => change.After.BoundaryActive), Is.True);
            Assert.That(own.Snapshot.Kinematics.Position.z, Is.LessThan(25000));
            Assert.That(battle.Ai.SetManualOverride(own.Snapshot.Id, true), Is.True);
            own.Command = new MovementCommand(Vector3.left * 0.61f, Vector3.up * 0.1f);
            battle.Advance(5);
            Assert.That(own.Command.Translation, Is.EqualTo(Vector3.left * 0.61f));
            Assert.That(battle.Read(own).Priority, Is.EqualTo(P3MotionPriority.Manual));
            Assert.That(battle.Ai.SetManualOverride(own.Snapshot.Id, false), Is.True);
            battle.Advance(3);
            Assert.That(battle.Read(own).Priority, Is.Not.EqualTo(P3MotionPriority.Manual));
            Assert.That(own.Command.Translation, Is.Not.EqualTo(Vector3.left * 0.61f));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void C2_RetreatUsesC1ReasonAndResumesForcedTarget(bool shield, bool energy)
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.F, Vector3.zero, orientation: Quaternion.Euler(0, 180, 0));
            var target = battle.Add(FleetHullClass.O, Vector3.forward * 1400, false, ShipSide.Enemy);
            Assert.That(battle.Ai.SetForcedAttackTarget(own.Snapshot.Id, target.Snapshot.Id), Is.True);
            var stats = own.Snapshot.Stats.P3Resources;
            if (shield)
                battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, 0);
            if (energy)
                battle.Combat.TrySetDiagnosticP3Energy(own.Snapshot.Id, 0);
            battle.Advance(40);
            var state = battle.Read(own);
            Assert.That(state.Target, Is.EqualTo(target.Snapshot.Id));
            Assert.That(state.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(state.RandomSide != Vector3.zero, Is.EqualTo(shield));
            Assert.That(Vector3.Dot(state.Applied.Velocity, Vector3.back), Is.Positive);
            Assert.That(own.Snapshot.Kinematics.Position.z, Is.Negative);
            battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, stats.MaxShieldF);
            battle.Combat.TrySetDiagnosticP3Energy(own.Snapshot.Id, stats.MaxWeaponEnergyMJ);
            battle.Advance(10);
            Assert.That(battle.Read(own).Mode, Is.EqualTo(P3AiMode.Combat));
            Assert.That(battle.Read(own).Target, Is.EqualTo(state.Target));
            Assert.That(battle.Read(own).RandomSide, Is.EqualTo(Vector3.zero));
            Assert.That(battle.Combat.QueueP3DiagnosticHit(own.Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);
            battle.Advance(1);
            Assert.That(battle.Maneuvers.TryCapture(own.Snapshot.Id, out _), Is.False);
        }

        [Test]
        public void C2_EqualHeadOnHullsChooseOppositeSidesAndPreserveResources()
        {
            using var battle = new Battle();
            var first = battle.Add(FleetHullClass.F, new Vector3(0, 0, -180), velocity: Vector3.forward * 420);
            var second = battle.Add(FleetHullClass.F, new Vector3(0, 0, 180), velocity: Vector3.back * 420,
                orientation: Quaternion.Euler(0, 180, 0));
            battle.Advance(5);
            var a = battle.Read(first);
            var b = battle.Read(second);
            Assert.That(a.Obstacle, Is.EqualTo(second.Snapshot.Id));
            Assert.That(b.Obstacle, Is.EqualTo(first.Snapshot.Id));
            Assert.That(Vector3.Dot(a.BypassSide, b.BypassSide), Is.LessThan(-0.9f));
            var original = first.Snapshot.Resources;
            battle.Advance(95);
            Assert.That(first.Snapshot.Resources.Shield, Is.EqualTo(original.Shield));
            Assert.That(first.Snapshot.Resources.Hull, Is.EqualTo(original.Hull));
            Assert.That(battle.Read(first).Obstacle.IsValid, Is.False);
        }

        [Test]
        public void C2_StationaryBaseParticipatesOnlyAsAnObstacle()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.F, Vector3.back * 390, velocity: Vector3.forward * 420);
            var stock = SurvivalCatalog.Stock.FleetHulls.Ships[0];
            var fixture = battle.Combat.AddShip(stock.Configuration, new ShipKinematics(Vector3.zero, Quaternion.identity,
                Vector3.zero, Vector3.zero), ShipSide.Player, new Vector3(40, 50, 80));
            battle.Advance(5);
            Assert.That(battle.Read(own).Obstacle, Is.EqualTo(fixture.Snapshot.Id));
            Assert.That(battle.Maneuvers.TryCapture(fixture.Snapshot.Id, out _), Is.False);
            battle.Advance(90);
            Assert.That(fixture.Snapshot.Kinematics.Position, Is.EqualTo(Vector3.zero));
            Assert.That(fixture.Command.Translation, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void C2_EffectiveEquipmentChangesAttackExitAndSpeed()
        {
            (float Exit, float Speed, float Forward) Measure(bool equipped)
            {
                using var battle = new Battle();
                var own = battle.Add(FleetHullClass.U, Vector3.back * 450, range: 1200, behavior: P3AiBehavior.AttackRun);
                battle.Add(FleetHullClass.D, Vector3.zero, false, ShipSide.Enemy);
                if (equipped)
                {
                    var drive = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test.drive"));
                    var placements = new[] { new P3EquipmentPlacement(default, drive, Vector2Int.zero, 0) };
                    Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(own.Snapshot.Id, placements, out var error), Is.True, error);
                }
                float maximum = 0;
                for (int i = 0; i < 3000; i++)
                {
                    battle.Advance(1);
                    var state = battle.Read(own);
                    maximum = Mathf.Max(maximum, own.Snapshot.Kinematics.LinearVelocity.magnitude);
                    if (state.Phase == P3AttackPhase.Extend && state.ExitDistance > 0)
                        return (state.ExitDistance, maximum, own.Snapshot.Stats.Motion.Flight.ForwardSpeed);
                }
                Assert.Fail("Carrier never entered Extend.");
                return default;
            }
            var normal = Measure(false);
            var upgraded = Measure(true);
            TestContext.WriteLine($"C2-B9 forward={normal.Forward:F1}/{upgraded.Forward:F1} " +
                $"speed={normal.Speed:F2}/{upgraded.Speed:F2} exit={normal.Exit:F2}/{upgraded.Exit:F2}");
            Assert.That(upgraded.Forward, Is.GreaterThan(normal.Forward));
            Assert.That(upgraded.Exit, Is.Not.EqualTo(normal.Exit).Within(1f));
        }

        [Test]
        public void C2_SeedAndFixedTicksDetermineRetreatIndependentlyOfRenderCadence()
        {
            (ShipKinematics Pose, P3ManeuverSnapshot Motion, long Plans) Run(double frame, int frames, bool extra)
            {
                using var battle = new Battle();
                var own = battle.Add(FleetHullClass.U, Vector3.zero, behavior: P3AiBehavior.AttackRun);
                battle.Add(FleetHullClass.O, Vector3.back * 2700, false, ShipSide.Enemy);
                if (extra)
                    battle.Add(FleetHullClass.F, Vector3.up * 17000, false);
                battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, 0);
                for (int i = 0; i < frames; i++)
                    battle.Combat.AdvanceFrame(frame);
                var before = battle.Read(own);
                battle.Combat.Movement.Paused = true;
                battle.Combat.AdvanceFrame(1);
                Assert.That(battle.Read(own).NextPlan, Is.EqualTo(before.NextPlan));
                Assert.That(battle.Read(own).Random, Is.EqualTo(before.Random));
                return (own.Snapshot.Kinematics, before, battle.Maneuvers.Metrics.Plans);
            }
            var slow = Run(1d / 20, 100, false);
            var fast = Run(1d / 120, 600, true);
            Assert.That(slow.Motion.Priority, Is.EqualTo(P3MotionPriority.Evasion));
            Assert.That(slow.Motion.Random, Is.EqualTo(fast.Motion.Random));
            Assert.That(slow.Motion.RandomSide, Is.EqualTo(fast.Motion.RandomSide));
            Assert.That(Vector3.Distance(slow.Pose.Position, fast.Pose.Position), Is.LessThan(0.01f));
            Assert.That(slow.Plans, Is.EqualTo(fast.Plans));
            Assert.That(slow.Plans, Is.InRange(50, 54));
        }

        [Test]
        public void C2_DistributedPlansApplyToIndependentHullsAndSwitchForcedTarget()
        {
            using var battle = new Battle();
            var first = battle.Add(FleetHullClass.F, Vector3.left * 900);
            var second = battle.Add(FleetHullClass.U, Vector3.right * 900);
            var targets = new[]
            {
                battle.Add(FleetHullClass.O, Vector3.forward * 2500, false, ShipSide.Enemy),
                battle.Add(FleetHullClass.E, Vector3.back * 2900, false, ShipSide.Enemy)
            };
            battle.Ai.SetForcedAttackTarget(first.Snapshot.Id, targets[0].Snapshot.Id);
            battle.Ai.SetForcedAttackTarget(second.Snapshot.Id, targets[1].Snapshot.Id);
            battle.Advance(50);
            var a = battle.Read(first);
            var b = battle.Read(second);
            Assert.That(a.Target, Is.EqualTo(targets[0].Snapshot.Id));
            Assert.That(b.Target, Is.EqualTo(targets[1].Snapshot.Id));
            Assert.That(a.NextPlan, Is.Not.EqualTo(b.NextPlan));
            var velocity = first.Snapshot.Kinematics.LinearVelocity;
            battle.Ai.SetForcedAttackTarget(first.Snapshot.Id, targets[1].Snapshot.Id);
            battle.Advance(1);
            Assert.That(battle.Read(first).Target, Is.EqualTo(targets[1].Snapshot.Id));
            Assert.That(Vector3.Distance(velocity, first.Snapshot.Kinematics.LinearVelocity), Is.LessThan(15));
            Assert.That(battle.Combat.QueueP3DiagnosticHit(targets[1].Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);
            battle.Advance(1);
            Assert.That(battle.Read(first).Target, Is.Not.EqualTo(targets[1].Snapshot.Id));
            Assert.That(battle.Read(second).Target, Is.Not.EqualTo(targets[1].Snapshot.Id));
        }

        [Test]
        public void C2_PositioningAndResourceRetreatKeepB4AutomaticWeaponsAvailable()
        {
            using var battle = new Battle();
            var own = battle.Add(FleetHullClass.U, Vector3.zero, armed: true, range: 1200);
            var target = battle.Add(FleetHullClass.O, Vector3.forward * 1350, false, ShipSide.Enemy);
            battle.Ai.SetForcedAttackTarget(own.Snapshot.Id, target.Snapshot.Id);
            battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, 0);
            battle.Advance(45);
            var retreat = battle.Read(own);
            Assert.That(retreat.Mode, Is.EqualTo(P3AiMode.Retreat));
            Assert.That(retreat.Applied.Heading.HasValue, Is.True);
            Assert.That(Vector3.Dot(retreat.Applied.Heading.Value * Vector3.forward, retreat.Applied.Velocity), Is.Negative);
            Assert.That(battle.Weapons.Flights.Created, Is.Positive);
            battle.Combat.TrySetDiagnosticP3Shield(own.Snapshot.Id, own.Snapshot.Stats.MaxShield);
            battle.Advance(10);
            Assert.That(battle.Read(own).Mode, Is.EqualTo(P3AiMode.Combat));
            Assert.That(battle.Read(own).Target, Is.EqualTo(retreat.Target));
        }
    }
}
