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
    public sealed class P3FleetGroupsTests
    {
        private static readonly DefinitionId Interceptor = new("wasp.interceptor");
        private static readonly DefinitionId Escort = new("wasp.escort");
        private static readonly Vector3 Destination = new(0, 0, 9000);
        private static P3OrderRequest Move(Vector3 position) => new(P3OrderKind.MoveTo, point: position);
        private static P3OrderRequest Target(P3OrderKind kind, ShipMotor motor) => new(kind, Id(motor));
        private static P3OrderRequest Attack => new(P3OrderKind.AttackEnemies);
        private static InstanceId Id(ShipMotor motor) => motor.Snapshot.Id;

        private sealed class Battle : IDisposable
        {
            internal readonly CombatRun Combat = new();
            internal readonly P3WeaponRun Weapons;
            internal readonly P3AiRun Ai;
            internal readonly P3ManeuverRun Maneuvers;
            internal readonly P3FleetGroups Groups;
            internal readonly List<P3FleetEvent> Events = new();

            internal Battle(bool evasion = true)
            {
                Weapons = new P3WeaponRun(Combat, seed: 41);
                Ai = Weapons.EnableAi(new P3AiDiagnosticRating(), stagger: false);
                Maneuvers = Weapons.EnableManeuvers(41, stagger: false, evasion: evasion);
                Groups = Ai.EnableFleetGroups();
                Groups.Changed += Events.Add;
            }

            internal ShipMotor Add(Vector3 position, FleetHullClass kind = FleetHullClass.F,
                ShipSide side = ShipSide.Player, bool controllable = true, Vector3 velocity = default,
                Quaternion rotation = default, bool armed = false)
            {
                var stock = SurvivalCatalog.Stock;
                var hull = stock.FleetHulls.Ships[(int)kind];
                var pose = new ShipKinematics(position, rotation.Equals(default(Quaternion)) ? Quaternion.identity : rotation,
                    velocity, Vector3.zero);
                var motor = hull.Spawn(Combat, pose, side);
                if (!controllable)
                    return motor;
                var battery = Weapons.Attach(motor, kind, armed ? hull.Installations : Array.Empty<HullInstallation>());
                if (armed)
                    foreach (var mount in battery.Mounts)
                        Weapons.Equip(mount, 0, stock.DiagnosticWeapons.Models[(int)mount.Definition.Calibre]);
                Assert.That(Ai.Configure(battery, stock.AiProfiles.DefaultFor(kind)), Is.True);
                return motor;
            }

            internal P3GroupId Group(params ShipMotor[] ships)
            {
                var group = Groups.Create(ShipSide.Player, "Group", Color.cyan);
                foreach (var ship in ships)
                    Assert.That(Groups.Add(group, Id(ship)), Is.True);
                return group;
            }

            internal P3GroupSnapshot Read(P3GroupId group) => Groups.Capture(group);
            internal P3Order Active(ShipMotor ship) => Ai.CaptureOrders(Id(ship)).Value.Active;
            internal P3SlotSnapshot Slot(P3GroupId group, ShipMotor ship) =>
                Read(group).Slots.Single(slot => slot.Carrier == Id(ship));
            internal bool Issue(P3GroupId group, P3OrderRequest request, P3OrderMode mode = P3OrderMode.Replace) =>
                Groups.IssueGroup(group, request, mode);
            internal bool Individual(ShipMotor ship, P3OrderRequest request) =>
                Ai.IssueOrder(Id(ship), request, P3OrderMode.Replace);

            internal void Advance(int ticks = 1)
            {
                bool paused = Combat.Movement.Paused;
                Combat.Movement.Paused = false;
                for (int i = 0; i < ticks; i++)
                    Combat.AdvanceStep();
                Combat.Movement.Paused = paused;
            }

            internal void Kill(ShipMotor ship)
            {
                Assert.That(Combat.QueueP3DiagnosticHit(Id(ship), float.MaxValue, float.MaxValue), Is.True);
                Advance();
                Assert.That(ship.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Destroyed));
            }

            public void Dispose()
            {
                Weapons.Dispose();
                Combat.Dispose();
            }
        }

        [Test]
        public void C4_T01_T07_T14_T16_T18_MetadataMembershipAndDisbandOnPause()
        {
            using var battle = new Battle();
            var one = battle.Add(Vector3.zero);
            var two = battle.Add(Vector3.right * 1300);
            battle.Combat.Movement.Paused = true;
            var first = battle.Group(one, two);
            var second = battle.Group();
            Assert.That(second.Value, Is.GreaterThan(first.Value));
            Assert.That(battle.Groups.SetMetadata(first, "Первая линия", Color.magenta), Is.True);
            Assert.That(battle.Read(first).Name, Is.EqualTo("Первая линия"));
            Assert.That(battle.Read(first).Color, Is.EqualTo(Color.magenta));
            Assert.That(battle.Read(second).Color, Is.EqualTo(Color.cyan));
            Assert.That(battle.Read(second).Slots, Is.Empty);
            Assert.That(battle.Issue(first, Move(Destination)), Is.True);
            Assert.That(battle.Read(second).Orders, Is.Empty);
            Assert.That(battle.Individual(one, Attack), Is.True);
            Assert.That(battle.Groups.Remove(first, Id(two)), Is.True);
            Assert.That(battle.Groups.GroupOf(Id(two)).IsValid, Is.False);
            Assert.That(battle.Groups.Disband(first), Is.True);
            Assert.That(battle.Read(first), Is.Null);
            Assert.That(battle.Group().Value, Is.GreaterThan(second.Value));
            Assert.That(battle.Active(one).Source, Is.EqualTo(P3OrderSource.Individual));
            Assert.That(one.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Alive));
            Assert.That(one.Snapshot.Kinematics.Position, Is.EqualTo(Vector3.zero));
            battle.Combat.AdvanceFrame(1);
            Assert.That(battle.Combat.Movement.StepNumber, Is.Zero);
        }

        [Test]
        public void C4_T08_T13_TransferValidatesBeforeChangingEitherGroup()
        {
            using var battle = new Battle();
            var one = battle.Add(Vector3.zero);
            var hostile = battle.Add(Vector3.right * 900, side: ShipSide.Enemy);
            var uncommandable = battle.Add(Vector3.right * 1400, controllable: false);
            var dead = battle.Add(Vector3.right * 1700);
            var first = battle.Group(one);
            var second = battle.Group();
            var enemy = battle.Groups.Create(ShipSide.Enemy, "Enemy", Color.red);
            var slot = battle.Slot(first, one);
            battle.Combat.ProtectedBase = Id(uncommandable);
            battle.Kill(dead);
            Assert.That(battle.Groups.Add(second, Id(one)), Is.False);
            Assert.That(battle.Groups.Transfer(enemy, Id(one)), Is.False);
            Assert.That(battle.Groups.Add(second, Id(hostile)), Is.False);
            Assert.That(battle.Groups.Add(second, Id(dead)), Is.False);
            Assert.That(battle.Groups.Add(second, Id(uncommandable)), Is.False);
            Assert.That(battle.Slot(first, one).Id, Is.EqualTo(slot.Id));
            Assert.That(battle.Groups.Transfer(second, Id(one)), Is.True);
            Assert.That(battle.Groups.GroupOf(Id(one)), Is.EqualTo(second));
            Assert.That(battle.Read(first).Slots, Is.Empty);
            Assert.That(battle.Read(second).Flagship, Is.EqualTo(Id(one)));
            battle.Advance();
            Assert.That(battle.Events.Count(e => e.Kind == P3FleetEventKind.MemberTransferred), Is.EqualTo(1));
        }

        [Test]
        public void C4_T19_T29_FlagshipsUseClassThenStableIdWhenVacant()
        {
            using var battle = new Battle();
            var initial = battle.Add(Vector3.zero);
            var firstLarge = battle.Add(Vector3.right * 1400, FleetHullClass.U);
            var secondLarge = battle.Add(Vector3.left * 1400, FleetHullClass.U);
            var middle = battle.Add(Vector3.up * 1000, FleetHullClass.C);
            var outside = battle.Add(Vector3.forward * 1900, FleetHullClass.A);
            var group = battle.Group(initial, secondLarge, firstLarge, middle);
            var other = battle.Group(outside);
            Assert.That(battle.Read(group).Flagship, Is.EqualTo(Id(initial)));
            Assert.That(battle.Groups.AssignFlagship(group, Id(outside)), Is.False);
            Assert.That(battle.Groups.AssignFlagship(group, Id(middle)), Is.True);
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            var order = battle.Read(group).Orders.Single();
            battle.Kill(middle);
            Assert.That(battle.Groups.AssignFlagship(group, Id(middle)), Is.False);
            Assert.That(battle.Read(group).Flagship, Is.EqualTo(Id(firstLarge)));
            Assert.That(battle.Groups.Remove(group, Id(firstLarge)), Is.True);
            Assert.That(battle.Read(group).Flagship, Is.EqualTo(Id(secondLarge)));
            Assert.That(battle.Groups.Transfer(other, Id(secondLarge)), Is.True);
            Assert.That(battle.Read(group).Flagship, Is.EqualTo(Id(initial)));
            Assert.That(battle.Read(group).Orders.Single().Id, Is.EqualTo(order.Id));
        }

        [Test]
        public void C4_T30_T37_IndividualAndManualDutiesTransferAndRestoreCommand()
        {
            using var battle = new Battle();
            var flag = battle.Add(Vector3.zero, FleetHullClass.U);
            var large = battle.Add(Vector3.right * 1500, FleetHullClass.D);
            var small = battle.Add(Vector3.left * 1500);
            var group = battle.Group(flag, large, small);
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            Assert.That(battle.Individual(large, Attack), Is.True);
            Assert.That(battle.Individual(flag, Attack), Is.True);
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(small)));
            Assert.That(battle.Ai.SetManualOverride(Id(small), true), Is.True);
            Assert.That(battle.Read(group).Leader.IsValid, Is.False);
            Assert.That(battle.Issue(group, Attack), Is.True);
            Assert.That(battle.Ai.CancelOrders(Id(flag)), Is.True);
            battle.Advance();
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(flag)));
            Assert.That(battle.Active(flag).Kind, Is.EqualTo(P3OrderKind.AttackEnemies));
            Assert.That(battle.Ai.SetManualOverride(Id(flag), true), Is.True);
            Assert.That(battle.Ai.SetManualOverride(Id(small), false), Is.True);
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(small)));
            battle.Kill(flag);
            Assert.That(battle.Read(group).Flagship, Is.EqualTo(Id(large)));
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(small)));
        }

        [Test]
        public void C4_T38_T48_QueuesValidateTargetsAndPreserveAllFiveOrderTypes()
        {
            using var battle = new Battle();
            var leader = battle.Add(Vector3.zero);
            var ally = battle.Add(Vector3.left * 1200);
            var enemy = battle.Add(Vector3.forward * 6000, side: ShipSide.Enemy, controllable: false);
            var group = battle.Group(leader);
            var other = battle.Group(ally);
            Assert.That(battle.Issue(group, Attack, P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(group, Target(P3OrderKind.AttackTarget, enemy), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(group, Move(Destination), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(group, Target(P3OrderKind.Follow, ally), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(group, Target(P3OrderKind.Protect, ally), P3OrderMode.Append), Is.True);
            Assert.That(battle.Issue(other, Target(P3OrderKind.Follow, leader)), Is.False);
            Assert.That(battle.Issue(group, Target(P3OrderKind.Follow, leader)), Is.False);
            Assert.That(battle.Issue(group, Target(P3OrderKind.Protect, enemy)), Is.False);
            Assert.That(battle.Issue(group, Move(new Vector3(0, float.NaN, 0))), Is.False);
            Assert.That(battle.Groups.Transfer(group, Id(ally)), Is.False);
            Assert.That(battle.Read(group).Orders.Select(order => order.Kind), Is.EqualTo(Enum.GetValues(typeof(P3OrderKind))));
            Assert.That(battle.Ai.CaptureOrders(Id(leader)).Value.Queue, Is.Empty);
            Assert.That(battle.Issue(group, Target(P3OrderKind.Follow, enemy)), Is.True);
            Assert.That(battle.Issue(group, Move(Destination), P3OrderMode.Append), Is.True);
            battle.Kill(enemy);
            battle.Advance(10);
            Assert.That(battle.Active(leader).Kind, Is.EqualTo(P3OrderKind.MoveTo));
            Assert.That(battle.Events.Any(e => e.Kind == P3FleetEventKind.OrderSkipped), Is.True);
            Assert.That(battle.Groups.CancelGroup(group), Is.True);
            Assert.That(battle.Read(group).Orders, Is.Empty);
        }

        [Test]
        public void C4_T49_T54_CompletionBelongsToCurrentCommandVersionAndDoesNotWaitForFollowers()
        {
            using var battle = new Battle();
            var flag = battle.Add(Vector3.zero, FleetHullClass.D);
            var replacement = battle.Add(Vector3.left * 270);
            var lagging = battle.Add(Vector3.back * 5000);
            var group = battle.Group(flag, replacement, lagging);
            Assert.That(battle.Issue(group, Move(replacement.Snapshot.Kinematics.Position)), Is.True);
            Assert.That(battle.Issue(group, Attack, P3OrderMode.Append), Is.True);
            battle.Advance();
            var old = battle.Active(flag);
            var service = battle.Active(lagging);
            Assert.That(old.Source, Is.EqualTo(P3OrderSource.Group));
            Assert.That(service.Kind, Is.EqualTo(P3OrderKind.Protect));
            Assert.That(battle.Groups.AssignFlagship(group, Id(replacement)), Is.True);
            var provider = (IP3OrderResultProvider)battle.Groups.GroupProvider;
            provider.OrderEnded(Id(flag), old, P3OrderReason.Arrived);
            provider.OrderEnded(Id(lagging), service, P3OrderReason.TargetLost);
            Assert.That(battle.Read(group).Orders.Length, Is.EqualTo(2));
            battle.Advance(20);
            Assert.That(battle.Read(group).Active.Kind, Is.EqualTo(P3OrderKind.AttackEnemies));
            Assert.That(battle.Events.Count(e => e.Kind == P3FleetEventKind.OrderCompleted && e.Order.Id == old.Id), Is.EqualTo(1));
            Assert.That(battle.Groups.AssignFlagship(group, Id(flag)), Is.True);
            battle.Advance(15);
            Assert.That(battle.Active(flag).Id, Is.Not.EqualTo(old.Id));
        }

        [Test]
        public void C4_T55_T64_FleetReceiversAreUnitsAndGroupPriorityKeepsFollowersInFormation()
        {
            using var battle = new Battle();
            var leader = battle.Add(Vector3.zero, FleetHullClass.D);
            var follower = battle.Add(Vector3.left * 2500);
            var standalone = battle.Add(Vector3.back * 1300);
            var disappearing = battle.Add(Vector3.right * 3000);
            var group = battle.Group(leader, follower);
            Assert.That(battle.Groups.IssueFleet(ShipSide.Player, Move(Vector3.zero), P3OrderMode.Replace), Is.True);
            Assert.That(battle.Groups.IssueFleet(ShipSide.Player, Attack, P3OrderMode.Append), Is.True);
            battle.Advance();
            var original = battle.Active(leader);
            Assert.That(original.Source, Is.EqualTo(P3OrderSource.Fleet));
            Assert.That(battle.Active(follower).Source, Is.EqualTo(P3OrderSource.Group));
            Assert.That(battle.Active(follower).Target, Is.EqualTo(Id(leader)));
            Assert.That(battle.Active(standalone).Source, Is.EqualTo(P3OrderSource.Fleet));
            Assert.That(battle.Active(disappearing).Source, Is.EqualTo(P3OrderSource.Fleet));
            Assert.That(battle.Issue(group, Attack), Is.True);
            Assert.That(battle.Individual(standalone, Attack), Is.True);
            battle.Kill(disappearing);
            battle.Advance(10);
            Assert.That(battle.Active(leader).Source, Is.EqualTo(P3OrderSource.Group));
            Assert.That(battle.Active(standalone).Source, Is.EqualTo(P3OrderSource.Individual));
            Assert.That(battle.Groups.CancelGroup(group), Is.True);
            Assert.That(battle.Ai.CancelOrders(Id(standalone)), Is.True);
            battle.Advance(15);
            Assert.That(battle.Groups.CaptureFleetQueue(ShipSide.Player).First().Id, Is.EqualTo(original.Id));
            var provider = (IP3OrderResultProvider)battle.Groups.FleetProvider;
            provider.OrderEnded(Id(standalone), battle.Active(standalone), P3OrderReason.Arrived);
            battle.Advance(15);
            Assert.That(battle.Groups.CaptureFleetQueue(ShipSide.Player).Single().Kind, Is.EqualTo(P3OrderKind.AttackEnemies));
            Assert.That(battle.Groups.CancelFleet(ShipSide.Player), Is.True);
            battle.Advance(10);
            Assert.That(battle.Active(leader).Source, Is.EqualTo(P3OrderSource.Default));
        }

        [Test]
        public void C4_T65_T77_SlotsUseOrientedHullProjectionsAndPreserveVacatedGeometry()
        {
            using var battle = new Battle();
            var leader = battle.Add(Vector3.zero, FleetHullClass.U);
            var left = battle.Add(Vector3.left * 450, FleetHullClass.F, rotation: Quaternion.Euler(0, 90, 0));
            var right = battle.Add(Vector3.right * 530, FleetHullClass.C);
            var group = battle.Group(leader, left, right);
            battle.Advance();
            var first = battle.Slot(group, left);
            var second = battle.Slot(group, right);
            Assert.That(battle.Slot(group, leader).PositionInLine, Is.Zero);
            Assert.That(first.PositionInLine, Is.EqualTo(-1));
            Assert.That(second.PositionInLine, Is.EqualTo(1));
            Assert.That(first.Offset.magnitude, Is.EqualTo(250 + battle.Slot(group, leader).Half.x + first.Half.z).Within(0.01));
            Assert.That(P3NavigationHull.Support(Quaternion.identity, new Vector3(200, 1, 1), Vector3.zero, Vector3.right) +
                250 + P3NavigationHull.Support(Quaternion.identity, new Vector3(50, 1, 1), Vector3.zero, Vector3.left),
                Is.EqualTo(500));
            Assert.That(first.GeometricGap, Is.GreaterThanOrEqualTo(0f));
            Assert.That(battle.Individual(left, Attack), Is.True);
            Assert.That(battle.Slot(group, left).Id, Is.EqualTo(first.Id));
            battle.Kill(left);
            var reserve = battle.Read(group).Slots.Single(s => s.Reserved);
            Assert.That(reserve.Id, Is.EqualTo(first.Id));
            Assert.That(reserve.Half, Is.EqualTo(first.Half));
            Assert.That(battle.Groups.AssignFlagship(group, Id(right)), Is.True);
            battle.Advance(6);
            Assert.That(battle.Slot(group, right).Id, Is.EqualTo(second.Id));
            Assert.That(battle.Slot(group, right).PositionInLine, Is.Zero);
        }

        [Test]
        public void C4_T78_T80_CourseUsesMotionAndRetainsLastAxisAtLowSpeed()
        {
            using var battle = new Battle();
            var lead = battle.Add(Vector3.zero, FleetHullClass.U, velocity: Vector3.right * 30);
            var other = battle.Add(Vector3.forward * 600);
            var group = battle.Group(lead, other);
            battle.Advance();
            var first = battle.Read(group);
            Assert.That(Vector3.Dot(first.Course, Vector3.right), Is.GreaterThan(0.99f));
            Assert.That(Mathf.Abs(Vector3.Dot(first.Axis, Vector3.right)), Is.LessThan(0.01f));
            battle.Advance(400);
            Assert.That(Vector3.Dot(battle.Read(group).Course, first.Course), Is.GreaterThan(0.95f));
        }

        [Test]
        public void C4_T81_T95_PhysicalLineHoldsTheGapAndSlowestEffectiveSpeed()
        {
            using var battle = new Battle(evasion: false);
            var hulls = SurvivalCatalog.Stock.FleetHulls.Ships;
            float center = hulls[(int)FleetHullClass.D].Flight.Size.x * 0.5f;
            float left = center + hulls[(int)FleetHullClass.U].Flight.Size.x * 0.5f + P3FleetGroups.HullGap;
            float right = center + hulls[(int)FleetHullClass.F].Flight.Size.x * 0.5f + P3FleetGroups.HullGap;
            var leader = battle.Add(Vector3.zero, FleetHullClass.D);
            var slow = battle.Add(Vector3.left * left, FleetHullClass.U);
            var fast = battle.Add(Vector3.right * right);
            var group = battle.Group(leader, slow, fast);
            int contacts = 0;
            battle.Combat.Movement.ContactStarted += _ => contacts++;
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            battle.Advance(850);
            int withGap = 0, observations = 100;
            float minDirected = float.PositiveInfinity, minGeometry = float.PositiveInfinity, worstSlotError = 0;
            for (int i = 0; i < observations; i++)
            {
                battle.Advance(5);
                var line = battle.Read(group);
                Assert.That(leader.Snapshot.Kinematics.LinearVelocity.magnitude, Is.LessThanOrEqualTo(151));
                Assert.That(line.SpeedLimit, Is.EqualTo(150));
                var neighbors = line.Slots.Where(slot => slot.PositionInLine != 0).ToArray();
                if (neighbors.All(slot => slot.DirectedGap is >= 225 and <= 275))
                    withGap++;
                Assert.That(neighbors.All(slot => slot.GeometricGap > 0), Is.True);
                foreach (var slot in neighbors)
                {
                    minDirected = Mathf.Min(minDirected, slot.DirectedGap.Value);
                    minGeometry = Mathf.Min(minGeometry, slot.GeometricGap.Value);
                    Assert.That(battle.Combat.TryGetLivingP3Target(slot.Carrier, out var current), Is.True);
                    worstSlotError = Mathf.Max(worstSlotError, Vector3.Distance(slot.Position, current.Kinematics.Position));
                }
            }
            TestContext.WriteLine(FormattableString.Invariant(
                $"Formation gap 225–275 m in {withGap}/{observations} samples; nominal 250 m; min directed {minDirected:F2} m; min geometric {minGeometry:F2} m; max slot error {worstSlotError:F2} m; {contacts} contacts; speed <=151 m/s."));
            Assert.That(withGap, Is.GreaterThanOrEqualTo(80));
            Assert.That(contacts, Is.Zero);
            Assert.That(worstSlotError, Is.LessThanOrEqualTo(P3FleetGroups.SlotTolerance));
            Assert.That(leader.Snapshot.Kinematics.LinearVelocity.magnitude, Is.GreaterThanOrEqualTo(145));
            Assert.That(battle.Individual(slow, Attack), Is.True);
            battle.Advance(6);
            Assert.That(battle.Read(group).SpeedLimit, Is.EqualTo(350));
            Assert.That(slow.Snapshot.Stats.Motion.Flight.ForwardSpeed, Is.EqualTo(150));
            Assert.That(battle.Ai.CancelOrders(Id(slow)), Is.True);
            battle.Advance(6);
            Assert.That(battle.Read(group).SpeedLimit, Is.EqualTo(150));
        }

        [Test]
        public void C4_T85_UnreachableFormationIsReportedAndKeepsRoster()
        {
            using var battle = new Battle();
            var leader = battle.Add(Vector3.right * 24400, FleetHullClass.U);
            var left = battle.Add(new Vector3(23500, 0, -1500), FleetHullClass.A);
            var right = battle.Add(new Vector3(23000, 0, 2800), FleetHullClass.A);
            var group = battle.Group(leader, left, right);
            var before = right.Snapshot.Kinematics.Position;
            battle.Advance();
            Assert.That(battle.Read(group).Constrained, Is.True);
            Assert.That(battle.Read(group).Slots.Length, Is.EqualTo(3));
            Assert.That(Vector3.Distance(before, right.Snapshot.Kinematics.Position), Is.LessThan(1f));
        }

        [Test]
        public void C4_T77_T83_ChangingTheLeaderReformsTheLineAroundItsNewCenter()
        {
            using var battle = new Battle(evasion: false);
            var old = battle.Add(Vector3.zero);
            var next = battle.Add(Vector3.left * 256);
            var right = battle.Add(Vector3.right * 256);
            var group = battle.Group(old, next, right);
            int contacts = 0;
            battle.Combat.Movement.ContactStarted += _ => contacts++;
            battle.Advance(10);
            var ids = battle.Read(group).Slots.Select(slot => slot.Id).OrderBy(id => id).ToArray();
            Assert.That(battle.Groups.AssignFlagship(group, Id(next)), Is.True);
            bool avoidance = false;
            int elapsed = 0;
            bool inLine = false;
            for (; elapsed < 1250; elapsed += 5)
            {
                battle.Advance(5);
                avoidance |= battle.Maneuvers.TryCapture(Id(old), out var maneuver) &&
                    maneuver.Priority == P3MotionPriority.Navigation;
                inLine = battle.Read(group).Slots.All(slot => slot.Status == P3FormationStatus.InLine);
                if (inLine)
                    break;
            }
            Assert.That(inLine, Is.True);
            Assert.That(battle.Read(group).Slots.Select(slot => slot.Id).OrderBy(id => id), Is.EqualTo(ids));
            Assert.That(battle.Slot(group, next).PositionInLine, Is.Zero);
            Assert.That(contacts, Is.Zero);
            TestContext.WriteLine(FormattableString.Invariant(
                $"Reformation after flagship change: {(elapsed + 5) * 0.02:F2} s, contacts={contacts}, avoidance={avoidance}."));
        }

        [Test]
        public void C4_T46_T85_LargerLeaderHoldsADeferredMoveUntilItIsReachable()
        {
            using var battle = new Battle();
            var group = battle.Group();
            var large = battle.Add(Vector3.zero, FleetHullClass.A);
            var small = battle.Add(Vector3.right * 1900);
            var point = Vector3.right * 24700;
            Assert.That(battle.Issue(group, Move(point)), Is.True);
            var original = battle.Read(group).Active.Id;
            Assert.That(battle.Groups.Add(group, Id(large)), Is.True);
            Assert.That(battle.Groups.Add(group, Id(small)), Is.True);
            battle.Advance(10);
            Assert.That(battle.Active(large).Id, Is.EqualTo(original));
            Assert.That(battle.Maneuvers.TryCapture(Id(large), out var blocked), Is.True);
            Assert.That(blocked.RangeUnreachable, Is.True);
            Assert.That(battle.Groups.AssignFlagship(group, Id(small)), Is.True);
            battle.Advance(10);
            Assert.That(battle.Active(small).Id, Is.EqualTo(original));
            Assert.That(battle.Maneuvers.TryCapture(Id(small), out var moving), Is.True);
            Assert.That(moving.RangeUnreachable, Is.False);
        }

        [Test]
        public void C4_T87_T90_LaggingShipUsesItsOwnDriveAndEffectiveStatsUpdateTheLimit()
        {
            using var battle = new Battle(evasion: false);
            var lead = battle.Add(Vector3.zero, FleetHullClass.U);
            var fast = battle.Add(new Vector3(-283, 0, -850));
            var group = battle.Group(lead, fast);
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            var drive = SurvivalCatalog.Stock.EquipmentModules.Find(new DefinitionId("module.b9.test.drive"));
            Assert.That(battle.Weapons.Equipment.TryApplyDiagnostic(Id(lead),
                new[] { new P3EquipmentPlacement(default, drive, Vector2Int.zero, 0) }, out var error), Is.True, error);
            battle.Advance();
            Assert.That(battle.Read(group).SpeedLimit, Is.EqualTo(180f).Within(0.01));
            float peak = 0f, originalError = Vector3.Distance(battle.Slot(group, fast).Position, fast.Snapshot.Kinematics.Position);
            int joined = -1;
            for (int tick = 0; tick < 650; tick += 5)
            {
                battle.Advance(5);
                peak = Mathf.Max(peak, fast.Snapshot.Kinematics.LinearVelocity.magnitude);
                if (joined < 0 && battle.Slot(group, fast).Status == P3FormationStatus.InLine)
                    joined = battle.Combat.Movement.StepNumber;
            }
            float finalError = Vector3.Distance(battle.Slot(group, fast).Position, fast.Snapshot.Kinematics.Position);
            Assert.That(peak, Is.GreaterThan(180));
            Assert.That(joined, Is.GreaterThan(0));
            Assert.That(finalError, Is.LessThan(0.1f * originalError));
            TestContext.WriteLine(FormattableString.Invariant(
                $"Catch-up: error {originalError:F1} → {finalError:F1} m; peak {peak:F1} m/s; joined on tick {joined}."));
        }

        [Test]
        public void C4_T63_FleetAttackTargetCompletesEvenWhenNoReceiverCanExecute()
        {
            using var battle = new Battle();
            var subject = battle.Add(Vector3.zero);
            var target = battle.Add(Vector3.forward * 3400, side: ShipSide.Enemy, controllable: false);
            Assert.That(battle.Individual(subject, Attack), Is.True);
            Assert.That(battle.Groups.IssueFleet(ShipSide.Player, Target(P3OrderKind.AttackTarget, target), P3OrderMode.Replace),
                Is.True);
            Assert.That(battle.Groups.IssueFleet(ShipSide.Player, Move(Destination), P3OrderMode.Append), Is.True);
            battle.Kill(target);
            battle.Advance(10);
            Assert.That(battle.Groups.CaptureFleetQueue(ShipSide.Player).Single().Kind, Is.EqualTo(P3OrderKind.MoveTo));
            Assert.That(battle.Active(subject).Source, Is.EqualTo(P3OrderSource.Individual));
        }

        [Test]
        public void C4_T64_T149_ServiceIdsAreStableAcrossTicksAndDistinctAfterTransfer()
        {
            using var battle = new Battle();
            var one = battle.Add(Vector3.zero, FleetHullClass.D);
            var two = battle.Add(Vector3.right * 2400, FleetHullClass.C);
            var member = battle.Add(Vector3.left * 280);
            var first = battle.Group(one, member);
            var second = battle.Group(two);
            Assert.That(battle.Issue(first, Move(Destination)), Is.True);
            Assert.That(battle.Issue(second, Move(Destination + Vector3.right * 2400)), Is.True);
            battle.Advance(10);
            var original = battle.Active(member);
            battle.Advance(50);
            Assert.That(battle.Active(member), Is.EqualTo(original));
            Assert.That(battle.Groups.Transfer(second, Id(member)), Is.True);
            battle.Advance(10);
            var updated = battle.Active(member);
            Assert.That(updated.Target, Is.EqualTo(Id(two)));
            Assert.That(new[] { original.Id, updated.Id, battle.Active(one).Id, battle.Active(two).Id }.Distinct().Count(),
                Is.EqualTo(4));
            Assert.That(battle.Read(first).Slots.Length, Is.EqualTo(1));
        }

        [Test]
        public void C4_T115_LeadershipLossDuringRetreatAppliesTheReplacementState()
        {
            using var battle = new Battle();
            var flag = battle.Add(Vector3.zero, FleetHullClass.U);
            var first = battle.Add(Vector3.left * 370, FleetHullClass.D);
            var second = battle.Add(Vector3.right * 370);
            var group = battle.Group(flag, first, second);
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            long order = battle.Read(group).Active.Id;
            battle.Combat.TrySetDiagnosticP3Shield(Id(flag), flag.Snapshot.Stats.MaxShield * 0.1f);
            battle.Combat.TrySetDiagnosticP3Shield(Id(first), first.Snapshot.Stats.MaxShield * 0.1f);
            battle.Advance(10);
            Assert.That(battle.Read(group).Retreat, Is.True);
            battle.Kill(flag);
            battle.Advance(6);
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(first)));
            Assert.That(battle.Read(group).Retreat, Is.True);
            battle.Kill(first);
            battle.Advance(6);
            Assert.That(battle.Read(group).Leader, Is.EqualTo(Id(second)));
            Assert.That(battle.Read(group).Retreat, Is.False);
            Assert.That(battle.Active(second).Id, Is.EqualTo(order));
        }

        [Test]
        public void C4_T140_T141_T148_LoadoutAndFormationAreStableAcrossFramePartitions()
        {
            (Vector3 Position, Vector3 Velocity, float Shield, long[] Slots) Sample(int fps)
            {
                using var battle = new Battle(evasion: false);
                var flag = battle.Add(Vector3.zero, FleetHullClass.U, armed: true);
                var wing = battle.Add(Vector3.left * 283);
                var group = battle.Group(flag, wing);
                Assert.That(battle.Issue(group, Move(Destination)), Is.True);
                float shield = flag.Snapshot.Resources.Shield;
                var loadout = battle.Weapons.Equipment.Read(Id(flag));
                for (int frame = 0; frame < 4 * fps; frame++)
                    battle.Combat.AdvanceFrame(1d / fps);
                Assert.That(battle.Combat.Movement.StepNumber, Is.EqualTo(200));
                Assert.That(flag.Snapshot.Resources.Shield, Is.EqualTo(shield));
                Assert.That(battle.Weapons.Equipment.Read(Id(flag)).Version, Is.EqualTo(loadout.Version));
                var pose = wing.Snapshot.Kinematics;
                return (pose.Position, pose.LinearVelocity, shield, battle.Read(group).Slots.Select(slot => slot.Id).ToArray());
            }

            var thirty = Sample(30);
            var oneTwenty = Sample(120);
            Assert.That(Vector3.Distance(thirty.Position, oneTwenty.Position), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(thirty.Velocity, oneTwenty.Velocity), Is.LessThan(0.001f));
            Assert.That(thirty.Shield, Is.EqualTo(oneTwenty.Shield));
            Assert.That(thirty.Slots, Is.EqualTo(oneTwenty.Slots));
        }

        [Test]
        public void C4_T96_T116_DetachedRetreatAndReturningMembersUseTheLatestOrder()
        {
            using var battle = new Battle();
            var flag = battle.Add(Vector3.zero, FleetHullClass.D);
            var wing = battle.Add(Vector3.left * 600, FleetHullClass.U);
            var group = battle.Group(flag, wing);
            battle.Advance();
            long wingSlot = battle.Slot(group, wing).Id;
            Assert.That(battle.Issue(group, Move(Destination)), Is.True);
            Assert.That(battle.Individual(wing, Move(wing.Snapshot.Kinematics.Position)), Is.True);
            Assert.That(battle.Active(wing).Source, Is.EqualTo(P3OrderSource.Individual));
            Assert.That(battle.Slot(group, wing).Id, Is.EqualTo(wingSlot));
            battle.Advance(25);
            Assert.That(battle.Active(wing).Source, Is.EqualTo(P3OrderSource.Group));
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(Id(wing), wing.Snapshot.Stats.MaxShield * 0.1f), Is.True);
            battle.Advance(10);
            Assert.That(battle.Slot(group, wing).Status, Is.EqualTo(P3FormationStatus.Retreat));
            Assert.That(battle.Read(group).Retreat, Is.False);
            Assert.That(battle.Read(group).SpeedLimit, Is.EqualTo(350));
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(Id(flag), flag.Snapshot.Stats.MaxShield * 0.1f), Is.True);
            battle.Advance(10);
            Assert.That(battle.Read(group).Retreat, Is.True);
            Assert.That(battle.Issue(group, Move(Vector3.forward * 3000)), Is.True);
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(Id(wing), wing.Snapshot.Stats.MaxShield), Is.True);
            battle.Advance(10);
            Assert.That(battle.Maneuvers.TryCapture(Id(wing), out var following), Is.True);
            Assert.That(following.Mode, Is.EqualTo(P3AiMode.Combat));
            Assert.That(following.Reason, Is.EqualTo(P3MotionReason.Formation));
            Assert.That(battle.Combat.TrySetDiagnosticP3Shield(Id(flag), flag.Snapshot.Stats.MaxShield), Is.True);
            battle.Advance(10);
            Assert.That(battle.Read(group).Retreat, Is.False);
            Assert.That(battle.Active(flag).Point, Is.EqualTo(Vector3.forward * 3000));
            Assert.That(battle.Slot(group, wing).Id, Is.EqualTo(wingSlot));
        }

        [Test]
        public void C4_T108_GroupRetreatUsesCoveringFireWithoutEngagementMovement()
        {
            using var battle = new Battle(evasion: false);
            var flag = battle.Add(Vector3.zero, FleetHullClass.U);
            var wing = battle.Add(Vector3.left * 320, armed: true);
            var enemy = battle.Add(new Vector3(-320, 0, 1250), side: ShipSide.Enemy, controllable: false);
            var group = battle.Group(flag, wing);
            Assert.That(battle.Issue(group, Target(P3OrderKind.AttackTarget, enemy)), Is.True);
            battle.Combat.TrySetDiagnosticP3Shield(Id(flag), flag.Snapshot.Stats.MaxShield * 0.05f);
            battle.Advance(60);
            Assert.That(battle.Read(group).Retreat, Is.True);
            Assert.That(battle.Maneuvers.TryCapture(Id(wing), out var movement), Is.True);
            Assert.That(movement.Reason, Is.EqualTo(P3MotionReason.Formation));
            Assert.That(battle.Weapons.Flights.Created, Is.GreaterThan(0));
        }

        [Test]
        public void C4_T117_T130_RelativeDemandUsesExactPresetAndSingleArrival()
        {
            using var battle = new Battle();
            var first = battle.Group();
            var second = battle.Group();
            Assert.That(battle.Groups.SetDesired(first, Interceptor, -1), Is.False);
            Assert.That(battle.Groups.SetDesired(first, Interceptor, 1), Is.True);
            Assert.That(battle.Groups.SetDesired(second, Interceptor, 16), Is.True);
            var seed = battle.Add(Vector3.zero);
            Assert.That(battle.Groups.AcceptReady(Id(seed), ShipSide.Player, Interceptor, out var initial), Is.True);
            Assert.That(initial, Is.EqualTo(first));
            for (int i = 0; i < 16; i++)
            {
                var ship = battle.Add(Vector3.right * (400 + 200 * i));
                Assert.That(battle.Groups.AcceptReady(Id(ship), ShipSide.Player, Interceptor, out var assigned), Is.True);
                Assert.That(assigned, Is.EqualTo(second));
            }
            Assert.That(battle.Groups.SetDesired(first, Interceptor, 4), Is.True);
            Assert.That(battle.Groups.SetDesired(second, Interceptor, 20), Is.True);
            Assert.That(battle.Individual(seed, Attack), Is.True);
            Assert.That(battle.Read(first).Demand.Single().Deficit, Is.EqualTo(3));
            Assert.That(battle.Read(second).Demand.Single().Deficit, Is.EqualTo(4));
            Assert.That(battle.Groups.FindDemand(ShipSide.Player, Interceptor), Is.EqualTo(first));
            var wrong = battle.Add(Vector3.forward * 1400);
            Assert.That(battle.Groups.AcceptReady(Id(wrong), ShipSide.Player, Escort, out var none), Is.True);
            Assert.That(none.IsValid, Is.False);
            Assert.That(battle.Groups.AcceptReady(Id(wrong), ShipSide.Player, Interceptor, out _), Is.False);
            var incoming = battle.Add(Vector3.forward * 1600);
            Assert.That(battle.Groups.AcceptReady(Id(incoming), ShipSide.Player, Interceptor, out var allocated), Is.True);
            Assert.That(allocated, Is.EqualTo(first));
            Assert.That(battle.Groups.AcceptReady(Id(incoming), ShipSide.Player, Interceptor, out _), Is.False);
        }

        [Test]
        public void C4_T15_T121_T125_T127_T136_EmptyGroupsRecoverWithReservedSlotsAndOrders()
        {
            using var battle = new Battle();
            var first = battle.Group();
            var second = battle.Group();
            Assert.That(battle.Groups.SetDesired(first, Interceptor, 2), Is.True);
            Assert.That(battle.Groups.SetDesired(second, Interceptor, 1), Is.True);
            Assert.That(battle.Groups.FindDemand(ShipSide.Player, Interceptor), Is.EqualTo(first));
            var ship = battle.Add(Vector3.zero);
            var wing = battle.Add(Vector3.left * 400);
            Assert.That(battle.Groups.AcceptReady(Id(ship), ShipSide.Player, Interceptor, out _, first), Is.True);
            Assert.That(battle.Groups.AcceptReady(Id(wing), ShipSide.Player, Interceptor, out _, first), Is.True);
            long slot = battle.Slot(first, ship).Id;
            Assert.That(battle.Issue(first, Move(Destination)), Is.True);
            long order = battle.Read(first).Active.Id;
            battle.Kill(ship);
            battle.Kill(wing);
            Assert.That(battle.Read(first).Flagship.IsValid, Is.False);
            Assert.That(battle.Read(first).Slots.All(s => s.Reserved), Is.True);
            Assert.That(battle.Groups.SetDesired(first, Interceptor, 1), Is.True);
            Assert.That(battle.Read(first).Slots.Single().Id, Is.EqualTo(slot));
            var wrong = battle.Add(Vector3.forward * 1000);
            Assert.That(battle.Groups.AcceptReady(Id(wrong), ShipSide.Player, Escort, out _), Is.True);
            Assert.That(battle.Read(first).Slots.Single().Reserved, Is.True);
            var ready = battle.Add(Vector3.back * 1100);
            Assert.That(battle.Groups.AcceptReady(Id(ready), ShipSide.Player, Interceptor, out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(first));
            Assert.That(battle.Slot(first, ready).Id, Is.EqualTo(slot));
            Assert.That(battle.Read(first).Flagship, Is.EqualTo(Id(ready)));
            battle.Advance(10);
            Assert.That(battle.Active(ready).Id, Is.EqualTo(order));
            Assert.That(battle.Groups.SetDesired(first, Interceptor, 0), Is.True);
            Assert.That(battle.Read(first).Demand.Single().Deficit, Is.Zero);
            Assert.That(ready.Snapshot.Resources.LifeStatus, Is.EqualTo(ShipLifeStatus.Alive));
        }

        [Test]
        public void C4_T137_T151_RunSnapshotIsIndependentAndEventsOnlyDescribeTransitions()
        {
            using var battle = new Battle();
            var flag = battle.Add(Vector3.zero);
            var wing = battle.Add(Vector3.left * 260);
            var group = battle.Group(flag, wing);
            battle.Advance(40);
            var saved = battle.Groups.CaptureRun();
            int before = battle.Events.Count;
            battle.Advance(50);
            Assert.That(battle.Events.Count, Is.EqualTo(before));
            Assert.That(battle.Events.Select(e => e.Tick), Is.Ordered);
            Assert.That(battle.Groups.SetMetadata(group, "Changed", Color.red), Is.True);
            Assert.That(battle.Groups.Remove(group, Id(wing)), Is.True);
            Assert.That(saved.Groups.Single().Name, Is.EqualTo("Group"));
            Assert.That(saved.Groups.Single().Slots.Length, Is.EqualTo(2));
            Assert.That(saved.GroupHigh, Is.EqualTo(group.Value));
            Assert.That(saved.SlotHigh, Is.GreaterThan(0));
        }
    }
}
