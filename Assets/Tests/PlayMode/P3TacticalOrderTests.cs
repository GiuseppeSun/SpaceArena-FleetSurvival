using System;
using System.Collections.Generic;
using System.Linq;
using FleetSurvival.Combat;
using FleetSurvival.Core;
using FleetSurvival.Movement;
using NUnit.Framework;
using UnityEngine;

namespace FleetSurvival.PlayMode.Tests
{
    public sealed class P3TacticalOrderTests
    {
        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly P3AiRun Ai;
            internal readonly P3ManeuverRun Maneuvers;
            internal readonly List<P3OrderEvent> Events = new();

            internal Battle(bool evasion = true)
            {
                Weapons = new P3WeaponRun(Combat, seed: 41);
                Ai = Weapons.EnableAi(new P3AiDiagnosticRating(), stagger: false);
                Maneuvers = Weapons.EnableManeuvers(41, stagger: false, evasion: evasion);
                Ai.OrderChanged += Events.Add;
            }

            internal ShipMotor Add(Vector3 position, FleetHullClass kind = FleetHullClass.F,
                ShipSide side = ShipSide.Player, bool ai = true, Vector3 velocity = default,
                Quaternion rotation = default, bool armed = false)
            {
                var stock = SurvivalCatalog.Stock;
                var hull = stock.FleetHulls.Ships[(int)kind];
                var pose = new ShipKinematics(position, rotation.Equals(default(Quaternion)) ? Quaternion.identity : rotation,
                    velocity, Vector3.zero);
                var motor = hull.Spawn(Combat, pose, side);
                if (!ai)
                    return motor;
                var battery = Weapons.Attach(motor, kind, armed ? hull.Installations : Array.Empty<HullInstallation>());
                if (armed)
                    foreach (var mount in battery.Mounts)
                        Weapons.Equip(mount, 0, stock.DiagnosticWeapons.Models[(int)mount.Definition.Calibre]);
                Assert.That(Ai.Configure(battery, stock.AiProfiles.DefaultFor(kind)), Is.True);
                return motor;
            }

            internal P3OrderSnapshot Read(ShipMotor motor) => Ai.CaptureOrders(motor.Snapshot.Id).Value;

            internal void Advance(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                    Combat.AdvanceStep();
            }

            internal bool Issue(ShipMotor motor, P3OrderRequest request, P3OrderMode mode = P3OrderMode.Replace) =>
                Ai.IssueOrder(motor.Snapshot.Id, request, mode);

            internal void Destroy(ShipMotor motor) =>
                Assert.That(Combat.QueueP3DiagnosticHit(motor.Snapshot.Id, float.MaxValue, float.MaxValue), Is.True);

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        private sealed class Provider : IP3OrderProvider
        {
            private readonly InstanceId carrier;
            internal P3Order Order;

            internal Provider(InstanceId carrier, long id, in P3OrderRequest request)
            {
                this.carrier = carrier;
                Order = new P3Order(id, default, request, 0);
            }

            public bool TryGetOrder(InstanceId recipient, out P3Order order)
            {
                order = Order;
                return carrier == recipient && Order.Id > 0;
            }
        }

        private static P3OrderRequest Move(Vector3 point) => new(P3OrderKind.MoveTo, point: point);
        private static P3OrderRequest To(P3OrderKind kind, ShipMotor target) => new(kind, target.Snapshot.Id);

        [Test]
        public void C3_QueueOperationsAreAtomicIsolatedAndAvailableOnPause()
        {
            using var battle = new Battle();
            var first = battle.Add(Vector3.zero);
            var second = battle.Add(Vector3.right * 1000);
            var enemy = battle.Add(Vector3.forward * 6000, side: ShipSide.Enemy, ai: false);
            battle.Combat.Movement.Paused = true;
            var pose = first.Snapshot.Kinematics;
            Assert.That(battle.Issue(first, Move(Vector3.forward * 1000), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(first, To(P3OrderKind.AttackTarget, enemy), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(second, To(P3OrderKind.Follow, enemy)), Is.True);
            var original = battle.Read(first);
            Assert.That(original.Active, Is.EqualTo(original.Queue[0]));
            Assert.That(original.Queue.Select(queue => queue.Id).ToArray(), Is.EqualTo(new long[] { 1, 2 }));
            Assert.That(battle.Read(second).Active.Id, Is.EqualTo(3));
            Assert.That(battle.Issue(first, To(P3OrderKind.Protect, enemy)), Is.False);
            Assert.That(battle.Issue(first, Move(new Vector3(0, float.NaN, 0)), P3OrderMode.Append), Is.False);
            Assert.That(battle.Issue(first, Move(Vector3.forward * 25001)), Is.False);
            Assert.That(battle.Issue(first, To(P3OrderKind.Follow, first)), Is.False);
            Assert.That(battle.Read(first).Version, Is.EqualTo(original.Version));
            Assert.That(battle.Read(first).Queue, Is.EqualTo(original.Queue));
            Assert.That(battle.Issue(first, new P3OrderRequest(P3OrderKind.AttackEnemies)), Is.True);
            Assert.That(battle.Read(first).Queue.Single().Id, Is.EqualTo(4));
            Assert.That(battle.Ai.CancelOrders(first.Snapshot.Id), Is.True);
            Assert.That(battle.Read(first).Active.Source, Is.EqualTo(P3OrderSource.Default));
            Assert.That(battle.Read(first).Queue, Is.Empty);
            Assert.That(battle.Read(second).Active.Kind, Is.EqualTo(P3OrderKind.Follow));
            battle.Combat.AdvanceFrame(1);
            Assert.That(battle.Combat.Movement.StepNumber, Is.Zero);
            Assert.That(first.Snapshot.Kinematics.Position, Is.EqualTo(pose.Position));
            Assert.That(battle.Events.Select(item => item.Tick).Distinct().Single(), Is.Zero);
            Assert.That(battle.Events.Take(3).Select(item => item.Kind), Is.EqualTo(new[]
            {
                P3OrderEventKind.Issued, P3OrderEventKind.Appended, P3OrderEventKind.Activated
            }));
            Assert.That(battle.Events.Count(item => item.Kind == P3OrderEventKind.Rejected), Is.EqualTo(4));
        }

        [Test]
        public void C3_AttackTargetCompletesAndSkipsDeadFutureOrdersWithoutAnIntermediateDefault()
        {
            using var battle = new Battle();
            var ship = battle.Add(Vector3.zero);
            var ally = battle.Add(Vector3.right * 1000, ai: false);
            var a = battle.Add(Vector3.forward * 5000, side: ShipSide.Enemy, ai: false);
            var b = battle.Add(Vector3.forward * 5200, side: ShipSide.Enemy, ai: false);
            var c = battle.Add(Vector3.forward * 5400, side: ShipSide.Enemy, ai: false);
            Assert.That(battle.Issue(ship, To(P3OrderKind.AttackTarget, a)), Is.True);
            Assert.That(battle.Issue(ship, To(P3OrderKind.Follow, b), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(ship, To(P3OrderKind.AttackTarget, c), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(ship, To(P3OrderKind.Protect, ally), P3OrderMode.Append), Is.True);
            battle.Destroy(b);
            battle.Destroy(c);
            battle.Advance(10);
            Assert.That(battle.Ai.Capture(ship.Snapshot.Id).Task.Target, Is.EqualTo(a.Snapshot.Id));
            battle.Destroy(a);
            battle.Advance(1);
            Assert.That(battle.Ai.Capture(ship.Snapshot.Id).ForcedAttackTarget.IsValid, Is.False);
            Assert.That(battle.Read(ship).Active.Kind, Is.EqualTo(P3OrderKind.Protect));
            Assert.That(battle.Events.TakeLast(4).Select(item => item.Kind), Is.EqualTo(new[]
            {
                P3OrderEventKind.Completed, P3OrderEventKind.Skipped, P3OrderEventKind.Skipped, P3OrderEventKind.Activated
            }));
            Assert.That(battle.Maneuvers.TryCapture(ship.Snapshot.Id, out var motion), Is.True);
            Assert.That(motion.Order, Is.EqualTo(battle.Read(ship).Active));
            battle.Destroy(ship);
            battle.Advance(1);
            Assert.That(battle.Ai.CaptureOrders(ship.Snapshot.Id), Is.Null);
        }

        [Test]
        public void C3_PermanentAttackKeepsFollowingCommandsWaitingAcrossLossAndReappearanceOfEnemies()
        {
            using var battle = new Battle();
            var ship = battle.Add(Vector3.zero);
            var enemy = battle.Add(Vector3.forward * 1600, side: ShipSide.Enemy, ai: false);
            Assert.That(battle.Issue(ship, new P3OrderRequest(P3OrderKind.AttackEnemies)), Is.True);
            Assert.That(battle.Issue(ship, Move(Vector3.right * 500), P3OrderMode.Append), Is.True);
            battle.Advance(30);
            var active = battle.Read(ship).Active;
            Assert.That(battle.Ai.Capture(ship.Snapshot.Id).Task.Target, Is.EqualTo(enemy.Snapshot.Id));
            battle.Destroy(enemy);
            battle.Advance(50);
            Assert.That(battle.Read(ship).Active, Is.EqualTo(active));
            Assert.That(battle.Read(ship).Queue.Count, Is.EqualTo(2));
            Assert.That(battle.Ai.Capture(ship.Snapshot.Id).Task.Target.IsValid, Is.False);
            int prior = battle.Events.Count;
            var newEnemy = battle.Add(Vector3.back * 1300, side: ShipSide.Enemy, ai: false);
            battle.Advance(30);
            Assert.That(battle.Ai.Capture(ship.Snapshot.Id).Task.Target, Is.EqualTo(newEnemy.Snapshot.Id));
            Assert.That(battle.Events.Count, Is.EqualTo(prior));
        }

        [Test]
        public void C3_MoveToUsesPhysicsRejectsFastFlybyAndCompletesEachStoppedWaypoint()
        {
            using var battle = new Battle(evasion: false);
            var ship = battle.Add(Vector3.zero, velocity: Vector3.forward * 375);
            var points = new[] { Vector3.forward * 35, new Vector3(300, 180, 640), new Vector3(-180, 60, 1100) };
            foreach (var point in points)
                Assert.That(battle.Issue(ship, Move(point), P3OrderMode.Append), Is.True);
            battle.Advance(5);
            Assert.That(battle.Read(ship).Queue.Count, Is.EqualTo(3));
            var previous = ship.Snapshot.Kinematics.Position;
            var completions = new List<(int tick, float error, float speed)>();
            battle.Ai.OrderChanged += fact =>
            {
                if (fact.Kind != P3OrderEventKind.Completed)
                    return;
                var pose = ship.Snapshot.Kinematics;
                completions.Add((fact.Tick, Vector3.Distance(pose.Position, fact.Order.Point), pose.LinearVelocity.magnitude));
            };
            for (int tick = 0; tick < 2200 && battle.Read(ship).Queue.Count > 0; tick++)
            {
                battle.Advance(1);
                var next = ship.Snapshot.Kinematics.Position;
                Assert.That(Vector3.Distance(previous, next), Is.LessThan(15f));
                previous = next;
            }
            Assert.That(completions.Count, Is.EqualTo(3));
            float speedLimit = P3AiRun.ArrivalSpeedFraction * ship.Snapshot.Stats.Motion.Flight.ForwardSpeed;
            foreach (var result in completions)
            {
                TestContext.WriteLine($"C3-MOVE tick={result.tick} error={result.error:F3} speed={result.speed:F3}");
                Assert.That(result.error, Is.LessThanOrEqualTo(P3AiRun.ArrivalRadius));
                Assert.That(result.speed, Is.LessThanOrEqualTo(speedLimit));
            }
            Assert.That(battle.Read(ship).Active.Source, Is.EqualTo(P3OrderSource.Default));
        }

        [Test]
        public void C3_FollowTracksMovingLargeHullUsingOrientedSurfaceGap()
        {
            using var battle = new Battle(evasion: false);
            var ship = battle.Add(Vector3.back * 1305);
            var tracked = battle.Add(Vector3.zero, FleetHullClass.A, ai: false, velocity: Vector3.forward * 25);
            Assert.That(battle.Combat.TryGetAiContact(ship.Snapshot.Id, out var own), Is.True);
            Assert.That(battle.Combat.TryGetAiContact(tracked.Snapshot.Id, out var target), Is.True);
            Assert.That(P3ManeuverOrders.Gap(new P3NavigationHull(own), new P3NavigationHull(target), Vector3.back),
                Is.EqualTo(300).Within(0.01));
            tracked.Command = P3ManeuverFlight.Command(new P3MotionIntent(Vector3.forward * 25), tracked.Snapshot);
            Assert.That(battle.Issue(ship, To(P3OrderKind.Follow, tracked)), Is.True);
            int stable = 0;
            float maximumError = 0, totalError = 0;
            const int sampleTicks = 400;
            battle.Advance(450);
            for (int i = 0; i < sampleTicks; i++)
            {
                battle.Advance(1);
                var result = battle.Read(ship);
                float error = Mathf.Abs(result.SurfaceGap - result.DesiredGap);
                Assert.That(result.DesiredGap, Is.EqualTo(P3ManeuverOrders.SmallGap));
                totalError += error;
                maximumError = Mathf.Max(maximumError, error);
                if (error <= P3ManeuverOrders.SmallGap * P3ManeuverOrders.GapTolerance)
                    stable++;
            }
            float relativeSpeed = (ship.Snapshot.Kinematics.LinearVelocity - tracked.Snapshot.Kinematics.LinearVelocity).magnitude;
            TestContext.WriteLine(FormattableString.Invariant(
                $"C3-FOLLOW stable={stable}/{sampleTicks} meanError={totalError / sampleTicks:F3} maxError={maximumError:F3} relativeSpeed={relativeSpeed:F3}"));
            Assert.That(stable, Is.GreaterThanOrEqualTo(sampleTicks * 0.8f));
            Assert.That(relativeSpeed, Is.LessThan(8));
            Assert.That(battle.Read(ship).Active.Kind, Is.EqualTo(P3OrderKind.Follow));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void C3_IndependentMovementContinuesWhileAutomaticWeaponsCanShoot(bool follow)
        {
            using var battle = new Battle(evasion: false);
            var ship = battle.Add(Vector3.zero, armed: true);
            var enemy = battle.Add(Vector3.forward * 1000, side: ShipSide.Enemy, ai: false);
            var request = follow ? To(P3OrderKind.Follow, enemy) : Move(Vector3.forward * 450);
            Assert.That(battle.Issue(ship, request), Is.True);
            var active = battle.Read(ship).Active;
            battle.Advance(5);
            Assert.That(battle.Read(ship).Active, Is.EqualTo(active));
            var ai = battle.Ai.Capture(ship.Snapshot.Id);
            Assert.That(ai.Task.Target.IsValid, Is.False);
            Assert.That(ai.LocalTargets.Any(local => local.Target == enemy.Snapshot.Id), Is.True);
            Assert.That(battle.Ai.AssignmentCount, Is.Zero);
            Assert.That(battle.Weapons.Flights.Created, Is.GreaterThan(0));
        }

        [Test]
        public void C3_ProtectFiltersTargetsOnTheBoundaryAndReturnsWhenThreatLeaves()
        {
            using var battle = new Battle(evasion: false);
            var protector = battle.Add(new Vector3(-650, 0, 0));
            var anchor = battle.Add(Vector3.zero, ai: false);
            var edge = battle.Add(Vector3.forward * 5000, side: ShipSide.Enemy, ai: false);
            var outside = battle.Add(Vector3.right * 5001, side: ShipSide.Enemy, ai: false);
            Assert.That(battle.Issue(protector, To(P3OrderKind.Protect, anchor)), Is.True);
            battle.Advance(5);
            Assert.That(battle.Ai.Capture(protector.Snapshot.Id).Task.Target, Is.EqualTo(edge.Snapshot.Id));
            edge.Command = new MovementCommand(Vector3.forward, Vector3.zero);
            battle.Advance(5);
            Assert.That(battle.Ai.Capture(protector.Snapshot.Id).Task.Target.IsValid, Is.False);
            Assert.That(battle.Maneuvers.TryCapture(protector.Snapshot.Id, out var motion), Is.True);
            Assert.That(motion.Reason, Is.EqualTo(P3MotionReason.ProtectEscort));
            Assert.That(battle.Read(protector).Active.Target, Is.EqualTo(anchor.Snapshot.Id));
            TestContext.WriteLine($"C3-PROTECT inside=5000 outside={outside.Snapshot.Kinematics.Position.magnitude:F3} " +
                $"released={edge.Snapshot.Kinematics.Position.magnitude:F3} tick={battle.Combat.Movement.StepNumber}");
            battle.Destroy(anchor);
            battle.Advance(1);
            Assert.That(battle.Read(protector).Queue, Is.Empty);
        }

        [Test]
        public void C3_GroupFleetAndDefaultResumeAfterTheIndividualCommandEnds()
        {
            using var battle = new Battle();
            var ship = battle.Add(Vector3.zero);
            var enemy = battle.Add(Vector3.forward * 5000, side: ShipSide.Enemy, ai: false);
            var group = new Provider(ship.Snapshot.Id, 1, new P3OrderRequest(P3OrderKind.AttackEnemies));
            var fleet = new Provider(ship.Snapshot.Id, 1, new P3OrderRequest(P3OrderKind.AttackEnemies));
            battle.Ai.GroupOrders = group;
            battle.Ai.FleetOrders = fleet;
            Assert.That(battle.Issue(ship, To(P3OrderKind.AttackTarget, enemy)), Is.True);
            battle.Advance(5);
            Assert.That(battle.Read(ship).Active.Source, Is.EqualTo(P3OrderSource.Individual));
            battle.Destroy(enemy);
            battle.Advance(1);
            Assert.That(battle.Read(ship).Active.Source, Is.EqualTo(P3OrderSource.Group));
            group.Order = default;
            battle.Advance(5);
            Assert.That(battle.Read(ship).Active.Source, Is.EqualTo(P3OrderSource.Fleet));
            fleet.Order = default;
            battle.Advance(5);
            Assert.That(battle.Read(ship).Active.Id, Is.Zero);
            Assert.That(battle.Read(ship).Active.Source, Is.EqualTo(P3OrderSource.Default));
        }

        [Test]
        public void C3_ProtectAllowsResourceRetreatBeyondItsLeashAndReturnsToEscort()
        {
            using var battle = new Battle(evasion: false);
            var guard = battle.Add(Vector3.back * 4890);
            var anchor = battle.Add(Vector3.zero, ai: false);
            var threat = battle.Add(Vector3.forward * 1500, side: ShipSide.Enemy, ai: false);
            var id = guard.Snapshot.Id;
            Assert.That(battle.Issue(guard, To(P3OrderKind.Protect, anchor)), Is.True);
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(id, 0), Is.True);
            int outsideAt = 0;
            float maxRadius = 0;
            for (int tick = 1; tick <= 200 && outsideAt == 0; tick++)
            {
                battle.Advance(1);
                var radius = guard.Snapshot.Kinematics.Position.magnitude;
                maxRadius = Mathf.Max(maxRadius, radius);
                if (radius > P3AiRun.ProtectRadius)
                    outsideAt = tick;
            }
            Assert.That(outsideAt, Is.GreaterThan(0));
            Assert.That(battle.Ai.Capture(id).Retreating, Is.True);
            var previous = battle.Read(guard).Active;
            battle.Destroy(threat);
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(id, guard.Snapshot.Stats.MaxShield), Is.True);
            int enteredAt = 0, escortAt = 0;
            for (int tick = 1; tick <= 1800 && escortAt == 0; tick++)
            {
                battle.Advance(1);
                var radius = guard.Snapshot.Kinematics.Position.magnitude;
                maxRadius = Mathf.Max(maxRadius, radius);
                if (enteredAt == 0 && radius <= P3AiRun.ProtectRadius)
                    enteredAt = tick;
                var current = battle.Read(guard);
                Assert.That(current.Active, Is.EqualTo(previous));
                if (Mathf.Abs(current.SurfaceGap - P3ManeuverOrders.SmallGap) <= 30f && current.Speed <= 22f)
                    escortAt = tick;
            }
            Assert.That(enteredAt, Is.GreaterThan(0));
            Assert.That(escortAt, Is.GreaterThan(enteredAt));
            TestContext.WriteLine(FormattableString.Invariant(
                $"C3-PROTECT-RETREAT outsideAt={outsideAt} maxRadius={maxRadius:F3} returnTicks={enteredAt} escortTicks={escortAt}"));
        }

        [Test]
        public void C3_RetreatAndManualPreserveQueuesAndDoNotCompleteAContestedMove()
        {
            using var battle = new Battle(evasion: false);
            var ship = battle.Add(Vector3.zero);
            var enemy = battle.Add(Vector3.forward * 4600, side: ShipSide.Enemy, ai: false);
            var carrier = ship.Snapshot.Id;
            Assert.That(battle.Issue(ship, To(P3OrderKind.AttackTarget, enemy)), Is.True);
            battle.Advance(5);
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(carrier, 0), Is.True);
            battle.Advance(5);
            Assert.That(battle.Ai.Capture(carrier).Retreating, Is.True);
            Assert.That(battle.Issue(ship, Move(ship.Snapshot.Kinematics.Position)), Is.True);
            Assert.That(battle.Issue(ship, Move(Vector3.right * 1400), P3OrderMode.Append), Is.True);
            battle.Advance(10);
            Assert.That(battle.Read(ship).Queue.Count, Is.EqualTo(2));
            Assert.That(battle.Read(ship).Suppression, Is.EqualTo(P3OrderSuppression.Evasion));
            Assert.That(battle.Ai.Capture(carrier).SavedTask.Target.IsValid, Is.False);
            Assert.That(battle.Ai.CancelOrders(carrier), Is.True);
            battle.Advance(5);
            Assert.That(battle.Ai.Capture(carrier).Retreating, Is.True);
            Assert.That(battle.Issue(ship, Move(Vector3.right * 1300)), Is.True);
            Assert.That(battle.Ai.SetManualOverride(carrier, true), Is.True);
            ship.Command = new MovementCommand(Vector3.right * 0.3f, Vector3.zero);
            var manual = ship.Command;
            battle.Advance(5);
            Assert.That(battle.Read(ship).Suppression, Is.EqualTo(P3OrderSuppression.Manual));
            Assert.That(ship.Command.Translation, Is.EqualTo(manual.Translation));
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(carrier, ship.Snapshot.Stats.MaxShield), Is.True);
            Assert.That(battle.Ai.SetManualOverride(carrier, false), Is.True);
            battle.Advance(10);
            Assert.That(battle.Ai.Capture(carrier).Retreating, Is.False);
            Assert.That(battle.Read(ship).Suppression, Is.EqualTo(P3OrderSuppression.None));
            Assert.That(battle.Maneuvers.TryCapture(carrier, out var motion), Is.True);
            Assert.That(motion.Order, Is.EqualTo(battle.Read(ship).Active));
            Assert.That(motion.Reason, Is.EqualTo(P3MotionReason.MoveTo));
        }

        [Test]
        public void C3_PhysicsResultsDoNotDependOnFrameBatching()
        {
            Vector3 Run(int fps)
            {
                using var battle = new Battle(evasion: false);
                var ship = battle.Add(Vector3.zero);
                Assert.That(battle.Issue(ship, Move(new Vector3(460, 80, 650))), Is.True);
                for (int i = 0; i < fps * 5; i++)
                    battle.Combat.AdvanceFrame(1d / fps);
                Assert.That(battle.Combat.Movement.StepNumber, Is.EqualTo(250));
                return ship.Snapshot.Kinematics.Position;
            }
            Assert.That(Vector3.Distance(Run(20), Run(120)), Is.LessThan(0.001f));
        }

        [Test]
        public void C3_OrderRemainsActiveWhileC2AvoidsAnOccupiedDestination()
        {
            using var battle = new Battle(evasion: false);
            var ship = battle.Add(Vector3.back * 1200, velocity: Vector3.forward * 220);
            var obstacle = battle.Add(Vector3.zero, FleetHullClass.E, ai: false);
            Assert.That(battle.Issue(ship, Move(Vector3.zero)), Is.True);
            var id = battle.Read(ship).Active;
            bool avoided = false;
            float minimum = float.PositiveInfinity;
            for (int tick = 0; tick < 160; tick++)
            {
                battle.Advance(1);
                battle.Maneuvers.TryCapture(ship.Snapshot.Id, out var motion);
                avoided |= motion.Priority == P3MotionPriority.Navigation && motion.Obstacle == obstacle.Snapshot.Id;
                battle.Combat.TryGetAiContact(ship.Snapshot.Id, out var own);
                battle.Combat.TryGetAiContact(obstacle.Snapshot.Id, out var other);
                var radial = (own.Ship.Kinematics.Position - other.Ship.Kinematics.Position).normalized;
                minimum = Mathf.Min(minimum, P3ManeuverOrders.Gap(new P3NavigationHull(own), new P3NavigationHull(other), radial));
                Assert.That(battle.Read(ship).Active, Is.EqualTo(id));
            }
            Assert.That(avoided, Is.True);
            Assert.That(minimum, Is.GreaterThan(0));
            TestContext.WriteLine($"C3-AVOID minimumProjectedSurfaceGap={minimum:F3} observationTicks=160");
            battle.Destroy(obstacle);
            battle.Advance(700);
            Assert.That(battle.Read(ship).Queue, Is.Empty);
        }

        [Test]
        public void C3_EvasionTakesPriorityAndReturnsToTheSamePointOrder()
        {
            using var battle = new Battle();
            var ship = battle.Add(Vector3.zero, FleetHullClass.U);
            var enemy = battle.Add(new Vector3(700, 0, -3400), FleetHullClass.E, ShipSide.Enemy, ai: false);
            Assert.That(battle.Issue(ship, Move(Vector3.forward * 1200)), Is.True);
            var order = battle.Read(ship).Active;
            P3ManeuverFixture.LaunchGuided(battle.Weapons.Flights, enemy.Snapshot.Id, ship.Snapshot.Id, ShipSide.Enemy,
                new Vector3(-80, 0, -900), FleetSurvival.Ballistics.GuidedFamily.Missile);
            bool evaded = false;
            bool resumed = false;
            for (int tick = 0; tick < 800 && !resumed; tick++)
            {
                battle.Advance(1);
                if (!battle.Maneuvers.TryCapture(ship.Snapshot.Id, out var motion))
                    break;
                evaded |= motion.EvasionActive && motion.Order == order;
                resumed = evaded && motion.Priority == P3MotionPriority.Tactical && motion.Order == order;
            }
            Assert.That(evaded, Is.True);
            Assert.That(resumed, Is.True);
        }

        [Test]
        public void C3_FollowAcceptsStationaryObjectsAndUsesRotatedHullSupports()
        {
            using var battle = new Battle(evasion: false);
            var hull = SurvivalCatalog.Stock.FleetHulls.Ships[(int)FleetHullClass.A];
            var pose = new ShipKinematics(Vector3.zero, Quaternion.Euler(0, 90, 0), Vector3.zero, Vector3.zero);
            var station = battle.Combat.AddShip(hull.Configuration, pose, ShipSide.Player, stationaryBox: hull.Flight.Size);
            var large = battle.Add(Vector3.back * 1350, FleetHullClass.O);
            Assert.That(battle.Issue(large, To(P3OrderKind.Follow, station)), Is.True);
            Assert.That(battle.Combat.TryGetAiContact(station.Snapshot.Id, out var rotated), Is.True);
            var projected = new P3NavigationHull(rotated).Support(Vector3.back);
            Assert.That(projected, Is.EqualTo(hull.Flight.Size.x * 0.5f).Within(0.1));
            Assert.That(projected, Is.LessThan(hull.Flight.Size.z * 0.5f - 10));
            battle.Advance(10);
            Assert.That(battle.Read(large).DesiredGap, Is.EqualTo(P3ManeuverOrders.LargeGap));
            battle.Destroy(station);
            battle.Advance(1);
            Assert.That(battle.Read(large).Active.Source, Is.EqualTo(P3OrderSource.Default));
        }

        [Test]
        public void C3_InvalidTargetAdvancesWhileManualControlKeepsTheMotor()
        {
            using var battle = new Battle();
            var own = battle.Add(Vector3.zero);
            var enemy = battle.Add(Vector3.forward * 4000, side: ShipSide.Enemy, ai: false);
            Assert.That(battle.Issue(own, To(P3OrderKind.AttackTarget, enemy)), Is.True);
            Assert.That(battle.Issue(own, Move(Vector3.zero), P3OrderMode.Append), Is.True);
            Assert.That(battle.Ai.SetManualOverride(own.Snapshot.Id, true), Is.True);
            battle.Destroy(enemy);
            battle.Advance(10);
            Assert.That(battle.Read(own).Active.Kind, Is.EqualTo(P3OrderKind.MoveTo));
            Assert.That(battle.Read(own).Suppression, Is.EqualTo(P3OrderSuppression.Manual));
            Assert.That(battle.Ai.SetManualOverride(own.Snapshot.Id, false), Is.True);
            battle.Advance(10);
            Assert.That(battle.Read(own).Active.Source, Is.EqualTo(P3OrderSource.Default));
        }
    }
}
