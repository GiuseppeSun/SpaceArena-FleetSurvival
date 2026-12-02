using System.Collections;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using FleetSurvival.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace FleetSurvival.Tests
{
    public sealed class FleetHullPhysicsTests
    {
        private static readonly object[] Reference =
        {
            new object[] { "Wasp", "F", 10f, 6f, 3f, 600f, 180f, 120f, 4f, 1.5f, 0.15f, 10f, .5f, .4f, 1.5f, 3 },
            new object[] { "Ural", "D", 20f, 10f, 5f, 350f, 105f, 70f, 6f, 2.5f, .25f, 50f, .5f, .4f, 1.5f, 4 },
            new object[] { "Mercury", "C", 50f, 25f, 12f, 220f, 66f, 44f, 8f, 4f, .4f, 250f, .5f, .4f, 1.3f, 5 },
            new object[] { "Broiler", "U", 150f, 60f, 35f, 150f, 75f, 45f, 12f, 8f, .8f, 2000f, .7f, .5f, 1.2f, 6 },
            new object[] { "Kurdyches", "O", 500f, 180f, 100f, 110f, 77f, 55f, 18f, 15f, 1.5f, 50000f, 1f, .75f, 1f, 8 },
            new object[] { "Viser", "E", 700f, 250f, 150f, 75f, 52.5f, 37.5f, 24f, 22f, 2.5f, 150000f, 1f, .75f, 1f, 10 },
            new object[] { "Gautam", "A", 2000f, 800f, 400f, 55f, 38.5f, 27.5f, 35f, 40f, 4f, 2000000f, 1f, .75f, 1f, 12 }
        };

        private static FleetHullCatalog Catalog => SurvivalCatalog.Stock.FleetHulls;
        private static FleetHull Hull(string name) => Catalog.Get(new DefinitionId("hull.p3." + name.ToLowerInvariant()));
        private static ShipKinematics Pose(Vector3 position = default, Vector3 velocity = default,
            Quaternion? rotation = null) => new(position, rotation ?? Quaternion.identity, velocity, Vector3.zero);

        [TestCaseSource(nameof(Reference))]
        public void B2_T01_T02_T03_T13_CatalogInstanceColliderAndGrid(string name, string hullClass,
            float length, float width, float height, float forward, float lateral, float reverse, float t90,
            float turn, float rise, float tonnes, float lateralRatio, float reverseRatio, float brakeRatio, int grid)
        {
            var hull = Hull(name);
            var expectedSize = new Vector3(width, height, length);
            var flight = hull.Flight;
            Assert.That(hull.Configuration.Hull.DisplayName, Is.EqualTo(name));
            Assert.That(hull.Class.ToString(), Is.EqualTo(hullClass));
            Assert.That(flight.Size, Is.EqualTo(expectedSize));
            Assert.That(new[] { flight.ForwardSpeed, flight.LateralSpeed, flight.ReverseSpeed,
                flight.TimeToNinetyPercent, flight.TurnTime, flight.AngularRiseTime, flight.DesignMassKilograms,
                flight.LateralRatio, flight.ReverseRatio, flight.BrakeRatio }, Is.EqualTo(
                new[] { forward, lateral, reverse, t90, turn, rise, tonnes * 1000, lateralRatio, reverseRatio, brakeRatio }));
            Assert.That(hull.Grid, Is.EqualTo(new Vector2Int(grid, grid)));

            using var run = new CombatRun();
            var ship = hull.Spawn(run, Pose());
            var second = hull.Spawn(run, Pose(Vector3.right * (width + 20)));
            Assert.That(ship.Snapshot.Configuration, Is.SameAs(hull.Configuration));
            Assert.That(ship.Snapshot.Id, Is.Not.EqualTo(second.Snapshot.Id));
            Assert.That(ship.Body.isKinematic || ship.Stationary, Is.False);
            Assert.That(ship.Body.GetComponents<Collider>(), Has.Length.EqualTo(1));
            Assert.That(ship.HullCollider, Is.TypeOf<BoxCollider>());
            Assert.That(ship.BroadphaseBounds.size, Is.EqualTo(expectedSize));
            Assert.That(ship.Body.mass, Is.EqualTo(Mathf.Sqrt(tonnes * 1000f) * 100f).Within(.01f).Percent);
            TestContext.WriteLine($"{name}: collider {length}x{width}x{height} m, mass {ship.Body.mass:F2} kg.");
        }

        [TestCaseSource(nameof(Reference))]
        public void B2_T04_T05_T06_T07_T08_T09_T10_T11_MeasuredMotion(string name, string hullClass,
            float length, float width, float height, float forward, float lateral, float reverse, float t90,
            float turn, float rise, float tonnes, float lateralRatio, float reverseRatio, float brakeRatio, int grid)
        {
            using var run = new CombatRun();
            var hull = Hull(name);
            var lead = hull.Spawn(run, Pose());
            var side = hull.Spawn(run, Pose(Vector3.up * 10000));
            var back = hull.Spawn(run, Pose(Vector3.up * 20000));
            var yaw = hull.Spawn(run, Pose(Vector3.up * 30000));
            var flip = hull.Spawn(run, Pose(Vector3.up * 40000));
            var diagonal = hull.Spawn(run, Pose(Vector3.up * 50000));
            var twist = hull.Spawn(run, Pose(Vector3.up * 60000));
            var brakingDirection = new Vector3(lateral, -lateral * 0.2f, forward * .4f).normalized;
            var brake = hull.Spawn(run, Pose(Vector3.down * 10000, brakingDirection * lateral * 0.5f));
            var goal = new Quaternion(0, 1, 0, 0);

            lead.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            side.Command = new MovementCommand(Vector3.right, Vector3.zero);
            back.Command = new MovementCommand(Vector3.back, Vector3.zero);
            yaw.Command = new MovementCommand(Vector3.zero, Vector3.up);
            flip.Command = new MovementCommand(Vector3.zero, Vector3.zero, heading: goal);
            diagonal.Command = new MovementCommand(Vector3.one, Vector3.zero);
            twist.Command = new MovementCommand(new Vector3(1, 0, 1), Vector3.up);
            brake.Command = new MovementCommand(Vector3.forward, Vector3.zero, brake: true);
            run.AdvanceStep();
            float acceleration = lead.Acceleration.z;
            float measuredLateralRatio = side.Acceleration.x / acceleration;
            float measuredReverseRatio = -back.Acceleration.z / acceleration;
            float measuredBrakeRatio = -Vector3.Dot(brake.Acceleration, brakingDirection) / acceleration;
            Assert.That(measuredLateralRatio, Is.EqualTo(lateralRatio).Within(.01f));
            Assert.That(measuredReverseRatio, Is.EqualTo(reverseRatio).Within(.01f));
            Assert.That(measuredBrakeRatio, Is.EqualTo(brakeRatio).Within(.01f));

            double measuredT90 = 0, measuredT180 = 0, measuredRise = 0;
            float maximumRate = Mathf.PI / (turn - rise), maxDiagonal = 0;
            int samples = Mathf.CeilToInt(Mathf.Max(t90, turn) * 1.35f / MovementSimulation.FixedStep);
            for (int step = 1; step <= samples; step++)
            {
                double time = run.Movement.TimeSeconds;
                if (measuredT90 == 0 && lead.Body.linearVelocity.z >= forward * 0.9f)
                    measuredT90 = time;
                if (measuredT180 == 0 && Quaternion.Angle(goal, flip.Body.rotation) < .05f &&
                    flip.Body.angularVelocity.magnitude < .0001f)
                    measuredT180 = time;
                if (measuredRise == 0 && yaw.Body.angularVelocity.y >= maximumRate * .9999f)
                    measuredRise = time;
                maxDiagonal = Mathf.Max(maxDiagonal, Envelope(diagonal, forward, lateral, reverse));
                maxDiagonal = Mathf.Max(maxDiagonal, Envelope(twist, forward, lateral, reverse));
                Assert.That(Vector3.Dot(brake.Body.linearVelocity, brakingDirection), Is.GreaterThanOrEqualTo(-.0001f));
                Assert.That(Vector3.Cross(brake.Body.linearVelocity, brakingDirection).magnitude, Is.LessThan(.0001f));
                if (step < samples)
                    run.AdvanceStep();
            }

            TestContext.WriteLine($"{name}: speeds {lead.Body.linearVelocity.z:F4}/{side.Body.linearVelocity.x:F4}/" +
                $"{-back.Body.linearVelocity.z:F4}; times {measuredT90:F2}/{measuredT180:F2}/{measuredRise:F2}; " +
                $"ratios {measuredLateralRatio:F4}/{measuredReverseRatio:F4}/{measuredBrakeRatio:F4}; diagonal {maxDiagonal:F6}.");
            Assert.That(lead.Body.linearVelocity.z, Is.EqualTo(forward).Within(1).Percent);
            Assert.That(side.Body.linearVelocity.x, Is.EqualTo(lateral).Within(1).Percent);
            Assert.That(-back.Body.linearVelocity.z, Is.EqualTo(reverse).Within(1).Percent);
            Assert.That(measuredT90, Is.EqualTo(t90).Within(5).Percent);
            Assert.That(measuredT180, Is.EqualTo(turn).Within(5).Percent);
            // Rise times shorter than one second may land between 20 ms samples.
            float sampledRiseTarget = Mathf.Ceil(rise / MovementSimulation.FixedStep - 1e-4f) * MovementSimulation.FixedStep;
            Assert.That(measuredRise, Is.EqualTo(sampledRiseTarget).Within(5).Percent);
            Assert.That(maxDiagonal, Is.InRange(.99f, 1.00001f));
            Assert.That(brake.Body.linearVelocity.magnitude, Is.LessThan(.0001f));
            Assert.That(Quaternion.Angle(brake.Body.rotation, Quaternion.identity), Is.LessThan(.05f));
        }

        private static float Envelope(ShipMotor ship, float forward, float lateral, float reverse)
        {
            var local = Quaternion.Inverse(ship.Body.rotation) * ship.Body.linearVelocity;
            return new Vector3(local.x / lateral, local.y / lateral, local.z / (local.z < 0 ? reverse : forward)).magnitude;
        }

        [TestCase("Wasp", "S", "", 1)]
        [TestCase("Ural", "MM", "", 2)]
        [TestCase("Mercury", "MM", "M", 3)]
        [TestCase("Broiler", "MMM", "M M", 5)]
        [TestCase("Kurdyches", "MMMMMMM", "L L L", 13)]
        [TestCase("Viser", "", "L L L L L L L L M", 17)]
        [TestCase("Gautam", "LLLLLL", "XL XL XL", 15)]
        public void B2_T12_InstallationMap(string name, string gimbals, string turrets, int barrels)
        {
            var hull = Hull(name);
            var mounts = hull.Installations;
            Assert.That(string.Concat(mounts.Where(m => m.Kind == InstallationKind.Gimbal).Select(m => m.Calibre)),
                Is.EqualTo(gimbals));
            Assert.That(string.Join(" ", mounts.Where(m => m.Kind == InstallationKind.Turret).Select(m => m.Calibre)),
                Is.EqualTo(turrets));
            Assert.That(mounts.Sum(m => m.Barrels), Is.EqualTo(barrels));
            var half = hull.Flight.Size * .5f;
            foreach (var m in mounts)
            {
                string id = m.Id.Value;
                bool turret = m.Kind == InstallationKind.Turret;
                var forward = m.Orientation * Vector3.forward;
                var up = m.Orientation * Vector3.up;
                float speed = turret
                    ? m.Calibre switch { InstallationCalibre.M => 60, InstallationCalibre.L => 30, _ => 10 }
                    : m.Calibre switch { InstallationCalibre.S => 180, InstallationCalibre.M => 120, _ => 60 };
                Assert.That(m.DegreesPerSecond, Is.EqualTo(speed));
                Assert.That(m.ConeHalfAngle, Is.EqualTo(turret ? 0 : 30));
                Assert.That(m.AzimuthLimit, Is.EqualTo(turret ? 180 : 0));
                Assert.That(m.MinimumElevation, Is.EqualTo(turret ? -20 : 0));
                Assert.That(m.MaximumElevation, Is.EqualTo(turret ? 70 : 0));
                Assert.That(m.Barrels, Is.EqualTo(turret ? (int)m.Calibre : 1));

                if (!turret && (id.StartsWith("port.") || id.StartsWith("starboard.")))
                {
                    float sign = id.StartsWith("port.") ? -1 : 1;
                    Assert.That(m.Position.x, Is.EqualTo(sign * half.x));
                    Assert.That(Vector3.Dot(forward, sign * Vector3.right), Is.GreaterThan(.9999f));
                }
                else
                {
                    bool aft = id == "aft";
                    Assert.That(Vector3.Dot(forward, aft ? Vector3.back : Vector3.forward), Is.GreaterThan(.9999f));
                    if (!turret)
                        Assert.That(m.Position.z, Is.EqualTo(aft ? -half.z : half.z));
                }

                if (turret)
                {
                    bool ventral = id == "ventral";
                    Assert.That(m.Position.y, Is.EqualTo(ventral ? -half.y : half.y));
                    Assert.That(Vector3.Dot(up, ventral ? Vector3.down : Vector3.up), Is.GreaterThan(.9999f));
                    if (id.StartsWith("nose."))
                        Assert.That(m.Position.z, Is.GreaterThan(half.z * .75f));
                    if (id.EndsWith(".port") || id.Contains(".port."))
                        Assert.That(m.Position.x, Is.LessThan(0));
                    if (id.EndsWith(".starboard") || id.Contains(".starboard."))
                        Assert.That(m.Position.x, Is.GreaterThan(0));
                    if (id == "aft")
                        Assert.That(m.Position.z, Is.LessThan(-half.z * .75f));
                }
            }

            if (name == "Broiler")
                Assert.That(mounts.Count(m => m.Position.y < 0), Is.EqualTo(1));
            if (name is "Kurdyches" or "Gautam")
                foreach (float sign in new[] { -1f, 1f })
                    Assert.That(mounts.Count(m => m.Position.x == sign * half.x), Is.EqualTo(3));
            if (name == "Viser")
            {
                Assert.That(mounts.Count(m => m.Id.Value.StartsWith("nose.")), Is.EqualTo(2));
                foreach (string side in new[] { "port", "starboard" })
                    Assert.That(mounts.Count(m => m.Id.Value.StartsWith("dorsal." + side + ".")), Is.EqualTo(3));
            }
        }

        [TestCase("Wasp", "Broiler")]
        [TestCase("Broiler", "Gautam")]
        [TestCase("Wasp", "Gautam")]
        public void B2_T14_T15_ContactPreservesHPAndIsBounded(string light, string heavy)
        {
            using var run = new CombatRun();
            var a = Hull(light);
            var b = Hull(heavy);
            var first = a.Spawn(run, Pose(Vector3.back * (a.Flight.Size.z * .5f + 32),
                Vector3.forward * a.Flight.ForwardSpeed * .85f));
            var second = b.Spawn(run, Pose(Vector3.forward * (b.Flight.Size.z * .5f + 32),
                Vector3.back * b.Flight.ForwardSpeed * .85f, new Quaternion(0, 1, 0, 0)), ShipSide.Enemy);
            float smallestHeight = Mathf.Min(a.Flight.Size.y, b.Flight.Size.y);
            int contacts = 0, damage = 0;
            float deepest = 0, fastest = 0;
            float maxSpeed = first.Body.linearVelocity.magnitude + second.Body.linearVelocity.magnitude;
            run.Movement.ContactStarted += _ => contacts++;
            run.Damaged += _ => damage++;
            for (int i = 0; i < 250; i++)
            {
                run.AdvanceStep();
                foreach (var ship in new[] { first, second })
                {
                    var pose = ship.Snapshot.Kinematics;
                    Assert.That(float.IsFinite(pose.Position.sqrMagnitude) &&
                        float.IsFinite(pose.Orientation.x + pose.Orientation.y + pose.Orientation.z + pose.Orientation.w) &&
                        float.IsFinite(pose.LinearVelocity.sqrMagnitude) && float.IsFinite(pose.AngularVelocity.sqrMagnitude),
                        Is.True);
                    fastest = Mathf.Max(fastest, pose.LinearVelocity.magnitude);
                }
                var f = first.Body;
                var s = second.Body;
                if (Physics.ComputePenetration(first.HullCollider, f.position, f.rotation, second.HullCollider,
                    s.position, s.rotation, out _, out float depth))
                    deepest = Mathf.Max(deepest, depth);
            }
            TestContext.WriteLine($"{light}/{heavy}: {contacts} contacts, {damage} damage events, peak depth {deepest:F4} m, " +
                $"peak speed {fastest:F4} m/s; final speeds {first.Body.linearVelocity.magnitude:F4}/" +
                $"{second.Body.linearVelocity.magnitude:F4} m/s.");
            Assert.That(contacts, Is.Positive);
            Assert.That(damage, Is.Zero);
            Assert.That(first.Snapshot.Resources.Hull, Is.EqualTo(first.Snapshot.Stats.MaxHull));
            Assert.That(second.Snapshot.Resources.Hull, Is.EqualTo(second.Snapshot.Stats.MaxHull));
            Assert.That(deepest, Is.LessThanOrEqualTo(smallestHeight * .05f));
            Assert.That(fastest, Is.LessThanOrEqualTo(maxSpeed * 1.05f));
        }

        [Test]
        public void B2_T16_BroadphaseAndExactOrientedGeometry()
        {
            using var run = new CombatRun();
            var wasp = Hull("Wasp");
            var ural = Hull("Ural");
            var rotation = Quaternion.Euler(0, 45, 0);
            float extent = (ural.Flight.Size.x + ural.Flight.Size.z) / (2 * Mathf.Sqrt(2));
            float x = 250 + wasp.Flight.Size.x * .5f + extent;
            // Put the support vertex opposite the wasp's vertical face.
            float z = (ural.Flight.Size.z - ural.Flight.Size.x) / (2 * Mathf.Sqrt(2));
            var first = wasp.Spawn(run, Pose());
            var second = ural.Spawn(run, Pose(new Vector3(x, 0, z), rotation: rotation));

            Assert.That(second.BroadphaseBounds.extents.x, Is.EqualTo(extent).Within(.001f));
            float distance = HullSeparation.Between((BoxCollider)first.HullCollider, (BoxCollider)second.HullCollider);
            Assert.That(distance, Is.EqualTo(250f).Within(.001f));
            var emptyCorner = second.BroadphaseBounds.center +
                new Vector3(extent * .9f, 15f, -extent * .9f);
            var ray = new Ray(emptyCorner, Vector3.down);
            Assert.That(second.BroadphaseBounds.IntersectRay(ray), Is.True);
            Assert.That(second.HullCollider.Raycast(ray, out _, 30), Is.False);
            var buffer = new Collider[4];
            Assert.That(run.Movement.IsSpawnFree(second.Body.position, rotation, ural.Configuration.Hull.Motion, buffer), Is.False);
            Assert.That(run.Movement.IsSpawnFree(Vector3.up * 20, Quaternion.identity, wasp.Configuration.Hull.Motion, buffer), Is.True);
        }

        [Test]
        public void B2_T17_T18_SurvivalB04AndSeparateBase()
        {
            Assert.That(Catalog.Ships, Has.Count.EqualTo(7));
            var geometry = Catalog.Base;
            Assert.That(geometry.Grid, Is.EqualTo(new Vector2Int(16, 16)));
            Assert.That(Catalog.Ships.Any(hull => hull.Configuration.Hull.Id == geometry.Id), Is.False);
            Assert.That(geometry.ProvisionalInstallations, Is.EqualTo(new[]
            {
                new BaseInstallationPlan(InstallationCalibre.XL, 3, 3),
                new BaseInstallationPlan(InstallationCalibre.L, 4, 2)
            }));
            Assert.That(geometry.ProvisionalInstallations.Sum(p => p.BarrelsPerInstallation * p.Count), Is.EqualTo(17));

            using var survival = new MixedRun(MixedLane.Survival, survivalSeed: 41);
            Assert.That(survival.Participants.Any(ship => ship?.Stationary == true), Is.True);
            Assert.That(survival.StartBattle(), Is.True);
            var b04Options = FleetLoadOptions.FromArguments(new[] { "-fleet-b04", "-fleet-seed", "41" }, false, true);
            using var b04 = new MixedRun(MixedLane.Autonomous, b04Options.Profile);
            for (int tick = 0; tick < 25; tick++)
            {
                survival.Combat.AdvanceStep();
                b04.Combat.AdvanceStep();
            }
            Assert.That(survival.Combat.Movement.StepNumber, Is.EqualTo(25));
            Assert.That(b04.Combat.Movement.StepNumber, Is.EqualTo(25));
            Assert.That(b04.LiveShips, Is.EqualTo(200));
        }

        [UnityTest]
        public IEnumerator B2_DiagnosticSelectsAndPilotsTheVisibleFleet()
        {
            var input = new InputTestFixture();
            input.Setup();
            var root = new GameObject("B2 diagnostic test");
            try
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var arena = root.AddComponent<FleetHullArena>();
                arena.Initialize(null);
                var observer = root.GetComponentInChildren<ObserverCamera>();
                Assert.That(arena.ShipCount, Is.EqualTo(7));
                Assert.That(observer.Selected.Identifier, Is.EqualTo("Wasp"));
                Assert.That(observer.GetComponent<Camera>().orthographic, Is.True);

                var wasp = observer.Selected.transform;
                var start = wasp.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.I));
                yield return new WaitForSecondsRealtime(.12f);
                Assert.That(wasp.position.z, Is.GreaterThan(start.z));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Tab));
                yield return null;
                yield return null;
                Assert.That(observer.Selected.Identifier, Is.EqualTo("Ural"));
                Assert.That(observer.IsFollowing, Is.True);
                Assert.That(observer.GetComponent<Camera>().orthographic, Is.False);

                var ural = observer.Selected.transform;
                var rotation = ural.rotation;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.H));
                yield return new WaitForSecondsRealtime(.20f);
                Assert.That(Quaternion.Angle(rotation, ural.rotation), Is.GreaterThan(1f));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape, Key.Space));
                yield return null;
                yield return null;
                Assert.That(observer.GetComponent<Camera>().orthographic, Is.True);
                rotation = ural.rotation;
                yield return new WaitForSecondsRealtime(.10f);
                Assert.That(ural.rotation, Is.EqualTo(rotation));
            }
            finally
            {
                Object.Destroy(root);
                input.TearDown();
            }
            yield return null;
        }
    }
}
