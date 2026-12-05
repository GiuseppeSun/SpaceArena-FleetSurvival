using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.Tests
{
    public sealed class MovementPhysicsTests
    {
        private const double Step = 0.02;
        private static readonly MovementCommand Forward = new(Vector3.forward, Vector3.zero);
        private static readonly MovementCommand Yaw = new(Vector3.zero, Vector3.up);

        private MovementSimulation simulation;
        private ShipMotor ship;

        [SetUp]
        public void SetUp() => simulation = new MovementSimulation();

        [TearDown]
        public void TearDown() => simulation.Dispose();

        [Test]
        public void T01_CoreDataAndPhysicalHullAgreeAndResourcesAreUntouched()
        {
            var configuration = DiagnosticShipProfile.Create();
            Spawn(configuration: configuration);
            var initial = ship.Snapshot;
            var motion = initial.Stats.Motion;
            Assert.That(initial.Configuration, Is.SameAs(configuration));
            Assert.That(initial.HullId.Value, Is.EqualTo("hull.test.light"));
            Assert.That(initial.Id, Is.EqualTo(new InstanceId(1)));
            Assert.That(motion, Is.SameAs(configuration.Hull.Motion));
            Assert.That(motion.NominalSpeed, Is.EqualTo(350f));
            Assert.That(ship.Body.mass, Is.EqualTo(10000f));
            Assert.That(ship.Body.useGravity, Is.False);
            Assert.That(ship.Body.linearDamping, Is.Zero);
            Assert.That(ship.Body.angularDamping, Is.Zero);
            Assert.That(ship.Body.isKinematic, Is.False);

            var capsule = ship.Body.GetComponent<CapsuleCollider>();
            Assert.That(capsule.height, Is.EqualTo(15f));
            Assert.That(capsule.radius, Is.EqualTo(2.5f));
            Assert.That(capsule.direction, Is.EqualTo(2));

            Tick(new MovementCommand(Vector3.one, Vector3.one));
            Tick(new MovementCommand(Vector3.back, Vector3.zero, true));
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(initial.Resources));
            Assert.That(initial.Kinematics.Position, Is.EqualTo(Vector3.zero));

            var other = simulation.AddShip(configuration, Initial(position: 200f * Vector3.right), ShipSide.Enemy);
            Assert.That(other.Snapshot.Id, Is.EqualTo(new InstanceId(2)));
            Assert.That(other.Snapshot.Side, Is.EqualTo(ShipSide.Enemy));
            TestContext.WriteLine($"Hull {initial.HullId}; IDs {initial.Id.Value}, {other.Snapshot.Id.Value}; " +
                $"{ship.Body.mass} kg; resources {initial.Resources.Shield}/{initial.Resources.Hull}/{initial.Resources.WeaponEnergyJoules}.");
        }

        [Test]
        public void T02_T03_ForwardAccelerationAndTerminalSpeed()
        {
            Spawn();
            using var csv = StartCsv("Forward");
            float atEight = 0f;
            for (int tick = 1; tick <= 2000; tick++)
            {
                Tick(Forward);
                Record(csv);
                if (tick == 400)
                    atEight = Speed;
            }

            TestContext.WriteLine($"8.00 s = {atEight:F5} m/s; {simulation.TimeSeconds:F2} s = {Speed:F5} m/s.");
            Assert.That(atEight, Is.EqualTo(315f).Within(5f));
            Assert.That(Speed, Is.EqualTo(350f).Within(1.75f));
        }

        [Test]
        public void T04_ActiveBrakeOverridesThrustAndStopsAlongWorldVelocity()
        {
            var direction = new Vector3(2f, -3f, 6f).normalized;
            Spawn(velocity: direction * 350f);
            using var csv = StartCsv("Brake");
            var brake = new MovementCommand(Vector3.forward, Vector3.zero, true);
            double thresholdTime = 0;
            float thresholdSpeed = 0f;
            float previous = 350f;
            for (int i = 0; i < 300; i++)
            {
                Tick(brake);
                Record(csv);
                if (thresholdTime == 0d && Speed <= 17.5f)
                {
                    thresholdTime = simulation.TimeSeconds;
                    thresholdSpeed = Speed;
                }
                Assert.That(Vector3.Dot(Kinematics.LinearVelocity, direction), Is.GreaterThanOrEqualTo(-0.0001f));
                Assert.That(Vector3.Cross(Kinematics.LinearVelocity, direction).magnitude, Is.LessThan(0.001f));
                Assert.That(Speed, Is.LessThanOrEqualTo(previous + 0.0001f));
                previous = Speed;
            }

            TestContext.WriteLine($"Threshold at {thresholdTime:F2} s, {thresholdSpeed:F5} m/s; at 6 s {Speed:F6} m/s.");
            Assert.That(thresholdTime, Is.InRange(3d, 5d));
            Assert.That(Speed, Is.LessThan(0.001f));
            Tick(default);
            Assert.That(Speed, Is.LessThan(0.001f));
        }

        [Test]
        public void T05_ReverseThrustAcceleratesFromRest()
        {
            Spawn();
            Tick(new MovementCommand(Vector3.back, Vector3.zero));
            TestContext.WriteLine($"Reverse first step: {ship.Acceleration} m/s².");
            AssertVector(ship.Acceleration, Vector3.back * 40.32f, 0.005f);
        }

        [TestCase(1f, 0f)]
        [TestCase(-1f, 0f)]
        [TestCase(0f, 1f)]
        [TestCase(0f, -1f)]
        public void T06_LateralAndVerticalThrust(float x, float y)
        {
            var direction = new Vector3(x, y, 0f);
            Spawn(orientation: Quaternion.Euler(15f, 38f, 17f));
            Tick(new MovementCommand(direction, Vector3.zero));
            TestContext.WriteLine($"Local ({x}, {y}): world acceleration {ship.Acceleration} m/s².");
            AssertVector(ship.Acceleration, Kinematics.Orientation * direction * 40.32f, 0.005f);
        }

        [TestCase(1f, 0f, 0f)]
        [TestCase(0f, 1f, 0f)]
        [TestCase(0f, 0f, 1f)]
        public void T07_ThreeAxisAngularRateAndControlledStop(float x, float y, float z)
        {
            var axis = new Vector3(x, y, z);
            Spawn();
            var command = new MovementCommand(Vector3.zero, axis);
            Tick(command);
            float initialAcceleration = AngularSpeedDegrees / (float)Step;
            Assert.That(initialAcceleration, Is.EqualTo(120f).Within(0.15f));
            Assert.That(Vector3.Dot(Kinematics.AngularVelocity.normalized, axis), Is.GreaterThan(0.9999f));

            float peak = AngularSpeedDegrees;
            for (int i = 0; i < 55; i++)
            {
                Tick(command);
                peak = Mathf.Max(peak, AngularSpeedDegrees);
            }
            Assert.That(peak, Is.EqualTo(90f).Within(1f));
            Assert.That(AngularSpeedDegrees, Is.EqualTo(90f).Within(1f));

            Tick(default);
            Assert.That(AngularSpeedDegrees, Is.EqualTo(87.6f).Within(0.2f));
            for (int i = 0; i < 40; i++)
                Tick(default);
            Assert.That(AngularSpeedDegrees, Is.LessThanOrEqualTo(0.05f));
            TestContext.WriteLine($"Local axis {axis}: alpha={initialAcceleration:F5} deg/s², peak={peak:F5} deg/s.");
        }

        [Test]
        public void T08_RestToRestHalfTurn()
        {
            Spawn();
            using var csv = StartCsv("HalfTurn");
            // At 50 Hz, accelerate and cruise for 100 ticks, then release for up to 45 ticks.
            // The 120 deg/s² ramps cancel in angle to within one 50 Hz increment at the 90 deg/s cap.
            for (int i = 0; i < 100; i++)
            {
                Tick(Yaw);
                Record(csv);
            }
            int releaseStep = simulation.StepNumber;
            while (AngularSpeedDegrees > 0.05f && simulation.StepNumber < releaseStep + 51)
            {
                Tick(default);
                Record(csv);
            }

            float error = Quaternion.Angle(Quaternion.Euler(0f, 180f, 0f), Kinematics.Orientation);
            TestContext.WriteLine($"Half-turn settled at {simulation.TimeSeconds:F2} s, " +
                $"orientation error {error:F5} deg, residual {AngularSpeedDegrees:F6} deg/s.");
            Assert.That(simulation.TimeSeconds, Is.InRange(2.3d, 3d));
            Assert.That(error, Is.LessThanOrEqualTo(1.8f));
            Assert.That(AngularSpeedDegrees, Is.LessThanOrEqualTo(0.05f));
        }

        [Test]
        public void T09_CoastingRetainsWorldDirectionDuringRotation()
        {
            var direction = new Vector3(2f, 3f, 6f).normalized;
            Spawn(velocity: direction * 175f);
            using var csv = StartCsv("CoastTurn");
            float maxDeflection = 0f;
            for (int i = 0; i < 50; i++)
            {
                Tick(Yaw);
                Record(csv);
                maxDeflection = Mathf.Max(maxDeflection, Vector3.Angle(direction, Kinematics.LinearVelocity));
            }

            float nose = Quaternion.Angle(Quaternion.identity, Kinematics.Orientation);
            TestContext.WriteLine($"1.00 s: retained {Speed / 175f:P4}; max deflection {maxDeflection:F5} deg; hull rotation {nose:F5} deg.");
            Assert.That(Speed / 175f, Is.EqualTo(0.75f).Within(0.01f));
            Assert.That(maxDeflection, Is.LessThanOrEqualTo(0.1f));
            Assert.That(nose, Is.GreaterThan(50f));
        }

        [Test]
        public void T10_DoublingProfileAndRigidbodyMassHalvesAcceleration()
        {
            Spawn();
            var heavy = simulation.AddShip(DiagnosticShipProfile.Create(20000f), Initial(position: Vector3.right * 100f));
            heavy.Command = Forward;
            Tick(Forward);
            float acceleration = ship.Acceleration.magnitude;
            float heavyAcceleration = heavy.Acceleration.magnitude;
            Assert.That(heavy.Snapshot.Stats.Motion.MassKilograms, Is.EqualTo(2f * ship.Snapshot.Stats.Motion.MassKilograms));
            Assert.That(heavy.Body.mass, Is.EqualTo(2f * ship.Body.mass));
            Assert.That(heavy.Snapshot.Stats.Motion.ForwardThrust, Is.EqualTo(ship.Snapshot.Stats.Motion.ForwardThrust));
            Assert.That(acceleration, Is.EqualTo(100.8f).Within(0.005f));
            Assert.That(heavyAcceleration / acceleration, Is.EqualTo(0.5f).Within(0.001f));
            TestContext.WriteLine($"{ship.Body.mass} kg: {acceleration:F5} m/s²; {heavy.Body.mass} kg: {heavyAcceleration:F5} m/s².");
        }

        [Test]
        public void T11_NormalizationUsesSharedBudgetButPreservesAxisLimits()
        {
            Spawn();
            var reverse = simulation.AddShip(DiagnosticShipProfile.Create(), Initial(position: Vector3.right * 100f));
            reverse.Command = new MovementCommand(new Vector3(1f, 1f, -1f), Vector3.zero);
            Tick(new MovementCommand(Vector3.one, Vector3.one));

            AssertVector(ship.Acceleration, new Vector3(40.32f, 40.32f, 100.8f) / Mathf.Sqrt(3f), 0.005f);
            AssertVector(reverse.Acceleration, new Vector3(40.32f, 40.32f, -40.32f) / Mathf.Sqrt(3f), 0.005f);
            Assert.That(AngularSpeedDegrees, Is.EqualTo(2.4f).Within(0.003f));
            AssertVector(Kinematics.AngularVelocity.normalized, Vector3.one.normalized, 0.001f);
            TestContext.WriteLine($"Forward mixed {ship.Acceleration} m/s², reverse mixed {reverse.Acceleration} m/s²; " +
                $"mixed rotation {AngularSpeedDegrees:F5} deg/s.");
        }

        [Test]
        public void T12_PhysicsUsesIdenticalTicksAcrossFrameSchedules()
        {
            ShipKinematics at24 = ReplayAt(24);
            ShipKinematics at60 = ReplayAt(60);
            ShipKinematics at144 = ReplayAt(144);
            AssertKinematics(at60, at24);
            AssertKinematics(at144, at24);
        }

        [Test]
        public void T13_ContinuousDetectionStopsFastShipAtThinStaticWall()
        {
            Spawn(velocity: 900f * Vector3.forward);
            var obstacle = simulation.AddObstacle(new Vector3(0f, 0f, 16f), new Vector3(30f, 30f, 1f));
            int contacts = 0;
            simulation.ContactStarted += _ => contacts++;
            var initial = ship.Snapshot.Resources;
            float furthest = 0f;
            for (int i = 0; i < 15; i++)
            {
                Tick(default);
                furthest = Mathf.Max(furthest, Kinematics.Position.z);
            }

            TestContext.WriteLine($"900 m/s start, wall front z=15.5 m, maximum center z={furthest:F5} m, " +
                $"final vz={Kinematics.LinearVelocity.z:F5} m/s, begins={contacts}.");
            Assert.That(obstacle.attachedRigidbody, Is.Null);
            Assert.That(ship.Body.collisionDetectionMode, Is.EqualTo(CollisionDetectionMode.ContinuousDynamic));
            Assert.That(contacts, Is.EqualTo(1));
            Assert.That(furthest, Is.InRange(7.8f, 8.2f));
            Assert.That(Kinematics.LinearVelocity.z, Is.LessThan(1f));
            Assert.That(ship.Snapshot.Resources, Is.EqualTo(initial));
        }

        [Test]
        public void T14_PersistentContactSeparatesAndReentersWithOneEventPerActorPair()
        {
            Spawn();
            var other = simulation.AddShip(DiagnosticShipProfile.Create(), Initial(position: Vector3.forward * 20f),
                ShipSide.Enemy);
            other.Body.constraints = RigidbodyConstraints.FreezeAll;
            int contacts = 0;
            (int, int) firstPair = default;
            simulation.ContactStarted += pair =>
            {
                if (contacts++ == 0)
                    firstPair = pair;
                else
                    Assert.That(pair, Is.EqualTo(firstPair));
            };

            for (int i = 0; i < 125; i++)
                Tick(Forward);
            Assert.That(contacts, Is.EqualTo(1));
            Assert.That(simulation.ActiveContactCount, Is.EqualTo(1));
            Assert.That(Kinematics.Position.z, Is.EqualTo(5f).Within(0.2f));
            for (int i = 0; i < 25; i++)
                Tick(new MovementCommand(Vector3.back, Vector3.zero));
            float separatedZ = Kinematics.Position.z;
            Assert.That(separatedZ, Is.LessThan(3f));
            Assert.That(simulation.ActiveContactCount, Is.Zero);
            Assert.That(contacts, Is.EqualTo(1));
            for (int i = 0; i < 100; i++)
                Tick(Forward);
            Assert.That(contacts, Is.EqualTo(2));
            Assert.That(simulation.ActiveContactCount, Is.EqualTo(1));
            Assert.That(Kinematics.Position.z, Is.EqualTo(5f).Within(0.2f));
            TestContext.WriteLine($"Two dynamic Rigidbody receivers. Begins 1 after 125 ticks; separated z={separatedZ:F5} m; begins {contacts} after reentry.");

            simulation.BeginNewRun();
            Assert.That(simulation.ActiveContactCount, Is.Zero);
            Assert.That(simulation.StepNumber, Is.Zero);
            Assert.That(simulation.RunNumber, Is.EqualTo(2));
        }

        [Test]
        public void T17_SnapshotIsCurrentAfterEachCompletedTickAndDuringContactEvent()
        {
            Spawn(velocity: 400f * Vector3.forward);
            simulation.AddObstacle(new Vector3(0f, 0f, 32f), new Vector3(80f, 80f, 1f));
            ShipKinematics start = Kinematics;
            int contacts = 0;
            simulation.ContactStarted += _ =>
            {
                contacts++;
                AssertNativeState();
                Assert.That(simulation.StepNumber, Is.GreaterThan(0));
            };

            for (int i = 1; i <= 30; i++)
            {
                var previous = Kinematics;
                Tick(new MovementCommand(Vector3.forward, Vector3.forward * 0.5f));
                AssertNativeState();
                if (i == 1)
                    Assert.That(Kinematics.LinearVelocity.z, Is.EqualTo(399.712f).Within(0.005f));
                AssertVector(ship.Acceleration, (Kinematics.LinearVelocity - previous.LinearVelocity) / (float)Step, 0.0001f);
                Assert.That(simulation.StepNumber, Is.EqualTo(i));
                Assert.That(simulation.TimeSeconds, Is.EqualTo(i * Step).Within(1e-10));
            }
            Assert.That(MovementSimulation.FixedStep, Is.EqualTo(0.02f));
            Assert.That(start.Position, Is.EqualTo(Vector3.zero));
            Assert.That(Kinematics.Position.z, Is.GreaterThan(20f));
            Assert.That(contacts, Is.GreaterThan(0));
            TestContext.WriteLine($"30 snapshots read after PhysicsScene.Simulate; {contacts} contact began after snapshot publication.");
        }

        [Test]
        public void PreviewBudgetRetainsAdmittedStepsAndAccountsForWallTimeOverload()
        {
            Spawn();
            var phases = new List<string>();
            double Frame(double seconds, long budget = long.MaxValue) =>
                simulation.AdvanceBudgetedFrame(seconds, 6, 3, budget,
                    tick => phases.Add($"before:{tick}"), tick => phases.Add($"after:{tick}"));

            Assert.That(Frame(0.01), Is.Zero);
            Assert.That(simulation.StepNumber, Is.Zero);
            Assert.That(Frame(0.11, budget: 0), Is.Zero);
            Assert.That(simulation.StepNumber, Is.EqualTo(1));
            Assert.That(simulation.QueuedSeconds, Is.EqualTo(0.10).Within(1e-10));
            Assert.That(Frame(0.42), Is.EqualTo(0.40).Within(1e-10));
            Assert.That(simulation.StepNumber, Is.EqualTo(4));
            simulation.Paused = true;
            Assert.That(Frame(30), Is.Zero);
            Assert.That(simulation.StepNumber, Is.EqualTo(4));
            Assert.That(simulation.QueuedSeconds, Is.EqualTo(0.06).Within(1e-10));
            simulation.Paused = false;
            Assert.That(Frame(0), Is.Zero);
            Assert.That(simulation.TimeSeconds, Is.EqualTo(0.14).Within(1e-10));
            Assert.That(simulation.QueuedSeconds, Is.EqualTo(0).Within(1e-10));
            Assert.That(phases.Count, Is.EqualTo(14));
            for (int tick = 0; tick < 7; tick++)
            {
                Assert.That(phases[tick * 2], Is.EqualTo($"before:{tick}"));
                Assert.That(phases[tick * 2 + 1], Is.EqualTo($"after:{tick + 1}"));
            }
            Frame(0.01);
            simulation.BeginNewRun();
            Assert.That(simulation.QueuedSeconds, Is.Zero);
            Assert.That(simulation.StepNumber, Is.Zero);
        }

        private ShipKinematics ReplayAt(int fps)
        {
            simulation.BeginNewRun();
            Spawn();
            for (int frame = 0; frame < fps * 6; frame++)
                simulation.AdvanceFrame(1d / fps, tick => ship.Command = tick < 100 ? Forward : tick < 225 ? Yaw :
                    new MovementCommand(Vector3.one, -Vector3.forward, tick >= 275));

            Assert.That(simulation.StepNumber, Is.EqualTo(300));
            TestContext.WriteLine($"{fps} FPS schedule: {simulation.StepNumber} ticks; position {Kinematics.Position:R}; " +
                $"linear {Kinematics.LinearVelocity:R}; angular {Kinematics.AngularVelocity:R}.");
            return Kinematics;
        }

        private ShipKinematics Kinematics => ship.Snapshot.Kinematics;
        private float Speed => Kinematics.LinearVelocity.magnitude;
        private float AngularSpeedDegrees => Kinematics.AngularVelocity.magnitude * Mathf.Rad2Deg;

        private void Spawn(ShipConfiguration configuration = null, Vector3 velocity = default, Quaternion? orientation = null) =>
            ship = simulation.AddShip(configuration ?? DiagnosticShipProfile.Create(), Initial(velocity: velocity, orientation: orientation));

        private static ShipKinematics Initial(Vector3 position = default, Vector3 velocity = default, Quaternion? orientation = null) =>
            new(position, orientation ?? Quaternion.identity, velocity, Vector3.zero);

        private void Tick(MovementCommand command)
        {
            ship.Command = command;
            simulation.AdvanceFrame(Step);
        }

        private void AssertNativeState()
        {
            var body = ship.Body;
            Assert.That(Kinematics.Position, Is.EqualTo(body.position));
            Assert.That(Kinematics.Orientation, Is.EqualTo(body.rotation));
            Assert.That(Kinematics.LinearVelocity, Is.EqualTo(body.linearVelocity));
            Assert.That(Kinematics.AngularVelocity, Is.EqualTo(body.angularVelocity));
        }

        internal static void AssertKinematics(ShipKinematics actual, ShipKinematics expected)
        {
            AssertVector(actual.Position, expected.Position, 0.001f);
            Assert.That(Quaternion.Angle(actual.Orientation, expected.Orientation), Is.LessThanOrEqualTo(0.05f));
            AssertVector(actual.LinearVelocity, expected.LinearVelocity, 0.0001f);
            AssertVector(actual.AngularVelocity, expected.AngularVelocity, 0.0001f);
        }

        private static void AssertVector(Vector3 actual, Vector3 expected, float tolerance) =>
            Assert.That(Vector3.Distance(actual, expected), Is.LessThanOrEqualTo(tolerance), $"Expected {expected:R}, got {actual:R}");

        private StreamWriter StartCsv(string scenario)
        {
            var folder = Path.GetFullPath("TestResults/FS-P0-02");
            Directory.CreateDirectory(folder);
            var writer = new StreamWriter(Path.Combine(folder, $"{scenario}.csv"));
            writer.WriteLine("time_s,step,pos_x_m,pos_y_m,pos_z_m,vel_x_mps,vel_y_mps,vel_z_mps," +
                "angular_x_radps,angular_y_radps,angular_z_radps,accel_x_mps2,accel_y_mps2,accel_z_mps2," +
                "thrust_x,thrust_y,thrust_z,pitch,yaw,roll,brake");
            Record(writer);
            return writer;
        }

        private void Record(StreamWriter writer)
        {
            var command = ship.Command;
            writer.WriteLine(string.Join(",", F(simulation.TimeSeconds), simulation.StepNumber,
                Csv(Kinematics.Position), Csv(Kinematics.LinearVelocity), Csv(Kinematics.AngularVelocity),
                Csv(ship.Acceleration), Csv(command.Translation), Csv(command.Rotation), command.Brake ? 1 : 0));
        }

        private static string Csv(Vector3 value) => string.Join(",", F(value.x), F(value.y), F(value.z));
        private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
